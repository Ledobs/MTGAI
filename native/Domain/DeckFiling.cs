namespace DeckLab.Domain;

// Journal operations stay compatible with existing clients. Always commit the complete plan as one batch.
public sealed record DeckFiling(List<ActionData> Actions,int Created,int Moved,int Kept,int Shared,int Unidentified)
{
    public static DeckFiling Prepare(Deck deck,IEnumerable<PlannedCard> plans,IEnumerable<Copy> copies,
        bool import,bool physical,bool includeSide)
    {
        var list=plans.ToArray();
        var actions=new List<ActionData>();
        if(import) actions.Add(new(ActionKind.ImportDeck,deck.Id,deck.Name,Lines:list.Select(x=>x.Line).ToArray()));
        if(!physical) return new(actions,0,0,0,0,0);
        int created=0,moved=0,kept=0,shared=0,unknown=0;
        bool Linked(Copy c)=>c.Decks.Any(d=>d.Id==deck.Id);
        var available=copies.DistinctBy(c=>c.Id).OrderByDescending(Linked)
            .ThenByDescending(c=>c.Latest.Deck==deck.Id).ThenBy(c=>c.Uncertain || c.Latest.Deck!=null)
            .ThenBy(c=>c.Decks.Count).ThenBy(c=>c.Id).ToList();
        // Allocate precise printings first, then use any matching edition for unqualified names.
        foreach(var plan in list.Where(p=>p.Line.Zone is DeckZone.Main or DeckZone.Commander ||
                    includeSide && p.Line.Zone is DeckZone.Sideboard or DeckZone.Companion)
                .OrderByDescending(p=>p.Line.Code.Length>0))
        {
            var line=plan.Line;
            var print=plan.Print;
            var matches=available.Where(plan.Matches).Take(line.Quantity).ToArray();
            foreach(var copy in matches)
            {
                available.Remove(copy);
                if(!Linked(copy)) actions.Add(new(ActionKind.Link,copy.Id,Deck:deck.Id));
                if(copy.Uncertain || copy.Latest.Deck!=null && copy.Latest.Deck!=deck.Id) { shared++; continue; }
                if(copy.Latest.Deck==deck.Id) { kept++; continue; }
                actions.Add(new(ActionKind.Move,copy.Id,Deck:deck.Id));
                moved++;
            }
            for(int i=matches.Length;i<line.Quantity;i++)
            {
                var id=Guid.NewGuid();
                if(print!=null && print.Finishes.Contains(line.Finish))
                    actions.Add(new(ActionKind.AddPrinting,id,line.Name,deck.Name,SetCode:print.Code,
                        Number:print.Number,Printing:new(print.Id,line.Finish)));
                else
                {
                    if(line.Finish!="nonfoil" || print!=null) throw new InvalidDataException(line.Name);
                    actions.Add(new(ActionKind.AddCopy,id,line.Name,deck.Name,SetCode:line.Code,Number:line.Number));
                    unknown++;
                }
                actions.Add(new(ActionKind.Link,id,Deck:deck.Id));
                actions.Add(new(ActionKind.Move,id,Deck:deck.Id));
                created++;
            }
        }
        return new(actions,created,moved,kept,shared,unknown);
    }
}
