using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;

public class ZoneTests
{
    static OracleCard Card(string name,string text="",string type="Creature",string cost="{0}")=>
        new(name,type,text,0,cost,"","",false,[],Power:2,Toughness:2);
    static OracleCard Incarnation(string name,string land,string word)=>Card(name,
        $"As long as this card is in your graveyard and you control {(land=="Island"?"an":"a")} {land}, creatures you control have {word}.");
    static readonly OracleCard[] Cards=[
        Card("Forest","","Basic Land — Forest","") with {Produces="G"},
        Card("Swamp","","Basic Land — Swamp","") with {Produces="B"},
        Card("Tomb","","Land — Swamp Forest",""),
        Card("Island","","Basic Land — Island","") with {Produces="U"},
        Card("Mountain","","Basic Land — Mountain","") with {Produces="R"},
        Card("Plains","","Basic Land — Plains","") with {Produces="W"},
        Card("Green source","{T}: Add {G}.","Land",""),
        Card("Yavimaya","Each land is a Forest in addition to its other land types.","Legendary Land",""),
        Card("Urborg","Each land is a Swamp in addition to its other land types.","Legendary Land",""),
        Incarnation("Brawn","Forest","trample"),Incarnation("Wonder","Island","flying"),
        Incarnation("Filth","Swamp","swampwalk"),Incarnation("Anger","Mountain","haste"),
        Incarnation("Valor","Plains","first strike"),
        Card("A"),Card("B","","Creature — Zombie"),Card("Giant") with {Power=5,Toughness=5},
        Card("Bog","This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}.","Land",""),
        Card("Crypt","{T}, Sacrifice this artifact: Exile target player's graveyard.","Artifact"),
        Card("Ghast","This creature can't block.\nThis creature has haste as long as an opponent has 10 or less life.\nLandfall — Whenever a land you control enters, you may return this card from your graveyard to the battlefield."),
        Card("Pest","{B}{G}: Return this card from your graveyard to the battlefield tapped."),
        Card("Griffin","You may cast this card from exile.","Creature","{U}"),
        Card("Scourge","You may cast this card from exile.\nWhen this creature becomes the target of a spell or ability an opponent controls, exile this creature."),
        Card("Squee","You may cast this card from your graveyard or from exile."),
        Card("Nabob","At the beginning of your upkeep, you may return this card from your graveyard to your hand."),
        Card("Crawler","You may cast this card from your graveyard as long as you control a Zombie."),
        Card("Pull","Put target face-up exiled card into its owner's graveyard.","Instant"),
        Card("Kill","Destroy target creature.","Instant"),Card("Counter","Counter target spell.","Instant")];
    static TrainingMatch Match(bool first=true)
    {
        DeckLine Row(string name,int n=1)=>new(name,n,"","","nonfoil",DeckZone.Main);
        var d=new TrainingDeck("Zones","",[Row("Forest",60),..Cards.Skip(1).Select(c=>Row(c.Name))]);
        var m=new TrainingMatch(d,d,Cards.ToDictionary(c=>c.Name),40,false,first,1984){StopAll=true};
        foreach(var t in new[]{m.You,m.Bot})
        {
            foreach(var c in t.In(Hand)) t.Move(c.Id,Library,bottom:true);
            t.Move(t.In(Library).First(c=>c.Copy.Name=="Forest").Id,Library);
        }
        return m;
    }
    static PlayCard Put(PracticeTable t,string name,PlayZone zone=Field)
    {
        var c=t.In(Library).First(p=>p.Copy.Name==name);
        t.Move(c.Id,zone);return t.Find(c.Id)!;
    }
    static void Reach(TrainingMatch m,DuelStep step)
    {
        for(int i=0;i<30 && m.Step!=step;i++) Assert.Empty(m.Advance());
        Assert.Equal(step,m.Step);
    }
    [Theory]
    [InlineData("Brawn","Forest","Trample")]
    [InlineData("Brawn","Tomb","Trample")]
    [InlineData("Wonder","Island","Flying")]
    [InlineData("Filth","Swamp","Swampwalk")]
    [InlineData("Valor","Plains","First strike")]
    [InlineData("Anger","Mountain","Haste")]
    public void ContinuousGrantsAreScopedAndNeverStack(string source,string land,string keyword)
    {
        var m=Match();var t=m.You;Reach(m,DuelStep.Main);
        var grant=Put(t,source,Graveyard);var a=Put(t,"A");var other=Put(m.Bot,"A");
        Put(t,"Green source");Put(m.Bot,land);
        Assert.False(m.Has(a,keyword));var condition=Put(t,land);t.Change(condition.Id,tap:true);
        Assert.True(m.Has(a,keyword));Assert.False(m.Has(other,keyword));Assert.False(m.Has(condition,keyword));
        t.CreateToken("Pest 1/1",0,0);Assert.True(m.Has(t.In(Field)[^1],keyword));
        Assert.Empty(m.StackItems);Assert.Contains(source,m.GrantDetail(a));
        m.Assist();Assert.Empty(m.AssistedLeave(condition.Id,true));Assert.False(m.Has(a,keyword));
        Assert.True(m.Undo(confirmed:true));Assert.True(m.Has(m.You.Find(a.Id)!,keyword));
        m.You.Move(grant.Id,Exile);Assert.False(m.Has(m.You.Find(a.Id)!,keyword));
    }
    [Theory]
    [InlineData(false,6)]
    [InlineData(true,9)]
    public void TrampleRecheckedBetweenBlockingAndDamage(bool remove,int life)
    {
        var m=Match();var t=m.You;Reach(m,DuelStep.Main);
        var a=Put(t,"Giant");Put(t,"Forest");Put(t,"Brawn",Graveyard);
        var crypt=Put(t,"Crypt");Put(m.Bot,"A");m.Bot.Adjust(-31);
        Reach(m,DuelStep.Attack);Assert.Empty(m.ToggleAttack(a));m.Advance();Reach(m,DuelStep.Block);
        Assert.Single(m.Blocks);Assert.Contains("≈ 3",m.Forecast);
        if(remove)
        {
            Assert.Empty(m.ExileGraveyard(crypt.Id,true));Assert.True(m.Has(a,"Trample"));
            m.Advance();Assert.False(m.Has(a,"Trample"));Assert.Contains("≈ 0",m.Forecast);
        }
        Reach(m,DuelStep.Damage);Assert.Equal(life,m.Bot.Life);
    }
    [Fact]
    public void LosingValorAfterFirstStrikeDoesNotGrantASecondHit()
    {
        var m=Match();var t=m.You;Reach(m,DuelStep.Main);
        var a=Put(t,"Giant");Put(t,"Plains");Put(t,"Valor",Graveyard);
        var crypt=Put(t,"Crypt");Reach(m,DuelStep.Attack);
        Assert.Empty(m.ToggleAttack(a));m.Advance();Reach(m,DuelStep.FirstStrike);
        Assert.Equal(35,m.Bot.Life);Assert.Empty(m.ExileGraveyard(crypt.Id,true));m.Advance();
        Assert.False(m.Has(a,"First strike"));Assert.True(m.Undo(confirmed:true));Assert.True(m.Redo());
        Reach(m,DuelStep.Damage);Assert.Equal(35,m.Bot.Life);
    }
    [Fact]
    public void AIUsesFlyingFromItsOwnGraveyard()
    {
        var m=Match(false);var flyer=Put(m.Bot,"A");Put(m.Bot,"Island");Put(m.Bot,"Wonder",Graveyard);
        var blocker=Put(m.You,"A");Reach(m,DuelStep.Block);
        Assert.Contains(flyer.Id,m.Attackers);Assert.Equal("BadBlock",m.Block(flyer.Id,blocker));
    }
    [Fact]
    public void LandTypeEffectsChangeBothManaAndGraveyardConditions()
    {
        var m=Match();var t=m.You;var a=Put(t,"A");var island=Put(t,"Island");Put(t,"Brawn",Graveyard);
        var forest=Put(m.Bot,"Yavimaya");Put(t,"Urborg");
        Assert.True(m.Has(a,"Trample"));Assert.Contains("G",m.Colors(island));Assert.Contains("B",m.Colors(island));
        m.Bot.Move(forest.Id,Graveyard);Assert.False(m.Has(a,"Trample"));Assert.DoesNotContain("G",m.Colors(island));
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BogTargetsPlayerAndBloodghastMayReturnFirst(bool accept)
    {
        var m=Match();var t=m.You;Reach(m,DuelStep.Main);
        var a=Put(t,"A");Put(t,"Forest");Put(t,"Brawn",Graveyard);var ghast=Put(t,"Ghast",Graveyard);
        var bog=Put(t,"Bog",Hand);Assert.Empty(m.Cast(bog,0,0));Assert.True(t.Find(bog.Id)!.Tapped);
        Assert.Equal(Decision.Order,m.Choice);int n=Array.FindIndex(m.OrderOptions,i=>i.Effect.Code==Op.LandReturn);
        Assert.Empty(m.OrderTriggers(n,1-n));Assert.Equal(Decision.GraveTarget,m.Choice);
        Assert.Empty(m.ChooseGraveyard(true));Assert.True(m.Has(a,"Trample"));
        m.Advance();Assert.Equal(Decision.MayReturn,m.Choice);Assert.Empty(m.MayReturn(accept));
        Assert.True(m.Has(a,"Trample"));m.Advance();
        Assert.False(m.Has(a,"Trample"));Assert.Equal(accept?Field:Exile,t.Find(ghast.Id)!.Zone);
    }
    [Fact]
    public void GraveyardActivationCanBeAnsweredAndDoesNotFollowTheCard()
    {
        var m=Match();var t=m.You;Reach(m,DuelStep.Main);
        var pest=Put(t,"Pest",Graveyard);var crypt=Put(t,"Crypt");
        Assert.Equal("NeedMana",m.ReturnTapped(pest.Id));Put(t,"Swamp");Put(t,"Forest");
        Assert.Empty(m.ReturnTapped(pest.Id));Assert.Empty(m.ExileGraveyard(crypt.Id,true));
        m.Advance();Assert.Equal(Exile,t.Find(pest.Id)!.Zone);
        Assert.Empty(m.Cast(Put(t,"Pull",Hand),0,0,target:pest.Id));m.Advance();m.Advance();
        Assert.Equal(Graveyard,t.Find(pest.Id)!.Zone);t.UntapAll();
        Assert.Empty(m.ReturnTapped(pest.Id));m.Advance();Assert.True(t.Find(pest.Id)!.Tapped);
        Assert.Equal(Field,t.Find(pest.Id)!.Zone);
    }
    [Fact]
    public void CastFromExileObeysTimingCostAndCounterspell()
    {
        var m=Match();var t=m.You;var griffin=Put(t,"Griffin",Exile);
        m.Advance();Assert.NotEmpty(m.Cast(griffin,0,0));Reach(m,DuelStep.Main);
        Assert.Equal("NeedMana",m.Cast(griffin,0,0));var island=Put(t,"Island");
        Assert.NotEmpty(m.Cast(Put(t,"A",Exile),0,0));Assert.False(t.Find(island.Id)!.Tapped);
        Assert.Empty(m.Cast(griffin,0,0));Assert.True(t.Find(island.Id)!.Tapped);
        Assert.Empty(m.Cast(Put(t,"Counter",Hand),0,0,target:griffin.Id));m.Advance();
        Assert.Equal(Graveyard,t.Find(griffin.Id)!.Zone);Assert.NotEmpty(m.Cast(griffin,0,0));
    }
    [Fact]
    public void ScourgeEvadesOpposingTargetThenBotCastsItFromExile()
    {
        var m=Match();var t=m.You;Reach(m,DuelStep.Main);var unit=Put(m.Bot,"Scourge");
        Assert.Empty(m.Cast(Put(t,"Kill",Hand),0,0,target:unit.Id));
        Assert.Equal(Op.EvadeTarget,m.StackItems[^1].Effect.Code);
        m.Advance();Assert.Equal(Exile,m.Bot.Find(unit.Id)!.Zone);m.Advance();Assert.Empty(m.StackItems);
        for(int i=0;i<35 && m.Bot.Find(unit.Id)!.Zone!=Field;i++) Assert.Empty(m.Advance());
        Assert.Equal(Field,m.Bot.Find(unit.Id)!.Zone);
    }
    [Fact]
    public void UpkeepReturnAndConditionalCasting()
    {
        var m=Match();var t=m.You;var nabob=Put(t,"Nabob",Graveyard);m.Advance();m.Advance();
        Assert.Equal(Decision.MayReturn,m.Choice);Assert.Empty(m.MayReturn(true));
        Assert.Equal(Hand,t.Find(nabob.Id)!.Zone);Reach(m,DuelStep.Main);
        var crawler=Put(t,"Crawler",Graveyard);Assert.NotEmpty(m.Cast(crawler,0,0));Put(t,"B");
        Assert.Empty(m.Cast(crawler,0,0));m.Advance();
        var squee=Put(t,"Squee",Exile);Assert.Empty(m.Cast(squee,0,0));m.Advance();
        t.Move(squee.Id,Graveyard);Assert.Empty(m.Cast(squee,0,0));
    }
}
