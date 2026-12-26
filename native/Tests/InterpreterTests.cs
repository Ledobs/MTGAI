using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;

public class InterpreterTests
{
    static TrainingMatch Play(string text,string type="Creature",Guid? target=null)
    {
        var card=OracleTrial.Card(type,text);
        Assert.False(TrainingOracle.Compile(card).Has(Op.Unknown),text);
        var m=OracleTrial.Prepare(card);
        Assert.Equal(DuelStep.Main,m.Step);
        var candidate=m.You.In(Hand).Single();
        if(!m.NeedsTarget(candidate)) Assert.Empty(m.Targets(candidate));
        Assert.Empty(m.Cast(candidate,.3,.3,target:target));
        Assert.Single(m.StackItems);
        Assert.Empty(m.Advance());
        return m;
    }
    static PlayCard Probe(TrainingMatch m)=>m.You.In(Field).Single(c=>c.Copy.Name=="Prototype");

    [Fact]
    public void ArbitraryNamesAndCombinationsCompileToTheSamePrimitives()
    {
        (string text,Signal signal)[] heads=[
            ("When this artifact enters",Signal.Enter),("Whenever a token you control leaves the battlefield",Signal.Leave),
            ("At the beginning of your upkeep",Signal.Upkeep),("At the beginning of each end step",Signal.EndStep),
            ("Whenever you cast a noncreature spell",Signal.Cast),("Whenever another creature you control attacks",Signal.Attack),
            ("Whenever an opponent gains life",Signal.Gain),("Whenever an opponent discards a card",Signal.Discard),
            ("Whenever you sacrifice an artifact",Signal.Sacrifice),("Whenever a green creature you control dies",Signal.Die)];
        (string text,EffectKind kind)[] verbs=[("you gain",EffectKind.Gain),("each opponent loses",EffectKind.Lose),
            ("draw",EffectKind.Draw),("mill",EffectKind.Mill),("create",EffectKind.Create)];
        foreach(var (head,signal) in heads)
        foreach(var (verb,kind) in verbs)
        foreach(int n in new[]{2,4,7})
        {
            var suffix=kind switch {EffectKind.Draw or EffectKind.Mill=>"cards",EffectKind.Create=>"3/4 white Bird creature tokens with flying",_=>"life"};
            var c=OracleTrial.Card("Artifact",$"{head}, {verb} {n} {suffix}.") with {Name=Guid.NewGuid().ToString()};
            var p=Assert.Single(TrainingOracle.Compile(c).Instructions).Plan;
            Assert.NotNull(p);Assert.Equal(signal,p.Event);
            var step=Assert.Single(p.Steps);
            Assert.Equal(kind,step.Kind);Assert.Equal(n,step.Amount);
        }
    }

    [Fact]
    public void TwoTokensBecomeTwoIndependentTriggers()
    {
        var m=Play("When this creature enters, create two 2/2 green Wolf creature tokens with vigilance.\nWhenever another creature you control enters, you gain 2 life.");
        Assert.Equal(Signal.Enter,Assert.Single(m.StackItems).Effect.Plan!.Event);
        m.Advance();
        Assert.Equal(2,m.StackItems.Count);Assert.Equal(20,m.You.Life);
        var wolves=m.You.In(Field).Where(c=>c.Definition?.Type=="Wolf").ToArray();
        Assert.Equal(2,wolves.Length);Assert.All(wolves,c=>Assert.True(m.Has(c,"Vigilance")));
        m.Advance();Assert.Equal(22,m.You.Life);Assert.Single(m.StackItems);
        m.Advance();Assert.Equal(24,m.You.Life);Assert.Empty(m.StackItems);
    }
    [Fact]
    public void QuotedProgramBelongsOnlyToTokenAndSurvivesCreator()
    {
        var m=Play("Create a 3/4 green Elk creature token with \"When this token dies, draw two cards and you gain 3 life.\"","Sorcery");
        var elk=m.You.In(Field).Single(c=>c.Definition?.Type=="Elk");
        Assert.Equal(3,m.Power(elk));Assert.Equal(4,m.Health(elk));Assert.Empty(m.StackItems);
        m.Assist();Assert.Empty(m.AssistedLeave(elk.Id,sacrifice:true));
        Assert.Null(m.You.Find(elk.Id));Assert.Single(m.StackItems);
        m.Advance();Assert.Equal(2,m.You.Hand.Count);Assert.Equal(23,m.You.Life);
    }
    [Fact]
    public void OptionalTargetIsSelectedBeforePriorityButChoiceIsAtResolution()
    {
        var m=Play("When this creature enters, you may put two +1/+1 counters on target creature.");
        Assert.Equal(Decision.ProgramTarget,m.Choice);Assert.False(m.Priority);
        Assert.NotEmpty(m.SelectProgramTarget(Guid.Empty));
        var id=Probe(m).Id;
        Assert.Empty(m.SelectProgramTarget(id));Assert.True(m.Priority);
        m.Advance();Assert.Equal(Decision.ProgramOption,m.Choice);
        Assert.Equal(0,Probe(m).Counters);Assert.Empty(m.AcceptProgram(false));Assert.Equal(0,Probe(m).Counters);
    }
    [Fact]
    public void AReturnedObjectIsNotTheOldTargetAndWholeAbilityFails()
    {
        var m=Play("When this creature enters, destroy target creature and draw two cards.");
        var id=Probe(m).Id;
        Assert.Empty(m.SelectProgramTarget(id));
        m.You.Move(id,Exile);m.You.Move(id,Field);
        m.Advance();Assert.NotNull(Probe(m));Assert.Empty(m.You.Hand);
        Assert.Contains(m.Log,e=>e.Rule=="608.2b");
    }
    [Fact]
    public void ActivationPaysOnceAndSacrificedSourceStillResolves()
    {
        var m=Play("{G}, {T}, Pay 2 life, Sacrifice this artifact: Draw a card, then you gain 4 life.","Artifact");
        var (source,ability)=Assert.Single(m.Activations(m.You));
        Assert.Empty(m.ActivatePlan(source.Id,ability));Assert.Equal(18,m.You.Life);
        Assert.Equal(Graveyard,m.You.Find(source.Id)!.Zone);Assert.Single(m.You.In(Field),c=>c.Tapped);
        Assert.NotEmpty(m.ActivatePlan(source.Id,ability));Assert.Single(m.StackItems);
        m.Advance();Assert.Single(m.You.Hand);Assert.Equal(22,m.You.Life);
    }
    [Fact]
    public void TapCostRespectsSummoningSicknessAndHaste()
    {
        foreach(bool haste in new[]{false,true})
        {
            var m=Play((haste?"Haste\n":"")+"{T}: You gain 5 life.");
            var (source,ability)=Assert.Single(m.Activations(m.You));
            Assert.Equal(haste,m.ActivatePlan(source.Id,ability)=="");
            Assert.Equal(haste,Probe(m).Tapped);
            if(haste){Assert.NotEmpty(m.ActivatePlan(source.Id,ability));m.Advance();Assert.Equal(25,m.You.Life);}
        }
    }
    [Fact]
    public void StaticEffectsTrackSubtypeZoneAndSource()
    {
        var m=Play("Other Bear creatures you control get +2/+3.\nCreatures you control have flying.\nAs long as this card is in exile, creatures you control have vigilance.","Enchantment");
        var bear=m.You.In(Field).Single(m.Creature);
        var source=Probe(m);
        Assert.Equal(4,m.Power(bear));Assert.Equal(5,m.Health(bear));
        Assert.True(m.Has(bear,"Flying"));Assert.False(m.Has(bear,"Vigilance"));
        Assert.False(m.Has(m.Bot.In(Field).Single(m.Creature),"Flying"));
        m.You.Move(source.Id,Exile);
        Assert.False(m.Has(bear,"Flying"));Assert.True(m.Has(bear,"Vigilance"));Assert.Equal(2,m.Power(bear));
        m.You.Move(source.Id,Graveyard);Assert.False(m.Has(bear,"Vigilance"));
    }
    [Theory]
    [InlineData(Graveyard,"your graveyard",true)]
    [InlineData(Exile,"exile",false)]
    public void OffBoardTriggerChecksItsZoneAgain(PlayZone zone,string where,bool move)
    {
        var m=Play($"At the beginning of your end step, if this card is in {where}, you gain 6 life.");
        var id=Probe(m).Id;m.You.Move(id,zone);
        for(int i=0;i<10 && m.Step!=DuelStep.End;i++) m.Advance();
        Assert.Single(m.StackItems);
        if(move){m.You.Move(id,Hand);m.You.Move(id,zone);}
        m.Advance();Assert.Equal(move?20:26,m.You.Life);
    }
    [Fact]
    public void AllSentencesOfOneSpellResolveTogether()
    {
        var m=Play("Draw a card.\nDraw two cards. You gain 2 life for each card in your hand.","Instant");
        Assert.Empty(m.StackItems);Assert.Equal(3,m.You.Hand.Count);Assert.Equal(26,m.You.Life);
    }
    [Fact]
    public void LimitIsPerAbilityAndRestoredOnUndo()
    {
        var m=Play("When this creature enters, create three 2/2 green Cat creature tokens.\nWhenever another creature you control enters, you gain 3 life. This ability triggers only once each turn.\nWhenever another creature you control enters, draw a card. This ability triggers only once each turn.");
        Assert.Empty(m.Advance());Assert.Equal(Decision.Order,m.Choice);
        Assert.Equal(2,m.OrderOptions.Length);
        Assert.Empty(m.OrderTriggers(0,1));Assert.True(m.Undo(confirmed:true));Assert.Equal(Decision.Order,m.Choice);
        Assert.Empty(m.OrderTriggers(1,0));m.Advance();m.Advance();
        Assert.Single(m.You.Hand);Assert.Equal(23,m.You.Life);
    }
    [Fact]
    public void AgentEvaluatesAndResolvesAnUnseenResponse()
    {
        var spell=OracleTrial.Card("Instant","This spell deals 3 damage to any target. Draw a card.");
        var forest=OracleTrial.Card("Basic Land — Forest","") with {Name="Forest",Cost="",Produces="G"};
        DeckLine Row(string name,int n)=>new(name,n,"","","nonfoil",DeckZone.Main);
        var deck=new TrainingDeck("D","",[Row("Forest",59),Row(spell.Name,1)]);
        var m=new TrainingMatch(deck,deck,new Dictionary<string,OracleCard>{{spell.Name,spell},{"Forest",forest}},20,false,true,25){StopAll=true};
        foreach(var c in m.Bot.In(Hand)) m.Bot.Move(c.Id,Library);
        m.Bot.Move(m.Bot.In(Library).Single(c=>c.Copy.Name==spell.Name).Id,Hand);
        m.You.Adjust(-17);m.Advance();
        Assert.Equal(spell.Name,m.ForecastBot());
        m.Advance();
        var response=Assert.Single(m.StackItems);Assert.False(response.Human);
        Assert.Equal(TrainingMatch.Self,response.Target);Assert.Equal(3,m.You.Life);
        m.Advance();Assert.Equal(0,m.You.Life);Assert.Single(m.Bot.Hand);
        Assert.Equal(DuelStep.Result,m.Step);
    }
    [Fact]
    public void RecompileWhenOracleChangesWithoutChangingTheName()
    {
        var old=OracleTrial.Card("Creature","When Prototype enters, you gain 4 life.");
        var next=old with {Text="When Prototype enters, mill two cards."};
        Assert.Same(TrainingOracle.Compile(old),TrainingOracle.Compile(old));
        Assert.Equal(EffectKind.Gain,TrainingOracle.Compile(old).Instructions.Single().Plan!.Steps.Single().Kind);
        Assert.Equal(EffectKind.Mill,TrainingOracle.Compile(next).Instructions.Single().Plan!.Steps.Single().Kind);
    }
    [Theory]
    [InlineData("Draw a card.\nTake an extra turn after this one.")]
    [InlineData("You gain 2 life unless an opponent pays {1}.")]
    [InlineData("Destroy target creature, then exile target creature.")]
    [InlineData("Create a 1/1 blue Bird creature token with \"When this token dies, shuffle your library.\"")]
    [InlineData("You gain that much life.")]
    public void NoPartialExecutionOfUnsupportedSpells(string text)
    {
        var probe=OracleTrial.Card("Instant",text);
        var script=TrainingOracle.Compile(probe);
        Assert.True(script.Has(Op.Unknown));Assert.DoesNotContain(script.Instructions,TrainingOracle.IsSpellEffect);
        var m=OracleTrial.Prepare(probe);
        Assert.Equal("Unsupported",m.Cast(m.You.In(Hand).Single(),0,0));
        Assert.Empty(m.StackItems);Assert.Single(m.You.Hand);
    }
}
