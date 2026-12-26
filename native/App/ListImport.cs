using DeckLab.Domain;
using System.Text;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public record ListRow(int Index, string? Image, string Title, string Details, string Stock, Color Ink, string Type, bool Editable)
{
    public bool HasImage => Image != null;
}

public partial class MainPage
{
    Shelf? savedList;
    PlannedCard[] listCards = [];
    bool preparing;
    ListRow[] rows = [];
    DeckZone? zoneFilter;

    void OpenList(object? sender,EventArgs e)
    {
        if (writing || preparing) return;
        ListPanel.IsVisible = true;
        ListName.Text = PasteArea.Text = "";
        EditText(sender,e);
    }

    void CloseList(object? sender,EventArgs e)
    {
        if (writing || preparing) return;
        ResetList();
    }

    void ResetList()
    {
        ListPanel.IsVisible = false;
        savedList = null;
        rows = [];
        zoneFilter = null;
        LineQuery.Text = "";
        PreviewIn(ListDock,null);
        DeckContents.ItemsSource = null;
        listCards = [];
        PasteArea.Text = "";
    }

    void EditText(object? sender,EventArgs e)
    {
        ManageList.IsVisible=ListArea.IsVisible=FileList.IsVisible=StudyList.IsVisible=false;
        rows=[];
        zoneFilter=null;
        LineQuery.Text="";
        ListTitle.Text = T("ImportDeck");
        ListName.IsVisible = PasteArea.IsVisible = ChooseFile.IsVisible = true;
        DeckContents.IsVisible = EditList.IsVisible = false;
        ListSummary.Text = OperatingSystem.IsWindows()?L("ImportHint"):T("ImportHint");
        ListAction.Text = T("CheckList");
        ListAction.IsEnabled=true;
    }

    async void PickList(object? sender,EventArgs e)
    {
        if (preparing) return;
        preparing = true;
        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = T("OpenTxt") });
            if (file == null) return;
            await using var stream = await file.OpenReadAsync();
            var buffer = new byte[256001];
            int size = await stream.ReadAtLeastAsync(buffer,buffer.Length,false);
            if (size == buffer.Length) { ListSummary.Text=T("ListLimits"); return; }
            var content = new UTF8Encoding(false,true).GetString(buffer,0,size);
            PasteArea.Text = content;
            ListName.Text = Path.GetFileNameWithoutExtension(file.FileName).Split(" - Deck - ")[^1]
                .Replace("-main","",StringComparison.OrdinalIgnoreCase);
            await PreviewList(content);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { ListSummary.Text=T("BadList"); }
        finally { preparing=false; }
    }

    void ViewList(Shelf shelf)
    {
        if (shelf.Deck is not Guid id) return;
        savedList = shelf;
        listCards = view.Plans.GetValueOrDefault(id) ?? PlannedCard.Compare(view.Lists[id],view.Copies,_=>null);
        ListPanel.IsVisible = true;
        RenderList();
    }

    async Task PreviewList(string content)
    {
        var parsed = ListImport.Parse(content);
        if (!parsed.Valid)
        {
            ListSummary.Text = parsed.Errors.Length > 0 ? T("ListErrors",string.Join(", ",parsed.Errors.Take(12))) : T("ListLimits");
            return;
        }
        var id = Guid.NewGuid();
        var sample = new Snapshot(view.Copies,[],0,null) { Lists=new Dictionary<Guid,DeckLine[]> { [id]=parsed.Lines } };
        var preview = await Task.Run(()=>catalog.Enrich(sample));
        listCards = preview.Plans.GetValueOrDefault(id) ?? PlannedCard.Compare(parsed.Lines,view.Copies,_=>null);
        PasteArea.Unfocus();
        RenderList();
    }

    void RenderList()
    {
        ListArea.IsVisible=true;
        ListTools.IsVisible=OperatingSystem.IsWindows();
        ManageList.IsVisible=ListTools.IsVisible && savedList!=null;
        StudyList.IsVisible=ListTools.IsVisible && listCards.Length>0;
        FileList.IsVisible=ManageList.IsVisible && listCards.Length>0;
        ListAction.IsEnabled=savedList==null || listCards.Any(p=>p.Line.Zone==DeckZone.Main);
        ListTitle.Text = savedList?.Name ?? T("CheckList");
        ListAction.Text = T(savedList == null ? "SaveList" : "TestList");
        PasteArea.IsVisible = ChooseFile.IsVisible = false;
        ListName.IsVisible = EditList.IsVisible = savedList == null;
        DeckContents.IsVisible = true;
        rows = listCards.Select((p,i) =>
        {
            var l = p.Line;
            var label = $"{T("Zone"+l.Zone)}  ·  {l.Code} {l.Number}  ·  {T(l.Finish)}";
            return new ListRow(i,p.Print?.Front,$"{l.Quantity} × {l.Name}",label+(p.Print == null ? "  ?" : ""),
                T("InStock",p.Owned,l.Quantity),Color.FromArgb(l.Zone==DeckZone.Main ? "#C4C1D5" : "#FFC481"),
                p.Print?.TypeLine ?? "",ManageList.IsVisible);
        }).ToArray();
        if(!listCards.Any(p=>p.Line.Zone==zoneFilter)) zoneFilter=null;
        FilterRows();
        int Count(DeckZone zone) => listCards.Where(c=>c.Line.Zone==zone).Sum(c=>c.Line.Quantity);
        ListSummary.Text = T("ListCounts",Count(DeckZone.Main),Count(DeckZone.Commander),Count(DeckZone.Sideboard),
            listCards.Count(c=>c.Print==null)) + (savedList == null ? "\n"+T("PickLeader") : "");
    }

    void RowsChanged(object? sender,TextChangedEventArgs e) => FilterRows();

    void FilterRows()
    {
        if(PickZone==null || DeckContents==null) return;
        PickZone.Text=zoneFilter==null ? L("AllZones") : T("Zone"+zoneFilter);
        var term=LineQuery.Text?.Trim() ?? "";
        var matches=rows.Where(r=>(zoneFilter==null || listCards[r.Index].Line.Zone==zoneFilter) &&
            $"{r.Title} {r.Type} {r.Details}".Contains(term,StringComparison.OrdinalIgnoreCase)).ToArray();
        DeckContents.ItemsSource=matches;
        PreviewIn(ListDock,matches.Length>0 ? Describe(listCards[matches[0].Index]) : null);
    }

    async void FilterZone(object? sender,EventArgs e)
    {
        var options=listCards.Select(p=>p.Line.Zone).Distinct().ToDictionary(z=>T("Zone"+z));
        string choice=await DisplayActionSheetAsync(L("AllZones"),T("Cancel"),null,[L("AllZones"),..options.Keys]);
        if(choice==L("AllZones")) zoneFilter=null;
        else if(choice!=null && options.TryGetValue(choice,out var zone)) zoneFilter=zone;
        else return;
        FilterRows();
    }

    void ToggleCommander(object? sender,SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not ListRow row) return;
        DeckContents.SelectedItem = null;
        if (writing || preparing || row.Index>=listCards.Length) return;
        var card = listCards[row.Index];
        if(savedList!=null)
        {
            if(OperatingSystem.IsWindows()) ReadCard(Describe(card));
            return;
        }
        if (card.Line.Quantity != 1 || card.Line.Zone is not (DeckZone.Main or DeckZone.Commander)) return;
        var zone = card.Line.Zone==DeckZone.Main ? DeckZone.Commander : DeckZone.Main;
        listCards[row.Index] = card with { Line = card.Line with { Zone=zone } };
        RenderList();
    }

    async void FileExisting(object? sender,EventArgs e)
    {
        if(writing || preparing || savedList?.Deck is not Guid id) return;
        preparing=true;
        ListPanel.IsEnabled=false;
        try
        {
            if(await FileDeck(new(id,savedList.Name),false)) ViewList(savedList);
        }
        catch(Exception ex) { Failure(ex,"Error"); }
        finally { preparing=false;ListPanel.IsEnabled=true; }
    }

    async Task<bool> FileDeck(Deck deck,bool import)
    {
        if(writing || operation!=null) return false;
        writing=true;
        try
        {
            var options=new List<string>{L("MainOnly")};
            if(listCards.Any(p=>p.Line.Zone is DeckZone.Sideboard or DeckZone.Companion)) options.Add(L("WithSide"));
            if(import) options.Add(L("ListOnly"));
            var choice=await DisplayActionSheetAsync(L("FileQuestion",deck.Name),T("Cancel"),null,options.ToArray());
            if(choice==null || !options.Contains(choice)) return false;
            bool physical=choice!=L("ListOnly");
            var fresh=await Task.Run(()=>catalog.Enrich(inventory.Snapshot()));
            DeckFiling plan;
            try
            {
                plan=DeckFiling.Prepare(deck,listCards,fresh.Copies,import,physical,choice==L("WithSide"));
            }
            catch(InvalidDataException ex)
            {
                await DisplayAlertAsync(L("FileDeck"),L("FinishError",ex.Message),T("Ok"));
                return false;
            }
            if(physical)
            {
                string summary=L("FilePreview",plan.Created,plan.Moved,plan.Kept,plan.Shared,plan.Unidentified);
                if(plan.Actions.Count==0)
                {
                    await DisplayAlertAsync(L("Stored",deck.Name),summary,T("Ok"));
                    await Refresh();
                    return true;
                }
                if(!await DisplayAlertAsync(L("Stored",deck.Name),summary,T("Confirm"),T("Cancel"))) return false;
            }
            await Task.Run(()=>inventory.RecordBatch(plan.Actions));
            await Refresh();
            return true;
        }
        finally { writing=false; }
    }

    async void ListNext(object? sender,EventArgs e)
    {
        if (writing || preparing) return;
        if (savedList is { } shelf) { CloseList(sender,e); StartPractice(shelf); return; }
        ListPanel.IsEnabled=false;
        preparing=true;
        try
        {
            if (PasteArea.IsVisible) { await PreviewList(PasteArea.Text ?? ""); return; }
            var lines = listCards.Select(c=>c.Line).ToArray();
            if (!ListImport.ValidDeck(lines)) { ListSummary.Text=T("ListLimits"); return; }
            if(OperatingSystem.IsWindows() && lines.Count(p=>p.Zone==DeckZone.Commander)>2 &&
               !await DisplayAlertAsync(T("Commander"),L("LeaderCheck"),T("Confirm"),T("Cancel"))) return;
            var name = ListName.Text?.Trim();
            if (string.IsNullOrEmpty(name) || view.Decks.Any(d=>string.Equals(d.Name,name,StringComparison.OrdinalIgnoreCase)))
            {
                await DisplayAlertAsync(T("ImportDeck"),T("UniqueName"),T("Ok"));
                return;
            }
            if (view.Lists.Values.Any(previous=>previous.SequenceEqual(lines)) &&
                !await DisplayAlertAsync(T("ImportDeck"),T("DuplicateList"),T("Confirm"),T("Cancel"))) return;
            var id = Guid.NewGuid();
            if (OperatingSystem.IsWindows()?await FileDeck(new(id,name),true):await Record(new(ActionKind.ImportDeck,id,name,Lines:lines)))
            {
                ResetSearch(sender,e);
                ViewList(CollectionBrowser.Plans(view).First(d=>d.Deck==id));
            }
        }
        catch (Exception ex) { Failure(ex,"Error"); ListSummary.Text=T("BadList"); }
        finally { preparing=false; ListPanel.IsEnabled=true; }
    }
}
