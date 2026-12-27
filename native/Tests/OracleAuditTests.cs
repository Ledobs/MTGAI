using DeckLab.Domain;
using DeckLab.Persistence;
using Xunit;

namespace DeckLab.Tests;

public class OracleAuditTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task CatalogueCompilation()
    {
        if(Environment.GetEnvironmentVariable("REPLENISH_FIXTURES") is not {} dir) return;
        var sources=new AnalysisSources(dir);
        Assert.True(await sources.Load(false,default,true));
        var pool=sources.Cards.Values.DistinctBy(c=>c.Name).Where(c=>c.Legalities.GetValueOrDefault("commander")=="legal").ToArray();
        var cards=pool.Select(TrainingOracle.Compile).ToArray();
        if(Environment.GetEnvironmentVariable("REPLENISH_AUDIT") is {} destination)
            await File.WriteAllLinesAsync(destination,cards.Select(c=>System.Text.Json.JsonSerializer.Serialize(
                new {c.Face,Complete=!c.Has(Op.Unknown),Missing=c.Instructions.Where(i=>i.Code==Op.Unknown).Select(i=>i.Clause)})));
        var learned=cards.SelectMany(s=>s.Instructions).Where(i=>i.Interpretation!=null).ToArray();
        output.WriteLine($"SEMANTIC {learned.Length} clauses · {cards.Count(s=>s.Instructions.Any(i=>i.Interpretation!=null))} cartes · {learned.Select(i=>i.Clause).Distinct().Count()} textes");
        Assert.True(cards.Length>10000);
        output.WriteLine($"CATALOGUE {cards.Length} complete {cards.Count(s=>!s.Has(Op.Unknown))} partial {cards.Count(s=>s.Status=="Partiel")} unknown {cards.Count(s=>s.Status=="Inconnu")}");
    }
}
