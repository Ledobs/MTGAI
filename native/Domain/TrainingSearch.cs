using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    // The source stays on the stack until the player has finished searching. No priority in between.
    StackItem SearchItem=>stack.Last(i=>!i.Waiting);
    static bool HumanLibrary(StackItem item)=>item.Human!=item.Effect.Plan!.Steps[^1].Search!.ForOpponent;
    void SkipSearch(StackItem item)
    {
        stack.Remove(item);
        if(item.Spell) ToGrave(Side(item.Human),item.Source);
        Trace(Who(HumanLibrary(item))+" · Search décliné","608.2");
    }
    public string AcceptSearch(bool yes)
    {
        if(Choice!=Decision.SearchOffer) return Refuse("Cannot","608.2");
        Remember("la recherche facultative");
        Choice=Decision.None;
        if(yes) BeginSearch(SearchItem,SearchItem.Effect.Plan!.Steps[^1].Search!);
        else SkipSearch(SearchItem);
        Pump();return "";
    }
    public SearchSpec? PendingSearch=>Choice==Decision.Search?SearchItem.Effect.Plan!.Steps[^1].Search:null;
    public bool SearchingRival=>Choice==Decision.Search && !HumanLibrary(SearchItem);
    public bool SearchExiles=>Choice==Decision.Search && Replacement(SearchItem)!=null;
    public PlayCard[] SearchOptions=>PendingSearch is {} spec?EligibleCards(SearchItem,spec):[];
    PlayCard[] EligibleCards(StackItem item,SearchSpec spec)=>Side(HumanLibrary(item)).In(Library)
        .Where(c=>spec.Accepts(Rules(c))).OrderBy(c=>c.Copy.Name,StringComparer.OrdinalIgnoreCase).ToArray();
    PlayCard? Replacement(StackItem item)=>Side(!HumanLibrary(item)).In(Field).FirstOrDefault(p=>HasEffect(p,EffectKind.ExileFound));
    void BeginSearch(StackItem item,SearchSpec spec)
    {
        var control=Side(!HumanLibrary(item)).In(Field).FirstOrDefault(p=>HasEffect(p,EffectKind.ControlSearch));
        bool human=control==null?HumanLibrary(item):!HumanLibrary(item);
        if(control!=null) Trace(control.Copy.Name+" · "+Who(human)+" choisit dans la Library de "+Who(HumanLibrary(item)),"722",oracle:Rules(control)!.Text);
        exposure++;
        if(human){Choice=Decision.Search;return;}
        var cards=EligibleCards(item,spec);
        // A search is the only point at which the agent may inspect these candidates.
        var pick=cards.MaxBy(c=>(Program(c.Copy.Name)?.Has(Op.Unknown)==false?6:0)+
            (IsLand(c) && Bot.In(Field).Count(IsLand)<3?7:0)+Threat(c));
        FinishSearch(item,spec,pick);
    }
    public string ChooseSearch(Guid? id,bool graveyard=false)
    {
        if(PendingSearch is not {} spec) return Refuse("Cannot","701");
        if(graveyard && (!spec.HandOrGrave || id==null || SearchExiles)) return Refuse("Cannot","608.2");
        var options=SearchOptions;
        var card=options.FirstOrDefault(p=>p.Id==id);
        if(id!=null?card==null:!spec.Restricted && options.Length>0) return Refuse("Cannot","701","Choisis une carte admissible.");
        Remember("le choix dans la Library");
        Choice=Decision.None;
        FinishSearch(SearchItem,graveyard?spec with {Destination=Graveyard,HandOrGrave=false}:spec,card);
        Pump();return "";
    }
    void FinishSearch(StackItem item,SearchSpec spec,PlayCard? selected)
    {
        var t=Side(HumanLibrary(item));
        var replacement=Replacement(item);
        stack.Remove(item);
        Trace("Résolution · "+item.Source.Copy.Name+" · "+spec.Label,"608.2",oracle:item.Effect.Clause);
        bool top=spec.Destination==Library && replacement==null;
        if(selected==null) Trace("Search · aucune carte trouvée","701");
        else if(replacement!=null)
        {
            t.Move(selected.Id,Exile);
            t.Mark(selected.Id,c=>c with {PlayByOpponent=true});
            Trace(replacement.Copy.Name+" · "+selected.Copy.Name+" → Exile · jouable par "+Who(!HumanLibrary(item)),"614",oracle:Rules(replacement)!.Text);
        }
        else
        {
            if(spec.Reveal) Trace("Reveal · "+selected.Copy.Name,"701");
            if(spec.Destination is Hand or Graveyard) t.Move(selected.Id,spec.Destination);
            if(spec.Destination==Field)
            {
                var spot=OpenSpot(t);
                t.Move(selected.Id,Field,spot.X,spot.Y,tapped:spec.Tapped || EntersTapped(t,selected));
                Trace(selected.Copy.Name+" → Battlefield","608.2");
                Entered(t,t.Find(selected.Id)!);
                Review(selected);
            }
        }
        t.Shuffle();
        Trace(Who(HumanLibrary(item))+" · Shuffle Library","701");
        if(selected!=null && top)
        {
            // Only the order changes. Keep the chosen card in the Library throughout.
            t.Move(selected.Id,Library);
            Trace((spec.Reveal?selected.Copy.Name:"Une carte")+" → Top of Library","608.2");
        }
        if(spec.LifeLoss>0) Lose(t,spec.LifeLoss);
        if(item.Spell) ToGrave(Side(item.Human),item.Source);
        Deaths();
    }
    bool Borrowed(PracticeTable player,PlayCard c)=>c.Zone==Exile && c.PlayByOpponent && Side(player!=You).Find(c.Id)!=null;
    PlayCard? PlayableBy(PracticeTable player,Guid id)=>player.Find(id)??
        (Side(player!=You).Find(id) is {} c && Borrowed(player,c)?c:null);
    public PlayCard[] Sacrifices(PracticeTable player,PlayCard spell)
    {
        var requirements=Abilities(spell).FirstOrDefault(a=>a.Code==Op.Tribute)?.Sacrifice;
        return requirements==null?[]:player.In(Field).Where(c=>Matches(requirements,c,spell)).ToArray();
    }
}
