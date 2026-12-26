using DeckLab.Domain;
using Xunit;

namespace DeckLab.Tests;

public class RemovalTests
{
    static PlannedCard Row(string name,int count,DeckZone zone=DeckZone.Main)=>
        new(new(name,count,"","","nonfoil",zone),null,0);
    static string Box(Copy c)=>"Verte";

    [Fact]
    public void RemovingReserveThenOneCopyUsesStableSlotsAndKeepsAllPhysicalCards()
    {
        using var tmp=new Demo();
        var pc=tmp.Open("pc");
        var id=Guid.NewGuid();
        PlannedCard[] list=[Row("Dina",1,DeckZone.Commander),Row("B",8,DeckZone.Sideboard),Row("A",97),Row("B",2)];
        pc.RecordBatch(DeckFiling.Prepare(new(id,"Dina"),list,[],true,true,true).Actions);
        pc.RecordBatch(DeckChanges.RemoveRows(pc.Snapshot(),id,new(){{1,8}},Box));
        var view=pc.Snapshot();
        Assert.Equal(108,view.Copies.Count);
        Assert.Equal(100,view.Copies.Count(c=>c.Latest.Deck==id));
        Assert.Equal(8,view.Copies.Count(c=>c.Latest.Name=="Verte" && !c.Decks.Any() && c.Name=="B"));
        Assert.Equal(100,CollectionBrowser.Plans(view).Single().Count);
        Assert.Equal(92,new PracticeTable(view,id).Remaining);
        pc.RecordBatch(DeckChanges.RemoveRows(view,id,new(){{2,1}},Box));
        var peer=tmp.Open("peer");
        peer.Apply(pc.ReadAfter([],1000));
        var edited=peer.Snapshot();
        Assert.Equal(new[]{0,2,3},edited.ListSlots[id]);
        Assert.Equal(new[]{1,97,1},edited.Lists[id].Select(l=>l.Quantity));
        Assert.Equal(99,edited.Copies.Count(c=>c.Decks.Any()));
        Assert.Equal(108,edited.Copies.Count);
        pc.RecordBatch(DeckChanges.RemoveRows(edited,id,new(){{0,1},{1,97},{2,1}},Box));
        Assert.Empty(pc.Snapshot().Lists[id]);
        Assert.Empty(new PracticeTable(pc.Snapshot(),id).Hand);
    }

    [Fact]
    public void DetachPreservesOtherDeckAndCanBeReversedWithAnExplicitLink()
    {
        using var tmp=new Demo();
        var pc=tmp.Open("pc");
        var a=Demo.AddDeck(pc,"Alpha");
        var b=Demo.AddDeck(pc,"Bravo");
        var copy=Demo.AddCopy(pc);
        pc.RecordBatch([new(ActionKind.Link,copy,Deck:a),new(ActionKind.Link,copy,Deck:b),
            new(ActionKind.Move,copy,Deck:b),new(ActionKind.SetFormat,a,"Modern")]);
        var v=pc.Snapshot();
        pc.RecordBatch(DeckChanges.Unlink(v.Decks.First(d=>d.Id==a),v.Copies.Single(),Box));
        var detached=pc.Snapshot().Copies.Single();
        Assert.Equal(b,detached.Latest.Deck);
        Assert.Equal(b,detached.Decks.Single().Id);
        pc.Record(new(ActionKind.Link,copy,Deck:a));
        Assert.True(pc.Snapshot().Copies.Single().Shared);
        pc.RecordBatch(DeckChanges.RemoveDeck(pc.Snapshot(),b,Box));
        var result=pc.Snapshot();
        Assert.Equal("Modern",result.Decks.Single().Format);
        Assert.Equal(a,result.Copies.Single().Decks.Single().Id);
        Assert.Equal("Verte",result.Copies.Single().Latest.Name);
    }

    [Fact]
    public void RemovingOnePhysicalCopyKeepsListAndRetiringDeckKeepsRemainingCopiesOnPeer()
    {
        using var tmp=new Demo();
        var pc=tmp.Open("pc");
        var id=Guid.NewGuid();
        pc.RecordBatch(DeckFiling.Prepare(new(id,"Dina"),[Row("A",2)],[],true,true,true).Actions);
        pc.Record(new(ActionKind.RemoveCopy,pc.Snapshot().Copies.First().Id));
        Assert.Equal(2,pc.Snapshot().Lists[id].Single().Quantity);
        pc.RecordBatch(DeckChanges.RemoveDeck(pc.Snapshot(),id,Box));
        var peer=tmp.Open("peer");
        peer.Apply(pc.ReadAfter([],100));
        var v=peer.Snapshot();
        Assert.Empty(v.Decks);
        Assert.Empty(v.Lists);
        Assert.Empty(v.Copies.Single().Decks);
        Assert.Null(v.Copies.Single().Latest.Deck);
    }
}
