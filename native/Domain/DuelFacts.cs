using System.Collections.Immutable;
using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

// Only value data crosses the journal boundary. Never store PlayCard, a hidden zone, a deck or the RNG.
public sealed record PublicObject(Guid Id,int Instance,string Name,string OracleId,bool Human,PlayZone Zone,
    bool Tapped,string Effect,string Clause);
public sealed record DuelFacts(bool ActiveHuman,DuelStep Step,string Priority,string Choice,string Top,string Below,
    string Controller,string Payer,string Source,string OracleId,Guid? SourceId,int? Instance,
    string Targets,int Announced,int Legal,ImmutableArray<PublicObject> Public,string Edition);

public sealed partial class TrainingMatch
{
    bool resolving;
    DuelFacts Capture(StackItem? action=null,bool? payer=null)
    {
        var objects=ImmutableArray.CreateBuilder<PublicObject>();
        foreach(var t in new[]{You,Bot})
        foreach(var zone in new[]{Field,Graveyard,Exile,Command})
        foreach(var c in t.In(zone))
        {
            var card=Rules(c);
            var effect=zone is Graveyard or Exile?ZoneEffect(t,c):c.Granted;
            var clause=effect!="" || zone==Field && (card?.Text.Contains("draw step")==true ||
                card?.Text.Contains("instead")==true)?card?.FrontText??card?.Text??"":"";
            objects.Add(new(c.Id,c.Instance,c.Copy.Name,card?.OracleId??"",t==You,zone,c.Tapped,effect,clause));
        }
        string Label(StackItem s)=>Who(s.Human)+" · "+s.Source.Copy.Name;
        var top=stack.Where(s=>!s.Waiting).Reverse().Take(2).ToArray();
        var source=action?.Source;
        var rule=source==null?null:Rules(source);
        var targets=action?.Group??[];
        var legal=targets.Length;
        if(targets.Length>0)
        {
            var options=GroupTargets(Side(action!.Human),source!);
            legal=targets.Count(p=>options.Any(o=>o.Id==p.Id && o.Instance==p.Instance));
        }
        var target=action?.Target;
        string names=target is Guid id?id==Self?"Toi":id==Rival?"IA":
            (objects.FirstOrDefault(o=>o.Id==id)?.Name??"objet")+" #"+action!.TargetInstance:
            string.Join(", ",targets.Select(t=>t.Copy.Name+" #"+t.Instance));
        if(action?.Effect.Plan?.Players!=null)
            names=action.Players.Length==0?"aucune":string.Join(", ",action.Players.Select(p=>Who(p==Self)));
        return new(HumanTurn,Step,resolving || resume!=null || !Priority?"aucune":botPassed?"toi":"fenêtre ouverte",
            Choice.ToString(),top.Length>0?Label(top[0]):"vide",top.Length>1?Label(top[1]):"",
            action==null?"":Who(action.Human),payer is bool human?Who(human):"",
            source?.Copy.Name??"",rule?.OracleId??"",source?.Id,
            action?.Spell==true && source!=null && Find(source.Id) is {Zone:PlayZone.Stack} spell?spell.Instance:source?.Instance,names,
            targets.Length,legal,objects.ToImmutable(),RulesEdition);
    }
}
