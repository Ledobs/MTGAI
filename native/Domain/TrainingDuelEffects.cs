using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    // Delayed abilities and emblems survive the departure of their source.
    List<StackItem> delayed=[],emblems=[];
    public bool HasEmblem(bool human)=>emblems.Any(e=>e.Human==human);
    public bool SplitLocked=>stack.Any(s=>s.Spell && Can(s.Source,Op.SplitSecond));
    bool MainWindow(PracticeTable owner)=>Priority && owner==Active && Step is DuelStep.Main or DuelStep.Second && stack.Count==0;
    bool Forest(PlayCard c)=>c.Zone==Field && IsLand(c) &&
        (Rules(c)!.Type.Split(" // ")[0].Split(' ').Contains("Forest") || AllLandsHaveType(Op.AllForest));
    bool AttachedForest(PlayCard aura)=>aura.Attached is Guid id && Find(id) is {} land &&
        land.Instance==aura.AttachedInstance && Forest(land);
    public string AdditionalMana(PlayCard land)=>!IsLand(land)?"":string.Concat(Observers()
        .Where(a=>a.Attached==land.Id && a.AttachedInstance==land.Instance && !a.Silenced).Select(a=>a.ExtraMana));

    public string ChooseAuraColor(char color)
    {
        if(Choice!=Decision.AuraColor || !"WUBRG".Contains(color)) return Refuse("Cannot","614.12");
        Remember("la couleur de l’Aura");
        Choice=Decision.None;
        Attach(stack[^1],color);
        Pump();return "";
    }
    void Attach(StackItem item,char color)
    {
        var t=Side(item.Human);
        var land=Find(item.Target!.Value)!;
        stack.Remove(item);
        if(item.IsCopy) t.CreateToken(item.Source.Copy.Name,item.X,item.Y,item.Source.Copy);
        else t.Move(item.Source.Id,Field,item.X,item.Y);
        var auraId=item.IsCopy?t.In(Field).Last().Id:item.Source.Id;
        t.Mark(auraId,c=>c with {Attached=land.Id,AttachedInstance=land.Instance,ExtraMana=color.ToString()});
        Entered(t,t.Find(auraId)!);
        Trace(item.Source.Copy.Name+" → "+land.Copy.Name+" · +{"+color+"}","303.4a · 605.4a",
            "Le contrôleur de la Forest produit aussi ce mana sans passer par le Stack.",item.Effect.Clause,action:item);
    }

    public static bool IsLoyalty(Instruction i)=>i.Code is Op.LoyaltyOffer or Op.LoyaltyDestroy or Op.LoyaltyEmblem;
    public IEnumerable<Instruction> LoyaltyOptions(PlayCard c)=>Abilities(c).Where(IsLoyalty);
    public PlayCard[] LoyaltyTargets(PlayCard c,Instruction ability)=>Observers().Where(p=>!IsLand(p) &&
        (p.Definition!=null || p.Token && Rules(p)==null || Rules(p)?.Value<=ability.Limit) && CanTarget(Controller(c),p,c)).ToArray();
    public string ActivateLoyalty(Guid id,Instruction ability,Guid? target=null)=>ActivateLoyalty(You,id,ability,target);
    string ActivateLoyalty(PracticeTable owner,Guid id,Instruction ability,Guid? target)
    {
        if(!MainWindow(owner) || owner.Find(id) is not {Zone:Field} c || !LoyaltyOptions(c).Contains(ability)
            || c.LoyaltyTurn==turn || c.Loyalty+ability.LoyaltyDelta<0)
            return Refuse("Cannot","606.3 · 606.6","Loyalty insuffisante ou activation indisponible ce tour.");
        if(ability.Code==Op.LoyaltyDestroy?!LoyaltyTargets(c,ability).Any(p=>p.Id==target):target!=null)
            return Refuse("Cannot","602.2b · 601.2c");
        bool human=owner==You;
        if(human) Remember("l’activation de Loyalty",id);else exposure++;
        botPassed=false;
        var item=new StackItem(human,c,ability,target,TargetInstance:target is Guid chosen?Find(chosen)?.Instance:null);
        stack.Add(item);
        owner.Mark(id,p=>p with {Loyalty=p.Loyalty+ability.LoyaltyDelta,LoyaltyTurn=turn});
        Trace(c.Copy.Name+" · Loyalty "+c.Loyalty+" → "+owner.Find(id)!.Loyalty,"606.3 · 606.4",
            "Coût payé à l’activation.",ability.Clause,action:item,payer:human);
        BecameTarget(owner,target);
        PendingTriggers();
        return "";
    }
    public PlayCard[] LoyaltyVictims=>Choice==Decision.LoyaltySacrifice?Victims(stack[^1]):[];
    PlayCard[] Victims(StackItem item)=>Side(item.Human).In(Field)
        .Where(p=>p.Id!=item.Source.Id || p.Instance!=item.Source.Instance).ToArray();
    public string OfferLoyalty(Guid? id)
    {
        if(Choice!=Decision.LoyaltySacrifice || id!=null && !LoyaltyVictims.Any(p=>p.Id==id)) return Refuse("Cannot","608.2d");
        Remember("le sacrifice facultatif");
        Choice=Decision.None;
        CompleteOffer(stack[^1],id is Guid chosen?You.Find(chosen):null);
        Pump();return "";
    }
    void CompleteOffer(StackItem item,PlayCard? victim)
    {
        var owner=Side(item.Human);
        stack.Remove(item);
        if(victim!=null)
        {
            Leave(owner,victim,sacrifice:true);
            Gain(owner,1);DrawOne(owner);
        }
        Trace(item.Source.Copy.Name+(victim==null?" · aucun sacrifice":" · Gain 1 life · Draw 1"),"608.2c",oracle:item.Effect.Clause,action:item);
    }

    PlayCard[] PrepareTargets(StackItem item)=>Observers().Where(p=>Creature(p) && CanTarget(Side(item.Human),p,item.Source)).ToArray();
    StackItem? UnboundPrepare=>stack.FirstOrDefault(i=>!i.Waiting && i.Effect.Code==Op.AttackPrepare && i.Target==null);
    public PlayCard[] PrepareOptions=>UnboundPrepare is {} trigger?PrepareTargets(trigger):[];
    bool BindPrepareTarget()
    {
        while(UnboundPrepare is {} trigger)
        {
            var options=PrepareTargets(trigger);
            if(options.Length==0){stack.Remove(trigger);continue;}
            if(trigger.Human){Choice=Decision.PrepareTarget;return true;}
            BindPrepare(trigger,options.MaxBy(p=>(attack.Contains(p.Id)?100:0)+Power(p))!);
        }
        return false;
    }
    public string SelectPrepareTarget(Guid id)
    {
        if(Choice!=Decision.PrepareTarget || UnboundPrepare is not {} item ||
           PrepareOptions.FirstOrDefault(c=>c.Id==id) is not {} chosen) return Refuse("Cannot","603.3d");
        Remember("la cible de Deathtouch");
        Choice=Decision.None;BindPrepare(item,chosen);Pump();return "";
    }
    void BindPrepare(StackItem item,PlayCard target)
    {
        stack[stack.IndexOf(item)]=item with {Target=target.Id,TargetInstance=target.Instance};
        BecameTarget(Side(item.Human),target.Id);
        Trace(item.Source.Copy.Name+" → "+target.Copy.Name,"603.3d",oracle:item.Effect.Clause);
    }
    PaymentPlan? PreparedCost(PracticeTable t,PlayCard c,int x)
    {
        if(!MainWindow(t) || !c.Prepared || c.Zone!=Field || Rules(c)?.Prepare is not {} face || x<0) return null;
        return Payment(t,c,ability:true,activation:face.Cost.Replace("{X}","{"+x+"}"));
    }
    public PaymentPlan? PreparedPayment(Guid id,int x)=>You.Find(id) is {} c?PreparedCost(You,c,x):null;
    public string CastPrepared(Guid id,int x)=>CastPrepared(You,id,x);
    string CastPrepared(PracticeTable t,Guid id,int x)
    {
        if(t.Find(id) is not {} c || PreparedCost(t,c,x) is not {} payment)
            return Refuse("Cannot","723.3c · 307.1","Vérifie la Main Phase, le Stack et le mana.");
        var face=Rules(c)!.Prepare!;
        bool human=t==You;
        if(human) Remember("le sort préparé",id);else exposure++;
        botPassed=false;
        Spend(t,payment);
        t.Mark(id,p=>p with {Prepared=false});
        var copy=new PlayCard(c.Copy with {Id=Guid.NewGuid(),Name=face.Name},PlayZone.Stack) {
            SpellFace=new OracleCard(face.Name,face.Type,face.Text,x+2,face.Cost,"B","",false,[],OracleId:Rules(c)!.OracleId)};
        var spell=new StackItem(human,copy,new(Op.DrainX,face.Text),Spell:true,Amount:x){IsCopy=true};
        stack.Add(spell);
        Trace("Cast · "+face.Name+" · X = "+x+" · Exile → Stack","723.3c · 601.2i",payment.Explanation,face.Text,action:spell,payer:human);
        CastTriggers(t,spell);
        PendingTriggers();return "";
    }

    bool ResolveDuelEffect(StackItem item)
    {
        var t=Side(item.Human);
        var c=item.Source;
        var ability=item.Effect;
        var chosen=item.Target is Guid id && Find(id) is {} target && target.Instance==item.TargetInstance?target:null;
        void Done(string result,string rule)
        {
            stack.Remove(item);
            if(item.Spell && !item.IsCopy) ToGrave(t,c);
            Trace(c.Copy.Name+" · "+result,rule,oracle:ability.Clause,action:item);
        }
        switch(ability.Code)
        {
            case Op.AuraMana:
                if(chosen==null || !Forest(chosen) || !CanTarget(t,chosen,c)) Done("Forest illégale","608.2b");
                else if(item.Human) Choice=Decision.AuraColor;
                else Attach(item,Identity(t).FirstOrDefault(k=>"WUBRG".Contains(k),'G'));
                break;
            case Op.Suppress:
                var side=Side(item.Target==Self);
                foreach(var unit in side.In(Field).Where(Creature))
                    side.Mark(unit.Id,p=>p with {Silenced=true,Granted=""});
                Done(Who(side==You)+" · capacités retirées · base 0/2 jusqu’à la fin du tour","613.1f · 613.4b · 611.2c");
                break;
            case Op.CopyTrigger:
                stack.Remove(item);
                // LKI of the spell is sufficient even if the original left the Stack.
                for(int i=0;i<item.Amount;i++)
                {
                    stack.Add(new(item.Human,c with {Copy=c.Copy with {Id=Guid.NewGuid()},Zone=PlayZone.Stack,Commander=false},
                        SpellEffect(c),Spell:true){IsCopy=true});
                    Emit(Signal.Cast,t,c,copied:true);
                }
                Trace(c.Copy.Name+" · "+item.Amount+" copie(s) → Stack","707.10","Copies non lancées.",ability.Clause,action:item);
                break;
            case Op.DrawLose:
                DrawOne(t);Lose(t,1);
                Done((item.IsCopy?"Copie":"Original")+" · Draw 1 · −1 PV","608.2c · 707.10");
                break;
            case Op.LoyaltyOffer:
                if(item.Human && Victims(item).Length>0) Choice=Decision.LoyaltySacrifice;
                else CompleteOffer(item,Victims(item).FirstOrDefault(p=>p.Token && t.Remaining>0));
                break;
            case Op.LoyaltyDestroy:
                if(chosen==null || !LoyaltyTargets(c,ability).Any(p=>p.Id==chosen.Id)) Done("cible illégale","608.2b");
                else
                {
                    if(!Has(chosen,"Indestructible") && !Regenerate(chosen)) Leave(Controller(chosen),chosen);
                    Done("Destroy · "+chosen.Copy.Name,"701.8a");
                }
                break;
            case Op.LoyaltyEmblem:
                emblems.Add(new(item.Human,c,new(Op.EmblemLoss,ability.Clause)));
                Done("Emblème actif","114.1 · 114.4");break;
            case Op.EmblemLoss:
                Done("Emblème · "+Who(item.Target==Self)+" perd la partie","104.3e");
                Finish(item.Target==Self?-1:1,"Emblème · "+c.Copy.Name,"104.3e");break;
            case Op.AttackPrepare:
                if(chosen==null || !PrepareTargets(item).Any(p=>p.Id==chosen.Id)){Done("cible illégale","608.2b");break;}
                Controller(chosen).Mark(chosen.Id,p=>p with {Granted=(p.Granted+",Deathtouch").Trim(',')});
                delayed.Add(item with {Effect=new(Op.Prepare,ability.Clause)});
                Done(chosen.Copy.Name+" · Deathtouch · ce combat","603.7 · 603.7c");break;
            case Op.Prepare:
                if(SameObject(t,c))
                {
                    t.Mark(c.Id,p=>p with {Prepared=true});
                    Done("Prepared · "+Rules(c)!.Prepare!.Name+" en Exile","723.3c");
                }
                else Done("source absente","400.7");
                break;
            case Op.DrainX:
                var other=Side(!item.Human);
                int before=other.Life;
                Lose(other,item.Amount);Gain(t,before-other.Life);
                Done("X = "+item.Amount+" · perte et gain de vie","608.2c");break;
            default:return false;
        }
        return true;
    }
}
