using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;

public class TriggerTests
{
    const string Pest="1/1 black and green Pest creature token";
    const string Death="When this token dies, you gain 1 life.";
    const string Rescuer="At the beginning of each upkeep, if you don't control a Pest creature token, create a "+Pest+" with \""+Death+"\"\nIf you would gain life, you gain that much life plus 1 instead.";
    const string Drain="Whenever you gain life, target opponent loses that much life.";
    static OracleCard Card(string name,string text,string type="Creature")=>new(name,type,text,0,"{0}","","",false,[],Power:2,Toughness:2);
    static readonly OracleCard[] Cards=[
        Card("Swamp","","Basic Land — Swamp") with {Produces="B",Cost=""},
        Card("Bloom","{1}, Sacrifice this creature: Choose one —\n• Destroy target artifact.\n• Destroy target enchantment.\n• Proliferate."),
        Card("Visitor","When this creature enters, draw a card.\nWhen this creature dies, you gain 3 life."),
        Card("Rescuer",Rescuer),Card("Twin",Rescuer),Card("Bear",""),
        Card("Dina","Whenever you gain life, each opponent loses 1 life.\n{1}, Sacrifice another creature: Dina gets +X/+0 until end of turn, where X is the sacrificed creature's power."),
        Card("Coven","Whenever you gain life, you may pay {B}. If you do, return target creature card from your graveyard to your hand."),
        Card("Enduring Tenacity",Drain+"\nWhen Enduring Tenacity dies, if it was a creature, return it to the battlefield under its owner's control. It's an enchantment.","Enchantment Creature"),
        Card("Tend","As an additional cost to cast this spell, sacrifice a creature.\nCreate X "+Pest+"s with \"When this token dies, you gain 1 life,\" where X is the sacrificed creature's power.","Instant"),
        Card("Ritual","As an additional cost to cast this spell, sacrifice a creature.\nAdd {B}{B}{B}{B}.","Instant"),
        Card("Counter","Counter target spell.","Instant"),Card("Stifle","Counter target activated or triggered ability.","Instant"),
        Card("Destroy","Destroy target creature.","Instant"),Card("Exile","Exile target creature.","Instant"),
        Card("Warden","Whenever another creature enters, you gain 1 life."),
        Card("Blood","Whenever an opponent loses life, you gain that much life.","Enchantment"),
        Card("Life","You gain 3 life.","Instant"),
        Card("Monument","Whenever you cast a creature spell, each opponent loses 1 life and you gain 1 life.","Artifact"),
        Card("Unknown","Draw a card.\nDraw two cards unless an opponent pays {2}.","Instant")
    ];
    static TrainingMatch Match(bool first=true)
    {
        DeckLine Row(string name,int count=1)=>new(name,count,"","","nonfoil",DeckZone.Main);
        var d=new TrainingDeck("A","",[Row("Swamp",60),Row("Destroy"),..Cards.Skip(1).Select(c=>Row(c.Name))]);
        var m=new TrainingMatch(d,d,Cards.ToDictionary(c=>c.Name),40,false,first,125){StopAll=true};
        foreach(var t in new[]{m.You,m.Bot})
            foreach(var c in t.In(Hand)) t.Move(c.Id,Library,bottom:true);
        return m;
    }
    static PlayCard Place(PracticeTable t,string name,PlayZone z=Field)
    {
        var card=t.In(Library).First(c=>c.Copy.Name==name);
        t.Move(card.Id,z);return t.Find(card.Id)!;
    }
    static void Until(TrainingMatch m,Func<bool> done)
    {
        for(int i=0;!done() && i<55;i++) Assert.Empty(m.Advance());
        Assert.True(done(),m.Status);
    }
    static void ToMain(TrainingMatch m)=>Until(m,()=>m.Step==DuelStep.Main);
    static void Cast(TrainingMatch m,string name,Guid? target=null,Guid? sacrifice=null)=>
        Assert.Empty(m.Cast(Place(m.You,name,Hand),0,0,target:target,sacrifice:sacrifice));
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BothUpkeepsAndActivePlayerOrder(bool first)
    {
        var m=Match(first);Place(m.You,"Rescuer");Place(m.Bot,"Rescuer");
        m.Advance();
        Assert.Equal(DuelStep.Upkeep,m.Step);
        Assert.Equal(new[]{first,!first},m.StackItems.Select(i=>i.Human));
        Assert.Single(m.You.Battlefield);Assert.Single(m.Bot.Battlefield);
        m.Advance();Assert.Single(m.StackItems);Assert.Equal(2,(first?m.Bot:m.You).Battlefield.Count);
        m.Advance();Assert.Empty(m.StackItems);
        foreach(var t in new[]{m.You,m.Bot}) Assert.Single(t.In(Field),c=>c.Kind==TokenKind.Pest);
        Until(m,()=>m.Turn==2 && m.Step==DuelStep.Upkeep);
        Assert.Empty(m.StackItems);
    }
    [Fact]
    public void NoImmediateCreationAndRecheckAfterResponse()
    {
        var m=Match();ToMain(m);Cast(m,"Rescuer");m.Advance();
        Assert.Empty(m.StackItems);Assert.Single(m.You.Battlefield);
        Until(m,()=>m.Turn==2 && m.Step==DuelStep.Upkeep);
        Assert.Single(m.StackItems);
        Cast(m,"Tend",sacrifice:Place(m.You,"Bear").Id);
        m.Advance();Assert.Equal(2,m.You.In(Field).Count(c=>c.Kind==TokenKind.Pest));
        m.Advance();Assert.Equal(2,m.You.In(Field).Count(c=>c.Kind==TokenKind.Pest));
        Assert.Contains(m.Log,e=>e.Rule.Contains("608.2a"));
    }
    [Fact]
    public void AbilitySurvivesRemovalAndCanBeCounteredSeparately()
    {
        var m=Match();var source=Place(m.You,"Rescuer");Place(m.You,"Twin");m.Advance();
        Assert.False(m.Priority);Assert.NotEmpty(m.Advance());
        Assert.NotEmpty(m.OrderTriggers(0,0));Assert.Empty(m.OrderTriggers(0,1));
        var lower=m.StackItems[0];Cast(m,"Stifle",lower.Key);
        m.Advance();Assert.Equal(source.Id,Assert.Single(m.StackItems).Source.Id);
        Cast(m,"Destroy",source.Id);m.Advance();Assert.Single(m.StackItems);
        Assert.Equal(Graveyard,m.You.Find(source.Id)!.Zone);
        m.Advance();Assert.Single(m.You.In(Field),c=>c.Kind==TokenKind.Pest);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SacrificeGainOrderCovenAndUndo(bool pay)
    {
        var m=Match();ToMain(m);var t=m.You;
        foreach(var name in new[]{"Rescuer","Dina","Enduring Tenacity","Coven","Swamp"}) Place(t,name);
        var bear=Place(t,"Bear",Graveyard);
        t.CreateToken("Pest 1/1",0,0);var pest=t.In(Field)[^1];
        Cast(m,"Ritual",sacrifice:pest.Id);
        Assert.Equal(new[]{Op.Ritual,Op.Plan},m.StackItems.Select(i=>i.Effect.Code));
        Assert.Null(t.Find(pest.Id));Assert.Equal(40,t.Life);m.Advance();
        Assert.Equal(42,t.Life);Assert.Equal(Decision.Order,m.Choice);
        Assert.Equal(3,m.OrderOptions.Length);
        Assert.Empty(m.OrderTriggers(2,1,0));Assert.Equal(Decision.RecoverTarget,m.Choice);
        Assert.NotEmpty(m.ChooseRecovery(pest.Id));Assert.Empty(m.ChooseRecovery(bear.Id));
        Assert.Equal(Op.Recover,m.StackItems[^1].Effect.Code);
        m.Advance();Assert.Equal(Decision.RecoverPay,m.Choice);Assert.False(m.Priority);
        Assert.Empty(m.Recover(pay));Assert.Equal(pay?Hand:Graveyard,t.Find(bear.Id)!.Zone);
        m.Advance();Assert.Equal(38,m.Bot.Life);m.Advance();Assert.Equal(37,m.Bot.Life);
        Assert.Empty(m.Pool(true));m.Advance();Assert.Equal("BBBB",m.Pool(true));
        Assert.True(m.Undo(confirmed:true));Assert.True(m.Redo());Assert.Equal("BBBB",m.Pool(true));
    }
    [Fact]
    public void ExileIsNotDeathAndNewZoneObjectIsNotOldTarget()
    {
        var m=Match();ToMain(m);var t=m.You;t.CreateToken("Pest 1/1",0,0);
        Cast(m,"Exile",t.In(Field)[^1].Id);m.Advance();Assert.Empty(m.StackItems);Assert.Equal(40,t.Life);
        var bear=Place(t,"Bear");Cast(m,"Destroy",bear.Id);
        t.Move(bear.Id,Graveyard);t.Move(bear.Id,Field);m.Advance();Assert.Equal(Field,t.Find(bear.Id)!.Zone);
        var tenacity=Place(t,"Enduring Tenacity");Cast(m,"Destroy",tenacity.Id);
        m.Advance();Assert.Equal(Op.ReturnEnchantment,Assert.Single(m.StackItems).Effect.Code);
        m.Advance();Assert.False(m.Creature(t.Find(tenacity.Id)!));
        Cast(m,"Life");m.Advance();m.Advance();Assert.Equal(37,m.Bot.Life);
    }
    [Fact]
    public void CastTriggerSurvivesCounterspellButNoEntry()
    {
        var m=Match();ToMain(m);Place(m.You,"Monument");Place(m.You,"Warden");
        Cast(m,"Bear");Assert.Equal(Signal.Cast,m.StackItems[^1].Effect.Plan!.Event);
        Cast(m,"Counter",m.StackItems[0].Source.Id);m.Advance();
        Assert.Equal(Signal.Cast,Assert.Single(m.StackItems).Effect.Plan!.Event);m.Advance();
        Assert.Empty(m.StackItems);Assert.Equal(41,m.You.Life);
        Cast(m,"Dina");m.Advance();m.Advance();
        Assert.Equal(Signal.Enter,Assert.Single(m.StackItems).Effect.Plan!.Event);
    }
    [Fact]
    public void BloodComboCanBeInterruptedBetweenTriggers()
    {
        var m=Match();ToMain(m);Place(m.You,"Blood");var dina=Place(m.You,"Dina");
        Cast(m,"Life");m.Advance();m.Advance();
        Assert.Equal(Signal.Loss,Assert.Single(m.StackItems).Effect.Plan!.Event);
        Cast(m,"Destroy",dina.Id);m.Advance();m.Advance();
        Assert.Empty(m.StackItems);Assert.Equal(44,m.You.Life);Assert.Equal(39,m.Bot.Life);
    }
    [Fact]
    public void TimingsAreIndependentOfNameAndEffect()
    {
        var m=Match();ToMain(m);Cast(m,"Visitor");m.Advance();
        Assert.Equal(EffectKind.Draw,Assert.Single(m.StackItems).Effect.Plan!.Steps.Single().Kind);m.Advance();
        var visitor=m.You.In(Field).Single();
        m.Assist();Assert.Empty(m.AssistedLeave(visitor.Id));
        Assert.Equal(Signal.Die,Assert.Single(m.StackItems).Effect.Plan!.Event);
        m.Advance();Assert.Equal(43,m.You.Life);
    }
    [Fact]
    public void ChooseModeBeforeCostAndProliferateOnlyOnResolution()
    {
        var m=Match();ToMain(m);var t=m.You;
        var source=Place(t,"Bloom");var land=Place(t,"Swamp");var bear=Place(t,"Bear");
        t.Change(bear.Id,counters:1);m.Bot.Adjust(poison:2,energy:1);
        var options=m.Activations(t).Where(a=>a.Source.Id==source.Id).Select(a=>a.Instruction).ToArray();
        Assert.Equal(3,options.Length);
        Assert.NotEmpty(m.ActivatePlan(source.Id,options.Single(a=>a.Plan!.Target==Aim.Artifact),bear.Id));Assert.False(t.Find(land.Id)!.Tapped);
        Assert.Empty(m.ActivatePlan(source.Id,options.Single(a=>a.Plan!.Steps[0].Kind==EffectKind.Proliferate)));Assert.Equal(Graveyard,t.Find(source.Id)!.Zone);
        Assert.Equal(1,t.Find(bear.Id)!.Counters);m.Advance();Assert.Equal(Decision.Proliferate,m.Choice);
        Assert.NotEmpty(m.Proliferate(land.Id));Assert.Empty(m.Proliferate(bear.Id,TrainingMatch.Rival));
        Assert.Equal(2,t.Find(bear.Id)!.Counters);Assert.Equal(3,m.Bot.Poison);Assert.Equal(2,m.Bot.Energy);
    }
    [Fact]
    public void TokenPrefersAFreeColumn()
    {
        var m=Match();Place(m.You,"Rescuer");
        m.Advance();m.Advance();
        var pest=m.You.In(Field).Single(p=>p.Token);
        Assert.True(pest.X>.09);
    }
    [Fact]
    public void UnknownInstructionsNeedExplicitReview()
    {
        var m=Match();ToMain(m);var c=Place(m.You,"Unknown",Hand);
        Assert.Equal("Unsupported",m.Cast(c,0,0));Assert.Empty(m.StackItems);
        m.Assist();Assert.Empty(m.Cast(c,0,0));m.Advance();
        Assert.Equal(Decision.Review,m.Choice);Assert.NotEmpty(m.Advance());
        Assert.Contains("Draw two",m.Problem);m.Acknowledge();Assert.True(m.Priority);
    }
}
