using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    public bool Ready(PlayCard c)=>c.Zone==Field && Creature(c) && !c.Tapped && !Sick(c) && !Has(c,"Defender");
    static readonly string[] BasicTypes=["Plains","Island","Swamp","Mountain","Forest"];
    bool AllowsBlock(PlayCard card,PlayCard other,bool attacker)=>StaticEffects(card)
        .Where(e=>e.Kind==EffectKind.BlockRestriction && e.Opposing==attacker).All(e=>Has(other,e.Keyword));
    bool CanBlock(PlayCard d,PlayCard a)=>d.Zone==Field && Creature(d) && !d.Tapped && !Has(d,"can't block") && !Has(d,"Decayed") &&
        !BasicTypes.Any(land=>Has(a,land+"walk") && ControlsType(Controller(d),land)) &&
        (!Has(a,"Horsemanship") || Has(d,"Horsemanship")) && AllowsBlock(d,a,false) && AllowsBlock(a,d,true) &&
        (!Has(a,"Flying") || Has(d,"Flying") || Has(d,"Reach")) &&
        !ProtectedFrom(a,d) && !Has(a,"can't be blocked");
    // The attacked object is fixed at declaration. Damage never spills onto its controller.
    Dictionary<Guid,(Guid Id,int Instance)> attackedWalkers=[];
    public PlayCard[] DefendingWalkers=>Side(!HumanTurn).In(Field).Where(p=>p.Loyalty>0).ToArray();
    PlayCard? AttackedWalker(Guid id)=>attackedWalkers.TryGetValue(id,out var target) &&
        Side(!HumanTurn).Find(target.Id) is {Zone:Field,Loyalty:>0} c && c.Instance==target.Instance?c:null;
    public string ToggleAttack(PlayCard c,Guid? walker=null)
    {
        if(!declaring || Step!=DuelStep.Attack || You.Find(c.Id) is not {} a || !Ready(a))
            return Refuse("NotReady","508.1a · 302.6");
        if(walker!=null && DefendingWalkers.All(w=>w.Id!=walker)) return Refuse("Cannot","508.1b");
        attackedWalkers.Remove(a.Id);
        if(!attack.Remove(a.Id))
        {
            attack.Add(a.Id);
            if(walker is Guid id) attackedWalkers[a.Id]=(id,Find(id)!.Instance);
        }
        return "";
    }
    public string Block(Guid attacker,PlayCard blocker)
    {
        if(!declaring || Step!=DuelStep.Block || !attack.Contains(attacker) || Bot.Find(attacker) is not {} a ||
            You.Find(blocker.Id) is not {} d || !CanBlock(d,a)) return Refuse("BadBlock","509.1a");
        if(blocks.GetValueOrDefault(d.Id)==attacker) blocks.Remove(d.Id);
        else blocks[d.Id]=attacker;
        return "";
    }
    bool Lethal(PlayCard from,PlayCard to)=>!ProtectedFrom(to,from) && Power(from)>0 && (Has(from,"Deathtouch") || Power(from)>=Health(to));
    void AutoAttack()
    {
        var army=Active.In(Field).Where(c=>Ready(c) && Power(c)>0).OrderByDescending(Threat).ToArray();
        var defense=Side(!HumanTurn).In(Field).Where(c=>Creature(c) && !c.Tapped).ToArray();
        foreach(var c in army)
        {
            bool bad=defense.Any(d=>CanBlock(d,c) && Lethal(d,c) && !Lethal(c,d));
            if(bad && army.Length<=defense.Length && Side(!HumanTurn).Life>Power(c)) continue;
            if(!Has(c,"Vigilance") && Active.Life<=defense.Sum(Power) && attack.Count==army.Length-1 &&
                army.Sum(Power)<Side(!HumanTurn).Life && defense.Length>0) continue;
            attack.Add(c.Id);
            if(Side(!HumanTurn).Life>army.Sum(Power) && DefendingWalkers.OrderByDescending(w=>w.Loyalty).FirstOrDefault(w=>
                w.Loyalty>attackedWalkers.Where(k=>k.Value.Id==w.Id).Sum(k=>Power(Active.Find(k.Key)!))) is {} walker)
                attackedWalkers[c.Id]=(walker.Id,walker.Instance);
        }
        if(army.Length>0 && attackedWalkers.Count==0 && !Side(!HumanTurn).In(Field).Any(p=>Can(p,Op.AttackTax)) &&
            (HumanTurn?firstPolicy:Ranking) is {} policy)
            RankAttack(army,defense,policy);
    }
    void AutoBlock()
    {
        var defenders=Side(!HumanTurn).In(Field).Where(c=>Creature(c) && !c.Tapped).ToList();
        foreach(var a in Active.In(Field).Where(c=>attack.Contains(c.Id)).OrderByDescending(Threat))
        {
            var options=defenders.Where(d=>CanBlock(d,a)).OrderByDescending(d=>!Lethal(a,d))
                .ThenByDescending(d=>Lethal(d,a)).ThenBy(Threat).ToArray();
            int count=Has(a,"Menace")?2:1;
            if(options.Length<count) continue;
            bool lethal=attack.Sum(id=>Power(Active.Find(id)!))>=Side(!HumanTurn).Life || CommanderDamage(a)+Power(a)>=21;
            if(count==1 && !Lethal(options[0],a) && options.Length>1 && Power(options[0])+Power(options[1])>=Health(a))
                count=2;
            if(count==1 && Lethal(a,options[0]) && !Lethal(options[0],a) && Side(!HumanTurn).Life>Power(a)+6 && !lethal) continue;
            foreach(var d in options.Take(count)){blocks[d.Id]=a.Id;defenders.Remove(d);}
        }
    }
    public bool CanAffordAttack=>AttackCost==0 || AttackPayment()!=null;
    public int AttackCost=>Side(!HumanTurn).In(Field).SelectMany(Abilities)
        .Where(i=>i.Code==Op.AttackTax).Sum(i=>i.Limit)*attack.Count(id=>!attackedWalkers.ContainsKey(id));
    PaymentPlan? AttackPayment()
    {
        int amount=AttackCost;
        if(amount==0) return null;
        // An attacker cannot be tapped to pay its own attack cost.
        var source=Active.Find(attack.First())!;
        return DirectPayment(Active,source,ability:true,activation:"{"+amount+"}",omit:attack);
    }
    void Declare()
    {
        if(!HumanTurn)
            while(AttackCost>0 && (AttackPayment() is not {} plan || plan.LifeLoss>=Bot.Life))
                attack.Remove(attack.Where(id=>!attackedWalkers.ContainsKey(id)).MinBy(id=>Power(Bot.Find(id)!)));
        if(AttackPayment() is {} cost)
        {
            Spend(Active,cost);
            Trace(Who(HumanTurn)+" · coût d’attaque · "+cost.Explanation,"508.1g · 508.1j");
        }
        if(attack.Count>0) Trigger(Active,Op.AttackPrepare);
        foreach(var id in attack)
        {
            var a=Active.Find(id)!;
            Emit(Signal.Attack,Active,a);
            if(Has(a,"Decayed")) Push(new(HumanTurn,a,new(Op.DecayedAttack,"Decayed")));
            if(attack.Count==1) Emit(Signal.AttackAlone,Active,a);
            if(!Has(a,"Vigilance")) Active.Change(id,tap:true);
        }
        Trace(Who(HumanTurn)+" · "+attack.Count+" attaquant(s) → "+Who(!HumanTurn),"508.1f",
            string.Join(", ",attack.Select(id=>Active.Find(id)!.Copy.Name+" → "+(AttackedWalker(id)?.Copy.Name??Who(!HumanTurn)))));
    }
    void ConfirmBlocks()
    {
        foreach(var (defender,attacker) in blocks)
        {
            if(Find(attacker) is {} a && Find(defender) is {} d)
            {
                if(blocked.Add(attacker))
                {
                    Emit(Signal.Blocked,Active,a);
                    Emit(Signal.Engaged,Active,a);
                }
                Emit(Signal.Block,Side(!HumanTurn),d);
                Emit(Signal.Engaged,Side(!HumanTurn),d);
                Trace(d.Copy.Name+" bloque "+a.Copy.Name,"509.1a");
            }
        }
    }
    bool HasInitiative()=>attack.Concat(blocks.Keys).Any(id=>Find(id) is {Zone:Field} c && (Has(c,"First strike") || Has(c,"Double strike")));
    public string Forecast=>string.Join("  ·  ",attack.Select((id,i)=>
    {
        var a=Find(id)!;
        var ds=Defenders(a);
        int face=ds.Length==0 && !blocked.Contains(id)?Power(a):Has(a,"Trample")?Math.Max(0,Power(a)-ds.Sum(d=>Required(a,d))):0;
        return $"#{i+1} {a.Copy.Name.Split(',')[0]} → {AttackedWalker(id)?.Copy.Name??Who(!HumanTurn)} ≈ {face} ({ds.Length} bloc.)";
    }));
    PlayCard[] Defenders(PlayCard a)=>blocks.Where(b=>b.Value==a.Id).Select(b=>Find(b.Key)).OfType<PlayCard>().Where(d=>d.Zone==Field).ToArray();
    int Required(PlayCard a,PlayCard d)=>Math.Min(Has(a,"Deathtouch")?1:int.MaxValue,Math.Max(0,Health(d)-wounds.GetValueOrDefault(d.Id)));
    void Wound(Guid id,int n)=>wounds[id]=wounds.GetValueOrDefault(id)+n;
    // CR 701.19. Only destruction consumes a shield, never sacrifice, exile or zero toughness.
    bool Regenerate(PlayCard unit)
    {
        if(Controller(unit).Find(unit.Id) is not {Zone:Field,Regeneration:>0} current) return false;
        Controller(current).Mark(current.Id,p=>p with {Regeneration=p.Regeneration-1,Tapped=true});
        wounds.Remove(unit.Id);attack.Remove(unit.Id);blocks.Remove(unit.Id);
        Trace(unit.Copy.Name+" · Regenerate · Tap · retrait du combat","701.19");
        return true;
    }
    void Deaths(HashSet<Guid>? lethal=null)
    {
        while(true)
        {
            var witnesses=Observers().ToArray();
            var dying=witnesses.Where(Creature).Where(c=>Health(c)<=0 || !Has(c,"Indestructible") &&
                (lethal?.Contains(c.Id)==true || wounds.GetValueOrDefault(c.Id)>=Health(c)) && !Regenerate(c)).ToArray();
            foreach(var unit in witnesses.Where(c=>c.MinusCounters>0 && c.Counters>0 && !dying.Contains(c)))
            {
                int pairs=Math.Min(unit.MinusCounters,unit.Counters);
                Controller(unit).Mark(unit.Id,c=>c with {Counters=c.Counters-pairs,MinusCounters=c.MinusCounters-pairs});
            }
            var invalid=witnesses.Where(c=>c.Attached!=null && !AttachedForest(c) ||
                Rules(c)?.Loyalty!=null && c.Loyalty<=0).ToArray();
            if(dying.Length==0 && invalid.Length==0) return;
            dying=[..dying.Union(invalid)];
            // CR 603.10a. All look-back triggers must see the same battlefield,
            // including counts in intervening conditions, even when several tokens die.
            foreach(var c in dying) Leaving(Controller(c),c,witnesses,false,false);
            foreach(var c in dying) Depart(Controller(c),c,false,false);
            lethal=null;
        }
    }
    void CombatDamage(bool first)
    {
        var other=Side(!HumanTurn);
        HashSet<Guid> lethal=[];
        // CR 510.4 remembers who had first/double strike as the first damage step began.
        // Losing Valor between the two steps must not let that creature hit twice.
        if(first) firstStrikers=attack.Concat(blocks.Keys)
            .Where(id=>Find(id) is {Zone:Field} card && (Has(card,"First strike") || Has(card,"Double strike"))).ToHashSet();
        bool Strikes(PlayCard c)=>first?firstStrikers.Contains(c.Id):!firstStrikers.Contains(c.Id) || Has(c,"Double strike");
        void Hit(PlayCard source,PlayCard target,int n)
        {
            if(n<=0) return;
            Wound(target.Id,n);
            if(Has(source,"Deathtouch")) lethal.Add(target.Id);
            Trace(source.Copy.Name+" → "+target.Copy.Name+" · "+n+" blessures","510.1c · 510.4");
        }
        int total=0;
        bool commanderHit=false;
        foreach(var id in attack)
        {
            if(Active.Find(id) is not {Zone:Field} a) continue;
            var ds=Defenders(a);
            int remaining=Strikes(a)?Power(a):0;
            int dealt=0;
            foreach(var d in ds)
            {
                int n=d==ds[^1] && !Has(a,"Trample")?remaining:Math.Min(remaining,Required(a,d));
                remaining-=n;
                if(!ProtectedFrom(d,a)){Hit(a,d,n);dealt+=n;}
                if(!Strikes(d) || ProtectedFrom(a,d)) continue;
                Hit(d,a,Power(d));
                if(Has(d,"Lifelink")) Gain(other,Power(d));
            }
            int face=!blocked.Contains(id) || Has(a,"Trample")?remaining:0;
            if(attackedWalkers.ContainsKey(id))
            {
                if(AttackedWalker(id) is {} walker && face>0)
                {
                    other.Mark(walker.Id,p=>p with {Loyalty=Math.Max(0,p.Loyalty-face)});
                    Trace(a.Copy.Name+" → "+walker.Copy.Name+" · −"+face+" Loyalty","306.8");
                    dealt+=face;
                }
                face=0;
            }
            if(Has(a,"Lifelink")) Gain(Active,face+dealt);
            if(face>0 && blocked.Contains(id) && Has(a,"Trample"))
                Trace(a.Copy.Name+" · Trample → "+face+" blessures","702.19b · 611.3a",GrantDetail(a,"Trample"));
            if(a.Commander && face>0) {damage[id]=CommanderDamage(a)+face;commanderHit=true;}
            if(face>0)
            {
                Emit(Signal.HitPlayer,Active,a,face);
                foreach(var trigger in delayed.Where(d=>d.Target==a.Id && d.TargetInstance==a.Instance))
                    Push(trigger with {Key=Guid.NewGuid()});
                foreach(var emblem in emblems.Where(e=>e.Human==HumanTurn))
                    Push(emblem with {Key=Guid.NewGuid(),Target=HumanTurn?Rival:Self});
            }
            total+=face;
        }
        Lose(other,total);
        Trace(Who(!HumanTurn)+" subit "+total+" blessures","510.1 · 510.2"+(commanderHit?" · 903.10a":"")+(other.Life<=0?" · 704.5a":""));
        Deaths(lethal);Check();
    }
}
