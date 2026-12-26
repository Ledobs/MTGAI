using System.Globalization;
using DeckLab.Domain;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public partial class MainPage
{
    internal static string Money(decimal dollars) => dollars.ToString("N2", CultureInfo.GetCultureInfo("fr-CA")) + " $ CA";

    async void EditValue(object? sender, EventArgs e)
    {
        if (current is not { } c || writing) return;
        var input = await DisplayPromptAsync(c.Name, T("PricePrompt"), T("Save"), T("Cancel"),
            "0,00", 13, Keyboard.Numeric);
        if (input == null) return;
        if (!decimal.TryParse(input.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var amount) || amount > 1000000000 || decimal.Round(amount, 2) != amount)
        {
            await DisplayAlertAsync(T("ManualValue"), T("BadPrice"), T("Ok"));
            return;
        }
        await Record(new(ActionKind.Appraise, c.Id, CadCents:(long)(amount * 100)));
    }

    sealed class PriceRing(SummaryValue summary) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF rect)
        {
            float radius = 96, x = rect.Center.X - radius, y = rect.Center.Y - radius;
            canvas.StrokeSize = 13;
            canvas.StrokeColor = Color.FromArgb("#383442");
            canvas.DrawCircle(rect.Center.X, rect.Center.Y, radius);
            if (summary.Known == 0) return;
            canvas.StrokeColor = Color.FromArgb("#FFAA59");
            if (summary.Known == summary.Total) canvas.DrawCircle(rect.Center.X, rect.Center.Y, radius);
            else canvas.DrawArc(x,y,192,192,90,90 - 360f * summary.Known / summary.Total,true,false);
        }
    }

    void RenderStats()
    {
        var summary = SummaryValue.From(view.Copies);
        Amount.Text = summary.Known == 0 ? T("NoPrices") : Money(summary.Cad);
        Amount.FontSize = Amount.Text.Length > 15 ? 14 : 19;
        Coverage.Text = T("KnownTotal", summary.Known, summary.Total - summary.Known);
        MarketDates.Text = edition == null ? "" : Provenance(edition);
        Difference.Text = summary.Comparable == 0 ? T("ManualChange") :
            T("CompareManual", Money(summary.ChangeCad), summary.Comparable);
        Statistics.Text = T("StatsNames", view.Copies.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            view.Decks.Count);
        Ring.Drawable = new PriceRing(summary);
        Ring.Invalidate();
        Totals.Clear();
        if (summary.Known == 0) Totals.Add(new Label { Text = T("MissingStats") });
        foreach (var group in view.Copies.GroupBy(c => new StorageLocation(c.Latest.Name, c.Latest.Deck))
                     .OrderBy(g => g.Key.Name))
        {
            var val = SummaryValue.From(group);
            var row = new Button
            {
                Text = Tile.PlaceLabel(group.Key.Name,group.Key.Deck) + "   ·   " + (val.Known == 0 ? T("UnknownPrice") : Money(val.Cad))
                    + "   ·   " + T("Priced",val.Known,val.Total) + "  ›",
                LineBreakMode = LineBreakMode.WordWrap
            };
            row.Clicked += (_,_) =>
            {
                section = Section.Places;
                scope = new Shelf(group.Key.Name, val.Total, Location: group.Key);
                ResetSearch(this, EventArgs.Empty);
                ShowBrowser();
            };
            Totals.Add(row);
        }
    }

    void SetActionMode(bool active)
    {
        Brand.IsVisible = !active;
#if ANDROID
        if (Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is { } activity)
        {
            var orientation = active && Match.IsVisible ? Android.Content.PM.ScreenOrientation.FullSensor :
                active ? Android.Content.PM.ScreenOrientation.SensorLandscape :
                Android.Content.PM.ScreenOrientation.SensorPortrait;
            if (activity.RequestedOrientation != orientation) activity.RequestedOrientation = orientation;
        }
#endif
    }
}
