using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;

public partial class AbilityLanguageTests
{
    const string Swap="Mind Swap — You may have Mimic enter as a copy of any creature card in a graveyard, except his name is Mimic and he's a 4/4 Spider Human Hero in addition to his other types. When you do, exile that card.";
    const string Passage="As this land enters, choose a basic land type. Then you may pay 2 life. If you don't, it enters tapped.\nThis land is the chosen type.";
    const string ZoneFlash="{1}, {T}, Sacrifice this land: You may cast spells this turn as though they had flash.";
    const string Coliseum="Threshold — {U}, {T}, Sacrifice this land: Target player draws three cards, then discards three cards. Activate only if there are seven or more cards in your graveyard.";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CopyEntersWithAbilitiesAndExilesOnlyTheOriginalObject(bool leave)
    {
        var m=Duel(("Mimic",Swap,"Legendary Creature — Spider Human Hero"),
            ("Model","Flying\nWhen this creature enters, draw a card.","Creature — Bird"));
        var card=Place(m.You,"Mimic",Hand);
        var model=Place(m.Bot,"Model",Graveyard);
        Assert.Empty(m.Cast(card,0,0));m.Advance();
        Assert.Equal(Decision.CopyGrave,m.Choice);
        Assert.Equal(PlayZone.Stack,m.You.Find(card.Id)!.Zone);
        Assert.Empty(m.ChooseGraveCopy(model.Id));
        var copy=m.You.Find(card.Id)!;
        Assert.Equal("Mimic",m.Rules(copy)!.Name);
        Assert.Equal("Creature — Bird Spider Human Hero",m.Rules(copy)!.Type);
        Assert.True(m.Has(copy,"Flying"));
        Assert.Equal((4,4),(m.Power(copy),m.Health(copy)));
        Assert.Equal(Decision.Order,m.Choice);
        Assert.Equal(Graveyard,m.Bot.Find(model.Id)!.Zone);
        Assert.Empty(m.OrderTriggers(0,1));
        Assert.All(m.StackItems,i=>Assert.Null(i.Target));
        if(leave)
        {
            m.Bot.Move(model.Id,Exile);m.Bot.Move(model.Id,Graveyard);
        }
        m.You.Move(card.Id,Graveyard);
        Assert.Null(m.You.Find(card.Id)!.CopiedFrom);
        Assert.False(m.Has(m.You.Find(card.Id)!,"Flying"));
        m.Advance();m.Advance();
        Assert.Single(m.You.Hand);
        Assert.Equal(leave?Graveyard:Exile,m.Bot.Find(model.Id)!.Zone);
    }
    [Fact]
    public void CopyMayDeclineAndCannotSelectANoncreature()
    {
        var m=Duel(("Mimic",Swap,"Creature"),("Model","Flying","Creature"));
        var own=Place(m.You,"Model",Graveyard);
        var land=Place(m.You,"Forest",Graveyard);
        var card=Place(m.You,"Mimic",Hand);
        Assert.Empty(m.Cast(card,0,0));m.Advance();
        Assert.NotEmpty(m.ChooseGraveCopy(land.Id));
        Assert.Empty(m.ChooseGraveCopy(null));
        Assert.Equal(Graveyard,m.You.Find(own.Id)!.Zone);
        Assert.Null(m.You.Find(card.Id)!.CopiedFrom);
        Assert.Empty(m.StackItems);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PassageChoosesOneBasicTypeWithoutBecomingBasic(bool pay)
    {
        var m=Duel(("Passage",Passage,"Land"));
        var card=Place(m.You,"Passage",Hand);
        Assert.NotEmpty(m.Cast(card,0,0,shock:pay,extras:new(BasicType:"Other")));
        Assert.Empty(m.Cast(card,0,0,shock:pay,extras:new(BasicType:"Island")));
        var p=m.You.Find(card.Id)!;
        Assert.Equal(!pay,p.Tapped);
        Assert.Equal(pay?18:20,m.You.Life);
        Assert.Equal("Land — Island",m.Rules(p)!.Type);
        Assert.False(m.Rules(p)!.Basic);
        Assert.Equal("U",m.Rules(p)!.Produces);
        Assert.Equal(pay?2:1,m.Resources(true));
        m.You.Move(card.Id,Graveyard);
        Assert.Equal("Land",m.Rules(m.You.Find(card.Id)!)!.Type);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThresholdChecksBeforeSacrificeAndUsesTargetForBothSteps(bool human)
    {
        var m=Duel(("Coliseum",Coliseum,"Land"),("Blue","{T}: Add {U}.","Land"));
        Place(m.You,"Blue",Field);
        var land=Place(m.You,"Coliseum",Field);
        var target=human?TrainingMatch.Self:TrainingMatch.Rival;
        for(int i=0;i<6;i++) Place(m.You,"Forest",Graveyard);
        Assert.NotEmpty(Activate(m,target));
        Place(m.You,"Forest",Graveyard);
        Assert.Empty(Activate(m,target));
        Assert.Equal(Graveyard,m.You.Find(land.Id)!.Zone);
        m.Advance();
        Assert.Equal(3,m.DrawsThisTurn(human));
        Assert.Equal(0,m.DrawsThisTurn(!human));
        if(human)
            for(int i=3;i>0;i--)
            {
                Assert.Equal(i,m.DiscardsLeft);
                Assert.Empty(m.Discard(m.You.Hand[0].Id));
            }
        Assert.Empty(m.You.Hand);Assert.Empty(m.Bot.Hand);
        Assert.Empty(m.StackItems);
    }
    [Fact]
    public void FlashPermissionWaitsForResolutionExpiresAndExcludesLands()
    {
        var m=Duel(("Zone",ZoneFlash,"Land"),("First","","Creature"),("Second","","Creature"));
        Place(m.You,"Zone",Field);
        var creature=Place(m.You,"First",Hand);
        var other=Place(m.You,"Second",Hand);
        var land=Place(m.You,"Forest",Hand);
        Until(m,DuelStep.Combat);
        Assert.Empty(Activate(m));
        Assert.NotEmpty(m.Cast(creature,0,0));
        m.Advance();
        Assert.NotEmpty(m.Cast(land,0,0));
        Assert.Empty(m.Cast(creature,0,0));m.Advance();
        Until(m,DuelStep.Upkeep);
        Assert.NotEmpty(m.Cast(other,0,0));
    }
}
