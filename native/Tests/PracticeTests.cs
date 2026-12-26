using DeckLab.Domain;
using Xunit;
namespace DeckLab.Tests;

public class PracticeTests
{
    static PracticeTable Table()
    {
        var id=Guid.NewGuid();
        DeckLine Line(string title,int count,DeckZone zone)=>new(title,count,"","","nonfoil",zone);
        var view=new Snapshot([],[],0,null){Lists=new Dictionary<Guid,DeckLine[]>{[id]=[
            Line("Dina",1,DeckZone.Commander), Line("Ayara",1,DeckZone.Main),Line("Beledros",1,DeckZone.Main),
            Line("Forest",97,DeckZone.Main),Line("Other",8,DeckZone.Sideboard),Line("Maybe",1,DeckZone.Maybe)]}};
        return new(view,id);
    }

    [Fact]
    public void CommanderAndReserveNeverEnterOpeningHands()
    {
        var t=Table();
        var commander=Assert.Single(t.In(PlayZone.Command));
        Assert.Equal("Dina",commander.Copy.Name);
        Assert.Equal(40,t.Life);
        Assert.Equal(8,t.In(PlayZone.Reserve).Length);
        t.Mulligan();
        Assert.Equal(1,t.Mulligans);
        Assert.Equal(7,t.Hand.Count);
        Assert.Equal(92,t.Remaining);
        Assert.Equal(new[]{"Ayara","Beledros"},t.Hand.Concat(t.In(PlayZone.Library).Select(c=>c.Copy))
            .Where(c=>c.Name!="Forest").Select(c=>c.Name).Order().ToArray());
        Assert.DoesNotContain(t.Hand,c=>c.Name is "Dina" or "Maybe" or "Other");
        t.Move(t.Hand.First().Id,PlayZone.Command);
        Assert.Single(t.In(PlayZone.Command));
        t.Move(commander.Id,PlayZone.Field,.5,.7);
        t.Change(commander.Id,tap:true,counters:3);
        t.Move(commander.Id,PlayZone.Field,.2,1.2);
        Assert.Equal(1,t.Find(commander.Id)!.Y);
        Assert.True(t.Find(commander.Id)!.Tapped);
        t.NextTurn();
        Assert.Equal(2,t.Turn);
        Assert.False(t.Find(commander.Id)!.Tapped);
        Assert.Equal(8,t.Hand.Count);
        t.Undo();
        Assert.Equal(1,t.Turn);
        Assert.True(t.Find(commander.Id)!.Tapped);
        Assert.Equal(7,t.Hand.Count);
        t.Redo();
        t.Move(commander.Id,PlayZone.Graveyard);
        Assert.Equal(0,t.Find(commander.Id)!.Counters);
        t.Move(commander.Id,PlayZone.Command);
        Assert.Equal(commander,Assert.Single(t.In(PlayZone.Command)));
    }

    [Fact]
    public void TappedPermanentCanSkipUntapAndLeavesItsMarkersBehind()
    {
        var t=Table();
        var id=t.Hand.First().Id;
        t.Move(id,PlayZone.Field,tapped:true);
        t.Change(id,counters:1,freeze:true);
        t.NextTurn();
        Assert.True(t.Find(id)!.Tapped);
        Assert.False(t.CanMulligan);
        t.Move(id,PlayZone.Exile);
        Assert.False(t.Find(id)!.Frozen);
        Assert.False(t.Find(id)!.Tapped);
        Assert.Equal(0,t.Find(id)!.Counters);
        t.Undo();
        Assert.True(t.Find(id)!.Frozen);
        t.Change(id,freeze:true);
        t.NextTurn();
        Assert.False(t.Find(id)!.Tapped);
        Assert.Equal(1,t.Find(id)!.Counters);
    }

    [Fact]
    public void LibraryOrderUndoBranchAndTokens()
    {
        var t=Table();
        var card=t.Hand[0];
        t.Move(card.Id,PlayZone.Library,bottom:true);
        Assert.Equal(card,t.In(PlayZone.Library).Last().Copy);
        t.Shuffle();
        t.Undo();
        Assert.Equal(card,t.In(PlayZone.Library).Last().Copy);
        t.Move(card.Id,PlayZone.Library);
        Assert.False(t.CanRedo);
        Assert.True(t.Draw());
        Assert.Equal(card,t.Hand.Last());
        t.Move(card.Id,PlayZone.Hand,handIndex:0);
        Assert.Equal(card,t.Hand[0]);
        t.CreateToken(card.Name,.4,.2,card);
        var token=t.In(PlayZone.Field).Single();
        Assert.NotEqual(card.Id,token.Id);
        t.Move(token.Id,PlayZone.Exile);
        Assert.Null(t.Find(token.Id));
        t.Adjust(-5,2,1);
        Assert.Equal((35,2,1),(t.Life,t.Poison,t.Energy));
        Assert.Equal(108,Enum.GetValues<PlayZone>().SelectMany(z=>t.In(z)).DistinctBy(c=>c.Id).Count());
    }
}
