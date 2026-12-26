using System.Text.RegularExpressions;
using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public record PaymentPlan(string Cost,Guid[] Sources,string Remainder,string Explanation);
public sealed partial class TrainingMatch
{
    string Identity(PracticeTable owner)=>string.Concat((owner==You?player:opponent).Lines
        .Where(l=>l.Zone==DeckZone.Commander).Select(l=>index.GetValueOrDefault(DeckStudy.Canonical(l.Name))?.Identity));
    string Mana(PracticeTable owner,PlayCard c)
    {
        if(c.Tapped || Sick(c) || Rules(c) is not {} r) return "";
        var colors=PrintedMana(owner,c,r);
        if(!IsLand(c)) return colors;
        if(!colors.Contains('G') && AllLandsHaveType(Op.AllForest)) colors+="G";
        if(!colors.Contains('B') && AllLandsHaveType(Op.AllSwamp)) colors+="B";
        return colors;
    }
    string PrintedMana(PracticeTable owner,PlayCard c,OracleCard r)
    {
        if(r.Basic) return r.Produces;
        if(Can(c,Op.Petal)) return "WUBRG";
        if(!Can(c,Op.Mana)) return "";
        if(r.Text.Contains("commander's color identity")) return Identity(owner);
        if(r.Text.Contains("{T}: Add {C}{C}.")) return "CC";
        var clause=Program(c.Copy.Name)!.Instructions.First(i=>i.Code==Op.Mana).Clause;
        return clause.Contains("any color")?"WUBRG":string.Concat(Regex.Matches(clause,@"\{([WUBRGC])\}").Select(m=>m.Groups[1].Value));
    }
    public int Resources(bool human)=>Pool(human).Length+Side(human).In(Field).Sum(c=>Mana(Side(human),c) switch {""=>0,var m when m.StartsWith("CC")=>2,_=>1});
    string Price(PlayCard c)=>Rules(c)?.Cost.Split(" // ")[0]+(c.Zone==Command && Tax(c)>0?" + {"+Tax(c)+"}":"");
    public PaymentPlan? Proposal(PlayCard card,Guid[]? sources=null)=>You.Find(card.Id) is {} c?Payment(You,c,sources):null;
    public PlayCard[] Sources=>You.In(Field).Where(c=>Mana(You,c)!="").ToArray();

    // Match colored requirements to individual mana units. Generic mana uses the remaining units.
    PaymentPlan? Payment(PracticeTable owner,PlayCard c,Guid[]? selected=null,bool ability=false,bool alternative=false,string? activation=null,int? singleLands=null,Guid? exclude=null)
    {
        string cost=ability?(activation??"{2}"):alternative?"{0}":Price(c);
        if(!ability && Can(c,Op.Discount) && (owner==You?humanGain:botGain) && cost.StartsWith("{2}"))
            cost=cost[3..];
        if(!ability && (Rules(c) is not {} r || !Regex.IsMatch(r.Cost.Split(" // ")[0],@"^(?:\{(?:\d+|[WUBRGC])\})+$"))) return null;
        var pool=Pool(owner==You);
        var sources=owner.In(Field).Where(s=>s.Id!=exclude && Mana(owner,s)!="" && (selected==null || selected.Contains(s.Id)))
            .OrderBy(s=>Can(s,Op.Petal)).ThenBy(Creature).ThenBy(s=>Mana(owner,s).Length).ToArray();
        if(selected!=null && selected.Length!=sources.Length) return null;
        // Lands producing {C}{C} may use one granted land ability instead, never both.
        if(singleLands==null && (forestSource || swampSource))
        {
            int flexible=sources.Count(p=>Mana(owner,p) is {Length:>2} m && m.StartsWith("CC"));
            if(flexible>0)
            {
                for(int i=0;i<=flexible;i++)
                    if(Payment(owner,c,selected,ability,alternative,activation,i,exclude) is {} plan) return plan;
                return null;
            }
        }
        int single=singleLands??0;
        List<(string Colors,PlayCard? Source)> units=pool.Select(k=>(k.ToString(),(PlayCard?)null)).ToList();
        foreach(var s in sources)
        {
            var colors=Mana(owner,s);
            if(colors.StartsWith("CC") && colors.Length>2) colors=single-- > 0?colors[2..]:"CC";
            if(colors=="CC") units.AddRange([("C",s),("C",s)]);
            else units.Add((colors,s));
        }
        var symbols=Regex.Matches(cost,@"\{([^}]+)\}").Select(m=>m.Groups[1].Value).ToArray();
        int generic=symbols.Sum(x=>int.TryParse(x,out int n)?n:0);
        if(!ability && Creature(c) && Black(c))
        {
            int reduction=Math.Min(generic,owner.In(Field).Count(p=>Can(p,Op.BlackDiscount)));
            if(reduction>0)
            {
                generic-=reduction;
                cost=(generic==0?"":"{"+generic+"}")+string.Concat(symbols.Where(p=>!int.TryParse(p,out _)).Select(p=>"{"+p+"}"));
                if(cost=="") cost="{0}";
            }
        }
        var pips=symbols.Where(x=>"WUBRGC".Contains(x)).ToArray();
        var paid=new Dictionary<int,int>();
        bool Assign(int pip,HashSet<int> seen)
        {
            for(int i=0;i<units.Count;i++)
                if(units[i].Colors.Contains(pips[pip]) && seen.Add(i) &&
                    (!paid.TryGetValue(i,out int prior) || Assign(prior,seen))) {paid[i]=pip;return true;}
            return false;
        }
        for(int i=0;i<pips.Length;i++) if(!Assign(i,[])) return null;
        foreach(var i in Enumerable.Range(0,units.Count).Where(i=>!paid.ContainsKey(i))
            .OrderBy(i=>units[i].Source==null?0:Mana(owner,units[i].Source!)=="CC"?1:2))
        {
            if(generic==0) break;
            paid.Add(i,-1);generic--;
        }
        if(generic!=0) return null;
        var use=paid.Keys.Select(i=>units[i].Source).OfType<PlayCard>().Distinct().ToArray();
        if(selected!=null && use.Length!=selected.Length) return null;
        string left=string.Concat(units.Where((u,i)=>!paid.ContainsKey(i) && (u.Source==null || use.Contains(u.Source))).Select(u=>u.Colors));
        string detail=string.Join(", ",paid.Select(p=>(units[p.Key].Source?.Copy.Name??"Mana Pool")+" → "+
            (p.Value<0?units[p.Key].Colors[..1]:pips[p.Value])));
        return new(cost,use.Select(s=>s.Id).ToArray(),left,cost+" · "+(detail==""?"aucune source à Tap":detail));
    }
    void Spend(PracticeTable owner,PaymentPlan plan)
    {
        foreach(var id in plan.Sources)
        {
            owner.Change(id,tap:true);
            if(owner.Find(id) is {} source && Can(source,Op.Petal)) Leave(owner,source,sacrifice:true);
        }
        if(owner==You) humanPool=plan.Remainder;else botPool=plan.Remainder;
    }
    public string TapMana(PlayCard card,char color)
    {
        if(!Priority || You.Find(card.Id) is not {Zone:Field} c || !Mana(You,c).Contains(color))
            return Refuse("Cannot","605.3b · 302.6");
        Remember("la production de mana");
        var produced=color=='C' && Mana(You,c).StartsWith("CC")?"CC":color.ToString();
        You.Change(c.Id,tap:true);
        if(Can(c,Op.Petal)) Leave(You,c,sacrifice:true);
        humanPool+=produced;botPassed=false;
        Trace(c.Copy.Name+" · +"+produced,"605.3b · 106.4",oracle:Rules(c)!.Text);
        return "";
    }
    public string Colors(PlayCard c)=>Mana(You,c);
}
