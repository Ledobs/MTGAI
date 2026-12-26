using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    void AddCounters(PlayCard card,int count)
    {
        var side=Controller(card);
        count=ReplaceAmount(side,EffectKind.MultiplyCounters,count,card);
        if(count==0) return;
        side.Change(card.Id,counters:count);
    }
    // One pass per event. For each supported event all operations commute (+ only, or × only).
    int ReplaceAmount(PracticeTable side,EffectKind kind,int amount,PlayCard? recipient=null)
    {
        if(amount<=0) return amount;
        // Bound the materialized batch before allocating tokens or overflowing a counter.
        long limit=kind==EffectKind.MultiplyTokens?512:recipient==null?(long)int.MaxValue-side.Life:(long)int.MaxValue-recipient.Counters;
        foreach(var source in Observers())
            foreach(var a in Abilities(source))
                if(a.Plan is {Event:Signal.Static,Zone:Field} p && (p.Whose==Relation.Either || Controller(source)==side) &&
                    Satisfies(Controller(source),source,p))
                    foreach(var e in p.Steps.Where(e=>e.Kind==kind))
                    {
                        if(recipient!=null && !Creature(recipient) && e.Keyword!="permanent") continue;
                        long next=kind==EffectKind.ExtraLife?(long)amount+e.Amount:(long)amount*e.Amount;
                        if(next>limit || next>int.MaxValue) return ManualAmount(kind);
                        Trace(source.Copy.Name+" · replacement effect · "+amount+" → "+next+
                            (kind==EffectKind.ExtraLife?" PV":kind==EffectKind.MultiplyTokens?" tokens":" counters"),"614.5",oracle:a.Clause);
                        amount=(int)next;
                    }
        return amount>limit?ManualAmount(kind):amount;
    }
    int ManualAmount(EffectKind kind)
    {
        Problem=kind==EffectKind.MultiplyTokens?"Plus de 512 tokens en un événement. Création et suite à traiter manuellement.":
            "Quantité hors limite. Événement à traiter manuellement.";
        Choice=Assisted?Decision.Review:Decision.Assistance;
        Trace(Problem);
        return 0;
    }
}
