using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace DeckLab.Domain;

// A clause must be consumed in full. Event, selector, condition, cost and actions are independent.
internal static partial class OracleGrammar
{
    const string Words="a|an|one|two|three|four|five|six|seven|eight|nine|ten|[1-9][0-9]?";
    const string Colors="white|blue|black|red|green|colorless";
    const string Keywords="hexproof|shroud|horsemanship|plainswalk|islandwalk|forestwalk|mountainwalk|swampwalk|flying|haste|vigilance|trample|lifelink|menace|deathtouch|reach|first strike|double strike|defender|indestructible";
    static int Count(string word)=>word switch {
        "a" or "an" or "one"=>1,"two"=>2,"three"=>3,"four"=>4,"five"=>5,"six"=>6,
        "seven"=>7,"eight"=>8,"nine"=>9,"ten"=>10,_=>int.Parse(word,System.Globalization.CultureInfo.InvariantCulture)};
    static readonly Dictionary<string,(Signal Event,Relation Player)> Times=new()
    {
        ["your upkeep"]=(Signal.Upkeep,Relation.You),["each upkeep"]=(Signal.Upkeep,Relation.Either),
        ["each opponent's upkeep"]=(Signal.Upkeep,Relation.Opponent),
        ["each player's draw step"]=(Signal.DrawStep,Relation.Either),
        ["each opponent's draw step"]=(Signal.DrawStep,Relation.Opponent),
        ["your draw step"]=(Signal.DrawStep,Relation.You),["each draw step"]=(Signal.DrawStep,Relation.Either),
        ["combat on your turn"]=(Signal.Combat,Relation.You),["each combat"]=(Signal.Combat,Relation.Either),
        ["your end step"]=(Signal.EndStep,Relation.You),["each end step"]=(Signal.EndStep,Relation.Either),
        ["each opponent's end step"]=(Signal.EndStep,Relation.Opponent)
    };
    static readonly Dictionary<string,Signal> Predicates=new(){
        [" enters"]=Signal.Enter,[" enters the battlefield"]=Signal.Enter,[" dies"]=Signal.Die,
        [" attacks"]=Signal.Attack,[" attacks alone"]=Signal.AttackAlone,[" blocks"]=Signal.Block,
        [" becomes blocked"]=Signal.Blocked,[" blocks or becomes blocked"]=Signal.Engaged,[" leaves the battlefield"]=Signal.Leave};
    static readonly Dictionary<string,Signal> PlayerEvents=new(){
        ["you gain life"]=Signal.Gain,["you lose life"]=Signal.Loss,["you draw a card"]=Signal.Draw,
        ["you scry"]=Signal.Scry,["an opponent scries"]=Signal.Scry,
        ["you surveil"]=Signal.Surveil,["an opponent surveils"]=Signal.Surveil,
        ["you cycle a card"]=Signal.Cycle,["an opponent cycles a card"]=Signal.Cycle,
        ["you cycle or discard a card"]=Signal.Discard,["an opponent cycles or discards a card"]=Signal.Discard,
        ["you discard a card"]=Signal.Discard,["an opponent gains life"]=Signal.Gain,
        ["an opponent loses life"]=Signal.Loss,["an opponent draws a card"]=Signal.Draw,
        ["an opponent discards a card"]=Signal.Discard};
    static MatchObject? Selector(string s)
    {
        if(s is "this creature" or "this token" or "this artifact" or "this enchantment" or "this permanent" or "this land")
            return new(Subject:Subject.Source);
        var subject=s.StartsWith("another ")?Subject.Other:Subject.Any;
        s=Regex.Replace(s,@"^(?:another|a|an|other|this creature or another) ","");
        if(Regex.IsMatch(s,@"^[A-Z][a-zA-Z'-]*$")) return new("permanent",subject,Subtype:s);
        var m=Regex.Match(s,"^(?:(nontoken|token) )?(?:("+Colors+") )?(?:([A-Z][a-zA-Z'-]*) )?(creature|artifact|enchantment|land|permanent|instant|sorcery|noncreature|spell|card|token)( token)?$");
        if(!m.Success) return null;
        var type=m.Groups[4].Value;
        bool? token=m.Groups[1].Value=="nontoken"?false:m.Groups[1].Success || m.Groups[5].Success || type=="token"?true:null;
        return new(type,subject,token,m.Groups[3].Value,m.Groups[2].Value);
    }
    static bool Header(string s,out Signal ev,out Relation who,out MatchObject filter)
    {
        ev=Signal.Spell;who=Relation.You;filter=new();
        if(s.StartsWith("at the beginning of ") && Times.TryGetValue(s[20..],out var time))
        { (ev,who)=time;return true; }
        if(!s.StartsWith("when ") && !s.StartsWith("whenever ")) return false;
        s=s[(s.IndexOf(' ')+1)..];
        if(s is "this permanent deals combat damage to a player" or "this creature deals combat damage to a player")
        {ev=Signal.HitPlayer;filter=new(Subject:Subject.Source);return true;}
        if(s=="you put one or more -1/-1 counters on a creature"){ev=Signal.MinusPlaced;return true;}
        if(s=="you cycle this card"){ev=Signal.Cycle;filter=new(Subject:Subject.Source);return true;}
        if(PlayerEvents.TryGetValue(s,out ev))
        { who=s.StartsWith("you ")?Relation.You:Relation.Opponent;return true; }
        var indexed=Regex.Match(s,@"^(you draw your|an opponent draws their|a player draws their|you cast your|an opponent casts their|a player casts their) (first|second|third|fourth) (card|spell) each turn$");
        if(indexed.Success)
        {
            ev=indexed.Groups[1].Value.Contains("cast")?Signal.Cast:Signal.Draw;
            if((ev==Signal.Cast)!=(indexed.Groups[3].Value=="spell")) return false;
            who=s.StartsWith("you ")?Relation.You:s.StartsWith("a player ")?Relation.Either:Relation.Opponent;
            filter=new(EventIndex:indexed.Groups[2].Value switch {"first"=>1,"second"=>2,"third"=>3,_=>4});
            return true;
        }
        var action=Regex.Match(s,@"^(you|an opponent|a player) (cast|casts|sacrifice|sacrifices) (.+)$");
        if(action.Success)
        {
            who=action.Groups[1].Value switch {"you"=>Relation.You,"a player"=>Relation.Either,_=>Relation.Opponent};
            ev=action.Groups[2].Value.StartsWith("cast")?Signal.Cast:Signal.Sacrifice;
            s=action.Groups[3].Value;
            if(ev==Signal.Cast)
            {
                if(!s.EndsWith(" spell")) return false;
                if(s=="a spell") return true;
                if(s=="an instant or sorcery spell"){filter=new("instant or sorcery");return true;}
                s=s[..^6];
            }
            if(Selector(s) is not {} a) return false;
            filter=a;return true;
        }
        foreach(var (suffix,signal) in Predicates.OrderByDescending(p=>p.Key.Length))
        {
            if(!s.EndsWith(suffix,StringComparison.Ordinal)) continue;
            ev=signal;s=s[..^suffix.Length];
            who=Relation.Either;
            foreach(var (tail,side) in new[]{(" you control",Relation.You),(" an opponent controls",Relation.Opponent),
                (" under your control",Relation.You),(" under an opponent's control",Relation.Opponent)})
                if(s.EndsWith(tail,StringComparison.Ordinal)){s=s[..^tail.Length];who=side;break;}
            if(Selector(s) is not {} p) return false;
            filter=p;return true;
        }
        return false;
    }
    internal static MatchObject? Tribute(string text)
    {
        const string prefix="As an additional cost to cast this spell, sacrifice ";
        if(!text.StartsWith(prefix) || !text.EndsWith("creature.")) return null;
        return Selector(text[prefix.Length..^1]) is {Type:"creature"} f?f:null;
    }
    static Activation? ParseCost(string text)
    {
        string mana="";bool tap=false,sac=false,discard=false;int life=0,quantity=1;MatchObject? offering=null;
        foreach(var part in text.Split(", "))
        {
            if(part=="{T}" && !tap) tap=true;
            else if(part=="Discard a card" && !discard) discard=true;
            else if(!sac && offering==null && Regex.Match(part,@"^Sacrifice ("+Words+@") other creatures$") is {Success:true} many)
            {
                quantity=Count(many.Groups[1].Value);
                offering=new("creature",Subject.Other);
            }
            else if(part is "Sacrifice this artifact" or "Sacrifice this creature" or "Sacrifice this enchantment" or "Sacrifice this land" or "Sacrifice this permanent" or "Sacrifice this token" && !sac && offering==null) sac=true;
            else if(!sac && offering==null && Regex.IsMatch(part,@"^Sacrifice (?:another|an?) (?:creature|artifact|land|permanent|enchantment|Food|Treasure|Clue)$"))
                offering=Selector(part[10..]);
            else if(Regex.Match(part,@"^Pay ([1-9][0-9]?) life$") is {Success:true} l && life==0) life=Count(l.Groups[1].Value);
            else if(Regex.IsMatch(part,@"^(?:\{(?:\d{1,2}|[WUBRGC])\})+$") && mana=="") mana=part;
            else return null;
        }
        if(quantity>1 && mana!="") return null;
        return new(mana==""?"{0}":mana,tap,sac,life,Offering:offering,DiscardCard:discard,Quantity:quantity);
    }
    static readonly Regex ZoneCondition=new(@"^(?:As long as|if) this card is in (your graveyard|exile)(?: and you control an? (Forest|Mountain|Swamp|Plains|Island))?, (.+)$");
    static PlayZone ReadZone(Match m)=>m.Groups[1].Value=="exile"?PlayZone.Exile:PlayZone.Graveyard;
    static Requirement? ReadLand(Match m)=>m.Groups[2].Success?new(new("land",Subtype:m.Groups[2].Value),false):null;
    static OraclePlan? Static(string body)
    {
        var enters=Regex.Match(body,@"^This (?:land|creature|artifact|permanent|enchantment) enters tapped(?: unless (.+))?\.$");
        if(enters.Success)
        {
            var unless=enters.Groups[1].Success?Guard(enters.Groups[1].Value):null;
            if(enters.Groups[1].Success && unless==null) return null;
            return new(Signal.AsEnter,Relation.You,new(Subject:Subject.Source),[new(EffectKind.EnterTapped)],unless);
        }
        if(Regex.Match(body,@"^(Nontoken creatures|Creatures) you control enter with an additional \+1/\+1 counter on them for each creature that died under your control this turn\.$") is {Success:true} entering)
            return new(Signal.Static,Relation.You,new("creature",Subject.Other,entering.Groups[1].Value=="Creatures"?null:false),[new(EffectKind.EntryCounters)]);
        if(PlayerRule(body) is {} player) return player;
        if(body.StartsWith("As long as ") && ZoneCondition.Match(body) is {Success:true} z)
        {
            string clause=z.Groups[3].Value;
            if(!clause.StartsWith("creatures you control ")) return null;
            return Static(clause) is {} p?p with {Zone=ReadZone(z),Condition=ReadLand(z)}:null;
        }
        return Continuous(body);
    }
    public static OraclePlan? Read(string text,bool spell,string name,int depth=0,OraclePlan? trigger=null)
    {
        if(text.Length is 0 or >4096 || depth>2) return null;
        string body=text.Replace('’','\'').Replace('“','"').Replace('”','"');
        if(Regex.Match(body,@"^Cycling ((?:\{(?:\d{1,2}|[WUBRGC])\})+)$") is {Success:true} cycle)
            return new(Signal.Activate,Relation.You,new(),[new(EffectKind.Draw)],
                Cost:new(cycle.Groups[1].Value,false,false,0,true),Zone:PlayZone.Hand);
        if(trigger==null && !spell && Static(body) is {} ongoing) return ongoing;
        var ev=Signal.Spell;var who=Relation.You;MatchObject filter=new();
        Activation? cost=null;Requirement? condition=null;
        bool optional=false;PlayZone zone=PlayZone.Field;
        if(!spell || body.StartsWith("When you cycle this card, "))
        {
            if(trigger==null && body.StartsWith("Landfall — ")) body=body[11..];
            if(trigger!=null || body.StartsWith("When") || body.StartsWith("At the beginning of "))
            {
                int comma=body.IndexOf(", ",StringComparison.Ordinal);
                if(comma<0) return null;
                string head=char.ToLowerInvariant(body[0])+body[1..comma];
                if(name.Length>0 && head.StartsWith("when "+name+" ",StringComparison.Ordinal))
                    head="when this permanent"+head[(5+name.Length)..];
                if(trigger!=null) (ev,who,filter)=(trigger.Event,trigger.Whose,trigger.Filter);
                else if(!Header(head,out ev,out who,out filter)) return null;
                if(ev==Signal.Cycle && filter.Subject==Subject.Source) zone=PlayZone.Hand;
                body=body[(comma+2)..];
                if(ZoneCondition.Match(body) is {Success:true} z && body.StartsWith("if "))
                {
                    zone=ReadZone(z);condition=ReadLand(z);body=z.Groups[3].Value;
                }
                else if(body.StartsWith("if "))
                {
                    int end=body.IndexOf(", ",StringComparison.Ordinal);
                    if(end<4 || Guard(body[3..end]) is not {} req) return null;
                    condition=req;body=body[(end+2)..];
                }
                if(body.StartsWith("you may ")){optional=true;body=body[8..];}
            }
            else
            {
                int colon=body.IndexOf(": ",StringComparison.Ordinal);
                if(colon<0 || (cost=ParseCost(body[..colon]))==null) return null;
                ev=Signal.Activate;body=body[(colon+2)..];
            }
        }
        const string timing=" Activate only as a sorcery.";
        if(ev==Signal.Activate && body.EndsWith(timing,StringComparison.Ordinal))
        {
            cost=cost! with {Sorcery=true};body=body[..^timing.Length];
        }
        string limit=ev==Signal.Activate?" Activate only once each turn.":" This ability triggers only once each turn.";
        bool once=ev!=Signal.Spell && body.EndsWith(limit,StringComparison.Ordinal);
        if(once) body=body[..^limit.Length];
        if(!body.EndsWith('.') && !body.EndsWith('"')) return null;
        const string follow="Destroy target permanent an opponent controls. Its controller may search their library ";
        if(spell && ev==Signal.Spell && body.StartsWith(follow,StringComparison.Ordinal) &&
            SearchInstruction("Search your library "+body[follow.Length..]) is {Destination:PlayZone.Field,LifeLoss:0} reward)
            return new(ev,who,filter,[new(EffectKind.Destroy,Target:Aim.EnemyPermanent),new(EffectKind.Search,Search:reward with {ForOpponent=true})]);
        if(GoalSteps(body,condition) is {} goals)
            return new(ev,who,filter,goals,condition,cost,optional,zone,once);
        if(SearchInstruction(body) is {} search)
            return new(ev,who,filter,[new(EffectKind.Search,Search:search)],condition,cost,optional,zone,once);
        if(filter.Subject==Subject.Source && body.StartsWith("it deals ")) body="this permanent"+body[2..];
        var offer=Regex.Match(body,@"^sacrifice (another |a |an )(creature or artifact|artifact or creature|creature|artifact|permanent|land|enchantment|token)\. If you do, (.+)$");
        if(optional && offer.Success)
        {
            var followUp=ReadSteps(offer.Groups[3].Value,name,depth);
            if(followUp.Length is 0 or >11 || followUp.Any(e=>e.Target!=Aim.None || e.Scale!=Measure.Constant ||
                e.Recipient!=Recipient.Group || e.ActivePlayer || e.Kind is EffectKind.ChooseDrawn or EffectKind.TapTarget or EffectKind.Regenerate or EffectKind.Counter)) return null;
            var option=new Effect(EffectKind.MaySacrifice,Keyword:offer.Groups[1].Value+offer.Groups[2].Value);
            return new(ev,who,filter,followUp.Insert(0,option),condition,cost,false,zone,once);
        }
        if(ev==Signal.Activate && Regex.Match(body,@"^Any number of target players each lose ("+Words+@") life and sacrifice a creature of their choice\. You add ((?:\{[WUBRGC]\})+) and draw ("+Words+@") cards?\.$") is {Success:true} players)
            return new OraclePlan(ev,who,filter,[new(EffectKind.Draw,Count(players.Groups[3].Value))],condition,cost,optional,zone,once)
                {Players=new(Count(players.Groups[1].Value),string.Concat(players.Groups[2].Value.Where("WUBRGC".Contains)))};
        bool upTo=ev==Signal.Activate && Regex.IsMatch(body,@"^Put ("+Words+@") -1/-1 counters? on up to one target creature(?: and draw (?:"+Words+@") cards?)?\.$");
        var steps=ReadSteps(upTo?body.Replace("up to one target","target"):body,name,depth);
        if(steps.Any(s=>s.Scale is Measure.DeadToughness or Measure.DeadPower) && ev!=Signal.Die) return null;
        if(steps.Any(s=>s.Kind==EffectKind.Regenerate && s.Target==Aim.None) && spell) return null;
        if(steps.Any(s=>s.Kind==EffectKind.TapTarget) && (steps.Length!=2 || steps[0].Target==Aim.None)) return null;
        if(steps.IsDefaultOrEmpty || steps.Length>12 || steps.Count(s=>s.Target!=Aim.None)>1) return null;
        if(steps.Any(s=>s.Recipient==Recipient.Source) && ev==Signal.Spell) return null;
        if(steps.Any(s=>s.Recipient==Recipient.EventCard) && ev is not
            (Signal.Enter or Signal.Attack or Signal.AttackAlone or Signal.Block or Signal.Blocked or Signal.Engaged)) return null;
        if(steps.Any(s=>s.ActivePlayer) && ev is not (Signal.DrawStep or Signal.Upkeep or Signal.EndStep)) return null;
        if(steps.Any(s=>s.Scale==Measure.Variable) && (ev!=Signal.Spell || steps.Any(s=>s.Target!=Aim.None) ||
            steps.Any(s=>s.Kind==EffectKind.DestroyMany) && steps[0].Kind!=EffectKind.DestroyMany ||
            steps.Count(s=>s.Kind==EffectKind.DestroyMany)>1)) return null;
        if(steps.Any(s=>s.Kind!=EffectKind.ShrinkAll && s.Scale==Measure.Event && ev is not (Signal.Loss or Signal.Gain))) return null;
        if(steps.Any(s=>s.Kind==EffectKind.ShrinkAll) &&
            !(ev==Signal.Spell || ev==Signal.Enter && filter.Subject==Subject.Source)) return null;
        if(steps.Any(s=>s.Scale==Measure.SacrificedPower) && !spell) return null;
        if(steps.Any(s=>s.Kind==EffectKind.Counter && s.Target==Aim.None) && spell) return null;
        if(ev==Signal.Activate && cost!.Sacrifice && steps.Any(s=>s.Kind==EffectKind.Counter && s.Target==Aim.None)) return null;
        return new OraclePlan(ev,who,filter,steps,condition,cost,optional,zone,once){OptionalTarget=upTo};
    }
}
