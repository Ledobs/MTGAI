using DeckLab.Domain;
using System.Globalization;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public sealed record SetRow(SetProgress Progress) : IDrawable
{
    public CardSet Set => Progress.Set;
    public string Date => Set.Released?.ToString("d MMMM yyyy",CultureInfo.GetCultureInfo("fr-CA")) ?? "—";
    public string Percent => Progress.Missing == 0 ? "100 %" :
        Progress.Owned > 0 && Progress.Fraction < .01 ? "<1 %" : $"{(int)(100*Progress.Fraction)} %";
    public string Counts => $"{Progress.Owned} / {Set.Total}";
    public string Amount => Progress.Value.Known > 0 ? MainPage.Money(Progress.Value.Cad) +
        (Progress.Value.Known < Progress.Value.Total ? " *" : "") : "";
    public void Draw(ICanvas canvas, RectF rect)
    {
        float r = Math.Min(rect.Width,rect.Height)/2 - 3;
        if (r <= 0) return;
        canvas.StrokeSize = 4;
        canvas.StrokeColor = Color.FromArgb("#383746");
        canvas.DrawCircle(rect.Center.X,rect.Center.Y,r);
        if (Progress.Owned == 0) return;
        canvas.StrokeColor = Color.FromArgb(Progress.Missing == 0 ? "#62E7BD" : "#FFAC59");
        if (Progress.Missing == 0) canvas.DrawCircle(rect.Center.X,rect.Center.Y,r);
        else canvas.DrawArc(rect.Center.X-r,rect.Center.Y-r,2*r,2*r,90,
            90-Math.Max(3,360f*(float)Progress.Fraction),true,false);
    }
}

public partial class MainPage
{
    IReadOnlyList<SetProgress> sets = [];
    IReadOnlyList<Printing> setCards = [];
    Dictionary<Guid,int> owned = [];
    string? openCode;
    int setRequest;

    async void ShowSets(object? sender, EventArgs args)
    {
        if (edition == null) { OpenCatalog(sender,args); return; }
        SetsPanel.IsVisible = true;
        SetFilter.ItemsSource ??= new[] { T("AllSets"),T("StartedSets"),T("PartialSets"),T("FullSets") };
        SetFilter.SelectedIndex = 0;
        PrintFilter.ItemsSource ??= new[] { T("AllPrints"),T("MissingPrints"),T("HavePrints") };
        SetOrder.ItemsSource ??= new[] { T("ByDate"),T("SetAlpha"),T("ByCompletion"),T("ByAmount") };
        SetOrder.SelectedIndex = 0;
        ConfigureSetFilters(false);
        await LoadSets();
    }

    void ConfigureSetFilters(bool detail)
    {
        switchingSet = true;
        try
        {
            PrintFilter.IsVisible = detail;
            PrintFilter.SelectedIndex = 0;
            SetFilter.IsVisible = SetOrder.IsVisible = !detail;
            SetQuery.Placeholder = T(detail ? "FindInSet" : "FindSet");
            SetQuery.Text = detail ? "" : previousSetSearch ?? "";
        }
        finally { switchingSet = false; }
    }

    async Task LoadSets()
    {
        var id = ++setRequest;
        SetNote.Text = T("ReadingSets");
        try
        {
            var data = await Task.Run(catalog.Sets);
            if (id != setRequest) return;
            sets = SetProgress.Measure(data,view.Copies);
            owned = view.Copies.Where(c => c.Market != null).GroupBy(c => c.Market!.Card.Id)
                .ToDictionary(g => g.Key,g => g.Count());
            if (openCode != null && sets.Any(p => p.Set.Code == openCode)) await LoadSet(openCode);
            else { if (openCode != null) ConfigureSetFilters(false); openCode = null; RenderSets(); }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); SetNote.Text = T("CatalogUnavailable"); }
    }

    async Task LoadSet(string code)
    {
        var id = ++setRequest;
        SetNote.Text = T("ReadingSets");
        try
        {
            var cards = await Task.Run(() => catalog.InSet(code));
            if (id != setRequest) return;
            setCards = cards;
            if (openCode == null)
            {
                previousSetSearch = SetQuery.Text;
                openCode = code;
                ConfigureSetFilters(true);
            }
            RenderSets();
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); SetNote.Text = T("CatalogUnavailable"); }
    }

    string? previousSetSearch;
    bool switchingSet;

    void FilterSets(object? sender, EventArgs args)
    {
        if (!switchingSet && SetsPanel.IsVisible) RenderSets();
    }

    void RenderSets()
    {
        if (edition == null || sets.Count == 0) return;
        var query = SetQuery.Text?.Trim() ?? "";
        bool Found(string text) => text.Contains(query,StringComparison.OrdinalIgnoreCase);
        SetList.IsVisible = openCode == null;
        Checklist.IsVisible = openCode != null;
        if (openCode != null)
        {
            var progress = sets.First(p => p.Set.Code == openCode);
            SetHeading.Text = progress.Set.Name;
            var items = setCards.Where(p => Found(p.Name) || Found(p.Number) || Found(p.LocalName ?? ""))
                .Where(p => PrintFilter.SelectedIndex switch { 1 => !owned.ContainsKey(p.Id),
                    2 => owned.ContainsKey(p.Id), _ => true })
                .Select(p => new PrintRow(p,edition,owned.GetValueOrDefault(p.Id))).ToList();
            SetNote.Text = T("ChecklistSummary",progress.Owned,progress.Set.Total,progress.Missing,items.Count);
            Checklist.ItemsSource = items;

            return;
        }
        SetHeading.Text = T("Series");
        var filtered = sets.Where(p => Found(p.Set.Name) || Found(p.Set.Code))
            .Where(p => SetFilter.SelectedIndex switch { 1 => p.Owned > 0,
                2 => p.Owned > 0 && p.Missing > 0, 3 => p.Missing == 0, _ => true });
        var sorted = SetOrder.SelectedIndex switch {
            1 => filtered.OrderBy(p => p.Set.Name),
            2 => filtered.OrderByDescending(p => p.Fraction),
            3 => filtered.OrderByDescending(p => p.Value.Cad),
            _ => filtered.OrderByDescending(p => p.Set.Released)
        };
        var rows = sorted.ThenBy(p => p.Set.Name).Select(p => new SetRow(p)).ToList();
        SetList.ItemsSource = rows;

        SetNote.Text = T("SetSummary",rows.Count,rows.Sum(p => p.Progress.Owned),
            view.Copies.Count(c => c.Market == null));
    }

    async void PickSet(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not SetRow row) return;
        SetList.SelectedItem = null;
        SetQuery.Unfocus();
        await LoadSet(row.Set.Code);
    }

    void CloseSets(object? sender, EventArgs e)
    {
        setRequest++;
        SetQuery.Unfocus();
        Checklist.ItemsSource = null;
        setCards = [];
        if (openCode != null)
        {
            var code = openCode;
            openCode = null;
            ConfigureSetFilters(false);
            RenderSets();
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(100),() =>
            {
                if (SetList.IsVisible && SetList.ItemsSource is List<SetRow> rows &&
                    rows.FirstOrDefault(r => r.Set.Code == code) is { } row)
                    SetList.ScrollTo(row,position:ScrollToPosition.Center,animate:false);
            });
            return;
        }
        previousSetSearch = null;
        SetsPanel.IsVisible = false;
        SetList.ItemsSource = null;
        sets = [];
    }
}
