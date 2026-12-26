using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public partial class PlayDesk
{
    sealed record Choice(string Text,Action Run,string Key="");
    PlayZone browsing;
    bool dialog;
    Page Owner=>Window!.Page!;
    void Apply(Action command)
    {
        if(duel?.Step==DuelStep.Result) return;
        if(duel!=null) { if(!duel.Assisted) {message="Correction réservée au mode assisté.";Render();return;} duel.Correct(command); }
        else command();
        message="";
        Drawer.IsVisible=false;
        Render();
        if(duel is {Choice:not Decision.None}) Pending();
    }
    async Task<string?> Select(string title,IEnumerable<string> items)
    {
        dialog=true;
        try { return await Owner.DisplayActionSheetAsync(title,T("Cancel"),null,items.ToArray()); }
        finally {dialog=false;}
    }
    async void Choose(string title,List<Choice> items)
    {
        var choice=await Select(title,items.Select(x=>x.Text));
        items.Find(x=>x.Text==choice)?.Run();
    }

    void Play(PlayCard card,bool tapped=false)
    {
        var p=Free(card.Copy.Market?.Card.TypeLine?.Contains("Land")==true);
        if(duel!=null) {TryPlay(card,p.X,p.Y);return;}
        Apply(()=>game.Move(card.Id,Field,p.X,p.Y,tapped:tapped));
    }
    void Primary(PlayCard card)
    {
        if(duel!=null && card.Zone==Field)
        {
            if(duel.Declaring && duel.Step==DuelStep.Attack)
            {
                if(!duel.Attackers.Contains(card.Id) && duel.Ready(card) && duel.DefendingWalkers.Length>0)
                    Choose("Attaquer avec "+card.Copy.Name,[new("IA",()=>ExecuteDuel(()=>duel.ToggleAttack(card))),
                        ..duel.DefendingWalkers.Select((w,i)=>new Choice($"{i+1} · {w.Copy.Name} · Loyalty {w.Loyalty}",
                            ()=>ExecuteDuel(()=>duel.ToggleAttack(card,w.Id))))]);
                else ExecuteDuel(()=>duel.ToggleAttack(card));
            }
            else if(duel.Declaring && duel.Step==DuelStep.Block)
                ExecuteDuel(()=>selectedAttacker is Guid id?duel.Block(id,card):"PickEnemy");
            else Choose(card.Copy.Name,Options(card));
            return;
        }
        if(card.Zone==Field) Apply(()=>game.Change(card.Id,tap:true));
        else if(card.Zone is Hand or PlayZone.Command) Play(card);
        else Apply(()=>game.Move(card.Id,Hand));
    }
    void Token(string name,Copy? source=null)
    {
        var p=Free();
        Apply(()=>game.CreateToken(name,p.X,p.Y,source));
    }
    List<Choice> Options(PlayCard c)
    {
        var choices=new List<Choice>();
        void Add(string name,Action action,string key="")=>choices.Add(new(M(name),action,key));
        void Move(string name,PlayZone zone,string key="") { if(zone==c.Zone) return;
            if(duel!=null && c.Zone==Field && zone is Graveyard or Exile)
                Add(name,()=>ExecuteDuel(()=>duel.AssistedLeave(c.Id,zone==Exile)),key);
            else Add(name,()=>Apply(()=>game.Move(c.Id,zone)),key); }
        string primary=c.Zone==Field ? (c.Tapped?"Untap":"Tap") : c.Zone is Hand or PlayZone.Command ? "Play":"ToHand";
        if(duel!=null)
        {
            Add("Read",()=>{ClearPointer();read(c.Copy,T("Return"),()=>{});},"V");
            if(duel.Step==DuelStep.Opening && duel.Owed>0 && c.Zone==Hand)
                Add("Bottom",()=>ExecuteDuel(()=>duel.Bottom(c)),"Shift+L");
            int before=duel.Before(c.Id);
            if(before>0) choices.Add(new("Reprendre avant cette décision",()=>RewindTo(before)));
            if(duel.Choice==Decision.Discard && c.Zone==Hand) {choices.Add(new("Défausser",()=>ExecuteDuel(()=>duel.Discard(c.Id))));return choices;}
            if(c.Zone==Field && duel.GrantDetail(c) is {Length:>0} info)
                choices.Add(new(info,()=>ShowZones(null,EventArgs.Empty)));
            if(c.Zone is Graveyard or Exile && duel.ZoneEffect(game,c) is {Length:>0} detail)
            {
                choices.Add(new(detail,()=>{Drawer.IsVisible=false;ShowZones(null,EventArgs.Empty);}));
                if(duel.Priority && duel.CastFromZone(game,c))
                    choices.Add(new("Cast · "+duel.Rules(c)?.Cost,()=>{Drawer.IsVisible=false;Play(c);},"B"));
                if(duel.Priority && c.Zone==Graveyard && duel.Program(c.Copy.Name)?.Has(Op.BackTapped)==true)
                    choices.Add(new("Activer depuis le Graveyard",()=>ExecuteDuel(()=>duel.ReturnTapped(c.Id))));
            }
            if(!duel.Priority) return choices;
            if(c.Zone is Hand or PlayZone.Command)
            {
                Add("Play",()=>Play(c),"B");
                foreach(var (_,ability) in duel.Activations(game).Where(a=>a.Source.Id==c.Id))
                    choices.Add(new(ability.Plan!.Description,()=>ChooseActivation(c,ability)));
                if(duel.Assisted && c.Zone==Hand) Move("Graveyard",Graveyard,"G");
                return choices;
            }
            if(c.Zone==Reserve || c.Zone!=Field && !duel.Assisted) return choices;
            if(c.Zone!=Field)
            {
                if(c.Zone==Library && duel.CanCorrectLibrary)
                    choices.Add(new("Placer sur le dessus de la Library · sans piocher",()=>ExecuteDuel(()=>duel.CorrectLibraryTop(c.Id))));
                Move("ToHand",Hand,"H");
                if(c.Commander) Move("Command",PlayZone.Command,"C");
                return choices;
            }
            if(c.Prepared && duel.Rules(c)?.Prepare is {} face)
                choices.Add(new("Prepared · Cast "+face.Name+" · "+face.Cost,()=>PreparedSpell(c)));
            foreach(var loyalty in duel.LoyaltyOptions(c))
                choices.Add(new(loyalty.Clause,()=>LoyaltyMenu(c,loyalty)));
            var script=c.Silenced?null:duel.Program(c.Copy.Name);
            if(script?.Has(Op.Crypt)==true)
                choices.Add(new("Tap · Sacrifice → Exile Graveyard",()=>Choose("Target player",[
                    new("IA",()=>ExecuteDuel(()=>duel.ExileGraveyard(c.Id,false))),
                    new("Moi",()=>ExecuteDuel(()=>duel.ExileGraveyard(c.Id,true)))])));
            if(script?.Has(Op.BlackDraw)==true) choices.Add(new("Tap · Sacrifice another black creature → Draw 1",()=>Feeder(c)));
            if(script?.Has(Op.Steep)==true) choices.Add(new("{1} · Sacrifice another creature → +X/+0",()=>Feeder(c)));
            if(script?.Has(Op.Market)==true) choices.Add(new("Tap · Sacrifice a creature → Gain 1 life",()=>Feeder(c)));
            foreach(var (_,ability) in duel.Activations(game).Where(x=>x.Source.Id==c.Id))
                choices.Add(new(ability.Plan!.Description,()=>ChooseActivation(c,ability)));
            if(script?.Has(Op.UntapLands)==true) choices.Add(new("Pay 10 life · Untap all lands",()=>ExecuteDuel(()=>duel.UntapLands(c.Id))));
            if(script?.Has(Op.Grow)==true) Add("Activate",()=>ActivateDina(c));
            if(script?.Has(Op.Feeder)==true)
                choices.Add(new("Sacrifier une créature",()=>Feeder(c)));
            foreach(var route in duel.ManaOptions(c))
                choices.Add(new(route.Label,()=>ExecuteDuel(()=>duel.Produce(route))));
            foreach(char color in duel.Colors(c).Distinct())
                choices.Add(new("Produire "+duel.ManaLabel(c,color),()=>ExecuteDuel(()=>duel.TapMana(c,color))));
            if(!duel.Assisted) return choices;
            if(duel.Creature(c)) choices.Add(new("Sacrifice · effet manuel",()=>ExecuteDuel(()=>duel.AssistedLeave(c.Id,sacrifice:true))));
        }
        else Add("Read",()=>{ClearPointer();read(c.Copy,M(primary),()=>Primary(c));},"V");
        if(c.Zone==Field)
        {
            Add(primary,()=>Apply(()=>game.Change(c.Id,tap:true)),"T");
            Add("Increase",()=>Apply(()=>game.Change(c.Id,counters:1)),"+");
            if(c.Counters>0) Add("Decrease",()=>Apply(()=>game.Change(c.Id,counters:-1)),"−");
            if(c.Copy.Market?.Card.Back!=null) Add("Flip",()=>Apply(()=>game.Change(c.Id,flip:true)),"F");
            Add(c.Frozen?"Thaw":"Freeze",()=>Apply(()=>game.Change(c.Id,freeze:true)));
            Add("Copy",()=>Token(c.Copy.Name,c.Copy),"X");
        }
        else
        {
            Add("Play",()=>Play(c),"B");
            Add("Tapped",()=>Play(c,true));
        }
        if(c.Token)
        {
            Move("Remove",Graveyard,"G");
            if(duel!=null) Move("Exile",Exile,"E");
            return choices;
        }
        Move("ToHand",Hand,"H");
        Move("Graveyard",Graveyard,"G");
        Move("Exile",Exile,"E");
        if(c.Commander) Move("Command",PlayZone.Command,"C");
        Add("Top",()=>Apply(()=>game.Move(c.Id,Library)),"L");
        Add("Bottom",()=>Apply(()=>game.Move(c.Id,Library,bottom:true)),"Shift+L");
        if(c.Zone is Library or Graveyard or Exile or PlayZone.Command)
            Add("Inspect",()=>Browse(c.Zone));
        return choices;
    }

    List<Choice> LibraryOptions()
    {
        if(duel!=null) return [new(M("Inspect"),()=>Browse(Library))];
        var items=new List<Choice>{new(M("Inspect"),()=>Browse(Library)),new(M("Shuffle"),()=>Apply(game.Shuffle),"S")};
        if(game.In(Library).FirstOrDefault() is {} c)
        {
            items.Insert(0,new(M("Draw"),()=>Apply(()=>game.Draw()),"D"));
            items.Add(new(M("Look"),()=>read(c.Copy,M("Draw"),()=>Apply(()=>game.Draw()))));
            items.Add(new(M("Mill"),()=>Apply(()=>game.Move(c.Id,Graveyard))));
            items.Add(new(M("Bottom"),()=>Apply(()=>game.Move(c.Id,Library,bottom:true))));
            items.Add(new(M("Exile"),()=>Apply(()=>game.Move(c.Id,Exile))));
        }
        return items;
    }
    void Browse(PlayZone zone)
    {
        ClearPointer();
        if(zone==Exile && duel!=null && game.In(Field).Any(c=>c.Prepared))
        {
            ShowZones(null,EventArgs.Empty);return;
        }
        if(zone==Library && duel is {} match)
        {
            if(match.Choice!=Decision.None) {Drawer.IsVisible=false;Pending();return;}
            if(match.SearchOnStack)
            {
                var body=new VerticalStackLayout{Spacing=10};
                body.Add(Line("Search Library · en attente de résolution","#FFCB91",21));
                body.Add(Line("Sommet du Stack · "+match.StackItems[^1].Source.Copy.Name+
                    ". Après deux passes, seul le sommet se résout. La recherche s’ouvre à la résolution du tutor."));
                body.Add(DuelButton("N · Pass Priority",()=>{CloseOverlay();AdvanceMatch();},true));
                body.Add(DuelButton("Retour au plateau",CloseOverlay));
                Overlay(body);return;
            }
        }
        if(duel is {Assisted:false} && zone==Library) {message=duel.KnownLibraryTop is {} top?"Top · "+top.Copy.Name+" · reste de la Library masqué.":"Library privée · ordre masqué.";Render();return;}
        browsing=zone;
        Mix.IsVisible=zone==Library && duel==null;
        Drawer.IsVisible=false;
        Filter.Text="";
        Drawer.IsVisible=true;
        Search(this,EventArgs.Empty);
    }
    void Search(object? sender,EventArgs e)
    {
        if(!Drawer.IsVisible) return;
        var cards=game.In(browsing);
        if(browsing!=Library) Array.Reverse(cards);
        PileTitle.Text=$"{M(browsing.ToString())}  ·  {cards.Length}";
        var q=Filter.Text?.Trim()??"";
        results=cards.Select((c,i)=>new DeskRow(c,i+1)).Where(r=>
            $"{r.Card.Copy.Name} {r.Card.Copy.SetCode} {r.Card.Copy.Market?.Card.TypeLine}".Contains(q,StringComparison.OrdinalIgnoreCase)).ToArray();
        page=0;
        RenderPage();
    }
    DeskRow[] results=[];
    int page;
    void Previous(object? sender,EventArgs e) { page--; RenderPage(); }
    void NextPageClick(object? sender,EventArgs e) { page++; RenderPage(); }
    void RenderPage()
    {
        int columns=Math.Clamp((int)(Surface.Width/170),2,10);
        int size=columns*2;
        int last=Math.Max(0,(results.Length-1)/size);
        page=Math.Clamp(page,0,last);
        PrevPage.IsEnabled=page>0;
        NextPage.IsEnabled=page<last;
        PageCount.Text=results.Length==0 ? T("NoResults") : $"{page+1} / {last+1}";
        Cards.Clear();
        Cards.ColumnDefinitions.Clear();
        Cards.RowDefinitions.Clear();
        for(int i=0;i<columns;i++) Cards.ColumnDefinitions.Add(new(GridLength.Star));
        double height=Math.Clamp((Surface.Height-190)/2,175,275);
        for(int i=0;i<2;i++) Cards.RowDefinitions.Add(new(height));
        int index=0;
        foreach(var row in results.Skip(page*size).Take(size))
        {
            var tile=new Grid{RowDefinitions={new(GridLength.Star),new(36)},Padding=4,BackgroundColor=Color.FromArgb("#22212D")};
            tile.Add(new CardPhoto{Url=row.Front});
            var label=TextLine(row.Name,13);
            label.MaxLines=2;
            tile.Add(label,0,1);
            var tap=new TapGestureRecognizer();
            tap.Tapped+=(_,_)=>Choose(row.Card.Copy.Name,Options(row.Card));
            tile.GestureRecognizers.Add(tap);
            Cards.Add(tile,index%columns,index/columns);
            index++;
        }
        _=PageScroll.ScrollToAsync(0,0,false);
    }
    void Dismiss(object? sender,EventArgs e)=>Drawer.IsVisible=false;
    void Undo(object? sender,EventArgs e) { if(duel!=null) RewindTo(0);else Apply(game.Undo); }
    void Redo(object? sender,EventArgs e) { if(duel!=null) {duel.Redo();SyncDesk();}else Apply(game.Redo); }
    void Shuffle(object? sender,EventArgs e)=>Apply(game.Shuffle);
    void Mulligan(object? sender,EventArgs e)=>Apply(game.Mulligan);
    void Turn(object? sender,EventArgs e) { if(duel!=null) AdvanceMatch();else Apply(game.NextTurn); }
    void Draw(object? sender,EventArgs e) { if(duel!=null) Special();else Apply(()=>game.Draw()); }
    void LessLife(object? sender,EventArgs e)=>Apply(()=>game.Adjust(-1));
    void MoreLife(object? sender,EventArgs e)=>Apply(()=>game.Adjust(1));
    void EditLife(object? sender,EventArgs e)=>Choose(Vital.Text,[
        new("−5",()=>Apply(()=>game.Adjust(-5))),new("+5",()=>Apply(()=>game.Adjust(5))),
        new(M("Poison")+" +1",()=>Apply(()=>game.Adjust(poison:1))),new(M("Poison")+" −1",()=>Apply(()=>game.Adjust(poison:-1))),
        new(M("Energy")+" +1",()=>Apply(()=>game.Adjust(energy:1))),new(M("Energy")+" −1",()=>Apply(()=>game.Adjust(energy:-1))) ]);

    async void Tokens(object? sender,EventArgs e)
    {
        string[] names=[M("Pest"),M("Saproling"),M("Treasure"),M("Food"),M("Other")];
        var name=await Select(M("Token"),names);
        if(!names.Contains(name)) return;
        if(name==M("Other"))
        {
            dialog=true;
            try { name=await Owner.DisplayPromptAsync(M("Token"),M("Name"),T("Ok"),T("Cancel"),maxLength:48); }
            finally { dialog=false; }
        }
        if(!string.IsNullOrWhiteSpace(name)) Token(name.Trim());
    }
    async void Confirm(Action then)
    {
        dialog=true;
        try { if(duel==null && !game.CanUndo || await Owner.DisplayAlertAsync(M("Finish"),M("Temporary"),T("Ok"),T("Cancel"))) then(); }
        finally {dialog=false;}
    }
    void Leave(object? sender,EventArgs e)=>Confirm(exit);
    void More(object? sender,EventArgs e)
    {
        if(duel!=null) {DuelMenu();return;}
        List<Choice> items=[];
        if(!Actions.IsVisible)
        {
            items.Add(new(M("AI"),()=>OpenLobby(sender,e)));
            if(game.CanUndo) items.Add(new(M("Undo"),()=>Apply(game.Undo)));
            if(game.CanRedo) items.Add(new(M("Redo"),()=>Apply(game.Redo)));
            if(game.CanMulligan) items.Add(new("Mulligan",()=>Apply(game.Mulligan)));
            items.Add(new(M("Token"),()=>Tokens(sender,e)));
            items.Add(new(M("Shuffle"),()=>Apply(game.Shuffle)));
        }
        items.Add(new(M("Library"),()=>Browse(Library)));
        items.Add(new(M("Reserve")+"  ·  "+game.In(Reserve).Length,()=>Browse(Reserve)));
        items.Add(new(M("UntapAll"),()=>Apply(game.UntapAll)));
        items.Add(new(M("Die"),()=>Info(M("Die"),Random.Shared.Next(1,21).ToString())));
        items.Add(new(M("Bigger"),()=>{zoom=Math.Min(1.55,zoom+.15);Render();}));
        items.Add(new(M("Smaller"),()=>{zoom=Math.Max(.55,zoom-.15);Render();}));
        items.Add(new(M("Help"),()=>Info(M("Help"),M("Keys"))));
        items.Add(new(M("Restart"),()=>Confirm(restart)));
        Choose(M("Tools"),items);
    }
    async void Info(string title,string message)
    {
        dialog=true;
        try { await Owner.DisplayAlertAsync(title,message,T("Ok")); }
        finally { dialog=false; }
    }
}
