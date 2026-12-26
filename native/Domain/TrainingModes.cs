using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    public TargetOption[] BloomTargets(Op mode)
    {
        if(mode is not (Op.CankerArtifact or Op.CankerEnchant)) return [];
        var type=mode==Op.CankerArtifact?"Artifact":"Enchantment";
        return Observers().Where(p=>p.EnchantmentOnly?type=="Enchantment":Rules(p)?.Type.Split(" // ")[0].Contains(type)==true)
            .Select(p=>new TargetOption(p.Id,Who(Controller(p)==You)+" · "+p.Copy.Name)).ToArray();
    }
    public string Bloom(Guid id,Op mode,Guid? target=null)=>Bloom(You,id,mode,target);
    string Bloom(PracticeTable owner,Guid id,Op mode,Guid? target)
    {
        if(!Priority || owner.Find(id) is not {Zone:Field} source || !Can(source,Op.Proliferate) ||
            mode is not (Op.Proliferate or Op.CankerArtifact or Op.CankerEnchant) ||
            (mode==Op.Proliferate?target!=null:!BloomTargets(mode).Any(p=>p.Id==target)))
            return Refuse("Cannot","602.2 · 601.2c");
        if(Payment(owner,source,ability:true,activation:"{1}") is not {} cost) return Refuse("NeedMana","601.2h");
        if(owner==You) Remember("l’activation de "+source.Copy.Name,id);else exposure++;
        var item=new StackItem(owner==You,source,Abilities(source).First(a=>a.Code==mode),target,
            TargetInstance:target is Guid key?Find(key)?.Instance:null);
        Spend(owner,cost);
        stack.Add(item);botPassed=false;
        Trace(source.Copy.Name+" · "+EffectLabel(item)+" → Stack","602.2",cost.Explanation,item.Effect.Clause);
        Leave(owner,source,sacrifice:true);
        BecameTarget(owner,target);
        if(owner==You) PendingTriggers();
        return "";
    }
    public IEnumerable<TargetOption> ProliferateOptions()
    {
        foreach(var t in new[]{You,Bot})
        {
            string side=Who(t==You);
            if(t.Poison>0 || t.Energy>0) yield return new(t==You?Self:Rival,$"{side} · Poison {t.Poison} · Energy {t.Energy}");
            foreach(var c in t.In(Field).Where(c=>c.Counters>0))
                yield return new(c.Id,$"{side} · {c.Copy.Name} · {c.Counters} × +1/+1");
        }
    }
    public string Proliferate(params Guid[] selection)
    {
        if(Choice!=Decision.Proliferate || selection.Distinct().Count()!=selection.Length ||
            selection.Except(ProliferateOptions().Select(o=>o.Id)).Any()) return Refuse("Cannot","701.34");
        Remember("Proliferate");
        foreach(var id in selection)
        {
            if(id==Self || id==Rival)
            {
                var t=Side(id==Self);
                t.Adjust(poison:t.Poison>0?1:0,energy:t.Energy>0?1:0);
            }
            else Controller(Find(id)!).Change(id,counters:1);
        }
        stack.RemoveAt(stack.Count-1);
        Trace("Proliferate · "+selection.Length+" choix","701.34");
        Choice=Decision.None;Pump();return "";
    }
}
