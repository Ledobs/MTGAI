using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    // A private decision suspends the current resolution. No passes, bot turns or pending
    // triggers may run until the continuation completes. The undo frame owns the same cursor.
    sealed record Continuation(Guid Key,int Next,int Count,Guid[] Lethal);
    Continuation? resume;
    bool cleanupPriority;
    IEnumerable<Effect> PlayerEffects(PracticeTable affected,EffectKind kind)
    {
        foreach(var source in Observers())
            foreach(var a in Abilities(source))
                if(a.Plan is {Event:Signal.Static,Zone:Field} p &&
                    (p.Whose==Relation.Either || (p.Whose==Relation.You)==(Controller(source)==affected)))
                    foreach(var e in p.Steps.Where(e=>e.Kind==kind)) yield return e;
    }
    public void ManualDraw()
    {
        if(!CanCorrectLibrary || !You.DrawFromLibrary()) return;
        exposure++;
        Trace("Correction manuelle · une carte ajoutée à ta main","", "Mode assisté · hors pioche normale");
    }
    public int HandLimit(PracticeTable t)=>PlayerEffects(t,EffectKind.HandSize).LastOrDefault()?.Amount switch
        {null=>7,<0=>int.MaxValue,int size=>size};
    int Excess(PracticeTable t)=>Math.Max(0,t.Hand.Count-HandLimit(t));
    void EndOfTurnEffects()
    {
        foreach(var c in Observers().Where(c=>c.Silenced || c.Granted!="" || c.BonusPower!=0 || c.BonusToughness!=0 || c.Regeneration>0))
            Controller(c).Mark(c.Id,p=>p with {Silenced=false,Granted="",BonusPower=0,BonusToughness=0,Regeneration=0});
        flashTurn.Clear();wounds.Clear();
        Deaths();
    }

    public bool YourCleanupDiscard=>Choice==Decision.Discard && resume==null && HumanTurn && Step==DuelStep.Cleanup;
    public int DiscardsLeft=>Choice!=Decision.Discard?0:resume?.Count??(YourCleanupDiscard?Excess(You):0);
    public string DiscardPrompt=>YourCleanupDiscard?
        $"Fin de ton tour · {You.Hand.Count} cartes en main · limite {HandLimit(You)} · choisis {DiscardsLeft} carte(s) à défausser":
        $"{CurrentProgram.Source.Copy.Name} · effet de défausse · choisis {DiscardsLeft} carte(s) en main";
    public PlayCard? SimulatedDiscard()=>Simulation && Choice==Decision.Discard?BotDiscard(You):null;
    PlayCard BotDiscard(PracticeTable t)
    {
        int lands=t.In(Field).Count(IsLand);
        double Keep(PlayCard c)
        {
            if(IsLand(c)) return lands<3?10:0;
            if(Program(c.Copy.Name)?.Has(Op.Unknown)!=false) return -2;
            var links=Links(t,c);
            return Threat(c)+2+links[21]*8+links[22]+links[23]*10+
                (HasEffect(c,EffectKind.Win) || HasEffect(c,EffectKind.Search) || PlansOf(c).Any(Clears)?6:0);
        }
        return t.In(Hand).MinBy(Keep)!;
    }
    void DiscardOne(PracticeTable owner,PlayCard c,bool cleanup)
    {
        if(cleanup && (Step!=DuelStep.Cleanup || owner!=Active || Excess(owner)<=0))
            throw new InvalidOperationException("Invalid cleanup discard.");
        drawn.Remove((c.Id,c.Instance));ToGrave(owner,c);
        Trace(Who(owner==You)+" · Discard · "+c.Copy.Name,cleanup?"514.1":"701");
        Emit(Signal.Discard,owner,c);
    }
    public string Discard(Guid id)
    {
        if(Choice!=Decision.Discard || DiscardsLeft<=0 || You.Find(id) is not {Zone:Hand} c)
            return Refuse("Cannot","701");
        Remember("la défausse");DiscardOne(You,c,resume==null);
        if(resume is {} r)
        {
            if(r.Count>1){resume=r with {Count=r.Count-1};return "";}
            ContinueProgram();
        }
        else
        {
            if(Excess(You)>0) return "";
            Choice=Decision.None;EndOfTurnEffects();
        }
        Pump();return "";
    }

    StackItem CurrentProgram=>resume is {} r?stack.Single(i=>i.Key==r.Key):stack[^1];
    public string ChoiceSource=>CurrentProgram.Source.Copy.Name;
    public Effect DrawChoice=>CurrentProgram.Effect.Plan!.Steps.Single(e=>e.Kind==EffectKind.ChooseDrawn);
    public int ExtraDraws=>CurrentProgram.Effect.Plan!.Steps.First(e=>e.Kind==EffectKind.Draw).Amount;
    public PlayCard[] Eligible=>Choice==Decision.SelectCards?Candidates(You):[];
    PlayCard[] Candidates(PracticeTable t)=>t.In(Hand).Where(c=>drawn.Contains((c.Id,c.Instance))).ToArray();
    public string LibraryDraw(bool accept)
    {
        if(Choice!=Decision.Library) return Refuse("Cannot","608.2");
        Remember("le choix de "+ChoiceSource);Choice=Decision.None;
        ResolveProgram(CurrentProgram,accept);Pump();return "";
    }
    public string LibraryKeep(params LibraryPlan[] plans)
    {
        if(Choice!=Decision.SelectCards) return Refuse("Cannot","608.2");
        var options=Eligible;
        if(plans.Length!=Math.Min(DrawChoice.Amount,options.Length) ||
            plans.Select(p=>p.Card).Distinct().Count()!=plans.Length || plans.Any(p=>!options.Any(c=>c.Id==p.Card)))
            return Refuse("Cannot","608.2");
        if(plans.Count(p=>p.Pay)*DrawChoice.LifeCost>You.Life) return Refuse("Cannot","119.4","Paiement impossible avec tes PV actuels.");
        Remember("le paiement de "+ChoiceSource);
        SettleDrawChoice(You,CurrentProgram,DrawChoice,plans);
        ContinueProgram();Pump();return "";
    }
    void SettleDrawChoice(PracticeTable owner,StackItem item,Effect effect,LibraryPlan[] plans)
    {
        foreach(var p in plans.Where(p=>!p.Pay).Reverse())
        {
            drawn.Remove((p.Card,owner.Find(p.Card)!.Instance));owner.Move(p.Card,Library);
        }
        int paid=plans.Count(p=>p.Pay);
        for(int i=0;i<paid;i++) Lose(owner,effect.LifeCost);
        Trace($"{Who(owner==You)} · {item.Source.Copy.Name} · {paid*effect.LifeCost} PV payés · {plans.Length-paid} carte(s) remise(s)",
            "119.4 · 121.2","Paiements séparés. Ordre privé.",item.Effect.Clause,action:item,payer:owner==You);
    }
    PlayCard[] OptionalVictims(StackItem item,Effect e)
    {
        bool another=e.Keyword.StartsWith("another ");
        var types=e.Keyword[(e.Keyword.IndexOf(' ')+1)..].Split(" or ");
        return Side(item.Human).In(Field).Where(c=>(!another || c.Id!=item.Source.Id || c.Instance!=item.Source.Instance) &&
            types.Any(t=>Matches(new(t,Token:t=="token"?true:null),c,item.Source))).ToArray();
    }
    public PlayCard[] OptionalVictims()=>Choice==Decision.OptionalSacrifice?
        OptionalVictims(CurrentProgram,CurrentProgram.Effect.Plan!.Steps[resume!.Next-1]):[];
    public string OfferPermanent(Guid? id)
    {
        if(Choice!=Decision.OptionalSacrifice || id!=null && !OptionalVictims().Any(c=>c.Id==id)) return Refuse("Cannot","608.2");
        Remember("le sacrifice optionnel");
        if(id is Guid victim) Leave(You,You.Find(victim)!,sacrifice:true);
        else resume=resume! with {Next=CurrentProgram.Effect.Plan!.Steps.Length};
        ContinueProgram();Pump();return "";
    }
    void ContinueProgram()
    {
        var r=resume!;var item=CurrentProgram;
        resume=null;Choice=Decision.None;
        RunSteps(item,r.Next,[..r.Lethal]);
    }
    void RunSteps(StackItem item,int cursor,HashSet<Guid> lethal)
    {
        var owner=Side(item.Human);
        var steps=item.Effect.Plan!.Steps;
        for(int i=cursor;i<steps.Length && Step!=DuelStep.Result && Choice==Decision.None;i++)
        {
            var e=steps[i];
            if(e.Kind==EffectKind.NameCard)
            {
                if(item.Human && !Simulation)
                {
                    resume=new(item.Key,i+1,0,[..lethal]);Choice=Decision.NameCard;return;
                }
                i=ResolveName(owner,item,i+1,AbsentName(owner)??item.Source.Copy.Name);
            }
            else if(e.Kind==EffectKind.ExileTop) ExileTop(owner,e.Amount);
            else if(e.Kind==EffectKind.SelectTop)
            {
                var window=owner.In(Library).Take(GoalValue(owner,e)).ToArray();
                if(window.Length==0) continue;
                exposure++;
                if(item.Human && !Simulation)
                {
                    resume=new(item.Key,i+1,window.Length,[..lethal]);Choice=Decision.SelectTop;return;
                }
                var keep=BestResource(owner,window);
                owner.RandomBottom(window.Where(c=>c!=keep).ToArray(),keep);
            }
            else if(e.Kind==EffectKind.Win)
            {
                int actual=e.ComparedTo==Metric.Library?owner.Remaining:owner.Hand.Count;
                if(e.ComparedTo==null || GoalValue(owner,e)>=actual)
                    Finish(item.Human?1:-1,Who(item.Human)+" · victoire conditionnelle · "+item.Source.Copy.Name,"104.2b");
            }
            else if(e.Kind==EffectKind.MaySacrifice)
            {
                var options=OptionalVictims(item,e);
                if(options.Length==0) break;
                if(item.Human){resume=new(item.Key,i+1,0,[..lethal]);Choice=Decision.OptionalSacrifice;return;}
                var food=options.Where(c=>!c.Commander).OrderByDescending(c=>c.Token).ThenBy(Threat).FirstOrDefault();
                if(food==null || !food.Token && Threat(food)>PlanValue(item.Effect.Plan)) break;
                Leave(owner,food,sacrifice:true);
            }
            else if(e.Kind is EffectKind.Scry or EffectKind.Surveil or EffectKind.Reorder)
            {
                var cards=owner.In(Library).Take(e.Amount).ToArray();
                if(cards.Length!=0) exposure++;
                if(item.Human && !Simulation && cards.Length!=0)
                {
                    resume=new(item.Key,i+1,cards.Length,[..lethal]);Choice=Decision.Inspect;return;
                }
                BotInspect(owner,e.Kind,cards);
            }
            else if(e.Kind==EffectKind.Proliferate)
            {
                if(item.Human) {resume=new(item.Key,i+1,0,[..lethal]);Choice=Decision.Proliferate;return;}
                ApplyProliferate(owner,ProliferateOptions().Select(p=>p.Id).Where(id=>id==Self?You.Poison>0:
                    id==Rival?Bot.Poison==0:Find(id)?.MinusCounters>0?You.Find(id)!=null:Bot.Find(id)!=null).ToArray());
            }
            else if(e.Kind==EffectKind.Discard)
            {
                var player=e.Target==Aim.Player?Side(item.Target==Self):e.Opposing?Side(!item.Human):owner;
                int count=Math.Min(player.Hand.Count,e.Amount);
                if(count==0) continue;
                if(player==You)
                {
                    resume=new(item.Key,i+1,count,[..lethal]);Choice=Decision.Discard;return;
                }
                for(int j=0;j<count;j++) DiscardOne(player,BotDiscard(player),false);
            }
            else if(e.Kind==EffectKind.ChooseDrawn)
            {
                var options=Candidates(owner);
                if(options.Length==0) continue;
                if(item.Human)
                {
                    resume=new(item.Key,i+1,0,[..lethal]);Choice=Decision.SelectCards;return;
                }
                var plans=TrainingAgent.Library(options.Select(c=>(c.Id,Threat(c),IsLand(c))).ToArray(),owner.Life,e.Amount,e.LifeCost);
                SettleDrawChoice(owner,item,e,plans);
            }
            else ExecuteEffect(item,e,owner,lethal);
        }
        stack.Remove(item);
        if(item.Spell && !item.IsCopy) ToGrave(owner,item.Source);
        if(Step!=DuelStep.Result) Deaths(lethal);
    }
}
