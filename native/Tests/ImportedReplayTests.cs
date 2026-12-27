using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Domain.PlayZone;
using Xunit;
namespace DeckLab.Tests;

public class ImportedReplayTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task AgentCanPilotImportedDeck()
    {
        if(Environment.GetEnvironmentVariable("REPLENISH_IMPORTED") is not {} path) return;
        var dir=Environment.GetEnvironmentVariable("REPLENISH_FIXTURES")!;
        var data=new AnalysisSources(dir);
        Assert.True(await data.Load(false,default,true));
        var raw=new TrainingDeck("Import","Commander",
            System.Text.Json.JsonSerializer.Deserialize<DeckLine[]>(File.ReadAllText(path))!);
        var lines=ListImport.Parse(File.ReadAllText(Directory.GetFiles(dir,"*MoxField*.txt").First())).Lines;
        lines[0]=lines[0] with {Zone=DeckZone.Commander};
        var m=new TrainingMatch(new("Dina","Commander",lines),raw.CommanderOptions(data.Cards).First(),data.Cards,40,false,true,52080);
        var commander=Assert.Single(m.Bot.In(Command));
        var pilot=new DuelPilot(m);
        try { while(m.Step!=DuelStep.Result) pilot.Step(); }
        finally
        {
            foreach(var e in m.Log.Where(e=>e.Key is "BotPlay" or "Refused" || e.Args.FirstOrDefault()?.ToString()?.Contains("coût d’attaque")==true))
                output.WriteLine(e.Context+" · "+string.Join(" ",e.Args)+" · "+e.Detail);
        }
        output.WriteLine($"IA · {commander.Copy.Name} · {m.Status} · {pilot.Actions} décisions · {m.ResultReason}");
        Assert.Contains(m.Log,e=>e.Key=="BotPlay" && e.Args.Contains(commander.Copy.Name));
        Assert.DoesNotContain(m.Log,e=>e.Key=="Refused");
        Assert.False(m.Assisted);
    }

    [Fact]
    public async Task ImportedCommander()
    {
        if(Environment.GetEnvironmentVariable("REPLENISH_IMPORTED") is not {} path) return;
        var data=new AnalysisSources(Environment.GetEnvironmentVariable("REPLENISH_FIXTURES")!);
        Assert.True(await data.Load(false,default,true));
        var lines=System.Text.Json.JsonSerializer.Deserialize<DeckLine[]>(File.ReadAllText(path))!;
        var raw=new TrainingDeck("Import","Commander",lines);
        var player=raw.CommanderOptions(data.Cards).First();
        Assert.Equal(0,raw.Leaders);
        Assert.Equal((99,1),(player.Main,player.Leaders));
        var other=TrainingLibrary.Included.Single(d=>d.PublicId=="Mt8wIwcy0kie4A1o6pQHog");
        var m=new TrainingMatch(player,other,data.Cards,40,false,true,52080);
        var names=lines.Where(l=>l.Zone!=DeckZone.Sideboard).Select(l=>l.Name).ToArray();
        output.WriteLine($"Import · {names.Count(n=>m.Program(n)?.Has(Op.Unknown)==false)}/{names.Length}");
        var pilot=new DuelPilot(m);
        try {while(m.Step!=DuelStep.Result) pilot.Step();}
        finally
        {
            foreach(var e in m.Log.Where(e=>e.Key is "YouPlay" or "BotPlay" or "Refused" ||
                e.Args.FirstOrDefault()?.ToString()?.Contains("condition de copie non remplie")==true))
                output.WriteLine(e.Context+" · "+e.Key+" · "+string.Join(" ",e.Args)+" "+e.Detail);
            output.WriteLine(m.Status+" · "+pilot.Actions);
        }
        var leader=Assert.Single(m.You.In(Field),c=>c.Commander);
        Assert.Equal(24,m.CommanderDamage(leader));
        Assert.Contains("blessures de commandant",m.ResultReason);
        Assert.Contains(m.Log,e=>e.Args.FirstOrDefault()?.ToString()?.Contains("condition de copie non remplie")==true);
        Assert.Equal(6,m.You.In(Reserve).Length);
        Assert.False(m.Assisted);
        Assert.Equal(1,m.Wins+m.Losses);
        Assert.DoesNotContain(m.Log,e=>e.Key=="Refused");
    }
}
