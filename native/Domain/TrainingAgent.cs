using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

// This scorer has no table, shuffle seed, library, opponent hand or access to a match.
public static class TrainingAgent
{
    public record Profile(string Plan,string Colors,int Lands,double Average,bool Sacrifice,bool Life)
    {
        public string Description=>$"{Plan} · {Colors} · {Lands} terrains · valeur moyenne {Average:F1}";
    }
    public static Profile Study(TrainingDeck deck,IReadOnlyDictionary<string,OracleCard> index)
    {
        var cards=deck.Lines.Where(l=>l.Zone is DeckZone.Main or DeckZone.Commander)
            .SelectMany(l=>Enumerable.Repeat(index.GetValueOrDefault(DeckStudy.Canonical(l.Name)),l.Quantity)).OfType<OracleCard>().ToArray();
        var spells=cards.Where(c=>!c.Land).ToArray();
        bool sacrifice=spells.Count(c=>c.Text.Contains("acrifice",StringComparison.OrdinalIgnoreCase))>=4;
        bool life=spells.Count(c=>c.Text.Contains("gain life") || c.Text.Contains("gain 1 life"))>=3;
        string plan=sacrifice && life?"Sacrifices et vie":spells.Any(c=>c.Name=="Thassa's Oracle") &&
            spells.Any(c=>c.Name=="Demonic Consultation")?"Combo Oracle / Consultation (non simulé)":
            spells.Count(c=>c.Type.Contains("Creature"))>spells.Length/2?"Créatures":"Sorts et interaction";
        return new(plan,string.Concat(cards.SelectMany(c=>c.Identity).Distinct()),cards.Count(c=>c.Land),
            spells.Select(c=>c.Value??0).DefaultIfEmpty().Average(),sacrifice,life);
    }
    public record Line(Guid Card,double Score,string Reason,Guid? Target=null);
    public static Line? Choose(IEnumerable<Line> legal)=>legal.Take(256).MaxBy(l=>l.Score);
    public static LibraryPlan[] Library((Guid Id,double Value,bool Land)[] choices,int life)
    {
        int budget=Math.Clamp((life-12)/4,0,2);
        return choices.OrderBy(c=>c.Land?0:c.Value).Take(2)
            .Select(c=>new LibraryPlan(c.Id,!c.Land && c.Value>=4 && budget-->0)).ToArray();
    }
}

public sealed partial class TrainingMatch
{
    public TrainingAgent.Profile Strategy {get;}
    bool RedrawBot()
    {
        var hand=Bot.In(Hand);
        int lands=hand.Count(IsLand);
        if(lands is 0 or >5) return true;
        bool early=hand.Any(c=>!IsLand(c) && Rules(c)?.Value<=2 && Program(c.Copy.Name)?.Has(Op.Unknown)==false);
        return lands==1 && !(early && Strategy.Average<2.4) || lands==5 && !early && Bot.Mulligans==0;
    }
    double Threat(PlayCard c)=>Power(c)*2+Health(c)+(Rules(c)?.Value??0)*.4+(c.Commander?2:0)+(Has(c,"Flying")?1:0);
    IEnumerable<TrainingAgent.Line> BotLines()
    {
        var hand=Bot.In(Hand).Concat(Bot.In(Command)).ToArray();
        string colors=string.Concat(Bot.In(Field).Select(c=>Mana(Bot,c)));
        string need=string.Concat(hand.Select(c=>Rules(c)?.Cost));
        foreach(var c in hand)
        {
            if(Validate(Bot,c,out _,alternative:FreeCast(Bot,c))!="") continue;
            var r=Rules(c)!;
            var script=Program(c.Copy.Name)!;
            if(IsLand(c))
            {
                var fit=r.Produces.Sum(k=>(colors.Contains(k)?0:4)+need.Count(n=>n==k));
                yield return new(c.Id,100+fit-(script.Has(Op.Unknown)?30:0),"Terrain disponible pour les couleurs du deck.");
                continue;
            }
            if(script.Has(Op.Unknown) && (!Assisted || r.Spell)) continue;
            var op=SpellEffect(c);
            if(op.Code==Op.Counter)
            {
                if(stack.LastOrDefault() is {Spell:true,Human:true} s && Targets(c).Any(t=>t.Id==s.Source.Id))
                    yield return new(c.Id,65,"Empêcher la résolution du sort adverse.",s.Source.Id);
                continue;
            }
            if(NeedsTarget(c))
            {
                foreach(var target in Targets(c))
                {
                    if(target.Id==Self && op.Code==Op.Bolt && You.Life<=op.Amount)
                        yield return new(c.Id,200,"Blessures suffisantes pour terminer la manche.",Self);
                    if(You.Find(target.Id) is not {Zone:Field} unit ||
                        op.Code==Op.Bolt && Health(unit)>op.Amount || op.Code!=Op.Exile && Has(unit,"Indestructible")) continue;
                    yield return new(c.Id,30+Threat(unit),"Retirer une menace visible avant le combat.",unit.Id);
                }
                continue;
            }
            if(HumanTurn || stack.Count!=0) continue;
            if(Strategy.Sacrifice && (Can(c,Op.Grow) || Can(c,Op.SacrificeDraw) || Can(c,Op.Death) || Can(c,Op.Feeder)))
                yield return new(c.Id,27,"Associer un sacrifice à une pioche, à des marqueurs ou à une perte de vie.");
            else if(Strategy.Life && Can(c,Op.Drain))
                yield return new(c.Id,26,"Transformer les gains de vie en pertes de vie.");
            else if(Can(c,Op.Library) || Can(c,Op.UpkeepDraw) || op.Code==Op.Draw)
                yield return new(c.Id,24,"Augmenter les prochaines possibilités de pioche.");
            else if(Can(c,Op.Mana) || Can(c,Op.Petal)) yield return new(c.Id,22,"Développer le mana disponible.");
            else if(Creature(c)) yield return new(c.Id,5+Threat(c)+(Has(c,"Haste")?3:0),"Développer le champ de bataille.");
            else if(!r.Spell) yield return new(c.Id,2,"Déployer un permanent.");
        }
    }
    public string? ForecastBot()=>TrainingAgent.Choose(BotLines()) is {} line?Bot.Find(line.Card)?.Copy.Name:null;
    bool BotAction()
    {
        if(stack.LastOrDefault() is {Human:false}) return false;
        if(TrainingAgent.Choose(BotLines()) is {} best && Bot.Find(best.Card) is {} c)
        {
            var result=Play(Bot,c,0,0,best.Target,null,Can(c,Op.Shock) && Bot.Life>8,best.Reason,FreeCast(Bot,c));
            return result=="" || Choice==Decision.Assistance;
        }
        if(HumanTurn || stack.Count>0 || Step!=DuelStep.Main) return false;
        var army=Bot.In(Field).Where(Creature).ToArray();
        if(army.FirstOrDefault(p=>Can(p,Op.Grow) && !p.Tapped && !Sick(p)) is {} dina &&
            army.Where(p=>p.Id!=dina.Id && !p.Commander && (p.Token || Bot.Life<10)).MaxBy(Power) is {} food &&
            Payment(Bot,dina,ability:true)!=null)
            return Activate(Bot,food.Id,army.Where(p=>p.Id!=food.Id).MaxBy(Threat)!.Id,dina.Id)=="";
        return false;
    }
}
