using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Client.Words;
using static DeckLab.Domain.PlayZone;

namespace DeckLab.Client;

public sealed record DeskRow(PlayCard Card,int Position)
{
    public string? Front=>Card.Copy.Market?.Card.Front;
    public string Name=>$"{Position}  ·  {Card.Copy.Name}";
}

public partial class PlayDesk : ContentView
{
    PracticeTable game;
    readonly Snapshot collection;
    readonly Guid playerId;
    readonly AnalysisSources analysis;
    readonly string deck;
    readonly Action exit,restart;
    readonly Action<Copy,string,Action> read;
    readonly Func<bool> reading;
    static string M(string key,params object[] args)=>T("LabMat"+key,args);
    sealed record Hit(PlayZone Zone,PlayCard? Card,Rect Bounds,View Face,bool Rival=false);
    readonly List<Hit> hits=[];
    readonly Dictionary<PlayZone,Rect> drops=[];
    readonly Dictionary<Guid,(PlayCard State,View Face)> faces=[];
    readonly Image art=new(){Source="citadel.png",Aspect=Aspect.AspectFill,Opacity=.62};
    double fw,fh,zoom=1;
    Rect field;
    Hit? At(Point p)=>hits.LastOrDefault(h=>h.Bounds.Contains(p));

    public PlayDesk(PracticeTable game,string name,Snapshot collection,Guid playerId,AnalysisSources analysis,Action exit,Action restart,Func<bool> reading,
        Action<Copy,string,Action> read)
    {
        this.game=game;
        this.collection=collection;
        this.playerId=playerId;
        this.analysis=analysis;
        deck=name;
        this.exit=exit;
        this.restart=restart;
        this.reading=reading;
        this.read=read;
        InitializeComponent();
    }

    static Label TextLine(string text,double size,string color="#F7EADF")=>new(){
        Text=text,FontSize=size,TextColor=Color.FromArgb(color),FontAttributes=FontAttributes.Bold,
        HorizontalTextAlignment=TextAlignment.Center,VerticalTextAlignment=TextAlignment.Center,
        LineBreakMode=LineBreakMode.TailTruncation,MaxLines=1 };
    static Border Panel(View content,string stroke,string fill)=>new(){
        Content=content,Stroke=Color.FromArgb(stroke),StrokeThickness=1,BackgroundColor=Color.FromArgb(fill),
        StrokeShape=new Microsoft.Maui.Controls.Shapes.RoundRectangle{CornerRadius=9},Padding=0 };

    void Place(View view,Rect rect,int z=0)
    {
        AbsoluteLayout.SetLayoutBounds(view,rect);
        view.ZIndex=z;
        if(view.Parent!=Canvas) Canvas.Add(view);
    }

    static string? Picture(PlayCard c)=>c.Reverse ? c.Copy.Market?.Card.Back : c.Copy.Market?.Card.Front;
    static View MakeFace(PlayCard c)
    {
        var face=new Grid();
        if(c.Kind==TokenKind.Pest)
        {
            var text=new VerticalStackLayout{Spacing=2,Padding=new Thickness(4,2,4,36),VerticalOptions=LayoutOptions.Center};
            text.Add(TextLine("PEST",17,"#E7FBD8"));
            text.Add(TextLine("Black / Green",10,"#B5DFAA"));
            var ability=TextLine("Dies → Gain 1 life",10,"#FFE4AE");
            ability.LineBreakMode=LineBreakMode.WordWrap;ability.MaxLines=2;text.Add(ability);
            face.Add(Panel(text,"#93C89C","#112D28"));
        }
        else if(Picture(c) is {} url) face.Add(new CardPhoto{Url=url,Unavailable=c.Copy.Name});
        else
        {
            var name=TextLine(c.Copy.Name,14);
            name.MaxLines=5;
            name.LineBreakMode=LineBreakMode.WordWrap;
            face.Add(Panel(name,"#AECCB3",c.Token?"#224739":"#312D47"));
        }
        if(c.Counters>0 || c.Token && c.Kind==TokenKind.None || c.Frozen)
        {
            string text=(c.Frozen?"❄  ":"")+(c.Token?"◆  ":"")+(c.Counters>0?c.Counters.ToString():"");
            var badge=TextLine(text.Trim(),17,"#21172F");
            badge.Padding=new Thickness(7,2);
            var mark=Panel(badge,"#FFFFFF","#FFCA82");
            mark.HorizontalOptions=LayoutOptions.End;
            mark.VerticalOptions=LayoutOptions.Center;
            face.Add(mark);
        }
        SemanticProperties.SetDescription(face,c.Copy.Name);
        return face;
    }

    void Put(PlayCard card,Rect r,bool rival=false)
    {
        if(!faces.TryGetValue(card.Id,out var old) || old.State.Counters!=card.Counters ||
            old.State.Reverse!=card.Reverse || old.State.Frozen!=card.Frozen)
            faces[card.Id]=(card,MakeFace(card));
        var v=faces[card.Id].Face;
        v.TranslationX=v.TranslationY=0;
        v.Opacity=1;
        v.Rotation=card.Tapped?90:0;
        Place(v,r,hits.Count+1);
        if(card.Tapped) r=new(r.Center.X-r.Height/2,r.Center.Y-r.Width/2,r.Height,r.Width);
        hits.Add(new(card.Zone,card,r,v,rival));
        if(duel!=null && card.Zone==Field) Decorate(card,r);
    }

    void Resize(object? sender,EventArgs e)=>Render();
    void Render()
    {
        double w=Surface.Width,h=Surface.Height;
        if(w<240 || h<170) return;
        ClearPointer();
        Title.Text=$"{deck}   ·   {M("Turn",game.Turn)}";
        Vital.Text=M("Life",game.Life)+(game.Poison>0?$"   ☠ {game.Poison}":"")+(game.Energy>0?$"   ϟ {game.Energy}":"");
        Actions.IsVisible=w>=1120 && duel==null;
        DrawNow.IsEnabled=game.Remaining>0 || duel!=null;
        DuelBar.IsVisible=duel!=null;
        if(duel!=null) DuelHeader();
        Backstep.IsEnabled=game.CanUndo;
        Forward.IsEnabled=game.CanRedo;
        Mull.IsEnabled=game.CanMulligan;
        Mull.Opacity=Mull.IsEnabled?1:.42;
        Backstep.Opacity=game.CanUndo?1:.42;
        Forward.Opacity=game.CanRedo?1:.42;
        Mull.Text=game.Mulligans==0?"Mulligan":$"Mulligan ({game.Mulligans})";
        if(Drawer.IsVisible) RenderPage();
        foreach(var child in Canvas.Children.OfType<View>().Where(v=>v!=art && !hits.Any(x=>x.Card!=null && x.Zone!=Library && x.Face==v)).ToArray())
            Canvas.Remove(child);
        hits.Clear();
        drops.Clear();
        double cw=Math.Floor(Math.Min(w/12.1,Math.Min(165,h*(duel==null?.205:.177)))),ch=Math.Floor(cw*1.397);
        double edge=h-ch-42;
        Place(art,new(0,0,w,edge));
        double top=0;
        if(duel==null)
        {
            Place(TextLine("Battlefield · "+game.Battlefield.Count,13,"#F9D6A2"),new(0,2,182,24));
            Place(TextLine(M("Gestures"),12,"#E4DFEF"),new(186,2,Math.Max(0,w-190),24));
        }
        else top=DrawRival(w,edge);
        drops[Field]=new(0,top,w,edge-top);
        fw=Math.Max(18,Math.Min(cw*.90*zoom,(edge-top-32)/1.4));
        fh=fw*1.397;
        field=new(fh/2+5,top+28+fh/2,Math.Max(1,w-fh-10),Math.Max(1,edge-top-32-fh));
        if(game.Battlefield.Count==0 && duel==null)
            Place(TextLine(M("Drop"),18),new(0,edge*.50-16,w,36));
        var fieldCards=game.In(Field);
        // In short duel windows two rows can occupy almost the same pixels. Spread
        // colliding permanents in horizontal order, retaining the saved drag coordinates.
        bool crowded=duel!=null && fieldCards.Any(a=>fieldCards.Any(b=>a.Id!=b.Id &&
            Math.Abs(a.X-b.X)*field.Width<.85*((a.Tapped?fh:fw)+(b.Tapped?fh:fw))/2 &&
            Math.Abs(a.Y-b.Y)*field.Height<.85*((a.Tapped?fw:fh)+(b.Tapped?fw:fh))/2));
        if(crowded)
        {
            const double gap=5;
            double units=fieldCards.Sum(c=>c.Tapped?1.397:1);
            double size=Math.Max(18,Math.Min(fw,(w-gap*(fieldCards.Length+1))/units));
            double span=size*units+gap*(fieldCards.Length-1);
            double scale=Math.Min(1,(w-10)/span),left=(w-span*scale)/2;
            foreach(var c in fieldCards.OrderBy(c=>c.X).ThenBy(c=>c.Y))
            {
                double width=(c.Tapped?size*1.397:size)*scale;
                Put(c,new(left+(width-size)/2,field.Center.Y-size*1.397/2,size,size*1.397));
                left+=width+gap*scale;
            }
        }
        else foreach(var c in fieldCards)
            Put(c,new(field.Left+c.X*field.Width-fw/2,field.Top+c.Y*field.Height-fh/2,fw,fh));

        var hand=game.In(Hand);
        double slot=cw+10,handW=w-4*slot-12;
        if(duel!=null) handW-=Math.Max(0,game.In(PlayZone.Command).Length-1)*slot;
        drops[Hand]=new(0,edge,handW+12,h-edge);
        if(duel!=null)
        {
            string cmd=string.Join("   /   ",AllLeaders(game));
            if(duel.Pool(true)!="") cmd="Mana Pool · "+duel.Pool(true)+"     "+cmd;
            Place(TextLine(cmd,13,"#FFCE95"),new(115,edge+3,Math.Max(0,handW-120),30));
        }
        Place(TextLine(duel==null?"Hand · "+hand.Length:$"Ta main · {hand.Length}",14,"#FFD49C"),new(0,edge+3,116,30));
        var step=Math.Min(cw+6,(handW-cw)/Math.Max(1,hand.Length-1));
        for(int i=0;i<hand.Length;i++) Put(hand[i],new(6+i*step,edge+35,cw,ch));
        int n=0;
        foreach(var zone in new[]{Library,Graveyard,Exile,PlayZone.Command})
        {
            var cards=game.In(zone);
            double left=handW+12+n++*slot;
            drops[zone]=new(left,edge,slot,h-edge);
            string caption=cw<88 ? $"{cards.Length}  ·  {M(zone.ToString())}" : $"{M(zone.ToString())}  {cards.Length}";
            int prepared=duel!=null && zone==Exile?game.In(Field).Count(c=>c.Prepared):0;
            if(prepared>0) caption="Exile  "+(prepared+cards.Length);
            var label=TextLine(duel!=null && zone==PlayZone.Command?"Command Zone":caption,cw>=106?13:11,zone==PlayZone.Command?"#FFD49C":"#BAD0E7");
            var rect=new Rect(left,edge,slot,35);
            Place(label,rect);
            hits.Add(new(zone,null,rect,label));
            rect=new(left+5,edge+35,cw,ch);
            if(duel!=null && zone==PlayZone.Command && cards.Length>0)
            {
                for(int i=0;i<cards.Length;i++)
                {
                    var leader=cards[i];
                    var area=new Rect(left+5+i*slot,edge+35,cw,ch);
                    CommandCard(leader,area,false);
                }
            }
            else if(zone==Library && duel?.KnownLibraryTop is {} known)
            {
                Put(known,rect);
                Place(Panel(TextLine("Top · privé",12),"#9AEDD5","#123832"),new(rect.Left,rect.Bottom-20,cw,20),1002);
            }
            else if(cards.Length>0 && zone!=Library) Put(cards[^1],rect);
            else
            {
                bool draw=zone==Library && cards.Length>0;
                var content=new VerticalStackLayout{VerticalOptions=LayoutOptions.Center,Spacing=3};
                if(prepared>0) content.Add(TextLine("Prepared",12,"#FFDE91"));
                content.Add(TextLine(draw?"◇":zone==Graveyard?"†":zone==Exile?"⊘":"♛",cw*.32,draw?"#FFCE8A":"#68677D"));
                if(draw) content.Add(TextLine("REPLENISH",cw*.112,"#FFE1B3"));
                var pile=Panel(content,draw?"#CA9F67":"#414053",draw?"#262540":"#1B1B26");
                Place(pile,rect);
                hits.Add(new(zone,cards.FirstOrDefault(),rect,pile));
            }
        }
        var active=hits.Select(x=>x.Face).ToHashSet();
        foreach(var child in Canvas.Children.OfType<View>().Where(v=>v.ZIndex is >0 and <1000 && !active.Contains(v)).ToArray())
            Canvas.Remove(child);
        foreach(var key in faces.Keys.Where(k=>!active.Contains(faces[k].Face)).ToArray()) faces.Remove(key);
    }

    Point Location(Point p)=>new(Math.Clamp((p.X-field.Left)/field.Width,0,1),Math.Clamp((p.Y-field.Top)/field.Height,0,1));
    Point Free(bool land=false)
    {
        var cards=game.In(Field);
        int cols=Math.Max(1,(int)(field.Width/(fw+10))+1),rows=Math.Max(1,(int)(field.Height/(fh+5))+1);
        for(int i=0;i<cols*rows;i++)
        {
            double x=i%cols/(double)Math.Max(1,cols-1),y=i/cols/(double)Math.Max(1,rows-1);
            if(duel!=null && land) x=1-x;
            if(land) y=1-y;
            if(!cards.Any(c=>Math.Abs(c.X-x)*field.Width<fw && Math.Abs(c.Y-y)*field.Height<fh))
                return new(x,y);
        }
        return new((cards.Length%cols+.3)/cols,land?.90:.10);
    }
}
