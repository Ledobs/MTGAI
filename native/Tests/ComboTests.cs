using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;

public partial class AbilityLanguageTests
{
    [Fact]
    public void ComboHybridAgentCanPassOnAnAbilityButCannotUseASpellCounter()
    {
        var cards=new[]{
            OracleTrial.Card("Creature","When this creature enters, you gain 2 life.") with {Name="Beacon",Cost="{0}"},
            OracleTrial.Card("Instant","Counter target spell.") with {Name="SpellCounter",Cost="{0}"},
            OracleTrial.Card("Instant","Counter target activated or triggered ability.") with {Name="AbilityCounter",Cost="{0}"},
            new OracleCard("Forest","Basic Land — Forest","",0,"","","G",false,[])};
        var d=new TrainingDeck("Test","",cards.Select(c=>new DeckLine(c.Name,c.Land?57:1,"","","nonfoil",DeckZone.Main)).ToArray());
        var m=new TrainingMatch(d,d,cards.ToDictionary(c=>c.Name),20,false,true,68)
            {StopAll=true,LanguageOpponent=true,LearnedOpponent=true};
        Until(m,DuelStep.Main);
        foreach(var t in new[]{m.You,m.Bot}) foreach(var c in t.In(Hand)) t.Move(c.Id,Library);
        Place(m.Bot,"SpellCounter",Hand);Place(m.Bot,"AbilityCounter",Hand);
        Assert.Empty(m.Cast(Place(m.You,"Beacon",Hand),0,0));
        Assert.Empty(m.Advance());
        var spell=Assert.IsType<OpponentRequest>(m.Thinking);
        Assert.Equal(2,spell.Plays.Length);
        Assert.StartsWith("SpellCounter",spell.Plays[0]);
        Assert.True(m.Answer(spell,spell.PassId));
        Assert.False(m.Answer(spell,0));
        Assert.False(Assert.Single(m.StackItems).Spell);
        Assert.Empty(m.Advance());
        var ability=Assert.IsType<OpponentRequest>(m.Thinking);
        Assert.Contains("ability Beacon",ability.Position);
        Assert.StartsWith("AbilityCounter",ability.Plays[0]);
        Assert.DoesNotContain(ability.Plays,p=>p.StartsWith("SpellCounter"));
        Assert.True(m.Answer(ability,ability.PassId));
        Assert.Empty(m.StackItems);Assert.Equal(22,m.You.Life);
        Assert.Equal(2,m.ModelDecisions);Assert.Equal(0,m.ModelFallbacks);
    }

    [Fact]
    public void ComboNovelResourceBindingAndZoneDestinations()
    {
        const string text="Select the name of a card. Reveal the top cards of your library until you reveal the named card. Move it into your graveyard and put the others in your hand.";
        var m=Duel(("Survey",text,"Sorcery"),("Signal","","Creature"));
        var spell=Place(m.You,"Survey",Hand);
        var hit=Place(m.You,"Signal",Hand);
        m.You.Move(hit.Id,Library);
        m.You.Move(m.You.In(Library).Last().Id,Library);
        Assert.Empty(m.Cast(spell,0,0));Assert.Empty(m.Advance());
        Assert.Empty(m.ChooseName("Signal"));
        Assert.Equal(Graveyard,m.You.Find(hit.Id)!.Zone);
        Assert.Single(m.You.In(Hand));Assert.Equal(0,m.DrawsThisTurn(true));
    }

    [Fact]
    public void ComboModelBindsAnUnseenColorAndDifferentComparison()
    {
        var text=Outcome.Replace("look at","inspect").Replace("green","red")
            .Replace("at least","no less than").Replace("Put up to one of them","Keep at most one of those cards")
            .Replace("the rest","the remaining cards").Replace("in a random order","randomly");
        var script=TrainingOracle.Compile(OracleTrial.Card("Creature",text));
        Assert.False(script.Has(Op.Unknown),script.Missing);
        var steps=Assert.Single(script.Instructions).Plan!.Steps;
        Assert.All(steps,e=>Assert.Equal("R",e.Keyword));
        Assert.Equal(Metric.Library,steps.Last().ComparedTo);
    }

    const string Outcome="When this creature enters, look at the top X cards of your library, where X is your devotion to green. Put up to one of them on top of your library and the rest on the bottom of your library in a random order. If X is at least the number of cards in your library, you win the game.";
    const string Dig="Name a card. Exile the top two cards of your library, then reveal cards from the top of your library until you reveal a card with the chosen name. Put that card into your hand and exile the rest.";

    [Fact]
    public void ComboNamesAtResolutionAndDoesNotDraw()
    {
        var m=Duel(("Passage",Dig,"Instant"),("Prize","","Creature"));
        var spell=Place(m.You,"Passage",Hand);
        var target=Place(m.You,"Prize",Hand);
        m.You.Move(target.Id,Library);
        foreach(var card in m.You.In(Library).Skip(1).Take(2).ToArray()) m.You.Move(card.Id,Library);
        Assert.Empty(m.Cast(spell,0,0));Assert.Empty(m.Advance());
        Assert.Equal(Decision.NameCard,m.Choice);
        Assert.NotEmpty(m.ChooseName("imaginary"));
        Assert.Empty(m.You.In(Exile));Assert.False(m.Priority);
        Assert.Empty(m.ChooseName("prize"));
        Assert.Equal(2,m.You.In(Exile).Count());
        Assert.Equal(target.Id,Assert.Single(m.You.In(Hand)).Id);
        Assert.Equal(0,m.DrawsThisTurn(true));Assert.Empty(m.StackItems);
    }

    [Fact]
    public void ComboWinsOnlyAfterBothObjectsResolveInOrder()
    {
        var m=Duel(("Finish",Outcome,"Creature"),("Route",Dig,"Instant"));
        var finish=Place(m.You,"Finish",Hand);
        var route=Place(m.You,"Route",Hand);
        Assert.Empty(m.Cast(finish,0,0));Assert.Empty(m.Advance());
        Assert.False(Assert.Single(m.StackItems).Spell);
        Assert.Empty(m.Cast(route,0,0));Assert.Equal(2,m.StackItems.Count);
        Assert.Empty(m.Advance());Assert.Empty(m.ChooseName("Finish"));
        Assert.Equal(0,m.You.Remaining);Assert.Equal(0,m.Wins);
        Assert.Single(m.StackItems);Assert.Empty(m.Advance());
        Assert.Equal(1,m.Wins);Assert.Equal(DuelStep.Result,m.Step);
    }

    [Fact]
    public void ComboTopChoiceIsBoundToTheActualWindow()
    {
        var m=TableWithCosts(new(){{"Guide","{G}"}},("Guide",Outcome,"Creature"));
        var guide=Place(m.You,"Guide",Hand);
        Assert.Empty(m.Cast(guide,0,0));Assert.Empty(m.Advance());Assert.Empty(m.Advance());
        var first=Assert.Single(m.LookedAt);
        Assert.NotEmpty(m.KeepTop(guide.Id));Assert.Empty(m.KeepTop(first.Id));
        Assert.Equal(first.Id,m.KnownLibraryTop?.Id);Assert.Equal(0,m.Wins);
    }

    [Fact]
    public void ComboAgentWaitsForBothPiecesAndCanBeCountered()
    {
        var m=Duel(("Goal",Outcome,"Creature"),("Clear","Exile your library.","Instant"),("Stop","Counter target spell.","Instant"));
        var stop=Place(m.You,"Stop",Hand);
        Place(m.Bot,"Goal",Hand);
        for(int i=0;i<35 && m.HumanTurn;i++) m.Advance();
        Until(m,DuelStep.Main);
        Assert.Empty(m.StackItems);
        Place(m.Bot,"Clear",Hand);
        Assert.Equal("Goal",m.ForecastBot());
        // Give the bot a new main-phase priority window.
        Until(m,DuelStep.Second);
        Assert.Equal("Goal",Assert.Single(m.StackItems).Source.Copy.Name);
        Assert.Empty(m.Advance());
        Assert.Equal(2,m.StackItems.Count);
        Assert.False(m.StackItems[0].Spell);
        var clear=m.StackItems[^1];
        Assert.Equal("Clear",clear.Source.Copy.Name);
        Assert.Equal(clear.Source.Id,Assert.Single(m.Targets(stop)).Id);
        Assert.Empty(m.Cast(stop,0,0,target:clear.Source.Id));Assert.Empty(m.Advance());
        Assert.Empty(m.Targets(stop));Assert.Empty(m.Advance());
        Assert.True(m.Bot.Remaining>0);Assert.Equal(0,m.Losses);
    }

    [Fact]
    public void ComboDoNotSpendTheSameSacrificeOnManaAndOnASpell()
    {
        var m=TableWithCosts(new(){{"Seek","{1}{B}"}},
            ("Seek","As an additional cost to cast this spell, sacrifice a creature.\nSearch your library for a card, put that card into your hand, then shuffle.","Sorcery"),
            ("Fuel","Sacrifice this creature: Add {B}.","Creature"),("Other","","Creature"));
        for(int i=0;i<35 && m.HumanTurn;i++) Assert.Empty(m.Advance());
        Until(m,DuelStep.Main);
        Place(m.Bot,"Seek",Hand);Place(m.Bot,"Fuel",Field);
        Assert.Null(m.ForecastBot());
        Place(m.Bot,"Other",Field);
        Assert.Equal("Seek",m.ForecastBot());
    }

    [Fact]
    public void ComboAgentFindsMissingPieceDuringAuthorizedSearch()
    {
        var m=Duel(("Goal",Outcome,"Creature"),("Clear","Exile your library.","Instant"),
            ("Tutor","Search your library for a card, put that card into your hand, then shuffle.","Sorcery"),
            ("Distraction","Flying","Creature"));
        Place(m.Bot,"Goal",Hand);
        Place(m.Bot,"Tutor",Hand);
        for(int i=0;i<35 && m.HumanTurn;i++) Assert.Empty(m.Advance());
        Until(m,DuelStep.Main);
        Assert.Equal("Tutor",Assert.Single(m.StackItems).Source.Copy.Name);
        Assert.Empty(m.Advance());
        Assert.Contains(m.Bot.In(Hand),c=>c.Copy.Name=="Clear");
        for(int i=0;i<5 && m.Step!=DuelStep.Result;i++) Assert.Empty(m.Advance());
        Assert.Equal(1,m.Losses);Assert.Empty(m.Bot.In(Library));
    }

    [Fact]
    public void ComboCanUseAnActivatedAbilityOnTheStackAndPayItsCosts()
    {
        var m=Duel(("Goal",Outcome,"Creature"),("Relay","{T}, Discard a card: Exile your library.","Creature"),
            ("Fuel","Draw a card.","Sorcery"));
        var relay=Place(m.Bot,"Relay",Field);
        var fuel=Place(m.Bot,"Fuel",Hand);
        Place(m.Bot,"Goal",Hand);
        for(int i=0;i<35 && m.HumanTurn;i++) Assert.Empty(m.Advance());
        Until(m,DuelStep.Main);
        Assert.Equal("Goal",Assert.Single(m.StackItems).Source.Copy.Name);
        Assert.Empty(m.Advance());
        Assert.Equal(2,m.StackItems.Count);
        Assert.All(m.StackItems,i=>Assert.False(i.Spell));
        Assert.True(m.Bot.Find(relay.Id)!.Tapped);
        Assert.Equal(Graveyard,m.Bot.Find(fuel.Id)!.Zone);
        Assert.True(m.Bot.Remaining>0);
        Assert.Empty(m.Advance());Assert.Empty(m.Advance());Assert.Equal(1,m.Losses);
    }

    [Theory]
    [InlineData(0,1)]
    [InlineData(-1,0)]
    public void ComboGuardIsCheckedAgainAtResolution(int change,int wins)
    {
        var m=Duel(("Threshold","At the beginning of your upkeep, if you have 20 or more life, you win the game.","Enchantment"));
        Place(m.You,"Threshold",Field);
        for(int i=0;i<45 && m.StackItems.Count==0;i++) m.Advance();
        Assert.Single(m.StackItems);m.You.Adjust(life:change);
        Assert.Empty(m.Advance());Assert.Equal(wins,m.Wins);
    }

    [Fact]
    public void ComboLifeLoopRequiresASeedAndUsesTheStack()
    {
        var m=Duel(("Feedback","Whenever an opponent loses life, you gain that much life.","Enchantment"),
            ("Pulse","Whenever you gain life, each opponent loses 1 life.","Enchantment"),
            ("Start","You gain 1 life.","Instant"));
        Place(m.You,"Feedback",Field);Place(m.You,"Pulse",Field);m.Bot.Adjust(life:-17);
        Assert.Empty(m.StackItems);Assert.Empty(m.Cast(Place(m.You,"Start",Hand),0,0));
        for(int i=0;i<6;i++){Assert.Single(m.StackItems);Assert.Empty(m.Advance());}
        Assert.Equal(1,m.Wins);Assert.Equal(23,m.You.Life);
    }

    [Theory]
    [InlineData("You win the game unless an opponent pays {2}.")]
    [InlineData("If X is at least the number of cards in your library, you win the game.")]
    [InlineData("Exile your library. You may return a card to your hand.")]
    [InlineData("Name a card. Exile the top five cards of your library.")]
    public void ComboRejectsUnboundAndPartialPrograms(string text)=>
        Assert.True(TrainingOracle.Compile(OracleTrial.Card("Instant",text)).Has(Op.Unknown));

    [Theory]
    [InlineData("{\"chosen_action_id\":1}",1)]
    [InlineData("{\"chosen_action_id\":2}",null)]
    [InlineData("{\"chosen_action_id\":-1}",null)]
    [InlineData("{\"chosen_action_id\":0,\"chosen_action_id\":1}",null)]
    [InlineData("B",null)]
    [InlineData("0",0)]
    [InlineData("1",1)]
    [InlineData("2",null)]
    [InlineData("01",null)]
    [InlineData("1\n0",null)]
    public void ComboModelCannotInventAnAction(string response,int? expected)=>Assert.Equal(expected,LocalOpponent.ParseAction(response,2));
}
