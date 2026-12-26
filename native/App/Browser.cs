using DeckLab.Domain;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public sealed record Tile(string Name, string Subtitle, string Place, string Status, Copy? Card, Shelf? Shelf)
{
    public bool HasPlace => Place.Length > 0;
    public string? ImageUrl => Card?.Market?.Card.Front;
    public bool HasImage => ImageUrl != null;
    public bool Placeholder => !HasImage;
    public string Price => Card?.Value is long n ? MainPage.Money(n / 100m) :
        Card?.Market is { Finish:null } ? T("NeedsFinish") : T("UnknownPrice");
    public string Initial => System.Globalization.StringInfo.GetNextTextElement(Name).ToUpperInvariant();
    public Color Accent => Color.FromArgb(Card is { Uncertain:true } or { Shared:true } ? "#FFD18C" : "#C6B8FA");

    public static Brush Sleeve(string name)
    {
        var hue = name.Aggregate(0, (h, letter) => (h * 31 + letter) % 360);
        var color = Color.FromHsla(hue / 360.0, .43, .39);
        return new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(color, 0),
            new GradientStop(Color.FromArgb("#27213F"), 1)
        }, new Point(0,0), new Point(1,1));
    }

    public Brush Cover => Sleeve(Name);

    public static Tile ForCopy(Copy c)
    {
        var edition = $"{c.SetCode} {c.Number}".Trim();
        var number = c.Id.ToString("N")[..6].ToUpperInvariant();
        var status = c.Uncertain ? T("Uncertain") : c.Decks.Count switch
        {
            0 => T("StatusFree"), 1 => T("StatusUsed"), _ => T("StatusShared", c.Decks.Count)
        };
        return new(c.Name, edition.Length == 0 ? T("Serial", number) : T("Ref", edition, number),
            PlaceLabel(c.Latest.Name,c.Latest.Deck), status, c, null);
    }

    public static string PlaceLabel(string name,Guid? deck)=>deck==null ? name : T("LabStored",name);

    public static string CountLabel(int count) => count == 1 ? T("CopiesOne") : T("CopiesMany", count);

    public static Tile ForShelf(Shelf shelf, string? tag = null) => new(PlaceLabel(shelf.Name,shelf.Location?.Deck),
        tag ?? T(shelf.Location == null ? "PlanKind" : shelf.Location.Deck != null ? "DeckKind" : "PlaceKind"),
        "", CountLabel(shelf.Count) + "  ›", null, shelf);
}

public partial class MainPage
{
    enum Panel { Detail, Add, Sync }
    enum Section { Home, Places, Plans, Practice, Stats, Life }
    Section section = Section.Places;
    bool sortByType;
    Shelf? scope;
    CopyFilter filter;
    bool compact, resetting;
    bool CardsVisible => section == Section.Home || scope != null;
    bool ListMode => compact || !CardsVisible;

    void ResizePage(object? sender, EventArgs args)
    {
        if (Columns == null) return;
        ResizeDocks();
        var available=Math.Min(1340,Width)-(StockDock?.IsVisible==true ? StockDock.WidthRequest+12 : 0);
        Columns.Span = ListMode ? 1 : Math.Clamp((int)(available / 185), Width < 330 ? 1 : 2, 7);
        Banner.HeightRequest = Height < 570 || (OperatingSystem.IsWindows() && CardsVisible) ? 78 : Width < 650 ? 112 : 154;
        Banner.IsVisible = Height > 425;
        if (GameHelp == null) return;
        GameHelp.IsVisible = Height >= 540;
        if(OperatingSystem.IsWindows()) return;
        HandZone.HeightRequest = Height < 500 ? 94 : 152;
        if (TablePanel.IsVisible) RenderPractice();
    }

    static void Highlight(Button button, bool active)
    {
        button.BackgroundColor = Color.FromArgb(active ? "#774020" : "#222128");
        button.TextColor = Color.FromArgb(active ? "#FFFFFF" : "#CBC6DA");
        button.FontAttributes = active ? FontAttributes.Bold : FontAttributes.None;
    }

    void ShowBrowser()
    {
        Scroll.IsVisible = TablePanel.IsVisible = Form.IsVisible = Active.IsVisible = SyncPanel.IsVisible = false;
        SetActionMode(false);
        Tabs.IsVisible = true;
        CatalogButton.IsVisible = true;
        Setup.IsVisible = section == Section.Life;
        StatsPanel.IsVisible = section == Section.Stats;
        Browser.IsVisible = !Setup.IsVisible && !StatsPanel.IsVisible;
        Resume.IsVisible = game != null;
        if (Setup.IsVisible) RefreshSeats();
        if (StatsPanel.IsVisible) RenderStats();
        NavigationButton.Text = T("Wifi");
        NavigationButton.IsEnabled = connectedStorage;
        Highlight(PlacesTab, section is Section.Home or Section.Places);
        Highlight(DeckTab, section == Section.Plans);
        Highlight(PlayTab, section == Section.Practice);
        Highlight(StatsTab, section == Section.Stats);
        Highlight(LifeTab, section == Section.Life);
        Browse();
    }

    void Browse()
    {
        if (view == null || !Browser.IsVisible) return;
        var scoped = scope != null;
        NavigationButton.Text = T(scoped ? "Return" : "Wifi");
        NavigationButton.IsEnabled = scoped || connectedStorage;
        Heading.Text = scope!=null ? Tile.PlaceLabel(scope.Name,scope.Location?.Deck) : T(section switch {
            Section.Places => "Binders", Section.Plans => "Decks", Section.Practice => "TryTitle", _ => "Browse"
        });
        Query.Placeholder = T(CardsVisible ? "Search" : "Lookup");
        FolderActions.IsVisible = !scoped && section is Section.Places or Section.Plans or Section.Practice;
        ScanButton.IsVisible = OperatingSystem.IsAndroid() && section == Section.Places;
        ImportButton.IsVisible = section == Section.Plans && !scoped;
        StudyPhysical.IsVisible = OperatingSystem.IsWindows() && section==Section.Plans && scope?.Deck!=null;
        SeriesButton.IsVisible = AllCardsButton.IsVisible = section == Section.Places;
        Sort.IsVisible = section != Section.Places;
        Grid.SetColumn(Sort, 0);
        Sort.Text = T(sortByType ? "ByName" : "ByType");
        Mode.IsVisible = Filters.IsVisible = CardsVisible;
        ManageScope.IsVisible=OperatingSystem.IsWindows() && scoped;
        Mode.Text = T(compact ? "Tiles" : "Rows");
        Highlight(AllChip, filter == CopyFilter.All);
        Highlight(SharedChip, filter == CopyFilter.Shared);
        Highlight(FreeChip, filter == CopyFilter.Unassigned);
        Highlight(CheckChip, filter == CopyFilter.Uncertain);
        Create.IsVisible = section is Section.Home or Section.Places or Section.Plans;
        Create.Text = T(section != Section.Plans ? "NewShort" : scoped ? "PlanPreview" : "NewDeck");
        if (scoped && section == Section.Plans)
        {
            FolderActions.IsVisible = Sort.IsVisible = true;
            Sort.Text = T("FormatType") + " · " + TypeOf(view.Decks.First(d => d.Id == scope!.Deck));
        }
        var template = (DataTemplate)Resources[ListMode ? "Compact" : "Mosaic"];
        if (Results.ItemTemplate != template) Results.ItemTemplate = template;
        List<Tile> items;
        if (CardsVisible)
        {
            items = CollectionBrowser.Find(view, Query.Text, filter, scope)
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(Tile.ForCopy).ToList();
            var shared = items.Count(i => i.Card!.Shared);
            Summary.Text = T("Dashboard", Tile.CountLabel(items.Count),
                shared == 1 ? T("SharedOne") : T("SharedMany", shared));
        }
        else
        {
            var shelves = section == Section.Places ? CollectionBrowser.Locations(view) : CollectionBrowser.Plans(view);
            var types = view.Decks.ToDictionary(d => d.Id, TypeOf);
            var values = view.Copies.GroupBy(c => new StorageLocation(c.Latest.Name, c.Latest.Deck))
                .ToDictionary(g => g.Key, g => SummaryValue.From(g));
            string Tag(Shelf row)
            {
                if (row.Deck is Guid id) return view.Lists.ContainsKey(id) ? T("ListTag",types[id]) : types[id];
                var val = values[row.Location!];
                return T(row.Location!.Deck == null ? "PlaceKind" : "DeckKind") + " · " +
                    (val.Known == 0 ? T("UnknownPrice") : Money(val.Cad) + " · " + T("Priced", val.Known, val.Total));
            }
            var term = Query.Text?.Trim() ?? "";
            items = shelves.Where(s => s.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    Tag(s).Contains(term, StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => sortByType && s.Deck != null ? Tag(s) : "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(s => Tile.ForShelf(s, Tag(s))).ToList();
            Summary.Text = section == Section.Places ? Tile.CountLabel(view.Copies.Count) + "   ·   " +
                T("Priced", view.Copies.Count(c => c.Value != null), view.Copies.Count) :
                T(section == Section.Plans ? "PlansHint" : "TryHint");
        }
        PreviewIn(StockDock,items.FirstOrDefault()?.Card is {} first ? Describe(first) : null);
        ResizePage(this, EventArgs.Empty);
        Results.ItemsSource = items;
        Results.IsVisible = items.Count != 0;
        Blank.IsVisible = !Results.IsVisible;
        bool filtered = !string.IsNullOrWhiteSpace(Query.Text) || filter != CopyFilter.All;
        BlankText.Text = T(filtered ? "NoResults" : scoped ? "EmptyPlan" : section switch
        {
            Section.Places => "NoPlaces", Section.Plans => "NoPlans", Section.Practice => "NoTest", _ => "Empty"
        });
        ExampleNote.IsVisible = ExampleButton.IsVisible = !filtered && section is (Section.Home or Section.Places) && view.Copies.Count == 0;
        ClearFilters.IsVisible = filtered;
    }

    void ResetSearch(object? sender, EventArgs args)
    {
        resetting = true;
        Query.Text = "";
        filter = CopyFilter.All;
        resetting = false;
        Browse();
    }

    static string TypeOf(Deck d) => d.Format.Length > 0 ? d.Format : T("Unclassified");

    async void SortDecks(object? sender, EventArgs args)
    {
        if (scope?.Deck is Guid id)
        {
            var type = (await DisplayPromptAsync(T("SetType"), T("EnterType"), T("Save"), T("Cancel"),
                T("FormatHint"), 42, initialValue:view.Decks.First(d => d.Id == id).Format))?.Trim();
            if (!string.IsNullOrWhiteSpace(type)) await Record(new(ActionKind.SetFormat, id, type));
            return;
        }
        sortByType = !sortByType;
        Browse();
    }

    void TabChanged(object? sender, EventArgs args)
    {
        if (writing) return;
        scope = null;
        section = sender == PlacesTab ? Section.Places : sender == DeckTab ? Section.Plans :
            sender == PlayTab ? Section.Practice : sender == LifeTab ? Section.Life :
            sender == StatsTab ? Section.Stats : Section.Home;
        Browser.IsVisible = false;
        ResetSearch(sender, args);
        ShowBrowser();
    }

    void SearchChanged(object? sender, TextChangedEventArgs args)
    {
        if (!resetting) Browse();
    }

    void ToggleMode(object? sender, EventArgs args)
    {
        compact = !compact;
        Browse();
    }

    void FilterChanged(object? sender, EventArgs args)
    {
        filter = sender == FreeChip ? CopyFilter.Unassigned : sender == SharedChip ? CopyFilter.Shared :
            sender == CheckChip ? CopyFilter.Uncertain : CopyFilter.All;
        Browse();
    }

    void OpenItem(object? sender, SelectionChangedEventArgs args)
    {
        if (args.CurrentSelection.FirstOrDefault() is not Tile item) return;
        Results.SelectedItem = null;
        if (writing) return;
        Query.Unfocus();
        if (item.Card != null)
        {
            current = item.Card;
            ShowPanel(Panel.Detail);
        }
        else if (section == Section.Practice) StartPractice(item.Shelf!);
        else if (item.Shelf?.Deck is Guid deck && view.Lists.ContainsKey(deck)) ViewList(item.Shelf);
        else
        {
            scope = item.Shelf;
            ResetSearch(sender, args);
        }
    }

    void CreateItem(object? sender, EventArgs args)
    {
        if (writing) return;
        if (section is Section.Home or Section.Places)
        {
            ShowPanel(Panel.Add);
        }
        else if (scope != null) StartPractice(scope);
        else NewDeck(sender, args);
    }

    void ShowPanel(Panel panel)
    {
        CatalogButton.IsVisible = false;
        StatsPanel.IsVisible = Setup.IsVisible = Browser.IsVisible = Tabs.IsVisible = false;
        Scroll.IsVisible = true;
        InventoryPanel.IsVisible = panel != Panel.Sync;
        SyncPanel.IsVisible = panel == Panel.Sync;
        Active.IsVisible = Links.IsVisible = panel == Panel.Detail;
        Form.IsVisible = panel == Panel.Add;
        NavigationButton.Text = T("Return");
        NavigationButton.IsEnabled = true;
        if (Active.IsVisible) RenderCopy();
        _ = Scroll.ScrollToAsync(0,0,false);
        if (Form.IsVisible) CardName.Focus();
    }

    protected override bool OnBackButtonPressed()
    {
        if (Reader.IsVisible) { CloseReader(this,EventArgs.Empty); return true; }
        if (StudyPanel.IsVisible) { CloseStudy(this,EventArgs.Empty); return true; }
        if (writing || operation != null) return true;
        if (ScanPanel.IsVisible) { CloseScan(this,EventArgs.Empty); return true; }
        if (ListPanel.IsVisible) { CloseList(this,EventArgs.Empty); return true; }
        if (SetsPanel.IsVisible) { CloseSets(this,EventArgs.Empty); return true; }
        if (CatalogPanel.IsVisible) { CloseCatalog(this,EventArgs.Empty); return true; }
        if (Scroll.IsVisible || TablePanel.IsVisible || scope != null)
        {
            Navigate(this, EventArgs.Empty);
            return true;
        }
        if (Match.IsVisible) { LeaveMatch(this, EventArgs.Empty); return true; }
        if (section != Section.Places)
        {
            TabChanged(PlacesTab, EventArgs.Empty);
            return true;
        }
        return base.OnBackButtonPressed();
    }
}
