using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

// Recyclable image view. A delayed response must not replace the next card's image.
public sealed class CardPhoto : Grid
{
    public static CatalogNetwork? Network { get; set; }
    public static readonly BindableProperty UrlProperty = BindableProperty.Create(nameof(Url),typeof(string),
        typeof(CardPhoto),null,propertyChanged:(b,_,_) => ((CardPhoto)b).Show());
    public string? Url { get => (string?)GetValue(UrlProperty); set => SetValue(UrlProperty,value); }
    readonly Image picture = new() { Aspect = Aspect.AspectFit };
    readonly Label fallback = new() { Text = T("NoPhoto"), FontSize = 11, HorizontalTextAlignment = TextAlignment.Center,
        VerticalOptions = LayoutOptions.Center };
    CancellationTokenSource? pending;
    public string Unavailable {set=>fallback.Text=value;}
    public CardPhoto()
    {
        Children.Add(fallback);
        Children.Add(picture);
        Loaded += (_,_) => Show();
        Unloaded += (_,_) => { pending?.Cancel(); picture.Source = null; };
    }

    async void Show()
    {
        pending?.Cancel();
        picture.Source = null;
        fallback.IsVisible = true;
        if (!IsLoaded || Network == null || Url == null) return;
        using var load = new CancellationTokenSource();
        pending = load;
        try
        {
            var path = await Network.ImageFile(Url,load.Token);
            if (path == null || load.IsCancellationRequested) return;
            picture.Source = ImageSource.FromFile(path);
            fallback.IsVisible = false;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        finally { if (pending == load) pending = null; }
    }
}

public sealed record PrintRow(Printing Card, CatalogInfo Info, int Count = 0)
{
    public string? Front => Card.Front;
    public string Name => Count > 0 ? $"✓ {Count} ×  {Card.Name}" : Card.Name;
    public string Detail => T("CatalogRow",Card.SetName,Card.Language.ToUpperInvariant(),Card.Code,Card.Number);
    public string Prices => string.Join("  ·  ",Card.Finishes.Select(f =>
        T(f) + " " + (Card.Quote(Info,f).CadCents is long n ? MainPage.Money(n / 100m) : "—")));
}

public partial class MainPage
{
    readonly ScryfallStore catalog = new(Path.Combine(FileSystem.AppDataDirectory,"scryfall.sqlite"));
    CatalogNetwork remote = null!;
    CatalogInfo? edition;
    CancellationTokenSource? import;
    PrintRef? picked;
    bool choosingExisting, reverse;
    int queryVersion, page;
    const int PageSize = 24;

    static string FxLine(CatalogInfo info) => info.Rate is { } fx
        ? T("FxLabel",fx.CadPerUsd.ToString("0.0000",System.Globalization.CultureInfo.GetCultureInfo("fr-CA")),
            fx.Date.ToString("yyyy-MM-dd")) : T("FxUnknown");

    static string Provenance(CatalogInfo info) => T("PriceSource", LocalTime(info.AsOf), FxLine(info)) +
        (info.Stale ? Environment.NewLine + T("PriceOld") : "");

    void RenderQuote(Copy card)
    {
        reverse = false;
        var quote = card.Market;
        PreviewCard.IsVisible = quote?.Card.Front != null;
        PreviewCard.Url = quote?.Card.Front;
        OtherFace.IsVisible = quote?.Card.Back != null;
        MatchButton.Text = T(quote == null || quote.Finish == null ? "Identify" : "OtherPrint");
        Estimate.Text = quote switch
        {
            null => T(card.Printing == null ? "NotMatched" : "PendingRef"),
            { Finish:null } => T("NeedsFinish"),
            { Usd:null } => T("PriceNone"),
            { CadCents:long cents } => T("QuoteDetail",quote.Usd.Value,Money(cents/100m)),
            _ => T("NoRate",quote.Usd.Value)
        };
        Origin.Text = quote == null ? "" : quote.Card.SetName + " · " + quote.Card.Language.ToUpperInvariant() +
            (quote.Finish == null ? "" : " · " + T(quote.Finish)) + Environment.NewLine + Provenance(quote.Source);
        if (card.History.Count > 0) Origin.Text += Environment.NewLine + T("ManualUsed");
    }

    void Flip(object? sender, EventArgs args)
    {
        reverse = !reverse;
        PreviewCard.Url = reverse ? current?.Market?.Card.Back : current?.Market?.Card.Front;
    }

    void OpenCatalog(object? sender, EventArgs args)
    {
        if (writing || operation != null || CatalogPanel.IsVisible) return;
        choosingExisting = sender == MatchButton;
        CatalogPanel.IsVisible = true;
        page = 0;
        CatalogQuery.Text = choosingExisting ? current?.Name : Form.IsVisible ? CardName.Text : "";
        DisplayCatalog();
    }

    void DisplayCatalog()
    {
        CatalogSummary.Text = edition == null ? T("CatalogEmpty") :
            T("CatalogStatus",edition.Count,LocalTime(edition.AsOf)) + (edition.Stale ? " · " + T("PriceOld") : "");
        RateText.Text = edition == null ? T("CatalogNotice") : FxLine(edition);
        UpdateCatalog.Text = T(import != null ? "Cancel" : edition == null ? "Download" : "Update");
        CatalogQuery.IsEnabled = edition != null;
        FindCards();
    }

    void CloseCatalog(object? sender, EventArgs args)
    {
        queryVersion++;
        CatalogQuery.Unfocus();
        CatalogPanel.IsVisible = false;
        PrintList.ItemsSource = null;
        if (StatsPanel.IsVisible) RenderStats();
    }

    bool ready, suspended;
    DateTimeOffset checkedAt;

    public void Wake()
    {
        suspended = false;
        if (ScanPanel.IsVisible && scanCard == null) StartReading();
        if (ready) AutoUpdate();
    }

    public void Suspend(bool closing)
    {
        suspended = true;
        StopReading();
        StopSession();
        if (Match.IsVisible) PauseTable();
        if (!closing) return;
        ready = false;
        Connectivity.Current.ConnectivityChanged -= NetworkChanged;
        import?.Cancel();
    }

    void NetworkChanged(object? sender, ConnectivityChangedEventArgs args) =>
        MainThread.BeginInvokeOnMainThread(() => { if (ready && !suspended) AutoUpdate(); });

    void AutoUpdate()
    {
        if (import != null || DateTimeOffset.UtcNow - checkedAt < TimeSpan.FromMinutes(10)) return;
        var connection = Connectivity.Current;
        if (connection.NetworkAccess != NetworkAccess.Internet || (OperatingSystem.IsAndroid() &&
            !connection.ConnectionProfiles.Any(p => p is ConnectionProfile.WiFi or ConnectionProfile.Ethernet)))
        {
            CatalogState(T("WaitWifi"));
            return;
        }
        _ = LoadCards(false,true);
    }

    void CatalogState(string message)
    {
        CatalogMessage.Text = message;
        CatalogMessage.IsVisible = message.Length > 0;
        CatalogButton.Text = T(import != null ? "WorkingCatalog" : message.Length > 0 && edition == null ?
            "AlertCatalog" : "Catalog");
    }

    void UpdateCards(object? sender, EventArgs args)
    {
        if (import != null) { import.Cancel(); return; }
        _ = LoadCards(sender == ImportCatalog,false);
    }

    async Task LoadCards(bool local, bool automatic)
    {
        using var job = new CancellationTokenSource(TimeSpan.FromMinutes(12));
        import = job;
        ImportCatalog.IsEnabled = false;
        UpdateCatalog.Text = T("Cancel");
        try
        {
            FileResult? file = null;
            if (local)
            {
                await DisplayAlertAsync(T("LocalFile"),T("FileHint"),T("Ok"));
                file = await FilePicker.Default.PickAsync();
                if (file == null) return;
            }
            else if (!automatic && !await DisplayAlertAsync(T("CatalogTitle"),T("RefreshPrompt"),T("Confirm"),T("Cancel"))) return;
            ImportSpinner.IsRunning = true;
            CatalogState(T(local ? "OfflineLoad" : "DownloadWait"));
            var progress = new Progress<int>(n => { if (import == job) CatalogState(T("Indexing",n)); });
            if (file != null)
            {
                var stamp = CatalogNetwork.FileStamp(file.FileName);
                await using var stream = await file.OpenReadAsync();
                await Task.Run(() => catalog.Import(stream, stamp,edition?.Rate,job.Token,progress));
            }
            else
            {
                await Task.Run(() => remote.Update(job.Token, progress));
                checkedAt = DateTimeOffset.UtcNow;
            }
            await Refresh();
            if (StatsPanel.IsVisible) RenderStats();
            if (SetsPanel.IsVisible) await LoadSets();
            CatalogState("");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            CatalogState(T(job.IsCancellationRequested ? "Skipped" : local ? "FileHint" : "CatalogError"));
        }
        finally
        {
            import = null;
            CatalogState(CatalogMessage.IsVisible ? CatalogMessage.Text ?? "" : "");
            ImportSpinner.IsRunning = false;
            ImportCatalog.IsEnabled = true;
            if (CatalogPanel.IsVisible) DisplayCatalog();
        }
    }

    void SearchCatalog(object? sender, TextChangedEventArgs e)
    {
        page = 0;
        if (CatalogPanel.IsVisible) FindCards();
    }

    async void FindCards()
    {
        var version = ++queryVersion;
        var term = CatalogQuery.Text?.Trim() ?? "";
        PrintList.IsVisible = Pagination.IsVisible = false;
        CatalogHint.IsVisible = true;
        CatalogHint.Text = T("CatalogHelp");
        if (edition == null || term.Length == 0) return;
        try
        {
            await Task.Delay(250);
            if (version != queryVersion) return;
            var offset = PageSize * page;
            var matches = await Task.Run(() => catalog.Search(term,offset,PageSize+1));
            if (version != queryVersion) return;
            CatalogHint.Text = T("NoMatches");
            CatalogHint.IsVisible = matches.Count == 0;
            PrintList.ItemsSource = matches.Take(PageSize).Select(p => new PrintRow(p,edition,view.Copies.Count(c => c.Market?.Card.Id == p.Id))).ToList();
            PrintList.IsVisible = matches.Count > 0;
            if (matches.Count > 0) PrintList.ScrollTo(0,animate:false);
            PreviousPage.IsEnabled = page > 0;
            NextPage.IsEnabled = matches.Count > PageSize;
            PageNumber.Text = T("PageNo",page+1);
            Pagination.IsVisible = PreviousPage.IsEnabled || NextPage.IsEnabled;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); CatalogHint.Text = T("CatalogUnavailable"); }
    }

    void TurnPage(object? sender,EventArgs args)
    {
        page = Math.Max(0,page + (sender == PreviousPage ? -1 : 1));
        FindCards();
    }

    void ClearPrinting(object? sender,EventArgs args)
    {
        picked = null;
        DefaultBox.SelectedIndex = 0;
        FreeText.IsVisible = PickLabel.IsVisible = false;
        CardName.IsReadOnly = SetCode.IsReadOnly = CardNumber.IsReadOnly = false;
    }

    static readonly string[] Boxes = ["W","U","B","R","G","M","C"];

    async void ChoosePrinting(object? sender, SelectionChangedEventArgs args)
    {
        if (args.CurrentSelection.FirstOrDefault() is not PrintRow row) return;
        ((CollectionView)sender!).SelectedItem = null;
        bool checklist = sender == Checklist;
        if (checklist) choosingExisting = false;
        CatalogQuery.Unfocus();
        var card = row.Card;
        if (checklist || card.Oracle != null)
        {
            var details = string.Join("\n\n",new[] { row.Detail,card.TypeLine,card.Oracle,row.Prices,
                card.Eur == null && card.EurFoil == null ? null : T("EuroPrices",card.Eur?.ToString("F2") ?? "—", card.EurFoil?.ToString("F2") ?? "—"),
                T("OwnedPrint",row.Count) }.Where(t => !string.IsNullOrWhiteSpace(t)));
            if (!await DisplayAlertAsync(card.Name,details,T(choosingExisting ? "Identify" : "SelectPrint"),T("Cancel"))) return;
        }
        if (card.Finishes.Length == 0) return;
        var finish = card.Finishes[0];
        if (card.Finishes.Length > 1)
        {
            string Option(string f) => T("ChooseLabel",T(f),
                card.Quote(row.Info,f).CadCents is long n ? Money(n/100m) : T("UnknownPrice"));
            var answer = await DisplayActionSheetAsync(T("PickFinish"),T("Cancel"),null,card.Finishes.Select(Option).ToArray());
            var selected = card.Finishes.FirstOrDefault(f => Option(f) == answer);
            if (selected == null) return;
            finish = selected;
        }
        var reference = new PrintRef(card.Id,finish);
        var caption = T("ChosenPrint",card.Name,card.Code,card.Number,T(finish));
        if (choosingExisting && current != null)
        {
            if (!await DisplayAlertAsync(T("Identify"),T("ApplyPrint",caption,current.Name),T("Confirm"),T("Cancel"))) return;
            if (await Record(new(ActionKind.Identify,current.Id,card.Name,SetCode:card.Code,Number:card.Number,Printing:reference)))
                CloseCatalog(sender,args);
            return;
        }
        if (checklist)
        {
            openCode = null;
            CloseSets(sender,args);
        }
        else CloseCatalog(sender,args);
        if (!Form.IsVisible) ShowPanel(Panel.Add);
        picked = reference;
        CardName.Text = card.Name;
        SetCode.Text = card.Code;
        CardNumber.Text = card.Number;
        DefaultBox.SelectedIndex = Array.IndexOf(Boxes,card.Color) + 1;
        CardName.IsReadOnly = SetCode.IsReadOnly = CardNumber.IsReadOnly = true;
        PickLabel.Text = caption;
        FreeText.IsVisible = PickLabel.IsVisible = true;
        Place.Focus();
    }
}
