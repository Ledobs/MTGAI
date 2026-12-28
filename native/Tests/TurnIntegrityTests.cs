using DeckLab.Domain;
using DeckLab.Persistence;
using Xunit;
using Xunit.Abstractions;
using static DeckLab.Domain.PlayZone;

namespace DeckLab.Tests;

public class TurnIntegrityTests(ITestOutputHelper output)
{
    static TrainingMatch Plain(bool starts)
    {
        var card=OracleTrial.Card("Creature","") with {Name="Private hand",Cost="{8}"};
        var deck=new TrainingDeck("Trial","",[new DeckLine(card.Name,60,"","","nonfoil",DeckZone.Main)]);
        var match=new TrainingMatch(deck,deck,new Dictionary<string,OracleCard>{{card.Name,card}},20,false,starts,52);
        match.GuideTurns();
        return match;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoFreePlayDrawOrTurnDuringADuel(bool starts)
    {
        var m=Plain(starts);
        for(int i=0;i<100 && m.Turn<7;i++)
        {
            var before=m.HandSnapshot();
            foreach(var seat in new[]{m.You,m.Bot})
            {
                Assert.False(seat.Draw());seat.NextTurn();
            }
            m.ManualDraw();
            Assert.Equal(before,m.HandSnapshot());
            if(m.Choice==Decision.Discard)
            {
                Assert.True(m.YourCleanupDiscard);
                Assert.Equal(1,m.DiscardsLeft);
                Assert.Empty(m.Discard(m.You.Hand.First().Id));
            }
            else Assert.Empty(m.Advance());
            if(m.Turn!=before.Turn)
            {
                Assert.Equal(DuelStep.Upkeep,m.Step);
                Assert.Equal(before.Turn+1,m.Turn);
                Assert.Equal(before.YourLibrary,m.You.Remaining);
                Assert.Equal(before.BotLibrary,m.Bot.Remaining);
            }
        }
        Assert.Equal(7,m.Turn);
        Assert.Equal(5,m.Log.Count(e=>e.Draw?.TurnDraw==true));
    }

    [Fact]
    public void ExcessCardsWaitUntilTheirOwnersCleanup()
    {
        var m=Plain(false);
        Assert.Empty(m.Advance());
        Assert.Equal((1,false,DuelStep.Upkeep),(m.Turn,m.HumanTurn,m.Step));
        // A legal effect could leave both hands above seven on the same turn.
        foreach(var seat in new[]{m.You,m.Bot})
            while(seat.Hand.Count<8) seat.Move(seat.In(Library).First().Id,Hand);
        for(int i=0;i<40 && m.Turn==1;i++)
        {
            Assert.Equal(Decision.None,m.Choice);
            Assert.Empty(m.Advance());
            Assert.Equal(8,m.You.Hand.Count);
        }
        Assert.Equal((2,true,DuelStep.Upkeep,7),(m.Turn,m.HumanTurn,m.Step,m.Bot.Hand.Count));
        Assert.Empty(m.Advance());
        Assert.Equal((DuelStep.Draw,9),(m.Step,m.You.Hand.Count));
        for(int i=0;i<40 && m.Choice==Decision.None;i++) Assert.Empty(m.Advance());
        Assert.True(m.YourCleanupDiscard);
        Assert.Equal(2,m.DiscardsLeft);
        Assert.Empty(m.Discard(m.You.Hand.First().Id));
        Assert.Equal(1,m.DiscardsLeft);
        Assert.Empty(m.Discard(m.You.Hand.First().Id));
        Assert.Equal((3,false,DuelStep.Upkeep,7,7),(m.Turn,m.HumanTurn,m.Step,m.You.Hand.Count,m.Bot.Hand.Count));
    }

    [Fact]
    public void JournalPersistsCountsAcrossUndoAndDoesNotSaveHiddenCards()
    {
        var m=Plain(false);
        string dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        var journal=new DuelJournal(dir);
        try
        {
            journal.Record(m);
            for(int i=0;i<20 && m.Step!=DuelStep.Draw;i++){m.Advance();journal.Record(m);}
            Assert.Equal(DuelStep.Draw,m.Step);
            Assert.True(m.Undo(confirmed:true));journal.Record(m);
            Assert.True(m.Redo());journal.Record(m);
            Assert.False(journal.Failed);
            string content=File.ReadAllText(journal.FileName);
            Assert.Contains("seed 52",content);
            Assert.Contains("Pioche Toi · normale",content);
            Assert.Contains("Reprise après annulation",content);
            Assert.DoesNotContain("Private hand",content);
            journal.Record(m);
            Assert.Equal(content,File.ReadAllText(journal.FileName));
        }
        finally
        {
            if(File.Exists(journal.FileName)) File.Delete(journal.FileName);
            if(Directory.Exists(dir)) Directory.Delete(dir);
        }
    }

    [Fact]
    public async Task BothStartersAndBothResponsePathsWithImportedDeck()
    {
        if(Environment.GetEnvironmentVariable("REPLENISH_IMPORTED") is not {} path) return;
        var data=new AnalysisSources(Environment.GetEnvironmentVariable("REPLENISH_FIXTURES")!);
        Assert.True(await data.Load(false,default,true));
        var lines=System.Text.Json.JsonSerializer.Deserialize<DeckLine[]>(File.ReadAllText(path))!;
        var player=new TrainingDeck("Import","Commander",lines).CommanderOptions(data.Cards).First();
        int games=0,replies=0,draws=0,cleanups=0;
        foreach(string id in new[]{"s5P9q30Rw0qdMIe5D0-JdA","K1g-UAe7I0WK1yZgSYD_SA"})
        foreach(bool starts in new[]{false,true})
        foreach(int seed in new[]{1,9,18,27,52,52080,90,235})
        {
            var enemy=TrainingLibrary.Included.Single(d=>d.PublicId==id);
            var m=new TrainingMatch(player,enemy,data.Cards,40,false,starts,seed,practice:true)
                {LanguageOpponent=true,LearnedOpponent=true};
            m.GuideTurns();
            int until=7;
            var pilot=new DuelPilot(m);
            for(int n=0;n<180 && m.Step!=DuelStep.Result && m.Turn<until;n++)
            {
                int start=m.Log.Count;
                var before=m.HandSnapshot();
                if(m.Choice==Decision.Discard && m.Step==DuelStep.Cleanup)
                {
                    Assert.True(m.HumanTurn);
                    Assert.Equal(m.You.Hand.Count-m.HandLimit(m.You),m.DiscardsLeft);
                    cleanups++;
                }
                if(m.Thinking is {} request)
                {
                    Assert.True(m.Answer(request,seed%2==0?null:seed%request.Plays.Length));
                    Assert.False(m.Answer(request,0));
                    replies++;
                }
                else pilot.Step();
                foreach(var log in m.Log.Skip(start))
                {
                    if(log.Draw is not {} d) continue;
                    if(!d.TurnDraw){Assert.NotEmpty(d.Source);continue;}
                    draws++;
                    Assert.Equal(d.ActiveHuman,d.RecipientHuman);
                    Assert.Equal(starts==(d.Turn%2==1),d.ActiveHuman);
                    Assert.True(d.Turn>1);
                    Assert.Equal(d.Turn,m.Turn);
                    Assert.Equal(DuelStep.Draw,m.Step);
                    var atDraw=Assert.IsType<HandState>(log.Hands);
                    Assert.Equal(before with {Step=DuelStep.Draw,
                        You=before.You+(d.ActiveHuman?1:0),Bot=before.Bot+(d.ActiveHuman?0:1),
                        YourLibrary=before.YourLibrary-(d.ActiveHuman?1:0),BotLibrary=before.BotLibrary-(d.ActiveHuman?0:1)},atDraw);
                    if(m.HandSnapshot()!=atDraw)
                        output.WriteLine($"{id} {seed} · {atDraw} → {m.HandSnapshot()} · "+string.Join(" / ",m.Log.Skip(start).Select(e=>e.Key+" "+e.Args.FirstOrDefault())));
                }
            }
            var normal=m.Log.Select(e=>e.Draw).OfType<DrawEvent>().Where(d=>d.TurnDraw).ToArray();
            Assert.Equal(normal.Length,normal.DistinctBy(d=>d.Turn).Count());
            Assert.True(m.Turn>=until || m.Step==DuelStep.Result,m.Status);
            Assert.DoesNotContain(m.Log,e=>e.Key=="Refused");
            games++;
        }
        output.WriteLine($"TOURS · {games} duels · {replies} réponses simulées · {draws} pioches normales · {cleanups} défausses");
        Assert.True(replies>0 && draws>0);
    }
}
