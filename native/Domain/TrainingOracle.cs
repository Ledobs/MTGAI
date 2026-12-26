using System.Text.RegularExpressions;

namespace DeckLab.Domain;

public enum Op
{
    Unknown, Keyword, Mana, Tapped, Library, Draw, SacrificeDraw, Grow, Drain, Death,
    Artist, UpkeepDraw, UpkeepDamage, Faerie, Destroy, Exile, Bolt, Counter, LimitDraw, NoBlock, Feeder, SkipDraw, Shock, Ritual, Tribute, Discount, FreeCommander, Petal,
    Create, PestDeath, ExtraLife, DrainAmount, Warden, FriendlyWarden, LandLife, Recover, ReturnEnchantment,
    Steep, GraveGrant, AllForest, AllSwamp, UntapLands, Ascend, SaprolingBoost, OpponentLoss, CastDrain, BlackDiscount, Market, Slime, Saproling, BlackEntry, Devotion, Life, CounterAbility, CankerArtifact, CankerEnchant, Proliferate, BlackDraw,
    CastExiled, CastBoth, CastWithZombie, BackTapped, LandReturn, UpkeepReturn, LowLifeHaste, EvadeTarget,
    ExileGrave, Crypt, PullExiled
}
public enum Timing { Spell, EachUpkeep, OwnUpkeep, Enters, Dies, Attacks, End, EachEnd }
public enum TokenKind { None, Pest, Saproling, Faerie, Soldier, HumanSoldier }
public record Instruction(Op Code,string Clause,int Amount=0,TokenKind Token=TokenKind.None,
    Timing Timing=Timing.Spell,bool UnlessPest=false,string Need="",string Grant="",string Activation="");
public record Script(string Identity,string Face,string Version,Instruction[] Instructions)
{
    public bool Has(Op code)=>Instructions.Any(i=>i.Code==code);
    public string Status=>!Has(Op.Unknown)?"Pris en charge":Instructions.All(i=>i.Code==Op.Unknown)?"Inconnu":"Partiel";
    public string Missing=>string.Join(" / ",Instructions.Where(i=>i.Code==Op.Unknown).Select(i=>i.Clause));
}

// Compile whole clauses, never an arbitrary prefix of a spell. A changed Oracle text gets a new program.
public static class TrainingOracle
{
    public static Script Compile(OracleCard card)
    {
        var text=card.FrontText??card.Text;
        const string canker="{1}, Sacrifice this creature: Choose one —\n• Destroy target artifact.\n• Destroy target enchantment.\n• Proliferate.";
        var ops=text.Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(line=>Parse(line.Trim(),card)).ToList();
        if(Regex.Replace(text,@" \([^()]*\)$","")==canker)
            ops=[new(Op.CankerArtifact,text),new(Op.CankerEnchant,text),new(Op.Proliferate,text)];
        if(card.FrontText!=null) ops.Add(new(Op.Unknown,"Plusieurs faces · "+card.Text));
        if(!card.Land && !Regex.IsMatch(card.Cost,@"^(?:\{(?:\d+|[WUBRGC])\})+$"))
            ops.Add(new(Op.Unknown,"Coût "+(card.Cost==""?"absent":card.Cost)));
        // Do not silently resolve only the first effect of a multi-instruction spell.
        if(card.Spell && ops.Count(i=>IsSpellEffect(i))>1)
            ops=[new(Op.Unknown,text)];
        return new(card.OracleId==""?card.Name:card.OracleId,card.Name.Split(" // ")[0],card.Text,ops.ToArray());
    }

    public static bool IsSpellEffect(Instruction i)=>i.Timing==Timing.Spell &&
        i.Code is Op.Create or Op.Draw or Op.Ritual or Op.Destroy or Op.Exile or Op.Counter or Op.CounterAbility or Op.Bolt or Op.Life or Op.PullExiled;

    static Instruction Parse(string line,OracleCard c)
    {
        var body=Regex.Replace(line,@" \([^()]*\)$","");
        if(c.Land) body=body.Trim('(',')');
        if(body.Split(", ").All(w=>w.ToLowerInvariant() is "first strike" or "flying" or "haste" or "partner"
            or "double strike" or "trample" or "swampwalk" or "menace" or "deathtouch" or "indestructible" or "vigilance"
            or "lifelink" or "reach" or "flash" or "defender")) return new(Op.Keyword,line);
        if(Regex.IsMatch(body,@"^\{T\}: Add (?:\{[WUBRGC]\}|\{C\}\{C\}|\{[WUBRGC]\} or \{[WUBRGC]\}|one mana of any color(?: in your commander's color identity)?)\.$"))
            return new(Op.Mana,line);
        if(c.Spell && Regex.Match(body,@"^Draw (a|two|three) cards?\.$") is {Success:true} draw)
            return new(Op.Draw,line,draw.Groups[1].Value switch {"two"=>2,"three"=>3,_=>1});
        if(c.Spell && Regex.Match(body,@"^.+ deals (\d+) damage to any target\.$") is {Success:true} dmg)
            return new(Op.Bolt,line,int.Parse(dmg.Groups[1].Value));
        if(Regex.Match(body,@"^As long as this card is in your graveyard and you control an? (Forest|Swamp|Plains|Mountain|Island), creatures you control have (trample|swampwalk|first strike|haste|flying)\.$") is {Success:true} grant)
        {
            var keyword=grant.Groups[2].Value;
            return new(Op.GraveGrant,line,Need:grant.Groups[1].Value,Grant:char.ToUpperInvariant(keyword[0])+keyword[1..]);
        }
        if(Regex.Match(body,@"^((?:\{(?:\d+|[WUBRGC])\})+): Return this card from your graveyard to the battlefield tapped\.$") is {Success:true} back)
            return new(Op.BackTapped,line,Activation:back.Groups[1].Value);
        if(!c.Spell && SimpleTrigger(body,line) is {} trigger) return trigger;
        if(TokenInstruction(body,line,c.Spell) is {} create) return create;
        if(c.Spell && Regex.Match(body,@"^You gain (\d+) life\.$") is {Success:true} life)
            return new(Op.Life,line,int.Parse(life.Groups[1].Value));
        return new(body switch
        {
            "This land enters tapped." or "This artifact enters tapped." or "This creature enters tapped."=>Op.Tapped,
            "At the beginning of your draw step, you may draw two additional cards. If you do, choose two cards in your hand drawn this turn. For each of those cards, pay 4 life or put the card on top of your library."=>Op.Library,
            "Whenever you sacrifice a creature, draw a card. This ability triggers only once each turn."=>Op.SacrificeDraw,
            "{2}, {T}, Sacrifice another creature: You gain X life and put X +1/+1 counters on target creature you control, where X is the sacrificed creature's power."=>Op.Grow,
            "Whenever an opponent loses life, you gain that much life."=>Op.OpponentLoss,
            "Whenever you cast a creature spell, each opponent loses 1 life and you gain 1 life."=>Op.CastDrain,
            "Black creature spells you cast cost {1} less to cast."=>Op.BlackDiscount,
            "{T}, Sacrifice another black creature: Draw a card."=>Op.BlackDraw,
            "{T}, Sacrifice a creature: You gain 1 life."=>Op.Market,
            "Whenever a Saproling you control dies, Slimefoot deals 1 damage to each opponent and you gain 1 life."=>Op.Slime,
            "{4}: Create a 1/1 green Saproling creature token."=>Op.Saproling,
            "Whenever Ayara or another black creature you control enters, each opponent loses 1 life and you gain 1 life."=>Op.BlackEntry,
            "When this creature enters, each opponent loses X life, where X is your devotion to black. You gain life equal to the life lost this way."=>Op.Devotion,
            "Counter target activated or triggered ability."=>Op.CounterAbility,
            "If you would gain life, you gain that much life plus 1 instead."=>Op.ExtraLife,
            "Whenever you gain life, each opponent loses 1 life."=>Op.Drain,
            "Whenever you gain life, target opponent loses that much life."=>Op.DrainAmount,
            "Whenever you gain life, you may pay {B}. If you do, return target creature card from your graveyard to your hand."=>Op.Recover,
            "When Enduring Tenacity dies, if it was a creature, return it to the battlefield under its owner's control. It's an enchantment."=>Op.ReturnEnchantment,
            "Whenever another creature enters, you gain 1 life."=>Op.Warden,
            "Whenever another creature you control enters, you gain 1 life."=>Op.FriendlyWarden,
            "When this land enters, you gain 1 life."=>Op.LandLife,
            "Whenever a creature you control dies, each opponent loses 1 life and you gain 1 life."=>Op.Death,
            "{1}, Sacrifice another creature: Dina gets +X/+0 until end of turn, where X is the sacrificed creature's power."=>Op.Steep,
            "Each land is a Forest in addition to its other land types."=>Op.AllForest,
            "Each land is a Swamp in addition to its other land types."=>Op.AllSwamp,
            "You may cast this card from exile."=>Op.CastExiled,
            "You may cast this card from your graveyard or from exile."=>Op.CastBoth,
            "You may cast this card from your graveyard as long as you control a Zombie."=>Op.CastWithZombie,
            "Landfall — Whenever a land you control enters, you may return this card from your graveyard to the battlefield."=>Op.LandReturn,
            "This creature has haste as long as an opponent has 10 or less life."=>Op.LowLifeHaste,
            "At the beginning of your upkeep, you may return this card from your graveyard to your hand."=>Op.UpkeepReturn,
            "When this creature becomes the target of a spell or ability an opponent controls, exile this creature."=>Op.EvadeTarget,
            "When this land enters, exile target player's graveyard."=>Op.ExileGrave,
            "{T}, Sacrifice this artifact: Exile target player's graveyard."=>Op.Crypt,
            "Put target face-up exiled card into its owner's graveyard."=>Op.PullExiled,
            "Pay 10 life: Untap all lands you control. Activate only once each turn."=>Op.UntapLands,
            "Ascend" when !c.Spell=>Op.Ascend,
            "Saprolings you control get +2/+2 as long as you have the city's blessing."=>Op.SaprolingBoost,
            "Whenever this creature or another creature you control dies, each opponent loses 1 life and you gain 1 life."=>Op.Death,
            "Whenever this creature or another creature dies, target player loses 1 life and you gain 1 life."=>Op.Artist,
            "At the beginning of your upkeep, this creature deals 1 damage to each opponent. You gain life equal to the damage dealt this way."=>Op.UpkeepDamage,
            "At the beginning of your upkeep, you lose 1 life and create a 1/1 black Faerie Rogue creature token with flying."=>Op.Faerie,
            "At the beginning of your upkeep, you draw a card and lose 1 life."=>Op.UpkeepDraw,
            "If a player would draw a card, that player skips that draw instead."=>Op.SkipDraw,
            "As this land enters, you may pay 2 life. If you don't, it enters tapped."=>Op.Shock,
            "Each player can't draw more than one card each turn."=>Op.LimitDraw,
            "This creature can't block."=>Op.NoBlock,
            "Sacrifice a creature: Put a +1/+1 counter on this creature."=>Op.Feeder,
            "As an additional cost to cast this spell, sacrifice a creature."=>Op.Tribute,
            "This spell costs {2} less to cast if you gained life this turn."=>Op.Discount,
            "If you control a commander, you may cast this spell without paying its mana cost."=>Op.FreeCommander,
            "Add {B}{B}{B}." or "Add {B}{B}{B}{B}." or "Add {R}{R}{R}."=>Op.Ritual,
            "{T}, Sacrifice this artifact: Add one mana of any color."=>Op.Petal,
            "Destroy target nonland permanent." or "Destroy target creature." or "Destroy target enchantment." or "Destroy target artifact or enchantment." or "Destroy target permanent."=>Op.Destroy,
            "Exile target creature." or "Exile target enchantment."=>Op.Exile,
            "Counter target spell." or "Counter target noncreature spell."=>Op.Counter,
            _=>Op.Unknown
        },line);
    }

    // Timing and effect are independent. Only match complete, nonmodal clauses.
    static Instruction? SimpleTrigger(string body,string line)
    {
        int split=body.IndexOf(", ",StringComparison.Ordinal);
        if(split<0) return null;
        Timing? timing=body[..split] switch {
            "When this creature enters" or "When this artifact enters" or "When this enchantment enters"=>Timing.Enters,
            "When this creature dies"=>Timing.Dies,
            "Whenever this creature attacks"=>Timing.Attacks,
            "At the beginning of your upkeep"=>Timing.OwnUpkeep,
            "At the beginning of each upkeep"=>Timing.EachUpkeep,
            "At the beginning of your end step"=>Timing.End,
            "At the beginning of each end step"=>Timing.EachEnd,
            _=>null};
        if(timing==null) return null;
        var effect=body[(split+2)..];
        if(Regex.Match(effect,@"^you gain (\d+) life\.$") is {Success:true} gain)
            return new(Op.Life,line,int.Parse(gain.Groups[1].Value),Timing:timing.Value);
        if(Regex.Match(effect,@"^draw (a|two|three) cards?\.$") is {Success:true} draw)
            return new(Op.Draw,line,draw.Groups[1].Value switch {"two"=>2,"three"=>3,_=>1},Timing:timing.Value);
        return null;
    }

    // Only consume complete, known instructions. New timing and token clauses can share the same operation.
    static Instruction? TokenInstruction(string body,string line,bool spell)
    {
        const string each="At the beginning of each upkeep, ";
        const string own="At the beginning of your upkeep, ";

        const string condition="if you don't control a Pest creature token, ";
        const string pest="1/1 black and green Pest creature token";
        const string death="When this token dies, you gain 1 life";
        if(spell && body==$"Create X {pest}s with \"{death},\" where X is the sacrificed creature's power.")
            return new(Op.Create,line,-1,TokenKind.Pest);
        var prefix=new[]{each,own,"When this creature enters, ","When this enchantment enters, ","When this artifact enters, ",
            "When this creature dies, ","Whenever this creature attacks, ","At the beginning of your end step, ","At the beginning of each end step, "}.FirstOrDefault(p=>body.StartsWith(p,StringComparison.Ordinal));
        if(prefix==null && !spell) return null;
        Timing timing=prefix switch {each=>Timing.EachUpkeep,own=>Timing.OwnUpkeep,"When this creature dies, "=>Timing.Dies,
            "Whenever this creature attacks, "=>Timing.Attacks,"At the beginning of your end step, "=>Timing.End,
            "At the beginning of each end step, "=>Timing.EachEnd,null=>Timing.Spell,_=>Timing.Enters};
        string rest=body[(prefix?.Length??0)..];
        bool check=rest.StartsWith(condition,StringComparison.Ordinal);
        if(check) rest=rest[condition.Length..];
        if(!rest.StartsWith(prefix==null?"Create ":"create ",StringComparison.Ordinal)) return null;
        rest=rest[7..];
        int count=rest.StartsWith("two ")?2:rest.StartsWith("a ")?1:0;
        if(count==0) return null;
        rest=rest[(count==2?4:2)..];
        if(count==2) rest=rest.Replace("creature tokens","creature token");
        var kind=rest switch {
            "1/1 green Saproling creature token."=>TokenKind.Saproling,
            "1/1 white Soldier creature token."=>TokenKind.Soldier,
            "1/1 white Human Soldier creature token."=>TokenKind.HumanSoldier,
            _ when rest==$"{pest} with \"{death}.\""=>TokenKind.Pest,
            _=>TokenKind.None
        };
        return kind==TokenKind.None?null:new(Op.Create,line,count,kind,timing,check);
    }

    public static string[] Verify(TrainingDeck d,IReadOnlyDictionary<string,OracleCard> cards,string format)
    {
        List<string> errors=[];
        bool cmd=d.Leaders>0;
        if(!d.Fits(cmd)) errors.Add("Taille ou nombre de commandants incorrect.");
        if(!cmd && d.Lines.Where(l=>l.Zone==DeckZone.Sideboard).Sum(l=>l.Quantity)>15) errors.Add("Réserve de plus de 15 cartes.");
        if(d.Lines.Any(l=>l.Zone==DeckZone.Companion)) errors.Add("Compagnon à vérifier manuellement.");
        var rows=d.Lines.Where(l=>l.Zone is DeckZone.Main or DeckZone.Commander || !cmd && l.Zone==DeckZone.Sideboard)
            .Select(l=>(Line:l,Card:cards.GetValueOrDefault(DeckStudy.Canonical(l.Name)))).ToArray();
        var leaders=rows.Where(r=>r.Line.Zone==DeckZone.Commander && r.Card!=null).Select(r=>r.Card!).ToArray();
        if(leaders.Any(c=>!c.Type.Contains("Legendary") || !c.Type.Contains("Creature") && !c.Text.Contains("can be your commander")))
            errors.Add("Commandant à vérifier.");
        if(leaders.Length==2 && !leaders.All(c=>c.Text.Split('\n').Any(t=>t=="Partner" || t.StartsWith("Partner ("))))
            errors.Add("Partenariat non reconnu.");
        string identity=string.Concat(leaders.Select(c=>c.Identity));
        foreach(var group in rows.GroupBy(r=>r.Card?.Name??r.Line.Name))
        {
            if(group.First().Card is not {} card) {errors.Add(group.Key+" · Oracle absent");continue;}
            var legal=card.Legalities.GetValueOrDefault(format);
            if(format!="" && legal is not ("legal" or "restricted")) errors.Add(card.Name+" · "+(legal??"légalité inconnue"));
            if(!card.Repeatable && group.Sum(r=>r.Line.Quantity)>(cmd || legal=="restricted"?1:4)) errors.Add(card.Name+" · exemplaires");
            if(cmd && card.Identity.Any(k=>!identity.Contains(k))) errors.Add(card.Name+" · identité couleur");
        }
        if(format=="duel") errors.Add("Profil historique à 20 PV · interdictions par rôle non certifiées.");
        return errors.ToArray();
    }
}
