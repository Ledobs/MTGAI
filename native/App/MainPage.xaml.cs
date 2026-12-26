using System.Globalization;
using System.Security.Authentication;
using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public partial class MainPage : ContentPage
{
    IInventory inventory = null!;
    LocalLink link = null!;
    Snapshot view = null!;
    CancellationTokenSource? operation;
    Copy? current;
    bool writing, connectedStorage;

    public MainPage()
    {
        InitializeComponent();
        CardPhoto.Network = remote = new(catalog,FileSystem.AppDataDirectory);
        DefaultBox.ItemsSource = new[] { T("ChooseBox") }.Concat(Boxes.Select(c => T("Box"+c))).ToList();
        DefaultBox.SelectedIndex = 0;
        ConfigureTable();
        NavigationButton.IsEnabled = false;
        Loaded += Initialize;
    }

    async void Initialize(object? sender, EventArgs args)
    {
        Loaded -= Initialize;
        try
        {
            var file = Path.Combine(FileSystem.AppDataDirectory, "personal.sqlite");
            inventory = await Task.Run(() => new InventoryStore(file));
            await Refresh();
            RestoreTable();
            ShowBrowser();
            ready = true;
            Connectivity.Current.ConnectivityChanged += NetworkChanged;
            AutoUpdate();
#if WINDOWS
            await PreviewArguments(Environment.GetCommandLineArgs());
#endif
        }
        catch (Exception ex) { Failure(ex, "LoadError"); return; }
        try
        {
            link = new LocalLink(inventory);
            await link.Initialize();
            Target.Text = link.Host;
            Phone.IsVisible = OperatingSystem.IsAndroid();
            connectedStorage = NavigationButton.IsEnabled = true;
            RenderSync();
        }
        catch (Exception ex) { Failure(ex, "FailedStorage"); }
    }

    static string LocalTime(DateTimeOffset instant) =>
        instant.ToLocalTime().ToString("dd MMM yyyy · HH:mm:ss", CultureInfo.GetCultureInfo("fr-CA"));

    void Failure(Exception ex, string key)
    {
        System.Diagnostics.Debug.WriteLine(ex);
        ErrorText.Text = T(key);
        ErrorText.IsVisible = true;
    }

    readonly SemaphoreSlim refreshGate = new(1,1);
    async Task Refresh(Guid? focus = null)
    {
        await refreshGate.WaitAsync();
        try { await RefreshCore(focus); }
        finally { refreshGate.Release(); }
    }

    async Task RefreshCore(Guid? focus)
    {
        var raw = await Task.Run(inventory.Snapshot);
        try
        {
            edition = await Task.Run(catalog.Info);
            view = await Task.Run(() => catalog.Enrich(raw));
        }
        catch (Exception ex)
        {
            view = raw;
            Failure(ex,"CatalogUnavailable");
        }
        Pending.Text = view.Pending == 0 ? T("Clean") : T("Pending", view.Pending);
        LastSuccess.Text = view.LastSync is { } at ? T("Last", LocalTime(at)) : T("Unknown");
        var chosen = focus ?? current?.Id;
        current = view.Copies.FirstOrDefault(c => c.Id == chosen);
        if (Active.IsVisible) RenderCopy();
        if (Browser.IsVisible) Browse();
    }

    void RenderCopy()
    {
        DeckRows.Clear();
        var card = current;
        if (card != null)
        {
            Metadata.Text = $"{card.SetCode} {card.Number}  ·  {card.Id.ToString("N")[..8].ToUpperInvariant()}";
            ActiveName.Text = card.Name;
            RenderQuote(card);
            CardValue.Text = card.Value is long cents ? Money(cents / 100m) : T("UnknownPrice");
            HistoryText.Text = string.Join(Environment.NewLine, card.History.Select(h =>
                T("At", LocalTime(h.At), Money(h.Cents / 100m))));
            CurrentPlace.Text = Tile.PlaceLabel(card.Latest.Name,card.Latest.Deck);
            Stamp.Text = string.Join(Environment.NewLine, card.Positions.Select(p =>
                T("When", p.Name, LocalTime(p.At), T(p.Device == inventory.Device ? "Here" : "There"))));
            Warning.IsVisible = card.Uncertain;
            Warning.Text = T("Conflict");
        }
        DeckHelp.Text = T(card == null ? "NoCopy" : view.Decks.Count == 0 ? "NoDeck" : "LinkHint");
        Shortage.IsVisible = card?.Shared == true;
        if (card?.Shared == true) Shortage.Text = T("Shared",card.MissingTogether(view.Decks.Select(d=>d.Id)));
        foreach (var deck in view.Decks)
        {
            if (view.Lists.ContainsKey(deck.Id) && (!OperatingSystem.IsWindows() || card?.For(deck.Id) is null or Readiness.Unlinked)) continue;
            var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing=8 };
            var labels = new VerticalStackLayout { Spacing=4, VerticalOptions=LayoutOptions.Center };
            labels.Add(new Label { Text=deck.Name, FontAttributes=FontAttributes.Bold });
            row.Add(labels);
            if (card != null)
            {
                var state = card.For(deck.Id);
                bool linked = state != Readiness.Unlinked;
                if (linked)
                {
                    string detail = state switch
                    {
                        Readiness.Retrieve => T("Get",card.Latest.Name),
                        Readiness.CheckLocation => T("Check"),
                        _ => T(card.Latest.Deck == deck.Id ? "In" : "Ready")
                    };
                    labels.Add(new Label { Text=detail, FontSize=13, TextColor=Color.FromArgb(
                        state == Readiness.Ready ? "#75E3C0" : "#FFD083") });
                }
                if (!linked || card.Latest.Deck != deck.Id || card.Uncertain)
                {
                    var action = new Button { Text=T(linked ? "MoveDeck" : "Assign") };
                    action.Clicked += async (_,_) =>
                    {
                        if (!linked) await Record(new(ActionKind.Link, card.Id, Deck:deck.Id));
                        else if (await DisplayAlertAsync(T("Move"), T("To",deck.Name), T("Confirm"), T("Cancel")))
                            await Record(new(ActionKind.Move, card.Id, Deck:deck.Id));
                    };
                    row.Add(action,1);
                }
                if(linked && OperatingSystem.IsWindows())
                    row.Add(Act(L("Detach"),()=>DetachCopy(deck,card)),2);
            }
            DeckRows.Add(row);
        }
    }

    async Task<bool> Record(ActionData data)
    {
        if (writing || operation != null) return false;
        writing = true;
        try
        {
            await Task.Run(() => inventory.Record(data));
            await Refresh(data.Kind is ActionKind.AddCopy or ActionKind.AddPrinting ? data.Entity : null);
            return true;
        }
        catch (Exception ex) { Failure(ex,"Error"); return false; }
        finally { writing = false; }
    }

    void HideForm(object? sender, EventArgs e) => ShowBrowser();

    async void SaveCopy(object? sender, EventArgs e)
    {
        var location = Place.Text?.Trim();
        if (string.IsNullOrWhiteSpace(location) && DefaultBox.SelectedIndex > 0)
            location = (string)DefaultBox.SelectedItem;
        if (string.IsNullOrWhiteSpace(CardName.Text) || string.IsNullOrWhiteSpace(location))
        {
            await DisplayAlertAsync(T("New"), T("MissingStorage"), T("Ok"));
            return;
        }
        if (await Record(new(picked == null ? ActionKind.AddCopy : ActionKind.AddPrinting, Guid.NewGuid(),
            CardName.Text.Trim(), location, SetCode:SetCode.Text?.Trim().ToUpperInvariant() ?? "",
            Number:CardNumber.Text?.Trim() ?? "",Printing:picked)))
        {
            ClearPrinting(sender,e);
            CardName.Text = SetCode.Text = CardNumber.Text = Place.Text = "";
            ShowPanel(Panel.Detail);
        }
    }

    async void Example(object? sender, EventArgs e)
    {
        if (await Record(new(ActionKind.AddCopy, Guid.NewGuid(), T("Demo"), T("Binder"), SetCode:"LAB", Number:"007a")))
            ShowPanel(Panel.Detail);
    }

    async void NewDeck(object? sender, EventArgs e)
    {
        var name = (await DisplayPromptAsync(T("NewDeckTitle"), T("DeckName"), T("Save"), T("Cancel"),
            T("DeckHint"), 100))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (view.Decks.Any(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            await DisplayAlertAsync(T("NewDeckTitle"), T("DeckExists"), T("Ok"));
            return;
        }
        await Record(new(ActionKind.AddDeck, Guid.NewGuid(), name));
    }

    async void MoveToPlace(object? sender, EventArgs e)
    {
        if (current is not { } card) return;
        var location = (await DisplayPromptAsync(T("Move"), T("Position"), T("Confirm"), T("Cancel"),
            T("Binder"), 100))?.Trim();
        if (!string.IsNullOrEmpty(location)) await Record(new(ActionKind.Move, card.Id, Location:location));
    }

    void Navigate(object? sender, EventArgs e)
    {
        if (operation != null || writing) return;
        if (Scroll.IsVisible) ShowBrowser();
        else if (TablePanel.IsVisible) EndPractice(sender, e);
        else if (scope != null) { scope = null; ResetSearch(sender, e); }
        else if (connectedStorage) ShowPanel(Panel.Sync);
    }

    void RenderSync()
    {
        bool paired = link.Peer != null, active = operation != null;
        Trust.Text = T(paired ? "Paired" : "NotPaired");
        StartButton.Text = T(active ? "Cancel" : paired ? "Start" : "Pair");
        RevokeButton.IsVisible = paired && !active;
        Spinner.IsVisible = Spinner.IsRunning = active;
        Target.IsEnabled = NavigationButton.IsEnabled = !active;
        if (!active) { Invitation.IsVisible = false; Qr.Source = null; }
    }

    public void StopSession() => operation?.Cancel();

    async void StartSync(object? sender, EventArgs e)
    {
        if (operation != null) { StopSession(); return; }
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        operation = deadline;
        bool pair = link.Peer == null;
        RenderSync();
        SyncStatus.Text = "";
        try
        {
            await link.Run(pair, Target.Text?.Trim() ?? "", (host, image) =>
            {
                SyncStatus.Text = T(OperatingSystem.IsWindows() ? "Wait" : "Joining",host);
                if (image == null) return;
                Qr.Source = ImageSource.FromStream(() => new MemoryStream(image));
                Invitation.IsVisible = true;
            }, code => MainThread.InvokeOnMainThreadAsync(() =>
                DisplayAlertAsync(T("Verify"), T("Compare",code), T("Confirm"), T("Cancel"))), deadline.Token);
            Target.Text = link.Host;
            SyncStatus.Text = T(pair ? "Connected" : "Done");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            SyncStatus.Text = T(ex switch
            {
                OperationCanceledException => "Expired", AuthenticationException => "Auth",
                InvalidOperationException { Message:"private" } => "Private",
                InvalidOperationException { Message:"wifi" } => "NeedWifi",
                InvalidOperationException { Message:"permission" } => "NeedPermission",
                InvalidOperationException { Message:"ip" } => "WrongIP",
                _ => "Retry"
            });
        }
        finally
        {
            try { await Refresh(); } catch (Exception ex) { Failure(ex, "LoadError"); }
            operation = null;
            RenderSync();
        }
    }

    async void Revoke(object? sender, EventArgs e)
    {
        if (operation != null || !await DisplayAlertAsync(T("Refuse"),T("Unpair"),T("Confirm"),T("Cancel"))) return;
        try
        {
            link.Forget();
            Target.Text = "";
            SyncStatus.Text = T("Unpaired");
            RenderSync();
            await Refresh();
        }
        catch (Exception ex) { Failure(ex, "FailedStorage"); }
    }
}
