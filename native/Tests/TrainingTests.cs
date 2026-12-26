using DeckLab.Domain;
using DeckLab.Persistence;
using System.Text.Json;
using Xunit;
using static DeckLab.Domain.PlayZone;

namespace DeckLab.Tests;

public class TrainingTests
{
    static DeckLine Line(string name,int n=60,DeckZone zone=DeckZone.Main)=>new(name,n,"","","nonfoil",zone);
    static OracleCard Unit(string name,string mana="",int power=2,int toughness=2,params string[] keywords)=>
        new(name,"Creature","",mana==""?0:1,mana==""?"{0}":mana,"","",false,[],Power:power,Toughness:toughness,Keywords:keywords);
    static OracleCard Forest=>new("Forest","Basic Land — Forest","",0,"","G","G",false,[]);
    static TrainingMatch Game(OracleCard you,OracleCard bot,bool first=true,bool series=false)=>
        new(new("Player","",[Line(you.Name)]),new("Other","",[Line(bot.Name)]),
            new Dictionary<string,OracleCard>{{you.Name,you},{bot.Name,bot}},20,series,first);

    static void Reach(TrainingMatch m,DuelStep step,int minTurn=1)
    {
        for(int i=0;i<150 && (m.Turn<minTurn || m.Step!=step || m.StackItems.Count!=0);i++)
        {
            if(m.Choice==Decision.Discard) m.Discard(m.You.Hand.Last().Id);
            else Assert.Empty(m.Advance());
        }
        Assert.Equal(step,m.Step);
    }

    [Fact]
    public void CatalogKeepsQuantitiesAndCommanderSeparate()
    {
        var all=TrainingLibrary.Included;
        Assert.Equal(102,all.Count(x=>x.Source=="Moxfield"));
        Assert.Equal(5,all.Count(x=>x.Source=="SCD"));
        Assert.Equal(6,all.Count(x=>x.Fits(false)));
        Assert.All(all,d=>Assert.True(d.Fits(d.Source is "SCD" or "Moxfield"),d.Name));
        Assert.All(all.Where(x=>x.Leaders>0),d=>Assert.False(d.Fits(false)));
    }
    [Fact]
    public void ReadOnlyPublicFormats()
    {
        using var json=JsonDocument.Parse("""
            {"name":"Test","format":"modern","visibility":"public","boards":{
            "mainboard":{"cards":{"abc":{"quantity":60,"card":{"name":"Forest"}}}}}}
            """);
        Assert.Equal(60,TrainingLibrary.FromPublic(json.RootElement,"modern")!.Main);
        Assert.Null(TrainingLibrary.FromPublic(json.RootElement,"commander"));
        using var data=new MemoryStream("""{"Incomplete":{"mainboard":["Forest"],"commanders":["Leader"]}}"""u8.ToArray());
        Assert.Empty(TrainingLibrary.PublicArchive(data));
    }
    [Fact]
    public void OpeningManaAndSecondPlayerDraw()
    {
        var g=Game(Forest,Unit("Rival"),false);
        g.Redraw();
        Assert.Equal(1,g.Owed);
        Assert.NotEmpty(g.Advance());
        Assert.Equal("",g.Bottom(g.You.In(Hand)[0]));
        g.Advance();
        Reach(g,DuelStep.Main,2);
        Assert.Equal(7,g.You.Hand.Count);
        Assert.Equal(1,g.You.Turn);
        Assert.NotEmpty(g.Bot.Battlefield);
        Assert.Empty(g.Cast(g.You.In(Hand)[0],.2,.8));
        Assert.Equal("LandUsed",g.Cast(g.You.In(Hand)[0],.4,.8));
        var p=Game(Unit("Elf","{G}"),Forest);
        p.Advance();
        Assert.Equal("NeedMana",p.Cast(p.You.In(Hand)[0],.5,.5));
        Assert.Empty(p.You.Battlefield);
    }
    [Fact]
    public void CombatTakesTurnsAndHandlesFlyingAndSummoning()
    {
        var g=Game(Unit("Guard"),Unit("Flyer","",1,1,"Flying"));
        g.Advance();
        var first=g.You.In(Hand)[0];
        g.Cast(first,0,0);
        Reach(g,DuelStep.Attack);
        Assert.NotEmpty(g.ToggleAttack(first));
        Reach(g,DuelStep.Main,3);
        Assert.Equal(2,g.You.Turn);
        Assert.Equal(7,g.You.Hand.Count);
        Assert.Single(g.You.Battlefield);
        Reach(g,DuelStep.Block,4);
        Assert.Equal(DuelStep.Block,g.Step);
        Assert.NotEmpty(g.Attackers);
        Assert.Equal("BadBlock",g.Block(g.Attackers.First(),first));
        int n=g.Attackers.Count;
        g.Advance();
        Assert.Equal(20-n,g.You.Life);
        Assert.Equal(3,g.You.Turn);
    }
    [Fact]
    public void ReachStopsOneFlyerAndKillsIt()
    {
        var g=Game(Unit("Guard","",3,3,"Reach"),Unit("Flyer","",1,1,"Flying"));
        g.Advance();var first=g.You.In(Hand)[0];g.Cast(first,0,0);
        Reach(g,DuelStep.Block,4);
        Assert.Empty(g.Block(g.Attackers.First(),first));
        int n=g.Attackers.Count;
        g.Advance();
        Assert.Equal(21-n,g.You.Life);
        Assert.Single(g.Bot.In(Graveyard));
    }
    [Fact]
    public void SeriesStopsAtTwoAndResetsHands()
    {
        var g=Game(Unit("Runner","",20,1,"Haste"),Forest,true,true);
        for(int round=1;round<=2;round++)
        {
            g.Advance();
            var card=g.You.In(Hand)[0];
            g.Cast(card,0,0);Reach(g,DuelStep.Attack);
            Assert.Empty(g.ToggleAttack(card));
            g.Advance();
            Assert.Equal(DuelStep.Result,g.Step);
            Assert.Equal(round,g.Wins);
            g.Again(true);
            Assert.Equal(round==2,g.Complete);
            if(round==1) Assert.Equal(7,g.You.Hand.Count);
        }
        Assert.Equal(2,g.GameNumber);
    }

    [Fact]
    public void SideboardSwapsOneCopyForTheNextGameOnly()
    {
        var player=new TrainingDeck("A","",[Line("Forest"),Line("Bear",3,DeckZone.Sideboard)]);
        var match=new TrainingMatch(player,new("B","",[Line("Forest")]),
            new Dictionary<string,OracleCard>{{"Forest",Forest},{"Bear",Unit("Bear")}},20,true,true);
        Assert.False(match.Swap("Forest","Bear"));
        match.Concede();
        Assert.True(match.Swap("Forest","Bear"));
        Assert.Equal(60,match.Player.Main);
        match.Again(true);
        Assert.Equal(3,match.You.In(Reserve).Length);
        Assert.Single(match.You.In(Library).Concat(match.You.In(Hand)),c=>c.Copy.Name=="Bear");
        Assert.Equal(60,player.Lines.First().Quantity);
        Assert.Equal(3,player.Lines.Last().Quantity);
    }

    [Fact]
    public void DinaPaysTapsGrowsAndDrawsOnlyOnce()
    {
        const string name=TrainingMatch.Brewer;
        var list=new TrainingDeck("D","",[Line("Forest",99),Line(name,1,DeckZone.Commander)]);
        var g=new TrainingMatch(list,list,new Dictionary<string,OracleCard>{{"Forest",Forest},{name,Unit(name) with {Text="Whenever you sacrifice a creature, draw a card. This ability triggers only once each turn.\n{2}, {T}, Sacrifice another creature: You gain X life and put X +1/+1 counters on target creature you control, where X is the sacrificed creature's power."}}},40,false,true);
        g.Advance();
        var dina=g.You.In(Command).Single();
        Assert.Empty(g.Cast(dina,0,0));
        Assert.Equal(2,g.Tax(dina));
        g.Advance();g.Cast(g.You.In(Hand)[0],0,0);
        Reach(g,DuelStep.Main,3);
        g.Cast(g.You.In(Hand)[0],1,0);
        int hand=g.You.Hand.Count;
        g.You.CreateToken("Saproling 1/1",0,0);
        g.You.CreateToken("Saproling 1/1",0,0);
        var tokens=g.You.In(Field).Where(c=>c.Token).ToArray();
        Assert.Empty(g.Sacrifice(g.You,tokens[0].Id,dina.Id,dina.Id));
        g.Advance();g.Advance();
        Assert.True(g.You.Find(dina.Id)!.Tapped);
        Assert.Equal(1,g.You.Find(dina.Id)!.Counters);
        Assert.Equal(41,g.You.Life);
        Assert.All(g.You.In(Field).Where(g.IsLand),c=>Assert.True(c.Tapped));
        Assert.NotEmpty(g.Sacrifice(g.You,tokens[1].Id));
        Assert.Equal(hand+1,g.You.Hand.Count);
    }

    [Fact]
    public async Task DinaPlaysAgainstRealPreconsWithLocalOracle()
    {
        if(Environment.GetEnvironmentVariable("REPLENISH_FIXTURES") is not {} dir) return;
        var data=new AnalysisSources(dir);
        Assert.True(await data.Load(false,default,true));
        var lines=ListImport.Parse(await File.ReadAllTextAsync(Directory.GetFiles(dir,"*MoxField*.txt").First())).Lines;
        lines[0]=lines[0] with { Zone=DeckZone.Commander };
        TrainingDeck dina=new("Dina","",lines);
        Assert.Empty(dina.Missing(data.Cards));
        Assert.Contains(TrainingLibrary.Included,x=>x.Source=="Moxfield" && x.Missing(data.Cards).Length==0);
        Assert.True(data.Cards.ContainsKey("Mox Diamond"));
        Assert.Equal(1,data.Cards["Blood Artist"].Toughness);
        foreach(var d in TrainingLibrary.Included.Where(x=>x.Source!="Moxfield"))
        {
            Assert.Empty(d.Missing(data.Cards));
            var m=new TrainingMatch(d.Leaders>0?dina:d,d,data.Cards,d.Leaders>0?40:20,false,true);
            if(d.Leaders>0)
            {
                Assert.Equal(92,m.You.Remaining);
                Assert.Equal(8,m.You.In(Reserve).Length);
                Assert.Single(m.Bot.In(Command));
            }
            for(int i=0;i<4000 && !m.Complete;i++)
            {
                if(m.Choice==Decision.Assistance) m.Assist();
                else if(m.Choice==Decision.GraveTarget) m.ChooseGraveyard(false);
                else if(m.Choice==Decision.MayReturn) m.MayReturn(true);
                else if(m.Choice==Decision.Library) m.LibraryDraw(false);
                else if(m.Choice==Decision.OptionalSacrifice) m.OfferPermanent(null);
                else if(m.Choice==Decision.SearchOffer) m.AcceptSearch(true);
                else if(m.Choice==Decision.Search) m.ChooseSearch(m.SearchOptions.FirstOrDefault()?.Id);
                else if(m.Choice==Decision.CounterPayment) m.CounterPay(true);
                else if(m.Choice==Decision.Inspect) m.Arrange(m.Inspected.Select(c=>c.Id).ToArray(),[]);
                else if(m.Choice==Decision.ProgramMode) m.SelectProgramMode(m.TriggerModes.First());
                else if(m.Choice==Decision.Proliferate) m.Proliferate();
                else if(m.Choice==Decision.ProgramTarget) m.SelectProgramTarget(m.ProgramTargets(true,m.AwaitingTarget!.Effect.Plan!).First().Id);
                else if(m.Choice==Decision.ProgramOption) m.AcceptProgram(true);
                else if(m.Choice==Decision.Review) m.Acknowledge();
                else if(m.Choice==Decision.Order) m.OrderTriggers(Enumerable.Range(0,m.OrderOptions.Length).ToArray());
                else if(m.Choice==Decision.RecoverTarget) m.ChooseRecovery(m.You.In(Graveyard).First(m.Creature).Id);
                else if(m.Choice==Decision.RecoverPay) m.Recover(false);
                else if(m.Choice==Decision.Commander) m.ReturnCommander(true);
                else if(m.Choice==Decision.Discard) m.Discard(m.You.Hand[0].Id);
                else if(m.Choice==Decision.Artist) m.ArtistTarget(false);
                else m.Advance();
            }
            Assert.True(m.Complete,d.Name);
            Assert.Contains(m.Log,e=>e.Key=="BotPlay");
        }
    }
}
