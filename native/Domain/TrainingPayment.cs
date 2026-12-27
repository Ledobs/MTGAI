using System.Text.RegularExpressions;
using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed record CastExtras(bool Offspring=false,bool PayLife=false,Guid? Discard=null,Guid[]? Targets=null,Guid[]? Sacrifices=null,string? BasicType=null);
public record PaymentPlan(string Cost,Guid[] Sources,string Remainder,string Explanation,ManaUse[] Uses,bool Human,ManaRoute? Route=null)
{
    public int LifeLoss=>Uses.Sum(u=>u.Damage+u.PayLife);
}
public sealed partial class TrainingMatch
{
    string Identity(PracticeTable owner)=>string.Concat((owner==You?player:opponent).Lines
        .Where(l=>l.Zone==DeckZone.Commander).Select(l=>index.GetValueOrDefault(DeckStudy.Canonical(l.Name))?.Identity));
    // CR 106.7. Tapped lands and activation costs do not remove a potential
    // color. Two dependent lands alone cannot create a color out of nothing.
    string LandColors(PracticeTable t,bool follow=true)
    {
        HashSet<char> colors=[];
        foreach(var land in t.In(Field).Where(IsLand))
        {
            if(AllLandsHaveType(Op.AllForest)) colors.Add('G');
            if(AllLandsHaveType(Op.AllSwamp)) colors.Add('B');
            if(land.Silenced) continue;
            if(Rules(land) is {} r && (r.Basic || Can(land,Op.ChooseBasic))) colors.UnionWith(r.Produces);
            foreach(var a in Abilities(land))
            {
                if(a.Mana is {} mode) colors.UnionWith(mode.Commander?Identity(t):mode.Colors);
                if(a.Recipe is {} recipe) foreach(var output in Outputs(t,recipe)) colors.UnionWith(output);
                if(a.Code==Op.OpposingMana && follow) colors.UnionWith(LandColors(Side(t!=You),false));
            }
        }
        return string.Concat("WUBRG".Where(colors.Contains));
    }
    IEnumerable<ManaMode> Modes(PracticeTable owner,PlayCard c)
    {
        if(c.Tapped || Sick(c) || owner.Find(c.Id) is not {Zone:Field}) yield break;
        if(Can(c,Op.OpposingMana) && LandColors(Side(owner!=You)) is {Length:>0} colors) yield return new(colors);
        if(Can(c,Op.Petal)) yield return new("WUBRG");
        if(Rules(c) is {Land:true,Produces.Length:>0} r && !c.Silenced && (r.Basic || Can(c,Op.ChooseBasic))) yield return new(r.Produces);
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
        string.Concat(AdditionalMana(source).Select(k=>" + {"+k+"}"))+(Can(source,Op.Petal)?" · Sacrifice":"");
    public int Resources(bool human)=>Pool(human).Length+Side(human).In(Field).Sum(c=>Mana(Side(human),c) switch {""=>0,var m when m.StartsWith("CC")=>2+AdditionalMana(c).Length,_=>1+AdditionalMana(c).Length});
    string Price(PlayCard c)=>Rules(c)?.Cost.Split(" // ")[0]+(c.Zone==Command && Tax(c)>0?" + {"+Tax(c)+"}":"");
    public bool Variable(PlayCard c)=>Abilities(c).Any(a=>a.Plan?.Steps.Any(e=>e.Kind==EffectKind.ShrinkAll || e.Scale==Measure.Variable)==true);
    public int DiscardOrLife(PlayCard c)=>Abilities(c).FirstOrDefault(a=>a.Code==Op.DiscardOrLife) is {} option?
        int.Parse(option.Activation,System.Globalization.CultureInfo.InvariantCulture):0;
    public string? OffspringCost(PlayCard c)=>Abilities(c).FirstOrDefault(a=>a.Code==Op.Offspring)?.Activation;
    PaymentPlan? SpellPayment(PracticeTable owner,PlayCard c,Guid[]? selected,bool alternative,int variable,Guid? sacrifice,CastExtras? extras=null)
    {
        if(variable<0 || variable>0 && (!Variable(c) || alternative)) return null;
        var victims=extras?.Sacrifices??[];
        if(victims.Length>0 && (!Can(c,Op.CopyCost) || victims.Distinct().Count()!=victims.Length ||
            victims.Any(id=>owner.Find(id) is not {Zone:Field} unit || !Creature(unit)))) return null;
        int option=DiscardOrLife(c);
        if(extras is {Offspring:true} && (alternative || OffspringCost(c)==null)) return null;
        if(extras?.Discard is Guid discard && (discard==c.Id || owner.Find(discard) is not {Zone:Hand})) return null;
        if(extras!=null && (extras.PayLife && extras.Discard!=null || (extras.PayLife || extras.Discard!=null)!=(option>0))) return null;
        string cost=Price(c).Replace("{X}","{"+variable+"}")+(extras?.Offspring==true?OffspringCost(c):"");
        var plan=Payment(owner,c,selected,alternative:alternative,activation:cost,reserved:sacrifice);
        if(plan==null) return null;
        for(var part=plan;part!=null;part=part.Route?.Input)
            if(part.Route?.Sacrifice is Guid spent && victims.Contains(spent) ||
               part.Sources.Any(id=>victims.Contains(id) && Can(owner.Find(id)!,Op.Petal))) return null;
        int life=Can(c,Op.LifeX)?variable:extras?.PayLife==true?option:0;
        if(life>0 && life>owner.Life-plan.LifeLoss) return null;
        return life==0?plan:plan with {Explanation=plan.Explanation+" · Pay "+life+" life"};
    }
    public PaymentPlan? Proposal(PlayCard card,Guid[]? sources=null,int variable=0,Guid? sacrifice=null,CastExtras? extras=null)=>
        PlayableBy(You,card.Id) is {} c?SpellPayment(You,c,sources,false,variable,sacrifice,extras):null;
    public PlayCard[] Sources=>You.In(Field).Where(c=>Mana(You,c)!="" || ManaOptions(c).Any()).ToArray();

    // Match colored requirements to individual mana units. Generic mana uses the remaining units.
    PaymentPlan? DirectPayment(PracticeTable owner,PlayCard c,Guid[]? selected=null,bool ability=false,bool alternative=false,string? activation=null,int? singleLands=null,Guid? exclude=null,Guid? reserved=null,
        HashSet<Guid>? omit=null,Guid[]? allowed=null,string? initial=null)
    {
        string cost=ability?(activation??"{2}"):alternative?"{0}":activation??Price(c);
        if(!ability && Can(c,Op.Discount) && (owner==You?humanGain:botGain) && cost.StartsWith("{2}"))
            cost=cost[3..];
        if(!ability && (Rules(c) is not {} r || !Regex.IsMatch(Variable(c)?r.Cost.Replace("{X}","{0}"):r.Cost.Split(" // ")[0],@"^(?:\{(?:\d+|[WUBRGC]|[WUBRG]/[WUBRG])\})+$"))) return null;
        var pool=initial??Pool(owner==You);
        var sources=owner.In(Field).Where(s=>s.Id!=exclude && omit?.Contains(s.Id)!=true && (allowed==null || allowed.Contains(s.Id)) && (s.Id!=reserved || !Can(s,Op.Petal)) && Mana(owner,s)!="" && (selected==null || selected.Contains(s.Id)))
            .OrderBy(s=>Can(s,Op.Petal)).ThenBy(Creature).ThenBy(s=>Mana(owner,s).Length).ToArray();
        if(selected!=null && selected.Length!=sources.Length) return null;
        // Lands producing {C}{C} may use one granted land ability instead, never both.
        if(singleLands==null && (forestSource || swampSource))
        {
            int flexible=sources.Count(p=>Mana(owner,p) is {Length:>2} m && m.StartsWith("CC"));
            if(flexible>0)
            {
                for(int i=0;i<=flexible;i++)
                    if(DirectPayment(owner,c,selected,ability,alternative,activation,i,exclude,reserved,omit,allowed,initial) is {} plan) return plan;
                return null;
            }
        }
        int single=singleLands??0;
        List<(string Colors,PlayCard? Source)> units=pool.Select(k=>(k.ToString(),(PlayCard?)null)).ToList();
        var bonus=new HashSet<int>();
        foreach(var s in sources)
        {
            var colors=Mana(owner,s);
            if(colors.StartsWith("CC") && colors.Length>2) colors=single-- > 0?colors[2..]:"CC";
            if(colors=="CC") units.AddRange([("C",s),("C",s)]);
            else units.Add((colors,s));
            foreach(char k in AdditionalMana(s))
            {
                bonus.Add(units.Count);
                units.Add((k.ToString(),s));
            }
        }
        var symbols=Regex.Matches(cost,@"\{([^}]+)\}").Select(m=>m.Groups[1].Value).ToArray();
        long sum=symbols.Sum(x=>int.TryParse(x,out int n)?(long)n:0);
        if(sum>int.MaxValue) return null;
        int generic=(int)sum;
        if(!ability && generic>0 && (Creature(c) && Black(c) || Rules(c)?.Spell==true))
        {
            var discount=Creature(c)?Op.BlackDiscount:Op.SpellDiscount;
            int reduction=Math.Min(generic,owner.In(Field).Count(p=>Can(p,discount)));
            if(reduction>0)
            {
                generic-=reduction;
                cost=(generic==0?"":"{"+generic+"}")+string.Concat(symbols.Where(p=>!int.TryParse(p,out _)).Select(p=>"{"+p+"}"));
                if(cost=="") cost="{0}";
            }
        }
        var pips=symbols.Where(x=>!int.TryParse(x,out _)).Select(x=>x.Replace("/","")).ToArray();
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
            if(want!="" && !(flexibleColor && want!="C")) colors=string.Concat(colors.Where(k=>want.Contains(k)));
            if(colors==""){costs[row,col]=-1;continue;}
            if(source==null) continue;
            var choice=ChooseMana(owner,source,bonus.Contains(col)?Mana(owner,source):colors);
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
            if(choice!=null && !bonus.Contains(col)) uses.Add(choice);
            if(bonus.Contains(col))
            {
                details.Add(source!.Copy.Name+" · Aura → {"+colors+"}");
                continue;
            }
            details.Add((source?.Copy.Name??"Mana Pool")+(source!=null && Can(source,Op.Petal)?" · Sacrifice":"")+" → {"+(choice?.Color??colors[0])+"}"+choice?.Consequence.Replace("sur toi","sur "+Who(owner==You)));
        }
        // Tapping a land for the bonus alone must still produce one legal base color.
        foreach(int col in paid.Where(bonus.Contains))
        {
            var land=units[col].Source!;
            if(!uses.Any(u=>u.Source==land.Id)) uses.Add(ChooseMana(owner,land,Mana(owner,land))!);
        }
        var ids=uses.Select(u=>u.Source).Distinct().ToArray();
        if(selected!=null && ids.Length!=selected.Length || uses.Sum(u=>u.PayLife)>owner.Life) return null;
        string left=string.Concat(units.Where((u,i)=>!paid.Contains(i) && (u.Source==null || ids.Contains(u.Source.Id))).Select(u=>
            u.Colors.Length<=1?u.Colors:uses.First(m=>m.Source==u.Source!.Id).Color.ToString()));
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
        var direct=plan.Sources;
        if(plan.Human!=(owner==You)) throw new InvalidOperationException("Payeur incorrect.");
        if(plan.Route is {} route)
        {
            Produce(owner,route);
            direct=plan.Sources.Except(route.Input.Sources.Append(route.Source)).ToArray();
        }
        if(direct.Any(id=>owner.Find(id) is not {Zone:Field,Tapped:false}))
            throw new InvalidOperationException("Les sources de mana doivent être disponibles chez le payeur.");
        if(plan.Uses.Length!=0 || plan.Cost is not ("{0}" or ""))
            Trace(Who(plan.Human)+" · Paiement · "+plan.Explanation,"601.2h · 605.3b",plan.Explanation,payer:plan.Human);
        foreach(var id in direct)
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
        produced+=AdditionalMana(c);
        You.Change(c.Id,tap:true);PayConsequences(You,use);
        if(Can(c,Op.Petal)) Leave(You,c,sacrifice:true);
        humanPool+=produced;botPassed=false;
        Trace(c.Copy.Name+" · +"+produced,"605.3b · 106.4",oracle:Rules(c)?.Text??Abilities(c).First().Clause);
        Check();if(Step!=DuelStep.Result) PendingTriggers();
        return "";
    }
    public string Colors(PlayCard c)=>Mana(You,c);
}
