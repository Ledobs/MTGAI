using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    // The source stays on the stack until the player has finished searching. No priority in between.
    public SearchSpec? PendingSearch=>Choice==Decision.Search?stack[^1].Effect.Plan!.Steps[0].Search:null;
    public bool SearchingRival=>Choice==Decision.Search && !stack[^1].Human;
    public bool SearchExiles=>Choice==Decision.Search && Replacement(stack[^1])!=null;
    public PlayCard[] SearchOptions=>PendingSearch is {} spec?EligibleCards(stack[^1],spec):[];
    PlayCard[] EligibleCards(StackItem item,SearchSpec spec)=>Side(item.Human).In(Library)
        .Where(c=>spec.Accepts(Rules(c))).OrderBy(c=>c.Copy.Name,StringComparer.OrdinalIgnoreCase).ToArray();
    PlayCard? Replacement(StackItem item)=>Side(!item.Human).In(Field).FirstOrDefault(p=>HasEffect(p,EffectKind.ExileFound));
    void BeginSearch(StackItem item,SearchSpec spec)
    {
        var control=Side(!item.Human).In(Field).FirstOrDefault(p=>HasEffect(p,EffectKind.ControlSearch));
        bool human=control==null?item.Human:!item.Human;
        if(control!=null) Trace(control.Copy.Name+" · "+Who(human)+" choisit dans la Library de "+Who(item.Human),"722",oracle:Rules(control)!.Text);
        exposure++;
        if(human){Choice=Decision.Search;return;}
        var cards=EligibleCards(item,spec);
        // A search is the only point at which the agent may inspect these candidates.
        var pick=cards.MaxBy(c=>(Program(c.Copy.Name)?.Has(Op.Unknown)==false?6:0)+
            (IsLand(c) && Bot.In(Field).Count(IsLand)<3?7:0)+Threat(c));
        FinishSearch(item,spec,pick);
    }
    public string ChooseSearch(Guid? id)
    {
        if(PendingSearch is not {} spec) return Refuse("Cannot","701");
        var options=SearchOptions;
        var card=options.FirstOrDefault(p=>p.Id==id);
        if(id!=null?card==null:!spec.Restricted && options.Length>0) return Refuse("Cannot","701","Choisis une carte admissible.");
        Remember("le choix dans la Library");
        Choice=Decision.None;
        FinishSearch(stack[^1],spec,card);
        Pump();return "";
    }
    void FinishSearch(StackItem item,SearchSpec spec,PlayCard? selected)
    {
        var t=Side(item.Human);
        var replacement=Replacement(item);
        stack.RemoveAt(stack.Count-1);
        Trace("Résolution · "+item.Source.Copy.Name+" · "+spec.Label,"608.2",oracle:item.Effect.Clause);
        bool top=spec.Destination==Library && replacement==null;
        if(selected==null) Trace("Search · aucune carte trouvée","701");
        else if(replacement!=null)
        {
            t.Move(selected.Id,Exile);
            t.Mark(selected.Id,c=>c with {PlayByOpponent=true});
            Trace(replacement.Copy.Name+" · "+selected.Copy.Name+" → Exile · jouable par "+Who(!item.Human),"614",oracle:Rules(replacement)!.Text);
        }
        else
        {
            if(spec.Reveal) Trace("Reveal · "+selected.Copy.Name,"701");
            if(spec.Destination==Hand) t.Move(selected.Id,Hand);
            if(spec.Destination==Field)
            {
                var spot=OpenSpot(t);
                t.Move(selected.Id,Field,spot.X,spot.Y,tapped:spec.Tapped || Can(selected,Op.Tapped) || Can(selected,Op.Shock));
                Trace(selected.Copy.Name+" → Battlefield","608.2");
                Entered(t,t.Find(selected.Id)!);
                Review(selected);
            }
        }
        t.Shuffle();
        Trace(Who(item.Human)+" · Shuffle Library","701");
        if(selected!=null && top)
        {
            // Only the order changes. Keep the chosen card in the Library throughout.
            t.Move(selected.Id,Library);
            Trace((spec.Reveal?selected.Copy.Name:"Une carte")+" → Top of Library","608.2");
        }
        if(spec.LifeLoss>0) Lose(t,spec.LifeLoss);
        if(item.Spell) ToGrave(t,item.Source);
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
