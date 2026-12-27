using DeckLab.Domain;
using System.Text.Json;

static class FitVictory
{
    public static void Run(string file,string output,TrainingDeck[] pool,IReadOnlyDictionary<string,OracleCard> index)
    {
        using var document=JsonDocument.Parse(File.ReadAllText(file));
        var report=document.RootElement.GetProperty("report");
        var train=report.GetProperty("train").EnumerateArray().Select(v=>v.GetString()!).ToHashSet();
        var test=report.GetProperty("test").EnumerateArray().Select(v=>v.GetString()!).ToHashSet();
        if(train.Overlaps(test)) throw new InvalidDataException("Overlapping decks");
        var stats=pool.ToDictionary(d=>d.PublicId!,d=>VictoryModel.Describe(d,index));
        var data=new List<(double[] x,double y)>();
        foreach(var row in document.RootElement.GetProperty("games").EnumerateArray())
        {
            if(row.GetProperty("phase").GetString()!="train") continue;
            int result=row.GetProperty("result").GetInt32();
            if(Math.Abs(result)!=1) continue;
            string id=row.GetProperty(result==1?"a":"b").GetString()!;
            if(!train.Contains(id)) throw new InvalidDataException("Unexpected training list");
            data.Add((stats[id],row.GetProperty("reason").GetString()!.Contains("blessures de commandant")?1:0));
        }
        double[] weights=new double[data[0].x.Length];
        for(int epoch=0;epoch<500;epoch++)
        {
            double[] gradients=new double[weights.Length];
            foreach(var (x,y) in data)
            {
                double error=y-VictoryModel.Predict(weights,x);
                for(int i=0;i<weights.Length;i++) gradients[i]+=error*x[i];
            }
            for(int i=0;i<weights.Length;i++) weights[i]+=.25*(gradients[i]/data.Count-(i==0?0:.01*weights[i]));
        }
        var groups=document.RootElement.GetProperty("games").EnumerateArray()
            .Where(g=>g.GetProperty("phase").GetString()!="train").Take(128).ToArray();
        double prior=data.Average(d=>d.y);
        double errorModel=0,errorPrior=0;
        int samples=0;
        // Only the seat controlled by the reference policy contributes to evaluation.
        foreach(var g in groups)
        {
            int result=g.GetProperty("result").GetInt32();
            if(result!=(g.GetProperty("phase").GetString()=="test-first"?-1:1)) continue;
            string id=g.GetProperty(result==1?"a":"b").GetString()!;
            if(!test.Contains(id)) throw new InvalidDataException();
            double y=g.GetProperty("reason").GetString()!.Contains("blessures de commandant")?1:0;
            errorModel+=Math.Pow(y-VictoryModel.Predict(weights,stats[id]),2);
            errorPrior+=Math.Pow(y-prior,2);
            samples++;
        }
        var model=new {weights,examples=data.Count,commander=data.Sum(d=>d.y),samples,brier=samples>0?errorModel/samples:1,baseline=samples>0?errorPrior/samples:1};
        Console.WriteLine(JsonSerializer.Serialize(model));
        File.WriteAllText(output,JsonSerializer.Serialize(model));
    }
}
