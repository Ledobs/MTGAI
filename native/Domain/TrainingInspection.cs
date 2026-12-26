using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    // Only expose the resolving player's legal window, never the opponent's library.
    public EffectKind? Inspection=>Choice==Decision.Inspect && resume is {} r
        ?CurrentProgram.Effect.Plan!.Steps[r.Next-1].Kind:null;
    public PlayCard[] Inspected=>Inspection!=null?You.In(Library).Take(resume!.Count).ToArray():[];

    public string Arrange(Guid[] top,Guid[] aside)
    {
        if(Inspection is not {} kind || kind==EffectKind.Reorder && aside.Length!=0 || !top.Concat(aside).Order().SequenceEqual(Inspected.Select(c=>c.Id).Order()))
            return Refuse("Cannot","701.22 · 701.25","Classe chaque carte exactement une fois.");
        Remember("l’ordre de "+kind);
        Arrange(You,kind,top,aside);
        ContinueProgram();
        Pump();
        return "";
    }

    void BotInspect(PracticeTable owner,EffectKind kind,PlayCard[] cards)
    {
        // This is the only input from the Library. Prefer early land drops and playable spells.
        int lands=owner.In(Field).Count(IsLand)+owner.In(Hand).Count(IsLand);
        double Value(PlayCard card)=>IsLand(card)?lands<3?100:lands>5?-2:1:
            Program(card.Copy.Name)?.Has(Op.Unknown)==true?-1:Threat(card)+3;
        var ranked=cards.OrderByDescending(Value).ToArray();
        if(kind==EffectKind.Reorder){Arrange(owner,kind,ranked.Select(c=>c.Id).ToArray(),[]);return;}
        Arrange(owner,kind,ranked.Where(c=>Value(c)>=0).Select(c=>c.Id).ToArray(),
            ranked.Where(c=>Value(c)<0).Select(c=>c.Id).ToArray());
    }

    void Arrange(PracticeTable owner,EffectKind kind,Guid[] top,Guid[] aside)
    {
        bool scry=kind==EffectKind.Scry;
        foreach(var id in aside)
            if(scry) owner.Move(id,Library,bottom:true);
            else ToGrave(owner,owner.Find(id)!);
        foreach(var id in top.Reverse()) owner.Move(id,Library);
        if(kind==EffectKind.Reorder)
        {
            Trace($"{Who(owner==You)} · Top {top.Length} · ordre privé","608.2");return;
        }
        Trace($"{Who(owner==You)} · {kind} {top.Length+aside.Length} · Top {top.Length} · "+
            (scry?"Bottom ":"Graveyard ")+aside.Length,scry?"701.22":"701.25");
        // The event happens even when a nonzero instruction finds an empty Library.
        Emit(scry?Signal.Scry:Signal.Surveil,owner);
    }
}
