using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    public static readonly Guid Self=new("00000000-0000-0000-0000-000000000001");
    public static readonly Guid Rival=new("00000000-0000-0000-0000-000000000002");
    public record TargetOption(Guid Id,string Name);
    Instruction SpellEffect(PlayCard c)=>Program(c.Copy.Name)?.Instructions.FirstOrDefault(TrainingOracle.IsSpellEffect)??new(Op.Keyword,Rules(c)?.Text??"");
    public bool NeedsTarget(PlayCard c,Instruction? mode=null)=>(mode??SpellEffect(c)).Plan is {Target:not Aim.None} || SpellEffect(c).Code is Op.Suppress or Op.AuraMana or Op.ExileGain or Op.Destroy or Op.Exile or Op.Counter or Op.CounterAbility or Op.PullExiled;
    public TargetOption[] Targets(PlayCard c,Instruction? mode=null)=>
        Targets(c,mode??SpellEffect(c),PlayableBy(You,c.Id)!=null && !Borrowed(Bot,c));
    TargetOption[] Targets(PlayCard c,Instruction op,bool human)
    {
        if(op.Code==Op.Suppress) return [new(Self,"Toi"),new(Rival,"IA")];
        if(op.Code==Op.AuraMana) return Observers().Where(p=>Forest(p) && CanTarget(Side(human),p,c))
            .Select(p=>new TargetOption(p.Id,Who(Controller(p)==You)+" · "+p.Copy.Name+" · "+(p.Tapped?"Tapped":"Untapped"))).ToArray();
        if(op.Plan is {} program) return ProgramTargets(human,program,c);
        if(op.Code==Op.PullExiled) return You.In(Exile).Concat(Bot.In(Exile))
            .Select(p=>new TargetOption(p.Id,Who(Controller(p)==You)+" · "+p.Copy.Name)).ToArray();
        if(op.Code==Op.CounterAbility) return stack.AsEnumerable().Reverse().Where(i=>!i.Spell)
            .Select(i=>new TargetOption(i.Key,i.Source.Copy.Name+" · "+EffectLabel(i))).ToArray();
        if(op.Counter is {} counter) return stack.AsEnumerable().Reverse()
            .Where(i=>i.Spell && i.Source.Id!=c.Id && counter.Accepts(Rules(i.Source)!.Type.Split(" // ")[0]))
            .Select(i=>new TargetOption(i.Source.Id,Who(i.Human)+" · "+i.Source.Copy.Name)).ToArray();
        if(op.Code is not (Op.Destroy or Op.Exile or Op.ExileGain)) return [];
        List<TargetOption> result=[];
        foreach(var t in new[]{You,Bot})
            foreach(var p in t.In(Field))
            {
                if(!CanTarget(Side(human),p,c)) continue;
                string type=p.EnchantmentOnly?"Enchantment":p.Definition?.CardType??Rules(p)?.Type??"";
                if(op.Clause.Contains("nonland permanent") && !IsLand(p) || op.Clause.Contains("target permanent") ||
                    op.Clause.Contains("creature") && Creature(p) || op.Clause.Contains("enchantment") && type.Contains("Enchantment")
                    || op.Clause.Contains("artifact") && type.Contains("Artifact"))
                    result.Add(new(p.Id,Who(t==You)+" · "+p.Copy.Name));
            }
        return result.ToArray();
    }
    public PlayCard[] GroupTargets(PracticeTable owner,PlayCard spell)
    {
        if(SpellEffect(spell).Plan?.Steps.FirstOrDefault() is not {Kind:EffectKind.DestroyMany} e) return [];
        var nouns=e.Keyword.Split(" and/or ").Select(t=>new MatchObject(t[..^1])).ToArray();
        return Observers().Where(p=>CanTarget(owner,p) && nouns.Any(f=>Matches(f,p,spell))).ToArray();
    }
    HashSet<bool> flashTurn=[];
    bool Instant(PracticeTable t,PlayCard c)=>!IsLand(c) && (flashTurn.Contains(t==You) || Rules(c)?.Type.Split(" // ")[0].Contains("Instant")==true || Has(c,"Flash"));
    string Validate(PracticeTable t,PlayCard c,out PaymentPlan? plan,Guid[]? selected=null,bool alternative=false,int variable=0,Guid? sacrifice=null,CastExtras? extras=null)
    {
        plan=null;
        if(!Priority || !CastFromZone(t,c) || Rules(c) is not {} r) return "MainOnly";
        if(!Instant(t,c) && (Active!=t || Step is not (DuelStep.Main or DuelStep.Second) || stack.Count!=0)) return "MainOnly";
        if(alternative && !FreeCast(t,c)) return "Cannot";
        if(IsLand(c)) return c.Zone!=Hand && !Borrowed(t,c)?"Cannot":playedLand?"LandUsed":"";
        if(SplitLocked) return "Cannot";
        if(r.Cost=="") return "NoCost";
        if(Format=="duel" && c.Zone==Command && casts.Keys.Any(id=>id!=c.Id && t.Find(id)!=null)) return "Cannot";
        plan=SpellPayment(t,c,selected,alternative,variable,sacrifice,extras);
        return plan==null?"NeedMana":"";
    }
    bool CanRespond()=>CastCandidates(You).Any(c=>Instant(You,c) && Validate(You,c,out _,alternative:FreeCast(You,c))==""
        && (SpellEffect(c).Plan is {Modal:true}?SpellModes(c).Any(m=>LegalMode(true,m)):!NeedsTarget(c) || Targets(c).Length>0)) ||
        Activations(You).Any(a=>CanActivatePlan(You,a.Source,a.Instruction,out _)) ||
        You.In(Graveyard).Any(c=>Abilities(c).Any(a=>a.Code==Op.BackTapped && Payment(You,c,ability:true,activation:a.Activation)!=null)) ||
        You.In(Field).Any(c=>Can(c,Op.Crypt) && !c.Tapped || Can(c,Op.Feeder) ||
            Can(c,Op.BlackDraw) && !c.Tapped && !Sick(c) && You.In(Field).Any(p=>p.Id!=c.Id && Creature(p) && Black(p)) || Can(c,Op.Market) && !c.Tapped && You.In(Field).Any(Creature) ||
            Can(c,Op.UntapLands) && You.Life>=10 && !untapUsed.Contains(c.Id) ||
            Can(c,Op.Steep) && You.In(Field).Count(Creature)>1 && Payment(You,c,ability:true,activation:"{1}")!=null ||
            Can(c,Op.Grow) && !c.Tapped && !Sick(c) &&
            You.In(Field).Count(Creature)>1 && Payment(You,c,ability:true)!=null);
    public string Cast(PlayCard c,double x,double y,bool tapped=false,Guid? target=null,Guid[]? sources=null,bool shock=false,bool alternative=false,Guid? sacrifice=null,Instruction? mode=null,int variable=0,CastExtras? extras=null)
    {
        if(Step==DuelStep.Opening && Owed>0) return Bottom(c);
        if(Choice==Decision.Discard) return Discard(c.Id);
        if(tapped || !double.IsFinite(x) || !double.IsFinite(y) || PlayableBy(You,c.Id) is not {} actual) return Refuse("Cannot","601.2");
        return Play(You,actual,x,y,target,sources,shock,alternative:alternative,sacrifice:sacrifice,mode:mode,variable:variable,extras:extras);
    }
    string Play(PracticeTable owner,PlayCard c,double x,double y,Guid? target,Guid[]? selected,bool shock,string tactic="",bool alternative=false,Guid? sacrifice=null,Instruction? mode=null,int variable=0,CastExtras? extras=null)
    {
        bool human=owner==You;
        if(DiscardOrLife(c)>0 && extras==null) return Refuse("Cannot","601.2b","Choisis Discard ou Pay life.");
        if(SplitLocked && !IsLand(c)) return Refuse("Cannot","702.61a","Split second · seules les mana abilities et actions spéciales permises restent disponibles.");
        var issue=Validate(owner,c,out var plan,selected,alternative,variable,sacrifice,extras);
        string rule=c.Zone==Command?"903.8 · 702.124d · 601.2f · 601.2h":IsLand(c)?"305.1":"601.2f · 601.2h";
        if(issue!="") return Refuse(issue,issue=="NoCost"?"118.6":issue=="MainOnly"?"117.1a · 117.3":rule,
            c.Copy.Name+" · "+Price(c)+" · "+Resources(human)+" mana disponible(s)");
        var effect=SpellEffect(c);
        if(effect.Plan is {Modal:true}?mode==null || !Variants(effect).Contains(mode):mode!=null)
            return Refuse("Cannot","601.2b","Choisis un mode légal avant le paiement.");
        if(NeedsTarget(c,mode) ? !Targets(c,mode).Any(t=>t.Id==target) : target!=null) return Refuse("Cannot","601.2c","Cible illégale ou manquante.");
        var ids=extras?.Targets??[];
        if(ids.Length>variable || ids.Distinct().Count()!=ids.Length ||
            ids.Length>0 && ids.Except(GroupTargets(owner,c).Select(p=>p.Id)).Any())
            return Refuse("Cannot","601.2c","Sélectionne au plus X cibles légales et distinctes.");
        var group=ids.Select(id=>Find(id)!).ToArray();
        if(Can(c,Op.Tribute) && (sacrifice is not Guid sid || !Sacrifices(owner,c).Any(v=>v.Id==sid)))
            return Refuse("Cannot","601.2h","Une créature doit être sacrifiée.");
        if(Can(c,Op.ChooseBasic) && !BasicTypes.Contains(extras?.BasicType)) return Refuse("Cannot","305.6","Choisis un type de terrain de base.");
        if(shock && (!Can(c,Op.Shock) || owner.Life<2)) return Refuse("Cannot","119.4");
        var script=Program(c.Copy.Name)!;
        if(script.Has(Op.Unknown) && !Assisted)
        {
            Problem=(human?c.Copy.Name+" · "+script.Missing:"IA · une action exige une capacité non prise en charge. Main privée.");
            if(!human) Choice=Decision.Assistance;
            return Refuse("Unsupported","",Problem);
        }
        if(human) Remember((IsLand(c)?"le terrain ":"le lancement de ")+c.Copy.Name,c.Id);
        else exposure++;
        botPassed=false;
        if(Borrowed(owner,c))
        {
            Side(!human).TransferTo(c.Id,owner);
            c=owner.Find(c.Id)!;
        }
        drawn.Remove((c.Id,c.Instance));
        Note(human?"YouPlay":"BotPlay",c.Copy.Name);
        if(script.Has(Op.Unknown)) Trace("Assisté · à traiter manuellement · "+c.Copy.Name,oracle:script.Missing);
        if(IsLand(c))
        {
            playedLand=true;
            if(shock) Lose(owner,2);
            owner.Move(c.Id,Field,x,y,tapped:EntersTapped(owner,c,shock));
            if(Can(c,Op.ChooseBasic))
            {
                var type=extras!.BasicType!;
                var face=Rules(c)! with {Type="Land — "+type,Produces="WUBRG"[Array.IndexOf(BasicTypes,type)].ToString()};
                owner.Mark(c.Id,p=>p with {SpellFace=face});
                Trace(c.Copy.Name+" · "+type,"305.6 · 614.12");
            }
            Entered(owner,owner.Find(c.Id)!);
            Review(c);
            if(human && Choice==Decision.None) PendingTriggers();
            Trace(Who(human)+" · terrain · "+c.Copy.Name+(shock?" · 2 PV payés":""),rule,"Hand → Battlefield",script.Version,tactic);
            Check();
        }
        else
        {
            // Lock the target before mana abilities can sacrifice it (CR 601.2c, 601.2g).
            var targetName=target==null?"":" → "+Targets(c,mode).First(t=>t.Id==target).Name;
            if(group.Length>0) targetName+=" → "+string.Join(", ",group.Select(p=>p.Copy.Name));
            var targetInstance=target is Guid chosen?Find(chosen)?.Instance:null;
            Spend(owner,plan!);
            if(Can(c,Op.LifeX)) Lose(owner,variable);
            if(extras?.PayLife==true) Lose(owner,DiscardOrLife(c));
            if(extras?.Discard is Guid discarded) DiscardOne(owner,owner.Find(discarded)!,false);
            if(c.Zone==Command) casts[c.Id]=casts.GetValueOrDefault(c.Id)+1;
            owner.Move(c.Id,PlayZone.Stack);
            stack.Add(new(human,c,mode??effect,target,true,x,y,
                Amount:Can(c,Op.Tribute)?Power(owner.Find(sacrifice!.Value)!):variable,
                TargetInstance:targetInstance,Offspring:extras?.Offspring==true){Group=[..group]});
            Trace(Who(human)+" · "+c.Copy.Name+" "+plan!.Cost+(mode==null?"":" · "+mode.Plan!.Summary())+targetName,
                rule+(alternative?" · coût alternatif":plan.Cost=="{0}"?" · 107.4d · 118.5a":""),(c.Zone==Command?"Command Zone":c.Zone.ToString())+" → Stack · "+plan.Explanation,
                Rules(c)?.FrontText??script.Version,tactic,stack[^1],human);
            if(extras?.Sacrifices is {Length:>0} victims)
            {
                SacrificeTogether(victims.Select(id=>(owner,owner.Find(id)!)).ToArray());
                var copy=Abilities(c).Single(a=>a.Code==Op.CopyCost);
                Push(new(human,c,copy with {Code=Op.CopyTrigger},Amount:victims.Length));
            }
            if(Can(c,Op.Tribute))
            {
                Leave(owner,owner.Find(sacrifice!.Value)!,sacrifice:true);
            }
            foreach(var chosenTarget in group) BecameTarget(owner,chosenTarget.Id);
            BecameTarget(owner,target);
            CastTriggers(owner,stack.Last(i=>i.Spell && i.Source.Id==c.Id));
            Check();if(human && Step!=DuelStep.Result) PendingTriggers();
        }
        return "";
    }

    void Review(PlayCard card)
    {
        if(!Assisted || Step==DuelStep.Result || Program(card.Copy.Name) is not {Missing.Length:>0} script) return;
        Problem=card.Copy.Name+" · "+script.Missing;
        Choice=Decision.Review;
        Trace("Vérification manuelle · "+card.Copy.Name,oracle:script.Missing);
    }
    public void Acknowledge()
    {
        if(Choice!=Decision.Review) return;
        Remember("la vérification Oracle");
        Choice=Decision.None;Problem="";
        PendingTriggers();
        Check();
    }
    void ResolveTop()
    {
        var item=stack[^1];
        var c=item.Source;
        var t=Side(item.Human);
        var other=Side(!item.Human);
        if(ResolveSpellCopy(item)) return;
        if(ResolveGraveCopy(item)) return;
        if(ResolveDuelEffect(item)) return;
        if(ResolveZoneAction(item)) return;
        if(item.Effect.Plan!=null){ResolveProgram(item);return;}
        if(item.Effect.Code==Op.Recover)
        {
            if(item.Target is not Guid chosen || t.Find(chosen) is not {Zone:Graveyard} card ||
                !Creature(card) || card.Instance!=item.TargetInstance)
            {
                stack.RemoveAt(stack.Count-1);
                Trace(c.Copy.Name+" · cible devenue illégale","608.2b");return;
            }
            if(item.Human) Choice=Decision.RecoverPay;
            else ReturnCard(t,item,Payment(t,c,ability:true,activation:"{B}"));
            return;
        }
        if(item.Effect.Code==Op.ReturnEnchantment)
        {
            stack.RemoveAt(stack.Count-1);
            if(t.Find(c.Id) is {Zone:Graveyard} dead && dead.Instance==c.Instance+1)
            {
                t.Move(c.Id,Field,c.X,c.Y,enchantmentOnly:true);
                Entered(t,t.Find(c.Id)!);
                Trace(c.Copy.Name+" · Graveyard → Battlefield · Enchantment","400.7 · 608.2",oracle:item.Effect.Clause);
            }
            else Trace(c.Copy.Name+" · carte absente du Graveyard","400.7");
            return;
        }
        bool legal=item.Target==null || (item.TargetInstance==null || Find(item.Target.Value)?.Instance==item.TargetInstance) && (item.Spell?Targets(c,item.Effect,item.Human).Any(x=>x.Id==item.Target):
            item.Effect.Code==Op.Artist || t.Find(item.Target.Value) is {Zone:Field} unit && Creature(unit) && CanTarget(t,unit,c));
        if(legal && item.Effect.Counter!=null){ResolveCounter(item);return;}
        stack.RemoveAt(stack.Count-1);
        if(item.Spell)
        {
            if(!legal || Rules(c)!.Spell)
            {
                if(!item.IsCopy) ToGrave(t,c);
            }
            else
            {
                if(item.IsCopy)
                {
                    t.CreateToken(c.Copy.Name,item.X,item.Y,c.Copy);
                    if(EntersTapped(t,c)) t.Change(t.In(Field)[^1].Id,tap:true);
                }
                else t.Move(c.Id,Field,item.X,item.Y,tapped:EntersTapped(t,c));
                var entered=item.IsCopy?t.In(Field)[^1]:t.Find(c.Id)!;
                Entered(t,entered,item.Amount);
                if(item.Offspring) Push(new(item.Human,entered,Abilities(entered).Single(a=>a.Code==Op.Offspring)));
            }
        }
        if(!legal){Trace(c.Copy.Name+" · cible devenue illégale","608.2b");return;}
        Trace("Résolution"+(Program(c.Copy.Name)?.Has(Op.Unknown)==true?" assistée":"")+" · "+c.Copy.Name,
            "608.2 · 117.3b",oracle:item.Effect.Clause);
        if(item.Spell) Review(c);
        var id=item.Target??Guid.Empty;
        switch(item.Effect.Code)
        {
            case Op.Offspring:
                int copies=ReplaceAmount(t,EffectKind.MultiplyTokens,1);
                var created=new List<PlayCard>();
                for(int i=0;i<copies;i++)
                {
                    var spot=OpenSpot(t);
                    t.CreateToken(c.Copy.Name,spot.X,spot.Y,c.Copy);
                    var token=t.In(Field)[^1];
                    t.Mark(token.Id,p=>p with {Offspring=true});
                    created.Add(t.Find(token.Id)!);
                }
                foreach(var token in created) Entered(t,token);
                break;
            case Op.DecayedAttack:
                endCombat.Add(new(item.Human,c,new(Op.DecayedSacrifice,item.Effect.Clause)));
                break;
            case Op.DecayedSacrifice:
                if(SameObject(t,c)) Leave(t,t.Find(c.Id)!,sacrifice:true);
                break;
            case Op.PullExiled: ToGrave(Controller(Find(id)!),Find(id)!);break;
            case Op.Ritual:
                string mana=string.Concat(item.Effect.Clause.Where(k=>k is 'B' or 'R'));
                if(item.Human) humanPool+=mana;else botPool+=mana;
                Trace(Who(item.Human)+" · Mana Pool +"+mana,"106.4",oracle:item.Effect.Clause);
                break;
            case Op.BlackDraw: DrawOne(t,item);break;
            case Op.UpkeepDamage: Lose(other,1);Gain(t,1);break;
            case Op.Steep:
                if(t.Find(c.Id) is {Zone:Field} current && current.Instance==c.Instance) t.Boost(c.Id,item.Amount);
                break;
            case Op.UntapLands:
                foreach(var land in t.In(Field).Where(p=>IsLand(p) && p.Tapped)) t.Change(land.Id,tap:true);
                break;
            case Op.Market:Gain(t,1);break;
            case Op.Devotion:
                int devotion=t.In(Field).Sum(p=>Rules(p)?.Cost.Count(ch=>ch=='B')??0);
                Lose(other,devotion);Gain(t,devotion);break;
            case Op.Artist: Lose(Side(id==Self),1);Gain(t,1);break;
            case Op.Feeder:
                if(t.Find(c.Id)?.Instance==c.Instance) AddCounters(c,1);
                break;
            case Op.Grow:
                Gain(t,item.Amount);AddCounters(t.Find(id)!,item.Amount);
                Trace(t.Find(id)!.Copy.Name+" · +"+item.Amount+" marqueur(s)","608.2",oracle:item.Effect.Clause);
                break;
            case Op.ExileGain:
                var unitToExile=Find(id)!;
                var controller=Controller(unitToExile);
                int gain=Power(unitToExile);
                Leave(controller,unitToExile,true);
                Gain(controller,gain);
                break;
            case Op.Destroy: case Op.Exile:
                var victim=Find(id)!;
                if(item.Effect.Code==Op.Exile || !Has(victim,"Indestructible") && !Regenerate(victim))
                    Leave(You.Find(id)!=null?You:Bot,victim,item.Effect.Code==Op.Exile);
                break;
            case Op.CounterAbility:
                var ability=stack.Single(i=>!i.Spell && i.Key==id);
                stack.Remove(ability);
                Trace("Counter ability · "+ability.Source.Copy.Name,"701.6",oracle:ability.Effect.Clause);break;
        }
    }
    void Gain(PracticeTable t,int n)
    {
        if(n<=0) return;
        n=ReplaceAmount(t,EffectKind.ExtraLife,n);
        if(n==0) return;
        if(t==You) humanGain=true;else botGain=true;
        t.Adjust(n);Trace(Who(t==You)+" · +"+n+" PV","119.9");
        Emit(Signal.Gain,t,amount:n);
        foreach(var c in t.In(Field))
            foreach(var op in Abilities(c).Where(a=>a.Code==Op.Recover)) Push(new(t==You,c,op,Amount:n));
    }
    void ToGrave(PracticeTable t,PlayCard c,bool exile=false)
    {
        if(t.Find(c.Id)?.Foreign==true)
        {
            var original=Side(t!=You);
            t.TransferTo(c.Id,original);
            t=original;
        }
        t.Move(c.Id,exile?Exile:Graveyard);
        if(!c.Commander) return;
        if(t==You) returning.Add(c.Id);
        else {t.Move(c.Id,Command);Trace("IA · retour en Command Zone · "+c.Copy.Name,"903.9a");}
    }
    public void ReturnCommander(bool accept)
    {
        if(Choice!=Decision.Commander || PendingCommander is not {} c) return;
        Remember("le retour du commandant");
        returning.RemoveAt(0);
        if(accept) You.Move(c.Id,Command);
        Trace(c.Copy.Name+(accept?" · retour en Command Zone":" · laissé en place"),"903.9a");
        Choice=Decision.None;Pump();
    }
    void Leave(PracticeTable t,PlayCard c,bool exile=false,bool sacrifice=false)
    {
        Leaving(t,c,Observers().ToArray(),exile,sacrifice);
        Depart(t,c,exile,sacrifice);
    }
    void Leaving(PracticeTable t,PlayCard c,PlayCard[] before,bool exile,bool sacrifice)
    {
        Emit(Signal.Leave,t,c,witnesses:before);
        if(sacrifice) Emit(Signal.Sacrifice,t,c,witnesses:before);
        if(!exile && Creature(c))
        {
            Emit(Signal.Die,t,c,witnesses:before);
            foreach(var observer in before)
            {
                bool human=You.Find(observer.Id)!=null;
                bool same=human==(t==You);
                foreach(var op in Abilities(observer))
                    if(op.Code==Op.Artist || same && observer.Id==c.Id && op.Code==Op.ReturnEnchantment)
                        Push(new(human,observer,op,op.Code==Op.Artist && !human?Self:null));
            }
        }
    }
    void Depart(PracticeTable t,PlayCard c,bool exile,bool sacrifice)
    {
        if(!exile && Creature(c))
        {
            if(t==You) humanEvents.Deaths++;else botEvents.Deaths++;
        }
        ToGrave(t,c,exile);
        untapUsed.Remove(c.Id);fresh.Remove(c.Id);wounds.Remove(c.Id);
        attack.Remove(c.Id);blocks.Remove(c.Id);
        Trace(c.Copy.Name+(exile?" → Exile":" → Graveyard")+(sacrifice?" · sacrifice":""),sacrifice?"701.21":"704.5");
    }
    public void ArtistTarget(bool yourself)
    {
        if(Choice!=Decision.Artist) return;
        Remember("la cible de Blood Artist");
        int i=stack.FindLastIndex(v=>v.Human && v.Effect.Code==Op.Artist && v.Target==null);
        stack[i]=stack[i] with {Target=yourself?Self:Rival};
        Trace("Blood Artist → "+Who(yourself),"603.3d");Choice=Decision.None;Pump();
    }
    public string Sacrifice(PracticeTable owner,Guid victim,Guid? target=null,Guid? ability=null)
    {
        if(owner!=You) return Refuse("Cannot","117.3");
        return Activate(owner,victim,target,ability);
    }
    string Activate(PracticeTable owner,Guid victim,Guid? target,Guid? ability)
    {
        if(!Priority || SplitLocked || owner.Find(victim) is not {Zone:Field} food || !Creature(food) ||
            ability==null || owner.Find(ability.Value) is not {Zone:Field} source)
            return Refuse("Cannot","701.21","Choisis une capacité qui autorise le sacrifice.");
        var op=Abilities(source).FirstOrDefault(i=>i.Code is Op.Grow or Op.Feeder or Op.Steep or Op.Market or Op.BlackDraw);
        if(op==null && Abilities(source).FirstOrDefault(a=>a.Plan?.Cost?.Offering!=null) is {} abilityPlan)
            return ActivatePlan(owner,source.Id,abilityPlan,target,victim);
        if(op==null) return Refuse("Cannot","602.2");
        PaymentPlan? cost=null;
        if(op.Code==Op.Grow)
        {
            if(source.Id==victim || source.Tapped || Sick(source)) return Refuse("NotReadyDina","302.6");
            if(target is not Guid id || owner.Find(id) is not {Zone:Field} gain || !Creature(gain) || !CanTarget(owner,gain,source)) return Refuse("Cannot","601.2c");
            cost=Payment(owner,source,ability:true,exclude:source.Id,reserved:victim);
            if(cost==null) return Refuse("NeedMana","601.2h");
        }
        if(op.Code==Op.BlackDraw && (source.Id==victim || source.Tapped || Sick(source) || !Black(food)))
            return Refuse("Cannot","602.2 · 302.6");
        if(op.Code==Op.Market && (source.Tapped || Sick(source))) return Refuse("Cannot","602.2");
        if(op.Code==Op.Steep)
        {
            if(source.Id==victim) return Refuse("Cannot","602.2");
            cost=Payment(owner,source,ability:true,activation:"{1}");
            if(cost==null) return Refuse("NeedMana","601.2h");
        }
        if(owner==You) Remember("le sacrifice de "+food.Copy.Name,source.Id);else exposure++;
        if(cost!=null) Spend(owner,cost);
        if(op.Code is Op.Grow or Op.Market or Op.BlackDraw) owner.Change(source.Id,tap:true);
        stack.Add(new(owner==You,source,op,op.Code==Op.Grow?target:null,Amount:Power(food),
            TargetInstance:op.Code==Op.Grow?owner.Find(target!.Value)!.Instance:null));
        if(op.Code==Op.Grow) BecameTarget(owner,target);
        Trace(source.Copy.Name+" · sacrifice de "+food.Copy.Name,"602.2 · 701.21",
            cost==null?"":cost.Explanation+(op.Code==Op.Grow?" · Tap Dina → "+owner.Find(target!.Value)!.Copy.Name:""),op.Clause);
        Leave(owner,food,sacrifice:true);botPassed=false;
        if(owner==You) PendingTriggers();
        return "";
    }
}
