using System.Text.RegularExpressions;
using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

// Alternative mana abilities with an input cost or a quantity evaluated on the battlefield.
public sealed record ManaRecipe(string Input,string Output="",string Land="",bool Devotion=false,bool SacrificeSelf=false,string Offering="")
{
    public static ManaRecipe? Read(string text)
    {
        if(Regex.Match(text,@"^Sacrifice this (?:token|creature|artifact|permanent): Add \{([WUBRGC])\}\.$") is {Success:true} sac)
            return new("{0}",sac.Groups[1].Value,SacrificeSelf:true);
        if(Regex.Match(text,@"^\{T\}, Sacrifice a (Food|Treasure|Clue): Add one mana of any color\.$") is {Success:true} food)
            return new("{0}",Offering:food.Groups[1].Value);
        var m=Regex.Match(text,@"^((?:\{(?:[1-9]\d?|[WUBRGC]|[WUBRG]/[WUBRG])\})+), \{T\}: (.+)$");
        if(!m.Success) return null;
        string input=m.Groups[1].Value,body=m.Groups[2].Value;
        if(Regex.IsMatch(body,@"^Add (?:\{[WUBRGC]\}){2}\.$"))
            return new(input,string.Concat(body.Where("WUBRGC".Contains)));
        if(body=="Choose a color. Add an amount of mana of that color equal to your devotion to that color.")
            return new(input,Devotion:true);
        if(Regex.Match(body,@"^Add \{([WUBRGC])\} for each (Swamp|Plains|Mountain|Forest|Island) you control\.$") is {Success:true} count)
            return new(input,count.Groups[1].Value,count.Groups[2].Value);
        if(Regex.IsMatch(body,@"^Add (?:\{[WUBRGC]\}){2}, (?:\{[WUBRGC]\}){2}, or (?:\{[WUBRGC]\}){2}\.$"))
            return new(input,string.Join(',',body[4..^1].Split(", ").Select(x=>string.Concat(x.Where("WUBRGC".Contains)))));
        return null;
    }
}

public sealed record ManaRoute(Guid Source,Guid? Sacrifice,bool Tap,string Output,PaymentPlan Input,string Label);
public sealed partial class TrainingMatch
{
    int Devotion(PracticeTable side,char color)=>side.In(Field).Sum(c=>
        (Rules(c)?.Cost.Split(" // ")[0]??"").Split('}').Count(s=>s.Contains(color)));
    int LandCount(PracticeTable side,string type)
    {
        bool all=type=="Swamp" && AllLandsHaveType(Op.AllSwamp) || type=="Forest" && AllLandsHaveType(Op.AllForest);
        return side.In(Field).Count(c=>IsLand(c) && (all || Rules(c)!.Type.Split(" // ")[0].Split(' ').Contains(type)));
    }
    IEnumerable<string> Outputs(PracticeTable owner,ManaRecipe recipe)
    {
        if(recipe.Devotion)
            return "WUBRG".Select(k=>new string(k,Devotion(owner,k))).Where(s=>s.Length>0);
        if(recipe.Land!="") return [new string(recipe.Output[0],LandCount(owner,recipe.Land))];
        if(recipe.Offering!="") return "WUBRG".Select(k=>k.ToString());
        return recipe.Output.Split(',');
    }
    IEnumerable<ManaRoute> Routes(PracticeTable owner,PlayCard source,Guid? exclude=null,Guid? reserved=null,Guid[]? selected=null,ManaRoute? prior=null)
    {
        if(source.Zone!=Field || source.Id==exclude || selected!=null && !selected.Contains(source.Id)) yield break;
        if(prior!=null && (prior.Source==source.Id || prior.Input.Sources.Contains(source.Id))) yield break;
        foreach(var a in Abilities(source))
        {
            if(a.Recipe is not {} r || r.SacrificeSelf && source.Id==reserved || !r.SacrificeSelf && (source.Tapped || Sick(source))) continue;
            Guid? sacrifice=r.SacrificeSelf?source.Id:null;
            if(r.Offering!="")
            {
                var food=owner.In(Field).FirstOrDefault(c=>c.Id!=reserved && c.Id!=exclude && c.Id!=prior?.Source &&
                    prior?.Input.Sources.Contains(c.Id)!=true &&
                    Matches(new(Subtype:r.Offering),c,source));
                if(food==null) continue;
                sacrifice=food.Id;
            }
            var omit=new HashSet<Guid>{source.Id};
            if(sacrifice is Guid id) omit.Add(id);
            if(exclude is Guid skip) omit.Add(skip);
            if(prior!=null) omit.UnionWith(prior.Input.Sources.Append(prior.Source));
            var input=DirectPayment(owner,source,ability:true,activation:r.Input,reserved:reserved,omit:omit,allowed:selected,
                initial:prior==null?null:prior.Input.Remainder+prior.Output);
            if(input==null) continue;
            if(prior!=null) input=Combine(owner,prior,input);
            foreach(var output in Outputs(owner,r).Where(s=>s.Length!=0).Select(s=>s+(r.SacrificeSelf?"":AdditionalMana(source))))
            {
                string label=(r.Input=="{0}"?"":r.Input+" · ")+(r.SacrificeSelf?"":"Tap · ")+
                    (sacrifice is Guid paid?"Sacrifice "+owner.Find(paid)!.Copy.Name+" · ":"")+"Add "+output;
                yield return new(source.Id,sacrifice,!r.SacrificeSelf,output,input,label);
            }
        }
    }
    public IEnumerable<ManaRoute> ManaOptions(PlayCard source)=>You.Find(source.Id) is {} c?Routes(You,c):[];
    public string Produce(ManaRoute choice)
    {
        if(!Priority || You.Find(choice.Source) is not {} source ||
            Routes(You,source).FirstOrDefault(r=>r.Output==choice.Output && r.Sacrifice==choice.Sacrifice && r.Label==choice.Label) is not {} route)
            return Refuse("Cannot","605.3");
        Remember("la production de mana");
        Produce(You,route);
        botPassed=false;Check();if(Step!=DuelStep.Result) PendingTriggers();
        return "";
    }
    void Produce(PracticeTable owner,ManaRoute route)
    {
        Spend(owner,route.Input);
        var source=owner.Find(route.Source)!;
        if(route.Tap) owner.Change(route.Source,tap:true);
        if(route.Sacrifice is Guid id) Leave(owner,owner.Find(id)!,sacrifice:true);
        if(owner==You) humanPool+=route.Output;else botPool+=route.Output;
        Trace(Who(owner==You)+" · "+source.Copy.Name+" · "+route.Label,"605.3b");
    }

    static PaymentPlan Combine(PracticeTable owner,ManaRoute route,PaymentPlan end)=>end with {
        Sources=[..route.Input.Sources,route.Source,..end.Sources],Uses=[..route.Input.Uses,..end.Uses],
        Explanation=owner.Find(route.Source)!.Copy.Name+" · "+route.Label+" · "+route.Input.Explanation+" → "+end.Explanation,Route=route};

    // Try direct, one conversion, then two. A sacrificed permanent can change devotion or land types.
    PaymentPlan? Payment(PracticeTable owner,PlayCard c,Guid[]? selected=null,bool ability=false,bool alternative=false,
        string? activation=null,Guid? exclude=null,Guid? reserved=null)
    {
        var direct=DirectPayment(owner,c,selected,ability,alternative,activation,exclude:exclude,reserved:reserved);
        if(direct!=null || !hasRecipes && !owner.In(Field).Any(p=>p.Definition?.Abilities.Any(a=>a.Recipe!=null)==true)) return direct;
        var field=owner.In(Field);
        var first=field.SelectMany(s=>Routes(owner,s,exclude,reserved,selected)).ToArray();
        var pairs=first.Where(r=>r.Sacrifice==null && !r.Input.Sources.Any(id=>Can(owner.Find(id)!,Op.Petal)))
            .SelectMany(r=>field.SelectMany(s=>Routes(owner,s,exclude,reserved,selected,r)));
        foreach(var route in first.Concat(pairs))
        {
            var spent=route.Input.Sources.Append(route.Source).ToArray();
            var omit=spent.ToHashSet();
            if(route.Sacrifice is Guid id) omit.Add(id);
            var rest=selected?.Where(id=>!spent.Contains(id)).ToArray();
            var end=DirectPayment(owner,c,rest,ability,alternative,activation,exclude:exclude,reserved:reserved,
                omit:omit,initial:route.Input.Remainder+route.Output);
            if(end==null || route.Input.Uses.Sum(u=>u.PayLife)+end.Uses.Sum(u=>u.PayLife)>owner.Life) continue;
            return Combine(owner,route,end);
        }
        return null;
    }
}
