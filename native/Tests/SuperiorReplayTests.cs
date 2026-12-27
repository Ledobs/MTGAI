using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Domain.PlayZone;
using Xunit;
namespace DeckLab.Tests;

public class SuperiorReplayTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task DinaAgainstSuperior()
    {
        if(Environment.GetEnvironmentVariable("REPLENISH_FIXTURES") is not {} dir) return;
        var data=new AnalysisSources(dir);
        Assert.True(await data.Load(false,default,true));
        var lines=ListImport.Parse(File.ReadAllText(Directory.GetFiles(dir,"*MoxField*.txt").First())).Lines;
        lines[0]=lines[0] with {Zone=DeckZone.Commander};
        var player=new TrainingDeck("Dina","Commander",lines);
        var other=TrainingLibrary.Included.Single(d=>d.PublicId=="Mt8wIwcy0kie4A1o6pQHog");
        var m=new TrainingMatch(player,other,data.Cards,40,false,true,52080);
        var names=other.Lines.Where(l=>l.Zone is DeckZone.Commander or DeckZone.Main).Select(l=>l.Name).Distinct().ToArray();
        output.WriteLine($"Superior · {names.Count(n=>!m.Program(n)!.Has(Op.Unknown))}/{names.Length} noms reconnus");
        var spider=Assert.Single(m.Bot.In(Command));
        Assert.Equal("Superior Spider-Man",spider.Copy.Name);
        Assert.Equal(TrainingMatch.Brewer,Assert.Single(m.You.In(Command)).Copy.Name);
        Assert.Equal(8,m.You.In(Reserve).Length);
        Assert.Equal((92,92),(m.You.Remaining,m.Bot.Remaining));
        var pilot=new DuelPilot(m);
        int searches=0,copies=0;
        while(m.Step!=DuelStep.Result)
        {
            var before=m.Choice;
            var life=m.You.Life;
            var size=m.You.Remaining;
            var hand=m.You.Hand.Count;
            if(m.StackItems.LastOrDefault() is {Effect.Code:Op.ExileModel,EventCard:{} model})
            {
                copies++;
                var copy=m.Bot.Find(spider.Id)!;
                Assert.True(copy.Commander);
                Assert.Equal(("Bloodghast",4,4),(copy.CopiedFrom,m.Power(copy),m.Health(copy)));
                Assert.Equal(Graveyard,m.You.Find(model.Id)!.Zone);
                Assert.True(m.Has(copy,"can't block"));
                Assert.Equal(2,m.Tax(copy));
            }
            pilot.Step();
            if(before==Decision.Search)
            {
                searches++;
                Assert.Equal(pilot.Searched!.Id,m.KnownLibraryTop!.Id);
                Assert.Equal((life-2,size,hand),(m.You.Life,m.You.Remaining,m.You.Hand.Count));
            }
        }
        output.WriteLine($"Tutor {pilot.Searched?.Copy.Name} -> {pilot.DrawConfirmed}");
        output.WriteLine(m.Status+" · "+pilot.Actions+" décisions");
        Assert.Equal((1,1),(searches,copies));
        Assert.True(pilot.DrawConfirmed);
        Assert.Contains(m.You.In(Exile),c=>c.Copy.Name=="Bloodghast");
        Assert.Contains(m.You.In(Graveyard),c=>c.Copy.Name=="Cauldron of Essence");
        Assert.Equal(3,m.CommanderDamage(spider));
        Assert.Equal(3,m.Power(m.Bot.Find(spider.Id)!));
        Assert.DoesNotContain(m.Log,e=>e.Key=="Refused");
        Assert.False(m.Assisted);
        Assert.Equal((17,1,0,42,-1),(m.Turn,m.Wins,m.Losses,m.You.Life,m.Bot.Life));
    }
}
