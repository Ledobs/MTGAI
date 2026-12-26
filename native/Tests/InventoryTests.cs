using DeckLab.Domain;
using DeckLab.Persistence;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DeckLab.Tests;

public sealed class Demo : IDisposable
{
    readonly string directory = Directory.CreateTempSubdirectory("DeckLab-").FullName;
    public InventoryStore Open(string name) => new(Path.Combine(directory, name + ".sqlite"));
    public static Guid AddCopy(IInventory db) => db.Record(new(ActionKind.AddCopy,
        Guid.NewGuid(), "Northern Beacon", "Classeur A", SetCode:"LAB", Number:"007a")).Data.Entity;
    public static Guid AddDeck(IInventory db, string name) =>
        db.Record(new(ActionKind.AddDeck, Guid.NewGuid(), name)).Data.Entity;
    public void Dispose() => Directory.Delete(directory, true);
}

public class InventoryTests
{
    [Fact]
    public void TwoPlansOneObjectAndOneLocationSurviveRestart()
    {
        using var temp = new Demo();
        var db = temp.Open("one");
        var copy = Demo.AddCopy(db);
        var a = Demo.AddDeck(db, "Alpha");
        var b = Demo.AddDeck(db, "Bravo");
        foreach (var d in new[] {a, b, b}) db.Record(new(ActionKind.Link, copy, Deck:d));
        var before = db.Snapshot().Copies.Single();
        Assert.Equal(2, before.Decks.Count);
        Assert.Equal("Classeur A", before.Latest.Name);
        Assert.Equal(1, before.MissingTogether([a,b]));
        db.Record(new(ActionKind.Move, copy, Deck:a));
        var restarted = temp.Open("one");
        Assert.Equal(db.Device, restarted.Device);
        var current = restarted.Snapshot().Copies.Single();
        Assert.Equal(copy, current.Id);
        Assert.Equal("007a", current.Number);
        Assert.Equal(Readiness.Ready, current.For(a));
        Assert.Equal(Readiness.Retrieve, current.For(b));
        Assert.Equal("Alpha", current.Latest.Name);
        Assert.Single(current.Positions);
    }

    [Fact]
    public void RemoteBatchRollsBackAndResumeIsIdempotent()
    {
        using var temp = new Demo();
        var a = temp.Open("one");
        var b = temp.Open("two");
        var copy = Demo.AddCopy(a);
        var second = a.Record(new(ActionKind.Move, copy, "","Boîte"));
        Assert.Throws<InvalidDataException>(() => b.Apply([second]));
        var all = a.ReadAfter([], 10);
        Assert.Throws<SqliteException>(() => b.Apply([all[0], second with {
            Data=new(ActionKind.Link, copy, Deck:Guid.NewGuid()) }]));
        Assert.Empty(b.Clock());
        b.Apply(all);
        b.Apply(all);
        Assert.Empty(a.ReadAfter(b.Clock(), 10));
        Assert.Equal("Boîte", b.Snapshot().Copies.Single().Latest.Name);
        Assert.Equal(2, a.Snapshot().Pending);
        a.Acknowledge(b.Clock());
        Assert.Equal(0, a.Snapshot().Pending);
    }

    [Fact]
    public void ConcurrentProposalsOrderedByTimestampDoNotSilentlyOverwrite()
    {
        using var temp = new Demo();
        var a = temp.Open("one");
        var b = temp.Open("two");
        var copy = Demo.AddCopy(a);
        b.Apply(a.ReadAfter([], 10));
        var left = a.Record(new(ActionKind.Move, copy, Location:"Alpha"));
        var right = b.Record(new(ActionKind.Move, copy, Location:"Bravo"));
        a.Apply([right with { ObservedAt=left.ObservedAt.AddDays(1) }]);
        var c = a.Snapshot().Copies.Single();
        Assert.True(c.Uncertain);
        Assert.Equal("Bravo", c.Latest.Name);
        a.Record(new(ActionKind.Move, copy, Location:"Confirmée"));
        Assert.Equal("Confirmée", Assert.Single(a.Snapshot().Copies.Single().Positions).Name);
    }

    [Fact]
    public void MalformedOrDanglingOperationsLeaveNoTrace()
    {
        using var temp = new Demo();
        var a = temp.Open("one");
        Assert.Throws<InvalidDataException>(() => a.Record(new(ActionKind.AddDeck, Guid.NewGuid(), "  ")));
        Assert.Throws<SqliteException>(() => a.Record(new(ActionKind.Move, Guid.NewGuid(), Location:"X")));
        Assert.Empty(a.Clock());
    }
}
