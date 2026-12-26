using DeckLab.Persistence;
using DeckLab.Domain;
using Xunit;

namespace DeckLab.Tests;

public class RulesCorpusTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task ReferenceQuestionsOnFrozenEvents()
    {
        if(Environment.GetEnvironmentVariable("REPLENISH_RULES_FIXTURES") is not {} dir) return;
        var index=new RulesIndex(dir);
        if(!index.Ready) ImportCorpus(index,dir);
        Assert.True(index.Ready);
        var data=new AnalysisSources(Environment.GetEnvironmentVariable("REPLENISH_FIXTURES")!);
        Assert.True(await data.Load(false,default,true));
        var baseline=OracleTrial.Prepare(OracleTrial.Card("Instant","Draw a card.")).Log.Last().Facts!;
        (string Name,string Question,string Rule,string Expected)[] cases=[
            ("Vampiric Tutor","Pourquoi chercher sans révéler ?","701.23d · 701.23e · 701.24b","701.24b"),
            ("Worldly Tutor","Pourquoi chercher une créature ?","701.23b · 701.24b","701.23b"),
            ("Demonic Tutor","Pourquoi la carte va en main ?","701.23d · 701.23e","701.23d"),
            ("Sylvan Library","Pourquoi la pioche précède le trigger ?","504.1 · 504.2 · 603.2","504.1"),
            ("Pest Infestation","Pourquoi aucun token ?","608.2b","608.2b"),
            ("Pest Rescuer","Pourquoi le trigger ne se déclenche pas ?","603.4","603.4"),
            ("Brawn","Pourquoi plus de trample ?","611.3a · 400.7","611.3a"),
            ("Priest of Forgotten Gods","Pourquoi le mana ?","602.2 · 601.2h","602.2"),
            ("Yawgmoth, Thran Physician","Pourquoi la cible est illégale ?","608.2b","608.2b")];
        int recalled=0,citations=0;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        foreach(var (name,question,rule,expected) in cases)
        {
            var card=data.Cards[name];
            var evt=new DuelEvent("Trace","Test public"){Oracle=card.Text,Rule=rule,
                Facts=baseline with {Source=name,OracleId=card.OracleId,Payer="IA"}};
            var answer=DuelAnswers.Explain(index,evt,question);
            Assert.False(answer.Abstained,name);
            if(answer.Citations.Any(c=>c.Kind=="CR" && c.Id==expected) &&
                answer.Citations.Any(c=>c.Kind=="Oracle" && c.Id==card.OracleId && card.Text.Contains(c.Body))) recalled++;
            Assert.All(answer.Citations,c=>Assert.True(c.SafeLink && c.Body.Length>0));
            citations+=answer.Citations.Length;
            Assert.InRange(answer.Citations.Length,1,5);
        }
        output.WriteLine($"RAG · rappel@5 {recalled}/{cases.Length} · {citations} extraits vérifiés · {watch.Elapsed.TotalMilliseconds/cases.Length:F2} ms/question");
        Assert.Equal(cases.Length,recalled);
        Assert.Contains(index.Retrieve("701.23b"),c=>c.Id=="701.23b");
        Assert.Contains(index.Retrieve(data.Cards["Vampiric Tutor"].OracleId),c=>c.Kind=="Ruling");
    }

    [Fact]
    public void OfflineCorpus()
    {
        if(Environment.GetEnvironmentVariable("REPLENISH_RULES_FIXTURES") is not {} dir) return;
        ImportCorpus(new RulesIndex(dir),dir);
    }

    void ImportCorpus(RulesIndex index,string dir)
    {
        var watch=System.Diagnostics.Stopwatch.StartNew();
        using var rulings=File.OpenRead(Path.Combine(dir,"rulings.gz"));
        index.Import(Path.Combine(Environment.GetEnvironmentVariable("REPLENISH_FIXTURES")!,"oracle.gz"),
            File.ReadAllText(Path.Combine(dir,"cr.txt")),rulings,default);
        Assert.True(index.Ready);
        output.WriteLine($"FTS5 · {new FileInfo(index.FileName).Length} octets · {watch.ElapsedMilliseconds} ms");
    }
}
