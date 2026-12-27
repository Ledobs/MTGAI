namespace DeckLab.Domain;

// Conditional on a simulated win. Predict the route, never the probability of winning.
public static class VictoryModel
{
    // Fitted with Tools/SelfPlay fit. The training target is commander damage
    // versus other wins. Deck names and card identities are never features.
    static readonly double[] Coefficients=[0.19488758333457493,0.2901764905608262,0.44405590759563285,0.12978666813616155,-0.14008716122296277,0.11731589352325096,-0.03533912369927954,0.5278483109175836,0.15642119136433477];
    public static double CommanderShare(TrainingDeck deck,IReadOnlyDictionary<string,OracleCard> index)=>
        Predict(Coefficients,Describe(deck,index));
    public static double[] Describe(TrainingDeck deck,IReadOnlyDictionary<string,OracleCard> index)
    {
        OracleCard[] Cards(DeckZone zone)=>deck.Lines.Where(l=>l.Zone==zone)
            .SelectMany(l=>Enumerable.Repeat(index.GetValueOrDefault(DeckStudy.Canonical(l.Name)),l.Quantity))
            .OfType<OracleCard>().Where(c=>!TrainingOracle.Compile(c).Has(Op.Unknown)).ToArray();
        var commanders=Cards(DeckZone.Commander);
        var cards=Cards(DeckZone.Main);
        var plans=cards.SelectMany(c=>TrainingOracle.Compile(c).Instructions).Select(a=>a.Plan).OfType<OraclePlan>().ToArray();
        int effects(params EffectKind[] kinds)=>plans.Count(p=>p.Steps.Any(e=>kinds.Contains(e.Kind)));
        return [1,commanders.Length,commanders.Select(c=>(c.Power??0)/4d).DefaultIfEmpty().Max(),
            commanders.Any(c=>c.Keywords?.Any(k=>k is "Flying" or "Trample" or "Haste" or "Double strike")==true)?1:0,
            cards.Count(c=>c.Type.Contains("Creature"))/10d,effects(EffectKind.Damage,EffectKind.Lose)/4d,
            effects(EffectKind.Raise,EffectKind.GrantTurn,EffectKind.Counter)/4d,
            effects(EffectKind.Draw,EffectKind.Search)/8d,plans.Count(p=>p.Event==Signal.Cast)/3d];
    }
    public static double Predict(double[] weights,double[] profile)
    {
        if(weights.Length!=profile.Length) throw new ArgumentException("Profile dimensions");
        return profile[1]==0?0:1/(1+Math.Exp(-weights.Zip(profile,(a,b)=>a*b).Sum()));
    }
}
