using static DeckLab.Domain.PlayZone;
namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    void CastTriggers(PracticeTable owner,StackItem spell)
    {
        int count=spell.Human?++humanSpells:++botSpells;
        Emit(Signal.Cast,owner,spell.Source,count);
        if(count!=2) return;
        foreach(var permanent in owner.In(Field))
            foreach(var effect in Abilities(permanent).Where(i=>i.Code==Op.Flurry))
                Push(new StackItem(spell.Human,permanent,effect){Original=spell});
    }
    // Take the spell's choices at cast time. A countered original is still copied from
    // its last known information. A spell or a card in a graveyard isn't a permanent.
    bool ResolveFlurry(StackItem trigger)
    {
        if(trigger.Effect.Code!=Op.Flurry || trigger.Original is not {} spell) return false;
        if(spell.Group.Length==0 && (spell.Target==null || spell.Effect.Code is Op.Counter or Op.CounterAbility or Op.PullExiled ||
            spell.Effect.Plan?.Target==Aim.YourGrave))
        {
            stack.Remove(trigger);
            Trace(trigger.Source.Copy.Name+" · deuxième sort qui ne cible ni permanent ni joueur · Draw 1","603.2 · 121.1",oracle:trigger.Effect.Clause);
            DrawOne(Side(trigger.Human));
        }
        else if(trigger.Human && RetargetOptions(spell).Length!=0) Choice=Decision.CopyTarget;
        else CopySpell(trigger,spell);
        return true;
    }
    TargetOption[] RetargetOptions(StackItem spell)=>spell.Group.Length==0?Targets(spell.Source,spell.Effect,spell.Human):
        GroupTargets(Side(spell.Human),spell.Source).Select(p=>new TargetOption(p.Id,p.Copy.Name)).ToArray();
    public TargetOption[] CopyTargets=>Choice==Decision.CopyTarget?RetargetOptions(stack[^1].Original!):[];
    public int CopyTargetCount=>Choice==Decision.CopyTarget?Math.Max(1,stack[^1].Original!.Group.Length):0;
    public string RetargetCopy(params Guid[] targets)
    {
        if(Choice!=Decision.CopyTarget || targets.Length!=0 && (targets.Length!=CopyTargetCount ||
            targets.Distinct().Count()!=targets.Length || targets.Except(CopyTargets.Select(t=>t.Id)).Any()))
            return Refuse("Cannot","115.7 · 707.10");
        Remember("les cibles de la copie");
        var trigger=stack[^1];
        var spell=trigger.Original!;
        if(targets.Length>0) spell=spell.Group.Length==0
            ?spell with {Target=targets[0],TargetInstance=Find(targets[0])?.Instance}
            :spell with {Group=[..targets.Select(id=>Find(id)!)]};
        Choice=Decision.None;
        CopySpell(trigger,spell);
        Pump();return "";
    }
    void CopySpell(StackItem trigger,StackItem spell)
    {
        stack.Remove(trigger);
        var owner=Side(trigger.Human);
        var c=spell.Source;
        var source=c with {Copy=c.Copy with {Id=Guid.NewGuid()},Zone=PlayZone.Stack,Commander=false};
        var copy=spell with {Key=Guid.NewGuid(),Source=source,IsCopy=true};
        stack.Add(copy);
        Trace(trigger.Source.Copy.Name+" · copie de "+c.Copy.Name+" → Stack","707.10 · 707.10c",
            "Même mode et même valeur de X. La copie n’est pas lancée.",trigger.Effect.Clause,action:copy);
        BecameTarget(owner,copy.Target);
        foreach(var p in copy.Group) BecameTarget(owner,p.Id);
        Emit(Signal.Cast,owner,source,copied:true);
    }
}
