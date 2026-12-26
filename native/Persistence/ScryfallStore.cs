using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using DeckLab.Domain;
using Microsoft.Data.Sqlite;

namespace DeckLab.Persistence;

// Replaceable public cache, deliberately separate from the user's inventory and sync journal.
public sealed class ScryfallStore(string file) : ICardCatalog
{
    // On Windows the last reader must be closed before replacing the database.
    readonly object access = new();

    static SqliteConnection Open(string path, bool create = false)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = path, Pooling = false, Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadOnly
        }.ToString());
        db.Open();
        return db;
    }

    static CatalogInfo Info(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT data FROM meta";
        return JsonSerializer.Deserialize<CatalogInfo>((string)cmd.ExecuteScalar()!)!;
    }

    public CatalogInfo? Info()
    {
        lock (access) return InfoCore();
    }

    CatalogInfo? InfoCore()
    {
        if (!File.Exists(file)) return null;
        using var db = Open(file);
        return Info(db);
    }

    static string Key(string s) => s.Trim().ToUpperInvariant();

    internal CatalogInfo UpdateRate(ExchangeRate? rate)
    {
        lock (access) return UpdateRateCore(rate);
    }

    CatalogInfo UpdateRateCore(ExchangeRate? rate)
    {
        using var db = Open(file,true);
        var current = Info(db);
        if (rate == null || current.Rate == rate || current.Rate?.Date > rate.Date) return current;
        var updated = current with { Rate = rate };
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE meta SET data=$info";
        cmd.Parameters.AddWithValue("$info",JsonSerializer.Serialize(updated));
        cmd.ExecuteNonQuery();
        return updated;
    }

    public IReadOnlyList<Printing> Search(string text, int offset, int limit)
    {
        lock (access) return SearchCore(text,offset,limit);
    }

    IReadOnlyList<Printing> SearchCore(string text, int offset, int limit)
    {
        if (!File.Exists(file)) return [];
        using var db = Open(file);
        using var cmd = db.CreateCommand();
        var terms = Key(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().Take(15).ToList();
        var where = string.Join(" AND ",terms.Select((term,i) =>
        {
            cmd.Parameters.AddWithValue("$t"+i, term);
            return $"instr(search,$t{i})>0";
        }));
        cmd.CommandText = "SELECT data FROM prints " + (where.Length == 0 ? "" : "WHERE " + where) +
            " ORDER BY name=$q DESC,name,code,num,id LIMIT $limit OFFSET $offset";
        cmd.Parameters.AddWithValue("$q",Key(text));
        cmd.Parameters.AddWithValue("$limit",Math.Clamp(limit,1,100));
        cmd.Parameters.AddWithValue("$offset",Math.Max(0,offset));
        return ReadRows(cmd).ToList();
    }

    public ScanIndex BuildIndex()
    {
        lock (access)
        {
            using var db = Open(file);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT id,json_extract(data,'$.Name'),code,num,CAST(substr(json_extract(data,'$.Released'),1,4) AS INTEGER) FROM prints";
            using var rows = cmd.ExecuteReader();
            IEnumerable<PrintKey> ReadKeys()
            {
                while (rows.Read()) yield return new(rows.GetGuid(0),rows.GetString(1),rows.GetString(2),rows.GetString(3),
                    rows.IsDBNull(4) ? 0 : rows.GetInt32(4));
            }
            return new ScanIndex(ReadKeys());
        }
    }

    public Printing? GetPrint(Guid id)
    {
        lock (access)
        {
            using var db = Open(file);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT data FROM prints WHERE id=$id";
            cmd.Parameters.AddWithValue("$id",id.ToString());
            return ReadRows(cmd).SingleOrDefault();
        }
    }

    public IReadOnlyList<CardSet> Sets()
    {
        lock (access)
        {
            if (!File.Exists(file)) return [];
            using var db = Open(file);
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                SELECT code, json_extract(data,'$.SetName'), min(json_extract(data,'$.Released')), count(*)
                FROM prints GROUP BY code
                """;
            using var rows = cmd.ExecuteReader();
            var result = new List<CardSet>();
            while (rows.Read())
                result.Add(new(rows.GetString(0), rows.GetString(1), rows.IsDBNull(2) ? null :
                    DateOnly.ParseExact(rows.GetString(2),"yyyy-MM-dd",CultureInfo.InvariantCulture),rows.GetInt32(3)));
            return result;
        }
    }

    public IReadOnlyList<Printing> InSet(string code)
    {
        lock (access)
        {
            if (!File.Exists(file)) return [];
            using var db = Open(file);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT data FROM prints WHERE code=$code ORDER BY CAST(num AS INTEGER),num,name,id";
            cmd.Parameters.AddWithValue("$code",Key(code));
            return ReadRows(cmd).ToList();
        }
    }

    CatalogInfo? indexed;
    IReadOnlyDictionary<string,Offer> offers=new Dictionary<string,Offer>();
    public IReadOnlyDictionary<string,Offer> LowestPrices(CancellationToken ct=default)
    {
        lock(access)
        {
            if(!File.Exists(file)) return new Dictionary<string,Offer>();
            using var db=Open(file);
            var info=Info(db);
            if(info==indexed) return offers;
            var prices=new Dictionary<string,Offer>(StringComparer.OrdinalIgnoreCase);
            using var cmd=db.CreateCommand();
            cmd.CommandText="SELECT data FROM prints ORDER BY rowid";
            if(info.Rate!=null)
            foreach(var p in ReadRows(cmd))
            {
                ct.ThrowIfCancellationRequested();
                var name=DeckStudy.Canonical(p.Name);
                foreach(var finish in p.Finishes)
                {
                    if(p.Quote(info,finish).CadCents is not long cents || cents<=0) continue;
                    if(!prices.TryGetValue(name,out var old) || cents<old.Cents)
                        prices[name]=new(cents,p.Code,p.Number,finish);
                }
            }
            indexed=info;
            return offers=prices;
        }
    }

    static IEnumerable<Printing> ReadRows(SqliteCommand cmd)
    {
        using var r = cmd.ExecuteReader();
        while (r.Read()) yield return JsonSerializer.Deserialize<Printing>(r.GetString(0))!;
    }

    public Snapshot Enrich(Snapshot snapshot)
    {
        lock (access) return EnrichCore(snapshot);
    }

    Snapshot EnrichCore(Snapshot snapshot)
    {
        if (!File.Exists(file)) return snapshot;
        using var db = Open(file);
        var info = Info(db);
        using var named = db.CreateCommand();
        named.CommandText = "SELECT data FROM prints WHERE name=$n AND num=$num AND (code=$code OR edition=$code) LIMIT 2";
        foreach (var key in new[] {"$n","$num","$code"}) named.Parameters.Add(key,SqliteType.Text);
        using var face = db.CreateCommand();
        face.CommandText = "SELECT data FROM prints WHERE code=$code AND num=$num AND instr(name,$n || ' // ')=1 LIMIT 2";
        foreach (var key in new[] {"$n","$num","$code"}) face.Parameters.Add(key,SqliteType.Text);
        using var chosen = db.CreateCommand();
        chosen.CommandText = "SELECT data FROM prints WHERE id=$id";
        chosen.Parameters.Add("$id",SqliteType.Text);
        var cache = new Dictionary<(string,string,string,PrintRef?),CardQuote?>();
        Printing? MatchLine(DeckLine line)
        {
            if (line.Code.Length == 0) return null;
            var exact = Resolve(new Copy(Guid.Empty,line.Name,line.Code,line.Number,[],[])).Market?.Card;
            if (exact != null) return exact;
            // Some exports use the front face only. Never infer an edition from a title.
            face.Parameters[0].Value = Key(line.Name);
            face.Parameters[1].Value = Key(line.Number);
            face.Parameters[2].Value = Key(line.Code);
            var candidates = ReadRows(face).ToList();
            return candidates.Count == 1 ? candidates[0] : null;
        }
        Copy Resolve(Copy c)
        {
            var key = (Key(c.Name),Key(c.SetCode),Key(c.Number),c.Printing);
            if (!cache.TryGetValue(key, out var quote))
            {
                Printing? card = null;
                if (c.Printing is { } reference)
                {
                    chosen.Parameters[0].Value = reference.Id.ToString();
                    card = ReadRows(chosen).SingleOrDefault();
                }
                else if (key.Item2.Length > 0 && key.Item3.Length > 0)
                {
                    named.Parameters[0].Value = key.Item1;
                    named.Parameters[1].Value = key.Item3;
                    named.Parameters[2].Value = key.Item2;
                    var matches = ReadRows(named).ToList();
                    if (matches.Count == 1) card = matches[0];
                }
                cache[key] = quote = card?.Quote(info,c.Printing?.Finish);
            }
            return c with { Market = quote };
        }
        var copies = snapshot.Copies.Select(Resolve).ToList();
        return snapshot with
        {
            Copies = copies,
            Catalog = info,
            Plans = snapshot.Lists.ToDictionary(p => p.Key,p =>
                PlannedCard.Compare(p.Value,copies,MatchLine))
        };
    }

    static string? Text(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key,out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    static Printing? Parse(JsonElement obj)
    {
        if (!obj.GetProperty("games").EnumerateArray().Any(x => x.GetString() == "paper")) return null;
        string Field(string name) => Text(obj,name) ?? throw new InvalidDataException(name);
        string? Photo(JsonElement part) => part.TryGetProperty("image_uris",out var images)
            ? Text(images,"normal") ?? Text(images,"small") : null;
        string? front = Photo(obj), back = null;
        if (front == null && obj.TryGetProperty("card_faces",out var faces) && faces.GetArrayLength() > 1)
        {
            front = Photo(faces[0]);
            back = Photo(faces[1]);
        }
        if (Text(obj,"image_status") is "missing" or "placeholder") front = back = null;
        obj.TryGetProperty("prices",out var prices);
        decimal? Price(string key) =>
            decimal.TryParse(Text(prices,key),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n)
            && n is >= 0 and <= 1000000000 ? n : null;
        var finishes = obj.GetProperty("finishes").EnumerateArray().Select(x => x.GetString()!)
            .Where(s => s is "nonfoil" or "foil" or "etched").ToArray();
        // Use actual colors, not Commander color identity. For two-sided cards use the front.
        string? color = null;
        if (obj.TryGetProperty("colors",out var colors) ||
            (obj.TryGetProperty("card_faces",out var parts) && parts.GetArrayLength() > 0 &&
                parts[0].TryGetProperty("colors",out colors)))
            color = colors.GetArrayLength() switch { 0 => "C", 1 => colors[0].GetString(), _ => "M" };
        return new(Guid.Parse(Field("id")),Field("name"),Key(Field("set")),Field("set_name"),
            Field("collector_number"),Field("lang"),finishes,Price("usd"),Price("usd_foil"),
            Price("usd_etched"),front,back,Text(obj,"printed_name"),color,
            DateOnly.TryParseExact(Text(obj,"released_at"),"yyyy-MM-dd",CultureInfo.InvariantCulture,
                DateTimeStyles.None,out var date) ? date : null, Text(obj,"type_line"),
            Text(obj,"oracle_text") ?? (obj.TryGetProperty("card_faces",out var sides)
                ? string.Join("\n//\n",sides.EnumerateArray().Select(f => Text(f,"oracle_text"))) : null),
            Text(obj,"rarity"), obj.TryGetProperty("legalities",out var formats)
                ? formats.Deserialize<Dictionary<string,string>>() : null, Price("eur"),Price("eur_foil"));
    }

    public CatalogInfo Import(Stream gzip, DateTimeOffset stamp, ExchangeRate? rate, CancellationToken ct,
        IProgress<int>? progress = null, int minimum = 50000)
    {
        if (stamp > DateTimeOffset.UtcNow.AddHours(1) || stamp.Year < 2020)
            throw new InvalidDataException("Date invalide.");
        if (Info() is { } old && old.AsOf > stamp) throw new InvalidDataException("Catalogue antérieur.");
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            int count = 0;
            var info = new CatalogInfo(stamp,rate,0);
            using (var db = Open(temp,true))
            {
                using var cmd = db.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE meta(data TEXT NOT NULL);
                    CREATE TABLE prints(id TEXT PRIMARY KEY, name TEXT, code TEXT, edition TEXT,
                        num TEXT, search TEXT, data TEXT NOT NULL);
                    """;
                cmd.ExecuteNonQuery();
                using var tx = db.BeginTransaction();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO prints VALUES($id,$n,$c,$set,$num,$key,$data)";
                foreach (var parameter in new[]{"$id","$n","$c","$set","$num","$key","$data"})
                    cmd.Parameters.Add(parameter,SqliteType.Text);
                cmd.Prepare();
                using var zip = new GZipStream(gzip,CompressionMode.Decompress,leaveOpen:true);
                using var reader = new StreamReader(zip,Encoding.UTF8,true,65536);
                while (reader.ReadLine() is { } line)
                {
                    ct.ThrowIfCancellationRequested();
                    if (line.Length == 0) continue;
                    using var json = JsonDocument.Parse(line);
                    if (Parse(json.RootElement) is not { } card) continue;
                    cmd.Parameters[0].Value = card.Id.ToString();
                    cmd.Parameters[1].Value = Key(card.Name);
                    cmd.Parameters[2].Value = card.Code;
                    cmd.Parameters[3].Value = Key(card.SetName);
                    cmd.Parameters[4].Value = Key(card.Number);
                    cmd.Parameters[5].Value = Key($"{card.Name} {card.LocalName} {card.Code} {card.SetName} {card.Number}");
                    cmd.Parameters[6].Value = JsonSerializer.Serialize(card);
                    cmd.ExecuteNonQuery();
                    if (++count % 5000 == 0) progress?.Report(count);
                }
                if (count < minimum) throw new InvalidDataException("Fichier incomplet.");
                info = info with { Count = count };
                cmd.Parameters.Clear();
                cmd.CommandText = """
                    CREATE INDEX series ON prints(code,num);
                    CREATE INDEX lookup ON prints(name,num,code);
                    INSERT INTO meta VALUES($info);
                    """;
                cmd.Parameters.AddWithValue("$info",JsonSerializer.Serialize(info));
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
            ct.ThrowIfCancellationRequested();
            lock (access)
            {
                ct.ThrowIfCancellationRequested();
                if (InfoCore()?.AsOf > stamp) throw new InvalidDataException("Catalogue antérieur.");
                File.Move(temp,file,true);
            }
            return info;
        }
        finally { File.Delete(temp); }
    }
}
