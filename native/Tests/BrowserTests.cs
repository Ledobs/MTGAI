using DeckLab.Domain;
using Xunit;

namespace DeckLab.Tests;

public class BrowserTests
{
    [Fact]
    public void PhysicalShelvesRemainSeparateFromPlansAndNamesakes()
    {
        using var files = new Demo();
        var db = files.Open("shelves");
        var a = Demo.AddCopy(db);
        var b = Demo.AddCopy(db);
        var first = Demo.AddDeck(db, "Classeur A");
        var other = Demo.AddDeck(db, "Bravo");
        Demo.AddDeck(db, "Empty");
        db.Record(new(ActionKind.Link, a, Deck:first));
        db.Record(new(ActionKind.Link, a, Deck:other));
        db.Record(new(ActionKind.Move, a, Deck:first));
        var view = db.Snapshot();
        Assert.Equal(2, CollectionBrowser.Locations(view).Count());
        var shelf = CollectionBrowser.Locations(view).Single(s => s.Location?.Deck == null);
        Assert.Equal(b, Assert.Single(CollectionBrowser.Find(view, shelf:shelf)).Id);
        var plans = CollectionBrowser.Plans(view).ToList();
        Assert.Equal(0, plans.Single(p => p.Name == "Empty").Count);
        Assert.Equal(a, Assert.Single(CollectionBrowser.Find(view, "bravo 007A beacon", CopyFilter.Shared,
            plans.Single(p => p.Deck == other))).Id);
        Assert.Equal(b, Assert.Single(CollectionBrowser.Find(view, "classeur lab", CopyFilter.Unassigned)).Id);
        Assert.Empty(CollectionBrowser.Find(view, "unknown"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(10)]
    public void TableConservesCopiesAndDoesNotWrite(int size)
    {
        using var files = new Demo();
        var db = files.Open("table");
        var deck = Demo.AddDeck(db, "Test");
        var unrelated = Demo.AddCopy(db);
        for (var i = 0; i < size; i++)
            db.Record(new(ActionKind.Link, Demo.AddCopy(db), Deck:deck));
        var snapshot = db.Snapshot();
        var table = new PracticeTable(snapshot, deck);
        Assert.Equal(Math.Min(7, size), table.Hand.Count);
        Assert.Equal(Math.Max(0, size - 7), table.Remaining);
        while (table.Draw()) { }
        Assert.False(table.Draw());
        foreach (var card in table.Hand.ToList()) table.Toggle(card);
        Assert.Empty(table.Hand);
        Assert.Equal(size, table.Battlefield.Select(c => c.Id).Distinct().Count());
        Assert.DoesNotContain(table.Battlefield, c => c.Id == unrelated);
        foreach (var card in table.Battlefield.ToList()) table.Toggle(card);
        Assert.Equal(size, table.Hand.Count);
        Assert.Equal(snapshot.Pending, db.Snapshot().Pending);
        Assert.All(snapshot.Copies, c => Assert.Equal("Classeur A", c.Latest.Name));
    }
}
