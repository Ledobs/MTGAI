namespace DeckLab.Domain;

// The v1 wire format already has a deck annotation (SetFormat) with two unused string fields.
// Preserve the visible format for old peers. They store and relay these edits but cannot display them.
public static class DeckChanges
{
    const string Prefix="replenish.v1/";
    public const string Retire=Prefix+"retire", Limit=Prefix+"limit", Detach=Prefix+"detach";

    static ActionData Note(Deck deck,string tag,string value="")=>
        new(ActionKind.SetFormat,deck.Id,deck.Format.Length==0?"Non classé":deck.Format,SetCode:tag,Number:value);

    public static bool IsNote(ActionData data)=>data.Kind==ActionKind.SetFormat && data.SetCode.StartsWith(Prefix,StringComparison.Ordinal);
    public static bool Valid(ActionData data)
    {
        if(!IsNote(data)) return true;
        if(data.Location!="" || data.Deck!=null) return false;
        return data.SetCode switch
        {
            Retire=>data.Number=="",
            Detach=>Guid.TryParseExact(data.Number,"N",out var id) && id!=Guid.Empty,
            Limit=>data.Number.Split('/') is [var index,var quantity] && int.TryParse(index,out int i) &&
                int.TryParse(quantity,out int q) && i is >=0 and <500 && q is >=0 and <999,
            _=>false
        };
    }

    // Original import slots never shift. Concurrent reductions converge on the smaller remaining quantity.
    public static (DeckLine[] Lines,int[] Slots) Project(DeckLine[] original,IEnumerable<ActionData> notes)
    {
        var remaining=original.Select(l=>l.Quantity).ToArray();
        foreach(var note in notes.Where(n=>n.SetCode==Limit))
        {
            var values=note.Number.Split('/');
            int slot=int.Parse(values[0]);
            if(slot<remaining.Length) remaining[slot]=Math.Min(remaining[slot],int.Parse(values[1]));
        }
        var slots=Enumerable.Range(0,original.Length).Where(i=>remaining[i]>0).ToArray();
        return (slots.Select(i=>original[i] with {Quantity=remaining[i]}).ToArray(),slots);
    }

    public static List<ActionData> RemoveRows(Snapshot view,Guid id,Dictionary<int,int> reductions,Func<Copy,string> box)
    {
        var deck=view.Decks.Single(d=>d.Id==id);
        var list=view.Lists[id];
        var slots=view.ListSlots[id];
        var batch=new List<ActionData>();
        var linked=view.Copies.Where(c=>c.Decks.Any(d=>d.Id==id)).OrderByDescending(c=>c.Latest.Deck==id)
            .ThenBy(c=>c.Id).ToList();
        foreach(var i in Enumerable.Range(0,list.Length).OrderByDescending(i=>list[i].Code!=""))
        {
            var line=list[i];
            int count=reductions.GetValueOrDefault(i);
            if(count<0 || count>line.Quantity) throw new ArgumentOutOfRangeException(nameof(reductions));
            var plan=view.Plans.GetValueOrDefault(id)?[i] ?? new PlannedCard(line,null,0);
            var matches=linked.Where(c=>plan.Matches(c)).Take(line.Quantity).ToList();
            foreach(var copy in matches) linked.Remove(copy);
            if(count==0) continue;
            int left=line.Quantity-count;
            batch.Add(Note(deck,Limit,$"{slots[i]}/{left}"));
            foreach(var copy in matches.Skip(left)) batch.AddRange(Unlink(deck,copy,box));
        }
        return batch;
    }

    public static List<ActionData> Unlink(Deck deck,Copy copy,Func<Copy,string> box)
    {
        var batch=new List<ActionData>();
        if(!copy.Uncertain && copy.Latest.Deck==deck.Id)
            batch.Add(new(ActionKind.Move,copy.Id,Location:box(copy)));
        batch.Add(Note(deck,Detach,copy.Id.ToString("N")));
        return batch;
    }

    public static List<ActionData> RemoveDeck(Snapshot view,Guid id,Func<Copy,string> box)
    {
        var batch=view.Copies.Where(c=>!c.Uncertain && c.Latest.Deck==id)
            .Select(c=>new ActionData(ActionKind.Move,c.Id,Location:box(c))).ToList();
        batch.Add(Note(view.Decks.Single(d=>d.Id==id),Retire));
        return batch;
    }
}
