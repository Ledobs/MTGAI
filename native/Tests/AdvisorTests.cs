using DeckLab.Domain;
using Xunit;

namespace DeckLab.Tests;

public class AdvisorTests
{
    static PlannedCard P(string name,DeckZone zone=DeckZone.Main,int qty=1)=>new(new(name,qty,"","","nonfoil",zone),null,0);
    static OracleCard A(string name,string text="",string color="G",string status="legal")=>
        new(name,"Creature",text,2,"{G}",color,"",false,new(){{"commander",status}});

    [Fact]
    public void FileSavedDeckOnceIncludingOptionalSideAndSync()
    {
        using var tmp=new Demo();
        var db=tmp.Open("pc");
        var deck=new Deck(Guid.NewGuid(),"Dina");
        PlannedCard[] list=[P("Dina",DeckZone.Commander),P("A",qty:2),P("B",DeckZone.Sideboard),P("C",DeckZone.Maybe)];
        db.RecordBatch(DeckFiling.Prepare(deck,list,[],true,false,true).Actions);
        Assert.Empty(db.Snapshot().Copies);
        var id=Guid.NewGuid();
        db.Record(new(ActionKind.AddCopy,id,"A","Cartable"));
        DeckFiling Plan(bool side)=>DeckFiling.Prepare(deck,list,db.Snapshot().Copies,false,true,side);
        var plan=Plan(false);
        Assert.Equal(1,plan.Moved);
        Assert.Equal(2,plan.Created);
        db.RecordBatch(plan.Actions);
        Assert.Empty(Plan(false).Actions);
        db.RecordBatch(Plan(true).Actions);
        Assert.Empty(Plan(true).Actions);
        var other=tmp.Open("peer");
        other.Apply(db.ReadAfter([],100));
        var view=other.Snapshot();
        Assert.Equal(4,view.Copies.Count);
        Assert.All(view.Copies,c=>Assert.Equal(deck.Id,c.Latest.Deck));
        Assert.Equal(4,Assert.Single(CollectionBrowser.Locations(view)).Count);
    }

    [Fact]
    public void ImportWithFoilDoesNotDisplaceSharedCopyAndRollsBackOnError()
    {
        using var tmp=new Demo();
        var db=tmp.Open("pc");
        var other=Demo.AddDeck(db,"Autre");
        var id=Guid.NewGuid();
        db.Record(new(ActionKind.AddCopy,id,"A","Cartable"));
        db.Record(new(ActionKind.Link,id,Deck:other));
        db.Record(new(ActionKind.Move,id,Deck:other));
        var deck=new Deck(Guid.NewGuid(),"Dina");
        var print=new Printing(Guid.NewGuid(),"A","ONS","Onslaught","5","en",["foil"],null,2,null,null,null,null);
        PlannedCard[] list=[P("A"),new(new("A",1,"ONS","5","foil",DeckZone.Main),print,0)];
        var batch=DeckFiling.Prepare(deck,list,db.Snapshot().Copies,true,true,false);
        Assert.Equal(1,batch.Shared);
        Assert.Equal(1,batch.Created);
        Assert.Throws<InvalidDataException>(()=>db.RecordBatch([..batch.Actions,new(ActionKind.AddCopy,Guid.Empty)]));
        Assert.Single(db.Snapshot().Decks);
        db.RecordBatch(batch.Actions);
        Assert.Equal(other,db.Snapshot().Copies.Single(x=>x.Id==id).Latest.Deck);
        Assert.Equal("foil",db.Snapshot().Copies.Single(x=>x.Id!=id).Printing?.Finish);
        Assert.Empty(DeckFiling.Prepare(deck,list,db.Snapshot().Copies,false,true,false).Actions);
    }

    [Theory]
    [InlineData("A",2)]
    [InlineData("Demonic Tutor",3)]
    [InlineData("Chrome Mox",4)]
    [InlineData("Mox Diamond",4)]
    [InlineData("Armageddon",5)]
    public void CommanderFloorExcludesSideboard(string name,int level)
    {
        var cards=new[]{A("C"),A(name,name=="Armageddon"?"Destroy all lands.":"")}.ToDictionary(c=>c.Name);
        var r=new DeckStudy([P("C",DeckZone.Commander),P(name),P("Ancient Tomb",DeckZone.Sideboard)],cards,[],[]);
        Assert.Equal(level,DeckPower.Evaluate(r).Bracket);
    }

    [Theory]
    [InlineData(3,0,3)]
    [InlineData(4,0,4)]
    [InlineData(6,0,4)]
    [InlineData(7,0,5)]
    [InlineData(3,3,4)]
    [InlineData(0,4,5)]
    public void OnlyCommanderGameChangersAndFastManaAffectLimits(int normal,int fast,int expected)
    {
        string[] regular=["Demonic Tutor","Worldly Tutor","Vampiric Tutor","Natural Order","Enlightened Tutor","Entomb","Gamble"];
        string[] accelerants=["Mox Amber","Gaea's Cradle","Chrome Mox","Ancient Tomb"];
        var names=regular.Take(normal).Concat(accelerants.Take(fast)).ToArray();
        var cards=names.Append("C").ToDictionary(n=>n,n=>A(n));
        var r=new DeckStudy(names.Select(n=>P(n)).Append(P("C",DeckZone.Commander)),cards,[],[]);
        Assert.Equal(expected,DeckPower.Evaluate(r).Bracket);
    }

    [Fact]
    public void SearchReplacementPreservesTutorRoleEvenWithTemptingCombos()
    {
        const string search="Search your library for a card, put that card into your hand, then shuffle.";
        var cards=new[]{A("C"),A("Cut",search),A("Tutor",search),A("Land search","Search your library for a basic land card."),
            A("Token maker","Create a Treasure token.")}.ToDictionary(c=>c.Name);
        Recipe combo=new("1",[new("C",1,false,"B"),new("Token maker",1,false,"B")],"G","","Infinite mana","",1);
        var study=new DeckStudy([P("C",DeckZone.Commander),P("Cut")],cards,[combo],[]);
        var choice=new DeckAdvisor(cards.Values).Recommend(study,study.Cards.Last(),"commander",new Dictionary<string,Offer>());
        Assert.Equal("Tutor",choice.Best?.Card.Name);
    }

    [Fact]
    public void GenericSlotsCannotInflateScoreAndPairsRaiseBracket()
    {
        var cards=new[]{A("C"),A("A")}.ToDictionary(c=>c.Name);
        Recipe combo=new("1",[new("C",1,false,"B"),new("A",1,false,"B")],"G","","Infinite mana","",1);
        var r=new DeckStudy([P("C",DeckZone.Commander),P("A")],cards,[combo,combo with {Slots=["Any token"]}],[]);
        Assert.Single(r.OpenRecipes);
        Assert.Single(r.Combos);
        Assert.Equal(4,DeckPower.Evaluate(r).Bracket);
        Assert.Equal(4,DeckPower.Evaluate(r).Combos);
    }

    [Fact]
    public void AdviceExcludesBansAndOffColorUsesStockAndCountsLostCombos()
    {
        var cards=new[]{A("C"),A("Cut","Draw a card."),A("Best","Draw a card."),A("Spare","Draw a card."),
            A("Blue","Draw a card.","U"),A("Banned","Draw a card.","G","banned")}.ToDictionary(c=>c.Name);
        Recipe Combo(string a,string b)=>new(a+b,[new(a,1,false,"B"),new(b,1,false,"B")],"G","","Infinite mana","",1);
        var advisor=new DeckAdvisor(cards.Values);
        var study=new DeckStudy([P("C",DeckZone.Commander),P("Cut")],cards,
            [Combo("C","Best"),Combo("C","Cut"),Combo("Cut","Best"),Combo("C","Banned"),Combo("C","Blue")],
            [new Copy(Guid.NewGuid(),"Spare","","",[],[])]);
        var cut=study.Cards.Last();
        var advice=advisor.Recommend(study,cut,"commander",new Dictionary<string,Offer>{{"Best",new(300,"A","1","foil")}});
        Assert.Equal(2,advice.Evaluated);
        Assert.Equal("Best",advice.Best?.Card.Name);
        Assert.Equal(1,advice.Best?.Gains);
        Assert.Equal(1,advice.Best?.Losses);
        Assert.Equal(0L,advice.Budget?.Cost);
        var unknown=advisor.Recommend(study,cut,"commander",new Dictionary<string,Offer>());
        Assert.Null(unknown.Best!.Cost);
        Assert.Null(unknown.Budget);
        Assert.Equal("Spare",unknown.Owned?.Card.Name);
    }
}
