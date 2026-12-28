using DeckLab.Domain;
using Xunit;
using static DeckLab.Domain.PlayZone;
namespace DeckLab.Tests;

public partial class AbilityLanguageTests
{
    static TrainingMatch District(bool humanFirst=false)
    {
        OracleCard land=new("Commercial District","Land — Mountain Forest",
            "This land enters tapped.\nWhen this land enters, surveil 1.",0,"","RG","RG",false,[]);
        OracleCard plains=new("Plains","Basic Land — Plains","",0,"","W","W",false,[]);
        TrainingDeck List(OracleCard c)=>new(c.Name,"",[new DeckLine(c.Name,60,"","","nonfoil",DeckZone.Main)]);
        var m=new TrainingMatch(List(plains),List(land),new Dictionary<string,OracleCard>{{land.Name,land},{plains.Name,plains}},20,false,humanFirst,152);
        m.GuideTurns();
        return m;
    }

    [Fact]
    public void SurveilIsNotADrawAndCannotSkipTheHumanUpkeep()
    {
        var m=District();
        Assert.Empty(m.Advance());
        Assert.Equal((1,false,DuelStep.Upkeep),(m.Turn,m.HumanTurn,m.Step));
        Assert.True(m.SkipNormalDraw);
        Assert.Empty(m.Advance());
        Assert.Equal("Commercial District",Assert.Single(m.StackItems).Source.Copy.Name);
        Assert.True(m.BotPassed);
        Assert.Empty(m.Advance());
        Assert.Empty(m.StackItems);
        Assert.Equal((1,false,DuelStep.Main),(m.Turn,m.HumanTurn,m.Step));
        Assert.Equal(7,m.You.Hand.Count);
        Assert.Empty(m.Advance());
        Assert.Equal((1,false,DuelStep.End),(m.Turn,m.HumanTurn,m.Step));
        Assert.Equal(7,m.You.Hand.Count);
        Assert.Empty(m.Advance());
        Assert.Equal((2,true,DuelStep.Upkeep),(m.Turn,m.HumanTurn,m.Step));
        Assert.Equal(7,m.You.Hand.Count);
        Assert.DoesNotContain(m.Log,e=>e.Draw!=null);
        Assert.Empty(m.Advance());
        Assert.Equal((2,true,DuelStep.Draw,8),(m.Turn,m.HumanTurn,m.Step,m.You.Hand.Count));
        var draw=Assert.Single(m.Log,e=>e.Draw!=null).Draw!;
        Assert.True(draw.TurnDraw && draw.ActiveHuman && draw.RecipientHuman);
        Assert.True(m.Undo(confirmed:true));
        Assert.Equal((7,DuelStep.Upkeep),(m.You.Hand.Count,m.Step));
        Assert.True(m.Redo());
        Assert.Equal(8,m.You.Hand.Count);
        Assert.Empty(m.Advance());
        Assert.Equal(1,m.DrawsThisTurn(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneNormalDrawPerTurnStartingWithTheSecond(bool first)
    {
        var m=District(first);
        for(int i=0;i<170 && m.Turn<11;i++)
        {
            if(m.Choice==Decision.Discard) Assert.Empty(m.Discard(m.You.Hand.First().Id));
            else Assert.Empty(m.Advance());
        }
        Assert.Equal(11,m.Turn);
        var draws=m.Log.Select(e=>e.Draw).OfType<DrawEvent>().ToArray();
        Assert.Equal(Enumerable.Range(2,9),draws.Select(d=>d.Turn));
        Assert.All(draws,d=>Assert.True(d.TurnDraw && d.ActiveHuman==d.RecipientHuman &&
            d.ActiveHuman==(first==(d.Turn%2==1))));
    }

    [Fact]
    public void EffectDuringOpponentTurnMustResolveBeforeItCanDraw()
    {
        var m=Duel(("Instant draw","Draw a card.","Instant"),("Life","You gain 2 life.","Instant"));
        var draw=Place(m.You,"Instant draw",Hand);
        var life=Place(m.You,"Life",Hand);
        Until(m,DuelStep.Upkeep);
        Assert.False(m.HumanTurn);
        Assert.Empty(m.Cast(draw,0,0));
        Assert.Empty(m.Cast(life,0,0));
        Assert.Equal(2,m.StackItems.Count);
        Assert.Empty(m.Advance());
        Assert.Single(m.StackItems);
        Assert.Equal(0,m.DrawsThisTurn(true));
        Assert.Equal(22,m.You.Life);
        Assert.Empty(m.Advance());
        Assert.Empty(m.StackItems);
        var cause=Assert.Single(m.Log,e=>e.Draw!=null).Draw!;
        Assert.Equal(new DrawEvent(2,false,true,false,"Instant draw"),cause);
        Assert.Equal(DuelStep.Upkeep,m.Step);
    }
}
