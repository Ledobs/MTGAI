using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;

public partial class AbilityLanguageTests
{
    const string AnyTutor="Search your library for a card, then shuffle and put that card on top. You lose 2 life.";
    [Fact]
    public void AssistedTutorStillRequiresResolutionAndDoesNotNeedManualDraw()
    {
        var m=Duel(("Map",AnyTutor,"Instant"),("Desired","","Creature"));
        var target=m.You.In(Library).Single(c=>c.Copy.Name=="Desired");
        Assert.NotEmpty(m.CorrectLibraryTop(target.Id));
        m.Assist();
        Assert.Empty(m.Cast(Place(m.You,"Map",Hand),0,0));Assert.True(m.SearchOnStack);
        Assert.False(m.CanCorrectLibrary);Assert.NotEmpty(m.CorrectLibraryTop(target.Id));
        Assert.Empty(m.Advance());Assert.Equal(Decision.Search,m.Choice);Assert.False(m.Priority);
        Assert.NotEmpty(m.CorrectLibraryTop(target.Id));
        Assert.Empty(m.ChooseSearch(target.Id));Assert.False(m.SearchOnStack);
        Assert.Equal(target,m.KnownLibraryTop);Assert.Empty(m.You.Hand);
        var other=m.You.In(Library)[1];
        Assert.Empty(m.CorrectLibraryTop(other.Id));
        Assert.Equal(other,m.KnownLibraryTop);Assert.Equal(0,m.DrawsThisTurn(true));
        Assert.True(m.Undo(confirmed:true));Assert.Equal(target,m.KnownLibraryTop);
        m.You.Shuffle();Assert.Null(m.KnownLibraryTop);
    }
    [Fact]
    public void ASecondSpellResolvesBeforeTheSearchChoice()
    {
        var m=Duel(("Map",AnyTutor,"Instant"),("Answer","You gain 1 life.","Instant"));
        Assert.Empty(m.Cast(Place(m.You,"Map",Hand),0,0));
        Assert.Empty(m.Cast(Place(m.You,"Answer",Hand),0,0));
        Assert.Empty(m.Advance());Assert.Single(m.StackItems);Assert.True(m.SearchOnStack);
        Assert.Equal(21,m.You.Life);Assert.Empty(m.SearchOptions);Assert.True(m.Priority);
        Assert.Empty(m.Advance());Assert.Equal(Decision.Search,m.Choice);
        Assert.Empty(m.ChooseSearch(m.SearchOptions[0].Id));Assert.Equal(19,m.You.Life);
    }
    [Fact]
    public void ProtectionUsesTheSourceSubtypeEvenForYourOwnAbility()
    {
        var m=Duel(("Old mage","Protection from Humans\nPay 1 life, Sacrifice another creature: Put a -1/-1 counter on up to one target creature and draw a card.","Creature — Human Wizard"),
            ("Other","","Creature"),("Ally","","Creature — Human"),("Animal","","Creature — Bear"));
        var mage=Place(m.You,"Old mage",Field);
        var ally=Place(m.You,"Ally",Field);
        var bear=Place(m.Bot,"Animal",Field);
        var other=Place(m.You,"Other",Field);
        var a=Assert.Single(m.Activations(m.You)).Instruction;
        Assert.False(m.CanTarget(m.You,mage,ally));
        Assert.True(m.CanTarget(m.Bot,mage,bear));
        Assert.NotEmpty(m.ActivatePlan(mage.Id,a,mage.Id,other.Id));Assert.Equal(20,m.You.Life);
        Assert.Empty(m.ActivatePlan(mage.Id,a,bear.Id,other.Id));Assert.Equal(19,m.You.Life);
        m.Advance();Assert.Equal(1,m.Bot.Find(bear.Id)!.MinusCounters);Assert.Single(m.You.Hand);
    }
    [Fact]
    public void ChainedConversionsDoNotReuseTheInitialForest()
    {
        var m=TableWithCosts(new(){{"Reward","{B}{B}{R}"},{"Excess","{B}{B}{R}{G}"}},
            ("A","{G}, {T}: Add {R}{R}, {R}{W}, or {W}{W}.","Artifact"),
            ("B","{R}, {T}: Add {B}{B}, {B}{U}, or {U}{U}.","Artifact"),
            ("Reward","Draw a card.","Instant"),("Excess","Draw a card.","Instant"));
        Place(m.You,"A",Field);Place(m.You,"B",Field);
        var spell=Place(m.You,"Reward",Hand);
        Assert.Null(m.Proposal(Place(m.You,"Excess",Hand)));
        var proposal=Assert.IsType<PaymentPlan>(m.Proposal(spell));
        Assert.Equal(3,proposal.Sources.Distinct().Count());
        Assert.Empty(m.Cast(spell,0,0,sources:proposal.Sources));
        Assert.All(m.You.In(Field),c=>Assert.True(c.Tapped));
        Assert.Empty(m.Pool(true));Assert.Equal(1,m.Resources(false));
    }
    [Fact]
    public void PrivateTopSurvivesHistoryAndIsTheNextDraw()
    {
        var m=TableWithCosts(new(){{"Map","{G}"}},("Map",AnyTutor,"Instant"),("Treasure secret","","Creature"),
            ("Cantrip","Draw a card.","Instant"));
        var spell=Place(m.You,"Map",Hand);
        var next=Place(m.You,"Cantrip",Hand);
        var secret=m.You.In(Library).Single(c=>c.Copy.Name=="Treasure secret");
        int size=m.You.Remaining;
        Assert.Empty(m.Cast(spell,0,0,sources:m.Proposal(spell)!.Sources));
        Assert.Empty(m.SearchOptions);Assert.Equal(20,m.You.Life);Assert.Null(m.KnownLibraryTop);
        Assert.Empty(m.Advance());Assert.False(m.Priority);Assert.Equal(size,m.SearchOptions.Length);
        Assert.NotEmpty(m.ChooseSearch(null));Assert.NotEmpty(m.Advance());
        Assert.Empty(m.ChooseSearch(secret.Id));
        Assert.Equal(18,m.You.Life);Assert.Equal(size,m.You.Remaining);
        Assert.Equal(secret,m.KnownLibraryTop);Assert.Equal(secret,m.You.In(Library)[0]);
        Assert.Equal(Graveyard,m.You.Find(spell.Id)!.Zone);
        Assert.DoesNotContain("Treasure secret",System.Text.Json.JsonSerializer.Serialize(m.Log));
        var order=m.You.In(Library);
        Assert.True(m.Undo(confirmed:true));Assert.Equal(Decision.Search,m.Choice);
        Assert.Null(m.KnownLibraryTop);Assert.Equal(20,m.You.Life);
        Assert.True(m.Redo());Assert.Equal(order,m.You.In(Library));
        Assert.Empty(m.Cast(next,0,0));Assert.Empty(m.Advance());
        Assert.Null(m.KnownLibraryTop);Assert.Equal(Hand,m.You.Find(secret.Id)!.Zone);
        Assert.Equal(1,m.DrawsThisTurn(true));
    }

    [Fact]
    public void EmptyLibraryStillLosesLifeAndDoesNotDraw()
    {
        var m=Duel(("Map",AnyTutor,"Instant"));
        var spell=Place(m.You,"Map",Hand);
        foreach(var c in m.You.In(Library)) m.You.Move(c.Id,Exile);
        Assert.Empty(m.Cast(spell,0,0));m.Advance();
        Assert.Empty(m.SearchOptions);Assert.Empty(m.ChooseSearch(null));
        Assert.Equal(18,m.You.Life);Assert.Empty(m.StackItems);Assert.Equal(0,m.DrawsThisTurn(true));
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void OptionalCounterTargetAndCosts(bool target,bool leave)
    {
        var m=Duel(("Test","Pay 3 life, Sacrifice another creature: Put two -1/-1 counters on up to one target creature and draw a card.","Creature"),
            ("Food","","Creature"),("Other","","Creature"));
        var unit=Place(m.You,"Test",Field);var food=Place(m.You,"Food",Field);var other=Place(m.Bot,"Other",Field);
        m.Bot.Change(other.Id,counters:3);
        var a=Assert.Single(m.Activations(m.You)).Instruction;
        Assert.Empty(m.ActivatePlan(unit.Id,a,target?other.Id:null,food.Id));Assert.Single(m.StackItems);
        Assert.Equal(17,m.You.Life);Assert.Equal(Graveyard,m.You.Find(food.Id)!.Zone);
        if(leave){m.Bot.Move(other.Id,Graveyard);m.Bot.Move(other.Id,Field);}
        Assert.Empty(m.Advance());Assert.Empty(m.StackItems);
        Assert.Equal(leave?0:1,m.You.Hand.Count);
        Assert.Equal(leave?0:target?1:3,m.Bot.Find(other.Id)!.Counters);
    }

    [Fact]
    public void DiscardForProliferateIsNotCycling()
    {
        var m=Duel(("Unit","{G}, Discard a card: Proliferate.","Creature"),("Cut","","Creature"));
        var unit=Place(m.You,"Unit",Field);var cut=Place(m.You,"Cut",Hand);
        m.You.Change(unit.Id,counters:1);
        var a=Assert.Single(m.Activations(m.You)).Instruction;
        Assert.NotEmpty(m.ActivatePlan(unit.Id,a));Assert.Equal(1,m.Resources(true));
        Assert.Empty(m.ActivatePlan(unit.Id,a,discard:cut.Id));Assert.Equal(Graveyard,m.You.Find(cut.Id)!.Zone);
        Assert.Equal(Field,m.You.Find(unit.Id)!.Zone);Assert.Equal(0,m.Resources(true));
        Assert.Empty(m.Advance());Assert.False(m.Priority);
        Assert.Empty(m.Proliferate(unit.Id));Assert.Equal(2,m.You.Find(unit.Id)!.Counters);
        Assert.Equal(0,m.DrawsThisTurn(true));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AnyPlayersAndSimultaneousSacrifices(int count)
    {
        var m=Duel(("Source","{T}, Sacrifice two other creatures: Any number of target players each lose 3 life and sacrifice a creature of their choice. You add {G}{R} and draw two cards.","Creature"),
            ("One","","Creature"),("Two","","Creature"),("Other","","Creature"));
        var unit=Place(m.You,"Source",Field);var a=Place(m.You,"One",Field);var b=Place(m.You,"Two",Field);
        var enemy=Place(m.Bot,"Other",Field);
        var ability=Assert.Single(m.Activations(m.You)).Instruction;
        Assert.NotEmpty(m.ActivatePlan(unit.Id,ability,sacrifices:[a.Id,a.Id]));
        Assert.NotEmpty(m.ActivatePlan(unit.Id,ability,sacrifices:[a.Id,b.Id],players:[TrainingMatch.Self,TrainingMatch.Self]));
        Assert.False(m.You.Find(unit.Id)!.Tapped);
        Guid[] players=[TrainingMatch.Rival,TrainingMatch.Self];
        Assert.Empty(m.ActivatePlan(unit.Id,ability,sacrifices:[a.Id,b.Id],players:players[..count]));
        Assert.True(m.You.Find(unit.Id)!.Tapped);Assert.Equal(2,m.You.In(Graveyard).Length);
        Assert.Single(m.StackItems);Assert.Empty(m.Pool(true));Assert.Empty(m.Advance());
        if(count==2)
        {
            Assert.Equal(Decision.PlayerSacrifice,m.Choice);Assert.False(m.Priority);
            Assert.Empty(m.You.Hand);Assert.Empty(m.Pool(true));Assert.Single(m.StackItems);
            Assert.NotEmpty(m.ChooseSacrifice(enemy.Id));Assert.Empty(m.ChooseSacrifice(unit.Id));
            Assert.Equal(Graveyard,m.You.Find(unit.Id)!.Zone);
        }
        Assert.Equal(count>0?17:20,m.Bot.Life);Assert.Equal(count==2?17:20,m.You.Life);
        Assert.Equal(count>0?Graveyard:Field,m.Bot.Find(enemy.Id)!.Zone);
        Assert.Empty(m.StackItems);Assert.Equal("GR",m.Pool(true));Assert.Equal(2,m.You.Hand.Count);
    }
}
