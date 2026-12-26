using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;

public partial class AbilityLanguageTests
{
    [Fact]
    public void SacrificeCostCommitsBeforeResponsesAndReadsLastToughness()
    {
        var m=Duel(("Watcher","Whenever another creature you control dies, you gain life equal to its toughness.","Creature"),
            ("Source","{G}, Sacrifice a creature: Destroy target nonblack creature.","Enchantment"),
            ("Unit","","Creature"),("Stop","Counter target activated or triggered ability.","Instant"));
        var watcher=Place(m.You,"Watcher",Field);
        var source=Place(m.You,"Source",Field);
        var unit=Place(m.You,"Unit",Field);
        var enemy=Place(m.Bot,"Unit",Field);
        m.You.Change(unit.Id,counters:3);
        var a=Assert.Single(m.Activations(m.You)).Instruction;
        Assert.NotEmpty(m.ActivatePlan(source.Id,a,enemy.Id,enemy.Id));
        Assert.Equal(1,m.Resources(true));Assert.Empty(m.StackItems);
        Assert.Empty(m.ActivatePlan(source.Id,a,enemy.Id,unit.Id));
        Assert.Equal(Graveyard,m.You.Find(unit.Id)!.Zone);Assert.Equal(0,m.Resources(true));
        Assert.Equal(watcher.Id,m.StackItems[^1].Source.Id);Assert.Equal(20,m.You.Life);
        m.Advance();Assert.Equal(25,m.You.Life);
        var key=Assert.Single(m.StackItems).Key;
        Assert.Empty(m.Cast(Place(m.You,"Stop",Hand),0,0,target:key));m.Advance();
        Assert.Empty(m.StackItems);Assert.Equal(Field,m.Bot.Find(enemy.Id)!.Zone);
        Assert.Equal(Graveyard,m.You.Find(unit.Id)!.Zone);
    }

    [Fact]
    public void GraveyardBonusAndSearchAreIndependentOfTheSacrificedObject()
    {
        var m=Duel(("Scholar","This creature gets +1/+1 for each creature card in your graveyard.\n{T}, Sacrifice another creature: Search your library for a land card, put it onto the battlefield tapped, then shuffle.","Creature"),
            ("Other","","Creature"));
        var source=Place(m.You,"Scholar",Field);
        var other=Place(m.You,"Other",Field);
        var a=Assert.Single(m.Activations(m.You)).Instruction;
        Assert.NotEmpty(m.ActivatePlan(source.Id,a,offering:source.Id));
        Assert.Empty(m.ActivatePlan(source.Id,a,offering:other.Id));
        Assert.True(m.You.Find(source.Id)!.Tapped);Assert.Equal(3,m.Power(source));
        Assert.Equal(Decision.None,m.Choice);m.Advance();
        Assert.False(m.Priority);var land=m.SearchOptions.First();
        Assert.Empty(m.ChooseSearch(land.Id));Assert.True(m.You.Find(land.Id)!.Tapped);
        m.You.Move(other.Id,Exile);Assert.Equal(2,m.Power(source));
    }

    [Fact]
    public void SorcerySpeedChecksTargetBeforeTheSacrificeAndDoesNotReuseIt()
    {
        var m=Duel(("Vessel","{G}, {T}, Sacrifice a creature: Return target creature card from your graveyard to the battlefield. Activate only as a sorcery.","Artifact"),
            ("Old","","Creature"),("New","","Creature"),("Pause","Draw a card.","Instant"));
        var source=Place(m.You,"Vessel",Field);var unit=Place(m.You,"New",Field);
        var old=Place(m.You,"Old",Graveyard);
        var a=Assert.Single(m.Activations(m.You)).Instruction;
        Assert.NotEmpty(m.ActivatePlan(source.Id,a,unit.Id,unit.Id));
        Assert.Empty(m.Cast(Place(m.You,"Pause",Hand),0,0));
        Assert.NotEmpty(m.ActivatePlan(source.Id,a,old.Id,unit.Id));m.Advance();
        Assert.Empty(m.ActivatePlan(source.Id,a,old.Id,unit.Id));
        Assert.Equal(Graveyard,m.You.Find(unit.Id)!.Zone);
        Assert.Equal(Graveyard,m.You.Find(old.Id)!.Zone);
        m.Advance();Assert.Equal(Field,m.You.Find(old.Id)!.Zone);
    }

    [Fact]
    public void BothPlayersSacrificingGenerateSeparateTeamTriggersInActivePlayerOrder()
    {
        var m=Duel(("Team","Whenever a player sacrifices another permanent, put a +1/+1 counter on each creature you control.","Creature"),
            ("Cost","Sacrifice this artifact: Draw a card.","Artifact"));
        var mine=Place(m.You,"Team",Field);var theirs=Place(m.Bot,"Team",Field);
        Place(m.You,"Cost",Field);Assert.Empty(Activate(m));
        Assert.Equal(3,m.StackItems.Count);
        Assert.False(m.StackItems[^1].Human);
        m.Advance();Assert.Equal(1,m.Bot.Find(theirs.Id)!.Counters);Assert.Equal(0,m.You.Find(mine.Id)!.Counters);
        m.Advance();Assert.Equal(1,m.You.Find(mine.Id)!.Counters);Assert.Empty(m.You.Hand);
        m.Advance();Assert.Single(m.You.Hand);
    }

    [Fact]
    public void DeathCountAffectsOnlyLaterNontokenEntriesAndUndoRestoresIt()
    {
        var m=Duel(("Team","Nontoken creatures you control enter with an additional +1/+1 counter on them for each creature that died under your control this turn.","Creature"),
            ("Cost","Sacrifice this creature: Draw a card.","Creature"),("New","","Creature"));
        Place(m.You,"Team",Field);Place(m.You,"Cost",Field);
        var unit=Place(m.You,"New",Hand);
        Assert.Empty(Activate(m));m.Advance();
        Assert.Empty(m.Cast(unit,0,0));m.Advance();
        Assert.Equal(1,m.You.Find(unit.Id)!.Counters);
        Assert.True(m.Undo(confirmed:true));Assert.True(m.Redo());
        Assert.Equal(1,m.You.Find(unit.Id)!.Counters);
    }

    [Fact]
    public void ReorderNeverDiscardsOrSignalsScry()
    {
        var m=Trial("At the beginning of your upkeep, you may look at the top three cards of your library, then put them back in any order.\nWhenever you scry, you gain 1 life.","Enchantment");
        Until(m,DuelStep.Upkeep);Until(m,DuelStep.Main);Until(m,DuelStep.Upkeep);
        Assert.True(m.HumanTurn);Assert.Single(m.StackItems);m.Advance();
        Assert.Empty(m.AcceptProgram(true));Assert.Equal(EffectKind.Reorder,m.Inspection);
        int before=m.You.Life;
        var ids=m.Inspected.Select(c=>c.Id).Reverse().ToArray();
        Assert.Equal(3,ids.Length);Assert.NotEmpty(m.Arrange(ids[..2],ids[2..]));
        Assert.Empty(m.Arrange(ids,[]));Assert.Empty(m.StackItems);
        Assert.Equal(ids,m.You.In(Library).Take(3).Select(c=>c.Id));
        Assert.Equal(before,m.You.Life);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SearchDestinationIsChosenDuringResolution(bool grave)
    {
        var m=Duel(("Find","Search your library for a creature card, reveal it, put it into your hand or graveyard, then shuffle.","Instant"),("Unit","","Creature"));
        Assert.Empty(m.Cast(Place(m.You,"Find",Hand),0,0));m.Advance();
        var unit=Assert.Single(m.SearchOptions);Assert.False(m.Priority);
        Assert.Empty(m.ChooseSearch(unit.Id,grave));Assert.Equal(grave?Graveyard:Hand,m.You.Find(unit.Id)!.Zone);
        Assert.Empty(m.StackItems);
    }

    [Fact]
    public void LandSearchBelongsToTheControllerOfTheDestroyedPermanent()
    {
        var m=Duel(("Removal","Destroy target permanent an opponent controls. Its controller may search their library for a basic land card, put it onto the battlefield, then shuffle.","Instant"),
            ("Unit","When this creature dies, you gain 1 life.","Creature"));
        var unit=Place(m.You,"Unit",Field);
        Place(m.Bot,"Removal",Hand);
        Assert.Empty(m.Advance());Assert.False(Assert.Single(m.StackItems).Human);
        Assert.Empty(m.Advance());Assert.Equal(Decision.SearchOffer,m.Choice);
        Assert.Single(m.StackItems);Assert.Equal(20,m.You.Life);Assert.Empty(m.SearchOptions);
        Assert.Empty(m.AcceptSearch(true));var land=m.SearchOptions.First();
        Assert.Empty(m.ChooseSearch(land.Id));Assert.Equal(Field,m.You.Find(land.Id)!.Zone);
        Assert.Equal(unit.Id,Assert.Single(m.StackItems).Source.Id);
        Assert.Equal(20,m.You.Life);m.Advance();Assert.Equal(21,m.You.Life);
    }

    [Fact]
    public void RegenerationIsAOneUseReplacementAndNotAResurrection()
    {
        var m=Duel(("Shield","{G}: Regenerate target creature.","Enchantment"),
            ("Unit","","Creature"),("Kill","Destroy target creature.","Instant"),("Again","Destroy target creature.","Instant"));
        Place(m.Bot,"Shield",Field);var unit=Place(m.Bot,"Unit",Field);
        Assert.Empty(m.Cast(Place(m.You,"Kill",Hand),0,0,target:unit.Id));
        m.Advance();Assert.Equal(2,m.StackItems.Count);m.Advance();
        Assert.Equal(1,m.Bot.Find(unit.Id)!.Regeneration);m.Advance();
        Assert.True(m.Bot.Find(unit.Id)!.Tapped);Assert.Equal(0,m.Bot.Find(unit.Id)!.Regeneration);
        Assert.Empty(m.Cast(Place(m.You,"Again",Hand),0,0,target:unit.Id));m.Advance();
        Assert.Equal(Graveyard,m.Bot.Find(unit.Id)!.Zone);
    }

    [Fact]
    public void HybridAndFilterManaCanPayOnlyOnceAndRemainOnTheCorrectSide()
    {
        var m=TableWithCosts(new(){{"Unit","{B}{B/G}"}},("Unit","","Creature"),
            ("Filter","{T}: Add {C}.\n{B/G}, {T}: Add {B}{B}, {B}{G}, or {G}{G}.","Land"));
        var land=Place(m.You,"Filter",Field);
        Assert.Equal(3,m.ManaOptions(land).Count());
        var unit=Place(m.You,"Unit",Hand);
        Assert.Null(m.Proposal(unit,[land.Id]));
        var plan=m.Proposal(unit)!;
        Assert.Equal(2,plan.Sources.Length);Assert.NotNull(plan.Route);
        Assert.Empty(m.Cast(unit,0,0,sources:plan.Sources));
        Assert.Single(m.StackItems);Assert.All(m.You.In(Field),c=>Assert.True(c.Tapped));
        Assert.Equal("",m.Pool(true));Assert.Equal(1,m.Resources(false));
    }
    [Fact]
    public void ManaCountsCurrentLandTypesAndDevotionAndConsumesItsInputs()
    {
        var m=TableWithCosts(new(){{"Unit","{B/G}{G}"}},("Unit","","Creature"),
            ("Shrine","{2}, {T}: Choose a color. Add an amount of mana of that color equal to your devotion to that color.","Land"),
            ("Vault","{2}, {T}: Add {B} for each Swamp you control.","Land"),("Change","Each land is a Swamp in addition to its other land types.","Land"));
        var land=Place(m.You,"Vault",Field);var shrine=Place(m.You,"Shrine",Field);
        Place(m.You,"Unit",Field);Place(m.You,"Forest",Field);
        var option=m.ManaOptions(shrine).Single(r=>r.Output=="GG");
        Assert.Empty(m.Produce(option));Assert.Empty(m.StackItems);
        Assert.Equal("GG",m.Pool(true));Assert.True(m.Undo(confirmed:true));
        Assert.Empty(m.ManaOptions(land));
        Place(m.You,"Change",Field);
        Assert.Empty(m.Produce(Assert.Single(m.ManaOptions(land))));
        Assert.Equal("BBBBB",m.Pool(true));Assert.Empty(m.StackItems);
        Assert.Empty(m.Pool(false));Assert.NotEmpty(m.Produce(option));
    }

    [Fact]
    public void SpawnCanSacrificeForManaImmediatelyAndStillTriggersDeath()
    {
        var m=Trial("When this creature enters, create a 0/1 colorless Eldrazi Spawn creature token. It has \"Sacrifice this token: Add {C}.\"\nWhenever another creature you control dies, draw a card.");
        m.Advance();
        var token=m.You.In(Field).Single(c=>c.Definition?.Type=="Eldrazi Spawn");
        var route=Assert.Single(m.ManaOptions(token));
        Assert.Empty(m.Produce(route));Assert.Equal("C",m.Pool(true));
        Assert.Null(m.You.Find(token.Id));Assert.NotEmpty(m.Produce(route));
        Assert.Single(m.StackItems);Assert.Empty(m.You.Hand);m.Advance();Assert.Single(m.You.Hand);
    }

    [Fact]
    public void FoodIsBasedOnActualEntriesAndCanPayForProtection()
    {
        var m=Duel(("Cook","At the beginning of your end step, create a number of Food tokens equal to the number of nontoken creatures you had enter the battlefield under your control this turn.\n{1}, Sacrifice a Food: Target creature gains indestructible until end of turn. Tap it.","Creature"));
        var cook=Place(m.You,"Cook",Hand);Assert.Empty(m.Cast(cook,0,0));m.Advance();
        Until(m,DuelStep.End);m.Advance();
        var food=Assert.Single(m.You.In(Field),c=>c.Token);
        var ability=m.Activations(m.You).Single(a=>a.Source.Id==cook.Id);
        Assert.Empty(m.ActivatePlan(cook.Id,ability.Instruction,cook.Id,food.Id));
        Assert.Null(m.You.Find(food.Id));Assert.False(m.You.Find(cook.Id)!.Tapped);
        m.Advance();Assert.True(m.You.Find(cook.Id)!.Tapped);Assert.True(m.Has(m.You.Find(cook.Id)!,"Indestructible"));
    }

    [Fact]
    public void DecayedCreatesAnAttackTriggerAndThenADelayedSacrifice()
    {
        var m=Duel(("Unit","Decayed","Creature"));
        var creature=Place(m.You,"Unit",Field);Until(m,DuelStep.Attack);
        Assert.Empty(m.ToggleAttack(creature));m.Advance();
        Assert.Equal(Op.DecayedAttack,Assert.Single(m.StackItems).Effect.Code);
        m.Advance();Until(m,DuelStep.EndCombat);
        Assert.Equal(Op.DecayedSacrifice,Assert.Single(m.StackItems).Effect.Code);
        Assert.Equal(Field,m.You.Find(creature.Id)!.Zone);Assert.Equal(18,m.Bot.Life);
        m.Advance();Assert.Equal(Graveyard,m.You.Find(creature.Id)!.Zone);
    }

    [Fact]
    public void CombatDamageAndMinusCountersTriggerIndependently()
    {
        var m=Duel(("Unit","Whenever this creature deals combat damage to a player, you may put a -1/-1 counter on target creature.\nWhenever you put one or more -1/-1 counters on a creature, create a 1/1 green Snake creature token with deathtouch.","Creature"));
        var creature=Place(m.You,"Unit",Field);Until(m,DuelStep.Attack);
        m.ToggleAttack(creature);m.Advance();Until(m,DuelStep.Damage);
        Assert.Equal(creature.Id,Assert.Single(m.StackItems).Target);m.Advance();
        Assert.Empty(m.AcceptProgram(true));Assert.Equal(1,m.Health(m.You.Find(creature.Id)!));
        Assert.Single(m.StackItems);Assert.DoesNotContain(m.You.In(Field),c=>c.Token);
        m.Advance();Assert.True(m.Has(m.You.In(Field).Single(c=>c.Token),"Deathtouch"));
    }

    [Fact]
    public void LifeXIsACostAndCounteringTheSpellDoesNotRefundIt()
    {
        var m=Duel(("Wave","As an additional cost to cast this spell, pay X life.\nAll creatures get -X/-X until end of turn.","Sorcery"),
            ("Stop","Counter target spell.","Instant"),("Unit","","Creature"));
        var unit=Place(m.You,"Unit",Field);var wave=Place(m.You,"Wave",Hand);
        Place(m.Bot,"Stop",Hand);
        Assert.NotEmpty(m.Cast(wave,0,0,variable:21));Assert.Equal(20,m.You.Life);
        Assert.Empty(m.Cast(wave,0,0,variable:3));Assert.Equal(17,m.You.Life);
        m.Advance();m.Advance();Assert.Equal(17,m.You.Life);Assert.Equal(20,m.Bot.Life);
        Assert.Equal(Field,m.You.Find(unit.Id)!.Zone);
    }

    [Fact]
    public void ManaXFollowsTheSpellIntoTheEnterTriggerAndIgnoresIndestructible()
    {
        var m=TableWithCosts(new(){{"Wave","{X}{G}"}},("Wave","When this permanent enters, each creature gets -X/-X until end of turn.","Enchantment"),
            ("Unit","Indestructible","Creature"));
        var unit=Place(m.Bot,"Unit",Field);var wave=Place(m.You,"Wave",Hand);
        Assert.NotEmpty(m.Cast(wave,0,0,variable:2));
        Place(m.You,"Forest",Field);Place(m.You,"Forest",Field);
        Assert.Empty(m.Cast(wave,0,0,variable:2));Assert.Equal(0,m.Resources(true));
        m.Advance();Assert.Equal(2,Assert.Single(m.StackItems).Amount);
        Assert.Equal(Field,m.Bot.Find(unit.Id)!.Zone);
        m.Advance();Assert.Equal(Graveyard,m.Bot.Find(unit.Id)!.Zone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AdditionalCostIsExclusiveAndHappensBeforePriority(bool pay)
    {
        var m=Duel(("Removal","As an additional cost to cast this spell, discard a card or pay 3 life.\nDestroy target creature or planeswalker.","Instant"),
            ("Unit","","Creature"),("Watcher","Whenever you discard a card, you gain 1 life.","Creature"));
        var enemy=Place(m.Bot,"Unit",Field);var unit=Place(m.You,"Unit",Hand);
        Place(m.You,"Watcher",Field);var removal=Place(m.You,"Removal",Hand);
        Assert.NotEmpty(m.Cast(removal,0,0,target:enemy.Id));
        Assert.NotEmpty(m.Cast(removal,0,0,target:enemy.Id,extras:new(PayLife:true,Discard:unit.Id)));
        Assert.NotEmpty(m.Cast(removal,0,0,target:enemy.Id,extras:new(Discard:removal.Id)));
        Assert.Equal(20,m.You.Life);Assert.Equal(2,m.You.Hand.Count);
        Assert.Empty(m.Cast(removal,0,0,target:enemy.Id,extras:pay?new(PayLife:true):new(Discard:unit.Id)));
        Assert.Equal(pay?17:20,m.You.Life);Assert.Equal(pay?Hand:Graveyard,m.You.Find(unit.Id)!.Zone);
        Assert.Equal(pay?1:2,m.StackItems.Count);
        if(!pay){m.Advance();Assert.Equal(21,m.You.Life);}
        Assert.Equal(Field,m.Bot.Find(enemy.Id)!.Zone);m.Advance();Assert.Equal(Graveyard,m.Bot.Find(enemy.Id)!.Zone);
    }

    [Fact]
    public void OffspringIsPaidOnceAndUsesLastKnownInformationAfterRemoval()
    {
        var m=Duel(("Parent","Offspring {G}\nFlying\nWhenever you gain life, each opponent loses 1 life.","Creature"),
            ("Kill","Destroy target creature.","Instant"),("Life","You gain 1 life.","Instant"));
        var parent=Place(m.You,"Parent",Hand);
        Assert.Empty(m.Cast(parent,0,0,extras:new(Offspring:true)));
        Assert.Equal(0,m.Resources(true));m.Advance();
        Assert.Equal(Op.Offspring,Assert.Single(m.StackItems).Effect.Code);
        Assert.Empty(m.Cast(Place(m.You,"Kill",Hand),0,0,target:parent.Id));
        m.Advance();Assert.Equal(Graveyard,m.You.Find(parent.Id)!.Zone);m.Advance();
        var token=Assert.Single(m.You.In(Field),c=>c.Token);
        Assert.True(m.Has(token,"Flying"));Assert.Equal(1,m.Power(token));Assert.Equal(1,m.Health(token));
        Assert.Empty(m.StackItems);
        Assert.Empty(m.Cast(Place(m.You,"Life",Hand),0,0));m.Advance();Assert.Single(m.StackItems);
        m.Advance();Assert.Equal(19,m.Bot.Life);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OptionalSacrificeIsPartOfResolutionAndItsTriggersWait(bool accept)
    {
        var m=Duel(("Guests","When Guests enter, you may sacrifice another creature or artifact. If you do, draw a card and create a Treasure token.","Creature"),
            ("Food","When this creature dies, you gain 1 life.","Creature"));
        var food=Place(m.You,"Food",Field);var guests=Place(m.You,"Guests",Hand);
        Assert.Empty(m.Cast(guests,0,0));m.Advance();Assert.Single(m.StackItems);
        Assert.True(m.Priority);m.Advance();Assert.Equal(Decision.OptionalSacrifice,m.Choice);
        Assert.False(m.Priority);Assert.Equal(food.Id,Assert.Single(m.OptionalVictims()).Id);
        Assert.NotEmpty(m.OfferPermanent(guests.Id));Assert.Empty(m.OfferPermanent(accept?food.Id:null));
        Assert.Equal(accept?1:0,m.You.Hand.Count);
        Assert.Equal(accept?1:0,m.You.In(Field).Count(c=>c.Token));Assert.Equal(20,m.You.Life);
        if(accept){Assert.Single(m.StackItems);m.Advance();Assert.Equal(21,m.You.Life);}
        else Assert.Empty(m.StackItems);
    }

    [Theory]
    [InlineData(0,0,4)]
    [InlineData(2,0,4)]
    [InlineData(2,1,4)]
    [InlineData(2,2,0)]
    public void MultipleTargetsAreCheckedByObjectAndZeroTargetsStillResolves(int count,int leave,int tokens)
    {
        var m=TableWithCosts(new(){{"Swarm","{X}{X}{G}"}},
            ("Swarm","Destroy up to X target artifacts and/or enchantments. Create twice X 1/1 green Insect creature tokens.","Sorcery"),
            ("Bell","","Artifact"),("Ward","","Enchantment"));
        for(int i=0;i<4;i++) Place(m.You,"Forest",Field);
        var bell=Place(m.Bot,"Bell",Field);var ward=Place(m.Bot,"Ward",Field);
        var spell=Place(m.You,"Swarm",Hand);
        Assert.NotEmpty(m.Cast(spell,0,0,variable:2,extras:new(Targets:[bell.Id,bell.Id])));
        Assert.NotEmpty(m.Cast(spell,0,0,variable:1,extras:new(Targets:[bell.Id,ward.Id])));
        Assert.Equal(5,m.Resources(true));
        var chosen=new[]{bell.Id,ward.Id}.Take(count).ToArray();
        Assert.Empty(m.Cast(spell,0,0,variable:2,extras:new(Targets:chosen)));
        Assert.Equal(0,m.Resources(true));Assert.Equal(count,Assert.Single(m.StackItems).Group.Length);
        foreach(var id in chosen.Take(leave)){m.Bot.Move(id,Exile);m.Bot.Move(id,Field);}
        Assert.Empty(m.Advance());Assert.Equal(tokens,m.You.In(Field).Count(c=>c.Token));
        Assert.Equal(count-leave,m.Bot.In(Graveyard).Length);
    }
}
