using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace DeckLab.Domain;

internal static partial class OracleGrammar
{
    static readonly Regex Boundary=new(@"(?:\.\s+|,? (?:and |then |and then )|, )(?=(?:you |each opponent |target opponent |gain (?!"+Keywords+@")|lose |draw |discard |create |put |destroy |exile |tap |untap |mill |return |target creature |creatures you control |proliferate|investigate|scry |surveil |this creature |it gets |it gains ))",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex TokenText=new(@"^create ("+Words+@"|X) ([0-9]{1,2})/([0-9]{1,2}) ((?:"+Colors+@")(?: and (?:"+Colors+@"))?) ([A-Z][a-zA-Z'-]*(?: [A-Z][a-zA-Z'-]*){0,2}) creature tokens?(?: with (.+))?$");
    static readonly Regex LifeText=new(@"^(you gain|gain|you lose|lose|each opponent loses|target opponent loses) ("+Words+@"|that much) life$");
    static readonly Regex DrawText=new(@"^(?:you )?(draw|mill|discard) ("+Words+@") (?:additional )?cards?$");
    static readonly Regex CounterText=new(@"^put ("+Words+@") \+1/\+1 counters? on (this creature|this permanent|this token|target creature|target creature you control)$");
    static readonly Regex DamageText=new(@"^(?:this creature|this land|this spell|this artifact|this enchantment|this permanent|this token) deals ([1-9]\d?) damage to (any target|target creature|target opponent|each opponent)$");
    static readonly Regex MoveText=new(@"^(destroy|exile|tap|untap) (target creature|target creature you control|target creature an opponent controls|target artifact|target enchantment)$");
    static readonly Regex KeywordText=new("^(?:"+Keywords+")$");
    static Aim Target(string s)=>s switch {
        "target creature"=>Aim.Creature,"target creature you control"=>Aim.Friendly,
        "target creature an opponent controls"=>Aim.Enemy,"any target"=>Aim.Any,
        "target artifact"=>Aim.Artifact,"target enchantment"=>Aim.Enchantment,"target opponent"=>Aim.Opponent,_=>Aim.None};

    static ImmutableArray<Effect> ReadSteps(string body,string name,int depth)
    {
        if(Regex.Match(body,@"^[Ll]ook at the top ("+Words+@") cards of your library, then put them back in any order\.$") is {Success:true} order)
            return [new(EffectKind.Reorder,Count(order.Groups[1].Value))];
        if(body.Contains(" creature token. It has \"")) body=body.Replace(" creature token. It has \""," creature token with \"");
        if(ReadDrawChoice(body) is {} choice) return choice;
        if(body.Count(c=>c=='"')%2!=0) return [];
        var effects=ImmutableArray.CreateBuilder<Effect>();
        int at=0;
        // Quoted text belongs to a token's own program. Never split its sentences at this level.
        foreach(Match b in Boundary.Matches(body))
        {
            if(body.AsSpan(0,b.Index).Count('"')%2!=0) continue;
            if(ParseEffect(body[at..b.Index],name,depth) is not {} e) return [];
            effects.Add(e);at=b.Index+b.Length;
        }
        if(ParseEffect(body[at..],name,depth) is not {} last) return [];
        effects.Add(last);
        return effects.ToImmutable();
    }

    static Effect? ParseEffect(string raw,string name,int depth)
    {
        if(raw.EndsWith('.')) raw=raw[..^1];
        if(raw.Length==0) return null;
        if(name.Length>0 && raw.StartsWith(name+" deals ",StringComparison.Ordinal)) raw="this spell"+raw[name.Length..];
        string text=char.ToLowerInvariant(raw[0])+raw[1..];
        if(Regex.Match(text,@"^(?:you )?(scry|surveil) ([1-9]\d?)$") is {Success:true} look)
            return new(look.Groups[1].Value=="scry"?EffectKind.Scry:EffectKind.Surveil,Count(look.Groups[2].Value));
        var ban=Regex.Match(text,@"^(this creature|target creature|target creature you control|target creature an opponent controls) (can't block|can't be blocked) this turn$");
        if(ban.Success)
            return new(EffectKind.GrantTurn,0,Target:Target(ban.Groups[1].Value),Keyword:ban.Groups[2].Value,
                Recipient:ban.Groups[1].Value=="this creature"?Recipient.Source:Recipient.Group);
        if(text=="tap it") return new(EffectKind.TapTarget);
        if(text=="destroy target creature or planeswalker") return new(EffectKind.Destroy,Target:Aim.CreatureOrWalker);
        if(text=="destroy target nonblack creature") return new(EffectKind.Destroy,Target:Aim.NonblackCreature);
        if(text=="return target creature card from your graveyard to the battlefield") return new(EffectKind.Reanimate,Target:Aim.YourGrave);
        if(text is "regenerate this creature" or "regenerate target creature" or "regenerate target creature you control")
            return new(EffectKind.Regenerate,Target:Target(text[11..]));
        if(text is "you gain life equal to its toughness" or "you gain life equal to its power")
            return new(EffectKind.Gain,Scale:text.EndsWith("power")?Measure.DeadPower:Measure.DeadToughness);
        if(Regex.Match(text,@"^put ("+Words+@") \+1/\+1 counters? on each creature you control$") is {Success:true} team)
            return new(EffectKind.TeamCounters,Count(team.Groups[1].Value));
        if(Regex.Match(text,@"^create a number of (Food|Clue|Treasure) tokens equal to the number of nontoken creatures you had enter the battlefield under your control this turn$") is {Success:true} made)
            return ArtifactToken(made.Groups[1].Value,1) with {Scale=Measure.NontokenEntries};
        if(text=="proliferate") return new(EffectKind.Proliferate);
        if(text is "each creature gets -X/-X until end of turn" or "all creatures get -X/-X until end of turn")
            return new(EffectKind.ShrinkAll,Scale:Measure.Event);
        if(text.EndsWith(" until end of turn")) return Temporary(text[..^18]);
        if(text is "investigate" or "investigate twice" or "investigate three times")
            return ArtifactToken("Clue",text=="investigate"?1:text.EndsWith("twice")?2:3);
        if(Regex.Match(text,"^create ("+Words+") (Treasure|Food|Clue) tokens?$") is {Success:true} artifact)
            return ArtifactToken(artifact.Groups[2].Value,Count(artifact.Groups[1].Value));
        if(Regex.Match(text,@"^destroy up to X target (artifacts and/or enchantments|artifacts|enchantments|creatures)$") is {Success:true} targets)
            return new(EffectKind.DestroyMany,Scale:Measure.Variable,Keyword:targets.Groups[1].Value);
        if(Regex.Match(text,@"^create (twice )?X (.+)$") is {Success:true} quantity &&
            ReadToken("create one "+quantity.Groups[2].Value,depth) is {} unit)
            return unit with {Amount=quantity.Groups[1].Success?2:1,Scale=Measure.Variable};
        if(text.StartsWith("create ")) return ReadToken(text,depth);
        if(text=="return target creature card from your graveyard to your hand") return new(EffectKind.Return,Target:Aim.YourGrave);
        if(MoveText.Match(text) is {Success:true} move)
            return new(Enum.Parse<EffectKind>(move.Groups[1].Value,true),Target:Target(move.Groups[2].Value));
        if(Regex.Match(text,@"^put ("+Words+@") -1/-1 counters? on (target creature|target creature you control)$") is {Success:true} minus)
            return new(EffectKind.MinusCounter,Count(minus.Groups[1].Value),Target:Target(minus.Groups[2].Value));
        if(CounterText.Match(text) is {Success:true} counter)
            return new(EffectKind.Counter,Count(counter.Groups[1].Value),Target:Target(counter.Groups[2].Value));
        if(Regex.Match(text,@"^this (?:creature|permanent) deals ([1-9]) damage to each opponent$") is {Success:true} all)
            return new(EffectKind.Damage,Count(all.Groups[1].Value),Opposing:true);
        if(DamageText.Match(text) is {Success:true} hit)
            return new(EffectKind.Damage,Count(hit.Groups[1].Value),Target:Target(hit.Groups[2].Value));
        if(Regex.Match(text,"^(that player|each opponent) draws ("+Words+") (?:additional )?cards?$") is {Success:true} extra)
            return new(EffectKind.Draw,Count(extra.Groups[2].Value),Opposing:extra.Groups[1].Value=="each opponent",ActivePlayer:extra.Groups[1].Value=="that player");
        if(DrawText.Match(text) is {Success:true} draw)
            return new(Enum.Parse<EffectKind>(draw.Groups[1].Value,true),Count(draw.Groups[2].Value));
        if(Regex.Match(text,"^each opponent discards ("+Words+") cards?$") is {Success:true} discard)
            return new(EffectKind.Discard,Count(discard.Groups[1].Value),Opposing:true);

        Measure scale=Measure.Constant;
        foreach(var (suffix,measure) in new[]{(" for each creature you control",Measure.Creatures),(" for each card in your hand",Measure.CardsInHand)})
            if(text.EndsWith(suffix,StringComparison.Ordinal)){scale=measure;text=text[..^suffix.Length];break;}
        if(LifeText.Match(text) is not {Success:true} life) return null;
        string verb=life.Groups[1].Value,amount=life.Groups[2].Value;
        bool relative=amount=="that much";
        if(relative && scale!=Measure.Constant) return null;
        return new(verb.EndsWith("gain")?EffectKind.Gain:EffectKind.Lose,relative?1:Count(amount),
            relative?Measure.Event:scale,verb.StartsWith("target opponent")?Aim.Opponent:Aim.None,
            Opposing:verb.StartsWith("each opponent") || verb.StartsWith("target opponent"));
    }

    // CR 111.10. The token carries its own ability, independent of the card that created it.
    static Effect ArtifactToken(string type,int amount)
    {
        string clause=type switch {
            "Treasure"=>"{T}, Sacrifice this token: Add one mana of any color.",
            "Clue"=>"{2}, Sacrifice this token: Draw a card.",
            "Food"=>"{2}, {T}, Sacrifice this token: You gain 3 life.",
            _=>throw new ArgumentOutOfRangeException(nameof(type))};
        var ability=type=="Treasure"?new Instruction(Op.Petal,clause):
            new Instruction(Op.Plan,clause,Plan:Read(clause,false,"")??throw new InvalidOperationException(clause));
        return new(EffectKind.Create,amount,Token:new(type,"colorless",0,0,[],[ability],"Artifact"));
    }

    static Effect? ReadToken(string text,int depth)
    {
        const string power=",\" where X is the sacrificed creature's power";
        bool x=text.EndsWith(power,StringComparison.Ordinal);
        if(x) text=text[..^power.Length]+".\"";
        if(TokenText.Match(text) is not {Success:true} token || (token.Groups[1].Value=="X")!=x) return null;
        var keywords=ImmutableArray.CreateBuilder<string>();
        var abilities=ImmutableArray.CreateBuilder<Instruction>();
        if(token.Groups[6].Success)
        {
            string traits=token.Groups[6].Value;
            if(traits.StartsWith('"') && traits.EndsWith('"') && traits.Length>2)
            {
                var quote=traits[1..^1];
                if(ManaRecipe.Read(quote) is {} recipe) abilities.Add(new(Op.Mana,quote,Recipe:recipe));
                else if(Read(quote,false,"",depth+1) is {} ability) abilities.Add(new(Op.Plan,quote,Plan:ability));
                else return null;
            }
            else foreach(var word in Regex.Split(traits,@",? and |, "))
            {
                if(word=="prowess" && KeywordLine(word) is {} expanded){abilities.AddRange(expanded);continue;}
                if(!KeywordText.IsMatch(word) && word!="decayed") return null;
                keywords.Add(word);
            }
        }
        var spec=new TokenSpec(token.Groups[5].Value,token.Groups[4].Value,Count(token.Groups[2].Value),
            Count(token.Groups[3].Value),keywords.ToImmutable(),abilities.ToImmutable());
        return new(EffectKind.Create,x?1:Count(token.Groups[1].Value),x?Measure.SacrificedPower:Measure.Constant,Token:spec);
    }
}
