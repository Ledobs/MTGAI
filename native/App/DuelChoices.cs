using DeckLab.Domain;
using DeckLab.Persistence;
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
    void OfferAssist()=>OfferAssist(null);
    void OfferAssist(Func<string>? retry)
    {
        var m=duel!;
        var panel=new VerticalStackLayout{Spacing=14};
        panel.Add(Line("Mode assisté","#FFCB91",24));
        panel.Add(Line(m.Problem));
        panel.Add(Line("Les clauses manquantes restent à traiter à la main. La manche sera marquée assistée."));
        panel.Add(DuelButton(retry==null?"Continuer en mode assisté":"Jouer cette carte en mode assisté",()=>{
            m.Assist();
            if(retry==null) SyncDesk();
            else {CloseOverlay();ExecuteDuel(retry);}
        },true));
        panel.Add(DuelButton("Revenir au plateau",CloseOverlay));
        Overlay(panel);
    }
    OpponentRequest? pendingOpponent;
    async void Think(TrainingMatch match,OpponentRequest request)
    {
        if(ReferenceEquals(pendingOpponent,request)) return;
        pendingOpponent=request;
        var panel=new VerticalStackLayout{Spacing=10};
        panel.Add(Line("Tour de réflexion · Qwen local","#FFCB91",19));
        panel.Add(Line("L’adversaire évalue "+request.Plays.Length+" coups sur ce PC."));
        using var stop=new CancellationTokenSource();
        panel.Add(DuelButton("Jouer tout de suite avec le moteur tactique",stop.Cancel));
        Overlay(panel);
        int? answer=null;
        try { answer=await LocalOpponent.Shared.Choose(request,stop.Token); }
        catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
        if(!ReferenceEquals(pendingOpponent,request)) return;
        pendingOpponent=null;
        if(duel==match && match.Answer(request,answer) && IsLoaded) SyncDesk();
    }
    void Pending()
    {
        var m=duel!;
        var panel=new VerticalStackLayout{Spacing=12};
        void Option(string name,Action act,bool primary=false)=>panel.Add(DuelButton(name,()=>{act();SyncDesk();},primary));
        switch(m.Choice)
        {
            case Decision.Thinking:
                Think(m,m.Thinking!);return;
            case Decision.CopyTarget:
                panel.Add(Line("Copie du sort · "+m.StackItems.Last().Original!.Source.Copy.Name,"#FFCB91",20));
                Option("Conserver les cibles d’origine",()=>m.RetargetCopy(),true);
                if(m.CopyTargetCount==1)
                {
                    foreach(var candidate in m.CopyTargets)
                        Option("Nouvelle cible · "+candidate.Name,()=>m.RetargetCopy(candidate.Id));
                }
                else
                {
                    var selected=new HashSet<Guid>();
                    var applyCopy=DuelButton("Confirmer "+m.CopyTargetCount+" cibles",()=>{m.RetargetCopy(selected.ToArray());SyncDesk();});
                    applyCopy.IsEnabled=false;
                    foreach(var candidate in m.CopyTargets)
                    {
                        var check=new CheckBox();
                        check.CheckedChanged+=(_,e)=>{
                            if(e.Value) selected.Add(candidate.Id);else selected.Remove(candidate.Id);
                            applyCopy.IsEnabled=selected.Count==m.CopyTargetCount;
                        };
                        panel.Add(new HorizontalStackLayout{Children={check,Line(candidate.Name)}});
                    }
                    panel.Add(applyCopy);
                }
                break;
            case Decision.CopyGrave:
                panel.Add(Line("Copier une créature à l’entrée · 4/4","#FFCB91",21));
                Option("Entrer sans copier",()=>m.ChooseGraveCopy(null));
                foreach(var model in m.GraveModels)
                {
                    string label=(m.You.Find(model.Id)!=null?"Ton Graveyard":"Graveyard IA")+" · "+model.Copy.Name;
                    if(m.CanCopyModel(model)) Option(label,()=>m.ChooseGraveCopy(model.Id));
                    else panel.Add(Line(label+" · copie non prise en charge"));
                }
                break;
            case Decision.AuraColor:
                panel.Add(Line("Enchant Forest · Choisis la couleur du mana supplémentaire","#FFCB91",21));
                foreach(var (symbol,label) in new[]{('W',"Blanc"),('U',"Bleu"),('B',"Noir"),('R',"Rouge"),('G',"Vert")})
                    Option("{"+symbol+"} · "+label,()=>m.ChooseAuraColor(symbol));
                break;
            case Decision.PrepareTarget:
                panel.Add(Line("Deathtouch jusqu’à la fin du tour","#FFCB91",21));
                panel.Add(Line("Si la cible inflige des blessures de combat à un joueur ce combat, la source devient Prepared."));
                foreach(var unit in m.PrepareOptions)
                    Option((m.You.Find(unit.Id)!=null?"Toi":"IA")+" · "+unit.Copy.Name+(m.Attackers.Contains(unit.Id)?" · Attacker":""),()=>m.SelectPrepareTarget(unit.Id));
                break;
            case Decision.LoyaltySacrifice:
                panel.Add(Line("Sacrifier un autre permanent pour gagner 1 PV et piocher une carte ?","#FFCB91",20));
                Option("Décliner",()=>m.OfferLoyalty(null));
                foreach(var victim in m.LoyaltyVictims)
                    Option("Sacrifice · "+victim.Copy.Name+(victim.Tapped?" · Tapped":""),()=>m.OfferLoyalty(victim.Id));
                break;
            case Decision.NameCard:
            case Decision.SelectTop:
                ResourcePanel(panel,m,SyncDesk);break;
            case Decision.Inspect:
                InspectionPanel(panel,m,SyncDesk);break;
            case Decision.OptionalSacrifice:
                panel.Add(Line(m.ChoiceSource+" · Sacrifice facultatif","#FFCB91",22));
                foreach(var candidate in m.OptionalVictims())
                    Option("Sacrifice · "+candidate.Copy.Name,()=>m.OfferPermanent(candidate.Id));
                Option("Décliner",()=>m.OfferPermanent(null));break;
            case Decision.PlayerSacrifice:
                panel.Add(Line(m.ChoiceSource+" · Choisis une créature à sacrifier","#FFCB91",22));
                foreach(var candidate in m.You.In(Field).Where(m.Creature))
                    Option("Sacrifice · "+candidate.Copy.Name,()=>m.ChooseSacrifice(candidate.Id));
                break;
            case Decision.SearchOffer:
                panel.Add(Line(m.StackItems[^1].Source.Copy.Name+" · Search Library","#FFCB91",22));
                Option("Chercher dans ta Library",()=>m.AcceptSearch(true),true);
                Option("Décliner sans Shuffle",()=>m.AcceptSearch(false));break;
            case Decision.Search:
                SearchPanel(panel,m,(id,grave)=>{m.ChooseSearch(id,grave);SyncDesk();});
                break;
            case Decision.ProgramMode:
                panel.Add(Line(m.AwaitingMode!.Source.Copy.Name+" · Mode","#FFCB91",22));
                panel.Add(Line("Choisis avant de céder la Priority. Seuls les modes légaux sont proposés."));
                foreach(var mode in m.TriggerModes)
                    Option(mode.Plan!.Summary(m.AwaitingMode.Amount),()=>m.SelectProgramMode(mode));
                break;
            case Decision.ProgramTarget:
                var pending=m.AwaitingTarget!;
                panel.Add(Line(pending.Source.Copy.Name+" · Target","#FFCB91",22));
                panel.Add(Line(pending.Effect.Clause));
                foreach(var option in m.ProgramTargets(true,pending.Effect.Plan!,pending.Source))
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
            case Decision.CounterPayment:
                var response=m.StackItems[^1];
                var spell=m.StackItems.Single(s=>s.Spell && s.Source.Id==response.Target);
                panel.Add(Line(response.Source.Copy.Name+" · Résolution","#FFCB91",22));
                panel.Add(Line("Ton spell "+spell.Source.Copy.Name+" sera contré sauf si tu paies. Seules tes sources seront utilisées."));
                if(m.CounterProposal() is {} payment)
                {
                    panel.Add(Line(payment.Explanation));
                    Option("Payer "+payment.Cost+" et laisser le spell sur le Stack",()=>m.CounterPay(true),true);
                }
                Option("Ne pas payer",()=>m.CounterPay(false));break;
            case Decision.Library:
                panel.Add(Line(m.ChoiceSource+" · "+m.Phase,"#FFCB91",24));
                panel.Add(Line($"Toi · Draw ce tour-ci avant cet effet · {m.DrawsThisTurn(true)} carte(s)"));
                panel.Add(Line($"Si tu acceptes, choisis ensuite jusqu’à {m.DrawChoice.Amount} carte(s) piochée(s) ce tour-ci, autant que possible. Pour chacune, remets-la sur la Library ou paie {m.DrawChoice.LifeCost} PV."));
                Option($"Draw {m.ExtraDraws} de plus",()=>m.LibraryDraw(true),true);
                Option("Décliner la pioche supplémentaire",()=>m.LibraryDraw(false));break;
            case Decision.SelectCards:LibrarySelect(panel,m,SyncDesk);break;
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
    static void ResourcePanel(VerticalStackLayout panel,TrainingMatch m,Action done)
    {
        panel.Add(Line(m.ChoiceSource,"#FFCB91",20));
        if(m.Choice==Decision.NameCard)
        {
            panel.Add(Line("Nomme une carte, même absente de ton deck."));
            var name=new Entry{Placeholder="Nom Oracle en anglais",TextColor=Colors.White};
            var error=Line("","#FFCB91");
            panel.Add(name);
            panel.Add(DuelButton("Confirmer le nom",()=>{
                if(m.ChooseName(name.Text??"")=="") done(); else error.Text="Vérifie le nom Oracle.";
            },true));
            panel.Add(error);
            return;
        }
        panel.Add(Line("Choisis jusqu’à une carte à garder au-dessus. Le reste ira au-dessous dans un ordre aléatoire."));
        foreach(var c in m.LookedAt)
            panel.Add(DuelButton(c.Copy.Name,()=>{m.KeepTop(c.Id);done();}));
        panel.Add(DuelButton("Tout mettre au-dessous",()=>{m.KeepTop(null);done();}));
    }

    static void InspectionPanel(VerticalStackLayout panel,TrainingMatch m,Action done)
    {
        var top=m.Inspected.ToList();
        List<PlayCard> aside=[];
        string destination=m.Inspection==EffectKind.Scry?"Bottom":"Graveyard";
        panel.Add(Line($"{m.Inspection} {top.Count} · choix privé","#FFCB91",21));
        panel.Add(Line("La première carte de Top sera la prochaine à piocher. Utilise les flèches pour ajuster l’ordre."));
        var rows=new VerticalStackLayout{Spacing=6};
        panel.Add(rows);
        void Redraw()
        {
            rows.Clear();
            void Group(string title,List<PlayCard> cards,List<PlayCard> other,string move)
            {
                rows.Add(Line($"{title} · {cards.Count}","#9AEDD5",16));
                foreach(var card in cards)
                {
                    int index=cards.IndexOf(card);
                    var grid=new Grid{ColumnSpacing=5,ColumnDefinitions={
                        new ColumnDefinition(GridLength.Star),new ColumnDefinition(GridLength.Auto),
                        new ColumnDefinition(GridLength.Auto),new ColumnDefinition(GridLength.Auto)}};
                    var label=Line($"{index+1} · {card.Copy.Name}  {m.Rules(card)?.Cost}\n{m.Rules(card)?.Type}");
                    label.VerticalOptions=LayoutOptions.Center;
                    grid.Add(label,0);
                    void Shift(int delta)
                    {
                        cards.RemoveAt(index);cards.Insert(index+delta,card);Redraw();
                    }
                    var up=DuelButton("↑",()=>Shift(-1));up.IsEnabled=index>0;
                    var down=DuelButton("↓",()=>Shift(1));down.IsEnabled=index+1<cards.Count;
                    grid.Add(up,1);grid.Add(down,2);
                    if(m.Inspection!=EffectKind.Reorder) grid.Add(DuelButton("→ "+move,()=>{cards.Remove(card);other.Add(card);Redraw();}),3);
                    rows.Add(grid);
                }
            }
            Group("Top",top,aside,destination);
            if(m.Inspection!=EffectKind.Reorder) Group(destination,aside,top,"Top");
        }
        Redraw();
        panel.Add(DuelButton("Confirmer et poursuivre la résolution",()=>{
            if(m.Arrange(top.Select(c=>c.Id).ToArray(),aside.Select(c=>c.Id).ToArray())=="") done();
        },true));
    }
    void SearchPanel(VerticalStackLayout panel,TrainingMatch m,Action<Guid?,bool> select)
    {
        var spec=m.PendingSearch!;
        var options=m.SearchOptions;
        panel.Add(Line(m.StackItems[^1].Source.Copy.Name+" · Search Library","#FFCB91",22));
        panel.Add(Line(m.SearchExiles?"Opposition Agent · choisis dans la Library adverse. La carte va en Exile et tu pourras la jouer.":spec.Label,"#9AEDD5",17));
        panel.Add(Line("Choix privé · ordre alphabétique. Sélectionne une carte pour lire son texte et confirmer.","#B7C6DB",14));
        var query=new Entry{Placeholder="Filtrer par nom ou par type",TextColor=Colors.White,BackgroundColor=Color.FromArgb("#252438")};
        var count=Line("");
        var list=new VerticalStackLayout{Spacing=5};
        void Preview(PlayCard card,bool grave)
        {
            var detail=new VerticalStackLayout{Spacing=10};
            var dest=m.SearchExiles?"Exile":grave?"Graveyard":spec.Destination switch {
                Library=>"Top of Library",Field=>"Battlefield"+(spec.Tapped?" tapped":""),_=>"Hand"};
            detail.Add(Line(card.Copy.Name+" → "+dest,"#FFCB91",19));
            detail.Add(Line(m.Rules(card)?.FrontText??m.Rules(card)?.Text??""));
            if(!m.SearchExiles && !spec.Reveal && !grave && spec.Destination is Library or Hand)
                detail.Add(Line("Identité privée · aucune révélation.","#9AEDD5"));
            if(spec.LifeLoss>0)
            {
                int life=(m.SearchingRival?m.Bot:m.You).Life;
                detail.Add(Line($"À la résolution · {(m.SearchingRival?"IA":"Toi")} · {life} → {life-spec.LifeLoss} PV"));
            }
            detail.Add(DuelButton("Confirmer → "+dest,()=>select(card.Id,grave),true));
            detail.Add(DuelButton("Changer de carte",Refresh));
            list.Clear();list.Add(detail);
        }
        void Refresh()
        {
            list.Clear();
            var cards=options.Where(c=>(c.Copy.Name+" "+m.Rules(c)?.Type).Contains(query.Text?.Trim()??"",StringComparison.OrdinalIgnoreCase))
                .GroupBy(c=>c.Copy.Name).ToArray();
            count.Text=cards.Sum(g=>g.Count())+" / "+options.Length+" cartes admissibles";
            if(cards.Length==0 && options.Length>0) list.Add(Line("Aucun résultat. Efface le filtre pour revoir toutes les cartes."));
            foreach(var group in cards)
            {
                var c=group.First();
                var suffix=group.Count()>1?" × "+group.Count():"";
                var label=c.Copy.Name+suffix+" · "+m.Rules(c)?.Cost+" · "+m.Rules(c)?.Type;
                bool alternate=spec.HandOrGrave && !m.SearchExiles;
                list.Add(DuelButton(label+(alternate?" → Hand":""),()=>Preview(c,false)));
                if(alternate) list.Add(DuelButton(c.Copy.Name+" → Graveyard",()=>Preview(c,true)));
            }
        }
        query.TextChanged+=(_,_)=>Refresh();panel.Add(query);panel.Add(count);
        if(spec.Restricted || options.Length==0)
            panel.Add(DuelButton("Ne rien trouver · Shuffle",()=>select(null,false)));
        panel.Add(list);Refresh();
    }
    void LibrarySelect(VerticalStackLayout panel,TrainingMatch m,Action done)
    {
        var game=m.You;
        var cards=m.Eligible;
        var plans=new List<LibraryPlan>();
        int price=m.DrawChoice.LifeCost,required=Math.Min(m.DrawChoice.Amount,cards.Length);
        panel.Add(Line(m.ChoiceSource+" · choix privé","#FFCB91",24));
        string freeText=(cards.Length-required) switch {
            0=>"",1=>" La carte non sélectionnée reste en Hand gratuitement.",
            var n=>$" Les {n} cartes non sélectionnées restent en Hand gratuitement."};
        panel.Add(Line($"Cartes à choisir parmi celles piochées ce tour-ci et encore en Hand · {required} sur {cards.Length}."+freeText+" La première remise sera sur le dessus."));
        panel.Add(Line(string.Join("     /     ",Enumerable.Range(0,required+1).Select(n=>$"Garder {cards.Length-required+n} · {n*price} PV")),"#FFCB91",17));
        var rows=new VerticalStackLayout{Spacing=7};
        panel.Add(rows);
        var summary=Line("","#98E9CC",17);panel.Add(summary);
        var confirm=DuelButton("Confirmer",()=>{if(m.LibraryKeep(plans.ToArray())=="") done();},true);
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
                    if(current?.Pay!=pay && plans.Count<required) plans.Add(new(card.Id,pay));
                    Update();
                }
                var keep=DuelButton($"Garder et payer {price} PV",()=>Pick(true),current?.Pay==true);
                var put=DuelButton("Remettre sur la Library",()=>Pick(false),current?.Pay==false);
                keep.IsEnabled=current?.Pay==true || (plans.Count<required || current!=null) && price*(1+plans.Count(p=>p.Pay))<=game.Life;
                put.IsEnabled=plans.Count<required || current!=null;
                row.Add(keep,1);row.Add(put,2);rows.Add(row);
            }
            int cost=plans.Count(p=>p.Pay)*price;
            string order=string.Join(" puis ",plans.Where(p=>!p.Pay).Select(p=>
                $"{Array.FindIndex(cards,c=>c.Id==p.Card)+1} · {game.Find(p.Card)!.Copy.Name}"));
            summary.Text=plans.Count<required?$"Sélection en cours · {plans.Count} sur {required}":
                $"En Hand après résolution · {cards.Length-plans.Count(p=>!p.Pay)} sur {cards.Length} · {cost} PV à payer · {game.Life} → {game.Life-cost} PV"+
                (order==""?"":"\nDessus de la Library · "+order);
            confirm.IsEnabled=plans.Count==required && cost<=game.Life;confirm.Opacity=confirm.IsEnabled?1:.45;
        }
        if(cards.Length==required+1)
        {
            var free=PickOne(["Garder une seule carte gratuitement…",..cards.Select(c=>c.Copy.Name)]);
            free.SelectedIndexChanged+=(_,_)=>{
                if(free.SelectedIndex<1) return;
                int keep=free.SelectedIndex-1;
                plans.Clear();
                plans.AddRange(cards.Where((_,i)=>i!=keep).Select(c=>new LibraryPlan(c.Id,false)));
                free.SelectedIndex=0;Update();
            };
            panel.Add(free);
        }
        panel.Add(DuelButton("Inverser l’ordre",()=>{plans.Reverse();Update();}));
        panel.Add(confirm);Update();
    }
    async void ChooseActivation(PlayCard c,Instruction ability)
    {
        var m=duel!;
        Guid? target=null;
        var plan=ability.Plan!;
        var cost=plan.Cost!;
        Guid[] players=[];
        if(plan.Players!=null)
        {
            string[] labels=["IA","Toi","Les deux joueurs","Aucune cible"];
            int i=Array.IndexOf(labels,await Select("Target players",labels));
            if(i<0 || duel!=m) return;
            players=i switch {0=>[TrainingMatch.Rival],1=>[TrainingMatch.Self],2=>[TrainingMatch.Self,TrainingMatch.Rival],_=>[]};
        }
        if(plan.Target!=Aim.None)
        {
            var options=m.ProgramTargets(true,plan,c);
            if(options.Length>0)
            {
                var names=options.Select((t,i)=>$"{i+1} · {t.Name}").ToArray();
                if(plan.OptionalTarget) names=[..names,"Aucune cible"];
                int i=Array.IndexOf(names,await Select("Target",names));
                if(i<0 || duel!=m) return;
                if(i<options.Length) target=options[i].Id;
            }
        }
        Guid? discard=null;
        if(cost.DiscardCard && game.Hand.Count>0)
        {
            var hand=game.In(Hand);
            var names=hand.Select((p,i)=>$"{i+1} · {p.Copy.Name}").ToArray();
            int pick=Array.IndexOf(names,await Select("Discard · coût d’activation",names));
            if(pick<0 || duel!=m) return;
            discard=hand[pick].Id;
        }
        List<Guid> victims=[];
        if(cost.Offering!=null)
        {
            var choices=m.Offerings(m.You,c,ability).ToList();
            while(choices.Count>0 && victims.Count<cost.Quantity)
            {
                var names=choices.Select((p,i)=>$"{i+1} · {p.Copy.Name}"+(p.Id==target?" · cible choisie":"")).ToArray();
                int i=Array.IndexOf(names,await Select($"Sacrifice · {victims.Count+1}/{cost.Quantity}",names));
                if(i<0 || duel!=m) return;
                victims.Add(choices[i].Id);choices.RemoveAt(i);
            }
        }
        ExecuteDuel(()=>m.ActivatePlan(c.Id,ability,target,discard:discard,sacrifices:[..victims],players:players));
    }
    void PreparedSpell(PlayCard c)
    {
        var m=duel!;
        var face=m.Rules(c)!.Prepare!;
        var body=new VerticalStackLayout{Spacing=10};
        body.Add(Line("Prepared · "+face.Name+" · "+face.Cost,"#FFCB91",21));
        body.Add(Line(face.Text));
        int max=m.Resources(true)+m.Sources.SelectMany(s=>m.ManaOptions(s)).Sum(r=>r.Output.Length);
        bool available=false;
        for(int i=0;i<=max;i++)
        {
            int x=i;
            if(m.PreparedPayment(c.Id,x) is not {} plan) break;
            available=true;
            body.Add(DuelButton("Cast · X = "+x+" · "+plan.Cost+" · "+plan.Sources.Length+" source(s) · "+plan.LifeLoss+" PV",()=>{CloseOverlay();ExecuteDuel(()=>m.CastPrepared(c.Id,x));}));
        }
        if(!available) body.Add(Line("Main Phase, Stack vide et mana suffisant requis."));
        body.Add(DuelButton("Retour",CloseOverlay));Overlay(body);
    }
    void LoyaltyMenu(PlayCard c,Instruction ability)
    {
        var m=duel!;
        if(ability.Code!=Op.LoyaltyDestroy){ExecuteDuel(()=>m.ActivateLoyalty(c.Id,ability));return;}
        var targets=m.LoyaltyTargets(c,ability);
        if(targets.Length==0){message="Aucune cible légale.";Render();return;}
        Choose("Cible non-terrain · mana value ≤ "+ability.Limit,targets.Select((p,i)=>new Choice(
            (i+1)+" · "+(game.Find(p.Id)!=null?"Toi":"IA")+" · "+p.Copy.Name,()=>ExecuteDuel(()=>m.ActivateLoyalty(c.Id,ability,p.Id)))).ToList());
    }
    async void TryPlay(PlayCard c,double x,double y)
    {
        var m=duel!;
        if(!m.Priority || m.SplitLocked){ExecuteDuel(()=>m.Cast(c,x,y));return;}
        Guid? target=null;
        Instruction? mode=null;
        if(m.SpellModes(c) is {Length:>0} modes)
        {
            var legal=modes.Where(a=>!m.NeedsTarget(c,a) || m.Targets(c,a).Length>0).ToArray();
            if(legal.Length==0){ExecuteDuel(()=>m.Cast(c,x,y));return;}
            var labels=legal.Select((a,i)=>$"{i+1} · {a.Plan!.Summary()}").ToArray();
            int pick=Array.IndexOf(labels,await Select("Choisir le mode",labels));
            if(pick<0 || duel!=m) return;
            mode=legal[pick];
        }
        if(m.NeedsTarget(c,mode))
        {
            var options=m.Targets(c,mode);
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
            var creatures=m.Sacrifices(game,c);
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
            if(selected==free){ExecuteDuel(()=>m.Cast(c,x,y,mode:mode,target:target,sacrifice:sacrifice,alternative:true));return;}
            if(selected!="Coût imprimé") return;
        }
        if(m.Program(c.Copy.Name)?.Has(Op.Shock)==true)
        {
            string? basic=null;
            if(m.Program(c.Copy.Name)!.Has(Op.ChooseBasic))
            {
                basic=await Select("Choisis un type de terrain de base",new[]{"Plains","Island","Swamp","Mountain","Forest"});
                if(string.IsNullOrEmpty(basic)) return;
            }
            var choice=await Select(c.Copy.Name,game.Life>=2?new[]{"Enter tapped","Payer 2 PV"}:new[]{"Enter tapped"});
            if(choice is "Enter tapped" or "Payer 2 PV") ExecuteDuel(()=>m.Cast(c,x,y,shock:choice=="Payer 2 PV",extras:new(BasicType:basic)));
            return;
        }
        CastExtras? extras=null;
        if(m.Program(c.Copy.Name)?.Has(Op.CopyCost)==true)
        {
            var units=game.In(Field).Where(m.Creature).ToList();
            List<Guid> costs=[];
            while(units.Count>0)
            {
                var labels=units.Select((p,i)=>$"{i+1} · Sacrifice · {p.Copy.Name}").ToList();
                labels.Insert(0,costs.Count==0?"Sans sacrifice":"Terminer · "+costs.Count+" copie(s)");
                int pick=labels.IndexOf(await Select("Coût supplémentaire facultatif",labels)??"");
                if(pick<0 || duel!=m) return;
                if(pick==0) break;
                costs.Add(units[pick-1].Id);units.RemoveAt(pick-1);
            }
            extras=new(Sacrifices:costs.ToArray());
        }
        if(m.DiscardOrLife(c) is >0 and var life)
        {
            var hand=m.You.In(Hand).Where(p=>p.Id!=c.Id).ToArray();
            var costs=hand.Select((p,i)=>$"{i+1} · Discard · {p.Copy.Name}").ToList();
            if(m.You.Life>=life) costs.Add("Pay "+life+" life");
            if(costs.Count==0){ExecuteDuel(()=>m.Cast(c,x,y,target:target));return;}
            int pick=costs.IndexOf(await Select("Coût supplémentaire",costs.ToArray())??"");
            if(pick<0 || duel!=m) return;
            extras=pick==hand.Length?new(PayLife:true):new(Discard:hand[pick].Id);
        }
        if(m.OffspringCost(c) is {} extra)
        {
            string withCost="Payer "+extra+" · Offspring";
            var result=await Select("Offspring",new[]{"Sans Offspring",withCost});
            if(result==null || duel!=m) return;
            extras=new(Offspring:result==withCost);
        }
        int variable=0;
        if(m.Variable(c))
        {
            var choice=await Owner.DisplayPromptAsync(c.Copy.Name,m.Program(c.Copy.Name)?.Has(Op.LifeX)==true?
                "X PV à payer au lancement · même si le spell est contré":"Valeur de X à payer en mana",
                "Confirmer","Annuler",keyboard:Keyboard.Numeric,initialValue:"0");
            if(duel!=m || !int.TryParse(choice,out variable) || variable<0) return;
        }
        if(variable>0 && m.GroupTargets(m.You,c) is {Length:>0} legalGroup)
        {
            var remaining=legalGroup.ToList();
            List<Guid> picked=[];
            while(remaining.Count>0 && picked.Count<variable)
            {
                var labels=remaining.Select((p,i)=>$"{i+1} · "+(m.You.Find(p.Id)==null?"IA":"Toi")+" · "+p.Copy.Name).ToList();
                labels.Add("Terminer · "+picked.Count+" cible(s)");
                int pick=labels.IndexOf(await Select($"Jusqu’à {variable} cibles",labels.ToArray())??"");
                if(pick<0 || duel!=m) return;
                if(pick==remaining.Count) break;
                picked.Add(remaining[pick].Id);remaining.RemoveAt(pick);
            }
            extras=(extras??new CastExtras()) with {Targets=picked.ToArray()};
        }
        if(m.IsLand(c) || m.Proposal(c,variable:variable,sacrifice:sacrifice,extras:extras) is not {} proposal || proposal.Sources.Length==0)
        {ExecuteDuel(()=>m.Cast(c,x,y,mode:mode,target:target,sacrifice:sacrifice,variable:variable,extras:extras));return;}
        var body=new VerticalStackLayout{Spacing=8};
        body.Add(Line("Lancer "+c.Copy.Name+" · "+proposal.Cost,"#FFCB91",21));
        bool tutor=(mode??m.Program(c.Copy.Name)?.Instructions.FirstOrDefault(TrainingOracle.IsSpellEffect))?.Plan?.Steps is [{Search:not null}];
        if(tutor) body.Add(Line("La recherche s’ouvre à la résolution. Tu peux passer la Priority dès le paiement ou garder la Priority pour répondre.","#9AEDD5"));
        body.Add(Line("Choisis les sources de mana à utiliser. Pour produire du mana en avance, utilise le clic droit sur une source."));
        var chosen=proposal.Sources.ToHashSet();
        var note=Line("");
        void Submit(bool pass)
        {
            CloseOverlay();
            ExecuteDuel(()=>{
                string issue=m.Cast(c,x,y,mode:mode,target:target,sources:chosen.ToArray(),sacrifice:sacrifice,variable:variable,extras:extras);
                return issue=="" && pass && m.Priority && m.StackItems.LastOrDefault()?.Source.Id==c.Id?m.Advance():issue;
            });
        }
        var submit=DuelButton(tutor?"Payer et garder la Priority":"Confirmer le paiement",()=>Submit(false),!tutor);
        var passNow=DuelButton("Payer et passer la Priority · Search Library",()=>Submit(true),true);
        void CheckPlan()
        {
            var p=m.Proposal(c,chosen.ToArray(),variable,sacrifice,extras);
            passNow.IsEnabled=submit.IsEnabled=p!=null;note.Text=p?.Explanation??"Sélection insuffisante, excessive ou de mauvaise couleur.";
        }
        int n=0;
        foreach(var s in m.Sources)
        {
            var label=$"{++n} · {s.Copy.Name} · "+string.Join(" / ",m.Colors(s).Distinct().Select(k=>m.ManaLabel(s,k)).Concat(m.ManaOptions(s).Select(r=>r.Label)));
            var button=DuelButton((chosen.Contains(s.Id)?"✓ ":"")+label,()=>{});
            button.Clicked+=(_,_)=>{if(!chosen.Remove(s.Id))chosen.Add(s.Id);button.Text=(chosen.Contains(s.Id)?"✓ ":"")+label;CheckPlan();};
            body.Add(button);
        }
        body.Add(note);if(tutor) body.Add(passNow);body.Add(submit);body.Add(DuelButton("Annuler",CloseOverlay));CheckPlan();Overlay(body);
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
            foreach(var chosen in item.Group) panel.Add(Line("Target · "+chosen.Copy.Name));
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
        Toggle("Rendre la priorité après la résolution du sommet",()=>m.PauseAfterResolution,()=>m.PauseAfterResolution=!m.PauseAfterResolution);
        Toggle("Arrêter à chaque Priority",()=>m.StopAll,()=>m.StopAll=!m.StopAll);
        foreach(var step in Enum.GetValues<DuelStep>().Where(s=>s>DuelStep.Untap && s<DuelStep.Cleanup))
            Toggle(stages[(int)step],()=>m.Stops.Contains(step),()=>{if(!m.Stops.Remove(step))m.Stops.Add(step);});
        Overlay(body);
    }
}
