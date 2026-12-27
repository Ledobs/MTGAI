using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    int GoalValue(PracticeTable side,Effect e)=>e.Scale==Measure.Devotion?Devotion(side,e.Keyword[0]):e.Amount;

    // Compare against the original deck list, never ask the library which names remain.
    string? AbsentName(PracticeTable side)
    {
        var known=(side==You?player:opponent).Lines.SelectMany(l=>l.Name.Split(" // "))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return index.Values.FirstOrDefault(c=>!c.Name.Contains(" // ") && !known.Contains(c.Name)
            && c.Legalities.Values.Contains("legal"))?.Name;
    }
    void ExileTop(PracticeTable side,int count)
    {
        var cards=side.In(Library).Take(count<0?int.MaxValue:count).ToArray();
        if(cards.Length==0) return;
        exposure++;
        foreach(var card in cards) side.Move(card.Id,Exile);
        Trace($"{Who(side==You)} · {cards.Length} carte(s) exilée(s)","406");
    }
    int ResolveName(PracticeTable side,StackItem item,int next,string name)
    {
        var steps=item.Effect.Plan!.Steps;
        Trace(Who(item.Human)+" · nom choisi · "+name,"201.4");
        while(steps[next].Kind==EffectKind.ExileTop) ExileTop(side,steps[next++].Amount);
        var e=steps[next];
        if(e.Kind!=EffectKind.RevealUntil) throw new InvalidOperationException("Unbound reveal");
        List<string> seen=[];
        foreach(var card in side.In(Library).ToArray())
        {
            seen.Add(card.Copy.Name);
            bool hit=card.Copy.Name.Split(" // ").Contains(name,StringComparer.OrdinalIgnoreCase);
            side.Move(card.Id,hit?e.Hit:e.Rest);
            if(hit) break;
        }
        if(seen.Count>0) exposure++;
        Trace($"{Who(item.Human)} · {seen.Count} carte(s) révélée(s)","701",string.Join(" · ",seen));
        return next;
    }
    public string ChooseName(string name)
    {
        if(Choice!=Decision.NameCard || resume==null || string.IsNullOrWhiteSpace(name)) return Refuse("Cannot","201.4");
        var valid=index.Values.SelectMany(c=>c.Name.Split(" // ")).FirstOrDefault(s=>s.Equals(name.Trim(),StringComparison.OrdinalIgnoreCase));
        if(valid==null) return Refuse("Cannot","201.4","Nom de carte Oracle introuvable.");
        Remember("le nom choisi");
        int last=ResolveName(You,CurrentProgram,resume.Next,valid);
        resume=resume with {Next=last+1};
        ContinueProgram();Pump();return "";
    }
    public PlayCard[] LookedAt=>Choice==Decision.SelectTop?You.In(Library).Take(resume!.Count).ToArray():[];
    public string KeepTop(Guid? id)
    {
        if(Choice!=Decision.SelectTop || id!=null && LookedAt.All(c=>c.Id!=id)) return Refuse("Cannot","608.2");
        Remember("le dessus de la bibliothèque");
        You.RandomBottom(LookedAt.Where(c=>c.Id!=id).ToArray(),LookedAt.FirstOrDefault(c=>c.Id==id));
        ContinueProgram();Pump();return "";
    }
}
