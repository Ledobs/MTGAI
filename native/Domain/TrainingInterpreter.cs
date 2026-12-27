using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    // Event objects carry the snapshot from the event, not a later version of the permanent.
    readonly record struct Occurrence(Signal Signal,PracticeTable Actor,PlayCard? Card,int Amount);
    bool Matches(MatchObject f,PlayCard subject,PlayCard source)
    {
        if(f.Subject==Subject.Source) return source.Id==subject.Id && source.Instance==subject.Instance;
        if(f.Subject==Subject.Other && source.Id==subject.Id || f.Token is bool token && token!=subject.Token) return false;
        if(f.Type is "" or "token" or "permanent" or "card" && f.Subtype=="" && f.Color=="") return true;
        string type=subject.Definition is {} definition?definition.CardType+" "+definition.Type:(subject.EnchantmentOnly?"Enchantment":Rules(subject)?.Type.Split(" // ")[0]??subject.Copy.Name);
        if(subject.Token && subject.Definition==null && subject.Kind==TokenKind.Saproling) type="Saproling";
        if(f.Subtype!="" && !type.Split(' ').Contains(f.Subtype,StringComparer.OrdinalIgnoreCase)) return false;
        if(f.Color!="")
        {
            if(subject.Definition is {} spec)
            {
                if(!spec.Colors.Split(' ').Contains(f.Color)) return false;
            }
            else
            {
                var colors=Rules(subject)?.Cost??"";
                var symbol=f.Color switch {"white"=>'W',"blue"=>'U',"black"=>'B',"red"=>'R',"green"=>'G',_=>' '};
                if(symbol==' '?colors.Any("WUBRG".Contains):!colors.Contains(symbol)) return false;
            }
        }
        return f.Type switch {
            "" or "card" or "token" or "permanent" or "spell"=>true,"creature"=>Creature(subject),
            "instant or sorcery"=>Rules(subject)?.Spell==true,
            "basic land"=>Rules(subject)?.Basic==true,"noncreature"=>!Creature(subject),_=>type.Split(' ').Contains(f.Type,StringComparer.OrdinalIgnoreCase)};
    }
    bool Satisfies(PracticeTable t,PlayCard source,OraclePlan plan)
    {
        if(plan.Zone is Graveyard or Exile && !SameObject(t,source)) return false;
        return plan.Condition is not {} guard || Satisfies(t,source,guard);
    }
    bool Satisfies(PracticeTable t,PlayCard source,Requirement guard)
    {
        if(guard.Alternative is {} alternative && Satisfies(t,source,alternative)) return true;
        var player=guard.Opposing?Side(t!=You):t;
        int value=guard.Metric switch {
            Metric.Keyword=>player.In(Field).Count(c=>Creature(c) && Has(c,guard.Filter.Subtype)),
            Metric.Blessing=>blessings.Contains(player==You)?1:0,
            Metric.AnyLife=>guard.AtMost?Math.Min(You.Life,Bot.Life):Math.Max(You.Life,Bot.Life),
            Metric.Library=>player.Remaining,Metric.Opponents=>1,Metric.Life=>player.Life,Metric.Hand=>player.Hand.Count,
            _ when guard.Filter is {Type:"land",Subtype.Length:>0}=>ControlsType(player,guard.Filter.Subtype)?1:0,
            _=>player.In(Field).Count(c=>Matches(guard.Filter,c,source))};
        return (guard.AtMost?value<=guard.Threshold:value>=guard.Threshold)!=guard.Absent;
    }
    IEnumerable<PlayCard> OtherZones(PracticeTable t)=>zonePrograms?t.In(Graveyard).Concat(t.In(Exile)):[];
    bool MatchesEvent(Occurrence e,PracticeTable t,PlayCard source,OraclePlan p)=>
        p.Event==e.Signal && (p.Filter.EventIndex==0 || p.Filter.EventIndex==e.Amount) &&
        (p.Whose==Relation.Either || (p.Whose==Relation.You)==(e.Actor==t)) &&
        (e.Card==null || Matches(p.Filter,e.Card,source));
    void Emit(Signal signal,PracticeTable actor,PlayCard? card=null,int amount=0,PlayCard[]? witnesses=null,bool copied=false,StackItem? spell=null)
    {
        var occurrence=new Occurrence(signal,actor,card,amount);
        var sources=(witnesses??Observers().ToArray()).Concat(OtherZones(Active)).Concat(OtherZones(Side(!HumanTurn)));
        if(signal==Signal.Cycle && card!=null) sources=sources.Append(card);
        foreach(var source in sources)
        {
            foreach(var instruction in Abilities(source))
            {
                if(instruction.Plan is not {} plan || plan.Event!=signal || plan.Zone!=source.Zone || copied && !plan.AlsoOnCopy) continue;
                var owner=source.Id==card?.Id?actor:Controller(source);
                if(!MatchesEvent(occurrence,owner,source,plan)) continue;
                if(!Satisfies(owner,source,plan))
                {
                    Trace(source.Copy.Name+" · condition non remplie au déclenchement","603.4",plan.Description,instruction.Clause);
                    continue;
                }
                if(plan.Once && !usedTriggers.Add((source.Id,source.Instance,instruction))) continue;
                // Leave-the-battlefield triggers read the last known characteristics, including tokens.
                var dead=signal==Signal.Die?card:null;
                Push(new(owner==You,source,instruction,Amount:amount,LastPower:dead==null?0:Power(dead),
                    LastToughness:dead==null?0:Health(dead),EventCard:plan.Event is Signal.Enter or Signal.Attack or Signal.AttackAlone or Signal.Block or Signal.Blocked or Signal.Engaged?card:null){Original=plan.Copy==null?null:spell});
            }
        }
    }

    IEnumerable<Effect> StaticEffects(PlayCard subject)
    {
        if(subject.Zone!=Field || !Creature(subject)) yield break;
        var owner=Controller(subject);
        foreach(var side in new[]{owner,Side(owner!=You)})
        foreach(var p in side.In(Field).Concat(OtherZones(side)))
            foreach(var ability in Abilities(p))
                if(ability.Plan is {Event:Signal.Static} program && program.Zone==p.Zone &&
                    (program.Whose==Relation.Either || (program.Whose==Relation.You)==(side==owner)) &&
                    Satisfies(side,p,program) && Matches(program.Filter,subject,p))
                    foreach(var effect in program.Steps) yield return effect;
    }
    int StaticBonus(PlayCard c,bool toughness)=>StaticEffects(c).Where(e=>e.Kind==EffectKind.Raise)
        .Sum(e=>(toughness?e.Toughness:e.Amount)*(e.Scale==Measure.GraveCreatures?Controller(c).In(Graveyard).Count(Creature):1));

    bool ProtectedFrom(PlayCard card,PlayCard source)=>Abilities(card).Any(a=>a.Code==Op.Protection &&
        !source.EnchantmentOnly && (source.Definition?.Type.Split(' ').Contains(a.Activation)==true ||
            source.Definition==null && Rules(source)?.Type.Split(" // ")[0].Split('—').Skip(1).Any(s=>s.Split(' ').Contains(a.Activation))==true));
    public bool CanTarget(PracticeTable caster,PlayCard card,PlayCard? source=null)=>card.Zone==Field &&
        (source==null || !ProtectedFrom(card,source)) && !Has(card,"Shroud") &&
        (Controller(card)==caster || !Has(card,"Hexproof"));
    public TargetOption[] ProgramTargets(bool human,OraclePlan plan,PlayCard? source=null)
    {
        if(source!=null) return ProgramTargets(human,plan).Where(t=>Find(t.Id) is not {Zone:Field} c || !ProtectedFrom(c,source)).ToArray();
        var owner=Side(human);
        List<TargetOption> list=[];
        switch(plan.Target)
        {
            case Aim.None:return [];
            case Aim.CreatureOrWalker:return Observers().Where(c=>CanTarget(owner,c) &&
                    (Creature(c) || Matches(new("planeswalker"),c,c)))
                .Select(c=>new TargetOption(c.Id,Who(Controller(c)==You)+" · "+c.Copy.Name)).ToArray();
            case Aim.EnemyPermanent:return Side(!human).In(Field).Where(c=>CanTarget(owner,c))
                    .Select(c=>new TargetOption(c.Id,Who(!human)+" · "+c.Copy.Name)).ToArray();
            case Aim.Artifact:case Aim.Enchantment:
                return Observers().Where(c=>CanTarget(owner,c) && Matches(new(plan.Target.ToString().ToLowerInvariant()),c,c))
                    .Select(c=>new TargetOption(c.Id,Who(Controller(c)==You)+" · "+c.Copy.Name)).ToArray();
            case Aim.Opponent:return [new(human?Rival:Self,Who(!human))];
            case Aim.YourGrave:return owner.In(Graveyard).Where(Creature).Select(p=>new TargetOption(p.Id,p.Copy.Name)).ToArray();
            case Aim.Player:case Aim.Any:
                list.Add(new(Self,"Toi"));list.Add(new(Rival,"IA"));if(plan.Target==Aim.Player) return list.ToArray();
                break;
        }
        foreach(var side in new[]{You,Bot})
        {
            if(plan.Target==Aim.Friendly && side!=owner || plan.Target==Aim.Enemy && side==owner) continue;
            list.AddRange(side.In(Field).Where(c=>Creature(c) && (plan.Target!=Aim.NonblackCreature || !Black(c)) && CanTarget(owner,c)).Select(p=>new TargetOption(p.Id,Who(side==You)+" · "+p.Copy.Name)));
        }
        return list.ToArray();
    }
    public StackItem? AwaitingTarget=>stack.FirstOrDefault(i=>i.Human && !i.Spell && i.Target==null && i.Effect.Plan is {Event:not Signal.Activate,Target:not Aim.None});
    StackItem Bind(StackItem item,Guid id)
    {
        Trace(item.Source.Copy.Name+" → "+(id==Self?"Toi":id==Rival?"IA":Find(id)?.Copy.Name),"603.3d",oracle:item.Effect.Clause);
        BecameTarget(Side(item.Human),id);
        return item with {Target=id,TargetInstance=Find(id)?.Instance};
    }
    public string SelectProgramTarget(Guid id)
    {
        if(Choice!=Decision.ProgramTarget || AwaitingTarget is not {} item ||
            !ProgramTargets(true,item.Effect.Plan!,item.Source).Any(o=>o.Id==id)) return Refuse("Cannot","603.3d");
        Remember("la cible de "+item.Source.Copy.Name);
        int i=stack.IndexOf(item);
        stack[i]=Bind(item,id);Choice=Decision.None;Pump();return "";
    }
    bool BindTriggers()
    {
        for(int i=0;i<stack.Count;i++)
        {
            var item=stack[i];
            if(item.Spell || item.Target!=null || item.Effect.Plan?.Event==Signal.Activate) continue;
            if(item.Effect.Plan is {Modal:true})
            {
                var modes=Variants(item.Effect).Where(m=>LegalMode(item.Human,m)).ToArray();
                if(modes.Length==0)
                {
                    Trace(item.Source.Copy.Name+" · aucun mode légal","603.3c",oracle:item.Effect.Clause);
                    stack.RemoveAt(i--);continue;
                }
                if(item.Human && modes.Length>1){Choice=Decision.ProgramMode;return true;}
                stack[i]=item=BindMode(item,item.Human?modes[0]:modes.MaxBy(m=>ModeValue(m.Plan!))!);
            }
            if(item.Effect.Plan is not {Target:not Aim.None} plan) continue;
            var legal=ProgramTargets(item.Human,plan,item.Source);
            if(legal.Length==0)
            {
                Trace(item.Source.Copy.Name+" · aucune cible légale","603.3d",oracle:item.Effect.Clause);
                stack.RemoveAt(i--);continue;
            }
            if(item.Human && legal.Length>1){Choice=Decision.ProgramTarget;return true;}
            stack[i]=Bind(item,item.Human?legal[0].Id:PreferredTarget(plan,legal).Id);
        }
        if(stack.Any(i=>i.Waiting)) PendingTriggers();
        return Choice!=Decision.None;
    }
    public string AcceptProgram(bool yes)
    {
        if(Choice!=Decision.ProgramOption) return Refuse("Cannot","608.2");
        Remember("la résolution de "+stack[^1].Source.Copy.Name);
        Choice=Decision.None;
        ResolveProgram(stack[^1],yes);
        Pump();return "";
    }
    void ResolveProgram(StackItem item,bool? accept=null)
    {
        var p=item.Effect.Plan!;
        var owner=Side(item.Human);
        var source=item.Source;
        bool legal=p.Target==Aim.None || p.OptionalTarget && item.Target==null || item.Target is Guid key && ProgramTargets(item.Human,p,item.Source).Any(t=>t.Id==key)
            && Find(key)?.Instance==item.TargetInstance;
        if(item.Group.Length>0)
        {
            var targets=GroupTargets(owner,source);
            legal=item.Group.Any(old=>targets.Any(c=>c.Id==old.Id && c.Instance==old.Instance));
        }
        bool condition=Satisfies(owner,source,p);
        if(legal && condition && item.Human && p.Optional && accept==null)
        {Choice=p.Steps.Any(e=>e.Kind==EffectKind.ChooseDrawn)?Decision.Library:Decision.ProgramOption;return;}
        if(!item.Human && p.Optional && p.Steps.Any(e=>e.Kind==EffectKind.Draw &&
            (e.Amount>owner.Remaining || PlayerEffects(owner,EffectKind.DrawLimit).Any(limit=>botDraws>=limit.Amount) ||
            PlayerEffects(owner,EffectKind.ReplaceDraw).Any()))) accept=false;
        if(legal && condition && accept!=false && p.Steps is [var removal,{Search:{ForOpponent:true} reward}])
        {
            ExecuteEffect(item,removal,owner,[]);
            if(!item.Human) Choice=Decision.SearchOffer;
            else if(Replacement(item)!=null) SkipSearch(item);
            else BeginSearch(item,reward);
            return;
        }
        if(legal && condition && accept!=false && p.Steps.FirstOrDefault()?.Search is {} search)
        {
            BeginSearch(item,search);
            return;
        }
        if(!legal || !condition || accept==false)
        {
            stack.Remove(item);
            if(item.Spell && !item.IsCopy) ToGrave(owner,source);
            Trace(source.Copy.Name+(!legal?" · cible devenue illégale":!condition?" · condition non remplie à la résolution":" · choix refusé"),
                !legal?"608.2b":!condition?"603.4 · 608.2a":"608.2",p.Description,item.Effect.Clause,action:item);
        }
        else
        {
            Trace("Résolution · "+source.Copy.Name+" · "+p.Summary(item.Amount),item.Group.Length>0?"608.2b · 608.2c":"608.2c",p.Description,item.Effect.Clause,action:item);
            if(p.Players!=null) ResolvePlayerSacrifice(item);
            else RunSteps(item,0,[]);
        }
    }
    void ExecuteEffect(StackItem item,Effect e,PracticeTable owner,HashSet<Guid> lethal)
    {
        var other=Side(!item.Human);
        var id=item.Target??Guid.Empty;
        var selected=e.Target==Aim.None && e.Kind!=EffectKind.TapTarget?null:Find(id);
        var source=item.Source;
        int n=e.Amount*(e.Scale switch {
            Measure.Variable=>item.Amount,
            Measure.DeadToughness=>item.LastToughness,Measure.DeadPower=>item.LastPower,
            Measure.NontokenEntries=>(item.Human?humanEvents:botEvents).Entries,
            Measure.Event or Measure.SacrificedPower=>item.Amount,Measure.Creatures=>owner.In(Field).Count(Creature),
            Measure.CardsInHand=>owner.Hand.Count,_=>1});
        switch(e.Kind)
        {
            case EffectKind.DestroyMany:
                var witnesses=Observers().ToArray();
                var victims=GroupTargets(owner,source).Where(c=>item.Group.Any(old=>old.Id==c.Id && old.Instance==c.Instance)
                    && !Has(c,"Indestructible") && !Regenerate(c)).ToArray();
                foreach(var victim in victims) Leaving(Controller(victim),victim,witnesses,false,false);
                foreach(var victim in victims) Depart(Controller(victim),victim,false,false);
                break;
            case EffectKind.ShrinkAll:
                foreach(var unit in Observers().Where(Creature).ToArray())
                    Controller(unit).Mark(unit.Id,c=>c with {BonusPower=c.BonusPower-n,BonusToughness=c.BonusToughness-n});
                break;
            case EffectKind.GrantTurn:
                // A non-target reference follows the original object only (CR 400.7).
                if(e.Recipient!=Recipient.Group)
                {
                    var snapshot=e.Recipient==Recipient.Source?source:item.EventCard;
                    if(snapshot is not {Zone:Field} || Find(snapshot.Id) is not {Zone:Field} current ||
                        current.Instance!=snapshot.Instance) break;
                    selected=current;
                }
                foreach(var creature in selected==null?owner.In(Field).Where(Creature):[selected])
                    Controller(creature).Mark(creature.Id,c=>c with {
                        BonusPower=c.BonusPower+e.Amount,BonusToughness=c.BonusToughness+e.Toughness,
                        Granted=string.Join(',',(c.Granted+","+e.Keyword).Split(',',StringSplitOptions.RemoveEmptyEntries).Distinct())});
                break;
            case EffectKind.FlashTurn:flashTurn.Add(item.Human);break;
            case EffectKind.Gain:Gain(e.Opposing?other:owner,n);break;
            case EffectKind.Lose:
                var loser=e.Opposing?other:owner;
                Lose(loser,n);Trace(Who(loser==You)+" · −"+n+" PV · "+source.Copy.Name,"119.3");break;
            case EffectKind.Draw:
                for(int k=0;k<n && Step!=DuelStep.Result;k++) DrawOne(e.Target==Aim.Player?Side(id==Self):e.ActivePlayer?Active:e.Opposing?other:owner,item);
                break;
            case EffectKind.Mill:
                var mill=e.Opposing?other:owner;
                foreach(var c in mill.In(Library).Take(n)) ToGrave(mill,c);
                break;
            case EffectKind.MinusCounter:
                if(selected!=null) AddMinusCounters(owner,selected,n);
                break;
            case EffectKind.TeamCounters:
                foreach(var creature in owner.In(Field).Where(Creature)) AddCounters(creature,n);
                break;
            case EffectKind.Reanimate:
                var spotOnField=OpenSpot(owner);
                owner.Move(id,Field,spotOnField.X,spotOnField.Y,tapped:EntersTapped(owner,selected!));
                Entered(owner,owner.Find(id)!);
                break;
            case EffectKind.Regenerate:
                if(selected==null && SameObject(owner,source)) selected=owner.Find(source.Id);
                if(selected!=null) Controller(selected).Mark(selected.Id,c=>c with {Regeneration=c.Regeneration+1});
                break;
            case EffectKind.TapTarget:
                if(selected is {Zone:Field,Tapped:false}) Controller(selected).Change(id,tap:true);
                break;
            case EffectKind.Counter:
                if(selected!=null) AddCounters(selected,n);
                else if(SameObject(owner,source)) AddCounters(source,n);
                break;
            case EffectKind.Damage:
                if(selected!=null && ProtectedFrom(selected,source)) break;
                if(selected==null) Lose(id==Self?You:id==Rival?Bot:other,n);
                else if(selected.Loyalty>0)
                    Controller(selected).Mark(id,p=>p with {Loyalty=Math.Max(0,p.Loyalty-n)});
                else
                {
                    Wound(id,n);
                    if(n>0 && Has(source,"Deathtouch")) lethal.Add(id);
                }
                if(Has(source,"Lifelink")) Gain(owner,n);
                break;
            case EffectKind.Destroy:case EffectKind.Exile:
                if(selected!=null && (e.Kind==EffectKind.Exile || !Has(selected,"Indestructible") && !Regenerate(selected)))
                    Leave(Controller(selected),selected,e.Kind==EffectKind.Exile);
                break;
            case EffectKind.Tap:case EffectKind.Untap:
                if(selected!=null && selected.Tapped!=(e.Kind==EffectKind.Tap)) Controller(selected).Change(id,tap:true);
                break;
            case EffectKind.Return:owner.Move(id,Hand);break;
            case EffectKind.Create:
                n=ReplaceAmount(owner,EffectKind.MultiplyTokens,n);
                if(n==0) break;
                var spec=e.Token!;
                var kind=spec.Type switch {"Pest"=>TokenKind.Pest,"Saproling"=>TokenKind.Saproling,"Soldier"=>TokenKind.Soldier,
                    "Human Soldier"=>TokenKind.HumanSoldier,"Faerie Rogue"=>TokenKind.Faerie,_=>TokenKind.None};
                var batch=new List<PlayCard>();
                for(int k=0;k<n;k++)
                {
                    var spot=OpenSpot(owner);
                    owner.CreateToken(spec.Name,spot.X,spot.Y,kind:kind,definition:spec);
                    batch.Add(owner.In(Field)[^1]);
                }
                foreach(var c in batch) Entered(owner,c);
                Trace(source.Copy.Name+" → "+n+" × "+spec.Name,"111.1 · 603.6a",spec.Colors,item.Effect.Clause);
                break;
        }
    }
}
