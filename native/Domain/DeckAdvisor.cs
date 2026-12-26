namespace DeckLab.Domain;

public record Offer(long Cents,string Code,string Number,string Finish);
public record Suggestion(OracleCard Card,string[] Roles,int Score,int Gains,int Losses,bool Owned,Offer? Price,string[] Partners)
{
    public long? Cost=>Owned?0:Price?.Cents;
}
public record Advice(StudyCard Cut,Suggestion? Best,Suggestion? Budget,Suggestion? Owned,Offer? Original,int Evaluated);

public sealed class DeckAdvisor
{
    sealed record Profile(OracleCard Card,string[] Tags);
    readonly Profile[] index;
    public int Count=>index.Length;
    public DeckAdvisor(IEnumerable<OracleCard> cards,CancellationToken ct=default)
    {
        index=cards.DistinctBy(c=>c.Name,StringComparer.OrdinalIgnoreCase).Select(c=>{
            ct.ThrowIfCancellationRequested();
            return new Profile(c,DeckStudy.Tags(c));
        }).ToArray();
    }

    static readonly string[][] Links=[
        ["LifeGain","Drain"],["Death","Sacrifice"],["Tokens","Sacrifice"],["Grave","Sacrifice"],
        ["Tokens","Death"],["Counters","Tokens"]];
    static string Kind(OracleCard card)=>card.Type.Split(" // ")[0].Split(" — ")[0].Split(' ')[^1];
    static int SearchScope(OracleCard card)
    {
        var t=card.Text.ToLowerInvariant();
        if(t.Contains("search your library for a card") || t.Contains("search your library for any card")) return 3;
        if(t.Contains("creature card") || t.Contains("creature or")) return 2;
        if(t.Contains("land card") || t.Contains("forest card") || t.Contains("swamp card")) return 1;
        return 0;
    }
    static int Lost(DeckStudy r,StudyCard cut)=>r.Combos.Count(x=>x.Missing.Length==0 &&
        x.Combo.Parts.Any(p=>p.Name==cut.Name && p.Quantity>=r.Needs[cut.Name]));

    // The initial swap leaves the mana base, commander and completed recipes intact when possible.
    public static StudyCard? DefaultCut(DeckStudy r)=>r.Cards.Where(c=>!c.Commander && c.Card is {Land:false})
        .OrderBy(c=>Lost(r,c)).ThenBy(c=>r.Roles.Count(p=>p.Value.Contains(c)))
        .ThenByDescending(c=>c.Card!.Value).ThenBy(c=>c.Name,StringComparer.Ordinal).FirstOrDefault();

    public Advice Recommend(DeckStudy r,StudyCard cut,string format,IReadOnlyDictionary<string,Offer> prices)
    {
        var original=r.Missing.ContainsKey(cut.Name)?prices.GetValueOrDefault(cut.Name):null;
        if(cut.Commander || cut.Card==null || !r.Cards.Contains(cut) || format=="" ||
           format=="commander" && r.Identity==null) return new(cut,null,null,null,original,0);
        var target=cut.Card;
        var targetTags=DeckStudy.Tags(target);
        int scope=SearchScope(target);
        var weights=r.Roles.ToDictionary(k=>k.Key,k=>k.Value.Sum(c=>c.Qty)-(k.Value.Contains(cut)?1:0));
        var leaderTags=r.Roles.Where(p=>p.Value.Any(c=>c.Commander)).Select(p=>p.Key).ToHashSet();
        var gains=r.Combos.Where(x=>x.Missing.Length==1 &&
            x.Combo.Parts.All(p=>p.Quantity<=r.Needs.GetValueOrDefault(p.Name)+(p.Name==x.Missing[0]?1:0)-(p.Name==cut.Name?1:0)))
            .ToLookup(x=>x.Missing[0]);
        int losses=Lost(r,cut),evaluated=0;
        var ranked=new List<Suggestion>();
        var identity=format=="commander"?r.Identity!:string.Concat(r.Cards.Select(c=>c.Card?.Identity));
        foreach(var profile in index)
        {
            var c=profile.Card;
            if(c.Land!=target.Land || r.Needs.ContainsKey(c.Name) || c.Identity.Any(x=>!identity.Contains(x))
                || c.Legalities.GetValueOrDefault(format) is not ("legal" or "restricted")) continue;
            evaluated++;
            var tags=profile.Tags;
            var unlock=gains[c.Name].ToArray();
            int common=tags.Count(targetTags.Contains);
            bool similar=Kind(c)==Kind(target);
            if(c.Land)
            {
                if(!target.Produces.Any(ch=>c.Produces.Contains(ch))) continue;
            }
            else if(targetTags.Length>0 ? common==0 : unlock.Length==0 && tags.Length==0) continue;
            if(!target.Land && targetTags.Contains("Tutor") &&
                (!tags.Contains("Tutor") || scope!=0 && SearchScope(c)!=scope)) continue;
            int synergy=tags.Sum(t=>Math.Min(6,weights[t])+(leaderTags.Contains(t)?4:0));
            foreach(var link in Links)
            {
                if(tags.Contains(link[0])) synergy+=Math.Min(8,weights[link[1]]);
                if(tags.Contains(link[1])) synergy+=Math.Min(8,weights[link[0]]);
            }
            int gain=unlock.Length;
            int score=22*(Math.Min(8,gain)-losses)+Math.Min(42,synergy)+
                12*common+(similar?5:0)-(int)(3*Math.Max(0,(c.Value??0)-(target.Value??0)));
            if(scope==3 && targetTags.Contains("Tutor"))
                score+=(c.Text.Contains("into your hand")?15:0)+(c.Spell?10:0);
            if(c.Land) score+=12*c.Produces.Intersect(target.Produces).Count();
            if(score+22*losses<=0) continue;
            string[] partners=unlock.SelectMany(x=>x.Combo.Parts).Select(p=>p.Name).Where(n=>n!=c.Name).Distinct().Take(4).ToArray();
            ranked.Add(new(c,tags,score,gain,losses,r.Stock.GetValueOrDefault(c.Name)>0,prices.GetValueOrDefault(c.Name),partners));
        }
        var sorted=ranked.OrderByDescending(x=>x.Score).ThenBy(x=>x.Cost??long.MaxValue).ThenBy(x=>x.Card.Name,StringComparer.Ordinal).ToArray();
        var best=sorted.FirstOrDefault();
        bool Close(Suggestion s)=>best!=null && (target.Land?
            s.Card.Produces.Intersect(best.Card.Produces).Intersect(target.Produces).Any():
            s.Roles.Intersect(best.Roles).Any() || s.Partners.Intersect(best.Partners).Any());
        var budget=best?.Cost is long cost && cost>0 ? sorted.Where(s=>s.Cost<cost && Close(s))
            .OrderByDescending(s=>s.Roles.Intersect(best.Roles).Count() + (s.Partners.Intersect(best.Partners).Any()?2:0))
            .ThenByDescending(s=>s.Score).ThenBy(s=>s.Cost).FirstOrDefault() : null;
        var owned=sorted.FirstOrDefault(s=>s.Owned && s!=best && s!=budget);
        return new(cut,best,budget,owned,original,evaluated);
    }
}
