using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    public string Advance()
    {
        if(Step==DuelStep.Result || Choice!=Decision.None) return Refuse("Cannot","117.4");
        if(Owed>0) return Refuse("MustBottom","103.5");
        if(declaring && Step==DuelStep.Block && attack.Any(a=>Find(a) is {} c && Has(c,"Menace") && blocks.Values.Count(v=>v==a)==1))
            return Refuse("BadBlock","702.111b","La menace exige au moins deux bloqueurs.");
        // Passing on one's own cast and its automatic consequences belong to that cast.
        if(stack.Count==0 || undo.LastOrDefault()?.Card==null || !stack.Any(i=>i.Human && i.Source.Id==undo[^1].Card))
            Remember(Step==DuelStep.Opening?"la main de départ":declaring?"la déclaration · "+Phase:"le passage · "+Phase);
        if(Step==DuelStep.Opening)
        {
            Trace("Main gardée · "+You.Hand.Count+" cartes","103.5");
            Begin();
        }
        else if(declaring)
        {
            declaring=false;
            if(Step==DuelStep.Attack) Declare();else ConfirmBlocks();
        }
        else Pass();
        Pump();
        return "";
    }
    void Pass()
    {
        if(!botPassed && BotAction()) return;
        botPassed=false;
        if(stack.Count>0) ResolveTop();
        else NextStep();
    }
    // At every return the human has a decision, priority or a result. The agent has passed
    // when it received priority first. No async continuation can outlive an undo.
    void Pump()
    {
        while(Step!=DuelStep.Result && Choice==Decision.None)
        {
            Check();
            if(Step==DuelStep.Result) break;
            PendingTriggers();
            if(Choice!=Decision.None || declaring) return;
            if(Step==DuelStep.Untap || Step==DuelStep.Cleanup && stack.Count==0){NextStep();continue;}
            if(!HumanTurn && !botPassed)
            {
                if(BotAction()) continue;
                botPassed=true;
            }
            if(stack.Count>0 || StopAll || Stops.Contains(Step) || !AutoPass ||
                HumanTurn && Step is DuelStep.Main or DuelStep.Second || CanRespond()) return;
            Pass();
        }
    }
    void Begin()
    {
        untapUsed.Clear();turn++;Step=DuelStep.Untap;
        Active.BeginTurn(turn>2);
        humanDraws=botDraws=0;humanGain=botGain=false;
        drawn.Clear();usedTriggers.Clear();
        fresh.RemoveWhere(id=>Active.Find(id)!=null);
        playedLand=false;
        Trace("Untap · "+Who(HumanTurn),"502");
    }
    void NextStep()
    {
        botPassed=false;humanPool=botPool="";
        if(Step==DuelStep.Cleanup)
        {
            if(Active.Hand.Count<=7){HumanTurn=!HumanTurn;Begin();return;}
            Step=DuelStep.End;
        }
        Step=Step switch
        {
            DuelStep.Upkeep when turn==1 && FreeMulligan==0=>DuelStep.Main,
            DuelStep.Attack when attack.Count==0=>DuelStep.EndCombat,
            DuelStep.Block when !HasInitiative()=>DuelStep.Damage,
            _=>Step+1
        };
        Trace(Phase+" · "+Who(HumanTurn),Step switch {
            DuelStep.Draw=>"504.1",DuelStep.Main when turn==1 && FreeMulligan==0=>"103.8a",
            DuelStep.Attack=>"508.1",DuelStep.Block=>"509.1",DuelStep.FirstStrike=>"510.4",
            DuelStep.Damage=>"510.1",DuelStep.Cleanup=>"514.1",_=>"117.3a"});
        switch(Step)
        {
            case DuelStep.Upkeep: Upkeep();break;
            case DuelStep.Draw:
                DrawOne(Active);
                if(Step!=DuelStep.Result) {Emit(Signal.DrawStep,Active);Trigger(Active,Op.Library);}
                break;
            case DuelStep.Combat:Emit(Signal.Combat,Active);break;
            case DuelStep.Attack:
                if(HumanTurn) declaring=true;
                else {AutoAttack();Declare();}
                break;
            case DuelStep.Block:
                if(!HumanTurn) declaring=true;
                else {AutoBlock();ConfirmBlocks();}
                break;
            case DuelStep.FirstStrike: CombatDamage(true);break;
            case DuelStep.Damage: CombatDamage(false);break;
            case DuelStep.EndCombat: attack.Clear();blocks.Clear();blocked.Clear();firstStrikers.Clear();break;
            case DuelStep.End:Emit(Signal.EndStep,Active);break;
            case DuelStep.Cleanup:
                foreach(var c in Observers().Where(p=>p.BonusPower!=0)) Controller(c).Boost(c.Id,-c.BonusPower);
                if(HumanTurn && You.Hand.Count>7) Choice=Decision.Discard;
                else
                {
                    while(Active.Hand.Count>7) DiscardOne(Active,Active.In(Hand).MinBy(c=>IsLand(c)?0:Threat(c))!);
                    wounds.Clear();
                }
                break;
        }
    }
    void DiscardOne(PracticeTable owner,PlayCard c)
    {
        owner.Move(c.Id,Graveyard); drawn.Remove(c.Id);Emit(Signal.Discard,owner,c);
        Trace(Who(owner==You)+" défausse "+c.Copy.Name,"514.1");
    }
    public string Discard(Guid id)
    {
        if(Choice!=Decision.Discard || You.Find(id) is not {Zone:Hand} c) return Refuse("Cannot","514.1");
        Remember("la défausse");DiscardOne(You,c);
        if(You.Hand.Count<=7){wounds.Clear();Choice=Decision.None;Pump();}
        return "";
    }
    void Trigger(PracticeTable owner,params Op[] types)
    {
        foreach(var c in owner.In(Field))
            foreach(var op in Abilities(c))
                if(types.Contains(op.Code)) Push(new(owner==You,c,op));
    }
    void Push(StackItem item)
    {
        stack.Add(item with {Waiting=true});
        Trace(Who(item.Human)+" · trigger → Stack · "+item.Source.Copy.Name+" · "+EffectLabel(item),"603.3 · 113.7a",oracle:item.Effect.Clause);
    }

    void DrawOne(PracticeTable owner)
    {
        bool human=owner==You;
        if((human?humanDraws:botDraws)>0 && You.In(Field).Concat(Bot.In(Field)).Any(c=>Can(c,Op.LimitDraw)))
        {
            Trace("Pioche interdite · limite atteinte","121.2b");return;
        }
        if(You.In(Field).Concat(Bot.In(Field)).FirstOrDefault(c=>Can(c,Op.SkipDraw)) is {} portal)
        {
            Trace("Pioche remplacée · "+portal.Copy.Name,"614.1b · 614.11a",oracle:Rules(portal)!.Text);return;
        }
        if(owner.In(Library).FirstOrDefault() is not {} card) {Finish(human?-1:1);return;}
        owner.Draw();
        if(human) humanDraws++; else botDraws++;
        exposure++;drawn.Add(card.Id);Emit(Signal.Draw,owner);
        Trace(Who(human)+" · une carte piochée","121.1 · 121.2");
    }
    public PlayCard[] Eligible=>Choice==Decision.SelectCards?Candidates(You):[];
    PlayCard[] Candidates(PracticeTable t)=>t.In(Hand).Where(c=>drawn.Contains(c.Id)).ToArray();
    public string LibraryDraw(bool accept)
    {
        if(Choice!=Decision.Library) return Refuse("Cannot","608.2");
        Remember("le choix de Sylvan Library");
        LibraryStart(accept);Pump();return "";
    }
    void LibraryStart(bool accept)
    {
        var item=stack[^1];
        var owner=Side(item.Human);
        Trace(Who(item.Human)+" · Sylvan Library · "+(accept?"piocher deux cartes":"passer"),
            "504.1 · 603.3 · 121.2",oracle:item.Effect.Clause);
        if(accept)
        {
            DrawOne(owner);
            if(Step!=DuelStep.Result) DrawOne(owner);
            if(Step==DuelStep.Result) return;
            var options=Candidates(owner);
            if(options.Length>0)
            {
                if(item.Human) {Choice=Decision.SelectCards;return;}
                var plan=TrainingAgent.Library(options.Select(c=>(c.Id,Value:Threat(c),Land:IsLand(c))).ToArray(),owner.Life);
                LibraryFinish(owner,plan);return;
            }
        }
        stack.Remove(item);Choice=Decision.None;
    }
    public string LibraryKeep(params LibraryPlan[] plans)
    {
        var choices=Eligible;
        if(Choice!=Decision.SelectCards || plans.Length!=Math.Min(2,choices.Length) ||
            plans.Select(p=>p.Card).Distinct().Count()!=plans.Length ||
            plans.Any(p=>!choices.Any(c=>c.Id==p.Card))) return Refuse("Cannot","608.2");
        if(plans.Count(p=>p.Pay)*4>You.Life) return Refuse("Cannot","119.4","Paiement impossible avec tes PV actuels.");
        Remember("le paiement de Sylvan Library");
        LibraryFinish(You,plans);Pump();return "";
    }
    void LibraryFinish(PracticeTable owner,LibraryPlan[] plans)
    {
        int cost=4*plans.Count(p=>p.Pay);
        foreach(var p in plans.Where(p=>!p.Pay).Reverse())
        {
            owner.Move(p.Card,Library);drawn.Remove(p.Card);
        }
        var item=stack.Last(i=>i.Effect.Code==Op.Library && !i.Waiting);stack.Remove(item);
        foreach(var p in plans.Where(p=>p.Pay)) Lose(owner,4);
        Trace(Who(owner==You)+$" · Sylvan Library · {cost} PV payés · {plans.Count(p=>!p.Pay)} carte(s) remise(s)",
            "119.4 · 121.2","Paiement de vie sans blessures. Ordre privé.",item.Effect.Clause);
        Choice=Decision.None;
    }
}
