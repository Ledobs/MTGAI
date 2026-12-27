using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Domain.PlayZone;
using Xunit;
namespace DeckLab.Tests;

public sealed class OpponentTests(Xunit.Abstractions.ITestOutputHelper log)
{
    [Fact]
    public void RandomPublicDeckIsFilteredAndReproducible()
    {
        TrainingDeck Pick(int seed)=>TrainingLibrary.RandomPublic(TrainingLibrary.Included,d=>d.Fits(true),seed)!;
        var sample=Enumerable.Range(0,24).Select(Pick).ToArray();
        Assert.All(sample,d=>Assert.Equal("Moxfield",d.Source));
        Assert.True(sample.Distinct().Count()>10);
        Assert.Same(Pick(8),sample[8]);
        Assert.Null(TrainingLibrary.RandomPublic(sample,_=>false));
    }
    static TrainingMatch Start()
    {
        var cards=new[]{OracleTrial.Card("Creature","") with {Name="PrivateHumanHand"},
            OracleTrial.Card("Creature","") with {Name="PrivateLibrary"},
            OracleTrial.Card("Creature","") with {Name="Bear"},OracleTrial.Card("Creature","") with {Name="Wolf"}};
        TrainingDeck Deck(int index)=>new("test","",cards.Skip(index).Take(2).Select(c=>new DeckLine(c.Name,30,"","","nonfoil",DeckZone.Main)).ToArray());
        var match=new TrainingMatch(Deck(0),Deck(2),cards.ToDictionary(c=>c.Name),20,false,false,352){LanguageOpponent=true};
        match.Advance();
        return match;
    }
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(100)]
    public void OpponentCannotReadHiddenCardsOrInventAPlay(int choice)
    {
        var m=Start();
        Assert.Equal(Decision.Thinking,m.Choice);
        var request=m.Thinking!;
        Assert.DoesNotContain("Private",request.Position+string.Join("",request.Plays));
        Assert.False(m.Answer(request with {},choice));
        Assert.False(m.Undo(confirmed:true));
        Assert.True(m.Answer(request,choice));
        Assert.False(m.Answer(request,choice));
        Assert.Equal(1,m.ModelFallbacks+m.ModelDecisions);
        Assert.StartsWith(Assert.Single(m.StackItems).Source.Copy.Name,request.Plays[choice==1?1:0]);
    }

    [Fact]
    public void ModelChoosesAttackAndCannotReplayAnOldChoice()
    {
        var bear=OracleTrial.Card("Creature","") with {Name="Bear",Cost="{9}"};
        var deck=new TrainingDeck("Training","",[new DeckLine(bear.Name,60,"","","nonfoil",DeckZone.Main)]);
        var m=new TrainingMatch(deck,deck,new Dictionary<string,OracleCard>{{bear.Name,bear}},20,false,false,27)
            {LanguageOpponent=true};
        m.Bot.Move(m.Bot.In(Hand).First().Id,Field);
        for(int i=0;i<15 && m.Thinking==null;i++) m.Advance();
        Assert.Equal(DuelStep.Attack,m.Step);
        var request=Assert.IsType<OpponentRequest>(m.Thinking);
        int attack=Array.FindIndex(request.Plays,p=>p.StartsWith("Attack opponent"));
        Assert.True(attack>=0);
        Assert.True(m.Answer(request,attack));
        Assert.Single(m.Attackers);
        Assert.False(m.Answer(request,attack));
        Assert.Equal(1,m.ModelDecisions);
    }
    [Fact]
    public async Task LocalModelPlaysRandomMoxfield()
    {
        if(Environment.GetEnvironmentVariable("REPLENISH_LLM_TEST")!="1") return;
        Assert.True(LocalOpponent.Available);
        using var model=new LocalOpponent();
        var data=new AnalysisSources(Environment.GetEnvironmentVariable("REPLENISH_FIXTURES")!);
        Assert.True(await data.Load(false,default,true));
        var pool=TrainingLibrary.Included.Where(d=>d.Source=="Moxfield" && d.Fits(true) && d.Missing(data.Cards).Length==0).ToArray();
        log.WriteLine($"Pool {pool.Length}");
        var opponents=new HashSet<string>();
        for(int seed=0;seed<40 && opponents.Count<3;seed++)
        {
            var bot=TrainingLibrary.RandomPublic(pool,_=>true,seed)!;
            var m=new TrainingMatch(pool[0],bot,data.Cards,40,false,false,seed){LanguageOpponent=true};
            Assert.Single(m.Bot.In(Command).Take(1));
            m.Advance();
            for(int n=0;n<20 && m.Thinking==null && !m.HumanTurn && m.Choice==Decision.None;n++) m.Advance();
            if(m.Thinking is not {} q) continue;
            var answer=await model.Choose(q);
            Assert.NotNull(answer);
            Assert.True(m.Answer(q,answer));
            Assert.Equal(1,m.ModelDecisions);
            opponents.Add(bot.Name);
            log.WriteLine($"{seed} · {bot.Name} · {q.Plays.Length} options · {q.Plays[answer.Value]}");
        }
        Assert.Equal(3,opponents.Count);
    }
}
