using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public partial class MainPage
{
    readonly GameJournal journal = new(Path.Combine(FileSystem.AppDataDirectory,"games.sqlite"));
    MatchTable? game;
    readonly List<(Entry Name, Picker Deck)> seats = [];
    readonly List<Button> counts = [];
    readonly int[] minuteChoices = [0,5,10,15,20,30,45,60,90,120,180];
    readonly int[] secondChoices = [0,15,30,45,60,90,120,180,300];
    readonly string[] palette = ["#64E8D4","#FF9567","#AFA0FF","#FFCE69","#83B9FF","#EF82AF","#ABDF77","#D7AE89"];
    int playerCount = 2;
    Deck[] available = [];

    void ConfigureTable()
    {
        GameFormat.ItemsSource = new[] { "Commander / EDH","Standard","Canadian Highlander","Duel Commander",
            "Modern","Pauper","Pioneer","Legacy","Vintage","Draft","Sealed","Brawl",T("CustomGame") };
        GameFormat.SelectedIndex = 0;
        Seating.ItemsSource = new[] { T("Opposite"), T("Adjacent"), T("CameraLayout") };
        Seating.SelectedIndex = 0;
        ThemePicker.ItemsSource = new[] { T("Citadel"),T("Twilight"),T("Ink") };
        ThemePicker.SelectedIndex = 0;
        foreach (var picker in new[] { GameLimit, TurnLimit, BankLimit })
        {
            bool seconds = picker == TurnLimit;
            picker.ItemsSource = (seconds ? secondChoices : minuteChoices)
                .Select(n => n == 0 ? T("NoLimit") : n + (seconds ? " s" : " min")).ToArray();
            picker.SelectedIndex = 0;
        }
        for (int i = 2; i <= 8; i++)
        {
            int count = i;
            var button = new Button { Text = count.ToString(), FontSize = 18, Padding = 0, MinimumWidthRequest = 0 };
            button.Clicked += (_,_) => { playerCount = count; RefreshSeats(); };
            counts.Add(button);
            PlayerChoices.Add(button,i-2);
        }
        for (int i = 0; i < 8; i++)
        {
            var row = new Grid { ColumnDefinitions = { new(new GridLength(26)),new(GridLength.Star),new(GridLength.Star) },ColumnSpacing=7 };
            var name = new Entry { Placeholder = T("Player",i+1),MaxLength=24,FontSize=15 };
            var deck = new Picker { TextColor = Colors.White,TitleColor=Colors.LightGray,FontSize=14 };
            row.Add(new Label { Text=$"{i+1:00}",FontAttributes=FontAttributes.Bold,TextColor=Color.FromArgb(palette[i]) });
            row.Add(name,1);
            row.Add(deck,2);
            seats.Add((name,deck));
            SeatFields.Add(row);
        }
    }

    void FormatChanged(object? sender,EventArgs e)
    {
        if (StartingLife != null) StartingLife.Text = GameFormat.SelectedIndex switch { 0 => "40",11 => "25",_ => "20" };
    }

    void RefreshSeats()
    {
        var next = view.Decks.OrderBy(d => d.Name).ToArray();
        var labels = new[] { T("NoPlan") }.Concat(next.Select(d => d.Name)).ToList();
        for (int i=0;i<8;i++)
        {
            ((Grid)SeatFields.Children[i]).IsVisible = i < playerCount;
            var picker = seats[i].Deck;
            var previous = available.ElementAtOrDefault(picker.SelectedIndex-1);
            if (picker.ItemsSource == null || !available.SequenceEqual(next)) picker.ItemsSource = labels;
            picker.SelectedIndex = 1+Array.FindIndex(next,d => d.Id == previous?.Id);
        }
        available = next;
        for (int i=0;i<counts.Count;i++)
        {
            bool selected = i+2 == playerCount;
            counts[i].BackgroundColor = Color.FromArgb(selected ? "#FFAB60" : "#292734");
            counts[i].TextColor = selected ? Color.FromArgb("#201820") : Colors.White;
            counts[i].FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None;
        }
        var first = Starter.SelectedIndex;
        Starter.ItemsSource = new[] { T("RollFirst") }.Concat(Enumerable.Range(1,playerCount).Select(n => T("SeatNumber",n))).ToList();
        Starter.SelectedIndex = first >= 0 && first <= playerCount ? first : 0;
    }

    void ToggleOptions(object? sender, EventArgs args) => OptionsPanel.IsVisible = !OptionsPanel.IsVisible;

    async void BeginMatch(object? sender, EventArgs args)
    {
        if (!int.TryParse(StartingLife.Text,out var points) || points is < 1 or > 999)
        {
            await DisplayAlertAsync(T("Starting"),T("InvalidLife"),T("Ok"));
            return;
        }
        if (game != null && !await DisplayAlertAsync(T("LifeTitle"), T("Replace"), T("Confirm"), T("Cancel"))) return;
        var players = seats.Take(playerCount).Select((seat,i) =>
        {
            var deck = available.ElementAtOrDefault(seat.Deck.SelectedIndex-1);
            return new Participant(string.IsNullOrWhiteSpace(seat.Name.Text) ? T("Player",i+1) : seat.Name.Text.Trim(),
                deck?.Name ?? "",deck?.Id);
        }).ToArray();
        var settings = new MatchSettings((string)GameFormat.SelectedItem,Variant.Text?.Trim() ?? "",
            GroupName.Text?.Trim() ?? "",players,points,Seating.SelectedIndex,ThemePicker.SelectedIndex,
            minuteChoices[GameLimit.SelectedIndex],secondChoices[TurnLimit.SelectedIndex],
            minuteChoices[BankLimit.SelectedIndex],BestThree.IsToggled);
        int first = Starter.SelectedIndex <= 0 ? Random.Shared.Next(playerCount) : Starter.SelectedIndex-1;
        var next = new MatchTable(settings,first);
        if (!SaveTable(next)) return;
        game = next;
        ResumeMatch(sender,args);
    }

    void RestoreTable()
    {
        try
        {
            if (journal.Resume() is { } saved) game = new MatchTable(saved);
        }
        catch (Exception ex) { Failure(ex,"GameError"); }
    }

    bool SaveTable(MatchTable? table, Round? result = null)
    {
        try { journal.Save(table?.Snapshot(),result); return true; }
        catch (Exception ex) { Failure(ex,"GameError"); return false; }
    }
}
