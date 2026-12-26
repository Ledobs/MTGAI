using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;
public class MechanicsTests
{
    static OracleCard Card(string name,string text,string type="Enchantment",string cost="{0}")=>
        new(name,type,text,0,cost,"","",false,[],Power:2,Toughness:2);
    static readonly OracleCard[] Pool=[
        Card("Forest","","Basic Land — Forest","") with {Produces="G"},
        Card("Swamp","","Basic Land — Swamp","") with {Produces="B"},
        Card("Pain","{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you.","Land",""),
        Card("Rock","{T}: Add {C}.\n{T}: Add {R} or {B}. This artifact deals 1 damage to you.","Artifact"),
        Card("Spell","Whenever you gain life, target opponent loses that much life.\n{3}{B}{B}: Creatures you control gain lifelink until end of turn.","Creature","{2}{B}"),
        Card("Plain","","Creature","{2}"),
        Card("Twice","","Creature","{B}{B}"),
        Card("Listener","Whenever you lose life, draw a card."),
        Card("Hunter","Search your library for a creature card, reveal it, then shuffle and put the card on top.","Instant","{G}"),
        Card("Secret","Search your library for a card, then shuffle and put that card on top. You lose 2 life.","Instant"),
        Card("ToHand","Search your library for a card, put that card into your hand, then shuffle.","Sorcery"),
        Card("Agent","Flash\nYou control your opponents while they're searching their libraries.\nWhile an opponent is searching their library, they exile each card they find. You may play those cards for as long as they remain exiled, and you may spend mana as though it were mana of any color to cast them.","Creature"),
        Card("Fetch","{T}, Pay 1 life, Sacrifice this land: Search your library for a Forest or Swamp card, put it onto the battlefield, then shuffle.","Land",""),
        Card("Study","At the beginning of your draw step, you may draw three additional cards. If you do, choose two cards in your hand drawn this turn. For each of those cards, pay 2 life or put the card on top of your library."),
        Card("Loot","Draw two cards, then discard a card. You gain 3 life.","Instant"),
        Card("Force","Each opponent discards two cards.","Instant"),
        Card("Watcher","Whenever you discard a card, you gain 1 life."),
        Card("Observer","Whenever you draw a card, you gain 1 life."),
        Card("Unlimited","You have no maximum hand size."),
        Card("Small","Your maximum hand size is four."),
        Card("NoStep","Skip your draw step."),
        Card("Both","At the beginning of each player's draw step, that player draws an additional card."),
        Card("Count","Whenever an opponent draws their second card each turn, you gain 3 life."),
        Card("Nature","As an additional cost to cast this spell, sacrifice a green creature.\nSearch your library for a green creature card, put it onto the battlefield, then shuffle.","Sorcery"),
        Card("Green","","Creature","{G}"),
        Card("Tax","Each opponent can't draw more than one card each turn."),
        Card("Draw","Draw two cards.","Instant"),
        Card("Counter","Counter target spell.","Instant"),
        Card("Leader","","Legendary Creature")
    ];
    static TrainingMatch Game(bool human=true,bool commander=false,bool opening=false)
    {
        DeckLine Line(string name,int n=1,DeckZone zone=DeckZone.Main)=>new(name,n,"","","nonfoil",zone);
        var lines=Pool.Skip(1).Where(c=>c.Name!="Leader").Select(c=>Line(c.Name)).ToList();
        lines.Add(Line("Forest",(commander?99:60)-lines.Count));
        if(commander) lines.Add(Line("Leader",1,DeckZone.Commander));
        var deck=new TrainingDeck("Table","",[..lines]);
        var m=new TrainingMatch(deck,deck,Pool.ToDictionary(c=>c.Name),commander?40:20,false,human,182){StopAll=true};
        foreach(var t in new[]{m.You,m.Bot})
        {
            if(opening && t==m.You) continue;
            foreach(var c in t.In(Hand)) t.Move(c.Id,Library,bottom:true);
            foreach(var c in t.In(Library).Where(c=>c.Copy.Name=="Forest").Take(12)) t.Move(c.Id,Library);
        }
        return m;
    }
    static PlayCard Place(PracticeTable t,string name,PlayZone zone=Field)
    {
        var id=t.In(Library).First(c=>c.Copy.Name==name).Id;
        t.Move(id,zone);return t.Find(id)!;
    }
    static void Reach(TrainingMatch m,Func<bool> done)
    {
        for(int i=0;i<60 && !done();i++) Assert.Empty(m.Advance());
        Assert.True(done(),m.Status);
    }
    static void MainStep(TrainingMatch m)=>Reach(m,()=>m.Step==DuelStep.Main);
    static void Cast(TrainingMatch m,string name)=>Assert.Empty(m.Cast(Place(m.You,name,Hand),.2,.3));

    [Fact]
    public void PainlandOffersAlternativesAndPaysOnlyWhenUsed()
    {
        var m=Game();MainStep(m);
        var land=Place(m.You,"Pain");Place(m.You,"Forest");Place(m.You,"Forest");
        Assert.Equal(3,m.Resources(true));Assert.Equal("CBG",m.Colors(land));
        var spell=Place(m.You,"Spell",Hand);
        var proposal=m.Proposal(spell)!;
        Assert.Equal(1,proposal.LifeLoss);Assert.Contains("Pain → {B}",proposal.Explanation);Assert.Equal(20,m.You.Life);
        Assert.Empty(m.Cast(spell,0,0,sources:proposal.Sources));Assert.Equal(19,m.You.Life);
        Assert.Single(m.StackItems);Assert.Equal(0,m.Resources(true));
        Assert.True(m.Undo());Assert.Equal(20,m.You.Life);Assert.Equal(3,m.Resources(true));
        Place(m.You,"Swamp");Assert.Equal(0,m.Proposal(spell)!.LifeLoss);
        Assert.Equal(0,m.Proposal(Place(m.You,"Plain",Hand))!.LifeLoss);
    }
    [Fact]
    public void OneTapIsOneManaAndDamageTriggersOnce()
    {
        var m=Game();MainStep(m);var rock=Place(m.You,"Rock");Place(m.You,"Listener");
        var spell=Place(m.You,"Twice",Hand);
        Assert.Null(m.Proposal(spell));Assert.Empty(m.TapMana(rock,'B'));
        Assert.Equal("B",m.Pool(true));Assert.Equal(19,m.You.Life);
        Assert.Equal(Signal.Loss,Assert.Single(m.StackItems).Effect.Plan!.Event);
        Assert.NotEmpty(m.TapMana(rock,'C'));Assert.Equal(19,m.You.Life);
        m.Advance();Assert.Equal(2,m.You.Hand.Count);
    }
    [Fact]
    public void TemporaryKeywordAffectsOnlyCurrentCreatures()
    {
        var m=Game();MainStep(m);var spell=Place(m.You,"Spell");Place(m.You,"Swamp");Place(m.You,"Pain");
        for(int i=0;i<3;i++) Place(m.You,"Forest");
        Assert.Empty(m.ActivatePlan(spell.Id,m.Activations(m.You).Single().Instruction));
        Assert.False(m.Has(spell,"Lifelink"));m.Advance();Assert.True(m.Has(m.You.Find(spell.Id)!,"Lifelink"));
        Assert.False(m.Has(Place(m.You,"Plain"),"Lifelink"));
        Reach(m,()=>m.Turn==2);Assert.False(m.Has(m.You.Find(spell.Id)!,"Lifelink"));
    }
    [Fact]
    public void RestrictedTutorChoosesAtResolutionThenShufflesAndPutsOnTop()
    {
        var m=Game();MainStep(m);Place(m.You,"Forest");Cast(m,"Hunter");
        Assert.Empty(m.SearchOptions);m.Advance();Assert.Equal(Decision.Search,m.Choice);Assert.False(m.Priority);
        var chosen=m.SearchOptions.First();Assert.All(m.SearchOptions,c=>Assert.True(m.Creature(c)));
        Assert.NotEmpty(m.ChooseSearch(m.You.In(Library).First(c=>!m.Creature(c)).Id));
        Assert.Empty(m.ChooseSearch(chosen.Id));Assert.Empty(m.StackItems);
        Assert.Equal(chosen.Id,m.You.In(Library)[0].Id);Assert.Empty(m.You.Hand);
        Assert.Contains(m.Log,e=>e.Args[0].ToString()=="Reveal · "+chosen.Copy.Name);
        Assert.True(m.Undo(confirmed:true));Assert.Equal(Decision.Search,m.Choice);
        Assert.Empty(m.ChooseSearch(null));Assert.Empty(m.StackItems);
    }
    [Fact]
    public void UnrestrictedTutorDoesNotRevealAndCannotFail()
    {
        var m=Game();MainStep(m);Cast(m,"Secret");m.Advance();
        Assert.NotEmpty(m.ChooseSearch(null));var chosen=m.SearchOptions.Single(c=>c.Copy.Name=="Twice");
        Assert.Empty(m.ChooseSearch(chosen.Id));Assert.Equal(18,m.You.Life);
        Assert.Equal(chosen.Id,m.You.In(Library)[0].Id);
        Assert.DoesNotContain(m.Log,e=>e.Args.Any(a=>a.ToString()!.Contains("Twice")));
    }
    [Fact]
    public void CounteredSearchNeverOpensChoice()
    {
        var m=Game();MainStep(m);Cast(m,"ToHand");
        var top=m.You.In(Library)[0].Id;
        Assert.Empty(m.Cast(Place(m.You,"Counter",Hand),0,0,target:m.StackItems.Single().Source.Id));
        m.Advance();Assert.Empty(m.StackItems);Assert.Equal(Decision.None,m.Choice);Assert.Equal(top,m.You.In(Library)[0].Id);
    }
    [Fact]
    public void FetchPaysBeforeSearchAndUsesSubtypes()
    {
        var m=Game();MainStep(m);var c=Place(m.You,"Fetch");
        Assert.Empty(m.ActivatePlan(c.Id,Assert.Single(m.Activations(m.You)).Instruction));
        Assert.Equal(Graveyard,m.You.Find(c.Id)!.Zone);Assert.Equal(19,m.You.Life);
        m.Advance();Assert.All(m.SearchOptions,x=>Assert.True(m.IsLand(x)));
        var swamp=m.SearchOptions.Single(x=>x.Copy.Name=="Swamp");m.ChooseSearch(swamp.Id);
        Assert.Equal(Field,m.You.Find(swamp.Id)!.Zone);Assert.Empty(m.StackItems);
    }
    [Fact]
    public void SearchControllerExilesAndCanSpendAnyColourEvenAfterSourceLeaves()
    {
        var m=Game();MainStep(m);Place(m.Bot,"Agent");Place(m.You,"Forest");Cast(m,"Hunter");m.Advance();
        Assert.Equal(Decision.None,m.Choice);Assert.Empty(m.SearchOptions);
        var found=Assert.Single(m.You.In(Exile));Assert.True(m.Creature(found));Assert.True(m.CastFromZone(m.Bot,found));

        m=Game(false);Place(m.Bot,"ToHand",Hand);Reach(m,()=>m.StackItems.Count>0);var agent=Place(m.You,"Agent");
        Reach(m,()=>m.Choice==Decision.Search);Assert.True(m.SearchingRival);Assert.True(m.SearchExiles);
        var twice=m.SearchOptions.Single(c=>c.Copy.Name=="Twice");Assert.Empty(m.ChooseSearch(twice.Id));
        m.You.Move(agent.Id,Graveyard);Reach(m,()=>m.HumanTurn && m.Step==DuelStep.Main);
        Place(m.You,"Forest");Place(m.You,"Forest");
        var exiled=m.Bot.Find(twice.Id)!;
        Assert.True(m.CastFromZone(m.You,exiled));Assert.NotNull(m.Proposal(exiled));
        Assert.Empty(m.Cast(exiled,.4,.4));m.Advance();Assert.Equal(Field,m.You.Find(twice.Id)!.Zone);
        m.Assist();m.AssistedLeave(twice.Id);Assert.Equal(Graveyard,m.Bot.Find(twice.Id)!.Zone);
    }

    [Theory]
    [InlineData(true,true)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(false,false)]
    public void FirstPlayerSkipsWholeDrawStepThenOnlyActivePlayerDraws(bool first,bool commander)
    {
        var m=Game(first,commander);
        var a=first?m.You:m.Bot;var b=first?m.Bot:m.You;
        MainStep(m);Assert.Empty(a.Hand);Assert.Empty(b.Hand);
        Reach(m,()=>m.Step==DuelStep.Draw);Assert.Equal(2,m.Turn);Assert.Empty(a.Hand);Assert.Single(b.Hand);
        Reach(m,()=>m.Turn==3 && m.Step==DuelStep.Draw);Assert.Single(a.Hand);
        Assert.Equal(2,m.Log.Count(e=>e.Rule=="121.1 · 121.2"));
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CleanupDiscardsOnlyActiveHandAndRepeatsAfterPriority(bool first)
    {
        var m=Game(first);var t=first?m.You:m.Bot;var other=first?m.Bot:m.You;
        Place(t,"Watcher");Place(t,"Small");
        Reach(m,()=>m.Step==DuelStep.End);
        for(int i=0;i<6;i++) Place(t,"Forest",Hand);
        for(int i=0;i<9;i++) Place(other,"Forest",Hand);
        Reach(m,()=>m.Step==DuelStep.Cleanup);
        if(first)
        {
            Assert.Equal(2,m.DiscardsLeft);Assert.False(m.Priority);
            Assert.Empty(m.Discard(t.Hand[0].Id));Assert.Equal(1,m.DiscardsLeft);Assert.Empty(m.StackItems);
            Assert.Empty(m.Discard(t.Hand[0].Id));
        }
        Assert.Equal(4,t.Hand.Count);Assert.Equal(9,other.Hand.Count);
        Assert.Equal(2,m.StackItems.Count);m.Advance();Assert.Equal(21,t.Life);
        m.Advance();Assert.Equal(22,t.Life);Assert.True(m.Priority);
        Assert.Equal(DuelStep.Cleanup,m.Step);m.Advance();Assert.Equal(2,m.Turn);
        Assert.Equal(2,m.Log.Count(e=>e.Rule=="514.1" && e.Args[0].ToString()!.StartsWith("Cleanup")));
    }
    [Fact]
    public void NoHandLimitAndSkipStepApplyOnlyToController()
    {
        var m=Game();MainStep(m);Place(m.You,"Unlimited");Place(m.You,"NoStep");
        for(int i=0;i<9;i++) Place(m.You,"Forest",Hand);
        Reach(m,()=>m.Turn==3 && m.Step==DuelStep.Main);
        Assert.Equal(9,m.You.Hand.Count);Assert.Equal(1,m.Log.Count(e=>e.Rule=="121.1 · 121.2"));
    }
    [Fact]
    public void PrivateDrawChoiceReadsItsOwnNumbersAndOnlyCardsActuallyDrawn()
    {
        var m=Game(false);Place(m.You,"Study");Place(m.You,"Forest",Hand);
        Reach(m,()=>m.Choice==Decision.Library);Assert.Equal(3,m.ExtraDraws);Assert.Equal(2,m.DrawChoice.LifeCost);
        Assert.Empty(m.LibraryDraw(true));Assert.Equal(4,m.Eligible.Length);
        var top=m.Eligible[0].Id;
        Assert.Empty(m.LibraryKeep(new(top,false),new(m.Eligible[1].Id,true)));
        Assert.Equal(18,m.You.Life);Assert.Equal(4,m.You.Hand.Count);Assert.Equal(top,m.You.In(Library)[0].Id);
    }
    [Fact]
    public void DrawDiscardResumesOneSpellAndTriggersWaitForItsCompletion()
    {
        var m=Game();MainStep(m);Place(m.You,"Observer");Place(m.You,"Watcher");Cast(m,"Loot");
        m.Advance();Assert.Equal(Decision.Discard,m.Choice);Assert.False(m.Priority);
        Assert.True(Assert.Single(m.StackItems).Spell);Assert.Equal(20,m.You.Life);Assert.Equal(2,m.You.Hand.Count);
        Assert.Empty(m.Discard(m.You.Hand[0].Id));Assert.Equal(23,m.You.Life);
        Assert.Equal(Decision.Order,m.Choice);Assert.Equal(3,m.OrderOptions.Length);
        Assert.Empty(m.OrderTriggers(0,1,2));m.Advance();m.Advance();m.Advance();
        Assert.Equal(26,m.You.Life);Assert.Single(m.You.Hand);
        Assert.DoesNotContain(m.StackItems,i=>i.Spell);
    }
    [Fact]
    public void DrawRestrictionIsPerPlayerAndResetsEveryTurn()
    {
        var m=Game();Place(m.Bot,"Tax");MainStep(m);Cast(m,"Draw");m.Advance();
        Assert.Single(m.You.Hand);
        Reach(m,()=>m.Turn==2 && m.Step==DuelStep.Upkeep);
        m.You.Move(m.You.In(Graveyard).Single().Id,Library,bottom:true);
        Cast(m,"Draw");m.Advance();Assert.Equal(2,m.You.Hand.Count);Assert.Empty(m.Bot.Hand);
        Reach(m,()=>m.Step==DuelStep.Draw);Assert.Single(m.Bot.Hand);
    }
    [Fact]
    public void OpponentDiscardUsesOnlyRivalsHand()
    {
        var m=Game();MainStep(m);Place(m.You,"Forest",Hand);
        for(int i=0;i<3;i++) Place(m.Bot,"Forest",Hand);
        Cast(m,"Force");m.Advance();
        Assert.Single(m.You.Hand);Assert.Single(m.Bot.Hand);Assert.Equal(2,m.Bot.In(Graveyard).Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DrawStepSubjectAndDrawNumberAreIndependentOfSourceController(bool first)
    {
        var m=Game(first);
        var source=first?m.You:m.Bot;var second=first?m.Bot:m.You;
        Place(source,"Both");Place(source,"Count");
        Reach(m,()=>m.Step==DuelStep.Draw);
        Assert.Equal(2,m.Turn);Assert.Single(second.Hand);Assert.Empty(source.Hand);
        Assert.Equal(Signal.DrawStep,Assert.Single(m.StackItems).Effect.Plan!.Event);
        Assert.Empty(m.Advance());Assert.Equal(2,second.Hand.Count);Assert.Equal(20,source.Life);
        Assert.Equal(Signal.Draw,Assert.Single(m.StackItems).Effect.Plan!.Event);
        Assert.Empty(m.Advance());Assert.Equal(23,source.Life);
    }
    [Fact]
    public void SacrificeAndSearchHaveSeparateFilters()
    {
        var m=Game();MainStep(m);
        var spell=Place(m.You,"Nature",Hand);
        var wrong=Place(m.You,"Twice");
        Assert.NotEmpty(m.Cast(spell,0,0,sacrifice:wrong.Id));
        m.You.CreateToken("Test 2/2",.2,.3,definition:new("Test","green",2,2,[],[]));
        var victim=Assert.Single(m.Sacrifices(m.You,spell));
        Assert.Empty(m.Cast(spell,0,0,sacrifice:victim.Id));Assert.Null(m.You.Find(victim.Id));
        m.Advance();var target=Assert.Single(m.SearchOptions);
        Assert.Equal("Green",target.Copy.Name);Assert.Empty(m.ChooseSearch(target.Id));
        Assert.Equal(Field,m.You.Find(target.Id)!.Zone);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LondonMulliganInDuelBottomsWithoutDiscard(bool commander)
    {
        var m=Game(true,commander,opening:true);Assert.Equal(7,m.You.Hand.Count);Assert.True(m.CanRedraw);
        m.Redraw();Assert.Equal(1,m.Owed);
        var bottom=m.You.In(Hand)[0];Assert.Empty(m.Bottom(bottom));
        Assert.Equal(6,m.You.Hand.Count);Assert.Equal(bottom.Id,m.You.In(Library)[^1].Id);Assert.Empty(m.You.In(Graveyard));
        MainStep(m);Assert.Equal(6,m.You.Hand.Count);
    }
}
