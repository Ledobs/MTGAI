namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    // Timelines never invoke a zone change, a trigger or the agent. Cards and stack entries are immutable.
    sealed record Frame(PracticeTable You,PracticeTable Bot,DuelStep Step,Decision Choice,bool Human,bool Land,bool HumanGain,bool BotGain,
        bool Declaring,bool BotPassed,bool NormalDrawProcessed,int Turn,int Seen,int HumanDraws,int BotDraws,int HumanSpells,int BotSpells,int Wins,int Losses,
        string Pool,string BotPool,string Problem,bool Assisted,int Current,HashSet<Guid> Fresh,
        HashSet<(Guid,int,Instruction)> Used,HashSet<Guid> Attack,HashSet<(Guid,int)> Drawn,HashSet<Guid> Blocked,HashSet<Guid> FirstStrikers,
        Dictionary<Guid,int> Casts,Dictionary<Guid,int> Damage,Dictionary<Guid,int> Wounds,
        Dictionary<Guid,Guid> Blocks,List<StackItem> Stack,List<StackItem> EndCombat,List<Guid> Returning,List<DuelEvent> Log,HashSet<Guid> UntapUsed,HashSet<bool> Blessings,bool Cleanup,Continuation? Resume,(int,int) HumanEvents,(int,int) BotEvents,List<StackItem> Delayed,List<StackItem> Emblems,Dictionary<Guid,(Guid,int)> Walkers,HashSet<bool> Flash);
    sealed record Point(int Id,string Name,Guid? Card,Frame Before);
    readonly List<Point> undo=[],redo=[];
    int serial,current;
    Frame Save()=>new(You.Fork(),Bot.Fork(),Step,Choice,HumanTurn,playedLand,humanGain,botGain,declaring,botPassed,normalDrawProcessed,turn,exposure,
        humanDraws,botDraws,humanSpells,botSpells,Wins,Losses,humanPool,botPool,Problem,Assisted,current,[..fresh],[..usedTriggers],
        [..attack],[..drawn],[..blocked],[..firstStrikers],new(casts),new(damage),new(wounds),new(blocks),[..stack],[..endCombat],[..returning],[..log],[..untapUsed],[..blessings],cleanupPriority,resume,humanEvents,botEvents,[..delayed],[..emblems],new(attackedWalkers),[..flashTurn]);
    void Restore(Frame f)
    {
        flashTurn=f.Flash;attackedWalkers=f.Walkers;delayed=f.Delayed;emblems=f.Emblems;
        cleanupPriority=f.Cleanup;resume=f.Resume;humanEvents=f.HumanEvents;botEvents=f.BotEvents;
        You=f.You; Bot=f.Bot; Step=f.Step; Choice=f.Choice; HumanTurn=f.Human; playedLand=f.Land;humanGain=f.HumanGain;botGain=f.BotGain;
        declaring=f.Declaring; botPassed=f.BotPassed; normalDrawProcessed=f.NormalDrawProcessed; turn=f.Turn; exposure=f.Seen; humanDraws=f.HumanDraws;
        botDraws=f.BotDraws;humanSpells=f.HumanSpells;botSpells=f.BotSpells; Wins=f.Wins; Losses=f.Losses; humanPool=f.Pool; botPool=f.BotPool;
        Problem=f.Problem; current=f.Current; Assisted=f.Assisted; fresh=f.Fresh; usedTriggers=f.Used;
        attack=f.Attack; drawn=f.Drawn; blocked=f.Blocked; firstStrikers=f.FirstStrikers; casts=f.Casts; damage=f.Damage; wounds=f.Wounds;
        blocks=f.Blocks; stack=f.Stack; endCombat=f.EndCombat; returning=f.Returning; log=f.Log;untapUsed=f.UntapUsed;blessings=f.Blessings; LastReason="";
    }
    void Remember(string name,Guid? card=null)
    {
        if(Simulation) return;
        redo.Clear();
        undo.Add(new(++serial,name,card,Save()));
        current=serial;
    }
    public string? UndoLabel=>undo.LastOrDefault()?.Name;
    public string? RedoLabel=>redo.LastOrDefault()?.Name;
    public int Before(Guid id)=>undo.LastOrDefault(p=>p.Card==id)?.Id??0;
    public bool Available(int id)=>undo.Any(p=>p.Id==id);
    public string? Warning(int id=0)
    {
        var p=id==0?undo.LastOrDefault():undo.Find(p=>p.Id==id);
        if(p==null) return null;
        bool seen=p.Before.Seen!=exposure || p.Before.Choice is Decision.SelectCards or Decision.Inspect or Decision.SelectTop;
        if(!seen && !Strict && id==0) return null;
        return $"Reprendre avant {p.Name} et annuler {undo.Count-undo.IndexOf(p)} décision(s) ? "+
            $"Retour au tour {p.Before.Turn}, {StepName(p.Before.Step)}, {p.Before.You.Life}/{p.Before.Bot.Life} PV. "+
            (seen?"Des actions de l’IA ou des informations révélées seront annulées. ":"")+
            (Strict?"Le résultat passera en entraînement.":"");
    }
    public bool Undo(int id=0,bool confirmed=false)
    {
        if(Choice==Decision.Thinking || undo.Count==0 || id!=0 && !Available(id) || !confirmed && Warning(id)!=null) return false;
        Strict=false;
        Point p;
        do
        {
            p=undo[^1];undo.RemoveAt(undo.Count-1);
            redo.Add(p with {Before=Save()});
            Restore(p.Before);
        } while(id!=0 && p.Id!=id);
        Trace("Reprise en entraînement · avant "+p.Name);
        return true;
    }
    public bool Redo()
    {
        if(Choice==Decision.Thinking || redo.Count==0) return false;
        var p=redo[^1];redo.RemoveAt(redo.Count-1);
        undo.Add(p with {Before=Save()});
        Restore(p.Before);
        Trace("Rétabli en entraînement · "+p.Name);
        return true;
    }
    public void Assist()
    {
        if(Assisted || Step==DuelStep.Result) return;
        Remember("le passage en mode assisté");
        Strict=false; Assisted=true;
        Trace("Mode assisté · vérification manuelle requise",detail:Problem);
        if(Choice==Decision.Assistance) {Choice=Decision.None;Pump();}
    }
    public string AssistedLeave(Guid id,bool exile=false,bool sacrifice=false)
    {
        if(!Assisted || !Priority || Find(id) is not {Zone:PlayZone.Field} card || sacrifice && exile)
            return Refuse("Cannot","117.1");
        Remember("le départ de "+card.Copy.Name,id);
        Leave(Controller(card),card,exile,sacrifice);
        botPassed=false;
        PendingTriggers();Check();
        return "";
    }
    public void Correct(Action change)
    {
        if(!Assisted || Choice!=Decision.None || Step==DuelStep.Result) return;
        Remember("la correction manuelle");
        var before=Observers().Select(p=>p.Id).ToHashSet();
        change();
        foreach(var card in Observers().Where(p=>!before.Contains(p.Id)).ToArray()) Entered(Controller(card),card);
        PendingTriggers();
        Trace("Correction manuelle · assisté");Check();
    }
}
