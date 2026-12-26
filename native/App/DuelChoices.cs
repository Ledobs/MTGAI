using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;

namespace DeckLab.Client;

public partial class PlayDesk
{
    static string Issue(string key)=>key switch {
        "NoCost"=>"Coût absent · aucun lancement ordinaire.",
        "Unsupported"=>"Résolution suspendue.",
        _=>M(key)};
    void SyncDesk()
    {
        game=duel!.You;selectedAttacker=null;message="";
        CloseOverlay();Drawer.IsVisible=false;
        Render();Pending();
    }
    async void RewindTo(int id)
    {
        var m=duel!;
        if(dialog) return;
        dialog=true;
        try
        {
            if(m.Warning(id) is {} warning && !await Owner.DisplayAlertAsync("Annuler",warning,
                m.Strict?"Continuer en entraînement":"Reprendre","Conserver")) return;
            if(m.Undo(id,true)) SyncDesk();
        }
        finally {dialog=false;}
    }
    void OfferAssist()
    {
        var m=duel!;
        var panel=new VerticalStackLayout{Spacing=14};
        panel.Add(Line("Mode assisté","#FFCB91",24));
        panel.Add(Line(m.Problem));
        panel.Add(Line("Les clauses manquantes restent à traiter à la main. La manche sera marquée assistée. Rejoue la carte si elle est restée en main."));
        panel.Add(DuelButton("Continuer en mode assisté",()=>{m.Assist();SyncDesk();},true));
        panel.Add(DuelButton("Revenir au plateau",CloseOverlay));
        Overlay(panel);
    }
    void Pending()
    {
        var m=duel!;
        var panel=new VerticalStackLayout{Spacing=12};
        void Option(string name,Action act,bool primary=false)=>panel.Add(DuelButton(name,()=>{act();SyncDesk();},primary));
        switch(m.Choice)
        {
            case Decision.Assistance:OfferAssist();return;
            case Decision.Library:
                panel.Add(Line("Sylvan Library · étape de pioche","#FFCB91",24));
                panel.Add(Line("La pioche normale a déjà été traitée. Si tu acceptes, choisis ensuite deux cartes piochées ce tour-ci, ou autant que possible."));
                Option("Piocher 2 cartes",()=>m.LibraryDraw(true),true);
                Option("Passer",()=>m.LibraryDraw(false));break;
            case Decision.SelectCards:LibrarySelect(panel);break;
            case Decision.Commander:
                panel.Add(Line(m.PendingCommander!.Copy.Name+" · retour au commandement ?","#FFCB91",22));
                Option("Remettre en zone de commandement",()=>m.ReturnCommander(true));
                Option("Laisser dans la zone actuelle",()=>m.ReturnCommander(false));break;
            case Decision.Artist:
                panel.Add(Line("Blood Artist · qui perd 1 PV ?","#FFCB91",22));
                Option("IA",()=>m.ArtistTarget(false));Option("Moi",()=>m.ArtistTarget(true));break;
            default:return;
        }
        panel.Add(DuelButton("Annuler "+m.UndoLabel,()=>RewindTo(0)));
        panel.Add(DuelButton("Consulter le plateau · N pour revenir",CloseOverlay));
        Overlay(panel);
    }
    void LibrarySelect(VerticalStackLayout panel)
    {
        var m=duel!;
        var cards=m.Eligible;
        var plans=new List<LibraryPlan>();
        panel.Add(Line("Sylvan Library · choix privé","#FFCB91",24));
        panel.Add(Line($"Choisis {Math.Min(2,cards.Length)} carte(s). Les autres restent en main sans frais. Sélectionne d’abord celle à remettre sur le dessus."));
        var rows=new VerticalStackLayout{Spacing=7};
        panel.Add(rows);
        var summary=Line("","#98E9CC",17);panel.Add(summary);
        var confirm=DuelButton("Confirmer",()=>{if(m.LibraryKeep(plans.ToArray())=="") SyncDesk();},true);
        void Update()
        {
            rows.Clear();
            for(int i=0;i<cards.Length;i++)
            {
                var card=cards[i];var current=plans.Find(p=>p.Card==card.Id);
                var row=new Grid{ColumnDefinitions={new(GridLength.Star),new(184),new(217)},ColumnSpacing=4};
                row.Add(Line($"{i+1} · {card.Copy.Name}"));
                void Pick(bool pay)
                {
                    if(current!=null) plans.Remove(current);
                    if(current?.Pay!=pay && plans.Count<2) plans.Add(new(card.Id,pay));
                    Update();
                }
                var keep=DuelButton("Garder et payer 4 PV",()=>Pick(true),current?.Pay==true);
                var put=DuelButton("Remettre sur la bibliothèque",()=>Pick(false),current?.Pay==false);
                keep.IsEnabled=current?.Pay==true || (plans.Count<2 || current!=null) && 4*(1+plans.Count(p=>p.Pay))<=game.Life;
                put.IsEnabled=plans.Count<2 || current!=null;
                row.Add(keep,1);row.Add(put,2);rows.Add(row);
            }
            int cost=plans.Count(p=>p.Pay)*4;
            string order=string.Join(" puis ",plans.Where(p=>!p.Pay).Select(p=>
                $"{Array.FindIndex(cards,c=>c.Id==p.Card)+1} · {game.Find(p.Card)!.Copy.Name}"));
            summary.Text=$"{cost} PV à payer · {game.Life} → {game.Life-cost} PV"+(order==""?"":"\nPremière pioche · "+order);
            confirm.IsEnabled=plans.Count==Math.Min(cards.Length,2) && cost<=game.Life;
        }
        panel.Add(DuelButton("Inverser l’ordre",()=>{plans.Reverse();Update();}));
        panel.Add(confirm);Update();
    }
    async void TryPlay(PlayCard c,double x,double y)
    {
        var m=duel!;
        if(!m.Priority){ExecuteDuel(()=>m.Cast(c,x,y));return;}
        Guid? target=null;
        if(m.NeedsTarget(c))
        {
            var options=m.Targets(c);
            if(options.Length>0)
            {
                var names=options.Select((t,i)=>$"{i+1} · {t.Name}").ToArray();
                int i=Array.IndexOf(names,await Select("Choisir la cible",names));
                if(i<0) return;
                target=options[i].Id;
            }
        }
        Guid? sacrifice=null;
        if(m.Program(c.Copy.Name)?.Has(Op.Tribute)==true)
        {
            var creatures=game.In(Field).Where(m.Creature).ToArray();
            if(creatures.Length>0)
            {
                var choices=creatures.Select((p,i)=>$"{i+1} · {p.Copy.Name}").ToArray();
                int nFood=Array.IndexOf(choices,await Select("Coût supplémentaire · sacrifier une créature",choices));
                if(nFood<0) return;
                sacrifice=creatures[nFood].Id;
            }
        }
        if(m.FreeCast(game,c))
        {
            const string free="Sans payer le coût de mana";
            var selected=await Select("Commandant en jeu",new[]{free,"Coût imprimé"});
            if(selected==free){ExecuteDuel(()=>m.Cast(c,x,y,target:target,alternative:true));return;}
            if(selected!="Coût imprimé") return;
        }
        if(m.Program(c.Copy.Name)?.Has(Op.Shock)==true)
        {
            var choice=await Select(c.Copy.Name,game.Life>=2?new[]{"Entrer engagé","Payer 2 PV"}:new[]{"Entrer engagé"});
            if(choice is "Entrer engagé" or "Payer 2 PV") ExecuteDuel(()=>m.Cast(c,x,y,shock:choice=="Payer 2 PV"));
            return;
        }
        if(m.IsLand(c) || m.Proposal(c) is not {} proposal || proposal.Sources.Length==0)
        {ExecuteDuel(()=>m.Cast(c,x,y,target:target,sacrifice:sacrifice));return;}
        var body=new VerticalStackLayout{Spacing=8};
        body.Add(Line("Lancer "+c.Copy.Name+" · "+proposal.Cost,"#FFCB91",21));
        body.Add(Line("Ajuste les sources à engager. Pour produire du mana en avance, utilise le clic droit sur une source."));
        var chosen=proposal.Sources.ToHashSet();
        var note=Line("");
        var submit=DuelButton("Confirmer le paiement",()=>{
            CloseOverlay();ExecuteDuel(()=>m.Cast(c,x,y,target:target,sources:chosen.ToArray(),sacrifice:sacrifice));
        },true);
        void CheckPlan()
        {
            var p=m.Proposal(c,chosen.ToArray());
            submit.IsEnabled=p!=null;note.Text=p?.Explanation??"Sélection insuffisante, excessive ou de mauvaise couleur.";
        }
        int n=0;
        foreach(var s in m.Sources)
        {
            var label=$"{++n} · {s.Copy.Name} · {m.Colors(s)}"+(m.Program(s.Copy.Name)?.Has(Op.Petal)==true?" · sacrifier":"");
            var button=DuelButton((chosen.Contains(s.Id)?"✓ ":"")+label,()=>{});
            button.Clicked+=(_,_)=>{if(!chosen.Remove(s.Id))chosen.Add(s.Id);button.Text=(chosen.Contains(s.Id)?"✓ ":"")+label;CheckPlan();};
            body.Add(button);
        }
        body.Add(note);body.Add(submit);body.Add(DuelButton("Annuler",CloseOverlay));CheckPlan();Overlay(body);
    }
    void Feeder(PlayCard c)
    {
        var m=duel!;
        Choose(c.Copy.Name,game.In(Field).Where(m.Creature).Select((v,i)=>new Choice($"{i+1} · {v.Copy.Name}",
            ()=>ExecuteDuel(()=>m.Sacrifice(game,v.Id,ability:c.Id)))).ToList());
    }
    void ShowStack()
    {
        var m=duel!;
        var panel=new VerticalStackLayout{Spacing=10};
        panel.Add(DuelButton("Retour",CloseOverlay));
        panel.Add(Line("Pile · le haut se résout en premier","#FFCB91",22));
        foreach(var item in m.StackItems.Reverse())
        {
            panel.Add(Line((item.Human?"Toi":"IA")+" · "+item.Source.Copy.Name,"#98E9CC"));
            panel.Add(Line(item.Effect.Clause));
        }
        if(m.StackItems.Count==0) panel.Add(Line("Pile vide"));
        panel.Add(DuelButton("Répondre · choisir une carte sur le plateau",CloseOverlay));
        Overlay(panel);
    }
    void PickStops(object? sender,EventArgs e)
    {
        var m=duel!;
        var body=new VerticalStackLayout{Spacing=7};
        body.Add(DuelButton("Retour",()=>{CloseOverlay();Render();}));
        body.Add(Line("Arrêts de priorité · les deux tours","#FFCB91",21));
        body.Add(Line("Les décisions et la pile restent visibles. Aucune priorité ordinaire au dégagement et au nettoyage."));
        void Toggle(string label,Func<bool> enabled,Action change)
        {
            var b=DuelButton("",()=>{});
            void Show()=>b.Text=(enabled()?"✓ ":"")+label;
            b.Clicked+=(_,_)=>{change();Show();};Show();body.Add(b);
        }
        Toggle("Arrêter à chaque priorité",()=>m.StopAll,()=>m.StopAll=!m.StopAll);
        foreach(var step in Enum.GetValues<DuelStep>().Where(s=>s>DuelStep.Untap && s<DuelStep.Cleanup))
            Toggle(stages[(int)step],()=>m.Stops.Contains(step),()=>{if(!m.Stops.Remove(step))m.Stops.Add(step);});
        Overlay(body);
    }
}
