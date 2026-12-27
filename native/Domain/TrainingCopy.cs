using static DeckLab.Domain.PlayZone;
namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    // CR 707.2, 707.5, 707.9. The choice is made during entry, without targeting.
    public PlayCard[] GraveModels=>You.In(Graveyard).Concat(Bot.In(Graveyard)).Where(Creature).ToArray();
    public bool CanCopyModel(PlayCard c)=>Program(c.Copy.Name) is {} p && !p.Has(Op.Unknown) && !p.Has(Op.CopyGrave);

    bool ResolveGraveCopy(StackItem item)
    {
        if(item.Effect.Code==Op.ExileModel && item.EventCard is {} model)
        {
            stack.RemoveAt(stack.Count-1);
            var owner=Controller(model);
            bool present=SameObject(owner,model);
            if(present) ToGrave(owner,model,true);
            Trace(model.Copy.Name+(present?" · Graveyard → Exile":" · objet absent du Graveyard"),"603.12 · 400.7",oracle:item.Effect.Clause);
            return true;
        }
        if(!item.Spell || !Can(item.Source,Op.CopyGrave)) return false;
        var options=GraveModels;
        if(item.Human && options.Length>0) Choice=Decision.CopyGrave;
        else EnterCopy(item,options.Where(CanCopyModel).MaxBy(Threat));
        return true;
    }
    public string ChooseGraveCopy(Guid? id)
    {
        var model=GraveModels.FirstOrDefault(p=>p.Id==id);
        if(Choice!=Decision.CopyGrave || id!=null && (model==null || !CanCopyModel(model)))
            return Refuse("Cannot","707.2");
        Remember("la copie à l’entrée");
        Choice=Decision.None;
        resolving=true;
        try { EnterCopy(stack[^1],model); }
        finally { resolving=false; }
        Pump();
        return "";
    }
    void EnterCopy(StackItem item,PlayCard? model)
    {
        stack.RemoveAt(stack.Count-1);
        var t=Side(item.Human);
        var source=item.Source;
        string name=source.Copy.Name;
        var entering=source;
        if(model!=null)
        {
            var face=Rules(model)!;
            string[] types=face.Type.Split(" — ",2);
            string subtypes=string.Join(" ",(types.Length==2?types[1].Split(' '):Array.Empty<string>())
                .Concat(["Spider","Human","Hero"]).Distinct());
            entering=source with {CopiedFrom=model.Copy.Name,SpellFace=face with {
                Name=name,Type=types[0]+" — "+subtypes,Power=4,Toughness=4}};
        }
        t.Move(source.Id,Field,item.X,item.Y,tapped:EntersTapped(t,entering));
        t.Mark(source.Id,c=>c with {CopiedFrom=entering.CopiedFrom,SpellFace=entering.SpellFace});
        var permanent=t.Find(source.Id)!;
        Trace("Résolution · "+name+(model==null?" · sans copie":" · copie de "+model.Copy.Name+" · 4/4"),"707.2 · 707.5 · 707.9",oracle:item.Effect.Clause);
        Entered(t,permanent);
        // Reflexive trigger. The graveyard card is still present until this resolves.
        if(model!=null) Push(new(item.Human,permanent,new(Op.ExileModel,"When you do, exile that card."),EventCard:model));
    }
}
