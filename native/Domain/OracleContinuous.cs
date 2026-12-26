using System.Text.RegularExpressions;

namespace DeckLab.Domain;

internal static partial class OracleGrammar
{
    static Requirement? Guard(string text)
    {
        if(text=="you control no creatures with decayed")
            return new(new("creature",Subtype:"decayed"),true,Metric.Keyword,Text:text);
        if(text=="you have the city's blessing") return new(new(),Metric:Metric.Blessing,Text:text);
        var opponents=Regex.Match(text,"^you have ("+Words+") or more opponents$");
        if(opponents.Success) return new(new(),Metric:Metric.Opponents,Threshold:Count(opponents.Groups[1].Value),Text:text);
        const string land="(Plains|Island|Swamp|Mountain|Forest)";
        var types=Regex.Match(text,"^you control an? "+land+"(?: or an? "+land+")?$");
        if(types.Success) return new(new("land",Subtype:types.Groups[1].Value),Text:text,
            Alternative:types.Groups[2].Success?new(new("land",Subtype:types.Groups[2].Value)):null);
        var status=Regex.Match(text,"^(you have|an opponent has|a player has) ("+Words+") or (more|less|fewer) (life|cards in hand)$");
        if(status.Success && (status.Groups[1].Value!="a player has" || status.Groups[4].Value=="life"))
            return new(new(),Metric:status.Groups[1].Value=="a player has"?Metric.AnyLife:status.Groups[4].Value=="life"?Metric.Life:Metric.Hand,
            Threshold:Count(status.Groups[2].Value),AtMost:status.Groups[3].Value!="more",Opposing:status.Groups[1].Value=="an opponent has",Text:text);
        var m=Regex.Match(text,"^(you control|you don't control|an opponent controls|your opponents control) (an?|no|("+Words+") or (?:more|fewer)) (.+)$");
        if(!m.Success) return null;
        string noun=m.Groups[4].Value;
        if(m.Groups[3].Success || m.Groups[2].Value=="no")
        {
            if(!Regex.IsMatch(noun,@"(?:^| )(creatures|artifacts|enchantments|lands|planeswalkers|permanents|tokens)$")) return null;
            noun=noun[..^1];
        }
        bool other=noun.StartsWith("other ");
        if(other) noun=noun[6..];
        var filter=noun switch {"basic land"=>new MatchObject("basic land"),"planeswalker"=>new("planeswalker"),_=>Selector(noun)};
        if(filter==null || filter.Subject!=Subject.Any) return null;
        if(other) filter=filter with {Subject=Subject.Other};
        return new(filter,m.Groups[1].Value=="you don't control" || m.Groups[2].Value=="no",
            Threshold:m.Groups[3].Success?Count(m.Groups[3].Value):1,AtMost:m.Groups[2].Value.EndsWith("fewer"),
            Opposing:m.Groups[1].Value.Contains("opponent"),Text:text);
    }

    // Only additive power/toughness changes and keyword grants commute in this subset.
    static readonly Regex Modifier=new(@"^(?:(?:gets? ([+-]\d{1,2})/([+-]\d{1,2}))(?: and )?)?(?:(have|has|gains?) (.+))?$");
    static Effect? Modification(string text,bool temporary,Aim target=Aim.None)
    {
        var m=Modifier.Match(text);
        if(!m.Success || text.EndsWith(" and") || !m.Groups[1].Success && !m.Groups[3].Success) return null;
        string[] words=[];
        if(m.Groups[3].Success)
        {
            if(temporary!=m.Groups[3].Value.StartsWith("gain")) return null;
            words=Regex.Split(m.Groups[4].Value,@",? and |, ");
            if(words.Any(w=>!KeywordText.IsMatch(w))) return null;
        }
        int Number(int group)=>m.Groups[group].Success?int.Parse(m.Groups[group].Value,System.Globalization.CultureInfo.InvariantCulture):0;
        return new(temporary?EffectKind.GrantTurn:EffectKind.Raise,Number(1),Target:target,Toughness:Number(2),Keyword:string.Join(',',words));
    }
    static Effect? Temporary(string text)
    {
        if(text.StartsWith("this creature ")) return Modification(text[14..],true) is {} self?self with {Recipient=Recipient.Source}:null;
        if(text.StartsWith("it ")) return Modification(text[3..],true) is {} related?related with {Recipient=Recipient.EventCard}:null;
        foreach(string prefix in new[]{"creatures you control","target creature you control","target creature an opponent controls","target creature"})
            if(text.StartsWith(prefix+" ",StringComparison.Ordinal))
                return Modification(text[(prefix.Length+1)..],true,Target(prefix));
        return null;
    }
    static OraclePlan? Continuous(string body)
    {
        if(!body.EndsWith('.')) return null;
        body=body[..^1];
        if(Regex.Match(body,@"^This creature (gets [+-]\d{1,2}/[+-]\d{1,2}) for each creature card in your graveyard$") is {Success:true} grave &&
            Modification(grave.Groups[1].Value,false) is {} bonus)
            return new(Signal.Static,Relation.You,new(Subject:Subject.Source),[bonus with {Scale=Measure.GraveCreatures}]);
        Requirement? condition=null;
        if(body.StartsWith("As long as "))
        {
            int comma=body.IndexOf(", ",StringComparison.Ordinal);
            if(comma<=11 || (condition=Guard(body[11..comma]))==null) return null;
            body=body[(comma+2)..];
        }
        else if(body.IndexOf(" as long as ",StringComparison.Ordinal) is int at && at>0)
        {
            if((condition=Guard(body[(at+12)..]))==null) return null;
            body=body[..at];
        }
        if(Regex.Match(body,@"^[Tt]his creature (can't block|can't be blocked)$") is {Success:true} ban)
            return new(Signal.Static,Relation.You,new(Subject:Subject.Source),[new(EffectKind.Grant,Keyword:ban.Groups[1].Value)],condition);
        var restriction=Regex.Match(body,"^[Tt]his creature (can block only creatures with|can't be blocked except by creatures with) ("+Keywords+")$");
        if(restriction.Success)
            return new(Signal.Static,Relation.You,new(Subject:Subject.Source),[new(EffectKind.BlockRestriction,
                Keyword:restriction.Groups[2].Value,Opposing:restriction.Groups[1].Value.Contains("except"))],condition);
        if(Replacement(body,out var affected) is {} replace) return new(Signal.Static,affected,new(),[replace],condition);
        var m=Regex.Match(body,@"^(.+?) (gets? |have |has )(.+)$");
        if(!m.Success || Modification(m.Groups[2].Value+m.Groups[3].Value,false) is not {} change) return null;
        string group=m.Groups[1].Value;
        var side=Relation.You;
        MatchObject filter;
        if(group is "This creature" or "this creature") filter=new(Subject:Subject.Source);
        else
        {
            if(group.EndsWith(" you control")) group=group[..^12];
            else if(group.EndsWith(" your opponents control")) {group=group[..^23];side=Relation.Opponent;}
            else side=Relation.Either;
            if(group.StartsWith("All ")) group=group[4..];
            if(group is "Tokens" or "tokens") group="token creatures";
            else if(!group.EndsWith("creatures",StringComparison.OrdinalIgnoreCase))
            {
                // Unqualified regular plurals, e.g. Saprolings. Do not guess irregular subtypes.
                if(!Regex.IsMatch(group,@"^[A-Z][a-zA-Z'-]+s$") ||
                    group is "Artifacts" or "Enchantments" or "Lands" or "Permanents" or "Planeswalkers" ||
                    group.EndsWith("ves") || group.EndsWith("ies")) return null;
                group=group[..^1]+" creatures";
            }
            group=group[..^1];
            var first=group.Split(' ')[0].ToLowerInvariant();
            if(first is "creature" or "other" or "token" or "nontoken" || Colors.Split('|').Contains(first))
                group=first+group[first.Length..];
            if(Selector(group) is not {Type:"creature"} selection) return null;
            filter=selection with {Subject=group.StartsWith("other ")?Subject.Other:Subject.Any};
        }
        List<Effect> steps=[];
        if(change.Amount!=0 || change.Toughness!=0) steps.Add(change with {Keyword=""});
        foreach(var word in change.Keyword.Split(',',StringSplitOptions.RemoveEmptyEntries)) steps.Add(new(EffectKind.Grant,Keyword:word));
        return steps.Count==0?null:new(Signal.Static,side,filter,[..steps],condition);
    }
    static Effect? Replacement(string text,out Relation affected)
    {
        affected=Relation.You;
        if(Regex.Match(text,@"^[Ii]f you would gain life, you gain that much life plus ([1-9]\d?) instead$") is {Success:true} life)
            return new(EffectKind.ExtraLife,Count(life.Groups[1].Value));
        const string factor="(twice|three times)";
        var token=Regex.Match(text,@"^[Ii]f (an effect would create one or more tokens under your control|one or more tokens would be created(?: under your control)?), (.+) instead$");
        if(token.Success)
        {
            string result=token.Groups[2].Value;
            if(!Regex.IsMatch(result,"^"+factor+" that many of those tokens are created$") &&
                !(token.Groups[1].Value.StartsWith("an effect") && Regex.IsMatch(result,"^it creates "+factor+" that many of those tokens$"))) return null;
            if(!token.Groups[1].Value.Contains("under your control")) affected=Relation.Either;
            return new(EffectKind.MultiplyTokens,result.Contains("three times")?3:2);
        }
        var counters=Regex.Match(text,@"^[Ii]f one or more \+1/\+1 counters would be put on a creature( you control)?, (twice|three times) that many \+1/\+1 counters are put on (?:it|that creature) instead$");
        if(counters.Success)
        {
            if(!counters.Groups[1].Success) affected=Relation.Either;
            return new(EffectKind.MultiplyCounters,counters.Groups[2].Value=="twice"?2:3);
        }
        var permanent=Regex.Match(text,@"^[Ii]f an effect would put one or more counters on a permanent you control, it puts (twice|three times) that many of those counters on that permanent instead$");
        return permanent.Success?new(EffectKind.MultiplyCounters,permanent.Groups[1].Value=="twice"?2:3,Keyword:"permanent"):null;
    }
}
