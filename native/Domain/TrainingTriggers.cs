using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    HashSet<Guid> untapUsed=[];
    HashSet<bool> blessings=[];
    IEnumerable<PlayCard> Observers()=>Active.In(Field).Concat(Side(!HumanTurn).In(Field));
    static readonly Instruction PestDeath=new(Op.PestDeath,"When this token dies, you gain 1 life.");
    IEnumerable<Instruction> Abilities(PlayCard c)=>c.Kind==TokenKind.Pest?[PestDeath]:Program(c.Copy.Name)?.Instructions??[];
    PracticeTable Controller(PlayCard c)=>You.Find(c.Id)!=null?You:Bot;
    bool Condition(PracticeTable owner,Instruction op)=>!op.UnlessPest ||
        !owner.In(Field).Any(c=>c.Token && Creature(c) && (c.Kind==TokenKind.Pest || Rules(c)?.Type.Split(' ').Contains("Pest")==true));
    void Upkeep()
    {
        GraveTrigger(Active,Op.UpkeepReturn);
        foreach(var c in Observers())
        {
            var owner=Controller(c);
            foreach(var op in Abilities(c))
            {
                if(op.Timing!=Timing.EachUpkeep && !(owner==Active &&
                    (op.Timing==Timing.OwnUpkeep || op.Code is Op.UpkeepDraw or Op.UpkeepDamage or Op.Faerie))) continue;
                if(Condition(owner,op)) Push(new(owner==You,c,op));
                else Trace(c.Copy.Name+" · aucun trigger, Pest token déjà présent","603.4",oracle:op.Clause);
            }
        }
    }

    void Bless(PracticeTable owner)
    {
        if(blessings.Contains(owner==You)) return;
        var permanents=owner.In(Field);
        if(permanents.Length>=10 && permanents.Any(c=>Can(c,Op.Ascend)))
        {
            blessings.Add(owner==You);
            Trace(Who(owner==You)+" · City's Blessing","702.131");
        }
    }
    int ContinuousBonus(PlayCard c)
    {
        if(c.Zone!=Field || c.Kind!=TokenKind.Saproling && Rules(c)?.Type.Split(' ').Contains("Saproling")!=true) return 0;
        var t=Controller(c);
        return blessings.Contains(t==You)?2*t.In(Field).Count(p=>Can(p,Op.SaprolingBoost)):0;
    }
    public bool Black(PlayCard c)=>c.Kind is TokenKind.Faerie or TokenKind.Pest || Rules(c)?.Cost.Contains('B')==true;
    void Lose(PracticeTable t,int amount)
    {
        if(amount<=0) return;
        t.Adjust(-amount);
        foreach(var c in Side(t!=You).In(Field))
            foreach(var op in Abilities(c).Where(a=>a.Code==Op.OpponentLoss))
                Push(new(t!=You,c,op,Amount:amount));
    }
    void Entered(PracticeTable owner,PlayCard permanent)
    {
        fresh.Add(permanent.Id);
        Bless(owner);
        if(IsLand(permanent)) GraveTrigger(owner,Op.LandReturn);
        foreach(var observer in Observers())
        {
            var t=Controller(observer);
            foreach(var op in Abilities(observer))
            {
                bool self=observer.Id==permanent.Id;
                if(self && (op.Timing==Timing.Enters || op.Code is Op.LandLife or Op.Devotion or Op.ExileGrave) ||
                    owner==t && op.Code==Op.BlackEntry && Creature(permanent) && Black(permanent) ||
                    !self && Creature(permanent) && (op.Code==Op.Warden || op.Code==Op.FriendlyWarden && owner==t))
                    Push(new(t==You,observer,op));
            }
        }
    }
    public static string TokenName(TokenKind kind)=>kind switch {
        TokenKind.HumanSoldier=>"Human Soldier",TokenKind.Faerie=>"Faerie Rogue",_=>kind.ToString()};
    static (double X,double Y) OpenSpot(PracticeTable owner)
    {
        var occupied=owner.In(Field);
        // Prefer an entirely clear column, including on short windows where rows overlap.
        var columns=Enumerable.Range(0,12).Select(n=>n/11d).ToArray();
        return columns.Select(x=>(X:x,Y:.5)).FirstOrDefault(p=>occupied.All(c=>Math.Abs(c.X-p.X)>.09),
            columns.SelectMany(x=>new[]{(X:x,Y:0d),(X:x,Y:1d)})
                .MaxBy(p=>occupied.Select(c=>Math.Abs(c.X-p.X)*8+Math.Abs(c.Y-p.Y)).DefaultIfEmpty().Min()));
    }
    void CreateTokens(PracticeTable owner,TokenKind kind,int count,PlayCard source)
    {
        string name=TokenName(kind)+" 1/1";
        for(int i=0;i<count;i++)
        {
            var spot=OpenSpot(owner);
            owner.CreateToken(name,spot.X,spot.Y,kind:kind);
            Entered(owner,owner.In(Field)[^1]);
        }
        Trace($"{Who(owner==You)} · {source.Copy.Name} → {count} × {name} token","111.1 · 603.6a",
            kind==TokenKind.Pest?"Black / green · "+PestDeath.Clause:"Battlefield · "+name);
    }
    public static string EffectLabel(StackItem item)=>item.Effect.Code switch {
        Op.ExileGrave or Op.Crypt=>"Exile target player’s Graveyard",
        Op.BackTapped=>"Graveyard → Battlefield tapped",Op.LandReturn=>"Landfall · retour optionnel",
        Op.UpkeepReturn=>"Graveyard → Hand · optionnel",Op.EvadeTarget=>"Exile",Op.PullExiled=>"Exile → Graveyard",
        Op.CankerArtifact=>"Destroy target artifact",Op.CankerEnchant=>"Destroy target enchantment",
        Op.Proliferate=>"Proliferate",Op.Draw=>$"Draw {item.Effect.Amount}",Op.BlackDraw=>"Draw 1",
        Op.Create=>$"Create {(item.Effect.Amount<0?item.Amount:item.Effect.Amount)} × {TokenName(item.Effect.Token)} 1/1",
        Op.PestDeath or Op.LandLife or Op.Market or Op.Warden or Op.FriendlyWarden=>"Gain 1 life",
        Op.CastDrain or Op.BlackEntry or Op.Slime or Op.Death=>"Lose 1 life · Gain 1 life",
        Op.OpponentLoss=>$"Gain {item.Amount} life",Op.Life=>$"Gain {item.Effect.Amount} life",
        Op.Saproling=>"Create 1 × Saproling 1/1",Op.Devotion=>"Devotion to black",
        Op.CounterAbility=>"Counter ability",Op.Counter=>"Counter spell",Op.Unknown=>"Oracle à vérifier",
        Op.Drain=>"Lose 1 life",Op.DrainAmount=>$"Lose {item.Amount} life",
        Op.Recover=>"Return creature · {B} optionnel",Op.SacrificeDraw=>"Draw 1",
        Op.ReturnEnchantment=>"Return as enchantment",Op.Steep=>$"+{item.Amount}/+0",
        Op.Library=>"Draw 2 · optionnel",Op.Grow=>"Gain life et +1/+1 counters",
        _=>item.Spell?"Spell":"Ability"};

    // Collect simultaneous triggers before opening priority. Active player places theirs first.
    public StackItem[] OrderOptions=>stack.Where(i=>i.Waiting && i.Human).ToArray();
    public string OrderTriggers(params int[] firstToResolve)
    {
        var options=OrderOptions;
        if(Choice!=Decision.Order || !firstToResolve.Order().SequenceEqual(Enumerable.Range(0,options.Length)))
            return Refuse("Cannot","603.3b");
        Remember("l’ordre des triggers");
        var ordered=firstToResolve.Select(i=>options[i]).ToArray();
        Trace("Ordre de résolution · "+string.Join(" → ",ordered.Select(o=>o.Source.Copy.Name)),"603.3b");
        FinishBatch(ordered.Reverse());
        Choice=Decision.None;Pump();return "";
    }
    void FinishBatch(IEnumerable<StackItem> human)
    {
        var ai=stack.Where(i=>i.Waiting && !i.Human).ToArray();
        var order=(HumanTurn?human.Concat(ai):ai.Concat(human)).ToArray();
        stack.RemoveAll(i=>i.Waiting);
        foreach(var i in order)
        {
            var item=i with {Waiting=false};
            if(!item.Human && item.Effect.Code==Op.ExileGrave) item=item with {Target=Self};
            if(!item.Human && item.Effect.Code==Op.Recover)
            {
                if(Bot.In(Graveyard).Where(Creature).MaxBy(Threat) is not {} target) continue;
                item=item with {Target=target.Id,TargetInstance=target.Instance};
            }
            stack.Add(item);
        }
    }
    void PendingTriggers()
    {
        if(returning.Count!=0){Choice=Decision.Commander;return;}
        foreach(var i in stack.Where(i=>i.Waiting && i.Effect.Code==Op.Recover && !Side(i.Human).In(Graveyard).Any(Creature)).ToArray())
        {
            stack.Remove(i);
            Trace(i.Source.Copy.Name+" · aucune cible légale au Graveyard","603.3d",oracle:i.Effect.Clause);
        }
        if(stack.Any(i=>i.Waiting))
        {
            var human=OrderOptions;
            if(human.Select(i=>(i.Source.Copy.Name,i.Effect,i.Amount)).Distinct().Count()>1)
            {Choice=Decision.Order;return;}
            FinishBatch(human);
        }
        if(stack.Any(i=>i.Human && i.Effect.Code==Op.ExileGrave && i.Target==null)) Choice=Decision.GraveTarget;
        else if(stack.Any(i=>i.Human && i.Effect.Code==Op.Artist && i.Target==null)) Choice=Decision.Artist;
        else if(stack.Any(i=>i.Human && i.Effect.Code==Op.Recover && i.Target==null))
        {
            if(You.In(Graveyard).Any(Creature)) Choice=Decision.RecoverTarget;
            else stack.RemoveAll(i=>i.Human && i.Effect.Code==Op.Recover && i.Target==null);
        }
    }
    public string ChooseRecovery(Guid id)
    {
        if(Choice!=Decision.RecoverTarget || You.Find(id) is not {Zone:Graveyard} card || !Creature(card))
            return Refuse("Cannot","603.3d");
        Remember("la cible de Veinwitch Coven");
        int n=stack.FindIndex(i=>i.Human && i.Effect.Code==Op.Recover && i.Target==null);
        stack[n]=stack[n] with {Target=id,TargetInstance=card.Instance};
        Trace("Veinwitch Coven → "+card.Copy.Name,"603.3d");
        Choice=Decision.None;Pump();return "";
    }
    public PaymentPlan? RecoveryPayment(Guid[]? sources=null)=>Choice==Decision.RecoverPay?
        Payment(You,stack[^1].Source,sources,true,activation:"{B}"):null;
    public string Recover(bool pay,Guid[]? sources=null)
    {
        if(Choice!=Decision.RecoverPay) return Refuse("Cannot","608.2");
        var payment=pay?RecoveryPayment(sources):null;
        if(pay && payment==null) return Refuse("NeedMana","608.2g");
        Remember("le paiement de Veinwitch Coven");
        ReturnCard(You,stack[^1],payment);
        Choice=Decision.None;Pump();return "";
    }
    void ReturnCard(PracticeTable owner,StackItem item,PaymentPlan? plan)
    {
        stack.RemoveAt(stack.Count-1);
        if(plan==null) {Trace("Veinwitch Coven · aucun paiement","608.2g",oracle:item.Effect.Clause);return;}
        Spend(owner,plan);
        var target=owner.Find(item.Target!.Value)!;
        owner.Move(target.Id,Hand);
        Trace("Veinwitch Coven · "+target.Copy.Name+" · Graveyard → Hand","608.2g",plan.Explanation,item.Effect.Clause);
    }
    public string MakeSaproling(Guid id)
    {
        if(!Priority || You.Find(id) is not {Zone:Field} source || !Can(source,Op.Saproling)) return Refuse("Cannot","602.2");
        if(Payment(You,source,ability:true,activation:"{4}") is not {} cost) return Refuse("NeedMana","601.2h");
        Remember("l’activation de "+source.Copy.Name,id);
        Spend(You,cost);botPassed=false;
        stack.Add(new(true,source,Abilities(source).First(a=>a.Code==Op.Saproling)));
        Trace(source.Copy.Name+" · Create Saproling → Stack","602.2",cost.Explanation);
        return "";
    }
    public string UntapLands(Guid id)=>UntapLands(You,id);
    string UntapLands(PracticeTable owner,Guid id)
    {
        if(!Priority || owner.Find(id) is not {Zone:Field} c || !Can(c,Op.UntapLands) || untapUsed.Contains(id) || owner.Life<10)
            return Refuse("Cannot","119.4 · 602.2","10 PV requis · une activation par tour.");
        if(owner==You) Remember("l’activation de "+c.Copy.Name,id);else exposure++;
        untapUsed.Add(id);botPassed=false;
        stack.Add(new(owner==You,c,Abilities(c).First(i=>i.Code==Op.UntapLands)));
        Lose(owner,10);PendingTriggers();
        Trace(c.Copy.Name+" · 10 PV payés · Untap lands sur la Stack","119.4 · 602.2");
        Check();return "";
    }
}
