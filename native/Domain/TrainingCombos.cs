using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    // Follow the program's event edges, not the text of a card. An edge is a
    // forecast, never a synthetic trigger or an instruction to end the game.
    static Signal? Output(Effect e)=>e.Kind switch {
        EffectKind.Gain=>Signal.Gain,EffectKind.Lose=>Signal.Loss,EffectKind.Create=>Signal.Enter,
        EffectKind.Draw=>Signal.Draw,EffectKind.Discard=>Signal.Discard,_=>null};
    IEnumerable<OraclePlan> PlansOf(PlayCard c)=>Abilities(c).Select(a=>a.Plan).OfType<OraclePlan>();
    static Effect? LibraryGoal(OraclePlan p)=>p.Steps.FirstOrDefault(e=>e is {Kind:EffectKind.Win,ComparedTo:Metric.Library});
    static bool Clears(OraclePlan p)=>p.Steps.Any(e=>e is {Kind:EffectKind.ExileTop,Amount:<0} or {Kind:EffectKind.RevealUntil,Rest:Exile});
    static bool Connects(OraclePlan from,OraclePlan to)
    {
        if(to.Filter is {Subject:Subject.Source} or {EventIndex:>0} || to.Zone!=Field) return false;
        foreach(var e in from.Steps)
        {
            if(Output(e)!=to.Event || e.ActivePlayer || e.Target!=Aim.None ||
               to.Whose!=Relation.Either && (to.Whose==Relation.Opponent)!=e.Opposing) continue;
            if(e.Token is {} t && (to.Filter.Token==false || to.Filter.Color!="" || to.Filter.Subtype!="" ||
                to.Filter.Type is not ("" or "permanent" or "token") && !t.CardType.Contains(to.Filter.Type,StringComparison.OrdinalIgnoreCase))) continue;
            return true;
        }
        return false;
    }

    // Bounded path search with branch-local cycle detection. Conditions on
    // battlefield listeners must hold now. A once-per-turn edge cannot loop.
    double[] Links(PracticeTable side,PlayCard card)
    {
        var x=new double[DuelPolicy.Features.Length];
        var roots=PlansOf(card).ToArray();
        if(roots.Length==0 && !hasGoals) return x;
        if(hasGoals) GoalProgress(side,card,roots,x);
        if(roots.Length==0) return x;
        var board=side.In(Field).SelectMany(c=>PlansOf(c).Where(p=>p.Zone==Field && Satisfies(side,c,p))).ToArray();
        var held=side.In(Hand).Concat(side.In(Command)).Where(c=>c.Id!=card.Id && Program(c.Copy.Name)?.Has(Op.Unknown)==false)
            .SelectMany(PlansOf).ToArray();
        var path=new List<OraclePlan>();
        int budget=96;
        void Visit(OraclePlan p)
        {
            if(--budget<0 || path.Count>5) return;
            int at=path.FindIndex(q=>ReferenceEquals(p,q));
            if(at>=0)
            {
                var loop=path.Skip(at).ToArray();
                if(loop.All(q=>!q.Once && !q.Optional && q.Condition==null && q.Filter.EventIndex==0) &&
                    loop.Any(q=>q.Steps.Any(e=>e.Kind==EffectKind.Lose && e.Opposing))) x[21]=1;
                return;
            }
            path.Add(p);
            x[19]=Math.Max(x[19],path.Count-1);
            if(path.Count>1 && path[0].Event is Signal.Spell or Signal.Enter && p.Steps.Any(e=>e.Kind is EffectKind.Gain or EffectKind.Draw or EffectKind.Lose))
                x[28]=1;
            if(path.Count>1 && p.Steps.Any(e=>e.Kind==EffectKind.Win || e.Kind==EffectKind.Lose && e.Opposing)) x[20]=1;
            foreach(var q in board.Concat(roots))
                if(Connects(p,q)) Visit(q);
            path.RemoveAt(path.Count-1);
        }
        foreach(var p in roots)
        {
            Visit(p);
            foreach(var q in held)
            {
                if(Connects(p,q) || Connects(q,p)) x[22]=Math.Min(3,x[22]+1);
                if(Clears(p) && LibraryGoal(q)!=null || LibraryGoal(p)!=null && Clears(q)) x[23]=1;
            }
            if(p.Steps.Any(e=>e.Kind==EffectKind.Win) && p.Condition is {} goal && Satisfies(side,card,goal)) x[24]=1;
            if(board.Any(q=>Connects(q,p))) x[25]=1;
            if(board.Any(q=>Connects(q,p) && Connects(p,q) && !q.Once && !p.Once && !p.Optional && !q.Optional) && x[21]>0) x[29]=1;
            if(p.Event is Signal.Draw or Signal.Enter or Signal.Gain or Signal.Loss or Signal.Cast && !p.Once &&
               p.Steps.Any(e=>e.Kind==EffectKind.Lose && e.Opposing || e.Kind==EffectKind.Draw && !e.Opposing))
                x[30]=1;
        }
        return x;
    }

    readonly bool hasGoals;
    // Estimate progress only from what this seat knows. A resource threshold
    // can be enabled by the play itself, by a listener or by an effect chain.
    void GoalProgress(PracticeTable side,PlayCard card,OraclePlan[] plans,double[] features)
    {
        var field=side.In(Field);
        var owned=field.Concat(side.In(Hand)).Concat(side.In(Command)).Where(c=>c.Id!=card.Id);
        var wins=owned.SelectMany(c=>PlansOf(c).Where(p=>p.Condition!=null &&
            p.Steps.Any(e=>e.Kind==EffectKind.Win)).Select(p=>(source:c,goal:p.Condition!)));
        foreach(var (source,goal) in wins)
        {
            if(goal.Opposing || goal.Absent || goal.Alternative!=null || Satisfies(side,source,goal)) continue;
            int delta=0,current=0;
            if(goal.Metric==Metric.Permanents)
            {
                current=field.Count(c=>Matches(goal.Filter,c,source));
                if(Rules(card)?.Spell==false && Matches(goal.Filter,card,source)) delta++;
            }
            else if(goal.Metric==Metric.Life) current=side.Life;
            else if(goal.Metric==Metric.Hand){current=side.Hand.Count;if(card.Zone==Hand) delta--;}
            else continue;
            var work=new Queue<OraclePlan>(plans.Where(p=>p.Event==Signal.Spell ||
                p.Event==Signal.Enter && Matches(p.Filter,card,card) && p.Whose!=Relation.Opponent));
            var watchers=field.SelectMany(c=>PlansOf(c).Where(p=>p.Zone==Field && Satisfies(side,c,p))).ToArray();
            var seen=new HashSet<OraclePlan>();
            while(work.TryDequeue(out var plan) && seen.Count<12)
            {
                if(!seen.Add(plan)) continue;
                foreach(var e in plan.Steps.Where(e=>!e.Opposing && !e.ActivePlayer && e.Target==Aim.None && e.Scale==Measure.Constant))
                    delta+=(goal.Metric,e.Kind) switch {
                        (Metric.Life,EffectKind.Gain) or (Metric.Hand,EffectKind.Draw)=>e.Amount,
                        (Metric.Life,EffectKind.Lose) or (Metric.Hand,EffectKind.Discard)=>-e.Amount,
                        (Metric.Permanents,EffectKind.Create) when goal.Filter.Token!=false && goal.Filter.Subtype=="" &&
                            goal.Filter.Color=="" && (goal.Filter.Type is "permanent" or "token" ||
                            e.Token!.CardType.Contains(goal.Filter.Type,StringComparison.OrdinalIgnoreCase))=>e.Amount,
                        _=>0};
                foreach(var listener in watchers.Where(p=>Connects(plan,p))) work.Enqueue(listener);
            }
            if(goal.AtMost) delta=-delta;
            int gap=Math.Abs(current-goal.Threshold);
            if(delta<=0 || gap==0) continue;
            features[26]=Math.Max(features[26],Math.Min(1,(double)delta/gap));
            if(delta>=gap && source.Zone==Field) features[27]=1;
        }
    }

    PlayCard? BestResource(PracticeTable side,PlayCard[] cards)
    {
        var playable=cards.Where(c=>Program(c.Copy.Name)?.Has(Op.Unknown)==false).ToArray();
        if(playable.Length==0) return cards.MaxBy(Threat);
        var options=playable.DistinctBy(c=>c.Copy.Name).OrderBy(c=>c.Copy.Name,StringComparer.Ordinal).ToArray();
        bool need=side.In(Field).Count(IsLand)<3 && !side.In(Hand).Any(IsLand);
        var features=options.Select(c=>Links(side,c)).ToArray();
        var prior=options.Select((c,i)=>{
            var f=features[i];
            return (need && IsLand(c)?4:0)+Math.Min(3,Threat(c)/6)+f[19]*.4+f[20]+f[21]*6+f[22]*.4+f[23]*8+f[24]*5+f[25]+f[26]+f[27]*2+f[29]*3;
        }).ToArray();
        var policy=side==You?firstPolicy:Ranking;
        int best=policy?.Choose(features,prior)??Array.IndexOf(prior,prior.Max());
        return options[best];
    }
    public PlayCard? SimulatedSearch()=>Simulation && !SearchingRival?BestResource(You,SearchOptions):null;

    bool PendingGoal(PracticeTable side)=>stack.LastOrDefault() is {Waiting:false,Effect.Plan:{} plan} top &&
        top.Human==(side==You) && LibraryGoal(plan) is {} win && GoalValue(side,win)<side.Remaining;
    (PlayCard Card,Instruction Ability)? CompletionAbility(PracticeTable side,PlayCard? first=null,PaymentPlan? paid=null)
    {
        foreach(var (source,ability) in Activations(side))
        {
            if(ability.Plan is not {Target:Aim.None,Cost:{Offering:null,Sorcery:false} cost} p ||
                !Clears(p) || p.Steps.Any(e=>e.Kind==EffectKind.NameCard) && AbsentName(side)==null ||
                !CanActivatePlan(side,source,ability,out var payment) || payment!.LifeLoss+cost.Life>=side.Life) continue;
            if(paid!=null)
            {
                var used=Spent(paid);
                if(used.Contains(source.Id) || cost.DiscardCard && !side.In(Hand).Any(c=>c.Id!=first?.Id) ||
                    DirectPayment(side,source,ability:true,activation:cost.Mana,exclude:source.Id,
                        omit:used,initial:paid.Remainder) is not {} second ||
                    paid.LifeLoss+second.LifeLoss+cost.Life>=side.Life) continue;
            }
            return (source,ability);
        }
        return null;
    }
    bool TryComplete(PracticeTable side)
    {
        if(!PendingGoal(side) || CompletionAbility(side) is not {} option) return false;
        return ActivatePlan(side,option.Card.Id,option.Ability,null,
            discard:option.Ability.Plan!.Cost!.DiscardCard?BotDiscard(side).Id:null)=="";
    }
    static HashSet<Guid> Spent(PaymentPlan paid)
    {
        HashSet<Guid> used=[];
        for(var part=paid;part!=null;part=part.Route?.Input)
        {
            used.UnionWith(part.Sources);
            if(part.Route is {} route) used.Add(route.Source);
        }
        return used;
    }
    bool CanComplete(PracticeTable side,PlayCard first,PaymentPlan paid,PlayCard next)
    {
        if(first.Id==next.Id || !Instant(side,next) || Program(next.Copy.Name)?.Has(Op.Unknown)!=false ||
            !PlansOf(next).Any(p=>p.Event==Signal.Spell && Clears(p)) ||
            HasEffect(next,EffectKind.NameCard) && AbsentName(side)==null) return false;
        var used=Spent(paid);
        return DirectPayment(side,next,omit:used,initial:paid.Remainder) is {} other &&
            paid.LifeLoss+other.LifeLoss<side.Life;
    }
}
