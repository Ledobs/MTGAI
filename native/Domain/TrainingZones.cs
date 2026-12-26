using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    // Derive static effects from the current zones, including when a frame is restored.
    readonly bool forestSource,swampSource;
    bool AllLandsHaveType(Op code)=>(code==Op.AllForest?forestSource:swampSource) && Observers().Any(p=>Can(p,code));
    bool ControlsType(PracticeTable owner,string type)
    {
        var lands=owner.In(Field).Where(IsLand).ToArray();
        if(lands.Length==0) return false;
        return lands.Any(p=>Rules(p)!.Type.Split(" // ")[0].Split(' ').Contains(type)) ||
            type=="Forest" && AllLandsHaveType(Op.AllForest) || type=="Swamp" && AllLandsHaveType(Op.AllSwamp);
    }
    public IEnumerable<(PlayCard Source,string Grant,string Need)> ZoneGrants(PracticeTable owner)
    {
        foreach(var source in OtherZones(owner))
            foreach(var ability in Abilities(source))
                if(ability.Plan is {Event:Signal.Static} p && p.Zone==source.Zone && Satisfies(owner,source,p))
                    foreach(var e in p.Steps.Where(e=>e.Kind==EffectKind.Grant))
                        yield return (source,char.ToUpperInvariant(e.Keyword[0])+e.Keyword[1..],p.Condition?.Filter.Subtype??"");
    }
    public string GrantDetail(PlayCard c,string? word=null)
    {
        if(c.Zone!=Field || !Creature(c)) return "";
        return string.Join(" · ",ZoneGrants(Controller(c)).Where(g=>word==null || g.Grant==word)
            .Select(g=>$"{g.Source.Copy.Name} ({g.Source.Zone})"+(g.Need==""?"":" + "+g.Need)+" → "+g.Grant));
    }

    public bool CastFromZone(PracticeTable owner,PlayCard c)=>Borrowed(owner,c) || owner.Find(c.Id)!=null && c.Zone switch {
        Hand or Command=>true,
        Exile=>Can(c,Op.CastExiled) || Can(c,Op.CastBoth),
        Graveyard=>Can(c,Op.CastBoth) || Can(c,Op.CastWithZombie) && owner.In(Field)
            .Any(p=>Creature(p) && Rules(p)?.Type.Split(" // ")[0].Split(' ').Contains("Zombie")==true),
        _=>false};
    IEnumerable<PlayCard> CastCandidates(PracticeTable t)=>t.In(Hand).Concat(t.In(Command))
        .Concat(t.In(Graveyard).Concat(t.In(Exile)).Where(c=>CastFromZone(t,c)))
        .Concat(Side(t!=You).In(Exile).Where(c=>Borrowed(t,c)));

    public string ZoneEffect(PracticeTable t,PlayCard c)
    {
        if(c.Zone is not (Graveyard or Exile)) return "";
        if(c.PlayByOpponent) return $"Jouable par {Who(t!=You)} depuis Exile · mana de toute couleur";
        if(CastFromZone(t,c)) return "Cast depuis "+c.Zone+" · timing et coût habituels";
        foreach(var a in Abilities(c))
            if(a.Plan is {} p && p.Zone==c.Zone)
                return p.Description+(Satisfies(t,c,p)?" · actif":" · inactif sans "+p.Condition?.Filter.Subtype);
        if(c.Zone==Exile) return "";
        foreach(var op in Abilities(c))
            switch(op.Code)
            {
                case Op.BackTapped:return op.Activation+" · retour sur le Battlefield tapped";
                case Op.LandReturn:return "Landfall · retour optionnel sur le Battlefield";
                case Op.UpkeepReturn:return "Upkeep · retour optionnel en Hand";
                case Op.CastWithZombie:return "Cast indisponible · Zombie requis sur le Battlefield";
            }
        return "";
    }
    void GraveTrigger(PracticeTable t,Op code)
    {
        foreach(var c in t.In(Graveyard))
            foreach(var op in Abilities(c).Where(a=>a.Code==code)) Push(new(t==You,c,op));
    }
    // The original object must still be in the same zone, even if the physical card returned.
    static bool SameObject(PracticeTable t,PlayCard c)=>t.Find(c.Id) is {} now && now.Zone==c.Zone && now.Instance==c.Instance;
    public string ReturnTapped(Guid id)=>ReturnTapped(You,id);
    string ReturnTapped(PracticeTable owner,Guid id)
    {
        if(!Priority || SplitLocked || owner.Find(id) is not {Zone:Graveyard} c ||
            Abilities(c).FirstOrDefault(a=>a.Code==Op.BackTapped) is not {} op)
            return Refuse("Cannot","113.6m · 602.2");
        if(Payment(owner,c,ability:true,activation:op.Activation) is not {} cost) return Refuse("NeedMana","601.2h");
        if(owner==You) Remember("le retour de "+c.Copy.Name,id);else exposure++;
        Spend(owner,cost);botPassed=false;
        stack.Add(new(owner==You,c,op));
        Trace(c.Copy.Name+" · activation depuis le Graveyard → Stack","113.6m · 602.2",cost.Explanation,op.Clause);
        return "";
    }
    public string ChooseGraveyard(bool yours)
    {
        if(Choice!=Decision.GraveTarget) return Refuse("Cannot","603.3d");
        Remember("la cible du trigger");
        int n=stack.FindIndex(i=>i.Human && i.Effect.Code==Op.ExileGrave && i.Target==null);
        stack[n]=stack[n] with {Target=yours?Self:Rival};
        Trace(stack[n].Source.Copy.Name+" → "+Who(yours),"603.3d");
        Choice=Decision.None;Pump();return "";
    }
    public string ExileGraveyard(Guid id,bool yours)=>ExileGraveyard(You,id,yours);
    string ExileGraveyard(PracticeTable t,Guid id,bool yours)
    {
        if(!Priority || SplitLocked || t.Find(id) is not {Zone:Field,Tapped:false} c || Sick(c) || !Can(c,Op.Crypt))
            return Refuse("Cannot","602.2");
        if(t==You) Remember("l’activation de "+c.Copy.Name,id);else exposure++;
        stack.Add(new(t==You,c,Abilities(c).First(a=>a.Code==Op.Crypt),yours?Self:Rival));
        Trace(c.Copy.Name+" · Tap + Sacrifice → Stack · "+Who(yours),"602.2 · 701.21");
        t.Change(id,tap:true);Leave(t,c,sacrifice:true);botPassed=false;
        if(t==You) PendingTriggers();
        return "";
    }
    public string MayReturn(bool accept)
    {
        if(Choice!=Decision.MayReturn) return Refuse("Cannot","608.2");
        Remember("le retour de "+stack[^1].Source.Copy.Name);
        ResolveZoneAction(stack[^1],accept);
        Choice=Decision.None;Pump();return "";
    }
    bool ResolveZoneAction(StackItem item,bool? accept=null)
    {
        var op=item.Effect.Code;
        if(op is not (Op.LandReturn or Op.UpkeepReturn or Op.BackTapped or Op.ExileGrave or Op.Crypt or Op.EvadeTarget)) return false;
        var c=item.Source;
        var t=Side(item.Human);
        if(op is Op.ExileGrave or Op.Crypt)
        {
            stack.RemoveAt(stack.Count-1);
            var player=Side(item.Target==Self);
            var cards=player.In(Graveyard);
            foreach(var card in cards) ToGrave(player,card,exile:true);
            Trace(c.Copy.Name+" · "+Who(player==You)+" · Graveyard → Exile · "+cards.Length,"406.3 · 608.2",
                string.Join(", ",cards.Select(p=>p.Copy.Name)),item.Effect.Clause);
            return true;
        }
        if(!SameObject(t,c))
        {
            stack.RemoveAt(stack.Count-1);
            Trace(c.Copy.Name+" · objet absent de la zone d’origine, aucun effet","400.7",oracle:item.Effect.Clause);
            return true;
        }
        if(item.Human && accept==null && op is Op.LandReturn or Op.UpkeepReturn)
        {
            Choice=Decision.MayReturn;return true;
        }
        stack.RemoveAt(stack.Count-1);
        if(op==Op.EvadeTarget) {Leave(t,t.Find(c.Id)!,exile:true);return true;}
        if(accept==false) {Trace(c.Copy.Name+" · retour refusé","608.2");return true;}
        if(op==Op.UpkeepReturn) t.Move(c.Id,Hand);
        else
        {
            var spot=OpenSpot(t);
            t.Move(c.Id,Field,spot.X,spot.Y,tapped:op==Op.BackTapped || EntersTapped(t,c));
            Entered(t,t.Find(c.Id)!);
        }
        Trace(c.Copy.Name+" · Graveyard → "+(op==Op.UpkeepReturn?"Hand":"Battlefield"),"113.6m · 608.2",oracle:item.Effect.Clause);
        return true;
    }
    void BecameTarget(PracticeTable actor,Guid? id)
    {
        if(id is not Guid key || Side(actor!=You).Find(key) is not {Zone:Field} c) return;
        foreach(var op in Abilities(c).Where(i=>i.Code==Op.EvadeTarget))
            Push(new(actor!=You,c,op));
    }
}
