using DeckLab.Domain;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public partial class MainPage
{
    PracticeTable? practice;
    Shelf? playing;
    PlayDesk? desk;

    void StartPractice(Shelf plan)
    {
        if (plan.Deck is not Guid deck) return;
        var table = new PracticeTable(view, deck);
        if (table.Hand.Count == 0)
        {
            _ = DisplayAlertAsync(T("EmptyDeck"), T("NoTest"), T("Ok"));
            return;
        }
        playing = plan;
        practice = table;

        Browser.IsVisible = Tabs.IsVisible = false;
        TablePanel.IsVisible = NavigationButton.IsEnabled = true;
        NavigationButton.Text = T("Return");
        TableName.Text = plan.Name;
        SetActionMode(true);
        if(OperatingSystem.IsWindows())
        {
            PageFrame.MaximumWidthRequest=10000;
            PageFrame.Padding=new Thickness(8);
            desk=new PlayDesk(table,plan.Name,view,deck,sources,()=>ReturnTable(this,EventArgs.Empty),
                ()=>RestartPractice(this,EventArgs.Empty),()=>Reader.IsVisible,(card,caption,action)=>
                ReadCard(Describe(card) with {Caption=caption,Execute=action}));
            DeskHost.Content=desk;
        }
        else RenderPractice();
    }

    void ReturnTable(object? sender, EventArgs e) => EndPractice(NavigationButton, e);

    void RestartPractice(object? sender, EventArgs e)
    {
        if (playing != null) StartPractice(playing);
    }

    void EndPractice(object? sender, EventArgs e)
    {
        practice = null;
        playing = null;
        DeskHost.Content=null;
        desk=null;
        PageFrame.MaximumWidthRequest=1340;
        PageFrame.Padding=new Thickness(14,10);
        Hand.Clear();
        Field.Clear();
        if (sender != NavigationButton)
        {
            section = Section.Practice;
            scope = null;
            ResetSearch(sender, e);
        }
        ShowBrowser();
    }

    void DrawCard(object? sender, EventArgs e)
    {
        if(practice?.Draw()==true) RenderPractice();
    }

    void RenderPractice()
    {
        if (practice is not { } table) return;
        DrawButton.Text = T("Draw", table.Remaining);
        DrawButton.IsEnabled = table.Remaining > 0;
        HandLabel.Text = T("Hand", table.Hand.Count);
        FieldLabel.Text = T("Field", table.Battlefield.Count);
        HandHint.IsVisible = table.Hand.Count == 0;
        DropHint.IsVisible = table.Battlefield.Count == 0;
        RenderZone(Hand, table.Hand);
        RenderZone(Field, table.Battlefield);
    }

    void RenderZone(HorizontalStackLayout zone, IReadOnlyList<Copy> cards)
    {
        zone.Clear();
        for (var i = 0; i < cards.Count; i++)
        {
            var c = cards[i];
            var button = new Button
            {
                Text = $"{c.Name}\n\n{c.SetCode} {c.Number}".Trim(), FontAttributes = FontAttributes.Bold,
                FontSize = Height < 500 ? 12 : 14, WidthRequest = 106,
                HeightRequest = Height < 500 ? 80 : 132, VerticalOptions = LayoutOptions.Center,
                LineBreakMode = LineBreakMode.WordWrap, TextColor = Colors.White, Background = Tile.Sleeve(c.Name),
                BorderWidth = 1, BorderColor = Color.FromArgb(zone == Hand ? "#CAB7FA" : "#EAC782"),
                Rotation = zone == Hand ? Math.Clamp((i - (cards.Count - 1) / 2.0) * 1.3, -4, 4) : 0
            };
            button.Clicked += (_,_) =>
            {
                practice?.Toggle(c);
                RenderPractice();
            };
            if (c.Market?.Card.Front is string front)
            {
                var photo = new CardPhoto { Url = front, WidthRequest = Height < 500 ? 58 : 95,
                    HeightRequest = Height < 500 ? 81 : 133, VerticalOptions = LayoutOptions.Center };
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_,_) => { practice?.Toggle(c); RenderPractice(); };
                photo.GestureRecognizers.Add(tap);
                SemanticProperties.SetDescription(photo,c.Name);
                zone.Add(photo);
            }
            else zone.Add(button);
        }
    }
}
