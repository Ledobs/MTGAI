using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

// This DTO is the entire boundary with the language model. No GUID, random
// seed, opponent hand contents, library order or reference to the engine.
public sealed record OpponentRequest(string Position,string[] Plays)
{
    public int? PassId {get;init;}
}

public sealed partial class TrainingMatch
{
    public bool LanguageOpponent {get;init;}
    public bool LearnedOpponent {get;init;}
    DuelPolicy? learned;
    DuelPolicy? Ranking=>Simulation?secondPolicy:LearnedOpponent?learned??=DuelPolicy.Trained():null;
    public int PolicyDecisions=>learned?.Decisions??0;
    public OpponentRequest? Thinking {get;private set;}
    TrainingAgent.Line[] candidates=[];
    Guid[][] attackOptions=[];
    TrainingAgent.Line? chosenLine;
    public int ModelDecisions {get;private set;}
    public int ModelFallbacks {get;private set;}

    static string Clip(string text,int n)=>text.Replace('\n',' ').Replace('\r',' ').Replace('<','(').Replace('>',')')[..Math.Min(n,text.Length)];
    string Piece(PlayCard c)=>Clip(c.Copy.Name,55)+(Creature(c)?$" {Power(c)}/{Health(c)}":"")+(c.Tapped?" tapped":"");
    string View(PracticeTable side)
    {
        string zone(PlayZone zone,int n)=>Clip(string.Join(", ",side.In(zone).Select(Piece)),n);
        return $"life {side.Life}, hand size {side.Hand.Count}, command [{zone(Command,120)}], field [{zone(Field,410)}], grave [{zone(Graveyard,100)}]";
    }
    string Describe(TrainingAgent.Line line)
    {
        var c=PlayableBy(Bot,line.Card)!;
        var card=Rules(c)!;
        string target(Guid id)=>id==Self?"opponent":id==Rival?"you":Find(id) is {Zone:Field or Graveyard or PlayZone.Stack} unit?
            Piece(unit):stack.FirstOrDefault(s=>s.Key==id)?.Source.Copy.Name??"stack object";
        var text=IsLand(c)?"produces "+card.Produces+" "+card.Text:line.Mode?.Plan?.Summary()??card.Text;
        return $"{Piece(c)} {card.Cost} {Clip(text,175)}"+
            (line.Target is Guid id?" targeting "+target(id):"")+(line.Variable>0?" X="+line.Variable:"")+
            (line.Sacrifice is Guid food?" sacrifice "+target(food):"")+
            (line.Targets is {Length:>0} group?" targets "+string.Join(", ",group.Select(target)):"");
    }

    bool ChoosePlay(out TrainingAgent.Line? play)
    {
        if(chosenLine!=null)
        {
            play=chosenLine;chosenLine=null;
            return false;
        }
        var legal=BotLines().Take(256).OrderByDescending(l=>l.Score).ToArray();
        play=Ranking is {} policy?PickFor(Bot,policy,legal):legal.FirstOrDefault();
        if(!Simulation && LearnedOpponent && play!=null && legal.Length>1)
        {
            int pick=Array.IndexOf(legal,play);
            (legal[0],legal[pick])=(legal[pick],legal[0]);
            play=play with {Reason="Autojeu · "+play.Reason};
        }
        bool respond=stack.LastOrDefault() is {Human:true,Waiting:false};
        if(!LanguageOpponent || legal.Length<(respond?1:2) || ModelFallbacks>=3) return false;
        // Equivalent copies of one basic land must not crowd other actions out.
        var choices=legal
            .DistinctBy(l=>(PlayableBy(Bot,l.Card)!.Copy.Name,l.Target,l.Variable,l.Mode,l.Sacrifice)).Take(8).ToArray();
        if(choices.Length<2 && !respond) return false;
        candidates=choices;
        var actions=choices.Select(Describe).ToList();
        if(respond) actions.Add("Pass priority");
        Thinking=new(Position(),actions.ToArray()){PassId=respond?choices.Length:null};
        Choice=Decision.Thinking;
        return true;
    }

    string Position()
    {
        string hand=string.Join(", ",Bot.In(Hand).Select(c=>c.Copy.Name+" "+Rules(c)?.Cost));
        string sources(PracticeTable t)=>string.Join(" ",t.In(Field).Select(c=>Mana(t,c)).Where(s=>s!="").Select(s=>"["+s+"]"));
        var pending=stack.AsEnumerable().Reverse().Where(i=>!i.Waiting).Take(4).Select(s=>
            $"{(s.Human?"opponent":"you")} {(s.Spell?"spell":"ability")} {Piece(s.Source)} · {Clip(EffectLabel(s),110)}");
        string strategy=LearnedOpponent && CommanderShare>=.5?"Prioritize supported commander attacks and evasion. ":"";
        return strategy+$"Turn {turn} {Phase}, {(HumanTurn?"opponent":"your")} turn. Your mana {Resources(false)}.\n"+
            $"You: {View(Bot)}\nYour hand: {Clip(hand,400)}\nOpponent: {View(You)}\n"+
            $"Mana options per source: yours {sources(Bot)}, opponent {sources(You)}. Library sizes {Bot.Remaining}/{You.Remaining}.\n"+
            $"Stack (top first): {Clip(string.Join(" | ",pending),520)}";
    }

    bool ChooseAttack()
    {
        // Keep the tactical declaration as fallback. Walker assignments and
        // attack taxes still need the specialized combat planner.
        if(!LanguageOpponent || ModelFallbacks>=3 || DefendingWalkers.Length>0 ||
            You.In(Field).Any(p=>Can(p,Op.AttackTax))) return false;
        var army=Bot.In(Field).Where(c=>Ready(c) && Power(c)>0).ToArray();
        if(army.Length==0) return false;
        var defenders=You.In(Field).Where(c=>!c.Tapped && Creature(c)).ToArray();
        var options=new List<Guid[]> {attack.ToArray()};
        void Add(Guid[] ids)
        {
            if(!options.Any(group=>group.Length==ids.Length && group.All(ids.Contains))) options.Add(ids);
        }
        Add(army.Select(c=>c.Id).ToArray());
        Add(army.Where(c=>!defenders.Any(d=>CanBlock(d,c))).Select(c=>c.Id).ToArray());
        Add([]);
        string DescribeAttack(Guid[] ids)
        {
            if(ids.Length==0) return "Hold all creatures back to block.";
            var units=army.Where(c=>ids.Contains(c.Id)).ToArray();
            return "Attack opponent with "+Clip(string.Join(", ",units.Select(Piece)),180)+
                $" (power {units.Sum(Power)}, unblockable power {units.Where(c=>!defenders.Any(d=>CanBlock(d,c))).Sum(Power)}).";
        }
        attackOptions=options.ToArray();
        Thinking=new(Position(),options.Select(DescribeAttack).ToArray());
        Choice=Decision.Thinking;
        return true;
    }

    public bool Answer(OpponentRequest request,int? selection)
    {
        if(Choice!=Decision.Thinking || !ReferenceEquals(Thinking,request)) return false;
        Choice=Decision.None;Thinking=null;
        if(attackOptions.Length>0)
        {
            if(selection is int a && a>=0 && a<attackOptions.Length &&
                attackOptions[a].All(id=>Bot.Find(id) is {} unit && Ready(unit)))
            {
                attack.Clear();
                foreach(var id in attackOptions[a]) attack.Add(id);
                ModelDecisions++;
                Trace("Qwen local · choix des attaquants","508.1",request.Plays[a]);
            }
            else
            {
                ModelFallbacks++;
                Trace("Attaque · relais tactique");
            }
            attackOptions=[];
            Declare();
            Pump();
            return true;
        }
        if(request.PassId is int pass && selection==pass && pass==candidates.Length && stack.LastOrDefault() is {Human:true,Waiting:false})
        {
            ModelDecisions++;
            candidates=[];
            Trace("Qwen local · passer la priorité","117.4");
            botPassed=true;
            // During the human turn this request came from the second pass.
            bool resolved=HumanTurn && Pass();
            Pump(resolved && PauseAfterResolution);
            return true;
        }
        var candidate=selection is int i && i>=0 && i<candidates.Length?candidates[i]:null;
        candidates=[];
        // Compare with a fresh enumeration. Even a malformed answer can only
        // cause the deterministic policy to take over, never a free-form move.
        var legal=BotLines().Take(256).ToArray();
        chosenLine=legal.FirstOrDefault(l=>candidate!=null && l.Card==candidate.Card && l.Target==candidate.Target &&
            l.Mode==candidate.Mode && l.Variable==candidate.Variable && l.Sacrifice==candidate.Sacrifice &&
            (l.Targets??[]).SequenceEqual(candidate.Targets??[]));
        if(chosenLine!=null)
        {
            ModelDecisions++;
            chosenLine=chosenLine with {Reason="Qwen local · "+chosenLine.Reason};
        }
        else
        {
            ModelFallbacks++;
            Trace("IA locale · relais tactique",detail:ModelFallbacks>=3?"Modèle suspendu pour cette manche.":"Réponse absente ou non valide.");
            chosenLine=Ranking is {} policy?PickFor(Bot,policy,legal.OrderByDescending(l=>l.Score).ToArray()):TrainingAgent.Choose(legal);
        }
        bool acted=chosenLine!=null && BotAction();
        chosenLine=null;
        if(!acted && !HumanTurn) botPassed=true;
        Pump();
        return true;
    }
}
