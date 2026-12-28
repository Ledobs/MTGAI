using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public enum DuelStep { Opening, Untap, Upkeep, Draw, Main, Combat, Attack, Block, FirstStrike, Damage, EndCombat, Second, End, Cleanup, Result }
public enum Decision { None, Library, SelectCards, Commander, Discard, Artist, Assistance, Order, RecoverTarget, RecoverPay, Review, Proliferate, GraveTarget, MayReturn, ProgramMode, ProgramTarget, ProgramOption, Search, Inspect, OptionalSacrifice, SearchOffer, CounterPayment, PlayerSacrifice, AuraColor, LoyaltySacrifice, PrepareTarget, CopyGrave, CopyTarget, Thinking, NameCard, SelectTop }
public sealed record HandState(int Turn,bool ActiveHuman,DuelStep Step,int You,int Bot,int YourLibrary,int BotLibrary);
public record DrawEvent(int Turn,bool ActiveHuman,bool RecipientHuman,bool TurnDraw,string Source);
public record DuelEvent(string Key,params object[] Args)
{
    public int DecisionId {get;init;}
    public string Detail {get;init;}="";
    public string Rule {get;init;}="";
    public string Oracle {get;init;}="";
    public string Tactic {get;init;}="";
    public string Context {get;init;}="";
    public HandState? Hands {get;init;}
    public DrawEvent? Draw {get;init;}
    public DuelFacts? Facts {get;init;}
}
public record StackItem(bool Human,PlayCard Source,Instruction Effect,Guid? Target=null,bool Spell=false,
    double X=0,double Y=0,int Amount=0,bool Waiting=false,int? TargetInstance=null,PlayCard? EventCard=null,int LastPower=0,int LastToughness=0,bool Offspring=false)
{
    // A single permanent can put several distinct abilities on the stack.
    public StackItem? Original {get;init;}
    public bool IsCopy {get;init;}
    public Guid Key {get;init;}=Guid.NewGuid();
    public System.Collections.Immutable.ImmutableArray<PlayCard> Group {get;init;}=[];
    public System.Collections.Immutable.ImmutableArray<Guid> Players {get;init;}=[];
}
public record LibraryPlan(Guid Card,bool Pay);

public sealed partial class TrainingMatch
{
    readonly IReadOnlyDictionary<string,OracleCard> index;
    TrainingDeck player;
    readonly TrainingDeck opponent;
    public TrainingDeck Player=>player;
    public TrainingDeck Opponent=>opponent;
    public int Life {get;}
    public int Target {get;}
    public int Seed {get;}
    public bool Strict {get;private set;}
    public bool Assisted {get;private set;}
    public string Format {get;}
    public string Mode=>Assisted?"Assisté":Strict?"Strict":"Entraînement";
    public int Wins {get;private set;}
    public int Losses {get;private set;}
    public int GameNumber {get;private set;}
    public bool Complete=>Wins>=Target || Losses>=Target;
    public bool Starts=>humanFirst;
    public PracticeTable You {get;private set;}=null!;
    public PracticeTable Bot {get;private set;}=null!;
    public DuelStep Step {get;private set;}
    public Decision Choice {get;private set;}
    public bool HumanTurn {get;private set;}
    public bool Priority=>Choice==Decision.None && !declaring && Step is not (DuelStep.Result or DuelStep.Opening or DuelStep.Untap) && (Step!=DuelStep.Cleanup || cleanupPriority);
    public bool BotPassed=>botPassed;
    public bool Declaring=>declaring;
    public HashSet<DuelStep> Stops {get;}=[];
    public bool StopAll {get;set;}
    public bool AutoPass {get;set;}=true;
    public bool PauseAfterResolution {get;set;}
    public bool SkipNormalDraw=>turn==1 || PlayerEffects(Active,EffectKind.SkipDrawStep).Any();
    public void GuideTurns()
    {
        Stops.UnionWith([DuelStep.Upkeep,DuelStep.Draw,DuelStep.Main,DuelStep.End]);
        PauseAfterResolution=true;
    }
    public string Problem {get;private set;}="";
    public string LastReason {get;private set;}="";
    public bool FreeCast(PracticeTable owner,PlayCard card)=>Can(card,Op.FreeCommander) && owner.In(Field).Any(c=>c.Commander);
    public string Pool(bool human)=>human?humanPool:botPool;
    public IReadOnlyList<StackItem> StackItems=>Choice is Decision.Discard or Decision.SearchOffer or Decision.Search || resume!=null?stack.Where(i=>!i.Waiting).ToArray():stack;
    public IReadOnlyList<DuelEvent> Log=>log;
    public IReadOnlySet<Guid> Attackers=>attack;
    public IReadOnlyDictionary<Guid,Guid> Blocks=>blocks; // blocker -> attacker
    public int Tax(PlayCard card)=>2*casts.GetValueOrDefault(card.Id);
    public int CommanderDamage(PlayCard card)=>damage.GetValueOrDefault(card.Id);
    public int Owed=>Step==DuelStep.Opening?Math.Max(0,You.Hand.Count-7+You.Mulligans-FreeMulligan):0;
    int FreeMulligan=>Format=="brawl"?1:0;
    public bool CanRedraw=>Step==DuelStep.Opening && You.Mulligans<7+FreeMulligan && You.CanMulligan;
    public const string Brewer="Dina, Essence Brewer";
    public const string RulesEdition="CR · 2026-11-06";
    public const string RulesUrl="https://media.wizards.com/2026/downloads/MagicCompRules%2020261106.txt";
    public const string LibraryUrl="https://media.wizards.com/2023/downloads/DMR_Release_Notes/EN_MTGDMR_ReleaseNotes_20221129.pdf#page=34";
    readonly bool zonePrograms,hasRecipes;
    readonly Dictionary<string,Script> programs=new(StringComparer.OrdinalIgnoreCase);
    HashSet<(Guid,int,Instruction)> usedTriggers=[];
    HashSet<(Guid,int)> drawn=[];
    HashSet<Guid> fresh=[],attack=[],blocked=[],firstStrikers=[];
    Dictionary<Guid,int> casts=[],damage=[],wounds=[];
    Dictionary<Guid,Guid> blocks=[];
    List<DuelEvent> log=[];
    List<StackItem> stack=[],endCombat=[];
    List<Guid> returning=[];
    bool humanGain,botGain,humanFirst,playedLand,declaring,botPassed;
    (int Deaths,int Entries) humanEvents,botEvents;
    int turn,exposure,humanDraws,botDraws,humanSpells,botSpells;
    public int DrawsThisTurn(bool human)=>human?humanDraws:botDraws;
    string humanPool="",botPool="";
    public int Turn=>turn;
    public PlayCard? PendingCommander=>returning.Count>0?You.Find(returning[0]):null;
    public TrainingMatch(TrainingDeck player,TrainingDeck opponent,IReadOnlyDictionary<string,OracleCard> index,
        int life,bool bestOfThree,bool playerStarts,int? seed=null,bool strict=false,string? format=null,bool practice=false)
    {
        bool compatible=practice && !strict
            ?player.CanPractice && opponent.CanPractice && (player.Leaders>0)==(opponent.Leaders>0)
            :player.Fits(player.Leaders>0) && opponent.Fits(player.Leaders>0);
        if(!compatible || life is not (20 or 40))
            throw new ArgumentException(nameof(player));
        this.player=player; this.opponent=opponent; this.index=index;
        Format=format??(player.Leaders==0?"":life==40?"commander":"duel");
        Strict=strict;
        if(strict && new[]{player,opponent}.Any(d=>TrainingOracle.Verify(d,index,Format).Length!=0))
            throw new ArgumentException("Liste non vérifiée pour ce profil.");
        foreach(var row in player.Lines.Concat(opponent.Lines))
            if(index.TryGetValue(DeckStudy.Canonical(row.Name),out var c)) programs.TryAdd(c.Name,TrainingOracle.Compile(c));
        hasGoals=programs.Values.Any(s=>s.Instructions.Any(a=>a.Plan is {Condition:not null} p &&
            p.Steps.Any(e=>e.Kind==EffectKind.Win)));
        hasRecipes=programs.Values.SelectMany(p=>p.Instructions).Any(a=>a.Recipe!=null);
        zonePrograms=programs.Values.SelectMany(p=>p.Instructions).Any(a=>a.Plan is {Zone:Graveyard or Exile});
        forestSource=programs.Values.Any(p=>p.Has(Op.AllForest));
        swampSource=programs.Values.Any(p=>p.Has(Op.AllSwamp));
        Life=life;Target=bestOfThree?2:1;Seed=seed??Random.Shared.Next();
        Strategy=TrainingAgent.Study(opponent,index);
        Start(playerStarts);
    }
    public Script? Program(string name)=>index.GetValueOrDefault(DeckStudy.Canonical(name)) is {} r?
        programs.GetValueOrDefault(r.Name)??TrainingOracle.Compile(r):null;
    public OracleCard? Rules(PlayCard c)=>c.SpellFace??(c.Definition!=null?null:index.GetValueOrDefault(DeckStudy.Canonical(c.Copy.Name)));
    public bool IsLand(PlayCard c)=>Rules(c)?.Land==true;
    public bool Creature(PlayCard c)=>!c.EnchantmentOnly && (c.Definition is {} token?token.CardType.Contains("Creature"):Rules(c)?.Type.Split(" // ")[0].Contains("Creature")==true || c.Token && c.Copy.Name.Contains('/'));
    public int Power(PlayCard c)=>Math.Max(0,(c.Silenced?0:c.Offspring?1:c.Definition?.Power??Rules(c)?.Power??(Creature(c)?1:0))+c.Counters-c.MinusCounters+c.BonusPower+StaticBonus(c,false));
    public int Health(PlayCard c)=>(c.Silenced?2:c.Offspring?1:c.Definition?.Toughness??Rules(c)?.Toughness??(Creature(c)?1:0))+c.Counters-c.MinusCounters+c.BonusToughness+StaticBonus(c,true);
    public bool Has(PlayCard c,string word)=>c.Granted.Split(',').Contains(word,StringComparer.OrdinalIgnoreCase) ||
        !c.Silenced && (Rules(c) is {Text:""} r && r.Keywords?.Contains(word,StringComparer.OrdinalIgnoreCase)==true ||
        Abilities(c).Any(a=>a.Code==Op.Keyword && a.Clause.Split(", ").Contains(word,StringComparer.OrdinalIgnoreCase)) ||
        c.Definition?.Keywords.Contains(word,StringComparer.OrdinalIgnoreCase)==true ||
        c.Definition==null && c.Kind==TokenKind.Faerie && word=="Flying" ||
        c.Zone==Field && Creature(c) && StaticEffects(c).Any(e=>e.Kind==EffectKind.Grant && e.Keyword.Equals(word,StringComparison.OrdinalIgnoreCase)));
    bool Sick(PlayCard c)=>fresh.Contains(c.Id) && Creature(c) && !Has(c,"Haste");
    bool Can(PlayCard c,Op op)=>!c.Silenced && (c.Definition is {} token?token.Abilities.Any(a=>a.Code==op):Program(c.CopiedFrom??c.Copy.Name)?.Has(op)==true);
    PracticeTable Side(bool human)=>human?You:Bot;
    PracticeTable Active=>Side(HumanTurn);
    PlayCard? Find(Guid id)=>You.Find(id)??Bot.Find(id);
    static string Who(bool human)=>human?"Toi":"IA";
    public static string StepName(DuelStep step)=>step switch {
        DuelStep.Opening=>"Opening Hand",DuelStep.Untap=>"Untap",DuelStep.Upkeep=>"Upkeep",DuelStep.Draw=>"Draw",
        DuelStep.Main=>"First Main Phase",DuelStep.Combat=>"Beginning of Combat",DuelStep.Attack=>"Declare Attackers",
        DuelStep.Block=>"Declare Blockers",DuelStep.FirstStrike=>"First Strike Damage",DuelStep.Damage=>"Combat Damage",
        DuelStep.EndCombat=>"End of Combat",DuelStep.Second=>"Second Main Phase",DuelStep.End=>"End Step",
        DuelStep.Cleanup=>"Cleanup",_=>"Bilan"};
    public string Phase=>StepName(Step);
    public string Status=>$"T{turn} · {Who(HumanTurn)} · {Phase} · {You.Life}/{Bot.Life} PV · Stack {stack.Count(i=>!i.Waiting)} · {Mode}";
    public HandState HandSnapshot()=>new(Turn,HumanTurn,Step,You.Hand.Count,Bot.Hand.Count,You.Remaining,Bot.Remaining);
    void Note(string key,params object[] args)
    {
        if(!Simulation || Step==DuelStep.Result) log.Add(new(key,args){DecisionId=current,Context=Status,Hands=Simulation?null:HandSnapshot(),Facts=Simulation?null:Capture()});
    }
    void Trace(string text,string rule="",string detail="",string oracle="",string tactic="",StackItem? action=null,bool? payer=null,DrawEvent? draw=null)
    {
        if(!Simulation || Step==DuelStep.Result) log.Add(new("Trace",text){DecisionId=current,Context=Status,Hands=Simulation?null:HandSnapshot(),Rule=rule,Detail=detail,Oracle=oracle,Tactic=tactic,
            Draw=draw,Facts=Simulation?null:Capture(action,payer)});
    }
    string Refuse(string reason,string rule,string detail="")
    {
        LastReason=detail;
        log.Add(new("Refused",reason){Rule=rule,Detail=detail,Context=Status,DecisionId=current,Facts=Simulation?null:Capture()});
        return reason;
    }
    void Start(bool first)
    {
        humanFirst=HumanTurn=first;
        GameNumber++;
        learned=null;ModelDecisions=ModelFallbacks=0;Thinking=null;candidates=[];attackOptions=[];chosenLine=null;
        Bot=opponent.Deal(index,Life,unchecked(Seed+GameNumber-1));
        You=player.Deal(index,Life,unchecked(Seed+GameNumber-1+100003));
        flashTurn.Clear();untapUsed.Clear();blessings.Clear();emblems.Clear();delayed.Clear();attackedWalkers.Clear();
        fresh.Clear(); casts.Clear(); damage.Clear(); attack.Clear(); blocks.Clear(); usedTriggers.Clear();
        drawn.Clear(); wounds.Clear(); blocked.Clear(); firstStrikers.Clear(); stack.Clear(); endCombat.Clear(); returning.Clear();
        undo.Clear();redo.Clear();current=0;
        humanEvents=botEvents=default;
        normalDrawProcessed=false;
        turn=humanDraws=botDraws=humanSpells=botSpells=0; humanPool=botPool=Problem=LastReason="";
        playedLand=declaring=botPassed=cleanupPriority=false;resume=null;
        Choice=Decision.None;
        Step=DuelStep.Opening;
        for(int i=0;i<3 && RedrawBot();i++) Bot.Mulligan();
        for(int i=FreeMulligan;i<Bot.Mulligans;i++)
        {
            var cut=Bot.In(Hand).OrderByDescending(c=>IsLand(c)?(Bot.In(Hand).Count(IsLand)>3?99:-1):Rules(c)?.Value).First();
            Bot.Move(cut.Id,Library,bottom:true);
        }
        Note(first?"YouStart":"BotStart",GameNumber);
        Trace("Battlefield vide · Command Zone séparée","903.6 · 702.124b",
            string.Join(" / ",You.In(Command).Concat(Bot.In(Command)).Select(c=>c.Copy.Name))+" · "+RulesEdition);
    }
    public void Again(bool first)
    {
        if(Step==DuelStep.Result && !Complete) Start(first);
    }
    public bool CanBoard=>Step==DuelStep.Result && !Complete && player.Leaders==0 &&
        player.Lines.Any(c=>c.Zone==DeckZone.Sideboard);
    public bool Swap(string outgoing,string incoming)
    {
        if(!CanBoard || !index.ContainsKey(DeckStudy.Canonical(incoming))) return false;
        var rows=player.Lines.SelectMany(c=>Enumerable.Repeat(c with {Quantity=1},c.Quantity)).ToArray();
        int a=Array.FindIndex(rows,c=>c.Name==outgoing && c.Zone==DeckZone.Main);
        int b=Array.FindIndex(rows,c=>c.Name==incoming && c.Zone==DeckZone.Sideboard);
        if(a<0 || b<0) return false;
        rows[a]=rows[a] with {Zone=DeckZone.Sideboard};
        rows[b]=rows[b] with {Zone=DeckZone.Main};
        var next=player with {Lines=rows,Prints=null};
        if(Strict && TrainingOracle.Verify(next,index,Format).Length>0) return false;
        player=next;
        return true;
    }

    public void Concede() { if(Step!=DuelStep.Result) {Remember("la concession"); Finish(-1,"Concession","104.3a");} }
    public string ResultReason=>Step==DuelStep.Result?log.LastOrDefault(e=>e.Key=="Trace")?.Detail??"":"";
    void Finish(int result,string reason,string rule)
    {
        if(result>0) Wins++;
        if(result<0) Losses++;
        // Triggers waiting for priority never reach the stack once the game ends.
        stack.RemoveAll(i=>i.Waiting);
        Choice=Decision.None;declaring=false;
        Step=DuelStep.Result;
        Trace("Bilan · "+Mode+" · "+reason,rule,reason);
        Note(result>0?"Win":result<0?"Loss":"DrawGame",Wins,Losses);
    }
    public void Check()
    {
        if(Step==DuelStep.Result) return;
        List<string> reasons=[],rules=[];
        bool Dead(PracticeTable t,PracticeTable other)
        {
            string who=Who(t==You);
            int before=reasons.Count;
            if(t.Life<=0){reasons.Add(who+" · "+t.Life+" PV");rules.Add("704.5a");}
            if(t.Poison>=10){reasons.Add(who+" · "+t.Poison+" poison");rules.Add("704.5c");}
            if(Life==40)
                foreach(var (id,n) in damage)
                    if(n>=21 && other.Find(id) is {} leader)
                    {
                        reasons.Add(leader.Copy.Name+" · "+n+" blessures de commandant sur "+who);
                        rules.Add("903.10a");
                    }
            return before!=reasons.Count;
        }
        bool a=Dead(You,Bot),b=Dead(Bot,You);
        if(a || b) Finish(a==b?0:a?-1:1,string.Join(" / ",reasons),string.Join(" · ",rules.Distinct()));
    }

    public void Redraw()
    {
        if(!CanRedraw) return;
        Remember("le mulligan"); You.Mulligan(); exposure++;
        Trace("Nouvelle main · "+Owed+" à remettre","103.5");
    }
    public string Bottom(PlayCard card)
    {
        if(Owed==0 || You.Find(card.Id)?.Zone!=Hand) return Refuse("Cannot","103.5");
        Remember("la remise sous la Library");
        You.Move(card.Id,Library,bottom:true);
        Trace("Une carte remise sous la Library","103.5");
        return "";
    }
}
