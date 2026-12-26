namespace DeckLab.Domain;

public record CardSet(string Code, string Name, DateOnly? Released, int Total);

public record SetProgress(CardSet Set, int Owned, SummaryValue Value)
{
    public double Fraction => Set.Total > 0 ? (double)Owned / Set.Total : 0;
    public int Missing => Set.Total - Owned;

    // A finish, a second physical copy or a second deck association never fills another slot.
    public static IReadOnlyList<SetProgress> Measure(IEnumerable<CardSet> sets, IEnumerable<Copy> copies)
    {
        var groups = copies.DistinctBy(c => c.Id).Where(c => c.Market != null)
            .ToLookup(c => c.Market!.Card.Code, StringComparer.OrdinalIgnoreCase);
        return sets.Select(set => new SetProgress(set,
            groups[set.Code].Select(c => c.Market!.Card.Id).Distinct().Count(),
            SummaryValue.From(groups[set.Code]))).ToArray();
    }
}
