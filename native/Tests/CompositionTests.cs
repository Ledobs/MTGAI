using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;

public class CompositionTests
{
    static TrainingMatch Trial(string text,string type="Creature")
    {
        var card=OracleTrial.Card(type,text);
        var script=TrainingOracle.Compile(card);
        Assert.False(script.Has(Op.Unknown),script.Missing);
        var m=OracleTrial.Prepare(card);
        if(!card.Spell)
        {
            Assert.Empty(m.Cast(m.You.In(Hand).Single(),0,0));
            Assert.Empty(m.Advance());
        }
        return m;
    }
    static PlayCard Bear(PracticeTable side)=>side.In(Field).Single(c=>c.Definition?.Type=="Bear");
    static PlayCard Source(TrainingMatch m)=>m.You.In(Field).Single(c=>c.Copy.Name=="Prototype");
    static void Activate(TrainingMatch m,Guid? target=null)
    {
        var (source,ability)=Assert.Single(m.Activations(m.You));
        Assert.Empty(m.ActivatePlan(source.Id,ability,target));
    }
    [Fact]
    public void InterveningIfCheckedBeforeModesAndAgainAfterResponse()
    {
        const string text="When this creature enters, if you control two or more creatures, choose one —\n• You gain 4 life.\n• Draw a card.\n{1}: Destroy target creature.";
        Assert.Empty(Trial(text.Replace("two","three")).StackItems);
        var m=Trial(text);
        Assert.Equal(Decision.ProgramMode,m.Choice);Assert.False(m.Priority);
        Assert.NotEmpty(m.Advance());
        Assert.Empty(m.SelectProgramMode(m.TriggerModes[0]));
        Assert.True(m.Priority);
        Activate(m,Bear(m.You).Id);
        Assert.Equal(2,m.StackItems.Count);
        m.Advance();Assert.Single(m.StackItems);
        m.Advance();Assert.Empty(m.StackItems);Assert.Equal(20,m.You.Life);
        Assert.Contains(m.Log,e=>e.Rule.Contains("608.2a"));
    }
    [Fact]
    public void TriggerModeBeforeTargetLocksOnStackAndSurvivesUndo()
    {
        var m=Trial("When this creature enters, choose one —\n• Destroy target artifact.\n• Exile target creature.\n• You gain 7 life.\n{1}: Destroy target creature.");
        Assert.Equal(2,m.TriggerModes.Length);
        var mode=m.TriggerModes[0];
        Assert.Empty(m.SelectProgramMode(mode));
        Assert.Equal(Decision.ProgramTarget,m.Choice);Assert.False(m.Priority);
        Assert.True(m.Undo(confirmed:true));Assert.Equal(Decision.ProgramMode,m.Choice);
        Assert.True(m.Redo());Assert.Equal(Decision.ProgramTarget,m.Choice);
        var id=Bear(m.Bot).Id;
        Assert.Empty(m.SelectProgramTarget(id));Assert.True(m.Priority);
        Assert.Equal(mode,Assert.Single(m.StackItems).Effect);
        Activate(m,id);m.Advance();m.Advance();
        Assert.Empty(m.StackItems);Assert.Equal(20,m.You.Life);
        Assert.Contains(m.Log,e=>e.Rule=="608.2b");
    }
    [Fact]
    public void SpellRequiresActualModeAndItsOwnLegalTargetBeforePayment()
    {
        var m=Trial("Choose one —\n• You gain 4 life.\n• Exile target creature.","Instant");
        var c=m.You.In(Hand).Single();var modes=m.SpellModes(c);
        Assert.Equal(2,modes.Length);
        Assert.NotEmpty(m.Cast(c,0,0));
        Assert.NotEmpty(m.Cast(c,0,0,mode:modes[1]));
        Assert.NotEmpty(m.Cast(c,0,0,mode:modes[0] with {Plan=modes[1].Plan! with {Steps=[new(EffectKind.Draw,40)]}}));
        Assert.Empty(m.StackItems);Assert.Single(m.You.Hand);
        var enemy=Bear(m.Bot);
        Assert.Empty(m.Cast(c,0,0,mode:modes[1],target:enemy.Id));
        Assert.Equal(modes[1],Assert.Single(m.StackItems).Effect);
        m.Advance();Assert.Null(m.Bot.Find(enemy.Id));Assert.Equal(20,m.You.Life);
        Assert.Equal(Graveyard,m.You.Find(c.Id)!.Zone);
    }
    [Fact]
    public void ChooseTwoHasOneStackObjectAndSuspendsAtDiscard()
    {
        var m=Trial("Choose two —\n• Draw two cards.\n• Discard a card. You gain 3 life.\n• You lose 2 life.","Sorcery");
        var c=m.You.In(Hand).Single();var modes=m.SpellModes(c);
        Assert.Equal(3,modes.Length);
        Assert.Empty(m.Cast(c,0,0,mode:modes[0]));
        Assert.Single(m.StackItems);m.Advance();
        Assert.Equal(Decision.Discard,m.Choice);Assert.Equal(2,m.You.Hand.Count);
        Assert.False(m.Priority);Assert.Equal(20,m.You.Life);
        Assert.Empty(m.Discard(m.You.Hand[0].Id));Assert.Equal(23,m.You.Life);
        Assert.Single(m.You.Hand);Assert.Empty(m.StackItems);
    }
    [Theory]
    [InlineData("Choose one —\n• You gain 3 life.\n• Restart the game.")]
    [InlineData("Choose two —\n• Tap target creature.\n• Exile target creature.\n• Draw a card.")]
    [InlineData("Choose one or both —\n• Draw a card.\n• You gain 5 life.")]
    public void UnsupportedCombinationNeverRunsJustOneBullet(string text)
    {
        var script=TrainingOracle.Compile(OracleTrial.Card("Instant",text));
        Assert.Equal(Op.Unknown,Assert.Single(script.Instructions).Code);
    }
    [Fact]
    public void TokenReplacementsApplyOnceBeforeTriggersAndNeverUseTheStack()
    {
        var m=Trial("If one or more tokens would be created under your control, twice that many of those tokens are created instead.\n"+
            "If an effect would create one or more tokens under your control, three times that many of those tokens are created instead.\n"+
            "When this creature enters, create a 1/1 green Wolf creature token.\nWhenever another creature you control enters, you gain 1 life.");
        Assert.Single(m.StackItems);m.Advance();
        Assert.Equal(6,m.You.In(Field).Count(c=>c.Definition?.Type=="Wolf"));
        Assert.Equal(6,m.StackItems.Count);Assert.Equal(20,m.You.Life);
        for(int i=0;i<6;i++) Assert.Empty(m.Advance());
        Assert.Equal(26,m.You.Life);Assert.Equal(2,m.Log.Count(e=>e.Rule=="614.5"));
    }
    [Fact]
    public void CounterReplacementUsesRecipientAndAppliesToProliferate()
    {
        var m=Trial("If one or more +1/+1 counters would be put on a creature you control, twice that many +1/+1 counters are put on that creature instead.\n"+
            "{1}: Choose one —\n• Put a +1/+1 counter on target creature.\n• Proliferate.");
        var source=Source(m);var modes=m.Activations(m.You).Select(a=>a.Instruction).ToArray();
        foreach(var side in new[]{m.You,m.Bot})
        {
            Assert.Empty(m.ActivatePlan(source.Id,modes[0],Bear(side).Id));m.Advance();
        }
        Assert.Equal(2,Bear(m.You).Counters);Assert.Equal(1,Bear(m.Bot).Counters);
        Assert.Empty(m.ActivatePlan(source.Id,modes[1]));m.Advance();Assert.False(m.Priority);
        Assert.Empty(m.Proliferate(Bear(m.You).Id,Bear(m.Bot).Id));
        Assert.Equal(4,Bear(m.You).Counters);Assert.Equal(2,Bear(m.Bot).Counters);
    }
    [Fact]
    public void ConditionalStaticAndTemporaryChangesHaveDifferentLifetimes()
    {
        var m=Trial("As long as you control two or more creatures, other creatures you control get +1/+2 and have flying and vigilance.\n"+
            "Creatures your opponents control get -1/-1.\n{1}: Target creature gets +2/+1 and gains trample until end of turn.");
        Assert.Equal(2,m.Power(Source(m)));Assert.Equal(3,m.Power(Bear(m.You)));
        Assert.Equal(4,m.Health(Bear(m.You)));Assert.Equal(1,m.Health(Bear(m.Bot)));
        Assert.True(m.Has(Bear(m.You),"Flying"));Assert.True(m.Has(Bear(m.You),"Vigilance"));
        Activate(m,Bear(m.You).Id);m.Advance();
        Assert.Equal(5,m.Power(Bear(m.You)));Assert.Equal(5,m.Health(Bear(m.You)));
        m.Assist();Assert.Empty(m.AssistedLeave(Source(m).Id));
        Assert.Equal(4,m.Power(Bear(m.You)));Assert.Equal(2,m.Health(Bear(m.Bot)));
        Assert.True(m.Has(Bear(m.You),"Trample"));Assert.False(m.Has(Bear(m.You),"Flying"));
        for(int i=0;i<16 && m.Turn==1;i++) Assert.Empty(m.Advance());
        Assert.Equal(2,m.Health(Bear(m.You)));Assert.False(m.Has(Bear(m.You),"Trample"));
    }
    [Fact]
    public void ZeroToughnessDiesBeforePriorityEvenWithIndestructible()
    {
        var m=Trial("Creatures your opponents control have indestructible.\nCreatures your opponents control get -2/-2.\nWhenever a creature dies, draw a card.");
        Assert.DoesNotContain(m.Bot.In(Field),m.Creature);Assert.True(m.Priority);
        Assert.Single(m.StackItems);Assert.Empty(m.You.Hand);m.Advance();Assert.Single(m.You.Hand);
    }
    [Fact]
    public void LifeHandAndControllerAreEvaluatedFromCurrentState()
    {
        var m=Trial("This creature has haste as long as an opponent has 10 or less life.\nAs long as you have two or more cards in hand, creatures you control have flying.\n{1}: Each opponent loses 10 life. Draw two cards.");
        Assert.False(m.Has(Source(m),"Haste"));Assert.False(m.Has(Source(m),"Flying"));
        Activate(m);m.Advance();
        Assert.True(m.Has(Source(m),"Haste"));Assert.True(m.Has(Source(m),"Flying"));
        Assert.False(m.Has(Bear(m.Bot),"Flying"));
    }

    [Theory]
    [InlineData("Sorcery","Choose one —")]
    [InlineData("Creature","When this creature enters, choose one —")]
    [InlineData("Artifact","{T}: Choose one —")]
    public void ComputerSelectsLegalModeAndTargetWithoutHumanInput(string type,string header)
    {
        var card=OracleTrial.Card(type,header+"\n• Exile target creature.\n• You gain 1 life.");
        var deck=new TrainingDeck("Trial","",[new DeckLine(card.Name,60,"","","nonfoil",DeckZone.Main)]);
        var m=new TrainingMatch(deck,deck,new Dictionary<string,OracleCard>{{card.Name,card}},20,false,false,42){StopAll=true};
        m.You.CreateToken("Bear 2/2",0,0,definition:new("Bear","green",2,2,[],[]));
        var id=Bear(m.You).Id;
        foreach(var extra in m.Bot.In(Hand).Skip(1)) m.Bot.Move(extra.Id,Library,bottom:true);
        for(int i=0;i<8 && !m.StackItems.Any(s=>s.Target==id);i++) Assert.Empty(m.Advance());
        var item=Assert.Single(m.StackItems);
        Assert.False(item.Human);Assert.Equal(id,item.Target);
        Assert.Equal(EffectKind.Exile,Assert.Single(item.Effect.Plan!.Steps).Kind);
        Assert.True(m.Priority);Assert.NotNull(m.You.Find(id));
        Assert.Empty(m.Advance());Assert.Null(m.You.Find(id));
    }
    [Fact]
    public void BlessingIsRetainedAndSubtypeIsReadFromTheText()
    {
        var m=Trial("Ascend\nBirds you control get +2/+2 as long as you have the city's blessing."+
            "\n{1}: Create five 1/1 white Bird creature tokens with flying.");
        Activate(m);m.Advance();
        var birds=m.You.In(Field).Where(c=>c.Definition?.Type=="Bird").ToArray();
        Assert.Equal(5,birds.Length);Assert.All(birds,c=>Assert.Equal(3,m.Power(c)));
        Assert.Equal(2,m.Power(Bear(m.You)));m.Assist();
        Assert.Empty(m.AssistedLeave(birds[0].Id));Assert.Equal(3,m.Power(birds[1]));
    }
    [Fact]
    public void TemporaryTeamBonusOnlyAffectsCreaturesPresentOnResolution()
    {
        var m=Trial("{1}: Creatures you control get +2/+1 and gain trample and vigilance until end of turn. Create a 1/1 green Elf creature token.");
        Activate(m);m.Advance();
        var elf=m.You.In(Field).Single(c=>c.Definition?.Type=="Elf");
        Assert.False(m.Has(elf,"Trample"));Assert.Equal(1,m.Power(elf));
        Assert.True(m.Has(Bear(m.You),"Trample"));Assert.Equal(4,m.Power(Bear(m.You)));
        Assert.True(m.Has(Source(m),"Vigilance"));
    }
    [Fact]
    public void GlobalAndControllerOnlyCounterModifiersHaveDifferentRecipients()
    {
        var m=Trial("If one or more +1/+1 counters would be put on a creature, twice that many +1/+1 counters are put on that creature instead.\n"+
            "If an effect would put one or more counters on a permanent you control, it puts twice that many of those counters on that permanent instead.\n"+
            "{1}: Put two +1/+1 counters on target creature.");
        Activate(m,Bear(m.Bot).Id);m.Advance();Assert.Equal(4,Bear(m.Bot).Counters);
        Activate(m,Bear(m.You).Id);m.Advance();Assert.Equal(8,Bear(m.You).Counters);
    }
    [Fact]
    public void ExcessiveBatchRequestsAssistanceWithoutCreatingPartialTokens()
    {
        var m=Trial(string.Concat(Enumerable.Repeat("If one or more tokens would be created under your control, twice that many of those tokens are created instead.\n",10))+
            "When this creature enters, create a 1/1 black Bat creature token.");
        m.Advance();
        Assert.Equal(Decision.Assistance,m.Choice);Assert.False(m.Priority);
        Assert.DoesNotContain(m.You.In(Field),c=>c.Definition?.Type=="Bat");
    }

    [Fact]
    public void SimultaneousDeathsUseOneSnapshotThenRecheckAtResolution()
    {
        var m=Trial("Whenever a creature you control dies, if you control two or more creatures, you gain 1 life.\n"+
            "Creatures you control get -2/-2.");
        Assert.DoesNotContain(m.You.In(Field),m.Creature);
        Assert.Equal(2,m.StackItems.Count);
        Assert.Empty(m.Advance());Assert.Single(m.StackItems);
        Assert.Empty(m.Advance());Assert.Empty(m.StackItems);
        Assert.Equal(20,m.You.Life);
        Assert.Equal(2,m.Log.Count(e=>e.Rule.Contains("608.2a")));
    }
}
