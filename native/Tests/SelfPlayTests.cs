using DeckLab.Domain;
using DeckLab.Persistence;
using Xunit;

namespace DeckLab.Tests;
public class SelfPlayTests
{
    static TrainingMatch Make(int seed)
    {
        var pool=new[]{OracleTrial.Card("Creature","") with {Name="Bear",Power=2,Toughness=2},
            OracleTrial.Card("Creature","Flying") with {Name="Bird",Power=1,Toughness=1},
            new OracleCard("Forest","Basic Land — Forest","",0,"","G","G",false,[])};
        var d=new TrainingDeck("Test","",pool.Select(c=>new DeckLine(c.Name,20,"","","nonfoil",DeckZone.Main)).ToArray());
        return new(d,d,pool.ToDictionary(c=>c.Name),20,false,true,seed);
    }

    [Fact]
    public async Task ReplaySacrificeManaConflictFromHeldOutGames()
    {
        if(Environment.GetEnvironmentVariable("REPLENISH_FIXTURES") is not {} path) return;
        var db=new AnalysisSources(path);
        Assert.True(await db.Load(false,default,true));
        TrainingDeck Get(string id)=>TrainingLibrary.Included.Single(d=>d.PublicId==id);
        var m=new TrainingMatch(Get("tvcixDhFv0uRXUyMRt47WA"),Get("2lXd2OfODUWOfjKO19YtPw"),db.Cards,40,false,true,577995757);
        m.StartSelfPlay(new(DuelPolicy.Previous()),new(DuelPolicy.Previous()));
        var pilot=new DuelPilot(m);
        while(m.Step!=DuelStep.Result && m.Turn<=32) pilot.Step();
        Assert.DoesNotContain(m.Log,e=>e.Key=="Refused");
        Assert.True(m.Turn>27 || m.Step==DuelStep.Result);
    }

    [Fact]
    public void TwoAgentsMakeDecisionsWithoutAccessToPrivateZones()
    {
        static (int wins,int losses,int turns,double[] first,double[] second) Play()
        {
            var m=Make(751);
            var first=new DuelPolicy(new double[DuelPolicy.Features.Length],1);
            var second=new DuelPolicy(new double[DuelPolicy.Features.Length],2);
            m.StartSelfPlay(first,second);
            var pilot=new DuelPilot(m);
            while(m.Step!=DuelStep.Result && m.Turn<50) pilot.Step();
            Assert.Equal(DuelStep.Result,m.Step);
            Assert.Equal(1,m.Wins+m.Losses);
            Assert.True(m.SimulatedResolutions>0 && m.SimulatedDrawSteps==m.Turn-1);
            Assert.True(first.Decisions>0 && second.Decisions>0);
            Assert.Contains(first.Gradient,g=>Math.Abs(g)>.01);
            Assert.Contains(second.Gradient,g=>Math.Abs(g)>.01);
            Assert.Null(m.UndoLabel);
            Assert.DoesNotContain(m.Log,e=>e.Key=="Refused");
            return (m.Wins,m.Losses,m.Turn,first.Gradient,second.Gradient);
        }
        var a=Play();var b=Play();
        Assert.Equal((a.wins,a.losses,a.turns),(b.wins,b.losses,b.turns));
        Assert.Equal(a.first,b.first);Assert.Equal(a.second,b.second);
    }

    [Fact]
    public void PolicyRequiresCompleteFiniteParametersAndSeparateSeats()
    {
        Assert.Throws<ArgumentException>(()=>new DuelPolicy([1,2]));
        Assert.Throws<ArgumentException>(()=>new DuelPolicy(Enumerable.Repeat(double.NaN,DuelPolicy.Features.Length)));
        var m=Make(75);
        var same=DuelPolicy.Trained();
        Assert.Throws<InvalidOperationException>(()=>m.StartSelfPlay(same,same));
        Assert.Equal(0,m.CommanderShare);
    }

    [Fact]
    public void LearnedRankingDoesNotPlayThroughPriorityStops()
    {
        var cards=new[]{OracleTrial.Card("Creature","") with {Name="Bear"},OracleTrial.Card("Creature","Flying") with {Name="Bird"}};
        var list=new TrainingDeck("Duel","",cards.Select(c=>new DeckLine(c.Name,30,"","","nonfoil",DeckZone.Main)).ToArray());
        var m=new TrainingMatch(list,list,cards.ToDictionary(c=>c.Name),20,false,false,135){LearnedOpponent=true};
        m.GuideTurns();
        m.Advance();Assert.Equal(DuelStep.Upkeep,m.Step);
        m.Advance();
        Assert.True(m.PolicyDecisions>0);
        Assert.Single(m.StackItems);Assert.True(m.BotPassed);
        Assert.Empty(m.You.In(PlayZone.Field));
        Assert.Empty(m.Bot.In(PlayZone.Field));
        m.Advance();Assert.Single(m.Bot.In(PlayZone.Field));
        Assert.False(m.HumanTurn);
    }
}
