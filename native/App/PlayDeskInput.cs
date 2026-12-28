using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
#if WINDOWS
using Win=Microsoft.UI.Xaml;
using Keys=global::Windows.System.VirtualKey;
using Mods=global::Windows.System.VirtualKeyModifiers;
using RoutedPointer=Microsoft.UI.Xaml.Input.PointerRoutedEventArgs;
#endif

namespace DeckLab.Client;

public partial class PlayDesk
{
    Hit? held,hover;
    View? preview,highlight;
    Point start;
    bool dragging;
    void ClearPointer()
    {
        if(preview!=null) Canvas.Remove(preview);
        if(highlight!=null) Canvas.Remove(highlight);
        if(held is {} h)
        {
            h.Face.TranslationX=h.Face.TranslationY=0;
            h.Face.Opacity=1;
            h.Face.ZIndex=hits.IndexOf(h)+1;
        }
        preview=highlight=null;
        held=hover=null;
        dragging=false;
    }
    void Hover(Hit? hit)
    {
        if(hover==hit) return;
        ClearPointer();
        hover=hit;
        if(hit?.Card is not {} c || hit.Zone==Library) return;
        highlight=Panel(new Grid(),"#FFD08D","#00FFFFFF");
        var rect=hit.Bounds;
        Place(highlight,new(rect.X-2,rect.Y-2,rect.Width+4,rect.Height+4),2000);
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(240),()=>
        {
            if(hover!=hit || preview!=null || !IsLoaded || reading() || dialog) return;
            double width=Math.Min(375,Math.Min(Surface.Width*.36,(Surface.Height-22)/1.397));
            preview=MakeFace(c with {Counters=0,Frozen=false,Token=false});
            Place(preview,new(rect.Center.X<Surface.Width/2?Surface.Width-width-10:10,9,width,width*1.397),3000);
        });
    }

    void Drop(Hit h,Point p)
    {
        if(h.Card is not {} c) return;
        foreach(var (zone,rect) in drops)
        {
            if(!rect.Contains(p)) continue;
            if(zone==PlayZone.Command && !c.Commander || c.Zone==zone && zone is not (Field or Hand)) return;
            var position=Location(p);
            if(duel!=null)
            {
                if(duel.Step==DuelStep.Result) return;
                if(zone==Field && duel.CastFromZone(game,c))
                {
                    TryPlay(c,position.X,position.Y);return;
                }
                if(duel.Step==DuelStep.Opening && zone==Library && c.Zone==Hand)
                {
                    ExecuteDuel(()=>duel.Bottom(c));return;
                }
                if(c.Zone==zone && zone is Field or Hand)
                {
                    int at=hits.Count(other=>other.Zone==Hand && other.Card!=c && other.Bounds.Center.X<p.X);
                    game.Move(c.Id,zone,position.X,position.Y,handIndex:at);Render();return;
                }
                if(!duel.Assisted || !duel.Priority) return;
                if(c.Zone==Field && zone is Graveyard or Exile)
                {ExecuteDuel(()=>duel.AssistedLeave(c.Id,zone==Exile));return;}
                if(c.Zone!=zone && !(c.Zone==Field && duel.Step is DuelStep.Main or DuelStep.Second)) return;
            }
            int index=hits.Count(other=>other.Zone==Hand && other.Card!=c && other.Bounds.Center.X<p.X);
            Apply(()=>game.Move(c.Id,zone,position.X,position.Y,handIndex:index));
            return;
        }
    }

    void Connect(object? sender,EventArgs e)
    {
#if WINDOWS
        Disconnect(sender,e);
        if(Input.Handler?.PlatformView is not Win.FrameworkElement element) return;
        surface=element;
        element.PointerPressed+=Press;
        element.PointerReleased+=Release;
        element.PointerMoved+=Motion;
        element.PointerExited+=Exit;
        element.PointerCaptureLost+=Lost;
        root=element.XamlRoot.Content;
        foreach(var key in new[]{Keys.B,Keys.H,Keys.T,Keys.X,Keys.G,Keys.E,Keys.C,Keys.L,Keys.F,Keys.V,
            Keys.D,Keys.S,Keys.U,Keys.N,Keys.Add,Keys.Subtract,(Keys)187,(Keys)189})
            Bind(key,Mods.None);
        Bind(Keys.L,Mods.Shift);
        Bind(Keys.Z,Mods.Control);
        Bind(Keys.Y,Mods.Control);
#endif
    }
    void Disconnect(object? sender,EventArgs e)
    {
#if WINDOWS
        if(surface==null) return;
        surface.PointerPressed-=Press;
        surface.PointerReleased-=Release;
        surface.PointerMoved-=Motion;
        surface.PointerExited-=Exit;
        surface.PointerCaptureLost-=Lost;
        foreach(var a in bindings) root?.KeyboardAccelerators.Remove(a);
        bindings.Clear();
        surface=root=null;
        ClearPointer();
#endif
    }

#if WINDOWS
    Win.UIElement? surface,root;
    readonly List<Win.Input.KeyboardAccelerator> bindings=[];
    bool popup;
    long nextAdvance;
    void Bind(Keys key,Mods modifiers)
    {
        var a=new Win.Input.KeyboardAccelerator{Key=key,Modifiers=modifiers};
        a.Invoked+=(_,e)=>
        {
            if(!IsLoaded || !IsVisible || held!=null || popup || dialog || Drawer.IsVisible || Lobby.IsVisible || reading()) return;
            if(duel!=null)
            {
                if(key==Keys.Z || key==Keys.Y) { e.Handled=true;if(key==Keys.Z) Undo(this,EventArgs.Empty);else Redo(this,EventArgs.Empty);return; }
                if(key==Keys.N && duel.Step!=DuelStep.Result)
                {
                    e.Handled=true;
                    // A held key can emit another accelerator before the board redraws.
                    long now=Environment.TickCount64;
                    bool repeat=now<nextAdvance;
                    nextAdvance=now+220;
                    if(!repeat) AdvanceMatch();
                    return;
                }
                if(key==Keys.V && hover is {Card:{} card,Zone:not Library})
                {e.Handled=true;ClearPointer();read(card.Copy,Words.T("Return"),()=>{});return;}
                if(key!=Keys.B || hover?.Rival==true) return;
            }
            Action? act=key switch {
                Keys.Z=>game.Undo, Keys.Y=>game.Redo, Keys.D=>()=>game.Draw(),
                Keys.U=>game.UntapAll, Keys.S=>game.Shuffle, Keys.N=>game.NextTurn, _=>null };
            if(act!=null) { e.Handled=true; Apply(act); return; }
            if(hover?.Card is not {} c || hover.Zone==Library) return;
            var shortcut=key switch {
                Keys.Add or (Keys)187=>"+", Keys.Subtract or (Keys)189=>"−",
                Keys.L when modifiers==Mods.Shift=>"Shift+L", _=>key.ToString() };
            if(Options(c).Find(x=>x.Key==shortcut) is {} choice)
            {
                e.Handled=true;
                choice.Run();
                if(c.Zone==Field && game.Find(c.Id)?.Zone==Field && !reading())
                    Hover(hits.FirstOrDefault(h=>h.Card?.Id==c.Id));
            }
        };
        bindings.Add(a);
        root!.KeyboardAccelerators.Add(a);
    }
    void Context(Hit? h,Point p)
    {
        if(surface==null) return;
        List<Choice> options=h switch {
            {Rival:true,Card:{} rival}=>RivalChoices(rival),
            {Zone:Library}=>LibraryOptions(),
            {Card:{} card}=>Options(card),
            {Zone:var zone}=>[new(M("Inspect"),()=>Browse(zone))],
            null when duel!=null=>[new(M("Tools"),DuelMenu)],
            _=>[new(M("Token"),()=>Tokens(this,EventArgs.Empty)),new(M("UntapAll"),()=>Apply(game.UntapAll),"U"),
                new(M("Tools"),()=>More(this,EventArgs.Empty))] };
        var menu=new Win.Controls.MenuFlyout();
        foreach(var option in options)
        {
            var item=new Win.Controls.MenuFlyoutItem{Text=option.Text,KeyboardAcceleratorTextOverride=option.Key};
            item.Click+=(_,_)=>option.Run();
            menu.Items.Add(item);
        }
        menu.Closed+=(_,_)=>popup=false;
        popup=true;
        menu.ShowAt(surface,new Win.Controls.Primitives.FlyoutShowOptions{
            Position=new global::Windows.Foundation.Point(p.X,p.Y) });
    }

    void Press(object sender,RoutedPointer e)
    {
        var current=e.GetCurrentPoint(surface);
        Point p=new(current.Position.X,current.Position.Y);
        ClearPointer();
        var h=At(p);
        if(current.Properties.IsRightButtonPressed)
        {
            e.Handled=true;
            Context(h,p);
        }
        else if(h!=null && current.Properties.IsLeftButtonPressed)
        {
            start=p;
            held=h;
            surface!.CapturePointer(e.Pointer);
            e.Handled=true;
        }
    }
    void Motion(object sender,RoutedPointer e)
    {
        var pos=e.GetCurrentPoint(surface).Position;
        Point p=new(pos.X,pos.Y);
        if(held==null) { if(!popup) Hover(At(p)); return; }
        double dx=p.X-start.X,dy=p.Y-start.Y;
        if(held.Card==null || held.Rival || !dragging && dx*dx+dy*dy<25) return;
        dragging=true;
        held.Face.ZIndex=3000;
        held.Face.Opacity=.84;
        held.Face.TranslationX=dx;
        held.Face.TranslationY=dy;
    }
    void Release(object sender,RoutedPointer e)
    {
        if(held is not {} h) return;
        var pos=e.GetCurrentPoint(surface).Position;
        Point p=new(pos.X,pos.Y);
        bool moved=dragging;
        ClearPointer();
        surface!.ReleasePointerCapture(e.Pointer);
        e.Handled=true;
        if(moved) Drop(h,p);
        else if(h.Bounds.Contains(p))
        {
            if(h.Rival && h.Card!=null) InspectOpponent(h.Card);
            else if(h.Card==null || h.Zone is Graveyard or Exile || duel!=null && h.Zone==Library) Browse(h.Zone);
            else if(h.Zone==Library) Apply(()=>game.Draw());
            else Primary(h.Card);
        }
    }
    void Exit(object sender,RoutedPointer e) { if(held==null) ClearPointer(); }
    void Lost(object sender,RoutedPointer e)=>ClearPointer();
#endif
}
