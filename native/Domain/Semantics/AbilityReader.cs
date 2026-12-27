using System.Text.RegularExpressions;

namespace DeckLab.Domain;

[Flags] public enum CopyGuard { Always=0, Player=1, Permanent=2 }
public record SpellCopy(CopyGuard Guard,bool Retarget);
public record Interpretation(string Model,float MinScore,string Roles);

// A frame consumes all predicted roles. The type checker does not see card
// names, examples or raw phrases. Only open slots (numbers/types) keep values.
internal static class AbilityReader
{
    sealed class Frame(Meaning[] words)
    {
        public string First=>words[0].Role;
        public bool Has(string role)=>words.Any(w=>w.Role==role);
        public int Count(string role)=>words.Count(w=>w.Role==role);
        public int Number(string role)=>words.FirstOrDefault(w=>w.Role==role).Number;
        public string[] Types=>words.Where(w=>w.Role=="Type").Select(w=>w.Word).ToArray();
        public bool Allows(params string[] roles)=>words.All(w=>roles.Contains(w.Role)) &&
            words.GroupBy(w=>w.Role).All(g=>g.Count()==1 || g.Key is "Intro" or "Period" or "Det" or "Way" or "Copy" or "Type" or "Union");
        public bool HasAll(params string[] roles)=>roles.All(Has);
        public int Of(params string[] roles)=>roles.Sum(Count);
    }

    static OraclePlan? Event(Frame f)
    {
        if(f.First!="Intro" || f.Of("Cast","Draw","Discard","Gain","Loss","Enter","Die","Attack")!=1) return null;
        var who=f.Has("Rival")?Relation.Opponent:f.Has("Anyone")?Relation.Either:Relation.You;
        if(f.Of("Self","Rival","Anyone")>1) return null;
        if(f.Of("Enter","Die","Attack")==1)
        {
            if(!f.Allows("Intro","Source","Other","Type","Det","Enter","Die","Attack","Control","Controller","Enemy","Under","Own","Into","Field")
                || f.Types is not [var type] || f.Of("Source","Other")>1 || f.Has("Into") && !f.Has("Field")
                || f.Has("Field") && !f.Has("Enter") || f.Has("Under") && !f.Has("Enter")
                || f.Of("Controller","Enemy","Own")!=(f.Has("Control")?1:0) || f.Has("Under") && !f.Has("Control")
                || f.Has("Enemy") && f.Has("Source") || type is "instant" or "sorcery" or "noncreature"
                || f.Has("Attack") && type!="creature") return null;
            who=f.Has("Enemy")?Relation.Opponent:f.Has("Control")?Relation.You:Relation.Either;
            return new(f.Has("Enter")?Signal.Enter:f.Has("Die")?Signal.Die:Signal.Attack,who,
                f.Has("Source")?new(Subject:Subject.Source):new(type,f.Has("Other")?Subject.Other:Subject.Any),[]);
        }
        if(f.Has("Gain") || f.Has("Loss"))
            return f.Has("Life") && f.Allows("Intro","Self","Rival","Anyone","Det","Gain","Loss","Life")
                ?new(f.Has("Gain")?Signal.Gain:Signal.Loss,who,new(),[]):null;
        int rank=f.Number("Ordinal");
        if((rank>0)!=f.Has("Turn") || (rank>0)!=f.Has("Period") || rank>0 && f.Of("Type","Replica","Discard")!=0 ||
            f.Has("Own") && who!=Relation.You || f.Has("Their") && who==Relation.You ||
            rank==0 && f.Of("Own","Their")>0) return null;
        if(!f.Has("Cast"))
            return f.Has("Card") && f.Allows("Intro","Self","Rival","Anyone","Det","Draw","Discard","Card","Ordinal","Turn","Period","Own","Their")
                ?new(f.Has("Draw")?Signal.Draw:Signal.Discard,who,new(EventIndex:rank),[]):null;
        if(!f.Has("Spell") || !f.Allows("Intro","Self","Rival","Anyone","Cast","Replica","Union","Det","Type","Spell","Ordinal","Turn","Period","Own","Their")
            || f.Count("Union")!=f.Count("Replica")+Math.Max(0,f.Types.Length-1)) return null;
        string? kind=f.Types switch {[]=>"",["instant","sorcery"] or ["sorcery","instant"]=>"instant or sorcery",
            [var t] when t!="land" && t!="permanent"=>t,_=>null};
        return kind==null?null:new OraclePlan(Signal.Cast,who,new(kind,EventIndex:rank),[]){AlsoOnCopy=f.Has("Replica")};
    }

    static Effect? Action(Frame f)
    {
        if(!f.Allows("Gain","Loss","Draw","Mill","Discard","Scry","Surveil","Life","Card","Det","Amount","Self","Rival","Own","Each")
            || f.Of("Gain","Loss","Draw","Mill","Discard","Scry","Surveil")!=1 || f.Of("Self","Rival")>1
            || f.Of("Each","Own")!=(f.Has("Rival")?1:0) || f.Of("Det","Amount")!=1) return null;
        var kind=f.Has("Gain")?EffectKind.Gain:f.Has("Loss")?EffectKind.Lose:f.Has("Draw")?EffectKind.Draw:
            f.Has("Mill")?EffectKind.Mill:f.Has("Discard")?EffectKind.Discard:f.Has("Scry")?EffectKind.Scry:EffectKind.Surveil;
        if(f.Has("Life")!=(kind is EffectKind.Gain or EffectKind.Lose) ||
            kind!=EffectKind.Mill && f.Has("Card")!=(kind is EffectKind.Draw or EffectKind.Discard) ||
            !f.Has("Card") && f.Has("Det") || f.Has("Rival") && kind is EffectKind.Scry or EffectKind.Surveil) return null;
        return new(kind,f.Has("Det")?1:f.Number("Amount"),Opposing:f.Has("Rival"));
    }

    // Ability words have no semantics. Keep only a simple heading followed by
    // an event. Do not strip costs, modal instructions or conditional clauses.
    // Reuse the existing typed effect compiler when only the event is learned.
    public static Instruction? WithEffects(string line,string name)
    {
        int comma=line.IndexOf(", ",StringComparison.Ordinal);
        if(comma<1 || line.Length>1024) return null;
        var head=Regex.Replace(line[..comma].ToLowerInvariant().Replace('’','\''),@"^[a-z]+ — ","");
        if(SemanticNetwork.Read(head) is not {} words || Event(new(words)) is not {} trigger ||
            OracleGrammar.Read(line,false,name,trigger:trigger) is not {} plan) return null;
        return new(Op.Plan,line,Plan:plan with {AlsoOnCopy=trigger.AlsoOnCopy}){
            Interpretation=new("MTG Roles 1 · événement seul",words.Min(w=>w.Score),string.Join(" ",words.Select(w=>w.Role)))};
    }
    public static Instruction? Read(string line,bool spell)
    {
        if(line.Length>1024) return null;
        string text=line.ToLowerInvariant().Replace('’','\'').TrimEnd('.');
        if(!spell) text=Regex.Replace(text,@"^[a-z]+ — ","");
        var spans=Regex.Split(text,@"(?:[.,] +(?:and +)?(?:then +)?| (?:and|then) (?:then )?|(?= (?:if|provided) ))");
        if(spans.Length is 0 or >16) return null;
        var frames=new Queue<Frame>();
        List<string> tags=[];
        float score=1;
        foreach(string span in spans)
        {
            if(SemanticNetwork.Read(span) is not {} words) return null;
            frames.Enqueue(new(words));
            tags.Add(string.Join(" ",words.Select(w=>w.Role)));
            score=Math.Min(score,words.Min(w=>w.Score));
        }
        var plan=spell?new OraclePlan(Signal.Spell,Relation.You,new(),[]):Event(frames.Dequeue());
        if(plan==null || frames.Count==0) return null;
        if(frames.Peek().First=="Copy")
        {
            var copy=frames.Dequeue();
            if(plan.Event!=Signal.Cast || plan.AlsoOnCopy || plan.Whose!=Relation.You ||
                !copy.Allows("Copy","Ref","Det","Spell") || !copy.Has("Ref") && !copy.Has("Spell")) return null;
            CopyGuard guard=CopyGuard.Always;
            if(frames.TryPeek(out var g) && g.First=="If")
            {
                frames.Dequeue();
                if(!g.Allows("If","Ref","Spell","Targets","Has","As","Det","Permanent","Player","Union") ||
                    !g.HasAll("Ref","Targets") || g.Has("As")!=g.Has("Has") ||
                    g.Of("Player","Permanent")!=1+g.Count("Union")) return null;
                if(g.Has("Player")) guard|=CopyGuard.Player;
                if(g.Has("Permanent")) guard|=CopyGuard.Permanent;
            }
            bool retarget=false;
            if(frames.TryPeek(out var r) && r.Has("Choose"))
            {
                frames.Dequeue();
                if(!r.Allows("Self","May","Choose","New","Targets","For","Det","Result","Ref") ||
                    !r.HasAll("Self","May","New","Targets","For") || r.Of("Result","Ref")!=1) return null;
                retarget=true;
            }
            if(frames.TryDequeue(out var fallback) && (guard==0 || fallback.First!="Else" || frames.Count==0 ||
                !fallback.Allows("Else","Self","Neg","Failed","Spell","Det","Way","Ref","Do","Result","Is","Made") ||
                fallback.Has("Neg")!=(fallback.Of("Failed","Result")==1))) return null;
            plan=plan with {Copy=new(guard,retarget)};
        }
        if(frames.Count>12) return null;
        foreach(var frame in frames)
        {
            if(Action(frame) is not {} effect) return null;
            plan=plan with {Steps=plan.Steps.Add(effect)};
        }
        return new(Op.Plan,line,Plan:plan){Interpretation=new("MTG Roles 1",score,string.Join(" · ",tags))};
    }
}
