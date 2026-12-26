using DeckLab.Domain;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public partial class MainPage
{
    sealed record Reading(string Name,Printing? Print,string Reference,long? Cents,
        Action? Execute=null,string Caption="");
    Reading? reading;
    bool flipped;

    static Reading Describe(Copy c)=>new(c.Name,c.Market?.Card,$"{c.SetCode} {c.Number}".Trim(),c.Value);
    Reading Describe(PlannedCard plan)=>new(plan.Line.Name,plan.Print,
        $"{plan.Line.Code} {plan.Line.Number}".Trim(),edition==null ? null : plan.Print?.Quote(edition,plan.Line.Finish).CadCents);
    static string ReferenceOf(Reading card)=>card.Print is {} p
        ? $"{p.SetName}  ·  {p.Code} {p.Number}" : card.Reference;
    static string PriceOf(Reading card)=>card.Cents is long n ? Money(n/100m) : T("UnknownPrice");

    sealed class PreviewPane
    {
        public Reading? Card;
        public readonly CardPhoto Photo=new();
        public readonly Label Title=Txt("",18,Ice,true), Detail=Txt("",13,Ash);
        public PreviewPane(ContentView host,Action<Reading> open)
        {
            void Show() { if(Card!=null) open(Card); }
            var tap=new TapGestureRecognizer();
            tap.Tapped+=(_,_)=>Show();
            Photo.GestureRecognizers.Add(tap);
            var body=new Grid{RowSpacing=9,RowDefinitions={new(GridLength.Auto),new(GridLength.Star),new(GridLength.Auto)}};
            Title.MaxLines=Detail.MaxLines=2;
            Title.LineBreakMode=Detail.LineBreakMode=LineBreakMode.TailTruncation;
            body.Add(Stack(Title,Detail));
            body.Add(Photo,0,1);
            body.Add(Act(L("Read"),Show,true),0,2);
            host.Margin=new Thickness(14,0,0,0);
            host.Content=Block(body,"#191921");
        }
    }
    readonly Dictionary<ContentView,PreviewPane> previews=[];
    void PreviewIn(ContentView host,Reading? card)
    {
        if(!OperatingSystem.IsWindows()) return;
        if(!previews.TryGetValue(host,out var pane))
        {
            if(card==null) return;
            previews.Add(host,pane=new PreviewPane(host,ReadCard));
        }
        pane.Card=card;
        pane.Photo.Url=card?.Print?.Front;
        pane.Title.Text=card?.Name;
        pane.Detail.Text=card==null ? "" : ReferenceOf(card)+"   ·   "+PriceOf(card);
        ResizeDocks();
    }

    void ResizeDocks()
    {
        foreach(var (host,pane) in previews)
        {
            host.WidthRequest=Math.Clamp(Width*.34,310,440);
            host.IsVisible=Width>=920 && Height>=525 && pane.Card!=null;
        }
    }

    void InspectRow(object? sender,PointerEventArgs e)
    {
        if(!OperatingSystem.IsWindows() || Width<920 || sender is not BindableObject b) return;
        if(b.BindingContext is ListRow row && row.Index<listCards.Length)
            PreviewIn(ListDock,Describe(listCards[row.Index]));
        if(b.BindingContext is Tile {Card:{} copy}) PreviewIn(StockDock,Describe(copy));
    }

    void ReadCurrent(object? sender,EventArgs e)
    {
        if(current!=null) ReadCard(Describe(current));
    }

    void ReadCard(Reading card)
    {
        reading=card;
        flipped=false;
        ReaderTitle.Text=card.Name;
        ReaderSet.Text=ReferenceOf(card);
        ReaderType.Text=card.Print?.TypeLine;
        ReaderText.Text=string.IsNullOrWhiteSpace(card.Print?.Oracle) ? L("NoRules") : card.Print.Oracle;
        ReaderPrice.Text=PriceOf(card);
        ReaderAction.Text=card.Caption;
        ReaderAction.IsVisible=card.Execute!=null;
        ReaderPhoto.Url=card.Print?.Front;
        ReaderFlip.IsVisible=card.Print?.Back!=null;
        ReaderZoom.IsVisible=card.Print?.Front!=null;
        SetZoom(false);
        Reader.IsVisible=true;
        _=ReaderScroll.ScrollToAsync(0,0,false);
    }

    void FlipReader(object? sender,EventArgs e)
    {
        flipped=!flipped;
        ReaderPhoto.Url=flipped ? reading?.Print?.Back : reading?.Print?.Front;
    }

    void SetZoom(bool zoom)
    {
        ReaderInfo.IsVisible=!zoom;
        Grid.SetColumnSpan(ReaderPhoto,zoom ? 2 : 1);
        ReaderZoom.Text=L(zoom ? "Rules" : "Zoom");
    }

    void ZoomReader(object? sender,EventArgs e)=>SetZoom(ReaderInfo.IsVisible);

    void CloseReader(object? sender,EventArgs e)
    {
        Reader.IsVisible=false;
        ReaderPhoto.Url=null;
        reading=null;
    }

    void ReaderExecute(object? sender,EventArgs e)
    {
        var execute=reading?.Execute;
        CloseReader(sender,e);
        execute?.Invoke();
    }
}
