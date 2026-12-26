using static DeckLab.Domain.PlayZone;

namespace DeckLab.Domain;

public sealed partial class TrainingMatch
{
    void SacrificeTogether((PracticeTable Owner,PlayCard Card)[] victims)
    {
        var witnesses=Observers().ToArray();
        foreach(var (owner,card) in victims) Leaving(owner,card,witnesses,false,true);
        foreach(var (owner,card) in victims) Depart(owner,card,false,true);
    }

    void ResolvePlayerSacrifice(StackItem item)
    {
        var effect=item.Effect.Plan!.Players!;
        foreach(var player in item.Players) Lose(Side(player==Self),effect.Life);
        if(item.Players.Contains(Self) && You.In(Field).Any(Creature))
        {
            resume=new(item.Key,0,1,[]);
            Choice=Decision.PlayerSacrifice;
            return;
        }
        CompleteSacrifice(item,null);
    }

    public string ChooseSacrifice(Guid id)
    {
        if(Choice!=Decision.PlayerSacrifice || You.Find(id) is not {Zone:Field} card || !Creature(card))
            return Refuse("Cannot","701.21a");
        Remember("la créature à sacrifier");
        var item=CurrentProgram;
        resume=null;
        Choice=Decision.None;
        resolving=true;
        try { CompleteSacrifice(item,card); }
        finally { resolving=false; }
        Pump();
        return "";
    }

    void CompleteSacrifice(StackItem item,PlayCard? chosen)
    {
        // The bot's choice depends solely on its own field, never on the human's selection.
        var opposing=item.Players.Contains(Rival)?Bot.In(Field).Where(Creature).MinBy(Threat):null;
        List<(PracticeTable,PlayCard)> victims=[];
        foreach(var human in new[]{HumanTurn,!HumanTurn})
            if((human?chosen:opposing) is {} card) victims.Add((Side(human),card));
        SacrificeTogether([..victims]);
        string mana=item.Effect.Plan!.Players!.Mana;
        if(item.Human) humanPool+=mana;else botPool+=mana;
        Trace(Who(item.Human)+" · Mana Pool +"+mana,"106.4 · 608.2c",oracle:item.Effect.Clause,action:item);
        RunSteps(item,0,[]);
    }
}
