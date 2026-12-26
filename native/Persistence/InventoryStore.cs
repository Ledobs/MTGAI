using System.Globalization;
using System.Text.Json;
using DeckLab.Domain;
using Microsoft.Data.Sqlite;

namespace DeckLab.Persistence;

// One owner per installation. Each operation uses a short-lived connection.
public sealed class InventoryStore : IInventory
{
    readonly object gate = new();
    readonly string connectionString;
    public Guid Device { get; }
    public const int Schema = 1;

    public InventoryStore(string file)
    {
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = file, Pooling = false, ForeignKeys = true
        }.ToString();
        Device = Write((db, tx) =>
        {
            var version = Convert.ToInt32(Command(db, tx, "PRAGMA user_version").ExecuteScalar());
            if (version > Schema) throw new InvalidDataException("Base de données plus récente que cette application.");
            for (int n = version + 1; n <= Schema; n++)
            {
                using var sql = new StreamReader(typeof(InventoryStore).Assembly.GetManifestResourceStream(
                    $"DeckLab.Persistence.Migrations.{n:000}.sql")!);
                Execute(db, tx, sql.ReadToEnd());
            }
            if (version == 0) Execute(db, tx, "INSERT INTO device(id) VALUES($0)", Guid.NewGuid());
            return Guid.Parse((string)Command(db, tx, "SELECT id FROM device").ExecuteScalar()!);
        });
    }

    static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql, params object?[] args)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        command.Transaction = tx;
        for (int i = 0; i < args.Length; i++)
            command.Parameters.AddWithValue("$" + i, args[i] is Guid id ? id.ToString() : args[i] ?? DBNull.Value);
        return command;
    }

    static void Execute(SqliteConnection db, SqliteTransaction tx, string sql, params object?[] args)
    {
        using var cmd = Command(db, tx, sql, args);
        cmd.ExecuteNonQuery();
    }

    T Read<T>(Func<SqliteConnection,T> action)
    {
        lock (gate)
        {
            using var db = new SqliteConnection(connectionString);
            db.Open();
            return action(db);
        }
    }

    T Write<T>(Func<SqliteConnection,SqliteTransaction,T> action) => Read(db =>
    {
        using var tx = db.BeginTransaction();
        T result = action(db, tx);
        tx.Commit();
        return result;
    });

    static Dictionary<Guid,long> Clock(SqliteConnection db, SqliteTransaction? tx = null)
    {
        using var cmd = Command(db, tx, "SELECT origin,MAX(sequence) FROM events GROUP BY origin");
        using var reader = cmd.ExecuteReader();
        var known = new Dictionary<Guid,long>();
        while (reader.Read()) known.Add(reader.GetGuid(0), reader.GetInt64(1));
        return known;
    }
    public Dictionary<Guid,long> Clock() => Read(db => Clock(db));

    public Change Record(ActionData action) => RecordBatch([action]).Single();

    public IReadOnlyList<Change> RecordBatch(IReadOnlyList<ActionData> actions) => Write((db, tx) =>
    {
        var clock = Clock(db, tx);
        var changes = new List<Change>();
        foreach (var action in actions)
        {
            var change = new Change(Guid.NewGuid(), Device, clock.GetValueOrDefault(Device) + 1,
                DateTimeOffset.UtcNow, new(clock), action);
            Append(db, tx, change, clock);
            changes.Add(change);
        }
        return changes;
    });

    public void Apply(IReadOnlyList<Change> changes) => Write((db, tx) =>
    {
        var clock = Clock(db, tx);
        foreach (var change in changes)
        {
            if (change.Device == Device && change.Sequence > clock.GetValueOrDefault(Device))
                throw new InvalidDataException("Origine locale inattendue.");
            Append(db, tx, change, clock);
        }
        return true;
    });

    static void Append(SqliteConnection db, SqliteTransaction tx, Change change, Dictionary<Guid,long> clock)
    {
        if (change.Device == Guid.Empty || change.Id == Guid.Empty || change.Sequence < 1 ||
            change.Seen is null || change.Data is null) throw new InvalidDataException("Changement invalide.");
        var data = change.Data;
        data.Validate();
        string payload = JsonSerializer.Serialize(change);
        long previous = clock.GetValueOrDefault(change.Device);
        if (change.Sequence <= previous)
        {
            using var duplicate = Command(db, tx, "SELECT payload FROM events WHERE origin=$0 AND sequence=$1",
                change.Device, change.Sequence);
            if (duplicate.ExecuteScalar() as string == payload) return;
            throw new InvalidDataException("Deux opérations différentes portent le même numéro.");
        }
        if (change.Sequence != previous + 1 || change.Seen.GetValueOrDefault(change.Device) != previous ||
            change.Seen.Any(kv => kv.Value < 0 || kv.Value > clock.GetValueOrDefault(kv.Key)))
            throw new InvalidDataException("Opération manquante. Relancer la synchronisation.");

        Execute(db, tx, "INSERT INTO events(id,origin,sequence,payload) VALUES($0,$1,$2,$3)",
            change.Id, change.Device, change.Sequence, payload);

        switch (data.Kind)
        {
            case ActionKind.Appraise:
            case ActionKind.RemoveCopy:
            case ActionKind.Identify:
            case ActionKind.SetFormat:
                // These annotations live in the existing immutable journal, without a schema change.
                string target = data.Kind == ActionKind.SetFormat ? "decks" : "copies";
                using (var check = Command(db, tx, $"SELECT 1 FROM {target} WHERE id=$0", data.Entity))
                    if (check.ExecuteScalar() == null) throw new InvalidDataException("Référence inconnue.");
                break;
            case ActionKind.ImportDeck:
            case ActionKind.AddDeck:
                Execute(db, tx, "INSERT INTO decks VALUES($0,$1)", data.Entity, data.Name);
                break;
            case ActionKind.Link:
                Execute(db, tx, "INSERT INTO assignments VALUES($0,$1) ON CONFLICT(deck,copy) DO NOTHING",
                    data.Deck, data.Entity);
                break;
            case ActionKind.AddPrinting:
            case ActionKind.AddCopy:
                Execute(db, tx, "INSERT INTO copies VALUES($0,$1,$2,$3)", data.Entity, data.Name, data.SetCode, data.Number);
                goto case ActionKind.Move;
            case ActionKind.Move:
                // A wall clock orders the proposals on screen. Only causality supersedes one.
                foreach (var (origin, seq) in change.Seen)
                    Execute(db, tx, "DELETE FROM locations WHERE copy=$0 AND origin=$1 AND sequence<=$2",
                        data.Entity, origin, seq);
                Execute(db, tx, "INSERT INTO locations VALUES($0,$1,$2,$3,$4,$5,$6)",
                    change.Id, data.Entity, change.Device, change.Sequence,
                    change.ObservedAt.UtcDateTime.ToString("O"), data.Location, data.Deck);
                break;
        }
        clock[change.Device] = change.Sequence;
    }

    public IReadOnlyList<Change> ReadAfter(Dictionary<Guid,long> known, int limit) => Read(db =>
    {
        using var cmd = Command(db, null, """
            SELECT payload FROM events e
            LEFT JOIN json_each($0) k ON e.origin=k.key
            WHERE e.sequence > COALESCE(k.value,0)
            ORDER BY e.ordinal LIMIT $1
            """, JsonSerializer.Serialize(known), limit);
        using var reader = cmd.ExecuteReader();
        var result = new List<Change>();
        while (reader.Read()) result.Add(JsonSerializer.Deserialize<Change>(reader.GetString(0))!);
        return result;
    });

    public void Acknowledge(Dictionary<Guid,long> known) => Write((db, tx) =>
    {
        Execute(db, tx, "UPDATE device SET acknowledged=$0,last_sync=$1",
            Math.Min(known.GetValueOrDefault(Device), Clock(db, tx).GetValueOrDefault(Device)),
            DateTimeOffset.UtcNow.ToString("O"));
        return true;
    });

    public void ForgetReceipt() => Write((db, tx) =>
    {
        Execute(db, tx, "UPDATE device SET acknowledged=0,last_sync=NULL");
        return true;
    });

    // The demonstration inventory is deliberately small. Synchronization never sends this projection.
    public Snapshot Snapshot() => Read(db =>
    {
        List<T> Load<T>(string sql, Func<SqliteDataReader,T> map)
        {
            using var cmd = Command(db, null, sql);
            using var rows = cmd.ExecuteReader();
            var result = new List<T>();
            while (rows.Read()) result.Add(map(rows));
            return result;
        }
        var notes = Load("SELECT payload FROM events WHERE json_extract(payload,'$.Data.Kind') IN (3,5,6,7,8,9,10)",
            r => JsonSerializer.Deserialize<Change>(r.GetString(0))!)
            .OrderByDescending(e => e.ObservedAt).ThenByDescending(e => e.Id)
            .ToLookup(e => (e.Data.Kind, e.Data.Entity));
        var decks = Load("SELECT id,name FROM decks ORDER BY rowid", r => new Deck(r.GetGuid(0), r.GetString(1),
            notes[(ActionKind.SetFormat, r.GetGuid(0))].FirstOrDefault(n=>!DeckChanges.IsNote(n.Data))?.Data.Name ?? ""));
        var edits=notes.Where(g=>g.Key.Kind==ActionKind.SetFormat).SelectMany(g=>g)
            .Where(n=>DeckChanges.IsNote(n.Data)).ToArray();
        var retired=edits.Where(e=>e.Data.SetCode==DeckChanges.Retire).Select(e=>e.Data.Entity).ToHashSet();
        decks.RemoveAll(d=>retired.Contains(d.Id));
        var detached=edits.Where(e=>e.Data.SetCode==DeckChanges.Detach)
            .ToLookup(e=>(Copy:Guid.Parse(e.Data.Number),Deck:e.Data.Entity));
        // A later explicit link restores an assignment. A concurrent old link cannot resurrect it.
        bool Attached(Guid copy,Guid deck) => !detached.Contains((copy,deck)) ||
            notes[(ActionKind.Link,copy)].Any(link=>link.Data.Deck==deck && detached[(copy,deck)]
                .All(unlink=>link.Seen.GetValueOrDefault(unlink.Device)>=unlink.Sequence));
        var byId = decks.ToDictionary(d => d.Id);
        var assignments = Load("SELECT copy,deck FROM assignments", r => (Copy:r.GetGuid(0), Deck:r.GetGuid(1)))
            .Where(x=>byId.ContainsKey(x.Deck) && Attached(x.Copy,x.Deck))
            .ToLookup(x => x.Copy, x => byId[x.Deck]);
        var locations = Load("""
            SELECT copy,COALESCE(d.name,l.label),deck,observed,origin,event
            FROM locations l LEFT JOIN decks d ON d.id=l.deck ORDER BY observed DESC,event DESC
            """, r => (Copy:r.GetGuid(0), Value:new Position(r.GetString(1), r.IsDBNull(2) || retired.Contains(r.GetGuid(2)) ? null : r.GetGuid(2),
                DateTimeOffset.Parse(r.GetString(3), CultureInfo.InvariantCulture), r.GetGuid(4), r.GetGuid(5))))
            .ToLookup(x => x.Copy, x => x.Value);
        var copies = Load("SELECT id,name,set_code,number FROM copies ORDER BY rowid DESC", r =>
        {
            var id = r.GetGuid(0);
            var chosen = notes[(ActionKind.Identify, id)].FirstOrDefault()?.Data ??
                         notes[(ActionKind.AddPrinting, id)].FirstOrDefault()?.Data;
            return new Copy(id, chosen?.Name ?? r.GetString(1), chosen?.SetCode ?? r.GetString(2),
                chosen?.Number ?? r.GetString(3), locations[id].ToList(), assignments[id].ToList())
            {
                Printing = chosen?.Printing,
                History = notes[(ActionKind.Appraise, r.GetGuid(0))]
                    .Select(e => new Valuation(e.Data.CadCents!.Value, e.ObservedAt)).ToList()
            };
        });
        var (ack, last) = Load("SELECT acknowledged,last_sync FROM device", r =>
            (r.GetInt64(0), r.IsDBNull(1) ? (DateTimeOffset?)null : DateTimeOffset.Parse(r.GetString(1), CultureInfo.InvariantCulture))).Single();
        // A removed physical ID stays retired even if an offline peer later sends a move or link.
        copies.RemoveAll(c => notes.Contains((ActionKind.RemoveCopy, c.Id)));
        var lists=decks.Where(d=>notes.Contains((ActionKind.ImportDeck,d.Id))).ToDictionary(d=>d.Id,d=>
            DeckChanges.Project(notes[(ActionKind.ImportDeck,d.Id)].Single().Data.Lines!,
                notes[(ActionKind.SetFormat,d.Id)].Select(n=>n.Data)));
        return new Snapshot(copies, decks, Clock(db).GetValueOrDefault(Device) - ack, last)
        {
            Lists=lists.ToDictionary(p=>p.Key,p=>p.Value.Lines),
            ListSlots=lists.ToDictionary(p=>p.Key,p=>p.Value.Slots)
        };
    });
}
