using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace DeckLab.Domain;

internal static partial class OracleGrammar
{
    static readonly Regex PerDrawnCard=new(@"^If you do, choose ("+Words+@") cards? in your hand drawn this turn\. For each of those cards, pay ([1-9][0-9]?) life or put the card on top of your library\.$");
    static ImmutableArray<Effect>? ReadDrawChoice(string body)
    {
        int split=body.IndexOf(". If you do, choose ",StringComparison.Ordinal);
        if(split<0 || ParseEffect(body[..split],"",0) is not {Kind:EffectKind.Draw} draw) return null;
        var m=PerDrawnCard.Match(body[(split+2)..]);
        if(!m.Success) return null;
        return [draw,new Effect(EffectKind.ChooseDrawn,Count(m.Groups[1].Value),LifeCost:Count(m.Groups[2].Value))];
    }

    static readonly Regex DrawRestriction=new("^(Each player|Each opponent|You) can't draw more than ("+Words+@") cards? each turn\.$");
    static readonly Regex HandLimit=new("^(Your|Each player's|Each opponent's) maximum hand size is ("+Words+@")\.$");
    static OraclePlan? PlayerRule(string body)
    {
        OraclePlan Rule(EffectKind k,Relation who=Relation.You,int amount=1)=>new(Signal.Static,who,new(),[new(k,amount)]);
        Relation SubjectOf(string text)=>text.StartsWith("Each opponent")?Relation.Opponent:text.StartsWith("Each player")?Relation.Either:Relation.You;
        if(DrawRestriction.Match(body) is {Success:true} limit)
            return Rule(EffectKind.DrawLimit,SubjectOf(limit.Groups[1].Value),Count(limit.Groups[2].Value));
        if(HandLimit.Match(body) is {Success:true} size)
            return Rule(EffectKind.HandSize,SubjectOf(size.Groups[1].Value),Count(size.Groups[2].Value));
        return body switch {
            "You have no maximum hand size."=>Rule(EffectKind.HandSize,amount:-1),
            "Players have no maximum hand size."=>Rule(EffectKind.HandSize,Relation.Either,-1),
            "If a player would draw a card, that player skips that draw instead."=>Rule(EffectKind.ReplaceDraw,Relation.Either),
            "Skip your draw step."=>Rule(EffectKind.SkipDrawStep),
            "You control your opponents while they're searching their libraries."=>Rule(EffectKind.ControlSearch,Relation.Opponent),
            "While an opponent is searching their library, they exile each card they find. You may play those cards for as long as they remain exiled, and you may spend mana as though it were mana of any color to cast them."=>Rule(EffectKind.ExileFound,Relation.Opponent),
            _=>null
        };
    }
}
