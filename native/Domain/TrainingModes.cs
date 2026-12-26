using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    static IEnumerable<Instruction> Variants(Instruction effect)=>effect.Plan is {Modal:true} p?
        p.Modes.Select(mode=>effect with {Plan=mode}):[effect];
    public Instruction[] SpellModes(PlayCard c)=>SpellEffect(c).Plan is {Modal:true}?Variants(SpellEffect(c)).ToArray():[];
    bool LegalMode(bool human,Instruction mode)=>mode.Plan!.Target==Aim.None || ProgramTargets(human,mode.Plan).Length!=0;
    public StackItem? AwaitingMode=>stack.FirstOrDefault(i=>!i.Spell && i.Human && i.Effect.Plan is {Modal:true});
    public Instruction[] TriggerModes=>AwaitingMode is {} pending?Variants(pending.Effect).Where(m=>LegalMode(true,m)).ToArray():[];
    public string SelectProgramMode(Instruction mode)
    {
        if(Choice!=Decision.ProgramMode || AwaitingMode is not {} item || !TriggerModes.Contains(mode)) return Refuse("Cannot","603.3c");
        Remember("le mode de "+item.Source.Copy.Name);
        stack[stack.IndexOf(item)]=BindMode(item,mode);
        Choice=Decision.None;Pump();return "";
    }
    StackItem BindMode(StackItem item,Instruction mode)
    {
        Trace(item.Source.Copy.Name+" · "+mode.Plan!.Summary(item.Amount),"603.3c",oracle:mode.Clause);
        return item with {Effect=mode};
    }
    public IEnumerable<TargetOption> ProliferateOptions()
    {
        foreach(var t in new[]{You,Bot})
        {
            string side=Who(t==You);
            if(t.Poison>0 || t.Energy>0) yield return new(t==You?Self:Rival,$"{side} · Poison {t.Poison} · Energy {t.Energy}");
            foreach(var c in t.In(Field).Where(c=>c.Counters>0 || c.MinusCounters>0 || c.Loyalty>0))
                yield return new(c.Id,$"{side} · {c.Copy.Name} · {c.Counters} × +1/+1 · {c.MinusCounters} × -1/-1 · Loyalty {c.Loyalty}");
        }
    }
    public string Proliferate(params Guid[] selection)
    {
        if(Choice!=Decision.Proliferate || selection.Distinct().Count()!=selection.Length ||
            selection.Except(ProliferateOptions().Select(o=>o.Id)).Any()) return Refuse("Cannot","701.34");
        Remember("Proliferate");
        ApplyProliferate(You,selection);
        ContinueProgram();Pump();return "";
    }
    void ApplyProliferate(PracticeTable actor,Guid[] selection)
    {
        foreach(var id in selection)
        {
            if(id==Self || id==Rival)
            {
                var t=Side(id==Self);
                t.Adjust(poison:t.Poison>0?1:0,energy:t.Energy>0?1:0);
            }
            else if(Find(id) is {} c)
            {
                if(c.Loyalty>0) Controller(c).Mark(id,p=>p with {Loyalty=p.Loyalty+1});
                if(c.MinusCounters>0) AddMinusCounters(actor,c,1);
                if(c.Counters>0) AddCounters(c,1);
            }
        }
        Trace("Proliferate · "+selection.Length+" choix","701.34");
    }
}
