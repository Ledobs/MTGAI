using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;

public partial class AbilityLanguageTests
{
    const string Ramp="Enchant Forest\nAs this Aura enters, choose a color.\nWhenever enchanted Forest is tapped for mana, its controller adds an additional one mana of the chosen color.";
    const string Freeze="Split second\nUntil end of turn, creatures target player controls lose all abilities and have base power and toughness 0/2.";
    const string Copies="As an additional cost to cast this spell, you may sacrifice one or more creatures. When you do, copy this spell for each creature sacrificed this way.\nYou draw a card and lose 1 life.";

    [Theory]
    [InlineData("{B}","G")]
    [InlineData("{G}{B}","")]
    [InlineData("{G}","B")]
    public void AuraProducesTwoUnitsWithASingleTap(string cost,string rest)
    {
        var m=TableWithCosts(new(){{"Test",cost}},("Ramp",Ramp,"Enchantment — Aura"),("Test","Draw a card.","Instant"));
        var land=m.You.In(Field).Single();
        var aura=Place(m.You,"Ramp",Hand);
        Assert.NotEmpty(m.Cast(aura,0,0));
        Assert.Empty(m.Cast(aura,0,0,target:land.Id));m.Advance();
        Assert.Equal(Decision.AuraColor,m.Choice);Assert.False(m.Priority);
        Assert.NotEmpty(m.ChooseAuraColor('C'));Assert.Empty(m.ChooseAuraColor('B'));
        Assert.Equal(2,m.Resources(true));
        Assert.Empty(m.Cast(Place(m.You,"Test",Hand),0,0));
        Assert.True(m.You.Find(land.Id)!.Tapped);Assert.Equal(rest,m.Pool(true));
        m.You.Move(land.Id,Graveyard);m.You.Move(land.Id,Field);
        m.Advance();Assert.Equal(Graveyard,m.You.Find(aura.Id)!.Zone);
    }

    [Fact]
    public void SplitSecondAllowsManaAndAffectsOnlyTheOriginalGroup()
    {
        var m=Duel(("Silence",Freeze,"Instant"),("Reply","Draw a card.","Instant"),
            ("Early","Flying\n{T}: Draw a card.","Creature"),("Late","Flying","Creature"));
        var early=Place(m.You,"Early",Field);
        m.You.Change(early.Id,counters:1);
        var activation=m.Activations(m.You).Single().Instruction;
        var reply=Place(m.You,"Reply",Hand);
        Assert.Empty(m.Cast(Place(m.You,"Silence",Hand),0,0,target:TrainingMatch.Self));
        Assert.True(m.SplitLocked);Assert.NotEmpty(m.Cast(reply,0,0));
        Assert.NotEmpty(m.ActivatePlan(early.Id,activation));
        Assert.Empty(m.TapMana(m.You.In(Field).First(m.IsLand),'G'));
        Assert.Empty(m.Advance());Assert.False(m.SplitLocked);
        var current=m.You.Find(early.Id)!;
        Assert.False(m.Has(current,"Flying"));Assert.Equal(1,m.Power(current));Assert.Equal(3,m.Health(current));
        Assert.NotEmpty(m.ActivatePlan(early.Id,activation));
        Assert.True(m.Has(Place(m.You,"Late",Field),"Flying"));
        Assert.Empty(m.Cast(reply,0,0));m.Advance();
        Until(m,DuelStep.End);m.Advance();
        Assert.True(m.Has(m.You.Find(early.Id)!,"Flying"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void OptionalSacrificeMakesIndependentStackCopies(int count)
    {
        var m=Duel(("Copies",Copies,"Instant"),("A","","Creature"),("B","","Creature"));
        var a=Place(m.You,"A",Field);var b=Place(m.You,"B",Field);
        var spell=Place(m.You,"Copies",Hand);
        Assert.NotEmpty(m.Cast(spell,0,0,extras:new(Sacrifices:[a.Id,a.Id])));
        Assert.Empty(m.Cast(spell,0,0,extras:new(Sacrifices:new[]{a.Id,b.Id}.Take(count).ToArray())));
        if(count>0)
        {
            Assert.Equal(Op.CopyTrigger,m.StackItems[^1].Effect.Code);
            Assert.Equal(2,m.You.In(Graveyard).Length);
            m.Advance();Assert.Equal(2,m.StackItems.Count(i=>i.IsCopy));
        }
        Assert.Equal(count+1,m.StackItems.Select(i=>i.Source.Id).Distinct().Count());
        for(int i=0;i<=count;i++)
        {
            Assert.Empty(m.Advance());Assert.Equal(count-i,m.StackItems.Count);
            Assert.Equal(i+1,m.DrawsThisTurn(true));Assert.Equal(19-i,m.You.Life);
        }
        Assert.Single(m.You.In(Graveyard),p=>p.Copy.Name=="Copies");
    }

    [Fact]
    public void AttackingAWalkerRemovesLoyaltyWithoutDamagingPlayer()
    {
        var m=OracleTrial.Prepare(Walker(4));
        var c=m.You.In(Hand).Single();
        m.Cast(c,0,0);m.Advance();
        var blocker=m.You.In(Field).First(m.Creature);
        m.You.Change(blocker.Id,tap:true);
        Until(m,DuelStep.Attack);m.Advance();
        Until(m,DuelStep.Upkeep);Until(m,DuelStep.Block);
        Assert.Contains("Prototype",m.Forecast);
        Until(m,DuelStep.Damage);
        Assert.Equal(2,m.You.Find(c.Id)!.Loyalty);
        Assert.Equal(20,m.You.Life);
    }

    static OracleCard Walker(int start)=>OracleTrial.Card("Legendary Planeswalker — Test",
        "+2: You may sacrifice another permanent. If you do, you gain 1 life and draw a card.\n"+
        "−3: Destroy target nonland permanent with mana value 3 or less.\n"+
        "−9: You get an emblem with \"Whenever a creature you control deals combat damage to a player, that player loses the game.\"") with {Loyalty=start};

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LoyaltyPaidOnceEvenWhenSacrificeDeclined(bool pay)
    {
        var m=OracleTrial.Prepare(Walker(4));
        var card=m.You.In(Hand).Single();
        Assert.Empty(m.Cast(card,0,0));m.Advance();
        var source=m.You.Find(card.Id)!;
        var up=m.LoyaltyOptions(source).Single(i=>i.LoyaltyDelta==2);
        Assert.Equal(4,source.Loyalty);Assert.Empty(m.ActivateLoyalty(source.Id,up));
        Assert.Equal(6,m.You.Find(card.Id)!.Loyalty);m.Advance();
        Assert.False(m.Priority);Assert.NotEmpty(m.OfferLoyalty(card.Id));
        Assert.Empty(m.OfferLoyalty(pay?m.LoyaltyVictims[0].Id:null));
        Assert.Equal(pay?21:20,m.You.Life);Assert.Equal(pay?1:0,m.DrawsThisTurn(true));
        Assert.NotEmpty(m.ActivateLoyalty(source.Id,up));
    }

    [Fact]
    public void NegativeLoyaltySurvivesSourceAndCannotDestroyLand()
    {
        var m=OracleTrial.Prepare(Walker(3));
        var c=m.You.In(Hand).Single();m.Cast(c,0,0);m.Advance();
        var options=m.LoyaltyOptions(m.You.Find(c.Id)!).ToArray();
        var victim=m.Bot.In(Field).First(m.Creature);
        Assert.NotEmpty(m.ActivateLoyalty(c.Id,options[2]));
        Assert.NotEmpty(m.ActivateLoyalty(c.Id,options[1],m.Bot.In(Field).First(m.IsLand).Id));
        Assert.Empty(m.ActivateLoyalty(c.Id,options[1],victim.Id));
        Assert.Equal(Graveyard,m.You.Find(c.Id)!.Zone);m.Advance();
        Assert.DoesNotContain(m.Bot.In(Field),p=>p.Id==victim.Id);
    }

    [Fact]
    public void EmblemWinsOnlyAfterItsCombatTriggerResolves()
    {
        var m=OracleTrial.Prepare(Walker(9));
        var c=m.You.In(Hand).Single();m.Cast(c,0,0);m.Advance();
        Assert.Empty(m.ActivateLoyalty(c.Id,m.LoyaltyOptions(m.You.Find(c.Id)!).Single(a=>a.LoyaltyDelta==-9)));
        m.Advance();Assert.True(m.HasEmblem(true));Assert.Equal(Graveyard,m.You.Find(c.Id)!.Zone);
        m.Bot.Change(m.Bot.In(Field).First(m.Creature).Id,tap:true);
        Until(m,DuelStep.Attack);m.ToggleAttack(m.You.In(Field).First(m.Creature));
        Until(m,DuelStep.Damage);
        Assert.Equal(Op.EmblemLoss,m.StackItems.Single().Effect.Code);Assert.Equal(0,m.Wins);
        m.Advance();Assert.Equal(1,m.Wins);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DelayedPreparationNeedsSameSourceThenPaysForX(bool leave)
    {
        const string text="Whenever you attack, target creature gains deathtouch until end of turn. Whenever that creature deals combat damage to a player this combat, this creature becomes prepared.";
        var probe=OracleTrial.Card("Creature — Cleric // Sorcery",text) with {FrontText=text,
            Prepare=new("Drain","{X}{B}{B}","Sorcery","Each opponent loses X life. You gain life equal to the life lost this way.")};
        var m=OracleTrial.Prepare(probe);
        var source=m.You.In(Hand).Single();m.Cast(source,0,0);m.Advance();
        m.Bot.Change(m.Bot.In(Field).First(m.Creature).Id,tap:true);
        var bear=m.You.In(Field).First(c=>c.Token);
        Until(m,DuelStep.Attack);m.ToggleAttack(bear);m.Advance();
        Assert.Equal(Decision.PrepareTarget,m.Choice);m.SelectPrepareTarget(bear.Id);m.Advance();
        Assert.True(m.Has(m.You.Find(bear.Id)!,"Deathtouch"));
        if(leave){m.You.Move(source.Id,Hand);m.You.Move(source.Id,Field);}
        Until(m,DuelStep.Damage);
        Assert.Equal(Op.Prepare,m.StackItems.Single().Effect.Code);m.Advance();
        Assert.Equal(!leave,m.You.Find(source.Id)!.Prepared);
        Assert.NotEmpty(m.CastPrepared(source.Id,1));
        Until(m,DuelStep.Second);
        if(leave){Assert.NotEmpty(m.CastPrepared(source.Id,0));return;}
        foreach(var land in m.You.In(Field).Where(m.IsLand).Take(2))
            m.You.CreateToken("Source",0,0,definition:new("Source","black",0,0,[],[new(Op.Mana,"",Mana:new("B"))],"Artifact"));
        Assert.NotEmpty(m.CastPrepared(source.Id,15));Assert.True(m.You.Find(source.Id)!.Prepared);
        Assert.Empty(m.CastPrepared(source.Id,2));Assert.False(m.You.Find(source.Id)!.Prepared);
        Assert.Equal("Drain",m.StackItems.Single().Source.Copy.Name);
        m.Advance();Assert.Equal(22,m.You.Life);Assert.Equal(16,m.Bot.Life);Assert.Empty(m.You.In(Graveyard));
    }
}
