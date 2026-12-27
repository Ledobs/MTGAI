using System.Collections.Immutable;

namespace DeckLab.Domain;

// Data only. Oracle text never becomes executable source or a list of arbitrary callbacks.
public enum Signal { AsEnter, Spell, Activate, Static, Upkeep, DrawStep, Combat, EndStep, Enter, Die, Leave, Attack, Cast, Sacrifice, Gain, Loss, Draw, Discard, Cycle, AttackAlone, Block, Blocked, Engaged, Scry, Surveil, HitPlayer, MinusPlaced }
public enum Relation { You, Opponent, Either }
public enum Subject { Any, Source, Other }
public enum EffectKind { FlashTurn, BlockRestriction, EnterTapped, Gain, Lose, Draw, Mill, Create, Counter, Damage, Destroy, Exile, Tap, Untap, Return, Raise, Grant, ExtraLife, Search, GrantTurn, Discard, ChooseDrawn, HandSize, SkipDrawStep, DrawLimit, ReplaceDraw, ControlSearch, ExileFound, MultiplyTokens, MultiplyCounters, Proliferate, Scry, Surveil, Reorder, Regenerate, Reanimate, TeamCounters, EntryCounters, TapTarget, MinusCounter, ShrinkAll, MaySacrifice, DestroyMany, ExileTop, NameCard, RevealUntil, SelectTop, Win }
public enum Aim { None, CreatureOrWalker, EnemyPermanent, NonblackCreature, Creature, Friendly, Enemy, Any, Player, Opponent, YourGrave, Artifact, Enchantment }
public enum Recipient { Group, Source, EventCard }
public enum Measure { Constant, Event, SacrificedPower, Creatures, CardsInHand, DeadToughness, DeadPower, Variable, GraveCreatures, NontokenEntries, Devotion }
public sealed record MatchObject(string Type="",Subject Subject=Subject.Any,bool? Token=null,string Subtype="",string Color="",int EventIndex=0);
public sealed record Activation(string Mana,bool Tap,bool Sacrifice,int Life,bool Discard=false,MatchObject? Offering=null,bool Sorcery=false,
    bool DiscardCard=false,int Quantity=1,int MinimumGraveyard=0);
public sealed record PlayerSacrifice(int Life,string Mana);
public enum Metric { Permanents, Life, AnyLife, Hand, Blessing, Opponents, Keyword, Library }
public sealed record Requirement(MatchObject Filter,bool Absent=false,Metric Metric=Metric.Permanents,
    int Threshold=1,bool AtMost=false,bool Opposing=false,string Text="",Requirement? Alternative=null);
public sealed record TokenSpec(string Type,string Colors,int Power,int Toughness,ImmutableArray<string> Keywords,
    ImmutableArray<Instruction> Abilities,string CardType="Creature")
{
    public string Name=>CardType.Contains("Creature")?$"{Type} {Power}/{Toughness}":Type;
}
public sealed record Effect(EffectKind Kind,int Amount=1,Measure Scale=Measure.Constant,Aim Target=Aim.None,
    TokenSpec? Token=null,int Toughness=0,string Keyword="",bool Opposing=false,SearchSpec? Search=null,int LifeCost=0,bool ActivePlayer=false,Recipient Recipient=Recipient.Group)
{
    public Metric? ComparedTo {get;init;}
    public PlayZone Hit {get;init;}=PlayZone.Hand;
    public PlayZone Rest {get;init;}=PlayZone.Exile;
    string Delta=>$"{Amount:+0;-0;+0}/{Toughness:+0;-0;+0}";
    public string Label(int? value=null)
    {
        string n=Scale==Measure.Constant?Amount.ToString():value?.ToString()??Scale.ToString();
        string effect=Kind switch {
            EffectKind.ExileTop=>"Exiler · "+(Amount<0?"bibliothèque":n),
            EffectKind.NameCard=>"Nommer une carte",
            EffectKind.RevealUntil=>$"Révéler jusqu’au nom choisi → {Hit} · reste → {Rest}",
            EffectKind.SelectTop=>"Regarder "+n+" "+Keyword+" · garder au plus une carte au-dessus",
            EffectKind.Win=>ComparedTo==null?"Victoire":$"Victoire si {n} {Keyword} ≥ {ComparedTo}",
            EffectKind.BlockRestriction=>(Opposing?"Requires blocker with ":"Can block only creatures with ")+Keyword,
            EffectKind.MaySacrifice=>"May sacrifice "+Keyword+" · If you do",
            EffectKind.DestroyMany=>"Destroy up to "+n+" · "+Keyword,
            EffectKind.FlashTurn=>"Flash · sorts jusqu’à la fin du tour",
            EffectKind.ShrinkAll=>$"All creatures · -{n}/-{n} until end of turn",
            EffectKind.EnterTapped=>"Enter tapped",
            EffectKind.Discard=>(Opposing?"Opponent · ":"")+"Discard "+n,
            EffectKind.ChooseDrawn=>$"Choose {n} drawn this turn · Pay {LifeCost} life or Top of Library",
            EffectKind.HandSize=>Amount<0?"No maximum hand size":"Maximum hand size · "+n,
            EffectKind.DrawLimit=>"Draw limit · "+n, EffectKind.ReplaceDraw=>"Skip draw",EffectKind.SkipDrawStep=>"Skip Draw Step",
            EffectKind.ControlSearch=>"Control opponent’s search",EffectKind.ExileFound=>"Exile → Play",
            EffectKind.Search=>Search!.Label,EffectKind.GrantTurn=>string.Join(" ",new[]{Target!=Aim.None?"":Recipient switch {Recipient.Source=>"Source ·",Recipient.EventCard=>"Creature ·",_=>"Creatures ·"},
                Amount!=0 || Toughness!=0?Delta:"",Keyword.Replace(",",", "),"until end of turn"}.Where(v=>v!="")),
            EffectKind.TeamCounters=>$"Team · +1/+1 counter × {n}",EffectKind.EntryCounters=>"Enter with counters · creatures lost this turn",
            EffectKind.Scry or EffectKind.Surveil or EffectKind.Reorder=>Kind+" "+n,
            EffectKind.MultiplyCounters=>"Counters × "+n,EffectKind.MultiplyTokens=>"Tokens × "+n,
            EffectKind.Create=>$"Create {n} × {Token!.Name}"+(Token.Keywords.Length>0?" · "+string.Join(", ",Token.Keywords):""),
            EffectKind.Gain=>(Opposing?"Opponent · ":"")+$"Gain {n} life", EffectKind.Lose=>(Opposing?"Opponent · ":"")+$"Lose {n} life",
            EffectKind.MinusCounter=>$"-1/-1 counter × {n}",EffectKind.Counter=>$"+1/+1 counter × {n}",EffectKind.Damage=>$"{n} damage",
            EffectKind.Draw or EffectKind.Mill=>(ActivePlayer?"Active player · ":Opposing?"Opponent · ":"")+$"{Kind} {n}",EffectKind.Raise=>Delta,
            EffectKind.Grant=>Keyword,EffectKind.ExtraLife=>$"Gain +{Amount} life",
            EffectKind.Return=>"Graveyard → Hand",_=>Kind.ToString()};
        return effect+(Target==Aim.None?"":" · "+Target);
    }
}
public sealed record OraclePlan(Signal Event,Relation Whose,MatchObject Filter,ImmutableArray<Effect> Steps,
    Requirement? Condition=null,Activation? Cost=null,bool Optional=false,PlayZone Zone=PlayZone.Field,bool Once=false)
{
    public Aim Target=>Steps.FirstOrDefault(s=>s.Target!=Aim.None)?.Target??Aim.None;
    public SpellCopy? Copy {get;init;}
    public bool AlsoOnCopy {get;init;}
    public bool OptionalTarget {get;init;}
    public PlayerSacrifice? Players {get;init;}
    public ImmutableArray<OraclePlan> Modes {get;init;}=[];
    public bool Modal=>!Modes.IsDefaultOrEmpty;
    public string Summary(int? amount=null)=>Modal?string.Join(" / ",Modes.Select(m=>m.Summary(amount))):
        (Copy is {} copy?"Copier le sort"+(copy.Guard==0?"":" si cible · "+copy.Guard)+(copy.Retarget?" · nouvelles cibles possibles":"")+(Steps.Length>0?" · sinon ":""):"")+
        (OptionalTarget?"Cible facultative · ":"")+(Players is {} p?$"0–2 joueurs · −{p.Life} PV et Sacrifice · +{p.Mana} → ":"")+
        string.Join(" → ",Steps.Select(e=>e.Label(e.Scale==Measure.Variable?amount*e.Amount:e.Scale==Measure.Event || e.Scale==Measure.SacrificedPower?amount:null)));
    string EventName=>Event switch {
        Signal.Cast when AlsoOnCopy=>"Cast / Copy",Signal.AsEnter=>"As this enters",Signal.Enter=>"Enters",Signal.Die=>"Dies",Signal.Leave=>"Leaves the Battlefield",Signal.Attack=>"Attacks",
        Signal.DrawStep=>"Draw Step",Signal.EndStep=>"End Step",Signal.Combat=>"Beginning of Combat",
        Signal.Static=>"Effet continu",Signal.Activate=>Cost?.Discard==true?"Cycling":"Activated ability",Signal.Gain=>"Gain life",Signal.Loss=>"Lose life",
        _=>Event.ToString()};
    public string Description=>string.Join(" · ",new[]{EventName,Event is Signal.Spell or Signal.Activate || Filter.Subject==Subject.Source?"":Whose switch {
            Relation.You=>"toi",Relation.Opponent=>"adversaire",_=>"chaque joueur"},
        Zone!=PlayZone.Field?Zone.ToString():"",Filter.Subject switch {Subject.Source=>"cette carte",Subject.Other=>"autre",_=>""},Filter.Type,Filter.Subtype,Filter.Color,
        Filter.EventIndex==0?"":Event+" #"+Filter.EventIndex,Filter.Token switch {true=>"Token",false=>"Nontoken",_=>""},
        Condition==null?"":Condition.Text!=""?(Event==Signal.AsEnter?"Unless · ":"")+Condition.Text:(Condition.Absent?"Sans ":"Avec ")+Condition.Filter.Subtype+" "+Condition.Filter.Type,
        Cost==null?"":string.Join(" + ",new[]{Cost.Mana,Cost.Tap?"Tap":"",Cost.Discard || Cost.DiscardCard?"Discard":"",Cost.Sacrifice?"Sacrifice":Cost.Offering is {} f?"Sacrifice "+(Cost.Quantity>1?Cost.Quantity+" other ":f.Subject==Subject.Other?"another ":"")+(f.Subtype!=""?f.Subtype:f.Type):"",Cost.Sorcery?"Sorcery speed":"",Cost.Life>0?$"Pay {Cost.Life} life":""}.Where(s=>s!="")),
        Once?"Une fois par tour":"",Optional?"Optionnel":"",Summary()}.Where(s=>s.Length>0));
}
