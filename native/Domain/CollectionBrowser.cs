namespace DeckLab.Domain;

public enum CopyFilter { All, Unassigned, Shared, Uncertain }

// A physical location and a deck list can have the same display name.
public sealed record StorageLocation(string Name, Guid? Deck);
public sealed record Shelf(string Name, int Count, StorageLocation? Location = null, Guid? Deck = null);

public static class CollectionBrowser
{
    public static IEnumerable<Shelf> Locations(Snapshot view) =>
        view.Copies.GroupBy(c => new StorageLocation(c.Latest.Name, c.Latest.Deck))
            .OrderBy(g => g.Key.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new Shelf(g.Key.Name, g.Count(), Location: g.Key));

    public static IEnumerable<Shelf> Plans(Snapshot view)
    {
        var links = view.Copies.SelectMany(c => c.Decks).CountBy(d => d.Id).ToDictionary();
        return view.Decks.Select(d => new Shelf(d.Name, view.Lists.TryGetValue(d.Id,out var list) ?
            list.Where(l=>l.Zone is DeckZone.Main or DeckZone.Commander).Sum(l=>l.Quantity) : links.GetValueOrDefault(d.Id), Deck: d.Id));
    }

    public static IEnumerable<Copy> Find(Snapshot view, string? query = null, CopyFilter filter = CopyFilter.All,
        Shelf? shelf = null)
    {
        var terms = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var c in view.Copies)
        {
            if (shelf?.Deck is Guid id && c.For(id) == Readiness.Unlinked) continue;
            if (shelf?.Location is { } place && (place.Deck != c.Latest.Deck || place.Name != c.Latest.Name)) continue;
            if (filter == CopyFilter.Unassigned && c.Decks.Count != 0 ||
                filter == CopyFilter.Shared && !c.Shared || filter == CopyFilter.Uncertain && !c.Uncertain) continue;
            if (terms.Length > 0)
            {
                var fields = $"{c.Name} {c.SetCode} {c.Number} {c.Latest.Name} {string.Join(' ', c.Decks.Select(d => d.Name))}";
                if (!terms.All(term => fields.Contains(term, StringComparison.OrdinalIgnoreCase))) continue;
            }
            yield return c;
        }
    }
}
