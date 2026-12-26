using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;

public partial class AbilityLanguageTests
{
    static TrainingMatch Trial(string text,string type="Creature",bool cast=true)
    {
        var card=OracleTrial.Card(type,text);
        var script=TrainingOracle.Compile(card);
        Assert.False(script.Has(Op.Unknown),script.Missing);
        var m=OracleTrial.Prepare(card);
        if(cast)
        {
            Assert.Empty(m.Cast(m.You.In(Hand).Single(),0,0));
            if(!card.Land && !card.Spell) Assert.Empty(m.Advance());
        }
        return m;
    }
    static PlayCard Probe(TrainingMatch m)=>m.You.In(Field).Single(c=>c.Copy.Name=="Prototype");
    static PlayCard Bear(PracticeTable side)=>side.In(Field).Single(c=>c.Definition?.Type=="Bear");
    static void Until(TrainingMatch m,DuelStep step)
    {
        for(int i=0;i<30 && m.Step!=step;i++) Assert.Empty(m.Advance());
        Assert.Equal(step,m.Step);
    }
    static string Activate(TrainingMatch m,Guid? target=null)
    {
        var a=m.Activations(m.You).Single();
        return m.ActivatePlan(a.Source.Id,a.Instruction,target);
    }

    [Fact]
    public void SelfPumpIsNotTargetedAndTheLimitIsPaidOnActivation()
    {
        var m=Trial("Shroud\n{G}: This creature gets +3/-1 and gains flying until end of turn. Activate only once each turn.");
        Assert.Empty(Activate(m));Assert.Equal(2,m.Power(Probe(m)));
        Assert.Null(Assert.Single(m.StackItems).Target);
        Assert.NotEmpty(Activate(m));Assert.Equal(2,m.Resources(true));
        m.Advance();
        Assert.True(m.Has(Probe(m),"Flying"));Assert.Equal(5,m.Power(Probe(m)));
        Assert.Equal(1,m.Health(Probe(m)));Assert.Equal(2,m.Power(Bear(m.You)));
        Until(m,DuelStep.Upkeep);
        Assert.False(m.Has(Probe(m),"Flying"));Assert.Equal(2,m.Power(Probe(m)));
        Assert.Empty(Activate(m));
    }
    [Fact]
    public void AReturningCardIsANewObjectEvenWithTheSameId()
    {
        var m=Trial("{1}: This creature gets +4/+4 until end of turn.");
        var original=Probe(m);
        Assert.Empty(Activate(m));
        m.You.Move(original.Id,Exile);m.You.Move(original.Id,Field);
        Assert.NotEqual(Probe(m).Instance,original.Instance);
        m.Advance();Assert.Equal(2,m.Power(Probe(m)));Assert.Equal(2,m.Power(Bear(m.You)));
    }

    [Fact]
    public void ExaltedFollowsTheLoneAttackerInsteadOfItsSource()
    {
        var m=Trial("Exalted");
        Until(m,DuelStep.Attack);
        Assert.Empty(m.ToggleAttack(Bear(m.You)));m.Advance();
        var trigger=Assert.Single(m.StackItems);
        Assert.Equal(Signal.AttackAlone,trigger.Effect.Plan!.Event);Assert.Null(trigger.Target);
        Assert.Equal(2,m.Power(Bear(m.You)));
        m.Assist();Assert.Empty(m.AssistedLeave(Probe(m).Id));
        m.Advance();Assert.Equal(3,m.Power(Bear(m.You)));
    }
    [Fact]
    public void BushidoTriggersOnceEvenWhenDoubleBlocked()
    {
        var m=Trial("Haste, menace\nBushido 2");
        m.Bot.CreateToken("Bear 2/2",0,0,definition:new("Bear","green",2,2,[],[]));
        Until(m,DuelStep.Attack);m.ToggleAttack(Probe(m));m.Advance();
        Until(m,DuelStep.Block);Assert.Equal(2,m.Blocks.Count);
        Assert.Equal(Signal.Engaged,Assert.Single(m.StackItems).Effect.Plan!.Event);
        m.Advance();Assert.Equal(4,m.Power(Probe(m)));
    }
    [Theory]
    [InlineData("Forestwalk",0)]
    [InlineData("Islandwalk",1)]
    [InlineData("Horsemanship",0)]
    [InlineData("This creature can't be blocked.",0)]
    public void EvasionChecksDefendingBoard(string keyword,int defenders)
    {
        var m=Trial("Haste\n"+keyword);
        Until(m,DuelStep.Attack);m.ToggleAttack(Probe(m));m.Advance();
        Until(m,DuelStep.Block);Assert.Equal(defenders,m.Blocks.Count);
    }

    [Fact]
    public void CyclingDiscardsAsACostAndItsTriggerResolvesBeforeTheDraw()
    {
        var m=Trial("Cycling {1}\nWhen you cycle this card, surveil 2.",cast:false);
        var card=m.You.In(Hand).Single();
        Assert.Empty(Activate(m));Assert.Equal(Graveyard,m.You.Find(card.Id)!.Zone);
        Assert.Equal(2,m.Resources(true));Assert.Empty(m.You.Hand);
        var events=m.Log.Select(e=>e.Rule).ToList();
        Assert.True(events.IndexOf("702.29a · 602.2")>=0 && events.IndexOf("702.29a · 602.2")<events.LastIndexOf("603.3 · 113.7a"));
        Assert.Equal(new[]{Signal.Activate,Signal.Cycle},m.StackItems.Select(i=>i.Effect.Plan!.Event));
        Assert.True(m.Priority);m.Advance();Assert.Equal(Decision.Inspect,m.Choice);
        var cards=m.Inspected;Assert.Equal(2,cards.Length);Assert.False(m.Priority);
        Assert.NotEmpty(m.Advance());
        Assert.NotEmpty(m.Arrange([cards[0].Id],[cards[0].Id]));
        Assert.NotEmpty(m.Arrange([cards[0].Id],[]));
        Assert.Empty(m.Arrange([cards[1].Id],[cards[0].Id]));
        Assert.Equal(Graveyard,m.You.Find(cards[0].Id)!.Zone);
        Assert.Single(m.StackItems);Assert.Empty(m.You.Hand);Assert.True(m.Priority);
        Assert.Empty(m.Advance());Assert.Equal(cards[1].Id,Assert.Single(m.You.Hand).Id);
    }
    [Fact]
    public void ScryAndDrawShareAResolutionAndOnlyThenStackTheTrigger()
    {
        var m=Trial("When this creature enters, scry 3, then draw a card.\nWhenever you scry, you gain 2 life.");
        var before=m.You.In(Library);
        m.Advance();Assert.Equal(EffectKind.Scry,m.Inspection);Assert.False(m.Priority);
        Assert.Empty(m.Arrange([before[2].Id],[before[1].Id,before[0].Id]));
        Assert.Equal(before[2].Id,m.You.Hand.Single().Id);
        Assert.Equal(before[3].Id,m.You.In(Library).First().Id);
        Assert.Equal(before[1].Id,m.You.In(Library)[^2].Id);
        Assert.Equal(before[0].Id,m.You.In(Library).Last().Id);
        Assert.Equal(20,m.You.Life);Assert.Equal(Signal.Scry,Assert.Single(m.StackItems).Effect.Plan!.Event);
        Assert.True(m.Undo(confirmed:true));Assert.Equal(Decision.Inspect,m.Choice);
        Assert.Equal(before.Take(3),m.Inspected);Assert.True(m.Redo());
        Assert.Empty(m.Advance());Assert.Equal(22,m.You.Life);
    }
    [Fact]
    public void SurveilIsNeitherDiscardNorDrawAndCannotBeInterrupted()
    {
        var m=Trial("When this creature enters, surveil 2. You gain 3 life.\nWhenever you discard a card, draw a card.\nWhenever you surveil, draw a card.");
        m.Advance();Assert.Equal(20,m.You.Life);
        Assert.Empty(m.Arrange([],m.Inspected.Select(c=>c.Id).ToArray()));
        Assert.Equal(2,m.You.In(Graveyard).Length);Assert.Equal(23,m.You.Life);
        Assert.Empty(m.You.Hand);Assert.Equal(Signal.Surveil,Assert.Single(m.StackItems).Effect.Plan!.Event);
        m.Advance();Assert.Single(m.You.Hand);
    }
    [Fact]
    public void EmptyLibraryStillTriggersScryWithoutLosingForDraw()
    {
        var m=Trial("When this creature enters, scry 2.\nWhenever you scry, you gain 3 life.");
        foreach(var c in m.You.In(Library)) m.You.Move(c.Id,Exile);
        Assert.Empty(m.Advance());Assert.Equal(Decision.None,m.Choice);
        Assert.Single(m.StackItems);Assert.Empty(m.Advance());Assert.Equal(23,m.You.Life);
    }

    [Theory]
    [InlineData("you control two or fewer other lands",true)]
    [InlineData("you control three or fewer other lands",false)]
    [InlineData("you control four or more other lands",true)]
    [InlineData("you control three or more basic lands",false)]
    [InlineData("you control an Island or a Forest",false)]
    [InlineData("you control a Swamp or a Mountain",true)]
    [InlineData("you have two or more opponents",true)]
    [InlineData("a player has 13 or less life",true)]
    [InlineData("your opponents control three or more lands",false)]
    public void LandConditionPrecedesEntryAndIsNotATrigger(string guard,bool tapped)
    {
        var m=Trial($"This land enters tapped unless {guard}.\nWhen this land enters, scry 1.\n{{T}}: Add {{U}}, {{B}}, or {{R}}.","Land");
        Assert.Equal(tapped,Probe(m).Tapped);
        Assert.Equal(Signal.Enter,m.StackItems.Single().Effect.Plan!.Event);
        Assert.Equal(tapped?"":"UBR",m.Colors(Probe(m)));
        if(!tapped)
        {
            Assert.Empty(m.TapMana(Probe(m),'B'));Assert.Equal("B",m.Pool(true));
            Assert.NotEmpty(m.TapMana(Probe(m),'R'));Assert.Single(m.StackItems);
        }
        m.Advance();Assert.Equal(Decision.Inspect,m.Choice);
    }

    [Theory]
    [InlineData("Scry X, where X is the number of lands you control.")]
    [InlineData("Cycling {1}, Pay 2 life")]
    [InlineData("When this creature enters, surveil 2. If you do, take an extra turn.")]
    [InlineData("Hexproof from red")]
    [InlineData("This land enters tapped unless you reveal a card from your hand.")]
    [InlineData("Whenever this creature attacks, it gets +2/+2 until end of combat.")]
    public void RejectsUnsupportedQualifiers(string text)=>
        Assert.True(TrainingOracle.Compile(OracleTrial.Card("Creature",text)).Has(Op.Unknown));

    static TrainingMatch Duel(params (string Name,string Text,string Type)[] cards)=>TableWithCosts([],cards);
    static TrainingMatch TableWithCosts(Dictionary<string,string> costs,params (string Name,string Text,string Type)[] cards)
    {
        var pool=cards.Select(c=>OracleTrial.Card(c.Type,c.Text) with {Name=c.Name,Cost=costs.GetValueOrDefault(c.Name,"{0}")})
            .Append(new OracleCard("Forest","Basic Land — Forest","",0,"","","G",false,[])).ToArray();
        var deck=new TrainingDeck("Duel","",pool.Select(c=>new DeckLine(c.Name,c.Land?60-cards.Length:1,"","","nonfoil",DeckZone.Main)).ToArray());
        var m=new TrainingMatch(deck,deck,pool.ToDictionary(c=>c.Name),20,false,true,42){StopAll=true};
        Until(m,DuelStep.Main);
        foreach(var side in new[]{m.You,m.Bot})
        {
            foreach(var c in side.In(Hand)) side.Move(c.Id,Library,bottom:true);
            Place(side,"Forest",Field);
        }
        return m;
    }
    static PlayCard Place(PracticeTable side,string name,PlayZone zone)
    {
        var card=side.In(Library).First(c=>c.Copy.Name==name);
        side.Move(card.Id,zone);return side.Find(card.Id)!;
    }

    [Fact]
    public void AgentCanAnswerRemovalWithHexproofWhichInvalidatesTheEntireSpell()
    {
        var m=Duel(("Defender Unit","{G}: This creature gains hexproof until end of turn.","Creature"),
            ("Removal","Destroy target creature. Draw a card.","Instant"));
        var creature=Place(m.Bot,"Defender Unit",Field);
        var spell=Place(m.You,"Removal",Hand);
        Assert.Empty(m.Cast(spell,0,0,target:creature.Id));Assert.Single(m.StackItems);
        Assert.Empty(m.Advance());
        Assert.Equal(2,m.StackItems.Count);Assert.False(m.StackItems[^1].Human);
        Assert.Equal(0,m.Resources(false));
        m.Advance();Assert.Single(m.StackItems);Assert.True(m.Has(m.Bot.Find(creature.Id)!,"Hexproof"));
        Assert.False(m.CanTarget(m.You,m.Bot.Find(creature.Id)!));Assert.True(m.CanTarget(m.Bot,m.Bot.Find(creature.Id)!));
        m.Advance();Assert.Empty(m.StackItems);Assert.Equal(Field,m.Bot.Find(creature.Id)!.Zone);
        Assert.Empty(m.You.Hand);Assert.Contains(m.Log,e=>e.Rule=="608.2b");
    }
    [Fact]
    public void ShroudAndHexproofFilterTargetsForBothPlayersBeforeSpending()
    {
        var m=Duel(("Shield","Hexproof","Creature"),("Hidden","Shroud","Creature"),("Effect","Tap target creature.","Instant"));
        var mine=Place(m.You,"Shield",Field);var theirs=Place(m.Bot,"Shield",Field);
        var hidden=Place(m.You,"Hidden",Field);
        var spell=Place(m.You,"Effect",Hand);
        var plan=m.Program("Effect")!.Instructions.Single().Plan!;
        Assert.Equal(mine.Id,Assert.Single(m.Targets(spell)).Id);
        Assert.Equal(theirs.Id,Assert.Single(m.ProgramTargets(false,plan)).Id);
        Assert.NotEmpty(m.Cast(spell,0,0,target:hidden.Id));Assert.Empty(m.StackItems);
        Assert.Empty(m.Cast(spell,0,0,target:mine.Id));m.Advance();
        Assert.True(m.You.Find(mine.Id)!.Tapped);
    }
    [Fact]
    public void ProwessInstancesResolveIndependentlyAboveSpell()
    {
        var m=Duel(("Student","Flying, prowess, prowess","Creature"),("Focus","Scry 1.","Sorcery"));
        var unit=Place(m.You,"Student",Field);var spell=Place(m.You,"Focus",Hand);
        Assert.Empty(m.Cast(spell,0,0));
        if(m.Choice==Decision.Order) Assert.Empty(m.OrderTriggers(0,1));
        Assert.Equal(3,m.StackItems.Count);Assert.True(m.StackItems[0].Spell);
        m.Advance();Assert.Equal(3,m.Power(m.You.Find(unit.Id)!));Assert.Equal(2,m.StackItems.Count);
        m.Advance();Assert.Equal(4,m.Power(m.You.Find(unit.Id)!));Assert.Single(m.StackItems);
        m.Advance();Assert.Equal(Decision.Inspect,m.Choice);
    }
    [Fact]
    public void CounteringCyclingDoesNotRefundManaOrDiscardAndDoesNotCounterItsTrigger()
    {
        var m=Duel(("Wheel","Cycling {G}","Creature"),
            ("Observer","Whenever you cycle or discard a card, you gain 2 life.","Artifact"),
            ("Stop","Counter target activated or triggered ability.","Instant"));
        Place(m.You,"Observer",Field);var wheel=Place(m.You,"Wheel",Hand);
        var counter=Place(m.You,"Stop",Hand);
        Assert.Empty(Activate(m));Assert.Equal(2,m.StackItems.Count);
        Assert.Equal(Signal.Discard,m.StackItems[1].Effect.Plan!.Event);
        Assert.Empty(m.Cast(counter,0,0,target:m.StackItems[0].Key));
        Assert.Empty(m.Advance());Assert.Single(m.StackItems);
        Assert.Empty(m.Advance());Assert.Empty(m.StackItems);Assert.Equal(22,m.You.Life);
        Assert.Equal(0,m.Resources(true));Assert.Equal(Graveyard,m.You.Find(wheel.Id)!.Zone);
        Assert.Empty(m.You.Hand);
    }

    [Fact]
    public void AgentSurveilsWithoutExposingItsCardsAndUsesTheSameStack()
    {
        var m=Duel(("Study","At the beginning of your upkeep, surveil 2, then draw a card.","Artifact"),
            ("Observer","Whenever you surveil, you gain 2 life.","Creature"));
        Place(m.Bot,"Study",Field);Place(m.Bot,"Observer",Field);
        Until(m,DuelStep.Upkeep);Assert.False(m.HumanTurn);
        Assert.Single(m.StackItems);Assert.Empty(m.Inspected);Assert.Empty(m.Bot.Hand);
        Assert.Empty(m.Advance());Assert.Single(m.Bot.Hand);
        Assert.Empty(m.Inspected);Assert.Equal(Decision.None,m.Choice);
        Assert.Equal(Signal.Surveil,Assert.Single(m.StackItems).Effect.Plan!.Event);
        m.Advance();Assert.Equal(22,m.Bot.Life);
    }

    [Theory]
    [InlineData("This creature can block only creatures with flying.",false)]
    [InlineData("This creature can block only creatures with haste.",true)]
    public void BlockerChecksTheAttackersActualAbilities(string restriction,bool allowed)
    {
        var m=Duel(("Watcher",restriction,"Creature"),("Runner","Haste; vigilance","Creature"));
        Place(m.Bot,"Watcher",Field);
        var runner=Place(m.You,"Runner",Field);
        Until(m,DuelStep.Attack);
        Assert.Empty(m.ToggleAttack(runner));m.Advance();Until(m,DuelStep.Block);
        Assert.Equal(allowed,m.Blocks.Count==1);
    }

    [Fact]
    public void TemporaryBlockRestrictionMustFirstResolveAndExpiresAtCleanup()
    {
        var m=Trial("Haste\n{1}: Target creature can't block this turn.");
        var defender=Bear(m.Bot);Until(m,DuelStep.Attack);m.ToggleAttack(Probe(m));m.Advance();
        Assert.Empty(Activate(m,defender.Id));Assert.False(m.Has(Bear(m.Bot),"can't block"));
        Assert.Empty(m.Advance());Assert.True(m.Has(Bear(m.Bot),"can't block"));
        Until(m,DuelStep.Block);Assert.Empty(m.Blocks);
        Until(m,DuelStep.Upkeep);Assert.False(m.Has(Bear(m.Bot),"can't block"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheTargetedControllerCanPayDuringResolution(bool accept)
    {
        var m=TableWithCosts(new(){{"Tax","{G}"}},("Unit","","Creature"),("Tax","Counter target creature spell unless its controller pays {G}.","Instant"));
        var unit=Place(m.You,"Unit",Hand);
        var counter=Place(m.Bot,"Tax",Hand);
        var mine=m.You.In(Field).Single();
        var theirs=m.Bot.In(Field).Single();
        Assert.Empty(m.Cast(unit,0,0));
        Assert.Single(m.StackItems);Assert.Equal(Hand,m.Bot.Find(counter.Id)!.Zone);
        Assert.False(m.Bot.Find(theirs.Id)!.Tapped);
        Assert.Empty(m.Advance());Assert.Equal(2,m.StackItems.Count);
        Assert.False(m.StackItems[^1].Human);
        Assert.Empty(m.Advance());Assert.Equal(Decision.CounterPayment,m.Choice);
        Assert.False(m.Priority);Assert.NotEmpty(m.Advance());Assert.True(m.Bot.Find(theirs.Id)!.Tapped);
        Assert.Null(m.CounterProposal([theirs.Id]));
        Assert.NotEmpty(m.CounterPay(true,[theirs.Id]));
        Assert.Equal(mine.Id,Assert.Single(m.CounterProposal()!.Sources));
        Assert.Empty(m.CounterPay(accept));
        Assert.Equal(accept,m.You.Find(mine.Id)!.Tapped);
        Assert.True(m.Bot.Find(theirs.Id)!.Tapped);
        Assert.Equal(Graveyard,m.Bot.Find(counter.Id)!.Zone);
        Assert.Equal(accept?Stack:Graveyard,m.You.Find(unit.Id)!.Zone);
        Assert.True(m.Undo(confirmed:true));Assert.Equal(Decision.CounterPayment,m.Choice);
        Assert.False(m.You.Find(mine.Id)!.Tapped);Assert.True(m.Redo());
        if(accept){Assert.Empty(m.Advance());Assert.Equal(Field,m.You.Find(unit.Id)!.Zone);}
    }

    [Fact]
    public void CounterIsRecheckedBeforeOfferingPayment()
    {
        var m=Duel(("Unit","","Artifact Creature"),("Tax","Counter target artifact or enchantment spell unless its controller pays {1}.","Instant"),
            ("Stop","Counter target spell.","Instant"),("Wrong","Counter target noncreature spell.","Instant"));
        var unit=Place(m.You,"Unit",Hand);
        var tax=Place(m.Bot,"Tax",Hand);
        var stop=Place(m.You,"Stop",Hand);
        Assert.Empty(m.Cast(unit,0,0));
        Assert.Empty(m.Targets(Place(m.You,"Wrong",Hand)));
        Assert.Empty(m.Advance());Assert.Equal(tax.Id,m.StackItems[^1].Source.Id);
        Assert.Empty(m.Cast(stop,0,0,target:unit.Id));Assert.Empty(m.Advance());
        Assert.Equal(tax.Id,Assert.Single(m.StackItems).Source.Id);
        Assert.Empty(m.Advance());Assert.Empty(m.StackItems);Assert.Equal(Decision.None,m.Choice);
        Assert.Equal(1,m.Resources(true));Assert.Equal(1,m.Resources(false));
        Assert.Contains(m.Log,e=>e.Rule=="608.2b");
    }

    [Fact]
    public void EachPlayerCountsTheirOwnCastsEvenWhenASpellIsCountered()
    {
        var m=Duel(("Observer","Whenever an opponent casts their second spell each turn, draw a card.","Creature"),
            ("First","","Creature"),("Next","","Artifact"),("Stop","Counter target spell.","Instant"));
        Place(m.Bot,"Observer",Field);Place(m.You,"Observer",Field);
        var first=Place(m.You,"First",Hand);
        var next=Place(m.You,"Next",Hand);
        Place(m.Bot,"Stop",Hand);
        Assert.Empty(m.Cast(first,0,0));
        m.Advance();Assert.Equal(2,m.StackItems.Count);m.Advance();Assert.Empty(m.StackItems);
        Assert.Empty(m.Cast(next,0,0));
        Assert.True(m.Undo(confirmed:true));
        Assert.Empty(m.Cast(next,0,0));
        Assert.Equal(2,m.StackItems.Count);
        Assert.False(m.StackItems[^1].Human);Assert.False(m.StackItems[^1].Spell);
        Assert.Empty(m.Bot.Hand);Assert.Empty(m.Advance());
        Assert.Single(m.Bot.Hand);Assert.Empty(m.You.Hand);Assert.Equal(next.Id,Assert.Single(m.StackItems).Source.Id);
    }

    [Theory]
    [InlineData("Investigate.","Clue")]
    [InlineData("Create a Food token.","Food")]
    public void ArtifactTokensHaveTheirOwnActivatedAbilities(string text,string type)
    {
        var m=Trial(text,"Sorcery");
        Assert.Empty(m.Advance());
        var token=m.You.In(Field).Single(c=>c.Definition?.Type==type);
        Assert.False(m.Creature(token));Assert.Empty(m.You.Hand);
        Assert.Empty(Activate(m));Assert.Null(m.You.Find(token.Id));
        Assert.Equal(1,m.Resources(true));Assert.Equal(3,m.Resources(false));
        Assert.False(Assert.Single(m.StackItems).Spell);
        Assert.Empty(m.You.Hand);Assert.Equal(20,m.You.Life);
        Assert.Empty(m.Advance());
        Assert.Equal(type=="Clue"?1:0,m.You.Hand.Count);Assert.Equal(type=="Food"?23:20,m.You.Life);
    }

    [Fact]
    public void TreasureManaIsImmediateButItsSacrificeTriggerUsesTheStack()
    {
        var m=Trial("When this creature enters, create two Treasure tokens.\nWhenever a player sacrifices an artifact, you gain 1 life.");
        Assert.Empty(m.Advance());
        var tokens=m.You.In(Field).Where(c=>c.Definition?.Type=="Treasure").ToArray();
        Assert.Equal(2,tokens.Length);
        Assert.Equal(5,m.Resources(true));
        Assert.Empty(m.TapMana(tokens[0],'B'));Assert.Equal("B",m.Pool(true));
        Assert.False(Assert.Single(m.StackItems).Spell);Assert.Equal(20,m.You.Life);
        Assert.Null(m.You.Find(tokens[0].Id));Assert.NotEmpty(m.TapMana(tokens[0],'G'));
        Assert.Empty(m.Advance());Assert.Equal(21,m.You.Life);Assert.Equal("",m.Pool(false));
    }

    [Fact]
    public void BotPaysForItsOwnSpellOnlyAfterTheCounterResolves()
    {
        var m=Duel(("Unit","","Creature"),("Tax","Counter target creature spell unless its controller pays {G}.","Instant"));
        Until(m,DuelStep.Draw);
        foreach(var c in m.Bot.In(Hand)) m.Bot.Move(c.Id,Library,bottom:true);
        var unit=Place(m.Bot,"Unit",Hand);
        var tax=Place(m.You,"Tax",Hand);
        Assert.Empty(m.Advance());
        Assert.Equal(unit.Id,Assert.Single(m.StackItems).Source.Id);
        Assert.Empty(m.Cast(tax,0,0,target:unit.Id));Assert.Equal(1,m.Resources(false));
        Assert.Empty(m.Advance());
        Assert.Equal(Decision.None,m.Choice);Assert.Equal(0,m.Resources(false));Assert.Equal(1,m.Resources(true));
        Assert.Equal(unit.Id,Assert.Single(m.StackItems).Source.Id);
        Assert.Empty(m.Advance());Assert.Equal(Field,m.Bot.Find(unit.Id)!.Zone);
    }

    [Fact]
    public void TargetCanBeSacrificedToPayForTheSpellAndThenBecomesIllegal()
    {
        var m=TableWithCosts(new Dictionary<string,string>{{"Break","{R}"}},("Mint","Create a Treasure token.","Sorcery"),("Break","Destroy target artifact. Draw a card.","Instant"));
        Assert.Empty(m.Cast(Place(m.You,"Mint",Hand),0,0));m.Advance();
        var token=m.You.In(Field).Single(c=>c.Token);
        var spell=Place(m.You,"Break",Hand);
        Assert.Equal(token.Id,Assert.Single(m.Targets(spell)).Id);
        Assert.Empty(m.Cast(spell,0,0,target:token.Id,sources:[token.Id]));
        Assert.Null(m.You.Find(token.Id));Assert.Single(m.StackItems);
        Assert.Empty(m.Advance());Assert.Empty(m.You.Hand);
        Assert.Contains(m.Log,e=>e.Rule=="608.2b");
    }
}
