using System.Text.RegularExpressions;

namespace DeckLab.Domain;

public enum Op
{
    AuraMana, SplitSecond, Suppress, CopyCost, CopyTrigger, DrawLose, LoyaltyOffer, LoyaltyDestroy, LoyaltyEmblem, EmblemLoss, AttackPrepare, Prepare, DrainX,
    AttackTax, OpposingMana, Flurry, SpellDiscount, ExileGain, ChooseBasic, CopyGrave, ExileModel, Plan, Unknown, Keyword, Mana, Grow, Protection,
    Artist, UpkeepDamage, Destroy, Exile, Counter, Feeder, Shock, Ritual, Tribute, Discount, FreeCommander, Petal,
    Recover, ReturnEnchantment,
    Steep, AllForest, AllSwamp, UntapLands, Ascend, BlackDiscount, Market, Devotion, CounterAbility, BlackDraw,
    CastExiled, CastBoth, CastWithZombie, BackTapped, LandReturn, UpkeepReturn, EvadeTarget,
    ExileGrave, Crypt, PullExiled, DecayedAttack, DecayedSacrifice, LifeX, DiscardOrLife, Offspring
}
public enum TokenKind { None, Pest, Saproling, Faerie, Soldier, HumanSoldier }
public record Instruction(Op Code,string Clause,string Activation="",OraclePlan? Plan=null,ManaMode? Mana=null,MatchObject? Sacrifice=null,CounterRule? Counter=null,ManaRecipe? Recipe=null,int LoyaltyDelta=0,int Limit=0);
public record Script(string Identity,string Face,string Version,System.Collections.Immutable.ImmutableArray<Instruction> Instructions)
{
    public bool Has(Op code)=>Instructions.Any(i=>i.Code==code);
    public string Status=>!Has(Op.Unknown)?"Pris en charge":Instructions.All(i=>i.Code==Op.Unknown)?"Inconnu":"Partiel";
    public string Missing=>string.Join(" / ",Instructions.Where(i=>i.Code==Op.Unknown).Select(i=>i.Clause));
}

// Compile whole clauses, never an arbitrary prefix of a spell. A changed Oracle text gets a new program.
public static class TrainingOracle
{
    public const string Version="0.22";
    // Immutable card snapshots are replaced on an Oracle update. Keep compiled programs only while their snapshot lives.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<OracleCard,Script> Cache=new();
    public static Script Compile(OracleCard card)=>Cache.GetValue(card,Build);
    static Script Build(OracleCard card)
    {
        var text=(card.FrontText??card.Text).Replace("\r\n","\n");
        var lines=text.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        List<Instruction> ops=[];
        if(card.Land && lines is ["As this land enters, choose a basic land type. Then you may pay 2 life. If you don't, it enters tapped.","This land is the chosen type."])
            ops.AddRange([new(Op.Shock,lines[0]),new(Op.ChooseBasic,lines[1])]);
        else if(card.Type.Contains("Aura") && lines is ["Enchant Forest","As this Aura enters, choose a color.",
            "Whenever enchanted Forest is tapped for mana, its controller adds an additional one mana of the chosen color."])
            ops.Add(new(Op.AuraMana,text));
        else for(int i=0;i<lines.Length;i++)
        {
            int start=i;
            while(i+1<lines.Length && lines[i+1].StartsWith('•')) i++;
            if(i==start && !card.Spell && OracleGrammar.KeywordLine(lines[i]) is {} words)
            {
                ops.AddRange(words);
                continue;
            }
            ops.Add(i==start?Parse(lines[i],card):ReadModes(lines[start..(i+1)],card));
        }
        if(card.FrontText!=null && !(card.Prepare is {Type:"Sorcery",Cost:"{X}{B}{B}",
            Text:"Each opponent loses X life. You gain life equal to the life lost this way."} && ops.Any(o=>o.Code==Op.AttackPrepare))) ops.Add(new(Op.Unknown,"Plusieurs faces · "+card.Text));
        if(ops.Any(o=>o.Code==Op.CopyCost) && (ops.Count!=2 || ops[1].Code!=Op.DrawLose))
            ops=[new(Op.Unknown,text)];
        bool variable=ops.Any(i=>i.Plan?.Steps.Any(e=>e.Kind==EffectKind.ShrinkAll || e.Scale==Measure.Variable)==true);
        bool life=ops.Any(i=>i.Code==Op.LifeX);
        if(variable && !card.Cost.Contains("{X}") && !life || life && !variable)
            ops=[new(Op.Unknown,text)];
        if(!card.Land && !Regex.IsMatch(variable?card.Cost.Replace("{X}","{0}"):card.Cost,@"^(?:\{(?:\d+|[WUBRGC]|[WUBRG]/[WUBRG])\})+$"))
            ops.Add(new(Op.Unknown,"Coût "+(card.Cost==""?"absent":card.Cost)));
        if(card.Spell)
        {
            var actions=ops.Where(IsSpellEffect).ToArray();
            if(actions.Length>1)
            {
                // Multiple instructions of one spell resolve without an intermediate priority window.
                if(actions.All(i=>i.Plan is {Modal:false} && !i.Plan.Steps.Any(e=>e.Search!=null || e.Kind==EffectKind.ChooseDrawn)) && actions.Count(i=>i.Plan!.Target!=Aim.None)<=1 && !actions.Any(i=>i.Plan!.Steps.Any(e=>e.Kind==EffectKind.DestroyMany)) &&
                    actions.Sum(i=>i.Plan!.Steps.Length)<=12)
                {
                    var joined=actions[0].Plan! with {Steps=[..actions.SelectMany(i=>i.Plan!.Steps)]};
                    ops.RemoveAll(IsSpellEffect);
                    ops.Add(new(Op.Plan,text,Plan:joined));
                }
                else ops=[new(Op.Unknown,text)];
            }
            if(ops.Any(i=>i.Plan?.Steps.Any(e=>e.Scale==Measure.SacrificedPower)==true) && !ops.Any(i=>i.Code==Op.Tribute))
                ops=[new(Op.Unknown,text)];
            if(ops.Any(i=>i.Code==Op.Unknown) && ops.Any(IsSpellEffect)) ops=[new(Op.Unknown,text)];
        }
        return new(card.OracleId==""?card.Name:card.OracleId,card.Name.Split(" // ")[0],card.Text,[..ops]);
    }

    public static bool IsSpellEffect(Instruction i)=>i.Plan?.Event==Signal.Spell ||
        i.Code is Op.ExileGain or Op.Suppress or Op.DrawLose or Op.AuraMana or Op.Ritual or Op.Destroy or Op.Exile or Op.Counter or Op.CounterAbility or Op.PullExiled;

    static Instruction ReadModes(string[] lines,OracleCard card)
    {
        string clause=string.Join('\n',lines);
        var unknown=new Instruction(Op.Unknown,clause);
        var header=Regex.Match(lines[0],@"^(.*?)(?:Choose|choose) (one|two) —$");
        if(!header.Success || lines.Length is <3 or >9 || clause.Length>4096) return unknown;
        bool pair=header.Groups[2].Value=="two";
        string prefix=header.Groups[1].Value;
        List<OraclePlan> modes=[];
        foreach(string line in lines.Skip(1))
        {
            string body=line[1..].Trim();
            if(body.Length==0 || body.Contains("This ability triggers only once") ||
                Parse(prefix+body,card).Plan is not {} p || p.Event is Signal.Static or Signal.AsEnter || p.Modal ||
                p.Steps.Any(e=>e.Scale is Measure.SacrificedPower or Measure.Variable || e.Kind==EffectKind.ChooseDrawn || pair && e.Search!=null))
                return unknown;
            if(modes.Count>0 && (modes[0] with {Steps=p.Steps})!=p) return unknown;
            modes.Add(p);
        }
        // Compile all legal combinations in printed order. Reject the whole clause if one
        // combination would require independent targets the current runtime cannot bind.
        List<OraclePlan> variants=[];
        if(pair)
        {
            for(int first=0;first<modes.Count;first++)
                foreach(var second in modes.Skip(first+1))
                {
                    var joined=modes[first].Steps.AddRange(second.Steps);
                    if(joined.Length>12 || joined.Count(e=>e.Target!=Aim.None)>1) return unknown;
                    variants.Add(modes[first] with {Steps=joined});
                }
        }
        else variants=modes;
        return new(Op.Plan,clause,Plan:modes[0] with {Steps=[],Modes=[..variants]});
    }

    static Instruction Parse(string line,OracleCard c)
    {
        var body=Regex.Replace(line,@" \([^()]*\)$","");
        if(c.Type.Contains("Creature") && body.EndsWith($"You may have {c.Name} enter as a copy of any creature card in a graveyard, except his name is {c.Name} and he's a 4/4 Spider Human Hero in addition to his other types. When you do, exile that card.",StringComparison.Ordinal)
           && (body.StartsWith("You may have ") || Regex.IsMatch(body,@"^[\w ]+ — You may have ")))
            return new(Op.CopyGrave,line);
        if(!c.Spell && Regex.Match(body,@"^Creatures can't attack you unless their controller pays \{([1-9])\} for each creature they control that's attacking you\.$") is {Success:true} tax)
            return new(Op.AttackTax,line,Limit:tax.Groups[1].Value[0]-'0');
        if(!c.Spell && body=="{T}: Add one mana of any color that a land an opponent controls could produce.")
            return new(Op.OpposingMana,line);
        if(!c.Spell && body=="Whenever you cast a noncreature spell, create a 1/1 colorless Soldier artifact creature token.")
            return new(Op.Plan,line,Plan:new(Signal.Cast,Relation.You,new("noncreature"),
                [new(EffectKind.Create,Token:new("Soldier","colorless",1,1,[],[],"Artifact Creature"))]));
        if(!c.Spell && body=="Flurry — Whenever you cast your second spell each turn, copy that spell if it targets a permanent or player, and you may choose new targets for the copy. If you don't copy a spell this way, draw a card.")
            return new(Op.Flurry,line);
        if(!c.Spell && body=="Instant and sorcery spells you cast cost {1} less to cast.")
            return new(Op.SpellDiscount,line);
        if(c.Spell && body=="Exile target creature. Its controller gains life equal to its power.")
            return new(Op.ExileGain,line);
        if(c.Spell && body=="You may cast spells this turn as though they had flash.")
            return new(Op.Plan,line,Plan:new(Signal.Spell,Relation.You,new(),[new(EffectKind.FlashTurn)]));
        if(!c.Spell && body.StartsWith("Magecraft — Whenever you cast or copy an instant or sorcery spell, ") &&
            OracleGrammar.Read(body.Replace("Magecraft — Whenever you cast or copy","Whenever you cast"),false,c.Name) is {} mage)
            return new(Op.Plan,line,Plan:mage with {AlsoOnCopy=true});
        if(c.Spell && body=="Split second") return new(Op.SplitSecond,line);
        if(c.Spell && body=="Until end of turn, creatures target player controls lose all abilities and have base power and toughness 0/2.")
            return new(Op.Suppress,line);
        if(c.Spell && body=="As an additional cost to cast this spell, you may sacrifice one or more creatures. When you do, copy this spell for each creature sacrificed this way.")
            return new(Op.CopyCost,line);
        if(c.Spell && body=="You draw a card and lose 1 life.") return new(Op.DrawLose,line);
        if(c.Prepare!=null && body=="Whenever you attack, target creature gains deathtouch until end of turn. Whenever that creature deals combat damage to a player this combat, this creature becomes prepared.")
            return new(Op.AttackPrepare,line);
        if(c.Loyalty!=null && c.Type.Contains("Planeswalker") &&
           Regex.Match(body,@"^([+−-]?[0-9]{1,2}): (.+)$") is {Success:true} loyalty)
        {
            int delta=int.Parse(loyalty.Groups[1].Value.Replace('−','-'),System.Globalization.CultureInfo.InvariantCulture);
            var effect=loyalty.Groups[2].Value;
            if(effect=="You may sacrifice another permanent. If you do, you gain 1 life and draw a card.")
                return new(Op.LoyaltyOffer,line,LoyaltyDelta:delta);
            if(Regex.Match(effect,@"^Destroy target nonland permanent with mana value ([0-9]{1,2}) or less\.$") is {Success:true} destroy)
                return new(Op.LoyaltyDestroy,line,LoyaltyDelta:delta,Limit:int.Parse(destroy.Groups[1].Value));
            if(effect=="You get an emblem with \"Whenever a creature you control deals combat damage to a player, that player loses the game.\"")
                return new(Op.LoyaltyEmblem,line,LoyaltyDelta:delta);
        }
        if(c.Land && body=="Threshold — {U}, {T}, Sacrifice this land: Target player draws three cards, then discards three cards. Activate only if there are seven or more cards in your graveyard.")
            return new(Op.Plan,line,Plan:new(Signal.Activate,Relation.You,new(),
                [new(EffectKind.Draw,3,Target:Aim.Player),new(EffectKind.Discard,3,Target:Aim.Player)],
                Cost:new("{U}",true,true,0,MinimumGraveyard:7)));
        if(c.Land && body=="{1}, {T}, Sacrifice this land: You may cast spells this turn as though they had flash.")
            return new(Op.Plan,line,Plan:new(Signal.Activate,Relation.You,new(),
                [new(EffectKind.FlashTurn)],Cost:new("{1}",true,true,0)));
        if(c.Land) body=body.Trim('(',')');
        if(!c.Spell && Regex.Match(body,@"^Protection from (Human|Goblin|Zombie|Dragon|Wizard|Soldier|Vampire)s$") is {Success:true} protection)
            return new(Op.Protection,line,Activation:protection.Groups[1].Value);

        if(c.Spell && Regex.Match(body,@"^As an additional cost to cast this spell, discard a card or pay ([1-9]\d?) life\.$") is {Success:true} extra)
            return new(Op.DiscardOrLife,line,Activation:extra.Groups[1].Value);
        if(!c.Spell && Regex.Match(body,@"^Offspring ((?:\{(?:\d{1,2}|[WUBRGC])\})+)$") is {Success:true} child)
            return new(Op.Offspring,line,Activation:child.Groups[1].Value);
        if(c.Spell && body=="As an additional cost to cast this spell, pay X life.") return new(Op.LifeX,line);
        if(c.Spell && CounterRule.Read(body) is {} counter) return new(Op.Counter,line,Counter:counter);
        if(c.Spell && OracleGrammar.Tribute(body) is {} required) return new(Op.Tribute,line,Sacrifice:required);
        if(!c.Spell && ManaRecipe.Read(body) is {} recipe) return new(Op.Mana,line,Recipe:recipe);
        if(ManaMode.Read(body,c.Name) is {} mana) return new(Op.Mana,line,Mana:mana);
        var shortName=c.Name.Split(',')[0];
        foreach(var name in new[]{c.Name,shortName}.Distinct().Where(n=>n.Length>0))
            body=body.Replace(" counter on "+name+"."," counter on this creature.").Replace(" counters on "+name+"."," counters on this creature.")
                .Replace("When "+name+" enter, ","When this permanent enters, ")
                .Replace("Whenever "+name+" or another ","Whenever this creature or another ")
                .Replace("Whenever "+name+" ","Whenever this permanent ").Replace("When "+name+" ","When this permanent ")
                .Replace(", "+name+" deals ",", this permanent deals ").Replace(": "+name+" gets ",": this creature gets ")
                .Replace(", "+name+" gets ",", this creature gets ").Replace(": "+name+" gains ",": this creature gains ");
        if(OracleGrammar.Read(body,c.Spell,c.Name) is {} plan) return new(Op.Plan,line,Plan:plan);
        if(Regex.Match(body,@"^((?:\{(?:\d+|[WUBRGC]|[WUBRG]/[WUBRG])\})+): Return this card from your graveyard to the battlefield tapped\.$") is {Success:true} back)
            return new(Op.BackTapped,line,Activation:back.Groups[1].Value);
        return new(body switch
        {
            "{2}, {T}, Sacrifice another creature: You gain X life and put X +1/+1 counters on target creature you control, where X is the sacrificed creature's power."=>Op.Grow,
            "Black creature spells you cast cost {1} less to cast."=>Op.BlackDiscount,
            "{T}, Sacrifice another black creature: Draw a card."=>Op.BlackDraw,
            "{T}, Sacrifice a creature: You gain 1 life."=>Op.Market,
            "When this creature enters, each opponent loses X life, where X is your devotion to black. You gain life equal to the life lost this way."=>Op.Devotion,
            "Counter target activated or triggered ability."=>Op.CounterAbility,
            "Whenever you gain life, you may pay {B}. If you do, return target creature card from your graveyard to your hand."=>Op.Recover,
            "When this permanent dies, if it was a creature, return it to the battlefield under its owner's control. It's an enchantment."=>Op.ReturnEnchantment,
            "{1}, Sacrifice another creature: this creature gets +X/+0 until end of turn, where X is the sacrificed creature's power."=>Op.Steep,
            "Each land is a Forest in addition to its other land types."=>Op.AllForest,
            "Each land is a Swamp in addition to its other land types."=>Op.AllSwamp,
            "You may cast this card from exile."=>Op.CastExiled,
            "You may cast this card from your graveyard or from exile."=>Op.CastBoth,
            "You may cast this card from your graveyard as long as you control a Zombie."=>Op.CastWithZombie,
            "Landfall — Whenever a land you control enters, you may return this card from your graveyard to the battlefield."=>Op.LandReturn,
            "At the beginning of your upkeep, you may return this card from your graveyard to your hand."=>Op.UpkeepReturn,
            "When this creature becomes the target of a spell or ability an opponent controls, exile this creature."=>Op.EvadeTarget,
            "When this land enters, exile target player's graveyard."=>Op.ExileGrave,
            "{T}, Sacrifice this artifact: Exile target player's graveyard."=>Op.Crypt,
            "Put target face-up exiled card into its owner's graveyard."=>Op.PullExiled,
            "Pay 10 life: Untap all lands you control. Activate only once each turn."=>Op.UntapLands,
            "Ascend" when !c.Spell=>Op.Ascend,
            "Whenever this creature or another creature dies, target player loses 1 life and you gain 1 life."=>Op.Artist,
            "At the beginning of your upkeep, this creature deals 1 damage to each opponent. You gain life equal to the damage dealt this way."=>Op.UpkeepDamage,
            "As this land enters, you may pay 2 life. If you don't, it enters tapped."=>Op.Shock,
            "Sacrifice a creature: Put a +1/+1 counter on this creature."=>Op.Feeder,
            "This spell costs {2} less to cast if you gained life this turn."=>Op.Discount,
            "If you control a commander, you may cast this spell without paying its mana cost."=>Op.FreeCommander,
            "Add {B}{B}{B}." or "Add {B}{B}{B}{B}." or "Add {R}{R}{R}." or "Add {R}{R}{R}{R}{R}."=>Op.Ritual,
            "{T}, Sacrifice this artifact: Add one mana of any color."=>Op.Petal,
            "Destroy target nonland permanent." or "Destroy target creature." or "Destroy target enchantment." or "Destroy target artifact or enchantment." or "Destroy target permanent."=>Op.Destroy,
            "Exile target creature." or "Exile target enchantment."=>Op.Exile,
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
