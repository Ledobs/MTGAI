using DeckLab.Domain;
using Xunit;

namespace DeckLab.Tests;

public class TrackingTests
{
    [Fact]
    public void ConcurrentAnnotationsConvergeWithoutChangingLegacyPayloads()
    {
        using var files = new Demo();
        var a = files.Open("one");
        var b = files.Open("two");
        var copy = Demo.AddCopy(a);
        var plan = Demo.AddDeck(a, "Bravo");
        var originals = a.ReadAfter([], 10);
        Assert.DoesNotContain("CadCents", System.Text.Json.JsonSerializer.Serialize(originals));
        b.Apply(originals);
        var clock = b.Clock();
        a.Record(new(ActionKind.Appraise, copy, CadCents:1500));
        a.Record(new(ActionKind.SetFormat, plan, "Modern"));
        b.Record(new(ActionKind.Appraise, copy, CadCents:2000));
        b.Record(new(ActionKind.SetFormat, plan, "Commander"));
        var left = a.ReadAfter(clock, 10);
        var right = b.ReadAfter(clock, 10);
        a.Apply(right);
        b.Apply(left);
        var pc = a.Snapshot();
        var mobile = b.Snapshot();
        Assert.Equal(pc.Decks.Single().Format, mobile.Decks.Single().Format);
        Assert.Equal(pc.Copies.Single().History.ToArray(), mobile.Copies.Single().History.ToArray());
        Assert.Equal(2, pc.Copies.Single().History.Count);
        Assert.Single(pc.Copies.Single().Positions);
    }

    [Fact]
    public void NotesRoundTripAndHistoryIsNotDoubleCounted()
    {
        using var files = new Demo();
        var db = files.Open("pc");
        var phone = files.Open("phone");
        var a = Demo.AddCopy(db);
        var b = Demo.AddCopy(db);
        Demo.AddCopy(db);
        var deck = Demo.AddDeck(db, "A");
        phone.Apply(db.ReadAfter([], 64));
        var before = phone.Clock();
        db.Record(new(ActionKind.SetFormat, deck, "Commander"));
        db.Record(new(ActionKind.Appraise, a, CadCents:100));
        db.Record(new(ActionKind.Appraise, a, CadCents:273));
        db.Record(new(ActionKind.Appraise, b, CadCents:0));
        phone.Apply(db.ReadAfter(before, 64));
        phone.Apply(db.ReadAfter([], 64));
        var synced = files.Open("phone").Snapshot();
        Assert.Equal("Commander", synced.Decks.Single().Format);
        Assert.Equal(new SummaryValue(3, 2, 2.73m, 1.73m, 1), SummaryValue.From(synced.Copies.Concat(synced.Copies)));
        Assert.Throws<InvalidDataException>(() => db.Record(new(ActionKind.Appraise, b, CadCents:-1)));
        Assert.Throws<InvalidDataException>(() => db.Record(new(ActionKind.SetFormat, a, "Modern")));
    }

    [Fact]
    public void LifeUndoRestoresTotalsIncludingNegativeLifeAndTurns()
    {
        var game = new LifeGame(4, 40);
        game.Change(0, 5);
        game.Change(1, -1);
        game.NextTurn();
        Assert.Equal(2, game.Turn);
        Assert.Equal(new LifeScore(45, 5, 0), game.Scores[0]);
        Assert.Equal(new LifeScore(39, 0, 1), game.Scores[1]);
        while (game.CanUndo) game.Undo();
        Assert.Equal(1, game.Turn);
        Assert.All(game.Scores, s => Assert.Equal(new LifeScore(40), s));
        var duel = new LifeGame(2, 1);
        duel.Change(1, -5);
        Assert.Equal(-4, duel.Scores[1].Points);
    }
}
