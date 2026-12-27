using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace DeckLab.Domain;

internal static partial class OracleGrammar
{
    // Assemble typed frames after the ordinary event/cost/guard reader. Bind X
    // once, resolve anaphora only within their scope and reject leftover roles.
    static ImmutableArray<Effect>? GoalSteps(string body,Requirement? guard)
    {
        if(!body.Contains("library",StringComparison.OrdinalIgnoreCase) &&
            !body.Contains("win",StringComparison.OrdinalIgnoreCase)) return null;
        var text=body.ToLowerInvariant().TrimEnd('.');
        var clauses=Regex.Split(text,@"(?:[.,] +(?:then +)?| (?:and then|then|and) )");
        if(clauses.Length>16) return null;
        List<Effect> steps=[];
        string color="";
        int look=-1,reveal=-1;
        bool named=false,selected=false,bottom=false,hit=false,rest=false;
        Metric? comparison=null;
        int threshold=0;
        foreach(var clause in clauses)
        {
            if(clause.Length==0) return null;
            var words=SemanticNetwork.Read(clause,resource:true);
            var w=words?.Where(t=>t.Role!="_").Select(t=>t.Role).ToArray()??[];
            if(w.Contains("Other")) return null;
            int n=words?.FirstOrDefault(t=>t.Role=="Amount").Number??0;
            if(w.Contains("Amount") && n<=0) return null;
            if(w is ["Variable","Own","Devotion","Color"] && color=="")
            {
                color=words!.Single(t=>t.Role=="Color").Word switch {
                    "red"=>"R","blue"=>"U","black"=>"B","green"=>"G","white"=>"W",_=>""};
                if(color=="") return null;
                continue;
            }
            if(w is ["If","Variable" or "Amount",.., "Card","Own",var zone] && comparison==null)
            {
                var op=w[2..^3];
                if(op is [..,"Count"]) op=op[..^1];
                if(op is not (["GE","GE"] or ["Greater","Union","Equal"] or ["Equal","Union","Greater"])) return null;
                comparison=zone switch {"Library"=>Metric.Library,"Hand"=>Metric.Hand,_=>null};
                if(comparison==null) return null;
                threshold=n;continue;
            }
            if(w is ["Self","Win","Game"])
            {
                if(comparison==null && guard==null) return null;
                steps.Add(new Effect(EffectKind.Win,threshold){ComparedTo=comparison});
                comparison=null;continue;
            }
            if(comparison!=null) return null;
            if(w is ["Choose","Card"] or ["Choose","Card","Name"] or ["Choose","Name","Card"] && !named)
            {
                named=true;steps.Add(new(EffectKind.NameCard));continue;
            }
            if(w is ["Banish","All","Card","Own","Library"] or ["Banish","Own","Library"])
            {
                steps.Add(new(EffectKind.ExileTop,-1));continue;
            }
            if(w is ["Banish","Top","Amount","Card","Own","Library"])
            {
                steps.Add(new(EffectKind.ExileTop,n));continue;
            }
            if(w is ["Inspect","Top","Variable" or "Amount","Card","Own","Library"] && look<0)
            {
                look=steps.Count;steps.Add(new(EffectKind.SelectTop,n));continue;
            }
            if(look>=0 && look==steps.Count-1)
            {
                if(!selected && n==1 && w is ["Move","Max","Amount","Group","Top","Own","Library"]
                    or ["Move","Max","Max","Amount","Group","Card","Top","Own","Library"])
                { selected=true;continue; }
                if(selected && !bottom && w is ["Rest","Bottom","Own","Library","Random"] or
                    ["Rest","Card","Bottom","Own","Library","Random"])
                { bottom=true;continue; }
            }
            if(w is ["Reveal",var first,var second,"Own","Library","Until","Self","Reveal",..] && named && reveal<0 &&
                (first,second) is ("Card","Top") or ("Top","Card") &&
                w[8..] is ["Card","Chosen","Name"] or ["Chosen","Card"])
            {
                reveal=steps.Count;steps.Add(new(EffectKind.RevealUntil));continue;
            }
            if(reveal>=0 && reveal==steps.Count-1 && w is ["Move" or "Banish",..])
            {
                PlayZone? dest=w[0]=="Banish"?PlayZone.Exile:w is [..,"Own","Hand"]?PlayZone.Hand:
                    w is [..,"Own","Grave"]?PlayZone.Graveyard:null;
                if(dest==null) return null;
                var subject=w[0]=="Banish"?w[1..]:w[1..^2];
                if(!hit && subject is ["Ref","Card"] or ["Ref"])
                {hit=true;steps[reveal]=steps[reveal] with {Hit=dest.Value};}
                else if(!rest && subject is ["All","Rest","Card","Revealed"] or ["Rest"])
                {rest=true;steps[reveal]=steps[reveal] with {Rest=dest.Value};}
                else return null;
                continue;
            }
            // Existing typed effects can lead into the next resource check.
            var other=ReadSteps(char.ToUpperInvariant(clause[0])+clause[1..]+".","",0);
            if(other.Length!=1 || other[0].Target!=Aim.None || other[0].Scale!=Measure.Constant ||
                other[0].Kind is not (EffectKind.Mill or EffectKind.Draw or EffectKind.Gain or EffectKind.Lose)) return null;
            steps.Add(other[0]);
        }
        if(named!=hit || hit!=rest || (look>=0)!=selected || selected!=bottom || comparison!=null || steps.Count is 0 or >12 ||
            named && (steps[0].Kind!=EffectKind.NameCard || steps.Skip(1).Take(reveal-1).Any(x=>x.Kind!=EffectKind.ExileTop))) return null;
        bool bound=false;
        for(int i=0;i<steps.Count;i++)
        {
            var e=steps[i];
            if(e.Amount!=0 || e.Kind!=EffectKind.SelectTop && e.ComparedTo==null) continue;
            if(color=="") return null;
            steps[i]=e with {Scale=Measure.Devotion,Keyword=color};bound=true;
        }
        return bound==(color!="")?[..steps]:null;
    }
}
