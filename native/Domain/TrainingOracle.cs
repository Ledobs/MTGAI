using System.Text.RegularExpressions;

namespace DeckLab.Domain;

public enum Op
{
    Unknown, Keyword, Mana, Tapped, Library, Draw, SacrificeDraw, Grow, Drain, Death,
    Artist, UpkeepDraw, UpkeepDamage, Faerie, Destroy, Exile, Bolt, Counter, LimitDraw, NoBlock, Feeder, SkipDraw, Shock, Ritual, Tribute, Discount, FreeCommander, Petal
}
public record Instruction(Op Code,string Clause,int Amount=0);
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
        var ops=text.Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(line=>Parse(line.Trim(),card)).ToList();
        if(card.FrontText!=null) ops.Add(new(Op.Unknown,"Plusieurs faces · "+card.Text));
        if(!card.Land && !Regex.IsMatch(card.Cost,@"^(?:\{(?:\d+|[WUBRGC])\})+$"))
            ops.Add(new(Op.Unknown,"Coût "+(card.Cost==""?"absent":card.Cost)));
        return new(card.OracleId==""?card.Name:card.OracleId,card.Name.Split(" // ")[0],card.Text,ops.ToArray());
    }

    static Instruction Parse(string line,OracleCard c)
    {
        var body=Regex.Replace(line,@" \([^()]*\)$","");
        if(c.Land) body=body.Trim('(',')');
        if(body.Split(", ").All(w=>w.ToLowerInvariant() is "first strike" or "flying" or "haste" or "partner"
            or "double strike" or "trample" or "menace" or "deathtouch" or "indestructible" or "vigilance"
            or "lifelink" or "reach" or "flash" or "defender")) return new(Op.Keyword,line);
        if(Regex.IsMatch(body,@"^\{T\}: Add (?:\{[WUBRGC]\}|\{C\}\{C\}|\{[WUBRGC]\} or \{[WUBRGC]\}|one mana of any color(?: in your commander's color identity)?)\.$"))
            return new(Op.Mana,line);
        if(c.Spell && Regex.Match(body,@"^Draw (a|two|three) cards?\.$") is {Success:true} draw)
            return new(Op.Draw,line,draw.Groups[1].Value switch {"two"=>2,"three"=>3,_=>1});
        if(c.Spell && Regex.Match(body,@"^.+ deals (\d+) damage to any target\.$") is {Success:true} dmg)
            return new(Op.Bolt,line,int.Parse(dmg.Groups[1].Value));
        return new(body switch
        {
            "This land enters tapped." or "This artifact enters tapped." or "This creature enters tapped."=>Op.Tapped,
            "At the beginning of your draw step, you may draw two additional cards. If you do, choose two cards in your hand drawn this turn. For each of those cards, pay 4 life or put the card on top of your library."=>Op.Library,
            "Whenever you sacrifice a creature, draw a card. This ability triggers only once each turn."=>Op.SacrificeDraw,
            "{2}, {T}, Sacrifice another creature: You gain X life and put X +1/+1 counters on target creature you control, where X is the sacrificed creature's power."=>Op.Grow,
            "Whenever you gain life, each opponent loses 1 life."=>Op.Drain,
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
