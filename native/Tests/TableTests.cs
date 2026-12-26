using DeckLab.Domain;
using DeckLab.Persistence;
using Xunit;

namespace DeckLab.Tests;

public sealed class TableTests
{
    static MatchSettings Setup(int count) => new("Commander","", "Party",
        Enumerable.Range(1,count).Select(i => new Participant(i.ToString(),"",null)).ToArray(),
        40,0,1,90,30,15,true);

    [Fact]
    public void MultipleMarkersUndoOnTheCorrectPlayerAndSource()
    {
        var game = new MatchTable(Setup(8),7);
        game.Change(1,Marker.Commander,5,3);
        game.Change(1,Marker.Partner,1,3);
        game.Change(1,Marker.Commander,1,2);
        game.Change(4,Marker.Monarch,1);
        game.Change(7,Marker.Monarch,1);
        game.Change(6,Marker.Poison,-1);
        Assert.Equal(5,game.Plays.Count);
        Assert.Equal(7,game.Holder(Marker.Monarch));
        Assert.Equal(33,game.Life.Scores[1].Points);
        Assert.Equal(5,game.Value(1,Marker.Commander,3));
        game.Undo();
        Assert.Equal(4,game.Holder(Marker.Monarch));
        game.Undo();
        Assert.Equal(-1,game.Holder(Marker.Monarch));
        game.Undo();
        Assert.Equal(34,game.Life.Scores[1].Points);
        Assert.Equal(1,game.Value(1,Marker.Partner,3));
        Assert.Equal(0,game.Value(1,Marker.Commander,2));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MatchTable(Setup(9),0));
    }

    [Fact]
    public void SavedRoundResumesWithClocksActiveSeatAndUndo()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            GameJournal Open() => new(Path.Combine(dir.FullName,"test.db"));
            var game = new MatchTable(Setup(3),2);
            game.Tick(12000);
            game.Change(1,Marker.Life,-5);
            game.Next();
            game.Tick(3200);
            game.Change(0,Marker.Energy,5);
            Open().Save(game.Snapshot());
            var resumed = new MatchTable(Open().Resume()!);
            Assert.Equal(0,resumed.Active);
            Assert.Equal(3200,resumed.TimeFor(0));
            Assert.Equal(12000,resumed.TimeFor(2));
            Assert.Equal(5,resumed.Value(0,Marker.Energy));
            resumed.Undo();
            resumed.Undo();
            Assert.Equal(2,resumed.Active);
            Assert.Equal(15200,resumed.TimeFor(2));
            Assert.Equal(35,resumed.Life.Scores[1].Points);
            var (first,second) = resumed.Finish(0,DateTimeOffset.UtcNow);
            Open().Save(second!.Snapshot(),first);
            Assert.Equal(40,second.Life.Scores[1].Points);
            Assert.Equal(0,second.Active);
            Assert.Equal(1,Open().Resume()!.Wins[0]);
            var (last,more) = second.Finish(0,DateTimeOffset.UtcNow);
            Assert.Null(more);
            Open().Save(null,last);
            Open().Save(null,last);
            Assert.Null(Open().Resume());
            Assert.Equal(2,Open().History().Count);
            Assert.False(Open().RemoveFinished(game.Snapshot()));
            Assert.True(Open().RemoveFinished(first));
            Assert.False(Open().RemoveFinished(first));
            Assert.Equal(last.Number,Assert.Single(Open().History()).Number);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); dir.Delete(true); }
    }
}
