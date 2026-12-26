using DeckLab.Domain;
using System.Diagnostics;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public partial class MainPage
{
    readonly Stopwatch elapsed = new();
    IDispatcherTimer? pulse;
    readonly List<Action<MatchTable>> updateSeats = [];

    void ResumeMatch(object? sender, EventArgs args)
    {
        if (game == null) return;
        Setup.IsVisible = Tabs.IsVisible = false;
        ErrorText.IsVisible = false;
        Match.IsVisible = true;
        SetActionMode(true);
        BuildSeats();
        if (pulse == null)
        {
            pulse = Dispatcher.CreateTimer();
            pulse.Interval = TimeSpan.FromMilliseconds(500);
            pulse.Tick += (_,_) => { CaptureTime(); ShowClock(); };
        }
        elapsed.Restart();
        pulse.Start();
        ShowTotals();
    }

    bool tall, compactBar;
    void ResizeTable(object? sender,EventArgs e)
    {
        if (Match?.IsVisible != true || game == null || Match.Width <= 0 || Match.Height <= 0) return;
        if (tall == (Match.Width < Match.Height) && compactBar == (Match.Width < 630)) return;
        BuildSeats();
        ShowTotals();
    }

    void BuildSeats()
    {
        if (game == null) return;
        tall = Match.Width < Match.Height;
        compactBar = Match.Width < 630;
        TableBar.RowDefinitions = compactBar ? new RowDefinitionCollection(new(GridLength.Auto),new(GridLength.Auto))
            : new RowDefinitionCollection(new RowDefinition(GridLength.Auto));
        TableBar.ColumnDefinitions = compactBar ? new ColumnDefinitionCollection(new(GridLength.Star),new(GridLength.Star),new(GridLength.Star))
            : new ColumnDefinitionCollection(new(GridLength.Auto),new(GridLength.Star),new(GridLength.Auto),
                new(GridLength.Auto),new(GridLength.Auto),new(GridLength.Auto));
        StopMatch.IsVisible = !compactBar && !OperatingSystem.IsAndroid();
        foreach (var button in new[] { MenuAction,Undo,PassTurn }) Grid.SetRow(button,compactBar ? 1 : 0);
        Grid.SetColumn(Turn,compactBar ? 0 : 1);
        Grid.SetColumn(ClockButton,compactBar ? 1 : 2);
        Grid.SetColumnSpan(ClockButton,compactBar ? 2 : 1);
        Grid.SetColumn(Undo,compactBar ? 1 : 3);
        Grid.SetColumn(PassTurn,compactBar ? 2 : 4);
        var settings = game.Settings;
        int count = settings.Players.Length;
        bool single = !tall && count == 2 && settings.Layout != 0;
        int near = single ? count : (count+1)/2;
        Match.RowDefinitions[0].Height = single ? new GridLength(0) : GridLength.Star;
        FarSeats.IsVisible = !single;
        updateSeats.Clear();
        foreach (var grid in new[] { FarSeats, NearSeats })
        {
            grid.Clear();
            grid.ColumnDefinitions.Clear();
            int n = grid == NearSeats ? near : count-near;
            int columns = tall ? Math.Min(2,n) : n;
            grid.RowDefinitions.Clear();
            grid.RowSpacing = 5;
            for (int i=0;i<columns;i++) grid.ColumnDefinitions.Add(new(GridLength.Star));
            for (int i=0;i<n;i+=columns) grid.RowDefinitions.Add(new(GridLength.Star));
        }
        for (int i=0;i<count;i++)
        {
            bool far = i >= near;
            var panel = MakeSeat(i,settings);
            if (far && settings.Layout != 2 || single && settings.Layout == 1 && i == 1) panel.Rotation = 180;
            var grid = far ? FarSeats : NearSeats;
            int pos = far ? count-i-1 : i;
            int cols = grid.ColumnDefinitions.Count;
            grid.Add(panel,pos%cols,pos/cols);
            if (tall && pos == 2 && (far ? count-near : near) == 3) Grid.SetColumnSpan(panel,2);
        }
    }

    static string Clock(long milliseconds)
    {
        var span = TimeSpan.FromMilliseconds(Math.Max(0,milliseconds));
        return $"{(int)span.TotalMinutes:00}:{span.Seconds:00}";
    }

    void CaptureTime()
    {
        if (!elapsed.IsRunning) return;
        game?.Tick(elapsed.ElapsedMilliseconds);
        elapsed.Restart();
    }

    void ShowClock()
    {
        if (game == null) return;
        var s = game.Settings;
        var clocks = new List<string>();
        long time = s.GlobalMinutes == 0 ? game.Elapsed : s.GlobalMinutes*60000L-game.Elapsed;
        bool over = s.GlobalMinutes > 0 && time <= 0;
        clocks.Add(Clock(time));
        if (s.TurnSeconds > 0)
        {
            long turn = s.TurnSeconds*1000L-game.Elapsed+game.TurnStart;
            clocks.Add(T("TurnClock",Clock(turn)));
            over |= turn <= 0;
        }
        if (s.BankMinutes > 0)
        {
            long bank = s.BankMinutes*60000L-game.TimeFor(game.Active);
            clocks.Add(T("SeatClock",Clock(bank)));
            over |= bank <= 0;
        }
        ClockButton.FontSize = clocks.Count > 1 ? 12 : 15;
        ClockButton.Text = (elapsed.IsRunning ? "Ⅱ  " : "▶  ") + string.Join("  ·  ",clocks);
        ClockButton.TextColor = Color.FromArgb(over ? "#FF766E" : "#FFC581");
    }

    void PauseTable()
    {
        CaptureTime();
        elapsed.Stop();
        pulse?.Stop();
        if (game != null) SaveTable(game);
        ShowClock();
    }

    void ToggleClock(object? sender, EventArgs e)
    {
        if (elapsed.IsRunning) PauseTable();
        else { elapsed.Restart(); pulse?.Start(); ShowClock(); }
    }

    Border MakeSeat(int seat, MatchSettings settings)
    {
        var player = settings.Players[seat];
        var accent = Color.FromArgb(palette[(seat+settings.Theme*2)%palette.Length]);
        var frame = new Border { Padding=0,StrokeThickness=2,BackgroundColor=Color.FromArgb("#100F19") };
        var field = new Grid { IsClippedToBounds=true };
        frame.Content = field;
        if (settings.Theme != 2)
            field.Add(new Image { Source="citadel.png",Aspect=Aspect.AspectFill,Opacity=.73,
                ScaleX=seat%2 == 0 ? 1 : -1, InputTransparent=true });
        field.Add(new BoxView { InputTransparent=true, Background = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb("#DE0D101C"),0), new(accent.WithAlpha(.24f),.50f),
            new(Color.FromArgb("#E50D101C"),1)
        },new Point(0,0),new Point(1,1)) });
        var panel = new Grid {
            RowDefinitions = { new(new GridLength(30)),new(GridLength.Star),new(GridLength.Star) },
            ColumnDefinitions = { new(new GridLength(46)),new(GridLength.Star),new(new GridLength(46)) },
            Padding = new Thickness(4,0,4,2)
        };
        field.Add(panel);
        var points = new Label { TextColor=Colors.White, FontAttributes=FontAttributes.Bold, FontSize=40,
            HorizontalTextAlignment=TextAlignment.Center, VerticalTextAlignment=TextAlignment.Center,
            VerticalOptions=LayoutOptions.Fill, FontAutoScalingEnabled=false, InputTransparent=true,
            MaxLines=1,Shadow=new Shadow { Brush=Brush.Black,Offset=new Point(0,2),Opacity=.85f,Radius=12 } };
        panel.Add(points,1,1);
        Grid.SetRowSpan(points,2);
        var title = new Button { Padding=0, CornerRadius=9,FontSize=14, FontAttributes=FontAttributes.Bold,
            BackgroundColor=Colors.Transparent,TextColor=Colors.White,MinimumWidthRequest=0,
            MinimumHeightRequest=0,LineBreakMode=LineBreakMode.TailTruncation };
        title.Clicked += async (_,_) => await Extras(seat);
        panel.Add(title,0,0);
        Grid.SetColumnSpan(title,3);
        var detail = new Label { TextColor=accent,FontSize=12,FontAttributes=FontAttributes.Bold,
            HorizontalTextAlignment=TextAlignment.Center, MaxLines=1, LineBreakMode=LineBreakMode.TailTruncation,
            VerticalOptions=LayoutOptions.End, Margin=new Thickness(0,0,0,3) };
        panel.Add(detail,1,2);
        var damage = new Button { Padding=0,FontAutoScalingEnabled=false,FontAttributes=FontAttributes.Bold,
            MinimumWidthRequest=0,MinimumHeightRequest=0,HeightRequest=35,CornerRadius=10,
            VerticalOptions=LayoutOptions.End,Margin=new Thickness(2,0,2,1),TextColor=Color.FromArgb("#FFCB80") };
        damage.Clicked += async (_,_) => await CommanderDamage(seat);
        panel.Add(damage,1,2);
        int highest=0, from=0;
        bool partner=false;
        foreach (var delta in new[] { -1,1,-5,5 })
        {
            bool five = Math.Abs(delta)==5;
            var action = new Button {
                Text = delta switch { -1 => "−1", 1 => "+1", -5 => "−5", _ => "+5" },
                Padding=0,MinimumWidthRequest=0,MinimumHeightRequest=0,FontSize=five ? 18 : 22, FontAutoScalingEnabled=false, Margin=2,
                FontAttributes=FontAttributes.Bold, CornerRadius=13, TextColor=five ? accent : Colors.White,
                BackgroundColor=five ? Color.FromArgb("#AC0E101B") : accent.WithAlpha(.25f)
            };
            SemanticProperties.SetDescription(action,player.Name+" "+action.Text);
            action.Clicked += (_,_) => ChangeLife(seat,Marker.Life,delta);
            panel.Add(action,delta < 0 ? 0 : 2,five ? 2 : 1);
        }

        void Fit()
        {
            if (panel.Width <= 0 || panel.Height <= 0) return;
            bool small = panel.Height < 158;
            var side = new GridLength(Math.Clamp(panel.Width*.19,46,158));
            if (panel.ColumnDefinitions[0].Width != side)
                panel.ColumnDefinitions[0].Width = panel.ColumnDefinitions[2].Width = side;
            title.FontSize = small ? 14 : 18;
            detail.IsVisible = !small && !damage.IsVisible;
            var middle = panel.Width - side.Value*2;
            damage.FontSize = middle < 85 ? 10 : 12;
            damage.Text = middle < 75 ? $"CMD\n{highest}/21" : middle < 130 || highest == 0 ? T("DamageShort",highest)
                : T("DamageLong",from+1,partner ? "B" : "A",highest);
            int inset = damage.IsVisible ? 36 : small ? 0 : 24;
            points.Margin = new Thickness(0,0,0,inset);
            points.FontSize = Math.Clamp(Math.Min((panel.Height-32-inset)*.69,
                middle/(.7*Math.Max(2,points.Text?.Length ?? 2))),15,148);
        }
        panel.SizeChanged += (_,_) => Fit();
        updateSeats.Add(table =>
        {
            bool active = table.Active == seat;
            var score = table.Life.Scores[seat];
            frame.Stroke = new SolidColorBrush(accent.WithAlpha(active ? 1f : .38f));
            points.Text = score.Points.ToString();
            SemanticProperties.SetDescription(points,T("LifeHint",player.Name)+" "+points.Text);
            points.TextColor = score.Points <= 0 ? Color.FromArgb("#FFACA5") : Colors.White;
            title.TextColor = active ? accent : Colors.White;
            var badges = new List<string>();
            if (table.Holder(Marker.Monarch) == seat) badges.Add("♛");
            if (table.Holder(Marker.Initiative) == seat) badges.Add("◆");
            if (table.Value(seat,Marker.Poison)>0) badges.Add(T("PoisonBadge",table.Value(seat,Marker.Poison)));
            (highest,from,partner) = table.HighestCommanderDamage(seat);
            damage.IsVisible = highest > 0 || settings.Format.Contains("Commander",StringComparison.OrdinalIgnoreCase);
            damage.BackgroundColor = Color.FromArgb(highest >= 21 ? "#A22F36" : "#EB21191A");
            SemanticProperties.SetDescription(damage,T("DamageAccess",player.Name,highest));
            if (player.Deck.Length > 0) badges.Add(player.Deck);
            title.Text = (active ? "▸  " : "") + player.Name + "  ⋯  " + string.Join("  ",badges);
            detail.Text = $"+{score.Gained}   /   −{score.Lost}";
            Fit();
        });
        return frame;
    }

    void ShowTotals()
    {
        if (game == null) return;
        Turn.Text = (game.Settings.BestOfThree ? T("GameNo",game.Number)+"   ·   " : "") +
            T("Turn", game.Life.Turn)+"   ·   "+game.Settings.Players[game.Active].Name +
            (game.Value(-1,Marker.DayNight) switch { 1 => "   ☀",2 => "   ☾",_ => "" });
        Undo.IsEnabled = game.Plays.Count > 0;
        foreach (var update in updateSeats) update(game);
        ShowClock();
    }

    void ChangeLife(int seat, Marker kind, int delta,int source = -1)
    {
        if (game == null) return;
        CaptureTime();
        game.Change(seat,kind,delta,source);
        SaveTable(game);
        ShowTotals();
    }

    void Advance(object? sender, EventArgs e)
    {
        CaptureTime();
        game?.Next();
        SaveTable(game);
        ShowTotals();
    }

    void UndoLife(object? sender, EventArgs e)
    {
        CaptureTime();
        game?.Undo();
        SaveTable(game);
        ShowTotals();
    }

    void LeaveMatch(object? sender, EventArgs e)
    {
        PauseTable();
        Match.IsVisible = false;
        ShowBrowser();
    }
}
