using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;

public class ResolutionTests
{
    static DeckLine Row(string name,int n=1,DeckZone z=DeckZone.Main)=>new(name,n,"","","nonfoil",z);
    const string LibraryText="At the beginning of your draw step, you may draw two additional cards. If you do, choose two cards in your hand drawn this turn. For each of those cards, pay 4 life or put the card on top of your library.";
    const string DinaText="Whenever you sacrifice a creature, draw a card. This ability triggers only once each turn.\n{2}, {T}, Sacrifice another creature: You gain X life and put X +1/+1 counters on target creature you control, where X is the sacrificed creature's power.";
    static OracleCard Card(string name,string text="",string cost="{0}",string type="Creature",params string[] keywords)=>
        new(name,type,text,0,cost,"","",false,[],Power:2,Toughness:2,Keywords:keywords);
    static readonly OracleCard[] Cards=[
        Card("Sylvan Library",LibraryText,"{1}{G}","Enchantment"),
        Card("Arena","At the beginning of your upkeep, you draw a card and lose 1 life.","{1}{B}{B}","Enchantment"),
        Card("Portal","If a player would draw a card, that player skips that draw instead.","{8}","Artifact"),
        Card("Rog","First strike, menace, trample\nPartner","{0}","Legendary Creature","First strike","Menace","Trample"),
        Card("Silas","Deathtouch\nPartner","{1}{U}{B}","Legendary Creature","Partner","Deathtouch"),
        Card("Destroy","Destroy target enchantment.","{0}","Instant"),
        Card("Counterspell","Counter target spell.","{0}","Instant"),
        Card("Draw","Draw a card.","{0}","Instant"),
        Card("A"),Card("B"),Card("C"),Card("D"),Card("Old"),Card("Blue","","{U}"),Card("Missing","",""),
        Card("Swamp","","","Basic Land — Swamp") with {Produces="B",Identity="B"},
        Card("Culling the Weak","As an additional cost to cast this spell, sacrifice a creature.\nAdd {B}{B}{B}{B}.","{B}","Instant"),
        Card("Mortality Spear","This spell costs {2} less to cast if you gained life this turn.\nDestroy target nonland permanent.","{2}{B}{G}","Instant"),
        Card("Deadly Rollick","If you control a commander, you may cast this spell without paying its mana cost.\nExile target creature.","{3}{B}","Instant"),
        Card("Bear","","{1}{G}"),Card("Elf","","{1}{G}"),Card(TrainingMatch.Brewer,DinaText),
        Card("Forest","","","Basic Land — Forest") with {Produces="G",Identity="G"},
        Card("Marauding Blight-Priest","Whenever you gain life, each opponent loses 1 life.")];
    static TrainingMatch Table(bool first=true,bool strict=false)
    {
        var d=new TrainingDeck("A","",[Row("Forest",60),..Cards.Where(c=>c.Name!="Forest").Select(c=>Row(c.Name))]);
        var other=new TrainingDeck("B","",[Row("Forest",60)]);
        var m=new TrainingMatch(d,other,Cards.ToDictionary(c=>c.Name),40,false,first,52080,strict);
        var t=m.You;
        foreach(var c in t.In(Hand)) t.Move(c.Id,Library,bottom:true);
        Place(t,"Old",Hand);
        foreach(var name in new[]{"D","C","B","A"}) Place(t,name,Library);
        return m;
    }
    static PlayCard Place(PracticeTable t,string name,PlayZone z)
    {
        var c=t.In(Library).First(p=>p.Copy.Name==name);
        t.Move(c.Id,z);
        return t.Find(c.Id)!;
    }
    static void Until(TrainingMatch m,Func<bool> done)
    {
        for(int i=0;i<60 && !done();i++) Assert.Empty(m.Advance());
        Assert.True(done(),m.Status);
    }
    static TrainingMatch Start(bool arena=false)
    {
        var m=Table();
        m.Advance();
        Place(m.You,"Forest",Field);Place(m.You,"Forest",Field);
        var lib=Place(m.You,"Sylvan Library",Hand);
        Assert.Empty(m.Cast(lib,0,0));
        Assert.Single(m.StackItems);
        Assert.DoesNotContain(m.You.In(Field),c=>c.Id==lib.Id);
        m.Advance();
        Assert.Single(m.You.Hand);
        if(arena) Place(m.You,"Arena",Field);
        Until(m,()=>m.Choice==Decision.Library);
        return m;
    }
    [Theory]
    [InlineData(0,"A",40,"BC")]
    [InlineData(1,"B",40,"AC")]
    [InlineData(2,"BC",36,"AD")]
    [InlineData(3,"ABC",32,"D")]
    public void LibraryOutcomes(int option,string hand,int life,string top)
    {
        var m=Start();
        Assert.Equal("A",m.You.Hand.Last().Name);
        Assert.Empty(m.LibraryDraw(option!=0));
        if(option!=0)
        {
            Assert.False(m.Priority);
            Assert.Equal(new[]{"A","B","C"},m.Eligible.Select(c=>c.Copy.Name));
            Assert.NotEmpty(m.Advance());
            Assert.Empty(m.LibraryKeep(new(m.Eligible[option==3?1:0].Id,option==3),new(m.Eligible[2].Id,option>=2)));
        }
        Assert.Equal(hand,string.Concat(m.You.Hand.Skip(1).Select(c=>c.Name)));
        Assert.Equal(life,m.You.Life);
        Assert.Equal(top,string.Concat(m.You.In(Library).Take(top.Length).Select(c=>c.Copy.Name)));
        Assert.DoesNotContain(m.Log,e=>e.Args.Any(v=>v.ToString() is "A" or "B" or "C"));
    }
    [Fact]
    public void UpkeepPrivateUndoAndImpossiblePayment()
    {
        var m=Start(true);
        Assert.Equal(39,m.You.Life);
        var before=m.You.In(Library);
        m.LibraryDraw(true);var shown=m.Eligible;
        Assert.Equal(4,shown.Length);
        Assert.False(m.Undo());Assert.True(m.Undo(confirmed:true));
        Assert.Equal(Decision.Library,m.Choice);Assert.Equal(before,m.You.In(Library));
        Assert.True(m.Redo());Assert.Equal(shown,m.Eligible);
        m.You.Adjust(-36);
        Assert.NotEmpty(m.LibraryKeep(new(shown[0].Id,true),new(shown[1].Id,false)));
        Assert.Equal(shown,m.Eligible);Assert.Equal(3,m.You.Life);
    }
    [Fact]
    public void ReplacementOnceOrAllAndTwoCopies()
    {
        var m=Start();Place(m.You,"Portal",Field);
        m.LibraryDraw(true);
        var one=Assert.Single(m.Eligible);
        Assert.Empty(m.LibraryKeep(new LibraryPlan(one.Id,false)));
        Assert.Equal("A",m.You.In(Library)[0].Copy.Name);
        m=Table();m.Advance();
        Place(m.You,"Portal",Field);Place(m.You,"Sylvan Library",Field);
        Until(m,()=>m.Choice==Decision.Library);
        m.LibraryDraw(true);Assert.Equal(Decision.None,m.Choice);
        m=Table();m.Advance();
        var lib=Place(m.You,"Sylvan Library",Field);
        m.You.CreateToken(lib.Copy.Name,0,0,lib.Copy);
        Until(m,()=>m.Choice==Decision.Library);
        Assert.Equal(2,m.StackItems.Count);
        m.LibraryDraw(true);
        m.LibraryKeep(new(m.Eligible[0].Id,false),new(m.Eligible[1].Id,false));
        m.Advance();m.LibraryDraw(true);
        Assert.Equal(new[]{"C","A","B"},m.Eligible.Select(c=>c.Copy.Name));
    }
    [Fact]
    public void RemovalAndResponseDraw()
    {
        var m=Table();m.Advance();
        var lib=Place(m.You,"Sylvan Library",Field);
        m.Stops.Add(DuelStep.Draw);
        Until(m,()=>m.Step==DuelStep.Draw && m.HumanTurn);
        Assert.Single(m.StackItems);
        Assert.Empty(m.Cast(Place(m.You,"Destroy",Hand),0,0,target:lib.Id));
        m.Advance();Assert.Equal(Graveyard,m.You.Find(lib.Id)!.Zone);
        Assert.Empty(m.Cast(Place(m.You,"Draw",Hand),0,0));m.Advance();
        m.Advance();m.LibraryDraw(true);Assert.Equal(4,m.Eligible.Length);
        m.LibraryKeep(new(m.Eligible[1].Id,false),new(m.Eligible[2].Id,false));
        Until(m,()=>m.Turn==5 && m.Step==DuelStep.Draw);
        Assert.Empty(m.StackItems);
    }
    [Fact]
    public void UndoCastLandBranchAndStrict()
    {
        var m=Table();m.Advance();var t=m.You;
        var a=Place(t,"Bear",Hand);var b=Place(t,"Elf",Hand);
        var land=Place(t,"Forest",Hand);Place(t,"Forest",Field);
        m.Cast(land,0,0);Assert.True(m.Undo());Assert.Equal(Hand,m.You.Find(land.Id)!.Zone);
        m.Cast(land,0,0);
        var hand=m.You.In(Hand);var field=m.You.In(Field);
        m.Cast(a,0,0);m.Advance();Assert.True(m.Undo());
        Assert.Equal(hand,m.You.In(Hand));Assert.Equal(field,m.You.In(Field));
        Assert.True(m.Redo());Assert.Equal(Field,m.You.Find(a.Id)!.Zone);
        Assert.True(m.Undo());Assert.Empty(m.Cast(b,0,0));Assert.False(m.Redo());
        Assert.Equal(Hand,m.You.Find(a.Id)!.Zone);
        m=Table(strict:true);m.Advance();
        Assert.False(m.Undo());Assert.True(m.Strict);Assert.True(m.Undo(confirmed:true));Assert.False(m.Strict);
    }
    [Fact]
    public void PartnersCostsAndHistory()
    {
        var a=new TrainingDeck("partners","",[Row("Forest",98),Row("Rog",1,DeckZone.Commander),Row("Silas",1,DeckZone.Commander)]);
        var m=new TrainingMatch(a,a,Cards.ToDictionary(c=>c.Name),40,false,true,52080);
        var t=m.You;
        Assert.Empty(t.Battlefield);Assert.Empty(m.Bot.Battlefield);Assert.Equal(2,m.Bot.In(Command).Length);
        var rog=t.In(Command)[0];var silas=t.In(Command)[1];m.Advance();
        Assert.Equal("NeedMana",m.Cast(silas,0,0));Assert.Contains("903.8",m.Log[^1].Rule);
        Assert.Empty(m.Cast(rog,0,0));Assert.Contains("107.4d",m.Log[^1].Rule);m.Advance();
        t.Move(rog.Id,Command);
        Assert.Equal("NeedMana",m.Cast(rog,0,0));Assert.Equal(0,m.Tax(silas));
        foreach(var land in t.In(Hand).Take(3)) t.Move(land.Id,Field);
        Assert.Equal("NeedMana",m.Cast(silas,0,0));Assert.Empty(m.Cast(rog,0,0));
        Assert.Equal(2,t.In(Field).Count(c=>c.Tapped));
        Assert.Equal(4,m.Tax(rog));Assert.True(m.Undo());Assert.Equal(2,m.Tax(rog));
    }
    [Fact]
    public void DinaAndPriest()
    {
        var m=Table();m.Advance();var t=m.You;
        var dina=Place(t,TrainingMatch.Brewer,Field);Place(t,"Marauding Blight-Priest",Field);
        Place(t,"Forest",Field);Place(t,"Forest",Field);t.CreateToken("Saproling 1/1",0,0);
        var victim=t.In(Field)[^1];var before=t.In(Field);
        Assert.Empty(m.Sacrifice(t,victim.Id,dina.Id,dina.Id));
        Assert.Equal(2,m.StackItems.Count);m.Advance();Assert.Equal(2,t.Hand.Count);
        m.Advance();m.Advance();Assert.Equal(41,t.Life);Assert.Equal(39,m.Bot.Life);
        Assert.Equal(1,t.Find(dina.Id)!.Counters);
        Assert.True(m.Undo(m.Before(dina.Id),true));Assert.Equal(before,m.You.In(Field));Assert.Single(m.You.Hand);
    }

    [Fact]
    public void MultipleBlocksMenaceAndTrampleFirstStrike()
    {
        var d=new TrainingDeck("combat","",[Row("Forest",58),Row("Rog"),Row("Silas")]);
        var m=new TrainingMatch(d,d,Cards.ToDictionary(c=>c.Name),40,false,false,4);
        var rog=m.Bot.In(Hand).Concat(m.Bot.In(Library)).Single(c=>c.Copy.Name=="Rog");
        m.Bot.Move(rog.Id,Field);m.Bot.Change(rog.Id,counters:4);
        m.You.CreateToken("a 1/1",0,0);m.You.CreateToken("b 1/1",0,0);
        m.Stops.Add(DuelStep.FirstStrike);m.Stops.Add(DuelStep.Damage);
        Until(m,()=>m.Declaring && m.Step==DuelStep.Block);
        var pair=m.You.In(Field);
        m.Block(rog.Id,pair[0]);Assert.Equal("BadBlock",m.Advance());
        Assert.Empty(m.Block(rog.Id,pair[1]));Assert.Equal(2,m.Blocks.Count);
        m.Advance();Assert.Equal(DuelStep.FirstStrike,m.Step);Assert.Equal(36,m.You.Life);
        Assert.Empty(m.You.Battlefield);m.Advance();Assert.Equal(DuelStep.Damage,m.Step);Assert.Equal(36,m.You.Life);
    }
    [Fact]
    public void SeparateCombatDamage()
    {
        var p=new TrainingDeck("p","",[Row("Forest",98),Row("Rog",1,DeckZone.Commander),Row("Silas",1,DeckZone.Commander)]);
        var m=new TrainingMatch(p,p,Cards.ToDictionary(c=>c.Name),40,false,true,4);
        m.Advance();var leaders=m.You.In(Command);
        foreach(var c in leaders){m.You.Move(c.Id,Field);m.You.Change(c.Id,counters:9);}
        Until(m,()=>m.Declaring);
        foreach(var c in leaders) m.ToggleAttack(c);
        m.Advance();Assert.All(leaders,c=>Assert.Equal(11,m.CommanderDamage(c)));
        Assert.Equal(18,m.Bot.Life);Assert.False(m.Complete);
    }
    [Fact]
    public void HiddenStateAndCounterspellUndo()
    {
        var p=new TrainingDeck("p","",[Row("Forest",60),Row("Bear"),Row("Counterspell")]);
        var m=new TrainingMatch(p,p,Cards.ToDictionary(c=>c.Name),20,false,true,42);
        m.Advance();
        foreach(var c in m.You.In(Hand).Concat(m.You.In(Library)).Where(c=>c.Copy.Name=="Forest").Take(2)) m.You.Move(c.Id,Field);
        var bear=m.You.In(Hand).Concat(m.You.In(Library)).Single(c=>c.Copy.Name=="Bear");
        m.You.Move(bear.Id,Hand);
        var counter=m.Bot.In(Hand).Concat(m.Bot.In(Library)).Single(c=>c.Copy.Name=="Counterspell");
        m.Bot.Move(counter.Id,Hand);
        var before=m.You.In(Field);
        m.Cast(bear,0,0);
        Assert.Equal("Counterspell",m.ForecastBot());
        m.You.Shuffle();m.Bot.Shuffle();
        var old=m.You.Hand.First();m.You.Move(old.Id,Library,bottom:true);m.You.Draw();
        Assert.Equal("Counterspell",m.ForecastBot());
        m.Advance();Assert.Equal(2,m.StackItems.Count);
        m.Advance();Assert.Equal(Graveyard,m.You.Find(bear.Id)!.Zone);
        Assert.False(m.Undo());Assert.True(m.Undo(confirmed:true));
        Assert.Equal(before,m.You.In(Field));Assert.Equal(Hand,m.Bot.Find(counter.Id)!.Zone);
        Assert.True(m.Redo());Assert.Equal(Graveyard,m.Bot.Find(counter.Id)!.Zone);
    }
    [Fact]
    public void ActualDrawVsMoveAndNoManaCost()
    {
        var m=Table();m.Advance();
        Assert.Equal("NoCost",m.Cast(Place(m.You,"Missing",Hand),0,0));
        Assert.Contains("118.6",m.Log[^1].Rule);
        Assert.Empty(m.StackItems);
        m=Start();var added=Place(m.You,"Blue",Hand);
        m.LibraryDraw(true);Assert.DoesNotContain(m.Eligible,c=>c.Id==added.Id);
    }
    [Fact]
    public void LibraryOnBotAndSkippedDrawStep()
    {
        var d=new TrainingDeck("Lib","",[Row("Forest",59),Row("Sylvan Library")]);
        var m=new TrainingMatch(d,d,Cards.ToDictionary(c=>c.Name),20,false,true,2);
        foreach(var t in new[]{m.You,m.Bot}) t.Move(t.In(Hand).Concat(t.In(Library)).Single(c=>c.Copy.Name=="Sylvan Library").Id,Field);
        m.Advance();Assert.Equal(DuelStep.Main,m.Step);Assert.Empty(m.StackItems);
        Until(m,()=>!m.HumanTurn && m.StackItems.Count>0);
        var n=m.Bot.Remaining;
        m.Stops.Add(DuelStep.Draw);m.Advance();
        Assert.Equal(n,m.Bot.Remaining);Assert.Equal(Decision.None,m.Choice);Assert.Empty(m.Eligible);
        Assert.Contains(m.Log,e=>e.Args.Any(a=>a.ToString()!.Contains("2 carte(s) remise(s)")));
    }
    [Fact]
    public void PublicIdsStayWithCopies()
    {
        var all=TrainingLibrary.Included.Where(x=>x.Source=="Moxfield").ToArray();
        Assert.Equal(102,all.Select(x=>x.MoxfieldUrl).Distinct().Count());
        Assert.All(all,x=>Assert.NotNull(x.MoxfieldUrl));
        var rog=all.Single(d=>d.Name.Contains("Rograkh Silas Storm Combo"));
        Assert.Equal("https://moxfield.com/decks/79hYZQUBdUaA9xD8zLX4vQ",rog.MoxfieldUrl);
        Assert.NotEqual(rog.MoxfieldUrl,(all[0] with {Name=rog.Name}).MoxfieldUrl);
        Assert.Equal("a_A-2",TrainingDeck.PublicLink("https://www.moxfield.com/decks/a_A-2"));
        foreach(string bad in new[]{"http://moxfield.com/decks/id","https://moxfield.com.evil/decks/1",
            "https://moxfield.com/decks/a?u=b","https://moxfield.com/decks/../x","https://moxfield.com/decks/%2f",""})
            Assert.Null(TrainingDeck.PublicLink(bad));
        Assert.Null((rog with {PublicId="../bad"}).MoxfieldUrl);
        using var json=System.Text.Json.JsonDocument.Parse("""
            {"name":"Same","format":"modern","visibility":"public","boards":{
            "mainboard":{"cards":{"abc":{"quantity":60,"card":{"name":"Forest"}}}}}}
            """);
        Assert.Equal("a",TrainingLibrary.FromPublic(json.RootElement,"modern","a")!.PublicId);
        Assert.Equal("b",TrainingLibrary.FromPublic(json.RootElement,"modern","b")!.PublicId);
        Assert.Null(TrainingLibrary.FromPublic(json.RootElement,"modern")!.MoxfieldUrl);
    }

    [Fact]
    public void CostKindsAndDinaDrawLimit()
    {
        var m=Table();m.Advance();var t=m.You;
        var dina=Place(t,TrainingMatch.Brewer,Field);
        var ritual=Place(t,"Culling the Weak",Hand);
        var spear=Place(t,"Mortality Spear",Hand);
        var land=Place(t,"Swamp",Field);Place(t,"Forest",Field);
        t.CreateToken("Saproling 1/1",0,0);t.CreateToken("Saproling 1/1",0,0);
        var tokens=t.In(Field).Where(c=>c.Token).ToArray();
        Assert.NotEmpty(m.Cast(ritual,0,0));Assert.False(t.Find(land.Id)!.Tapped);
        Assert.Empty(m.Cast(ritual,0,0,sacrifice:tokens[0].Id));
        Assert.Equal(2,m.StackItems.Count);m.Advance();m.Advance();
        Assert.Equal("BBBB",m.Pool(true));Assert.Equal("{2}{B}{G}",m.Proposal(spear)!.Cost);
        Assert.Empty(m.Sacrifice(t,tokens[1].Id,dina.Id,dina.Id));Assert.Single(m.StackItems);
        m.Advance();Assert.Equal("{B}{G}",m.Proposal(spear)!.Cost);
        Assert.Equal("BB",m.Pool(true));Assert.Equal(41,t.Life);
        Assert.True(m.Undo());Assert.Equal("BBBB",m.Pool(true));Assert.Equal("{2}{B}{G}",m.Proposal(spear)!.Cost);
    }
    [Fact]
    public void CommanderAllowsAlternateCostOnlyOnField()
    {
        var d=new TrainingDeck("Cmd","",[Row("Forest",98),Row("Deadly Rollick"),Row("Rog",1,DeckZone.Commander)]);
        var m=new TrainingMatch(d,d,Cards.ToDictionary(c=>c.Name),40,false,true,7);m.Advance();
        var t=m.You;var commander=t.In(Command)[0];
        var spell=t.In(Hand).Concat(t.In(Library)).Single(c=>c.Copy.Name=="Deadly Rollick");t.Move(spell.Id,Hand);
        m.Bot.CreateToken("Target 1/1",0,0);var id=m.Bot.In(Field)[0].Id;
        Assert.NotEmpty(m.Cast(spell,0,0,target:id,alternative:true));
        m.Cast(commander,0,0);m.Advance();
        Assert.Empty(m.Cast(spell,0,0,target:id,alternative:true));m.Advance();
        Assert.Null(m.Bot.Find(id));
    }

    [Fact]
    public void CastingSpendsOnlyTheCastersManaBeforeAnyPass()
    {
        var m=Table();m.Advance();
        var enemy=Place(m.Bot,"Forest",Field);
        var bear=Place(m.You,"Bear",Hand);
        var own=Place(m.You,"Forest",Field);
        Assert.Null(m.Proposal(bear));
        Assert.NotEmpty(m.Cast(bear,0,0,sources:[own.Id,enemy.Id]));
        Assert.Empty(m.StackItems);
        var second=Place(m.You,"Forest",Field);
        Assert.NotEmpty(m.TapMana(enemy,'G'));
        Assert.Empty(m.Cast(bear,0,0,sources:[own.Id,second.Id]));
        Assert.True(m.Priority);Assert.True(Assert.Single(m.StackItems).Human);
        Assert.All(m.You.In(Field),c=>Assert.True(c.Tapped));
        Assert.False(m.Bot.Find(enemy.Id)!.Tapped);
        Assert.Empty(m.Advance());Assert.False(m.Bot.Find(enemy.Id)!.Tapped);
    }
    [Theory]
    [InlineData(Field)]
    [InlineData(Graveyard)]
    [InlineData(Exile)]
    public void DrawStepIsPersonalAndLibraryRequiresTheRightZone(PlayZone zone)
    {
        var m=Table();m.Stops.Add(DuelStep.Draw);
        Place(m.You,"Sylvan Library",zone);
        Until(m,()=>m.Step==DuelStep.Draw);
        Assert.False(m.HumanTurn);Assert.Empty(m.StackItems);
        Assert.Equal(1,m.DrawsThisTurn(false));Assert.Equal(0,m.DrawsThisTurn(true));
        Until(m,()=>m.HumanTurn && m.Step==DuelStep.Draw);
        Assert.Equal(1,m.DrawsThisTurn(true));Assert.Equal(0,m.DrawsThisTurn(false));
        if(zone!=Field){Assert.Empty(m.StackItems);return;}
        Assert.True(Assert.Single(m.StackItems).Human);Assert.True(m.Priority);
        var hand=m.Bot.In(Hand);
        Assert.Empty(m.Advance());Assert.Equal(Decision.Library,m.Choice);
        Assert.Empty(m.LibraryDraw(true));Assert.Equal(3,m.DrawsThisTurn(true));
        Assert.Equal(3,m.Eligible.Length);Assert.Equal(hand,m.Bot.In(Hand));
        Assert.Empty(m.LibraryKeep(new(m.Eligible[0].Id,false),new(m.Eligible[1].Id,false)));
        Assert.Equal(40,m.You.Life);Assert.Equal(40,m.Bot.Life);
    }
}
