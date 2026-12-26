using DeckLab.Domain;
using DeckLab.Persistence;
using Xunit;
using Xunit.Abstractions;
namespace DeckLab.Tests;

public class StudyTests(ITestOutputHelper log)
{
    static PlannedCard P(string name,int qty=1,DeckZone zone=DeckZone.Main)=>new(new(name,qty,"","","nonfoil",zone),null,0);
    [Fact]
    public async Task ExternalDataSmoke()
    {
        // Optional local acceptance run on previously downloaded reference data and user-supplied exports.
        if(Environment.GetEnvironmentVariable("REPLENISH_FIXTURES") is not {} dir) return;
        var db=new AnalysisSources(dir);
        Assert.True(await db.Load(false,default));
        log.WriteLine($"{db.Cards.Count} records / {db.Recipes.Length} combos");
        var advisor=new DeckAdvisor(db.Cards.Values);
        var store=new ScryfallStore(Path.Combine(dir,"scryfall.sqlite"));
        var prices=store.LowestPrices();
        foreach(var file in Directory.GetFiles(dir,"*.txt"))
        {
            var list=ListImport.Parse(File.ReadAllText(file));
            Assert.True(list.Valid);
            if(list.Lines.All(l=>l.Zone!=DeckZone.Commander)) list.Lines[0]=list.Lines[0] with {Zone=DeckZone.Commander};
            var id=Guid.NewGuid();
            var snapshot=new Snapshot([],[],0,null){Lists=new Dictionary<Guid,DeckLine[]>{{id,list.Lines}}};
            var plans=store.Enrich(snapshot).Plans.GetValueOrDefault(id) ?? list.Lines.Select(l=>new PlannedCard(l,null,0)).ToArray();
            var study=new DeckStudy(plans,db.Cards,db.Recipes,[]);
            var power=DeckPower.Evaluate(study);
            log.WriteLine($"DINA {advisor.Count} cards {prices.Count} quotes, {study.OpenRecipes.Length} templates, {power.Score}/100 {power}, {string.Join(", ",power.Changers)} {power.Pairs.Length} pairs.");
            var cut=DeckAdvisor.DefaultCut(study)!;
            foreach(var target in study.Cards.Where(c=>c==cut || c.Name is "Demonic Tutor" or "Exquisite Blood"))
            {
                var advice=advisor.Recommend(study,target,"commander",prices);
                log.WriteLine($"DINA {target.Name} {advice.Original?.Cents} -> {advice.Best?.Card.Name} {advice.Best?.Cost} (+{advice.Best?.Gains}/-{advice.Best?.Losses}) | {advice.Budget?.Card.Name} {advice.Budget?.Cost} (+{advice.Budget?.Gains})");
            }
            var batch=DeckFiling.Prepare(new(id,"Dina"),plans,[],true,true,false);
            log.WriteLine($"DINA created {batch.Created}, unresolved {batch.Unidentified}");
            Assert.Equal(100,batch.Created);
            using var tmp=new Demo();
            var pc=tmp.Open("pc");
            pc.RecordBatch(batch.Actions);
            var reloaded=store.Enrich(pc.Snapshot());
            Assert.Equal(100,reloaded.Copies.Count);
            Assert.Empty(DeckFiling.Prepare(new(id,"Dina"),plans,reloaded.Copies,false,true,false).Actions);
            Assert.All(reloaded.Copies,c=>Assert.Equal(id,c.Latest.Deck));
            var side=Enumerable.Range(0,plans.Length).Where(i=>plans[i].Line.Zone==DeckZone.Sideboard)
                .ToDictionary(i=>i,i=>plans[i].Line.Quantity);
            if(side.Count>0)
            {
                pc.RecordBatch(DeckFiling.Prepare(new(id,"Dina"),plans,reloaded.Copies,false,true,true).Actions);
                var filed=store.Enrich(pc.Snapshot());
                pc.RecordBatch(DeckChanges.RemoveRows(filed,id,side,_=>"Boîte"));
                var trimmed=pc.Snapshot();
                Assert.Equal(100+side.Values.Sum(),trimmed.Copies.Count);
                Assert.Equal(100,trimmed.Copies.Count(c=>c.Latest.Deck==id));
                Assert.DoesNotContain(trimmed.Lists[id],l=>l.Zone==DeckZone.Sideboard);
                log.WriteLine($"DINA after reserve removal: {trimmed.Copies.Count} owned, 100 in deck");
                var table=new PracticeTable(filed,id);
                Assert.Equal(7,table.Hand.Count);
                Assert.Equal(92,table.Remaining);
                var card=table.Hand[4];
                table.Toggle(card);
                Assert.Equal(6,table.Hand.Count);
                Assert.Same(card,Assert.Single(table.Battlefield));
                Assert.True(table.Draw());
                Assert.Equal(7,table.Hand.Count);
                table.Toggle(card);
                Assert.Empty(table.Battlefield);
                Assert.Same(card,table.Hand.Last());
                Assert.True(table.Draw());
                Assert.Equal(9,table.Hand.Count);
                Assert.Equal(90,table.Remaining);
                Assert.Equal(trimmed.Pending,pc.Snapshot().Pending);
                log.WriteLine("DINA hand 7 -> 6 -> 7 -> 8 -> 9, library 90");
            }
            if(prices.Count>0)
            {
                var rec=advisor.Recommend(study,cut,"commander",prices);
                Assert.NotNull(rec.Budget);
                Assert.True(rec.Budget.Cost<rec.Best!.Cost);
                foreach(var option in new[]{rec.Best,rec.Budget})
                {
                    var changed=plans.Where(p=>p!=cut.Plan).Append(P(option.Card.Name));
                    var trial=new DeckStudy(changed,db.Cards,db.Recipes,[]);
                    int Complete(DeckStudy d)=>d.Combos.Count(c=>c.Missing.Length==0);
                    Assert.Equal(Complete(study)+option.Gains-option.Losses,Complete(trial));
                    log.WriteLine($"DINA trial {option.Card.Name}: {Complete(trial)} combos, power {DeckPower.Evaluate(trial).Score}");
                }
            }
            Assert.Equal(4,power.Bracket);
            log.WriteLine($"{Path.GetFileName(file)}: {study.Size} ({study.Sideboard} side) lands={study.Lands} unknown={study.Unknown} total={study.Values.Sum()} median={study.Median}");
            log.WriteLine(string.Join(", ",study.Cards.Where(c=>c.Card==null).Select(c=>c.Name)));
            log.WriteLine(string.Join(", ",study.Mana));
            log.WriteLine(string.Join(", ",study.Combos.GroupBy(c=>c.Missing.Length).Select(g=>$"{g.Key}={g.Count()}")));
            Assert.Equal(100,study.Size);
            Assert.Equal(35,study.Lands);
            Assert.Equal(178,study.Values.Sum());
            Assert.Equal(2,study.Median);
            Assert.Equal(27,study.Mana.Single(m=>m.Color=='B').Sources);
            Assert.Equal(24,study.Mana.Single(m=>m.Color=='G').Sources);
            Assert.Equal(0,study.Unknown);
            Assert.Contains(study.Combos,c=>c.Missing.Length==0 &&
                c.Combo.Parts.Any(p=>p.Name=="Exquisite Blood") && c.Combo.Parts.Any(p=>p.Name=="Sanguine Bond"));
        }
    }

    [Fact]
    public void ReversibleTreatmentUsesSingleNameButTransformCardsKeepBothFaces()
    {
        Assert.Equal("Overgrown Tomb",DeckStudy.Canonical("Overgrown Tomb // Overgrown Tomb"));
        Assert.Equal("Front // Back",DeckStudy.Canonical("Front // Back"));
    }

    [Fact]
    public void SpellbookSkipsGenericSlotsAndFlagsInvalidStreams()
    {
        using var file=new MemoryStream("""
            {"variants":[{"status":"OK","requires":[{}]},
            {"id":"ok","status":"OK","requires":[],"identity":"BG","uses":[
              {"card":{"name":"A"},"quantity":1,"zoneLocations":["B"],"mustBeCommander":false},
              {"card":{"name":"B"},"quantity":1,"zoneLocations":["H"],"mustBeCommander":true}
            ],"produces":[{"feature":{"name":"Result"}}],"description":"Read ] before [."}]}
            """u8.ToArray());
        var recipe=Assert.Single(AnalysisSources.ReadRecipes(file));
        Assert.Equal("Result",recipe.Outcome);
        Assert.True(recipe.Parts[1].Commander);
        Assert.Throws<InvalidDataException>(()=>AnalysisSources.ReadRecipes(Stream.Null));
    }

    [Fact]
    public void HistoryCountsFinishedRoundsWithOneSeatForThisDeck()
    {
        var id=Guid.NewGuid();
        var table=new MatchTable(new("Commander","","",[new("A","A",id),new("B","B",Guid.NewGuid())],40,0,0,0,0,0,false),0);
        var won=table.Finish(0,DateTimeOffset.Now).Result;
        var report=new DeckStudy([],new Dictionary<string,OracleCard>(),[],[],id,[won,won with{Winner=-1,First=1},won with{Ended=null}]);
        Assert.Equal(new RecordLine("Total",2,1,1),report.History.Single(x=>x.Key=="Total"));
        Assert.Equal(1,report.History.Single(x=>x.Key=="First").Wins);
        Assert.Equal(2,report.History.Single(x=>x.Key=="vs B").Games);
    }

    [Fact]
    public void OddsRespectSamplingWithoutReplacement()
    {
        Assert.Equal(1d/6,DrawOdds.Chance(4,2,2,2,2),10);
        Assert.Equal(1,DrawOdds.Chance(100,35,7,0,7),10);
        Assert.Equal(0,DrawOdds.Chance(60,0,7,1,7));
        Assert.Throws<ArgumentOutOfRangeException>(()=>DrawOdds.Chance(2,1,3,1,2));
    }

    [Fact]
    public void CommanderIsNotDrawnAndSideboardDoesNotCompleteCombo()
    {
        var id=Guid.NewGuid();
        var owned=new Copy(id,"B","","",[],[]);
        var commander=new OracleCard("A","Legendary Creature","Whenever you gain life",2,"{B/G}{G}","BG","",false,new());
        var oracle=new Dictionary<string,OracleCard>{{"A",commander},{"Forest",new("Forest","Basic Land — Forest","",0,"","G","G",false,new())}};
        Recipe combo=new("1",[new("A",1,true,"B"),new("B",1,false,"B")],"B","test","test","",10);
        var study=new DeckStudy([P("A",1,DeckZone.Commander),P("B",1,DeckZone.Sideboard),P("Forest",5),P("Q",1,DeckZone.Maybe)],
            oracle,[combo,combo with {Identity="U"}],[owned,owned]);
        Assert.Equal(6,study.Size);
        Assert.Equal(5,study.Library);
        Assert.Equal(5,study.Lands);
        Assert.Equal(2,study.Median);
        Assert.Equal(.5,study.Mana.Single(r=>r.Color=='B').Cost);
        Assert.Equal(5,study.Mana.Single(r=>r.Color=='G').Lands);
        Assert.Equal(1,study.Stock["B"]);
        Assert.True(Assert.Single(study.Combos).InStock);
        Assert.Equal("B",Assert.Single(study.Combos[0].Missing));
        Assert.Single(study.Roles["LifeGain"]);
    }
}
