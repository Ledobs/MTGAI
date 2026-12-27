using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    // The source stays on the stack until the player has finished searching. No priority in between.
    public PlayCard? KnownLibraryTop=>You.KnownTop;
    public bool SearchOnStack=>stack.Any(i=>!i.Waiting && i.Effect.Plan?.Steps.Any(s=>s.Search!=null)==true);
    public bool CanCorrectLibrary=>Assisted && Priority && !SearchOnStack;
    public string CorrectLibraryTop(Guid id)
    {
        if(!CanCorrectLibrary || You.Find(id) is not {Zone:Library} card) return Refuse("Cannot","117.2e");
        Remember("le dessus de la Library");
        exposure++;
        You.PutKnownTop(card);
        Trace("Correction assistée · une carte → Top of Library",detail:"Sans pioche, sans mélange et sans changement de zone.");
        return "";
    }
    StackItem SearchItem=>stack.Last(i=>!i.Waiting);
    static bool HumanLibrary(StackItem item)=>item.Human!=item.Effect.Plan!.Steps[^1].Search!.ForOpponent;
    void SkipSearch(StackItem item)
    {
        stack.Remove(item);
        if(item.Spell && !item.IsCopy) ToGrave(Side(item.Human),item.Source);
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
        if(human)
        {
            Choice=Decision.Search;
            Trace("Search Library · "+item.Source.Copy.Name+" · choix en attente","117.2e · 701.23a",
                spec.Restricted?"Tu peux ne rien trouver.":"Choisis une carte si la Library en contient.",item.Effect.Clause,action:item);
            return;
        }
        var cards=EligibleCards(item,spec);
        // A search is the only point at which the agent may inspect these candidates.
        var library=Side(HumanLibrary(item));
        bool own=library==Bot;
        var playable=cards.Where(c=>Program(c.Copy.Name)?.Has(Op.Unknown)==false).ToArray();
        // When searching our library prefer a usable card. With control of the
        // opposing search the priorities are reversed, unless we can play the hit.
        bool take=own || Replacement(item)!=null;
        double Score(PlayCard c)=>(IsLand(c) && Bot.In(Field).Count(IsLand)<3?7:0)+Threat(c);
        var pick=own?BestResource(Bot,cards):take?(playable.Length>0?playable:cards).MaxBy(Score):spec.Restricted?null:cards.MinBy(Score);
        FinishSearch(item,spec,pick);
    }
    public string ChooseSearch(Guid? id,bool graveyard=false)
    {
        if(PendingSearch is not {} spec) return Refuse("Cannot","701");
        if(graveyard && (!spec.HandOrGrave || id==null || SearchExiles)) return Refuse("Cannot","608.2");
        var options=SearchOptions;
        var card=options.FirstOrDefault(p=>p.Id==id);
        if(id!=null?card==null:!spec.Restricted && options.Length>0) return Refuse("Cannot",id!=null?"701.23a":"701.23d","Choisis une carte admissible.");
        Remember("le choix dans la Library");
        Choice=Decision.None;
        resolving=true;
        try { FinishSearch(SearchItem,graveyard?spec with {Destination=Graveyard,HandOrGrave=false}:spec,card); }
        finally { resolving=false; }
        Pump();return "";
    }
    void FinishSearch(StackItem item,SearchSpec spec,PlayCard? selected)
    {
        var t=Side(HumanLibrary(item));
        var replacement=Replacement(item);
        int before=t.Life;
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
        t.ShuffleExcept(top?selected:null,t==You && (spec.Reveal || !Bot.In(Field).Any(c=>HasEffect(c,EffectKind.ControlSearch))));
        if(spec.LifeLoss>0) Lose(t,spec.LifeLoss);
        stack.Remove(item);
        if(item.Spell && !item.IsCopy) ToGrave(Side(item.Human),item.Source);
        string result=selected==null?"Aucune carte trouvée · Shuffle":
            replacement!=null?"Exile à la place · Shuffle":
            top?"Shuffle · "+(spec.Reveal?selected.Copy.Name:"Une carte")+" → Top of Library":
            (spec.Reveal || spec.Destination is Field or Graveyard?selected.Copy.Name:"Une carte")+" → "+
                (spec.Destination==Field?"Battlefield":spec.Destination.ToString())+" · Shuffle";
        var rule=(spec.Restricted?"701.23b":"701.23d")+(spec.Reveal?"":" · 701.23e")+
            (top && selected!=null?" · 701.24b":" · 701.24a")+(replacement!=null?" · 614.1":"");
        Trace("Résolution · "+item.Source.Copy.Name+" · "+result+
            (spec.LifeLoss>0?$" · {Who(t==You)} {before} → {t.Life} PV":""),rule,
            (top && selected!=null?"La carte reste dans la Library. Elle sera piochée si le dessus ne change pas. ":"")+
            (spec.LifeLoss>0?$"Perte de {spec.LifeLoss} PV à la résolution.":""),
            item.Effect.Clause,action:item);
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
