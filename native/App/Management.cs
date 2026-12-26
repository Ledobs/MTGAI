using DeckLab.Domain;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public partial class MainPage
{
    static string BoxFor(Copy copy)=>copy.Market?.Card.Color is {} color && Boxes.Contains(color)
        ? T("Box"+color) : L("Unsorted");

    // Never write during preview. A single transaction records the precise set of confirmed changes.
    async Task ChangeItems(string title,string message,List<ActionData> changes,bool exit=false,bool erase=false)
    {
        if(writing || preparing || operation!=null || changes.Count==0) return;
        writing=true;
        try
        {
            if(changes.Any(DeckChanges.IsNote)) message+="\n\n"+L("PcOnly");
            if(!await DisplayAlertAsync(title,message,erase ? L("Delete") : T("Confirm"),T("Cancel"))) return;
            await Task.Run(()=>inventory.RecordBatch(changes));
            if(exit)
            {
                if(ListPanel.IsVisible) ResetList();
                scope=null;
                current=null;
                Active.IsVisible=false;
            }
            await Refresh();
            if(exit)
            {
                ResetSearch(this,EventArgs.Empty);
                ShowBrowser();
            }
            else if(savedList?.Deck is Guid deck)
                ViewList(CollectionBrowser.Plans(view).Single(s=>s.Deck==deck));
        }
        catch(Exception ex) { Failure(ex,"Error"); }
        finally { writing=false; }
    }

    async void ManageRow(object? sender,EventArgs e)
    {
        if(writing || savedList?.Deck is not Guid id || sender is not Button {CommandParameter:int i} || i>=listCards.Length) return;
        var card=listCards[i];
        var line=card.Line;
        var all=L("RemoveLine",line.Quantity);
        var options=new List<string>{L("Read"),L("MinusOne")};
        if(line.Quantity>1) options.Add(all);
        var choice=await DisplayActionSheetAsync(line.Name,T("Cancel"),null,options.ToArray());
        if(choice==L("Read")) { ReadCard(Describe(card)); return; }
        if(choice!=all && choice!=L("MinusOne")) return;
        int count=choice==all ? line.Quantity : 1;
        await ChangeItems(L("EditDeck"),L("Reduce",count,line.Name,T("Zone"+line.Zone),savedList.Name),
            DeckChanges.RemoveRows(view,id,new(){{i,count}},BoxFor));
    }

    async void ManageSaved(object? sender,EventArgs e)
    {
        if(writing || savedList?.Deck is not Guid id) return;
        var zones=listCards.GroupBy(p=>p.Line.Zone)
            .ToDictionary(g=>L("ClearZone",T("Zone"+g.Key),g.Sum(p=>p.Line.Quantity)),g=>g.Key);
        var choice=await DisplayActionSheetAsync(savedList.Name,T("Cancel"),L("DeleteDeck"),zones.Keys.ToArray());
        if(choice==L("DeleteDeck")) await DeleteDeck(id,savedList.Name);
        else if(choice!=null && zones.TryGetValue(choice,out var zone))
        {
            var reductions=Enumerable.Range(0,listCards.Length).Where(i=>listCards[i].Line.Zone==zone)
                .ToDictionary(i=>i,i=>listCards[i].Line.Quantity);
            await ChangeItems(choice,L("ClearRows",T("Zone"+zone),savedList.Name,reductions.Values.Sum()),
                DeckChanges.RemoveRows(view,id,reductions,BoxFor));
        }
    }

    Task DeleteDeck(Guid id,string name)=>ChangeItems(L("DeleteDeck"),L("DeleteDeckConfirm",name),
        DeckChanges.RemoveDeck(view,id,BoxFor),exit:true,erase:true);

    async void DetachCopy(Deck deck,Copy copy)
    {
        await ChangeItems(L("Detach"),L("DetachConfirm",copy.Name,deck.Name),
            DeckChanges.Unlink(deck,copy,BoxFor));
    }

    async void RemovePhysical(object? sender,EventArgs e)
    {
        if(current is not {} copy) return;
        var detail=L("DeleteCopyConfirm",copy.Name,copy.SetCode,copy.Number,copy.Id.ToString("N")[..8],
            Tile.PlaceLabel(copy.Latest.Name,copy.Latest.Deck),copy.Decks.Count);
        await ChangeItems(L("DeleteCopy"),detail,[new(ActionKind.RemoveCopy,copy.Id)],exit:true,erase:true);
    }

    async void ManageShelf(object? sender,EventArgs e)
    {
        if(writing || scope is not {} shelf) return;
        if(shelf.Deck is Guid deck) { await DeleteDeck(deck,shelf.Name); return; }
        if(shelf.Location is not {} location) return;
        var copies=CollectionBrowser.Find(view,shelf:shelf).ToList();
        if(copies.Count==0) return;
        if(copies.Any(c=>c.Uncertain))
        {
            await DisplayAlertAsync(L("Manage"),T("Conflict"),T("Ok"));
            return;
        }
        var label=Tile.PlaceLabel(location.Name,location.Deck);
        var choice=await DisplayActionSheetAsync(L("AllInPlace",label,copies.Count),T("Cancel"),L("ErasePlace"),L("SortOut"));
        if(choice==L("ErasePlace"))
            await ChangeItems(choice,L("EraseConfirm",copies.Count,label),
                copies.Select(c=>new ActionData(ActionKind.RemoveCopy,c.Id)).ToList(),exit:true,erase:true);
        if(choice==L("SortOut"))
        {
            string Destination(Copy c)=>location.Deck==null && BoxFor(c)==location.Name
                ? (location.Name==L("Unsorted") ? L("OtherBox") : L("Unsorted")) : BoxFor(c);
            await ChangeItems(choice,L("SortConfirm",copies.Count,label),
                copies.Select(c=>new ActionData(ActionKind.Move,c.Id,Location:Destination(c))).ToList(),exit:true);
        }
    }
}
