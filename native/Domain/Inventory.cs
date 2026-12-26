namespace DeckLab.Domain;

public enum ActionKind { AddCopy = 1, AddDeck, Link, Move, SetFormat, Appraise, Identify, AddPrinting, RemoveCopy, ImportDeck }

// Entity is the stable copy ID (or deck ID for AddDeck). A Link is a plan, never a move.
public sealed record ActionData(ActionKind Kind, Guid Entity, string Name = "",
    string Location = "", Guid? Deck = null, string SetCode = "", string Number = "",
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    long? CadCents = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    PrintRef? Printing = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    DeckLine[]? Lines = null)
{
    public void Validate()
    {
        string[] fields = [Name, Location, SetCode, Number];
        if ((Kind != ActionKind.ImportDeck && Lines != null) || (Kind != ActionKind.Appraise && CadCents != null) || Entity == Guid.Empty || Deck == Guid.Empty ||
            fields.Any(s => s is null || s.Length > 120 || s.Any(char.IsControl) || s.Trim() != s))
            throw new InvalidDataException("Champ invalide.");
        bool valid = Kind switch
        {
            ActionKind.AddCopy => Name.Length > 0 && Location.Length > 0 && Deck is null,
            ActionKind.Identify or ActionKind.AddPrinting => Printing != null && Printing.IsValid &&
                Name.Length > 0 && SetCode.Length > 0 && Number.Length > 0 && Deck == null &&
                (Kind == ActionKind.Identify ? Location == "" : Location.Length > 0),
            ActionKind.Appraise => CadCents is >= 0 and <= 100000000000 && Deck == null,
            ActionKind.RemoveCopy => Deck == null && fields.All(string.IsNullOrEmpty),
            ActionKind.SetFormat => Name.Length > 0 && Deck == null && DeckChanges.Valid(this),
            ActionKind.ImportDeck => Lines != null && ListImport.ValidDeck(Lines) && Name.Length > 0 &&
                Location == "" && Deck is null && SetCode == "" && Number == "",
            ActionKind.AddDeck => Name.Length > 0 && Location == "" && Deck is null,
            ActionKind.Link => Deck.HasValue && Location == "" && Name == "",
            ActionKind.Move => (Deck.HasValue != (Location.Length > 0)) && Name == "",
            _ => false
        };
        if (!valid || (Printing != null && Kind is not (ActionKind.Identify or ActionKind.AddPrinting)))
            throw new InvalidDataException("Opération incomplète.");
    }
}

public sealed record Change(Guid Id, Guid Device, long Sequence, DateTimeOffset ObservedAt,
    Dictionary<Guid,long> Seen, ActionData Data);

public sealed record Deck(Guid Id, string Name, string Format = "");
public sealed record Valuation(long Cents, DateTimeOffset At);
public sealed record Position(string Name, Guid? Deck, DateTimeOffset At, Guid Device, Guid EventId);
public sealed record Copy(Guid Id, string Name, string SetCode, string Number,
    IReadOnlyList<Position> Positions, IReadOnlyList<Deck> Decks)
{
    public IReadOnlyList<Valuation> History { get; init; } = [];
    public PrintRef? Printing { get; init; }
    public CardQuote? Market { get; init; }
    public long? Value => History.FirstOrDefault()?.Cents ?? Market?.CadCents;
    public Position Latest => Positions[0];
    public bool Uncertain => Positions.Count > 1;
    public bool Shared => Decks.Count > 1;

    public Readiness For(Guid deck)
    {
        if (!Decks.Any(d => d.Id == deck)) return Readiness.Unlinked;
        if (Uncertain) return Readiness.CheckLocation;
        return Latest.Deck is null || Latest.Deck == deck ? Readiness.Ready : Readiness.Retrieve;
    }

    public int MissingTogether(IEnumerable<Guid> selectedDecks) =>
        Math.Max(0, Decks.Select(d => d.Id).Intersect(selectedDecks).Count() - 1);
}

public enum Readiness { Unlinked, Ready, Retrieve, CheckLocation }
public sealed record Snapshot(IReadOnlyList<Copy> Copies, IReadOnlyList<Deck> Decks,
    long Pending, DateTimeOffset? LastSync)
{
    public IReadOnlyDictionary<Guid,DeckLine[]> Lists { get; init; } = new Dictionary<Guid,DeckLine[]>();
    public CatalogInfo? Catalog { get; init; }
    public IReadOnlyDictionary<Guid,PlannedCard[]> Plans { get; init; } = new Dictionary<Guid,PlannedCard[]>();
    public IReadOnlyDictionary<Guid,int[]> ListSlots { get; init; } = new Dictionary<Guid,int[]>();
}

public interface IJournal
{
    Guid Device { get; }
    Dictionary<Guid,long> Clock();
    IReadOnlyList<Change> ReadAfter(Dictionary<Guid,long> known, int limit);
    void Apply(IReadOnlyList<Change> changes);
    void Acknowledge(Dictionary<Guid,long> known);
}

public interface IInventory : IJournal
{
    Change Record(ActionData data);
    IReadOnlyList<Change> RecordBatch(IReadOnlyList<ActionData> actions);
    Snapshot Snapshot();
    void ForgetReceipt();
}
