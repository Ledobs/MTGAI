using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    HashSet<Guid> untapUsed=[];
    HashSet<bool> blessings=[];
    IEnumerable<PlayCard> Observers()=>Active.In(Field).Concat(Side(!HumanTurn).In(Field));
    const string DeathText="When this token dies, you gain 1 life.";
    static readonly Instruction PestDeath=new(Op.Plan,DeathText,Plan:OracleGrammar.Read(DeathText,false,""));
    IEnumerable<Instruction> Abilities(PlayCard c)=>c.Silenced?[]:c.Definition is {} token?token.Abilities:c.Kind==TokenKind.Pest?[PestDeath]:Program(c.CopiedFrom??c.Copy.Name)?.Instructions??[];
    PracticeTable Controller(PlayCard c)=>You.Find(c.Id)!=null?You:Bot;
    void Upkeep()
    {
        GraveTrigger(Active,Op.UpkeepReturn);
        Emit(Signal.Upkeep,Active);
        Trigger(Active,Op.UpkeepDamage);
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
    public bool Black(PlayCard c)=>c.Definition is {} token?token.Colors.Contains("black"):c.Kind is TokenKind.Faerie or TokenKind.Pest || Rules(c)?.Cost.Contains('B')==true;
    void Lose(PracticeTable t,int amount)
    {
        if(amount<=0) return;
        t.Adjust(-amount);
        Emit(Signal.Loss,t,amount:amount);
    }
    void Entered(PracticeTable owner,PlayCard permanent,int variable=0)
    {
        if(Rules(permanent)?.Loyalty is int loyalty)
        {
            owner.Mark(permanent.Id,c=>c with {Loyalty=loyalty});
            permanent=owner.Find(permanent.Id)!;
        }
        if(Creature(permanent))
        {
            if(!permanent.Token)
            {
                if(owner==You) humanEvents.Entries++;else botEvents.Entries++;
            }
            int deaths=(owner==You?humanEvents:botEvents).Deaths;
            if(deaths>0)
            {
                int amount=StaticEffects(permanent).Count(e=>e.Kind==EffectKind.EntryCounters)*deaths;
                if(amount>0)
                {
                    AddCounters(permanent,amount);
                    permanent=owner.Find(permanent.Id)!;
                }
            }
        }
        fresh.Add(permanent.Id);
        Bless(owner);
        if(IsLand(permanent)) GraveTrigger(owner,Op.LandReturn);
        Emit(Signal.Enter,owner,permanent,variable);
        foreach(var observer in owner.In(Field))
            foreach(var op in Abilities(observer))
                if(observer.Id==permanent.Id && op.Code is Op.Devotion or Op.ExileGrave)
                    Push(new(owner==You,observer,op));
    }
    public (double X,double Y) SuggestedSpot()=>OpenSpot(You);
    static (double X,double Y) OpenSpot(PracticeTable owner)
    {
        var occupied=owner.In(Field);
        // Prefer an entirely clear column, including on short windows where rows overlap.
        var columns=Enumerable.Range(0,12).Select(n=>n/11d).ToArray();
        return columns.Select(x=>(X:x,Y:.5)).FirstOrDefault(p=>occupied.All(c=>Math.Abs(c.X-p.X)>.09),
            columns.SelectMany(x=>new[]{(X:x,Y:0d),(X:x,Y:1d)})
                .MaxBy(p=>occupied.Select(c=>Math.Abs(c.X-p.X)*8+Math.Abs(c.Y-p.Y)).DefaultIfEmpty().Min()));
    }
    public static string EffectLabel(StackItem item)=>item.Effect.Plan?.Summary(item.Amount)??(item.Effect.Code switch {
        Op.Flurry=>"Deuxième sort · "+item.Original?.Source.Copy.Name+" · copie ou pioche",
        Op.AuraMana=>"Enchant Forest",Op.CopyTrigger=>$"Copy × {item.Amount}",Op.DrawLose=>(item.IsCopy?"Copie · ":"")+"Draw 1 · −1 PV",
        Op.Suppress=>"Split second · 0/2",Op.AttackPrepare=>"Deathtouch · cible",Op.Prepare=>"Prepare",
        Op.DrainX=>$"X = {item.Amount} · perte et gain de vie",Op.EmblemLoss=>"Emblème · défaite",
        Op.LoyaltyDestroy=>"Destroy",Op.LoyaltyOffer=>"Sacrifice facultatif",Op.LoyaltyEmblem=>"Emblème",
        Op.ExileGrave or Op.Crypt=>"Exile target player’s Graveyard",
        Op.BackTapped=>"Graveyard → Battlefield tapped",Op.LandReturn=>"Landfall · retour optionnel",
        Op.UpkeepReturn=>"Graveyard → Hand · optionnel",Op.EvadeTarget=>"Exile",Op.PullExiled=>"Exile → Graveyard",
        Op.Offspring=>"Offspring · 1/1 token copy",
        Op.DecayedAttack=>"Decayed · sacrifice at end of combat",Op.DecayedSacrifice=>"Sacrifice",
        Op.BlackDraw=>"Draw 1",
        Op.Market=>"Gain 1 life",Op.Devotion=>"Devotion to black",
        Op.CounterAbility=>"Counter ability",Op.Counter=>item.Effect.Counter?.Payment is {} cost?"Counter unless controller pays "+cost:"Counter spell",Op.Unknown=>"Oracle à vérifier",
        Op.Recover=>"Return creature · {B} optionnel",
        Op.ReturnEnchantment=>"Return as enchantment",Op.Steep=>$"+{item.Amount}/+0",
        Op.ExileModel=>"Exile · "+item.EventCard?.Copy.Name,
        Op.Grow=>"Gain life et +1/+1 counters",
        _=>item.Spell?"Spell":"Ability"});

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
            Trace(Who(item.Human)+" · "+item.Source.Copy.Name+" · Trigger → Stack","603.3 · 603.3b · 113.7a",oracle:item.Effect.Clause,action:item);
        }
    }
    void PendingTriggers()
    {
        // Stabilize after costs, battlefield changes and continuous effects before stacking triggers.
        Deaths();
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
        if(BindTriggers() || BindPrepareTarget()) return;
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
    public string UntapLands(Guid id)=>UntapLands(You,id);
    string UntapLands(PracticeTable owner,Guid id)
    {
        if(!Priority || SplitLocked || owner.Find(id) is not {Zone:Field} c || !Can(c,Op.UntapLands) || untapUsed.Contains(id) || owner.Life<10)
            return Refuse("Cannot","119.4 · 602.2","10 PV requis · une activation par tour.");
        if(owner==You) Remember("l’activation de "+c.Copy.Name,id);else exposure++;
        untapUsed.Add(id);botPassed=false;
        stack.Add(new(owner==You,c,Abilities(c).First(i=>i.Code==Op.UntapLands)));
        Lose(owner,10);PendingTriggers();
        Trace(c.Copy.Name+" · 10 PV payés · Untap lands sur la Stack","119.4 · 602.2");
        Check();return "";
    }
}
