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
            case Decision.ProgramTarget:
                var pending=m.AwaitingTarget!;
                panel.Add(Line(pending.Source.Copy.Name+" · Target","#FFCB91",22));
                panel.Add(Line(pending.Effect.Clause));
                foreach(var option in m.ProgramTargets(true,pending.Effect.Plan!))
                    Option(option.Name,()=>m.SelectProgramTarget(option.Id));
                break;
            case Decision.ProgramOption:
                var top=m.StackItems[^1];
                panel.Add(Line(top.Source.Copy.Name+" · May","#FFCB91",22));
                panel.Add(Line(top.Effect.Clause));
                Option("Accepter",()=>m.AcceptProgram(true),true);
                Option("Décliner",()=>m.AcceptProgram(false));
                break;
            case Decision.Proliferate:
                panel.Add(Line("Proliferate · choisis les permanents et joueurs","#FFCB91",22));
                panel.Add(Line("Chaque choix reçoit un counter de chaque type déjà présent. Tu peux ne rien choisir."));
                var picked=new HashSet<Guid>();
                foreach(var p in m.ProliferateOptions())
                {
                    var button=DuelButton(p.Name,()=>{});
                    button.Clicked+=(_,_)=>{if(!picked.Remove(p.Id)) picked.Add(p.Id);button.Text=(picked.Contains(p.Id)?"✓ ":"")+p.Name;};
                    panel.Add(button);
                }
                Option("Confirmer",()=>m.Proliferate(picked.ToArray()),true);break;
            case Decision.GraveTarget:
                panel.Add(Line("Bojuka Bog · Target player","#FFCB91",22));
                panel.Add(Line("Choisis le joueur dont le Graveyard sera exilé à la résolution. Il est possible de répondre au trigger."));
                Option("IA · "+m.Bot.In(Graveyard).Length+" carte(s)",()=>m.ChooseGraveyard(false),true);
                Option("Moi · "+game.In(Graveyard).Length+" carte(s)",()=>m.ChooseGraveyard(true));break;
            case Decision.MayReturn:
                var back=m.StackItems[^1];
                panel.Add(Line(back.Source.Copy.Name+" · Graveyard","#FFCB91",22));
                panel.Add(Line(back.Effect.Clause));
                Option(back.Effect.Code==Op.UpkeepReturn?"Remettre en Hand":"Remettre sur le Battlefield",()=>m.MayReturn(true),true);
                Option("Laisser au Graveyard",()=>m.MayReturn(false));break;
            case Decision.Review:
                panel.Add(Line("Oracle · vérification manuelle","#FFCB91",22));
                panel.Add(Line(m.Problem));
                panel.Add(Line("Ces clauses ne sont pas automatisées. Vérifie leur effet et utilise les corrections du mode assisté après cette pause. Les triggers reconnus restent sur la Stack."));
                Option("Continuer en mode assisté",m.Acknowledge,true);break;
            case Decision.Order:
                panel.Add(Line("Stack · ordre de résolution","#FFCB91",22));
                panel.Add(Line("Choisis tes triggers dans l’ordre de résolution. Le premier sera au sommet de ton groupe. Les triggers du joueur non actif passent au-dessus de ceux du joueur actif."));
                var triggers=m.OrderOptions;
                var order=new List<int>();
                var rows=new VerticalStackLayout{Spacing=5};
                var confirm=DuelButton("Confirmer l’ordre",()=>{CloseOverlay();ExecuteDuel(()=>m.OrderTriggers(order.ToArray()));},true);
                void Rebuild()
                {
                    rows.Clear();
                    foreach(int index in Enumerable.Range(0,triggers.Length))
                    {
                        var item=triggers[index];
                        string prefix=order.Contains(index)?$"{order.IndexOf(index)+1}  ·  ":"";
                        rows.Add(DuelButton(prefix+item.Source.Copy.Name+"  ·  "+TrainingMatch.EffectLabel(item),()=>{
                            if(!order.Remove(index)) order.Add(index);
                            Rebuild();
                        },order.Contains(index)));
                    }
                    confirm.IsEnabled=order.Count==triggers.Length;
                    confirm.Opacity=confirm.IsEnabled?1:.5;
                    confirm.Text=confirm.IsEnabled?"Confirmer l’ordre":$"Choisir les triggers · {order.Count}/{triggers.Length}";
                }
                panel.Add(rows);panel.Add(confirm);Rebuild();break;
            case Decision.RecoverTarget:
                panel.Add(Line("Veinwitch Coven · Target","#FFCB91",22));
                panel.Add(Line("Choisis une creature card dans ton Graveyard. Le paiement de {B} sera facultatif à la résolution."));
                foreach(var c in game.In(Graveyard).Where(m.Creature))
                    Option(c.Copy.Name,()=>m.ChooseRecovery(c.Id));
                break;
            case Decision.RecoverPay:
                var target=game.Find(m.StackItems[^1].Target!.Value)!;
                panel.Add(Line("Veinwitch Coven · "+target.Copy.Name,"#FFCB91",22));
                panel.Add(Line("Payer {B} pour remettre cette carte dans ta Hand ?"));
                if(m.RecoveryPayment() is {} plan)
                {
                    panel.Add(Line(plan.Explanation));
                    Option("Payer {B}",()=>m.Recover(true),true);
                }
                else panel.Add(Line("Aucune source de mana noir disponible."));
                Option("Ne pas payer",()=>m.Recover(false));break;
            case Decision.Assistance:OfferAssist();return;
            case Decision.Library:
                panel.Add(Line("Sylvan Library · Draw Step","#FFCB91",24));
                panel.Add(Line("La pioche normale a déjà été traitée. Si tu acceptes, choisis ensuite deux cartes piochées ce tour-ci, ou autant que possible."));
                Option("Piocher 2 cartes",()=>m.LibraryDraw(true),true);
                Option("Passer",()=>m.LibraryDraw(false));break;
            case Decision.SelectCards:LibrarySelect(panel);break;
            case Decision.Commander:
                panel.Add(Line(m.PendingCommander!.Copy.Name+" · retour en Command Zone ?","#FFCB91",22));
                Option("Remettre en Command Zone",()=>m.ReturnCommander(true));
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
                var put=DuelButton("Remettre sur la Library",()=>Pick(false),current?.Pay==false);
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
    async void ChooseActivation(PlayCard c,Instruction ability)
    {
        var m=duel!;
        Guid? target=null;
        if(ability.Plan!.Target!=Aim.None)
        {
            var options=m.ProgramTargets(true,ability.Plan);
            if(options.Length>0)
            {
                var names=options.Select((t,i)=>$"{i+1} · {t.Name}").ToArray();
                int i=Array.IndexOf(names,await Select("Target",names));
                if(i<0 || duel!=m) return;
                target=options[i].Id;
            }
        }
        ExecuteDuel(()=>m.ActivatePlan(c.Id,ability,target));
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
            var selected=await Select("Commander sur le Battlefield",new[]{free,"Coût imprimé"});
            if(selected==free){ExecuteDuel(()=>m.Cast(c,x,y,target:target,alternative:true));return;}
            if(selected!="Coût imprimé") return;
        }
        if(m.Program(c.Copy.Name)?.Has(Op.Shock)==true)
        {
            var choice=await Select(c.Copy.Name,game.Life>=2?new[]{"Enter tapped","Payer 2 PV"}:new[]{"Enter tapped"});
            if(choice is "Enter tapped" or "Payer 2 PV") ExecuteDuel(()=>m.Cast(c,x,y,shock:choice=="Payer 2 PV"));
            return;
        }
        if(m.IsLand(c) || m.Proposal(c) is not {} proposal || proposal.Sources.Length==0)
        {ExecuteDuel(()=>m.Cast(c,x,y,target:target,sacrifice:sacrifice));return;}
        var body=new VerticalStackLayout{Spacing=8};
        body.Add(Line("Lancer "+c.Copy.Name+" · "+proposal.Cost,"#FFCB91",21));
        body.Add(Line("Choisis les sources de mana à utiliser. Pour produire du mana en avance, utilise le clic droit sur une source."));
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
        Choose(c.Copy.Name,game.In(Field).Where(v=>m.Creature(v) && (m.Program(c.Copy.Name)?.Has(Op.BlackDraw)==true?v.Id!=c.Id && m.Black(v):v.Id!=c.Id || m.Program(c.Copy.Name)?.Has(Op.Steep)!=true)).Select((v,i)=>new Choice($"{i+1} · {v.Copy.Name}",
            ()=>ExecuteDuel(()=>m.Sacrifice(game,v.Id,ability:c.Id)))).ToList());
    }
    void ShowStack()
    {
        var m=duel!;
        var panel=new VerticalStackLayout{Spacing=10};
        panel.Add(DuelButton("Retour",CloseOverlay));
        panel.Add(Line("Stack · le sommet se résout en premier","#FFCB91",22));
        panel.Add(Line("N · Pass Priority signifie que tu ne réponds pas maintenant. Si les deux joueurs passent de suite, seul le sommet se résout. Si la Stack est vide, le jeu avance à la prochaine étape."));
        foreach(var item in m.StackItems.Reverse())
        {
            panel.Add(Line((item.Human?"Toi":"IA")+" · "+item.Source.Copy.Name+" · "+TrainingMatch.EffectLabel(item),"#98E9CC"));
            if(item.Target is Guid id)
                panel.Add(Line("Target · "+(id==TrainingMatch.Self?"Toi":id==TrainingMatch.Rival?"IA":
                    m.You.Find(id)?.Copy.Name??m.Bot.Find(id)?.Copy.Name??m.StackItems.FirstOrDefault(a=>a.Key==id)?.Source.Copy.Name??"cible absente")));
            panel.Add(Line(item.Effect.Clause));
        }
        if(m.StackItems.Count==0) panel.Add(Line("Stack vide"));
        panel.Add(DuelButton("Répondre · choisir une carte sur le plateau",CloseOverlay));
        Overlay(panel);
    }
    void PickStops(object? sender,EventArgs e)
    {
        var m=duel!;
        var body=new VerticalStackLayout{Spacing=7};
        body.Add(DuelButton("Retour",()=>{CloseOverlay();Render();}));
        body.Add(Line("Priority stops · les deux tours","#FFCB91",21));
        body.Add(Line("La Stack et les choix restent visibles. Pas de Priority ordinaire pendant Untap et Cleanup."));
        void Toggle(string label,Func<bool> enabled,Action change)
        {
            var b=DuelButton("",()=>{});
            void Show()=>b.Text=(enabled()?"✓ ":"")+label;
            b.Clicked+=(_,_)=>{change();Show();};Show();body.Add(b);
        }
        Toggle("Arrêter à chaque Priority",()=>m.StopAll,()=>m.StopAll=!m.StopAll);
        foreach(var step in Enum.GetValues<DuelStep>().Where(s=>s>DuelStep.Untap && s<DuelStep.Cleanup))
            Toggle(stages[(int)step],()=>m.Stops.Contains(step),()=>{if(!m.Stops.Remove(step))m.Stops.Add(step);});
        Overlay(body);
    }
}
