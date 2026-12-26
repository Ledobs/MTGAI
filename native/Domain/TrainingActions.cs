using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    public static readonly Guid Self=new("00000000-0000-0000-0000-000000000001");
    public static readonly Guid Rival=new("00000000-0000-0000-0000-000000000002");
    public record TargetOption(Guid Id,string Name);
    Instruction SpellEffect(PlayCard c)=>Program(c.Copy.Name)?.Instructions.FirstOrDefault(i=>
        i.Code is Op.Draw or Op.Ritual or Op.Destroy or Op.Exile or Op.Counter or Op.Bolt)??new(Op.Keyword,Rules(c)?.Text??"");
    public bool NeedsTarget(PlayCard c)=>SpellEffect(c).Code is Op.Destroy or Op.Exile or Op.Counter or Op.Bolt;
    public TargetOption[] Targets(PlayCard c)
    {
        var op=SpellEffect(c);
        if(op.Code==Op.Counter) return stack.Where(i=>i.Spell && (!op.Clause.Contains("noncreature") || !Creature(i.Source))).Select(i=>new TargetOption(i.Source.Id,i.Source.Copy.Name)).ToArray();
        List<TargetOption> result=[];
        if(op.Code==Op.Bolt) {result.Add(new(Self,"Toi"));result.Add(new(Rival,"IA"));}
        foreach(var t in new[]{You,Bot})
            foreach(var p in t.In(Field))
            {
                string type=Rules(p)?.Type??"";
                if(op.Clause.Contains("nonland permanent") && !IsLand(p) || op.Code==Op.Bolt && Creature(p) || op.Clause.Contains("target permanent") ||
                    op.Clause.Contains("creature") && Creature(p) || op.Clause.Contains("enchantment") && type.Contains("Enchantment")
                    || op.Clause.Contains("artifact") && type.Contains("Artifact"))
                    result.Add(new(p.Id,Who(t==You)+" · "+p.Copy.Name));
            }
        return result.ToArray();
    }
    bool Instant(PlayCard c)=>Rules(c)?.Type.Split(" // ")[0].Contains("Instant")==true || Has(c,"Flash");
    string Validate(PracticeTable t,PlayCard c,out PaymentPlan? plan,Guid[]? selected=null,bool alternative=false)
    {
        plan=null;
        if(!Priority || c.Zone is not (Hand or Command) || Rules(c) is not {} r) return "MainOnly";
        if(!Instant(c) && (Active!=t || Step is not (DuelStep.Main or DuelStep.Second) || stack.Count!=0)) return "MainOnly";
        if(alternative && !FreeCast(t,c)) return "Cannot";
        if(IsLand(c)) return c.Zone!=Hand?"Cannot":playedLand?"LandUsed":"";
        if(r.Cost=="") return "NoCost";
        if(Format=="duel" && c.Zone==Command && casts.Keys.Any(id=>id!=c.Id && t.Find(id)!=null)) return "Cannot";
        plan=Payment(t,c,selected,alternative:alternative);
        return plan==null?"NeedMana":"";
    }
    bool CanRespond()=>You.In(Hand).Concat(You.In(Command)).Any(c=>Instant(c) && Validate(You,c,out _,alternative:FreeCast(You,c))==""
        && (!NeedsTarget(c) || Targets(c).Length>0)) ||
        You.In(Field).Any(c=>Can(c,Op.Feeder) || Can(c,Op.Grow) && !c.Tapped && !Sick(c) &&
            You.In(Field).Count(Creature)>1 && Payment(You,c,ability:true)!=null);
    public string Cast(PlayCard c,double x,double y,bool tapped=false,Guid? target=null,Guid[]? sources=null,bool shock=false,bool alternative=false,Guid? sacrifice=null)
    {
        if(Step==DuelStep.Opening && Owed>0) return Bottom(c);
        if(Choice==Decision.Discard) return Discard(c.Id);
        if(tapped || !double.IsFinite(x) || !double.IsFinite(y) || You.Find(c.Id) is not {} actual) return Refuse("Cannot","601.2");
        return Play(You,actual,x,y,target,sources,shock,alternative:alternative,sacrifice:sacrifice);
    }
    string Play(PracticeTable owner,PlayCard c,double x,double y,Guid? target,Guid[]? selected,bool shock,string tactic="",bool alternative=false,Guid? sacrifice=null)
    {
        bool human=owner==You;
        var issue=Validate(owner,c,out var plan,selected,alternative);
        string rule=c.Zone==Command?"903.8 · 702.124d · 601.2f · 601.2h":IsLand(c)?"305.1":"601.2f · 601.2h";
        if(issue!="") return Refuse(issue,issue=="NoCost"?"118.6":issue=="MainOnly"?"117.1a · 117.3":rule,
            c.Copy.Name+" · "+Price(c)+" · "+Resources(human)+" mana disponible(s)");
        if(NeedsTarget(c) && !Targets(c).Any(t=>t.Id==target)) return Refuse("Cannot","601.2c","Cible illégale ou manquante.");
        if(Can(c,Op.Tribute) && (sacrifice is not Guid sid || owner.Find(sid) is not {Zone:Field} food || !Creature(food)))
            return Refuse("Cannot","601.2h","Une créature doit être sacrifiée.");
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
        drawn.Remove(c.Id);
        Note(human?"YouPlay":"BotPlay",c.Copy.Name);
        if(script.Has(Op.Unknown)) Trace("Assisté · à traiter manuellement · "+c.Copy.Name,oracle:script.Missing);
        if(IsLand(c))
        {
            playedLand=true;
            if(shock) owner.Adjust(-2);
            owner.Move(c.Id,Field,x,y,tapped:Can(c,Op.Tapped) || Can(c,Op.Shock) && !shock);
            fresh.Add(c.Id);
            Trace(Who(human)+" · terrain · "+c.Copy.Name+(shock?" · 2 PV payés":""),rule,"Main → champ de bataille",script.Version,tactic);
            Check();
        }
        else
        {
            Spend(owner,plan!);
            if(c.Zone==Command) casts[c.Id]=casts.GetValueOrDefault(c.Id)+1;
            var targetName=target==null?"":" → "+Targets(c).First(t=>t.Id==target).Name;
            Trace(Who(human)+" · "+c.Copy.Name+" "+plan!.Cost+targetName,
                rule+(alternative?" · coût alternatif":plan.Cost=="{0}"?" · 107.4d · 118.5a":""),(c.Zone==Command?"Commandement":"Main")+" → pile · "+plan.Explanation,script.Version,tactic);
            owner.Move(c.Id,PlayZone.Stack);
            stack.Add(new(human,c,SpellEffect(c),target,true,x,y));
            if(Can(c,Op.Tribute))
            {
                Leave(owner,owner.Find(sacrifice!.Value)!,sacrifice:true);
                if(human) PendingTriggers();
            }
        }
        return "";
    }

    void ResolveTop()
    {
        var item=stack[^1];
        var c=item.Source;
        var t=Side(item.Human);
        var other=Side(!item.Human);
        if(item.Effect.Code==Op.Library)
        {
            if(item.Human) Choice=Decision.Library;else LibraryStart(true);
            return;
        }
        bool legal=item.Target==null || (item.Spell?Targets(c).Any(x=>x.Id==item.Target):
            item.Effect.Code==Op.Artist || t.Find(item.Target.Value)?.Zone==Field);
        stack.RemoveAt(stack.Count-1);
        if(item.Spell)
        {
            if(!legal || Rules(c)!.Spell) ToGrave(t,c);
            else
            {
                t.Move(c.Id,Field,item.X,item.Y,tapped:Can(c,Op.Tapped));
                fresh.Add(c.Id);
            }
        }
        if(!legal){Trace(c.Copy.Name+" · cible devenue illégale","608.2b");return;}
        Trace("Résolution"+(Program(c.Copy.Name)?.Has(Op.Unknown)==true?" assistée":"")+" · "+c.Copy.Name,
            "608.2 · 117.3b",oracle:item.Effect.Clause);
        var id=item.Target??Guid.Empty;
        switch(item.Effect.Code)
        {
            case Op.Ritual:
                string mana=string.Concat(item.Effect.Clause.Where(k=>k is 'B' or 'R'));
                if(item.Human) humanPool+=mana;else botPool+=mana;
                Trace(Who(item.Human)+" · réserve +"+mana,"106.4",oracle:item.Effect.Clause);
                break;
            case Op.Draw:
                for(int i=0;i<item.Effect.Amount && Step!=DuelStep.Result;i++) DrawOne(t);
                break;
            case Op.SacrificeDraw: DrawOne(t);break;
            case Op.UpkeepDraw: DrawOne(t);t.Adjust(-1);break;
            case Op.UpkeepDamage: other.Adjust(-1);Gain(t,1);break;
            case Op.Faerie:
                t.Adjust(-1);t.CreateToken("Faerie Rogue 1/1",.5,.45);fresh.Add(t.In(Field)[^1].Id);break;
            case Op.Death: other.Adjust(-1);Gain(t,1);break;
            case Op.Artist: Side(id==Self).Adjust(-1);Gain(t,1);break;
            case Op.Drain: other.Adjust(-1);break;
            case Op.Feeder: t.Change(c.Id,counters:1);break;
            case Op.Grow:
                Gain(t,item.Amount);t.Change(id,counters:item.Amount);
                Trace(t.Find(id)!.Copy.Name+" · +"+item.Amount+" marqueur(s)","608.2",oracle:item.Effect.Clause);
                break;
            case Op.Destroy: case Op.Exile:
                var victim=Find(id)!;
                if(item.Effect.Code==Op.Exile || !Has(victim,"Indestructible"))
                    Leave(You.Find(id)!=null?You:Bot,victim,item.Effect.Code==Op.Exile);
                break;
            case Op.Bolt:
                if(id==Self || id==Rival) Side(id==Self).Adjust(-item.Effect.Amount);
                else {Wound(id,item.Effect.Amount);Deaths();}
                break;
            case Op.Counter:
                var spell=stack.Single(i=>i.Spell && i.Source.Id==id);
                stack.Remove(spell);ToGrave(Side(spell.Human),spell.Source);
                Trace("Contrecarré · "+spell.Source.Copy.Name,"608.2b");break;
        }
    }
    void Gain(PracticeTable t,int n)
    {
        if(n<=0) return;
        if(t==You) humanGain=true;else botGain=true;
        t.Adjust(n);Trace(Who(t==You)+" · +"+n+" PV","119");
        Trigger(t,Op.Drain);
    }
    void ToGrave(PracticeTable t,PlayCard c,bool exile=false)
    {
        t.Move(c.Id,exile?Exile:Graveyard);
        if(!c.Commander) return;
        if(t==You) returning.Add(c.Id);
        else {t.Move(c.Id,Command);Trace("IA · retour au commandement · "+c.Copy.Name,"903.9a");}
    }
    public void ReturnCommander(bool accept)
    {
        if(Choice!=Decision.Commander || PendingCommander is not {} c) return;
        Remember("le retour du commandant");
        returning.RemoveAt(0);
        if(accept) You.Move(c.Id,Command);
        Trace(c.Copy.Name+(accept?" · retour au commandement":" · laissé en place"),"903.9a");
        Choice=Decision.None;Pump();
    }
    void Leave(PracticeTable t,PlayCard c,bool exile=false,bool sacrifice=false,PlayCard[]? witnesses=null)
    {
        var before=witnesses??Active.In(Field).Concat(Side(!HumanTurn).In(Field)).ToArray();
        if(!exile && Creature(c))
        {
            foreach(var observer in before)
            {
                bool human=You.Find(observer.Id)!=null;
                bool same=human==(t==You);
                foreach(var op in Program(observer.Copy.Name)?.Instructions??[])
                    if(op.Code==Op.Artist || same && (op.Code==Op.Death ||
                        sacrifice && op.Code==Op.SacrificeDraw && drewFromSacrifice.Add(observer.Id)))
                        Push(new(human,observer,op,op.Code==Op.Artist && !human?Self:null));
            }
        }
        ToGrave(t,c,exile);
        fresh.Remove(c.Id);wounds.Remove(c.Id);drewFromSacrifice.Remove(c.Id);
        attack.Remove(c.Id);blocks.Remove(c.Id);
        Trace(c.Copy.Name+(exile?" → exil":" → cimetière")+(sacrifice?" · sacrifice":""),sacrifice?"701.21":"704.5");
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
        if(!Priority || owner.Find(victim) is not {Zone:Field} food || !Creature(food) ||
            ability==null || owner.Find(ability.Value) is not {Zone:Field} source)
            return Refuse("Cannot","701.21","Choisis une capacité qui autorise le sacrifice.");
        var op=Program(source.Copy.Name)?.Instructions.FirstOrDefault(i=>i.Code is Op.Grow or Op.Feeder);
        if(op==null) return Refuse("Cannot","602.2");
        PaymentPlan? cost=null;
        if(op.Code==Op.Grow)
        {
            if(source.Id==victim || source.Tapped || Sick(source)) return Refuse("NotReadyDina","302.6");
            if(target is not Guid id || owner.Find(id) is not {Zone:Field} gain || !Creature(gain)) return Refuse("Cannot","601.2c");
            cost=Payment(owner,source,ability:true);
            if(cost==null) return Refuse("NeedMana","601.2h");
        }
        if(owner==You) Remember("le sacrifice de "+food.Copy.Name,source.Id);else exposure++;
        if(cost!=null){Spend(owner,cost);owner.Change(source.Id,tap:true);}
        stack.Add(new(owner==You,source,op,op.Code==Op.Grow?target:null,Amount:Power(food)));
        Trace(source.Copy.Name+" · sacrifice de "+food.Copy.Name,"602.2 · 701.21",
            cost==null?"":cost.Explanation+" · engagement de Dina → "+owner.Find(target!.Value)!.Copy.Name,op.Clause);
        Leave(owner,food,sacrifice:true);botPassed=false;
        if(owner==You) PendingTriggers();
        return "";
    }
    void PendingTriggers()
    {
        if(returning.Count>0) Choice=Decision.Commander;
        else if(stack.Any(i=>i.Human && i.Effect.Code==Op.Artist && i.Target==null)) Choice=Decision.Artist;
    }
}
