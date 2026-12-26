using System.Text.RegularExpressions;
using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public record PaymentPlan(string Cost,Guid[] Sources,string Remainder,string Explanation,ManaUse[] Uses,bool Human)
{
    public int LifeLoss=>Uses.Sum(u=>u.Damage+u.PayLife);
}
public sealed partial class TrainingMatch
{
    string Identity(PracticeTable owner)=>string.Concat((owner==You?player:opponent).Lines
        .Where(l=>l.Zone==DeckZone.Commander).Select(l=>index.GetValueOrDefault(DeckStudy.Canonical(l.Name))?.Identity));
    IEnumerable<ManaMode> Modes(PracticeTable owner,PlayCard c)
    {
        if(c.Tapped || Sick(c) || owner.Find(c.Id) is not {Zone:Field}) yield break;
        if(Can(c,Op.Petal)) yield return new("WUBRG");
        if(Rules(c) is not {} r) yield break;
        if(r.Basic && r.Produces.Length>0) yield return new(r.Produces);
        foreach(var a in Abilities(c))
            if(a.Mana is {} mode && mode.PayLife<=owner.Life)
                yield return mode.Commander?mode with {Colors=Identity(owner)}:mode;
        if(!IsLand(c)) yield break;
        if(AllLandsHaveType(Op.AllForest)) yield return new("G");
        if(AllLandsHaveType(Op.AllSwamp)) yield return new("B");
    }
    string Mana(PracticeTable owner,PlayCard c)
    {
        var modes=Modes(owner,c).ToArray();
        bool twice=modes.Any(m=>m.Colors=="CC");
        return (twice?"CC":"")+string.Concat(modes.SelectMany(m=>m.Colors).Where(k=>!twice || k!='C').Distinct());
    }
    ManaUse? ChooseMana(PracticeTable owner,PlayCard source,string colors)
    {
        foreach(var m in Modes(owner,source).OrderBy(m=>m.Damage+m.PayLife).ThenBy(m=>m.PayLife))
            foreach(char k in m.Colors)
                if(colors.Contains(k)) return new(source.Id,k,m.Damage,m.PayLife);
        return null;
    }
    public string ManaLabel(PlayCard source,char color)=>"{"+color+"}"+ChooseMana(You,source,color.ToString())?.Consequence+
        (Can(source,Op.Petal)?" · Sacrifice":"");
    public int Resources(bool human)=>Pool(human).Length+Side(human).In(Field).Sum(c=>Mana(Side(human),c) switch {""=>0,var m when m.StartsWith("CC")=>2,_=>1});
    string Price(PlayCard c)=>Rules(c)?.Cost.Split(" // ")[0]+(c.Zone==Command && Tax(c)>0?" + {"+Tax(c)+"}":"");
    public PaymentPlan? Proposal(PlayCard card,Guid[]? sources=null)=>PlayableBy(You,card.Id) is {} c?Payment(You,c,sources):null;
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
        if(generic>units.Count-pips.Length) return null;
        var needs=pips.Concat(Enumerable.Repeat("",generic)).ToArray();
        var costs=new int[needs.Length,units.Count];
        var choices=new ManaUse?[needs.Length,units.Count];
        bool flexibleColor=!ability && Borrowed(owner,c);
        for(int row=0;row<needs.Length;row++)
        for(int col=0;col<units.Count;col++)
        {
            var (colors,source)=units[col];
            var want=needs[row];
            if(want!="" && !(flexibleColor && want!="C")) colors=colors.Contains(want)?want:"";
            if(colors==""){costs[row,col]=-1;continue;}
            if(source==null) continue;
            var choice=ChooseMana(owner,source,colors);
            choices[row,col]=choice;
            costs[row,col]=choice==null?-1:(choice.PayLife+choice.Damage)*10000+
                (Can(source,Op.Petal)?100:Creature(source)?20:colors=="CC"?1:2);
        }
        var paid=ManaAssignment.Solve(costs);
        if(paid==null) return null;
        List<ManaUse> uses=[];List<string> details=[];
        for(int row=0;row<paid.Length;row++)
        {
            int col=paid[row];
            var (colors,source)=units[col];
            var choice=choices[row,col];
            if(choice!=null) uses.Add(choice);
            details.Add((source?.Copy.Name??"Mana Pool")+(source!=null && Can(source,Op.Petal)?" · Sacrifice":"")+" → {"+(choice?.Color??colors[0])+"}"+choice?.Consequence.Replace("sur toi","sur "+Who(owner==You)));
        }
        var ids=uses.Select(u=>u.Source).Distinct().ToArray();
        if(selected!=null && ids.Length!=selected.Length || uses.Sum(u=>u.PayLife)>owner.Life) return null;
        string left=string.Concat(units.Where((u,i)=>!paid.Contains(i) && (u.Source==null || ids.Contains(u.Source.Id))).Select(u=>u.Colors));
        return new(cost,ids,left,cost+" · "+(details.Count==0?"aucune source à Tap":string.Join(", ",details)),[..uses],owner==You);
    }
    void PayConsequences(PracticeTable owner,ManaUse use)
    {
        if(use.PayLife>0) Lose(owner,use.PayLife);
        if(use.Damage>0) Lose(owner,use.Damage);
        if(use.PayLife+use.Damage>0)
            Trace(owner.Find(use.Source)?.Copy.Name+" → "+Who(owner==You)+" · {"+use.Color+"}"+
                use.Consequence.Replace("sur toi","sur "+Who(owner==You)),"605.3b · 119.2");
    }
    void Spend(PracticeTable owner,PaymentPlan plan)
    {
        if(plan.Human!=(owner==You) || plan.Sources.Any(id=>owner.Find(id) is not {Zone:Field,Tapped:false}))
            throw new InvalidOperationException("Les sources de mana doivent être disponibles chez le payeur.");
        if(plan.Uses.Length!=0 || plan.Cost is not ("{0}" or ""))
            Trace(Who(plan.Human)+" · Paiement · "+plan.Explanation,"601.2h · 605.3b");
        foreach(var id in plan.Sources)
        {
            owner.Change(id,tap:true);
            PayConsequences(owner,plan.Uses.First(u=>u.Source==id));
            if(owner.Find(id) is {} source && Can(source,Op.Petal)) Leave(owner,source,sacrifice:true);
        }
        if(owner==You) humanPool=plan.Remainder;else botPool=plan.Remainder;
    }
    public string TapMana(PlayCard card,char color)
    {
        if(!Priority || You.Find(card.Id) is not {Zone:Field} c || !Mana(You,c).Contains(color))
            return Refuse("Cannot","605.3b · 302.6");
        if(ChooseMana(You,c,color.ToString()) is not {} use) return Refuse("Cannot","605.3b");
        Remember("la production de mana");
        var produced=color=='C' && Mana(You,c).StartsWith("CC")?"CC":color.ToString();
        You.Change(c.Id,tap:true);PayConsequences(You,use);
        if(Can(c,Op.Petal)) Leave(You,c,sacrifice:true);
        humanPool+=produced;botPassed=false;
        Trace(c.Copy.Name+" · +"+produced,"605.3b · 106.4",oracle:Rules(c)?.Text??Abilities(c).First().Clause);
        Check();if(Step!=DuelStep.Result) PendingTriggers();
        return "";
    }
    public string Colors(PlayCard c)=>Mana(You,c);
}
