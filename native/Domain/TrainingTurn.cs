using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    public string Advance()
    {
        if(Step==DuelStep.Result || Choice!=Decision.None) return Refuse("Cannot","117.4");
        if(Owed>0) return Refuse("MustBottom","103.5");
        if(declaring && Step==DuelStep.Attack && !CanAffordAttack)
            return Refuse("NeedMana","508.1g · 508.1j","Coût d’attaque · {"+AttackCost+"}. Retire un attaquant ou produis le mana avant la déclaration.");
        if(declaring && Step==DuelStep.Block && attack.Any(a=>Find(a) is {} c && Has(c,"Menace") && blocks.Values.Count(v=>v==a)==1))
            return Refuse("BadBlock","702.111b","La menace exige au moins deux bloqueurs.");
        // Passing on one's own cast and its automatic consequences belong to that cast.
        if(stack.Count==0 || undo.LastOrDefault()?.Card==null || !stack.Any(i=>i.Human && i.Source.Id==undo[^1].Card))
            Remember(Step==DuelStep.Opening?"la main de départ":declaring?"la déclaration · "+Phase:"le passage · "+Phase);
        bool resolved=false;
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
        else resolved=Pass();
        Pump(resolved && PauseAfterResolution);
        return "";
    }
    bool Pass()
    {
        if(!botPassed && BotAction()) return false;
        botPassed=false;
        if(stack.Count>0)
        {
            if(stack[^1].Waiting || resume!=null || Choice!=Decision.None)
                throw new InvalidOperationException("Stack has an unresolved selection.");
            if(Simulation) SimulatedResolutions++;
            resolving=true;
            try { ResolveTop(); }
            finally { resolving=false; }
            return true;
        }
        NextStep();return false;
    }
    // At every return the human has a decision, priority or a result. The agent has passed
    // when it received priority first. No async continuation can outlive an undo.
    void Pump(bool stopAfterResolution=false)
    {
        while(Step!=DuelStep.Result && Choice==Decision.None)
        {
            Check();
            if(Step==DuelStep.Result) break;
            PendingTriggers();
            if(Choice!=Decision.None || declaring) return;
            if(Step==DuelStep.Cleanup && stack.Count>0) cleanupPriority=true;
            if(Step==DuelStep.Untap || Step==DuelStep.Cleanup && !cleanupPriority){NextStep();continue;}
            if(!HumanTurn && !botPassed)
            {
                if(BotAction()) continue;
                botPassed=true;
            }
            if(stopAfterResolution || stack.Count>0 || StopAll || Stops.Contains(Step) || !AutoPass ||
                HumanTurn && Step is DuelStep.Main or DuelStep.Second || CanRespond()) return;
            Pass();
        }
    }
    bool normalDrawProcessed;
    void Begin()
    {
        normalDrawProcessed=false;
        untapUsed.Clear();turn++;Step=DuelStep.Untap;
        Active.BeginTurn(turn>2);
        humanEvents=botEvents=default;
        humanDraws=botDraws=humanSpells=botSpells=0;humanGain=botGain=false;
        drawn.Clear();usedTriggers.Clear();
        fresh.RemoveWhere(id=>Active.Find(id)!=null);
        playedLand=false;
        Trace("Untap · "+Who(HumanTurn),"502");
    }
    void NextStep()
    {
        if(stack.Count!=0 || resume!=null || Choice!=Decision.None || resolving || declaring)
            throw new InvalidOperationException("Pending action at a phase boundary.");
        botPassed=false;humanPool=botPool="";
        if(Step==DuelStep.Cleanup)
        {
            if(!cleanupPriority){HumanTurn=!HumanTurn;Begin();return;}
            // CR 514.3a. Passing on an empty stack starts another cleanup, even at seven cards.
            cleanupPriority=false;Step=DuelStep.End;
        }
        if(Step==DuelStep.Upkeep && turn==1) Trace(Who(HumanTurn)+" · première Draw Step sautée en duel","103.8a");
        Step=Step switch
        {
            DuelStep.Upkeep when SkipNormalDraw=>DuelStep.Main,
            DuelStep.Attack when attack.Count==0=>DuelStep.EndCombat,
            DuelStep.Block when !HasInitiative()=>DuelStep.Damage,
            _=>Step+1
        };
        Trace(Phase+" · "+Who(HumanTurn),Step switch {
            DuelStep.Draw=>"504.1",DuelStep.Main when turn==1=>"103.8a",
            DuelStep.Attack=>"508.1",DuelStep.Block=>"509.1",DuelStep.FirstStrike=>"510.4",
            DuelStep.Damage=>"510.1",DuelStep.Cleanup=>"514.1",_=>"117.3a"});
        switch(Step)
        {
            case DuelStep.Upkeep: Upkeep();break;
            case DuelStep.Draw:
                if(normalDrawProcessed || SkipNormalDraw || Choice!=Decision.None || stack.Count!=0 || resolving)
                    throw new InvalidOperationException("Unexpected draw step.");
                normalDrawProcessed=true;
                if(Simulation) SimulatedDrawSteps++;
                DrawOne(Active,null);
                if(Step!=DuelStep.Result)
                {
                    Emit(Signal.DrawStep,Active);
                    Trace("Draw Step · "+Who(HumanTurn)+" · "+DrawsThisTurn(HumanTurn)+" pioche(s) ce tour · "+
                        stack.Count(i=>i.Waiting)+" trigger(s) en attente","504.1 · 504.2 · 603.2");
                }
                break;
            case DuelStep.Combat:Emit(Signal.Combat,Active);break;
            case DuelStep.Attack:
                if(HumanTurn) declaring=true;
                else {AutoAttack();if(!ChooseAttack()) Declare();}
                break;
            case DuelStep.Block:
                if(!HumanTurn) declaring=true;
                else {AutoBlock();ConfirmBlocks();}
                break;
            case DuelStep.FirstStrike: CombatDamage(true);break;
            case DuelStep.Damage: CombatDamage(false);break;
            case DuelStep.EndCombat:
                foreach(var delayed in endCombat) Push(delayed);
                endCombat.Clear();break;
            case DuelStep.Second:attackedWalkers.Clear();delayed.Clear();attack.Clear();blocks.Clear();blocked.Clear();firstStrikers.Clear();break;
            case DuelStep.End:Emit(Signal.EndStep,Active);break;
            case DuelStep.Cleanup:
                int excess=Excess(Active);
                Trace($"{Who(HumanTurn)} · Cleanup · main {Active.Hand.Count} · {excess} à défausser","514.1");
                if(excess>0 && Active==You){Choice=Decision.Discard;break;}
                for(int i=0;i<excess;i++) DiscardOne(Active,BotDiscard(Active),true);
                EndOfTurnEffects();
                break;
        }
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
        Trace(Who(item.Human)+" · trigger en attente · "+item.Source.Copy.Name+" · "+EffectLabel(item),"603.3 · 113.7a",oracle:item.Effect.Clause,action:item);
    }

    // A null source is reserved for the normal turn-based action (CR 504.1).
    // Every other draw must identify its resolving spell or ability.
    void DrawOne(PracticeTable owner,StackItem? source)
    {
        bool turnDraw=source==null;
        if(turnDraw && (!normalDrawProcessed || Step!=DuelStep.Draw || owner!=Active || turn<=1 || stack.Count!=0 || resolving))
            throw new InvalidOperationException("Draw step outside active player priority.");
        bool human=owner==You;
        if(PlayerEffects(owner,EffectKind.DrawLimit).Any(e=>(human?humanDraws:botDraws)>=e.Amount))
        {
            Trace(Who(human)+" · pioche interdite · limite atteinte","121.2b");return;
        }
        if(PlayerEffects(owner,EffectKind.ReplaceDraw).Any())
        {
            Trace(Who(human)+" · pioche remplacée","614.1b · 614.11a");return;
        }
        if(owner.In(Library).FirstOrDefault() is not {} card) {Finish(human?-1:1,Who(human)+" · pioche sur Library vide","704.5b");return;}
        owner.DrawFromLibrary();
        if(human) humanDraws++; else botDraws++;
        exposure++;drawn.Add((card.Id,owner.Find(card.Id)!.Instance));
        string cause=source?.Source.Copy.Name??"étape de pioche";
        Trace($"T{Turn} · {Who(human)} · une carte piochée · {cause}","121.1 · 121.2",
            turnDraw?"Pioche normale du joueur actif.":"Effet de "+cause,oracle:source?.Effect.Clause??"",
            draw:new(Turn,HumanTurn,human,turnDraw,cause));
        Emit(Signal.Draw,owner,amount:human?humanDraws:botDraws);
    }
}
