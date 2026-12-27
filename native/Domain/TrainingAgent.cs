using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

// This scorer has no table, shuffle seed, library, opponent hand or access to a match.
public static class TrainingAgent
{
    public record Profile(string Plan,string Colors,int Lands,double Average,bool Sacrifice,bool Life)
    {
        public string Description=>$"{Plan} · {Colors} · {Lands} terrains · valeur moyenne {Average:F1}";
    }
    public static Profile Study(TrainingDeck deck,IReadOnlyDictionary<string,OracleCard> index)
    {
        var cards=deck.Lines.Where(l=>l.Zone is DeckZone.Main or DeckZone.Commander)
            .SelectMany(l=>Enumerable.Repeat(index.GetValueOrDefault(DeckStudy.Canonical(l.Name)),l.Quantity)).OfType<OracleCard>().ToArray();
        var spells=cards.Where(c=>!c.Land).ToArray();
        var skills=spells.Select(c=>TrainingOracle.Compile(c).Instructions).ToArray();
        bool sacrifice=skills.Count(list=>list.Any(a=>a.Sacrifice!=null || a.Plan?.Cost is {Sacrifice:true} or {Offering:not null}
            || a.Plan?.Event==Signal.Sacrifice || a.Code is Op.Tribute or Op.CopyCost or Op.Grow or Op.Feeder or Op.Steep))>=4;
        bool life=skills.Count(list=>list.Any(a=>a.Plan?.Event==Signal.Gain ||
            a.Plan?.Steps.Any(e=>e.Kind==EffectKind.Gain && !e.Opposing)==true))>=3;
        bool cast=skills.Count(list=>list.Any(a=>a.Plan is {Event:Signal.Cast,Whose:Relation.You}))>=3;
        string plan=sacrifice && life?"Sacrifices et vie":cast?"Enchaîner les sorts":
            spells.Count(c=>c.Type.Contains("Creature"))>spells.Length/2?"Créatures":"Sorts et interaction";
        return new(plan,string.Concat(cards.SelectMany(c=>c.Identity).Distinct()),cards.Count(c=>c.Land),
            spells.Select(c=>c.Value??0).DefaultIfEmpty().Average(),sacrifice,life);
    }
    public record Line(Guid Card,double Score,string Reason,Guid? Target=null,Guid? Sacrifice=null,Instruction? Mode=null,int Variable=0,Guid[]? Targets=null);
    public static Line? Choose(IEnumerable<Line> legal)=>legal.Take(256).MaxBy(l=>l.Score);
    public static LibraryPlan[] Library((Guid Id,double Value,bool Land)[] choices,int life,int count,int price)
    {
        int budget=Math.Clamp((life-12)/price,0,2);
        return choices.OrderBy(c=>c.Land?0:c.Value).Take(count)
            .Select(c=>new LibraryPlan(c.Id,!c.Land && c.Value>=4 && budget-->0)).ToArray();
    }
}

public sealed partial class TrainingMatch
{
    public TrainingAgent.Profile Strategy {get;}
    bool RedrawBot()=>RedrawSeat(Bot,Strategy);
    bool RedrawSeat(PracticeTable side,TrainingAgent.Profile profile)
    {
        var hand=side.In(Hand);
        int lands=hand.Count(IsLand);
        if(lands is 0 or >5) return true;
        bool early=hand.Any(c=>!IsLand(c) && Rules(c)?.Value<=2 && Program(c.Copy.Name)?.Has(Op.Unknown)==false);
        return lands==1 && !(early && profile.Average<2.4) || lands==5 && !early && side.Mulligans==0;
    }
    bool Listens(PlayCard c,Signal signal)=>Abilities(c).Any(i=>i.Plan?.Event==signal);
    bool HasEffect(PlayCard c,EffectKind kind)=>Abilities(c).Any(i=>i.Plan?.Steps.Any(e=>e.Kind==kind)==true);
    double Threat(PlayCard c)=>Power(c)*2+Health(c)+(Rules(c)?.Value??0)*.4+(c.Commander?2:0)+(Has(c,"Flying")?1:0);
    CastExtras? ExtraCosts(PracticeTable side,PlayCard c)
    {
        int life=DiscardOrLife(c);
        if(life>0)
        {
            var card=side.In(Hand).Where(p=>p.Id!=c.Id).MinBy(Threat);
            if(card!=null && (side.Life<=life+8 || IsLand(card) && side.In(Field).Count(IsLand)>=5)) return new(Discard:card.Id);
            return new(PayLife:true);
        }
        if(OffspringCost(c)!=null && SpellPayment(side,c,null,false,0,null,new(Offspring:true)) is {} plan && plan.LifeLoss<side.Life)
            return new(Offspring:true);
        return null;
    }
    IEnumerable<TrainingAgent.Line> BotLines()=>LinesFor(Bot);
    IEnumerable<TrainingAgent.Line> LinesFor(PracticeTable side)
    {
        bool human=side==You;
        var enemy=Side(!human);
        var foe=human?Rival:Self;
        bool opposingTurn=Active!=side;
        var hand=CastCandidates(side).ToArray();
        string colors=string.Concat(side.In(Field).Select(c=>Mana(side,c)));
        string need=string.Concat(hand.Select(c=>Rules(c)?.Cost));
        foreach(var c in hand)
        {
            var script=Program(c.Copy.Name);
            if(script==null || script.Has(Op.Unknown) && (!Assisted || Rules(c)?.Spell==true)) continue;
            if(Validate(side,c,out var payment,alternative:FreeCast(side,c))!="" || payment?.LifeLoss>=side.Life) continue;
            if(DiscardOrLife(c)>0 && ExtraCosts(side,c)?.PayLife==true && payment!.LifeLoss+DiscardOrLife(c)>=side.Life) continue;
            var r=Rules(c)!;
            if(IsLand(c))
            {
                var fit=r.Produces.Sum(k=>(colors.Contains(k)?0:4)+need.Count(n=>n==k));
                yield return new(c.Id,100+fit-(script.Has(Op.Unknown)?30:0),"Terrain disponible pour les couleurs du deck.");
                continue;
            }
            if(PlansOf(c).Any(p=>p.Event!=Signal.Activate && Clears(p)))
            {
                // An irreversible cost to the library is never generic card advantage.
                if(PendingGoal(side) && Instant(side,c) && PlansOf(c).Any(p=>p.Event==Signal.Spell && Clears(p)) &&
                    (!HasEffect(c,EffectKind.NameCard) || AbsentName(side)!=null))
                    yield return new(c.Id,190,"Réduire la bibliothèque avant le contrôle de victoire.");
                continue;
            }
            if(stack.LastOrDefault()?.Human==human) continue;
            if(PlansOf(c).FirstOrDefault(p=>p.Event==Signal.Enter && p.Filter.Subject==Subject.Source && LibraryGoal(p)!=null) is {} entry)
            {
                var goal=LibraryGoal(entry)!;
                int projected=GoalValue(side,goal)+(goal.Scale==Measure.Devotion?r.Cost.Split('}').Count(s=>s.Contains(goal.Keyword)):0);
                if(side.Remaining<=projected || payment!=null && (hand.Any(h=>CanComplete(side,c,payment,h)) ||
                    CompletionAbility(side,c,payment)!=null))
                    yield return new(c.Id,88,"Préparer une victoire conditionnelle avec les ressources disponibles.");
                continue;
            }
            if(Variable(c))
            {
                if(script.Instructions.Any(a=>a.Plan?.Steps.Any(e=>e.Scale==Measure.Variable)==true))
                {
                    if(opposingTurn || stack.Count>0) continue;
                    var targets=GroupTargets(side,c).Where(p=>enemy.Find(p.Id)!=null && !Has(p,"Indestructible")).OrderByDescending(Threat).ToArray();
                    for(int x=Resources(human);x>0;x--)
                    {
                        if(SpellPayment(side,c,null,false,x,null) is not {} cost || cost.LifeLoss>=side.Life) continue;
                        yield return new(c.Id,17+x,"Effet variable · X = "+x,Variable:x,Targets:targets.Take(x).Select(p=>p.Id).ToArray());
                        break;
                    }
                    continue;
                }
                // Evaluate public casualties and the actual payment, including any life cost.
                if(!opposingTurn && stack.Count==0)
                foreach(int x in enemy.In(Field).Where(Creature).Select(Health).Where(n=>n>0).Distinct())
                {
                    if(SpellPayment(side,c,null,false,x,null) is not {} cost || cost.LifeLoss+(Can(c,Op.LifeX)?x:0)>=side.Life) continue;
                    double loss(PracticeTable t)=>t.In(Field).Where(p=>Creature(p) && Health(p)<=x).Sum(Threat);
                    double advantage=loss(enemy)-loss(side);
                    if(advantage>0) yield return new(c.Id,25+advantage-x*.1,"Affaiblir les créatures · X = "+x,Variable:x);
                }
                continue;
            }
            var op=SpellEffect(c);
            Instruction? mode=null;
            if(op.Plan is {Modal:true})
            {
                mode=Variants(op).Where(m=>LegalMode(human,m)).MaxBy(m=>ModeValue(m.Plan!,human));
                if(mode==null || script.Has(Op.Tribute)) continue;
                op=mode;
            }
            if(script.Has(Op.Tribute))
            {
                var food=Sacrifices(side,c).Where(p=>!p.Commander && (op.Plan?.Steps[0].Search!=null || !p.Token && Power(p)>=2))
                    .OrderByDescending(p=>stack.Any(i=>i.Human!=human && i.Target==p.Id)).ThenBy(Threat)
                    .FirstOrDefault(p=>SpellPayment(side,c,null,FreeCast(side,c),0,p.Id,ExtraCosts(side,c)) is {} paid &&
                        paid.LifeLoss+(op.Plan?.Steps[0].Search?.LifeLoss??0)<side.Life);
                if(op.Plan?.Steps[0].Search!=null && food!=null && !opposingTurn && stack.Count==0)
                    yield return new(c.Id,21,"Sacrifier une créature pour chercher une carte.",Sacrifice:food.Id);
                if(op.Plan?.Steps.Any(e=>e.Kind==EffectKind.Create)==true && food!=null && (stack.Any(i=>i.Human!=human && i.Target==food.Id) ||
                    !opposingTurn && Step==DuelStep.Main && stack.Count==0 && !HasEffect(food,EffectKind.ExtraLife) && !Listens(food,Signal.Gain)))
                    yield return new(c.Id,18,"Convertir la force d’une créature en tokens.",Sacrifice:food.Id);
                continue;
            }
            if(op.Code==Op.CounterAbility)
            {
                if(stack.LastOrDefault() is {Spell:false} ability && ability.Human!=human)
                    yield return new(c.Id,62,"Répondre au trigger ou à l’activation.",ability.Key);
                continue;
            }
            if(op.Code==Op.Counter)
            {
                if(stack.LastOrDefault() is {Spell:true} s && s.Human!=human && Targets(c).Any(t=>t.Id==s.Source.Id))
                    yield return new(c.Id,65,"Empêcher la résolution du sort adverse.",s.Source.Id);
                continue;
            }
            if(op.Plan is {} plan)
            {
                if(plan.Steps.Where(e=>e.Kind==EffectKind.Lose && !e.Opposing).Sum(e=>e.Amount)+(payment?.LifeLoss??0)>=side.Life ||
                    plan.Steps.Where(e=>e.Kind==EffectKind.Draw && !e.Opposing).Sum(e=>e.Amount)>side.Remaining) continue;
                if(plan.Steps.Any(e=>e.Search is {LifeLoss:>0} search && search.LifeLoss+(payment?.LifeLoss??0)>=side.Life)) continue;
                Guid? target=null;
                if(plan.Target!=Aim.None)
                {
                    var legal=ProgramTargets(human,plan,c);
                    if(legal.Length==0) continue;
                    var pick=PreferredTarget(plan,legal,human);
                    if(pick.Id!=foe && (side.Find(pick.Id)!=null)!=Beneficial(plan.Steps.First(e=>e.Target!=Aim.None))) continue;
                    target=pick.Id;
                }
                else if(opposingTurn || stack.Count>0) continue;
                double value=PlanValue(plan,human:human);
                if(value>0) yield return new(c.Id,16+value,"Effets et triggers attendus · "+plan.Summary(),target,Mode:mode);
                continue;
            }
            if(op.Code==Op.AuraMana)
            {
                if(Targets(c).FirstOrDefault(o=>side.Find(o.Id)!=null) is {} forest)
                    yield return new(c.Id,23,"Enchanter une Forest pour produire davantage de mana.",forest.Id);
                continue;
            }
            if(op.Code==Op.Suppress)
            {
                if(attack.Count>0 && Step is DuelStep.Attack or DuelStep.Block && enemy.In(Field).Any(Creature))
                    yield return new(c.Id,30,"Neutraliser les créatures adverses au combat.",foe);
                continue;
            }
            if(NeedsTarget(c))
            {
                foreach(var target in Targets(c))
                {
                    if(enemy.Find(target.Id) is not {Zone:Field} unit ||
                        op.Code!=Op.Exile && Has(unit,"Indestructible")) continue;
                    yield return new(c.Id,30+Threat(unit),"Retirer une menace visible avant le combat.",unit.Id);
                }
                continue;
            }
            if(opposingTurn || stack.Count!=0) continue;
            if(script.Instructions.Any(i=>i.Plan!=null))
                yield return new(c.Id,12+Threat(c)+script.Instructions.Where(i=>i.Plan!=null).Sum(i=>PlanValue(i.Plan!,human:human)),
                    "Déployer les capacités reconnues et leurs synergies.");
            else if((human?trainingProfile!:Strategy).Sacrifice && (Can(c,Op.Grow) || Listens(c,Signal.Sacrifice) || Can(c,Op.Feeder)))
                yield return new(c.Id,27,"Associer un sacrifice à la pioche ou aux counters.");
            else if(Can(c,Op.Recover))
                yield return new(c.Id,24,"Développer les options de jeu.");
            else if(Can(c,Op.Mana) || Can(c,Op.Petal) || Can(c,Op.OpposingMana)) yield return new(c.Id,22,"Développer le mana disponible.");
            else if(Creature(c)) yield return new(c.Id,5+Threat(c)+(Has(c,"Haste")?3:0),"Développer le champ de bataille.");
            else if(!r.Spell) yield return new(c.Id,2,"Déployer un permanent.");
        }
    }
    public string? ForecastBot()
    {
        var legal=BotLines().Take(256).OrderByDescending(l=>l.Score).ToArray();
        var line=LearnedOpponent?PickFor(Bot,DuelPolicy.Trained(),legal):legal.FirstOrDefault();
        return line==null?null:PlayableBy(Bot,line.Card)?.Copy.Name;
    }
    bool PlayLine(PracticeTable side,TrainingAgent.Line best)
    {
        if(PlayableBy(side,best.Card) is {} c)
        {
            var extras=best.Targets==null?ExtraCosts(side,c):new CastExtras(Targets:best.Targets);
            if(Can(c,Op.ChooseBasic))
            {
                var colors=string.Concat(side.In(Field).Select(p=>Rules(p)?.Produces));
                var need=string.Concat(CastCandidates(side).Select(p=>Rules(p)?.Cost));
                var color="WUBRG".MaxBy(k=>need.Count(n=>n==k)*(colors.Contains(k)?1:4));
                extras=new(BasicType:BasicTypes["WUBRG".IndexOf(color)]);
            }
            if(Can(c,Op.CopyCost))
            {
                var steps=SpellEffect(c).Plan!.Steps;
                int loss=steps.Where(e=>e.Kind==EffectKind.Lose && !e.Opposing).Sum(e=>e.Amount);
                int draw=steps.Where(e=>e.Kind==EffectKind.Draw && !e.Opposing).Sum(e=>e.Amount);
                int budget=Math.Min(loss>0?(side.Life-1)/loss-1:int.MaxValue,draw>0?side.Remaining/draw-1:int.MaxValue);
                var fodder=side.In(Field).Where(p=>Creature(p) && !p.Commander &&
                    (p.Token || stack.Any(i=>i.Human!=(side==You) && i.Target==p.Id))).Take(Math.Max(0,budget)).Select(p=>p.Id).ToArray();
                if(SpellPayment(side,c,null,false,0,null,new(Sacrifices:fodder))!=null) extras=new(Sacrifices:fodder);
            }
            var result=Play(side,c,0,0,best.Target,null,Can(c,Op.Shock) && side.Life>8,best.Reason,FreeCast(side,c),best.Sacrifice,best.Mode,best.Variable,extras);
            return result=="" || Choice==Decision.Assistance;
        }
        return false;
    }
    bool BotAction()
    {
        if(SplitLocked || stack.LastOrDefault() is {Human:false} && !PendingGoal(Bot)) return false;
        if(TryComplete(Bot)) return true;
        if(MainWindow(Bot))
        {
            foreach(var permanent in Bot.In(Field))
            {
                if(permanent.Prepared)
                    for(int x=Resources(false);x>0;x--)
                        if(PreparedCost(Bot,permanent,x) is {} plan && plan.LifeLoss<Bot.Life)
                            return CastPrepared(Bot,permanent.Id,x)=="";
                if(permanent.LoyaltyTurn==turn || permanent.Loyalty<=0) continue;
                foreach(var ability in LoyaltyOptions(permanent).Where(a=>a.LoyaltyDelta+permanent.Loyalty>=0)
                    .OrderBy(a=>a.LoyaltyDelta))
                {
                    var target=ability.Code==Op.LoyaltyDestroy?LoyaltyTargets(permanent,ability)
                        .Where(p=>You.Find(p.Id)!=null && !Has(p,"Indestructible")).MaxBy(Threat):null;
                    if(ability.Code==Op.LoyaltyDestroy && target==null) continue;
                    return ActivateLoyalty(Bot,permanent.Id,ability,target?.Id)=="";
                }
            }
        }
        // Answer a hostile target before it resolves. Non-target effects bypass this check.
        if(stack.LastOrDefault() is {Human:true,Target:Guid id} threat && Bot.Find(id) is {Zone:Field} victimCard &&
            threat.Effect.Plan?.Steps.Any(e=>e.Target!=Aim.None && e.Kind is EffectKind.Destroy or EffectKind.Exile or EffectKind.Damage)==true &&
            CanTarget(You,victimCard))
        {
            foreach(var (source,ability) in Activations(Bot))
            {
                var p=ability.Plan!;
                if(p.Steps.Any(e=>e.Kind==EffectKind.Regenerate) && victimCard.Regeneration==0 &&
                    !threat.Effect.Plan.Steps.Any(e=>e.Kind==EffectKind.Exile) &&
                    (p.Target==Aim.None?id==source.Id:ProgramTargets(false,p).Any(o=>o.Id==id)) &&
                    CanActivatePlan(Bot,source,ability,out var shield) && shield!.LifeLoss+p.Cost!.Life<Bot.Life)
                    return ActivatePlan(Bot,source.Id,ability,p.Target==Aim.None?null:id)=="";
                if(p.Cost!.Sacrifice || !p.Steps.Any(e=>e.Kind==EffectKind.GrantTurn &&
                    (e.Recipient!=Recipient.Source || id==source.Id) &&
                    e.Keyword.Split(',').Any(k=>k is "hexproof" or "shroud" || k=="indestructible" &&
                        !Has(victimCard,"Indestructible") && !threat.Effect.Plan.Steps.Any(e=>e.Kind==EffectKind.Exile)))) continue;
                if(p.Target!=Aim.None && !ProgramTargets(false,p).Any(o=>o.Id==id)) continue;
                var offering=Offerings(Bot,source,ability).Where(c=>c.Id!=id && !c.Commander).MinBy(Threat);
                if(p.Cost.Offering!=null && offering==null) continue;
                if(CanActivatePlan(Bot,source,ability,out var payment,offering?.Id) && payment!.LifeLoss+p.Cost.Life<Bot.Life)
                    return ActivatePlan(Bot,source.Id,ability,p.Target==Aim.None?null:id,offering?.Id)=="";
            }
        }
        if(Bot.In(Field).FirstOrDefault(p=>Can(p,Op.Crypt) && !p.Tapped && !Sick(p)) is {} crypt &&
            (ZoneGrants(You).Any(g=>g.Source.Zone==Graveyard) || stack.Any(i=>i.Human && i.Effect.Code is Op.BackTapped or Op.LandReturn or Op.UpkeepReturn or Op.Recover)))
            return ExileGraveyard(Bot,crypt.Id,true)=="";
        if(ChoosePlay(out var best)) return true;
        if(best!=null) return PlayLine(Bot,best);
        var army=Bot.In(Field).Where(Creature).ToArray();
        if(army.FirstOrDefault(p=>Can(p,Op.Steep)) is {} steep && Payment(Bot,steep,ability:true,activation:"{1}")!=null &&
            army.FirstOrDefault(p=>p.Id!=steep.Id && !p.Commander &&
                (stack.Any(i=>i.Human && i.Target==p.Id && (i.Effect.Code is Op.Destroy or Op.Exile || i.Effect.Plan?.Steps.Any(e=>e.Kind is EffectKind.Destroy or EffectKind.Exile)==true)) ||
                !HumanTurn && Step==DuelStep.Main && stack.Count==0 && p.Kind==TokenKind.Pest && army.Any(r=>HasEffect(r,EffectKind.ExtraLife)))) is {} victim)
            return Activate(Bot,victim.Id,null,steep.Id)=="";
        if(HumanTurn || stack.Count>0 || Step!=DuelStep.Main) return false;
        if(BotActivate()) return true;
        foreach(var cInGrave in Bot.In(Graveyard))
            if(Abilities(cInGrave).Any(a=>a.Code==Op.BackTapped && Payment(Bot,cInGrave,ability:true,activation:a.Activation)!=null))
                return ReturnTapped(Bot,cInGrave.Id)=="";
        if(army.FirstOrDefault(p=>Can(p,Op.Grow) && !p.Tapped && !Sick(p)) is {} dina &&
            army.Where(p=>p.Id!=dina.Id && !p.Commander && (p.Token || Bot.Life<10)).MaxBy(Power) is {} food &&
            Payment(Bot,dina,ability:true)!=null)
            return Activate(Bot,food.Id,army.Where(p=>p.Id!=food.Id && CanTarget(Bot,p,dina)).MaxBy(Threat)?.Id,dina.Id)=="";
        return false;
    }
}
