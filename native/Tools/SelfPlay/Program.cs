using DeckLab.Domain;
using DeckLab.Persistence;
using System.Text.Json;

var dir=Environment.GetEnvironmentVariable("REPLENISH_FIXTURES")??throw new ArgumentException("REPLENISH_FIXTURES");
var source=new AnalysisSources(dir);
if(!await source.Load(false,default,true)) throw new InvalidDataException("Local Oracle archive missing");
if(args[0]=="fit")
{
    FitVictory.Run(args[1],args[2],TrainingLibrary.Included.Where(d=>d.Source=="Moxfield").ToArray(),source.Cards);
    return;
}
int seed=int.Parse(args[0]),episodes=int.Parse(args[1]),pairs=int.Parse(args[2]);
string output=args[3];
var rng=new Random(seed);
var pool=TrainingLibrary.Included.Where(d=>d.Source=="Moxfield" && d.Fits(true) && d.Missing(source.Cards).Length==0)
    .DistinctBy(d=>d.PublicId).OrderBy(d=>d.PublicId,StringComparer.Ordinal).ToArray();
if(pool.Length<8) throw new InvalidOperationException("Insufficient eligible lists.");
rng.Shuffle(pool);
int? episodeSeed=args.Length>4?int.Parse(args[4]):null;
if(episodeSeed is int value) rng=new Random(value);
int cut=pool.Length*4/5;
var train=pool[..cut];
var test=pool[cut..];
double[] weights=DuelPolicy.Previous(),baseline=DuelPolicy.Previous();
var corpus=pool.SelectMany(d=>d.Lines).Select(l=>DeckStudy.Canonical(l.Name)).Distinct()
    .Select(k=>source.Cards[k]).Select(TrainingOracle.Compile).Where(s=>!s.Has(Op.Unknown)).ToArray();
int With(EffectKind kind)=>corpus.Count(s=>s.Instructions.Any(i=>i.Plan?.Steps.Any(e=>e.Kind==kind)==true));
Console.WriteLine($"Goals {With(EffectKind.Win)} reveal {With(EffectKind.RevealUntil)}");
bool diverse=args.Length>5 && args[5]=="diverse";
bool focus=args.Length>5 && !diverse;
var curriculum=diverse?Focus.Create(episodeSeed??seed,true):default;
if(diverse)
{
    weights=DuelPolicy.Version25();baseline=DuelPolicy.Version25();
    // A stratified sample. Preserve all holdout lists, including library decks.
    train=train.Where(d=>!d.Lines.Any(l=>TrainingOracle.Compile(source.Cards[DeckStudy.Canonical(l.Name)])
        .Instructions.Any(a=>a.Plan?.Steps.Any(e=>e.Kind==EffectKind.Win && e.ComparedTo==Metric.Library)==true))).ToArray();
}
IReadOnlyDictionary<string,OracleCard> index=source.Cards;
if(focus)
{
    using var input=JsonDocument.Parse(File.ReadAllText(args[5]));
    var previous=input.RootElement.GetProperty("report");
    if(previous.GetProperty("seed").GetInt32()!=seed ||
        !previous.GetProperty("train").EnumerateArray().Select(v=>v.GetString()).SequenceEqual(train.Select(d=>d.PublicId)) ||
        !previous.GetProperty("features").EnumerateArray().Select(v=>v.GetString()).SequenceEqual(DuelPolicy.Features))
        throw new InvalidDataException("Mismatched split or policy.");
    weights=previous.GetProperty("weights").EnumerateArray().Select(v=>v.GetDouble()).ToArray();
    (train,index)=Focus.Create(episodeSeed??seed);
}
var games=new List<object>();
int finished=0,choices=0,draws=0,stack=0;
(int Result,int Decisions) Game(TrainingDeck a,TrainingDeck b,int shuffle,bool starts,string phase,
    DuelPolicy first,DuelPolicy second)
{
    bool scenario=a.Source=="Synthetic";
    var m=new TrainingMatch(a,b,scenario && diverse?curriculum.Cards:index,scenario?20:40,false,starts,shuffle);
    m.StartSelfPlay(first,second);
    var driver=new DuelPilot(m);
    string reason="turn-limit";
    try
    {
        while(m.Step!=DuelStep.Result && m.Turn<=110 && driver.Actions<1800) driver.Step();
        if(m.Step==DuelStep.Result) reason=m.ResultReason;
        else if(driver.Actions>=1800) reason="action-limit";
    }
    catch(InvalidOperationException ex) when(m.Choice!=Decision.None && ex.Message.Contains(m.Status))
    {
        reason="unhandled-choice "+m.Choice;
    }
    catch(InvalidOperationException error)
    {
        throw new InvalidOperationException($"{phase} · {a.PublicId} / {b.PublicId} · {shuffle} · starts={starts}",error);
    }
    var rejected=m.Log.FirstOrDefault(e=>e.Key=="Refused");
    if(rejected!=null) reason="refused "+string.Join(" ",rejected.Args);
    int result=m.Step==DuelStep.Result && rejected==null?Math.Sign(m.Wins-m.Losses):2;
    int n=first.Decisions+second.Decisions;
    games.Add(new {phase,scenario,a=a.PublicId,b=b.PublicId,shuffle,starts,result,reason,m.Turn,n,changed=first.Changed+second.Changed,driver.Actions,linked=first.LinkedChoices+second.LinkedChoices,m.SimulatedDrawSteps,m.SimulatedResolutions});
    if(phase=="train" && Math.Abs(result)==1)
    {
        finished++;choices+=n;draws+=m.SimulatedDrawSteps;stack+=m.SimulatedResolutions;
    }
    return (result,n);
}
(TrainingDeck,TrainingDeck) Pick(TrainingDeck[] group)
{
    int i=rng.Next(group.Length),j=rng.Next(group.Length-1);
    return (group[i],group[j>=i?j+1:j]);
}
var used=new HashSet<string>();
Console.WriteLine($"train {train.Length} test {test.Length}");
for(int i=0;i<episodes;i++)
{
    var (a,b)=Pick(diverse && i%2==1?curriculum.Decks:train);
    used.Add(a.Name);used.Add(b.Name);
    var first=new DuelPolicy(weights,rng.Next());
    var second=new DuelPolicy(weights,rng.Next());
    var (result,count)=Game(a,b,rng.Next(),rng.Next(2)==0,"train",first,second);
    // REINFORCE, terminal win/loss only. The two policies share the same
    // parameters and see opposite returns. No updates for interrupted games.
    if(Math.Abs(result)==1 && count>0)
    {
        double rate=(diverse?.08:.16)/Math.Sqrt(1+finished/50d)/Math.Sqrt(count);
        for(int j=focus || diverse && a.Source=="Synthetic"?19:0;j<weights.Length;j++)
            weights[j]=Math.Clamp(weights[j]+rate*result*(first.Gradient[j]-second.Gradient[j]),-1.5,1.5);
    }
    if((i+1)%10==0) Console.WriteLine($"{i+1} · {finished} finished · {choices} choices · {stack} stack");
}
// Keep the trained weights and games even if a holdout uncovers a rules defect.
if(pairs>0)
{
    var checkpoint=new {seed,episodeSeed,focus,diverse,episodes,finished,distinct=used.Count,choices,draws,stack,
        archive=TrainingLibrary.IncludedRevision,train=train.Select(d=>d.PublicId),test=test.Select(d=>d.PublicId),
        features=DuelPolicy.Features,weights};
    File.WriteAllText(output+".train.json",JsonSerializer.Serialize(new {report=checkpoint,games}));
}
index=source.Cards;
int wins=0,losses=0,ties=0,excluded=0;
for(int i=0;i<pairs;i++)
{
    var (a,b)=Pick(test);
    int shuffle=rng.Next();bool starts=rng.Next(2)==0;
    // Same decks, seats, initiative and shuffle. Exchange policies, not decks.
    var x=Game(a,b,shuffle,starts,"test-first",new(weights),new(baseline));
    var y=Game(a,b,shuffle,starts,"test-second",new(baseline),new(weights));
    if(x.Result==2 || y.Result==2){excluded++;continue;}
    foreach(int r in new[]{x.Result,-y.Result}) if(r==1) wins++;else if(r==-1) losses++;else ties++;
}
var report=new {seed,episodeSeed,focus,diverse,episodes,finished,distinct=used.Count,choices,draws,stack,pairs,wins,losses,ties,excluded,
    archive=TrainingLibrary.IncludedRevision,train=train.Select(d=>d.PublicId),test=test.Select(d=>d.PublicId),
    features=DuelPolicy.Features,weights};
Console.WriteLine(JsonSerializer.Serialize(report));
File.WriteAllText(output,JsonSerializer.Serialize(new {report,games}));
