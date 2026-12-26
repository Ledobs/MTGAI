using System.Text.RegularExpressions;

namespace DeckLab.Domain;

public sealed record OracleCard(string Name,string Type,string Text,double? Value,string Cost,string Identity,
    string Produces,bool GameChanger,Dictionary<string,string> Legalities,string? Image=null,
    int? Power=null,int? Toughness=null,string[]? Keywords=null,string OracleId="",string? FrontText=null)
{
    public int? Loyalty {get;init;}
    public PrepareFace? Prepare {get;init;}
    public bool Land => Type.Split(" // ")[0].Contains("Land");
    public bool Basic => Land && Type.Contains("Basic");
    public bool Spell => Prepare==null && (Type.Contains("Sorcery") || Type.Contains("Instant"));
    public bool Repeatable => Basic || Text.Contains("deck can have any number",StringComparison.OrdinalIgnoreCase);
    public double Pips(char color) => Regex.Matches(Cost,@"\{([^}]+)\}").Sum(m=>{
        string s=m.Groups[1].Value;
        if(!s.Contains(color)) return 0d;
        return 1d/s.Count(c=>"WUBRGC".Contains(c));
    });
}

public record PrepareFace(string Name,string Cost,string Type,string Text);
public record ComboPart(string Name,int Quantity,bool Commander,string Location);
public record Recipe(string Id,ComboPart[] Parts,string Identity,string Requirements,string Outcome,string Steps,int Popularity)
{
    public string[] Slots { get; init; }=[];
}
public record ComboMatch(Recipe Combo,string[] Missing,bool InStock);
public record ManaRow(char Color,double Cost,int Sources,int Lands);
public record Bin(int Mana,int Permanents,int Spells);
public record RecordLine(string Key,int Games,int Wins,int Draws);
public record StudyCard(PlannedCard Plan, OracleCard? Card)
{
    public int Qty => Plan.Line.Quantity;
    public string Name => Card?.Name ?? Plan.Line.Name;
    public bool Commander => Plan.Line.Zone==DeckZone.Commander;
}

public static class DrawOdds
{
    // Hypergeometric recurrence, starting with an empty hand.
    public static double Chance(int size,int hits,int draws,int min,int max)
    {
        if(size<0 || hits<0 || hits>size || draws<0 || draws>size) throw new ArgumentOutOfRangeException();
        double[] states=new double[draws+1];
        states[0]=1;
        for(int i=0;i<draws;i++)
            for(int j=i;j>=0;j--)
            {
                if(states[j]==0) continue;
                var p=(hits-j)/(double)(size-i);
                states[j+1]+=states[j]*p;
                states[j]*=1-p;
            }
        return Math.Clamp(states.Where((_,i)=>i>=min && i<=max).Sum(),0,1);
    }
}

public sealed class DeckStudy
{
    // A reversible treatment can repeat the same Oracle name on both sides.
    public static string Canonical(string name)
    {
        var halves=name.Split(" // ");
        return halves.Length==2 && Names.Equals(halves[0],halves[1])?halves[0]:name;
    }
    static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    public StudyCard[] Cards { get; }
    public int Size => Cards.Sum(c=>c.Qty);
    public int Library => Cards.Where(c=>!c.Commander).Sum(c=>c.Qty);
    public int Lands => Cards.Where(c=>!c.Commander && c.Card?.Land==true).Sum(c=>c.Qty);
    public int Unknown => Cards.Where(c=>c.Card?.Value==null).Sum(c=>c.Qty);
    public double[] Values {get;}
    public double Median => Values.Length==0 ? 0 : (Values[(Values.Length-1)/2]+Values[Values.Length/2])/2;
    public Bin[] Curve {get;}
    public ManaRow[] Mana {get;}
    public Dictionary<string,StudyCard[]> Roles {get;}
    public Dictionary<string,int> Stock {get;}
    public Dictionary<string,int> Needs {get;}
    public Dictionary<string,int> Missing {get;}
    public ComboMatch[] Combos {get;}
    public ComboMatch[] OpenRecipes {get;}
    public string? Identity {get;}
    public int Sideboard {get;}
    public int Maybe {get;}
    public RecordLine[] History {get;}
    public StudyCard[] Leaders => Cards.Where(x=>x.Commander).ToArray();

    // Text cues are intentionally inspectable. Roles overlap and are never a legality check.
    static readonly Dictionary<string,string> Patterns=new(){
        ["Ramp"]=@"\badd (?:\{|one|two|three|an amount|mana|x )|search your library[^.]*land[^.]*battlefield|additional land|create[^.]*treasure token",
        ["Draw"]=@"\bdraw(?:s)? (?:a |an |two|three|four|that|x |cards|equal)|look at the top[^.]*into your hand",
        ["Remove"]=@"(?:destroy|exile|counter) (?:up to |another |all |each )?(?:one |two |a )?target|target creature gets -",
        ["Sweep"]=@"(?:destroy|exile|return) (?:all|each)|(?:all creatures|each creature)[^.]*get[s]? -",
        ["Tutor"]=@"search your library",
        ["Protect"]=@"hexproof|indestructible|protection from|ward |phases out|phase out",
        ["LifeGain"]=@"gain(?:s)? (?:\d+|that much|x|life|an amount of) (?:more )?life|gain life|lifelink",
        ["Drain"]=@"(?:opponent|player|each other player)[^.]*loses? [^.]*life|whenever [^.]*dies[^.]*opponent",
        ["Sacrifice"]=@"\bsacrifice (?:a|an|another|one|two|x|any|this|each|all)\b",
        ["Death"]=@"\b(?:dies|die)\b|whenever you sacrifice",
        ["Tokens"]=@"create[s]? [^.]*token",
        ["Grave"]=@"(?:return|cast|play)[^.]*from your graveyard",
        ["Counters"]=@"[-+]1/[-+]1 counter"
    };
    static readonly Dictionary<string,Regex> Rules=Patterns.ToDictionary(k=>k.Key,k=>
        new Regex(k.Value,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.Compiled));
    public static string[] Tags(OracleCard card)=>Rules.Where(k=>(k.Key!="Ramp" || !card.Land)
        && k.Value.IsMatch(card.Text)).Select(k=>k.Key).ToArray();

    public DeckStudy(IEnumerable<PlannedCard> plans,IReadOnlyDictionary<string,OracleCard> oracle,
        IEnumerable<Recipe> recipes,IEnumerable<Copy> inventory,Guid? deck=null,IEnumerable<Round>? rounds=null)
    {
        var list=plans.ToArray();
        Sideboard=list.Where(p=>p.Line.Zone is DeckZone.Sideboard or DeckZone.Companion).Sum(p=>p.Line.Quantity);
        Maybe=list.Where(p=>p.Line.Zone==DeckZone.Maybe).Sum(p=>p.Line.Quantity);
        Cards=list.Where(p=>p.Line.Zone is DeckZone.Main or DeckZone.Commander)
            .Select(p=>new StudyCard(p,oracle.GetValueOrDefault(Canonical(p.Print?.Name ?? p.Line.Name))
                ?? oracle.GetValueOrDefault(p.Line.Name))).ToArray();
        Identity=Leaders.Length==0 || Leaders.Any(c=>c.Card==null) ? null :
            new string(Leaders.SelectMany(c=>c.Card!.Identity).Distinct().ToArray());
        var costs=Cards.Where(c=>c.Card is { Land:false, Value:not null }).ToArray();
        Values=costs.SelectMany(c=>Enumerable.Repeat(c.Card!.Value!.Value,c.Qty)).Order().ToArray();
        Curve=costs.GroupBy(c=>Math.Min(7,(int)c.Card!.Value!.Value)).OrderBy(g=>g.Key)
            .Select(g=>new Bin(g.Key,g.Where(c=>!c.Card!.Spell).Sum(c=>c.Qty),g.Where(c=>c.Card!.Spell).Sum(c=>c.Qty))).ToArray();
        Mana="WUBRGC".Select(color=>new ManaRow(color,costs.Sum(c=>c.Card!.Pips(color)*c.Qty),
            Cards.Where(c=>!c.Commander && c.Card?.Produces.Contains(color)==true).Sum(c=>c.Qty),
            Cards.Where(c=>!c.Commander && c.Card is {Land:true} a && a.Produces.Contains(color)).Sum(c=>c.Qty)))
            .Where(x=>x.Cost>0 || x.Sources>0).ToArray();
        Roles=Rules.ToDictionary(k=>k.Key,k=>Cards.Where(c=>c.Card is {} a && (k.Key!="Ramp" || !a.Land)
            && k.Value.IsMatch(a.Text)).ToArray());

        Stock=inventory.DistinctBy(c=>c.Id).Select(c=>Canonical(c.Market?.Card.Name ?? c.Name))
            .GroupBy(n=>oracle.GetValueOrDefault(n)?.Name ?? n,Names).ToDictionary(g=>g.Key,g=>g.Count(),Names);
        Needs=Cards.GroupBy(c=>c.Name,Names).ToDictionary(g=>g.Key,g=>g.Sum(c=>c.Qty),Names);
        Missing=Needs.Where(p=>Stock.GetValueOrDefault(p.Key)<p.Value)
            .ToDictionary(p=>p.Key,p=>p.Value-Stock.GetValueOrDefault(p.Key),Names);
        var command=Leaders.Select(c=>c.Name).ToHashSet(Names);
        var found=new List<ComboMatch>();
        foreach(var recipe in recipes)
        {
            if(Identity!=null && recipe.Identity.Any(c=>c!='C' && !Identity.Contains(c))) continue;
            if(!recipe.Parts.Any(p=>Needs.ContainsKey(p.Name)) ||
                recipe.Parts.Any(p=>p.Commander && !command.Contains(p.Name))) continue;
            var missing=recipe.Parts.Where(p=>Needs.GetValueOrDefault(p.Name)<p.Quantity).ToArray();
            if(missing.Length>2 || missing.Length==recipe.Parts.Length) continue;
            found.Add(new(recipe,missing.Select(p=>p.Name).ToArray(),missing.All(p=>Stock.GetValueOrDefault(p.Name)>=p.Quantity)));
        }
        OpenRecipes=found.Where(x=>x.Combo.Slots.Length>0).OrderBy(x=>x.Missing.Length)
            .ThenByDescending(x=>x.Combo.Popularity).ToArray();
        Combos=found.Where(x=>x.Combo.Slots.Length==0).OrderBy(x=>x.Missing.Length).ThenByDescending(x=>x.InStock)
            .ThenByDescending(x=>x.Combo.Popularity).ThenBy(x=>x.Combo.Id,StringComparer.Ordinal).ToArray();
        var results=new List<(string Key,bool Win,bool Draw)>();
        if(deck!=null)
        foreach(var round in rounds ?? [])
        {
            var seats=round.Settings.Players;
            var i=Array.FindIndex(seats,p=>p.DeckId==deck);
            if(i<0 || round.Ended==null || seats.Count(p=>p.DeckId==deck)!=1) continue;
            void Add(string key)=>results.Add((key,round.Winner==i,round.Winner<0));
            Add("Total");
            Add(round.First==i?"First":"Later");
            foreach(var rival in seats.Where((p,j)=>i!=j && p.Deck.Length>0).Select(p=>p.Deck).Distinct(Names))
                Add("vs "+rival);
        }
        History=results.GroupBy(x=>x.Key).Select(g=>new RecordLine(g.Key,g.Count(),g.Count(x=>x.Win),g.Count(x=>x.Draw))).ToArray();
    }
}
