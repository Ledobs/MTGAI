using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    public IEnumerable<(PlayCard Source,Instruction Instruction)> Activations(PracticeTable owner)=>
        owner.In(Field).Concat(owner.In(Hand)).SelectMany(c=>Abilities(c).Where(a=>a.Plan is {Event:Signal.Activate} p && p.Zone==c.Zone).SelectMany(Variants).Select(a=>(c,a)));

    public PlayCard[] Offerings(PracticeTable owner,PlayCard source,Instruction ability)=>
        ability.Plan?.Cost?.Offering is {} filter?owner.In(Field).Where(c=>Matches(filter,c,source)).ToArray():[];
    bool CanActivatePlan(PracticeTable owner,PlayCard source,Instruction ability,out PaymentPlan? payment,Guid? offering=null)
    {
        payment=null;
        if(!Priority || SplitLocked || ability.Plan is not {Cost:{} cost} plan || !SameObject(owner,source) ||
            cost.Sorcery && (owner!=Active || Step is not (DuelStep.Main or DuelStep.Second) || stack.Count!=0) ||
            source.Zone!=plan.Zone || plan.Once && usedTriggers.Contains((source.Id,source.Instance,ability)) ||
            cost.Tap && (source.Tapped || Sick(source)) || cost.Life>owner.Life ||
            cost.MinimumGraveyard>0 && owner.In(Graveyard).Length<cost.MinimumGraveyard ||
            cost.DiscardCard && owner.Hand.Count==0 ||
            !plan.OptionalTarget && plan.Target!=Aim.None && ProgramTargets(owner==You,plan,source).Length==0) return false;
        if(cost.Offering!=null)
        {
            var options=Offerings(owner,source,ability);
            if(options.Length<cost.Quantity || offering!=null && !options.Any(c=>c.Id==offering)) return false;
        }
        else if(offering!=null) return false;
        payment=Payment(owner,source,ability:true,activation:cost.Mana,exclude:cost.Tap || cost.Sacrifice?source.Id:null,
            reserved:offering);
        return payment!=null && payment.Uses.Sum(u=>u.PayLife)+cost.Life<=owner.Life;
    }
    public string ActivatePlan(Guid id,Instruction ability,Guid? target=null,Guid? offering=null,Guid? discard=null,
        Guid[]? sacrifices=null,Guid[]? players=null)=>ActivatePlan(You,id,ability,target,offering,discard,sacrifices,players);
    string ActivatePlan(PracticeTable t,Guid id,Instruction ability,Guid? target,Guid? offering=null,Guid? discard=null,
        Guid[]? sacrifices=null,Guid[]? players=null)
    {
        if(offering!=null && sacrifices!=null) return Refuse("Cannot","602.2");
        var victims=sacrifices??(offering is Guid one?[one]:Array.Empty<Guid>());
        players??=[];
        offering=victims.Length>0?victims[0]:null;
        if(t.Find(id) is not {Zone:Field or Hand} c || !Abilities(c).SelectMany(Variants).Contains(ability) || ability.Plan is not {Cost:{} cost} plan ||
            cost.Offering!=null && offering==null || !CanActivatePlan(t,c,ability,out var payment,offering)) return Refuse("Cannot","602.2","Vérifie la zone, le coût, les limites d’activation, la cible et la Priority.");
        if(victims.Length!=(cost.Offering==null?0:cost.Quantity) || victims.Distinct().Count()!=victims.Length ||
            victims.Except(Offerings(t,c,ability).Select(p=>p.Id)).Any() ||
            (cost.DiscardCard?discard==null || t.Find(discard.Value)?.Zone!=Hand:discard!=null))
            return Refuse("Cannot","602.2 · 601.2h");
        if(plan.Players==null && players.Length>0 || players.Distinct().Count()!=players.Length ||
            players.Any(p=>p!=Self && p!=Rival) ||
            (plan.Target==Aim.None?target!=null:!(plan.OptionalTarget && target==null) && !ProgramTargets(t==You,plan,c).Any(p=>p.Id==target)))
            return Refuse("Cannot","601.2c");
        if(t==You) Remember("l’activation de "+c.Copy.Name,c.Id);else exposure++;
        if(plan.Once) usedTriggers.Add((id,c.Instance,ability));
        botPassed=false;
        var item=new StackItem(t==You,c,ability,target,TargetInstance:target is Guid key?Find(key)?.Instance:null){Players=[..players]};
        stack.Add(item);
        var paid=payment!.Explanation+(cost.Tap?" · Tap":"")+(cost.Life>0?$" · {cost.Life} PV":"")+
            (victims.Length>0?" · Sacrifice "+string.Join(", ",victims.Select(v=>t.Find(v)!.Copy.Name)):"")+
            (discard!=null?" · Discard "+t.Find(discard.Value)!.Copy.Name:"");
        BecameTarget(t,target);
        Spend(t,payment!);
        if(cost.Tap) t.Change(id,tap:true);
        if(cost.Life>0) Lose(t,cost.Life);
        if(cost.Sacrifice) Leave(t,c,sacrifice:true);
        if(victims.Length>0) SacrificeTogether(victims.Select(v=>(t,t.Find(v)!)).ToArray());
        if(discard is Guid card) DiscardOne(t,t.Find(card)!,false);
        Trace(Who(t==You)+" · "+c.Copy.Name+(cost.Discard?" · Cycling":" · Activate")+" → Stack · "+plan.Summary(),
            cost.Discard?"702.29a · 602.2":"602.2 · 601.2h",paid,ability.Clause,action:item,payer:t==You);
        if(cost.Discard)
        {
            DiscardOne(t,c,false);
            Emit(Signal.Cycle,t,c);
        }
        Check();
        if(t==You && Step!=DuelStep.Result) PendingTriggers();
        return "";
    }

    static bool Beneficial(Effect e)=>e.Kind is EffectKind.Counter or EffectKind.Untap or EffectKind.Return or EffectKind.Reanimate or EffectKind.Regenerate ||
        e.Kind==EffectKind.GrantTurn && e.Keyword!="can't block" && e.Amount>=0 && e.Toughness>=0;
    double ModeValue(OraclePlan plan,bool human=false)
    {
        var side=Side(human);
        var foe=human?Rival:Self;
        if(plan.Target==Aim.None) return PlanValue(plan,human:human);
        var targets=ProgramTargets(human,plan);
        if(targets.Length==0) return double.NegativeInfinity;
        var pick=PreferredTarget(plan,targets,human);
        var action=plan.Steps.First(e=>e.Target!=Aim.None);
        return PlanValue(plan,human:human)-(pick.Id!=foe && (side.Find(pick.Id)!=null)!=Beneficial(action)?100:0);
    }
    TargetOption PreferredTarget(OraclePlan p,TargetOption[] options,bool human=false)
    {
        var side=Side(human);
        var enemy=Side(!human);
        var foe=human?Rival:Self;
        var action=p.Steps.First(e=>e.Target!=Aim.None);
        double Score(TargetOption option)
        {
            var id=option.Id;
            if(id==foe) return action.Kind==EffectKind.Damage && action.Amount>=enemy.Life?1000:4;
            if(id==(human?Self:Rival)) return -100;
            var c=Find(id)!;
            double weight=Threat(c)+3;
            if(action.Kind==EffectKind.Destroy && Has(c,"Indestructible")) weight=0;
            if(action.Kind==EffectKind.Damage && action.Amount+wounds.GetValueOrDefault(id)<Health(c)) weight=1;
            return (side.Find(id)!=null)==Beneficial(action)?weight:-weight;
        }
        return options.MaxBy(Score)!;
    }

    // Estimate follow-up triggers on the public battlefield. No library order or human hand enters this search.
    double PlanValue(OraclePlan plan,int depth=0,bool human=false)
    {
        var side=Side(human);
        var enemy=Side(!human);
        if(plan.Modal) return plan.Modes.Max(p=>PlanValue(p,depth,human));
        double score=plan.Copy==null?0:8;
        foreach(var e in plan.Steps)
        {
            score+=e.Kind switch {
                EffectKind.Discard=>e.Opposing?Math.Min(enemy.Hand.Count,e.Amount)*3:-Math.Min(side.Hand.Count,e.Amount)*2,
                EffectKind.Search=>enemy.In(Field).Any(c=>HasEffect(c,EffectKind.ExileFound))?-15:7,
                EffectKind.Scry or EffectKind.Surveil or EffectKind.Reorder=>1+e.Amount,
                EffectKind.Proliferate=>side.In(Field).Count(c=>c.Counters>0)*3,
                EffectKind.GrantTurn=>e.Target==Aim.None?side.In(Field).Count(Creature)*2:3,
                EffectKind.Gain=>e.Amount*(e.Opposing?-1:side.Life<10?2:1),
                EffectKind.Lose=>e.Opposing?e.Amount*2:-e.Amount,
                EffectKind.Draw=>e.Amount*(e.Opposing?-4:4),EffectKind.Create=>e.Amount*(e.Token!.CardType=="Artifact"?3:e.Token.Power*2+e.Token.Toughness),
                EffectKind.Damage=>e.Amount*2,EffectKind.Destroy or EffectKind.Exile=>9,
                EffectKind.TeamCounters=>side.In(Field).Count(Creature)*2,EffectKind.Regenerate=>0,
                EffectKind.Counter=>e.Amount*3,EffectKind.Return or EffectKind.Reanimate=>5,EffectKind.Mill=>0,
                EffectKind.Raise or EffectKind.Grant=>side.In(Field).Count(Creature)*2,_=>1};
            if(depth>=2) continue;
            var next=e.Kind switch {EffectKind.Gain=>Signal.Gain,EffectKind.Draw=>Signal.Draw,
                EffectKind.Create=>Signal.Enter,EffectKind.Lose=>Signal.Loss,_=>Signal.Static};
            if(next==Signal.Static) continue;
            foreach(var watcher in side.In(Field))
                foreach(var a in Abilities(watcher))
                    if(a.Plan is {} child && child.Event==next && child.Filter.Subject!=Subject.Source &&
                        (child.Whose==Relation.Either || (child.Whose==Relation.Opponent)==e.Opposing) &&
                        Satisfies(side,watcher,child))
                        score+=Math.Min(8,PlanValue(child,depth+1,human)*.6);
        }
        return score;
    }
    bool BotActivate()
    {
        if(HumanTurn || Step!=DuelStep.Main || stack.Count!=0) return false;
        foreach(var (source,ability) in Activations(Bot).OrderByDescending(a=>PlanValue(a.Instruction.Plan!)))
        {
            var plan=ability.Plan!;
            var cost=plan.Cost!;
            // A flash permission in our own empty main phase does not justify losing a land.
            if(Clears(plan) || plan.Steps.Any(e=>e.Kind==EffectKind.FlashTurn)) continue;
            // Keep reactive protection available for removal rather than tapping our own army.
            if(plan.Steps.Any(e=>e.Kind==EffectKind.TapTarget) &&
                plan.Steps.Any(e=>e.Kind==EffectKind.GrantTurn && e.Keyword=="indestructible")) continue;
            if(plan.Steps is [{Kind:EffectKind.GrantTurn,Recipient:Recipient.Source} boost] &&
                (boost.Toughness+Health(source)<=0 || boost.Amount==0 && boost.Toughness==0 &&
                    boost.Keyword.Split(',').All(word=>word is "hexproof" or "shroud" || Has(source,word)))) continue;
            if(plan.Steps.Any(e=>e.Kind==EffectKind.Draw && !e.Opposing && e.Amount>Bot.Remaining) ||
                cost.Discard && (Bot.Remaining==0 || Bot.Hand.Count<2 && Program(source.Copy.Name)?.Has(Op.Unknown)==false) ||
                cost.Life>=Bot.Life || !cost.Tap && !cost.Sacrifice && cost.Offering==null && !cost.DiscardCard && cost.Mana=="{0}" ||
                PlanValue(plan)<=cost.Life || !CanActivatePlan(Bot,source,ability,out var payment) || payment!.LifeLoss+cost.Life>=Bot.Life) continue;
            Guid? target=null;
            if(plan.Target!=Aim.None)
            {
                var options=ProgramTargets(false,plan,source);
                if(options.Length>0)
                {
                    var pick=PreferredTarget(plan,options);
                    if(pick.Id==Self || (Bot.Find(pick.Id)!=null)==Beneficial(plan.Steps.First(e=>e.Target!=Aim.None))) target=pick.Id;
                    else if(!plan.OptionalTarget) continue;
                }
            }
            var food=Offerings(Bot,source,ability).Where(c=>!c.Commander && c.Id!=target)
                .OrderByDescending(c=>c.Token).ThenBy(Threat).Take(cost.Quantity).ToArray();
            if(cost.Offering!=null && (food.Length<cost.Quantity || food.Any(f=>Threat(f)>PlanValue(plan)) ||
                !CanActivatePlan(Bot,source,ability,out _,food[0].Id))) continue;
            return ActivatePlan(Bot,source.Id,ability,target,discard:cost.DiscardCard?BotDiscard(Bot).Id:null,
                sacrifices:food.Select(f=>f.Id).ToArray(),players:plan.Players==null?[]:[Self])=="";
        }
        return false;
    }
}
