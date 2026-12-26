using DeckLab.Domain;
using static DeckLab.Domain.PlayZone;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public partial class PlayDesk
{
    static readonly string[] stages=Enum.GetValues<DuelStep>().Select(TrainingMatch.StepName).ToArray();
    void DuelHeader()
    {
        var m=duel!;
        Challenge.Text="Journal IA";
        int count=new[]{m.You,m.Bot}.Sum(t=>t.In(Graveyard).Concat(t.In(Exile)).Count(c=>m.ZoneEffect(t,c)!=""));
        ZoneEffects.Text="Effets · "+count;
        ToolTipProperties.SetText(ZoneEffects,"Graveyard et Exile · capacités reconnues des deux joueurs");
        foreach(var v in LifeTools.Children.OfType<Button>()) v.IsVisible=v==Vital || m.Assisted;
        Vital.IsEnabled=m.Assisted && m.Step!=DuelStep.Result;
        Rewind.IsEnabled=m.UndoLabel!=null;Repeat.IsEnabled=m.RedoLabel!=null;
        ToolTipProperties.SetText(Rewind,"Ctrl+Z · Annuler "+m.UndoLabel);
        ToolTipProperties.SetText(Repeat,"Ctrl+Y · Rétablir "+m.RedoLabel);
        RivalName.Text=m.Opponent.Name;
        bool link=m.Opponent.MoxfieldUrl!=null;
        Visit.Text=link?"Voir sur Moxfield ↗":"Lien Moxfield indisponible";
        CopyLink.IsVisible=link;
        DrawNow.Text=m.Step switch {
            DuelStep.Opening=>"Mulligan",DuelStep.Attack when m.Declaring=>M("All"),
            DuelStep.Result=>M(m.CanBoard?"Reserve":"Quit"),
            DuelStep.Block when m.Declaring=>M("ResetBlocks"),_=>"Stack · "+m.StackItems.Count };
        DrawNow.IsEnabled=m.Step!=DuelStep.Opening || m.CanRedraw;
        Advance.Text=m.Step==DuelStep.Result?M(m.Complete?"Rematch":"GoResult"):"N · "+(m.PendingSearch!=null?"Search Library":m.Choice!=Decision.None?"Choix en attente":
            m.Step==DuelStep.Opening?"Garder cette main":
            m.Declaring && m.Step==DuelStep.Attack?$"Confirmer {m.Attackers.Count} attaquant(s)":
            m.Declaring?m.Blocks.Count==0?"Ne pas bloquer":"Confirmer les blocs":
            m.StackItems.Count>0?"Pass Priority":m.HumanTurn && m.Step==DuelStep.Second?"To End Step":
            m.HumanTurn && m.Step==DuelStep.Main?"To Combat":"Pass Priority");
        Title.Text=$"{m.Mode} · T{m.Turn} · {(m.HumanTurn?"Toi":"IA")}   |   Priority · {(m.Priority?"toi":"—")}   |   {m.Wins} – {m.Losses}";
        ToolTipProperties.SetText(Advance,m.Priority?
            "Pass Priority · tu ne réponds pas. Si les deux joueurs passent, seul le sommet de la Stack se résout. Si elle est vide, le jeu avance.":Advance.Text);
        Timeline.Clear();Timeline.ColumnDefinitions.Clear();
        for(int i=1;i<stages.Length-1;i++)
        {
            bool now=(int)m.Step==i;
            var label=TextLine((m.Stops.Contains((DuelStep)i)?"• ":"")+stages[i],12,now?"#1A1623":"#C8C4DF");
            label.MaxLines=2;label.LineBreakMode=LineBreakMode.WordWrap;
            label.VerticalOptions=LayoutOptions.Fill;
            ToolTipProperties.SetText(label,stages[i]);
            label.BackgroundColor=Color.FromArgb(now?"#98E4CF":"#262638");
            Timeline.ColumnDefinitions.Add(new(GridLength.Star));Timeline.Add(label,i-1);
        }
    }
    IEnumerable<string> AllLeaders(PracticeTable t)=>Enum.GetValues<PlayZone>().SelectMany(t.In).Where(c=>c.Commander)
        .Select(c=>$"{c.Copy.Name} · {(c.Zone switch {Field=>"Battlefield",PlayZone.Stack=>"Stack",PlayZone.Command=>"Command Zone",Graveyard=>"Graveyard",Exile=>"Exile",_=>"hors zone"})} · +{duel!.Tax(c)} · {duel.CommanderDamage(c)} bl.");
    void Decorate(PlayCard c,Rect r)
    {
        var match=duel!;
        bool attacker=match.Attackers.Contains(c.Id);
        bool blocking=match.Blocks.ContainsKey(c.Id);
        if(attacker || blocking)
        {
            var flag=Panel(new Grid(),selectedAttacker==c.Id?"#FFFFFF":blocking?"#92FAD7":"#FF815D","#15F89856");
            flag.StrokeThickness=3;
            Place(flag,new(r.X-2,r.Y-2,r.Width+4,r.Height+4),1000);
        }
        if(c.EnchantmentOnly) Place(Panel(TextLine("Enchantment",11),"#C19CE6","#311D49"),new(r.X,r.Bottom-20,r.Width,20),1001);
        if(!match.Creature(c)) return;
        var grants=match.ZoneGrants(match.You.Find(c.Id)!=null?match.You:match.Bot).Select(g=>g.Grant).Distinct().ToArray();
        if(grants.Length>0)
        {
            var summary=string.Join(" · ",grants);
            var text=TextLine(summary,11,"#AFF9D4");
            text.LineBreakMode=LineBreakMode.WordWrap;text.MaxLines=2;
            int h=summary.Length>12?33:19;
            Place(Panel(text,"#59B990","#E20D3028"),new(r.X,r.Bottom-h-20,r.Width,h),1001);
        }
        string label=$"{match.Power(c)}/{match.Health(c)}";
        if(attacker || blocking)
        {
            Guid id=attacker?c.Id:match.Blocks[c.Id];
            label=$"#{Array.IndexOf(match.Attackers.ToArray(),id)+1}  "+label;
        }
        var badge=Panel(TextLine(label,12),attacker?"#FF9266":"#776E98",blocking?"#1C614E":"#241C33");
        double width=Math.Min(r.Width,attacker||blocking?73:46);
        Place(badge,new(r.Right-width,r.Bottom-19,width,20),1001);
    }

    double DrawRival(double w,double edge)
    {
        var match=duel!;
        var bot=match.Bot;
        double top=Math.Max(95,edge*.43);
        double ch=Math.Max(40,top-35),cw=ch/1.397;
        var cards=bot.In(Field).OrderByDescending(match.IsLand).ToArray();
        var title=TextLine($"IA · {bot.Life} PV    |    Hand {bot.Hand.Count}    |    Library {bot.Remaining}    |    Graveyard {bot.In(Graveyard).Length}    |    Mana direct {match.Resources(false)} ({match.Pool(false).Length} Mana Pool)    •    Toi · {match.Resources(true)} mana direct ({match.Pool(true).Length} Mana Pool)",14,"#FFE6CC");
        title.BackgroundColor=Color.FromArgb("#DD201B29");
        Place(title,new(0,0,w,26));
        double commandWidth=match.Opponent.Leaders>0?Math.Min(w*.34,400):0;
        if(commandWidth>0)
        {
            var leaders=bot.In(PlayZone.Command);
            var panel=new VerticalStackLayout{Spacing=3,VerticalOptions=LayoutOptions.Center};
            panel.Add(TextLine("COMMAND ZONE IA  ·  "+leaders.Length,12,"#FFD292"));
            foreach(var name in AllLeaders(bot)) panel.Add(TextLine(name,12));
            Place(Panel(panel,"#AF8450","#EF2E2230"),new(2,28,commandWidth,top-30));
            for(int i=0;i<leaders.Length;i++)
            {
                var area=new Rect(5,29+i*(top-32)/leaders.Length,commandWidth-5,(top-32)/leaders.Length);
                hits.Add(new(PlayZone.Command,leaders[i],area,panel,true));
            }
        }
        double step=Math.Min(ch+5,(w-commandWidth-ch-6)/Math.Max(1,cards.Length-1));
        if(cards.Length==0) Place(TextLine("Battlefield IA · vide",14,"#F0E4DF"),new(commandWidth,30,w-commandWidth,top-32));
        for(int i=0;i<cards.Length;i++)
            Put(cards[i],new Rect(commandWidth+(ch-cw)/2+i*step+4,31,cw,ch),true);
        string hint=match.Step switch {
            DuelStep.Opening when match.Owed>0=>M("BottomOwed",match.Owed),
            DuelStep.Opening=>M(match.Starts?"First":"SecondPlayer"),
            DuelStep.Block when selectedAttacker is Guid id=>M("SelectBlock",bot.Find(id)?.Copy.Name??""),
            DuelStep.Result=>match.Mode+" · "+EventText(match.Log.Last()),
            _ when match.Choice==Decision.Discard=>match.DiscardPrompt,
            _ when match.PendingSearch!=null=>"Search Library · clique sur ta Library ou appuie sur N pour reprendre le choix.",
            _ when match.Choice!=Decision.None=>"Choix en attente · N pour revenir",
            _ when match.StackItems.LastOrDefault() is {Human:true,Effect.Plan.Steps:[{Search:not null}]} tutor=>
                tutor.Source.Copy.Name+" sur le Stack · N · Pass Priority pour ouvrir la recherche si l’IA passe aussi. Aucune pioche requise.",
            _ when match.StackItems.LastOrDefault() is {} head=>"Stack · "+(head.Human?"Toi":"IA")+" · "+head.Source.Copy.Name+" · "+TrainingMatch.EffectLabel(head)+
                (match.BotPassed?"   |   L’IA a passé. Réponds ou appuie sur N pour résoudre ce seul élément.":"   |   Réponds ou appuie sur N. Si l’IA passe aussi, seul cet élément se résout."),
            _ when match.Declaring=>match.Step==DuelStep.Attack?"Clique sur les attaquants, puis confirme.":"Choisis un attaquant puis un ou plusieurs bloqueurs.",
            DuelStep.Main or DuelStep.Second when match.HumanTurn=>M("Hint"+match.Step),
            _=>match.Phase+" · Stack vide · N pour laisser le jeu avancer si l’IA passe aussi." };
        var prompt=TextLine(message.Length>0?message:hint,14,message.Length>0?"#FFBA8C":"#91EFD7");
        prompt.BackgroundColor=Color.FromArgb("#F0191E2B");
        Place(prompt,new(0,top,w,27));
        var recent=match.Attackers.Count>0 && match.Step is not (DuelStep.Damage or DuelStep.FirstStrike)?"Prévision par frappe · "+match.Forecast:string.Join("   ·   ",match.Log.TakeLast(3).Select(EventText));
        Place(TextLine(recent,12,"#DFCDEB"),new(0,top+27,w,23));
        return top+23;
    }

    void ExecuteDuel(Func<string> operation)
    {
        Drawer.IsVisible=false;
        string issue=operation();
        message=issue==""?"":Issue(issue)+" "+duel!.LastReason;
        game=duel!.You;
        Render();
        if(issue=="Unsupported") OfferAssist();
        else if(issue=="") Pending();
    }
    async void AdvanceMatch()
    {
        var match=duel!;
        selectedAttacker=null;
        if(match.Choice!=Decision.None) {Pending();return;}
        if(match.Step==DuelStep.Result)
        {
            if(match.Complete)
                duel=new(match.Player,match.Opponent,analysis.Cards,
                    match.Life,match.Target==2,Random.Shared.Next(2)==0,strict:match.Strict,format:match.Format);
            else
            {
                bool first=match.Log.Last().Key=="Loss";
                if(first)
                {
                    var decide=await Select(M("FirstChoice"),new[]{M("MeFirst"),M("AiFirst")});
                    if(decide!=M("MeFirst") && decide!=M("AiFirst")) return;
                    first=decide==M("MeFirst");
                }
                match.Again(first);
            }
            game=duel!.You;
            message="";
            Render();
            return;
        }
        ExecuteDuel(match.Advance);
    }
    void Special()
    {
        var match=duel!;
        switch(match.Step)
        {
            case DuelStep.Opening: match.Redraw();break;
            case DuelStep.Attack when match.Declaring:
                bool clear=match.Attackers.Count>0;
                foreach(var c in game.In(Field).Where(match.Ready))
                    if(!clear || match.Attackers.Contains(c.Id)) match.ToggleAttack(c);
                break;
            case DuelStep.Block when match.Declaring:
                foreach(var pair in match.Blocks.ToArray()) match.Block(pair.Value,game.Find(pair.Key)!);
                selectedAttacker=null;break;
            case DuelStep.Result: if(match.CanBoard) Sideboard();else restart();return;
            default: ShowStack();return;
        }
        message="";
        Render();
    }
    void Sideboard()
    {
        var match=duel!;
        var body=new VerticalStackLayout{Spacing=14};
        body.Add(DuelButton(T("Return"),CloseOverlay));
        body.Add(Line(M("Swap"),"#FFCA83",22));
        body.Add(Line(M("TemporarySwap")));
        Picker CardsIn(DeckZone z)=>PickOne(match.Player.Lines.Where(l=>l.Zone==z)
            .Select(l=>l.Name).Distinct().Order().ToArray());
        var a=CardsIn(DeckZone.Main);
        var b=CardsIn(DeckZone.Sideboard);
        body.Add(Line(M("OutCard")));body.Add(a);body.Add(Line(M("InCard")));body.Add(b);
        var error=Line("","#FFB08C");
        body.Add(error);
        body.Add(DuelButton(M("Swap"),()=>
        {
            if(!match.Swap((string)a.SelectedItem!, (string)b.SelectedItem!)) {error.Text=M("Retry");return;}
            CloseOverlay();
            Render();
        },true));
        Overlay(body);
    }
    async void ActivateDina(PlayCard source)
    {
        var match=duel!;
        async Task<PlayCard?> ChooseUnit(string key,Guid except)
        {
            var choices=game.In(Field).Where(c=>match.Creature(c) && c.Id!=except && (key!="Recipient" || match.CanTarget(game,c,source))).ToArray();
            if(choices.Length==0) {message=M("NoVictim");Render();return null;}
            var names=choices.Select((c,i)=>$"{i+1}  ·  {c.Copy.Name}   {match.Power(c)}/{match.Health(c)}").ToArray();
            var selection=await Select(M(key),names);
            int index=Array.IndexOf(names,selection);
            return index>=0?choices[index]:null;
        }
        if(await ChooseUnit("Victim",source.Id) is not {} victim ||
            await ChooseUnit("Recipient",victim.Id) is not {} recipient) return;
        ExecuteDuel(()=>match.Sacrifice(game,victim.Id,recipient.Id,source.Id));
    }
    void InspectOpponent(PlayCard c)
    {
        if(duel is {Step:DuelStep.Block,Declaring:true} m && m.Attackers.Contains(c.Id))
        {
            selectedAttacker=c.Id;
            message="";
            Render();
        }
        else read(c.Copy,T("Return"),()=>{});
    }
    List<Choice> RivalChoices(PlayCard c)
    {
        var m=duel!;
        List<Choice> choices=[new(M("Read"),()=>read(c.Copy,T("Return"),()=>{}))];
        if(m.Step==DuelStep.Block && m.Attackers.Contains(c.Id)) choices.Add(new(M("ChooseAttack"),()=>InspectOpponent(c)));
        if(m.Assisted && m.Priority && c.Zone==Field)
        {
            choices.Add(new(M("ManualOut"),()=>ExecuteDuel(()=>m.AssistedLeave(c.Id))));
            choices.Add(new("Exile · manuel",()=>ExecuteDuel(()=>m.AssistedLeave(c.Id,exile:true))));
            choices.Add(new(M("ManualTap"),()=>Apply(()=>m.Bot.Change(c.Id,tap:true))));
        }
        return choices;
    }
    void ShowZones(object? sender,EventArgs e)
    {
        var m=duel!;
        var body=new VerticalStackLayout{Spacing=9};
        body.Add(DuelButton("Retour au plateau",CloseOverlay));
        body.Add(Line("Graveyard et Exile","#FFCB91",22));
        body.Add(Line("Les bonus continus changent immédiatement, sans passer par la Stack. Tu peux répondre aux spells, aux triggers et aux activations affichés ici."));
        foreach(var t in new[]{m.You,m.Bot})
        {
            var cards=t.In(Graveyard).Concat(t.In(Exile)).ToArray();
            body.Add(Line((t==m.You?"Toi":"IA")+$"   ·   Graveyard {t.In(Graveyard).Length}   ·   Exile {t.In(Exile).Length}","#FFCB91",18));
            if(cards.Length==0) body.Add(Line("Aucune carte dans ces zones."));
            foreach(var c in cards.OrderByDescending(c=>m.ZoneEffect(t,c)!=""))
            {
                string detail=m.ZoneEffect(t,c);
                if(t==m.Bot) detail=detail.Replace("tes créatures","les créatures de l’IA");
                string title=c.Copy.Name+"  ·  "+c.Zone;
                if(detail=="")
                {
                    body.Add(Line(title+"  ·  aucune capacité automatisée ici","#B1ACBE",13));continue;
                }
                body.Add(Line(title,"#A2F5D9",17));body.Add(Line(detail));
                if(t==m.Bot && m.Priority && m.CastFromZone(m.You,c))
                    body.Add(DuelButton((m.IsLand(c)?"Play · ":"Cast · ")+c.Copy.Name+" "+m.Rules(c)?.Cost,()=>{CloseOverlay();Play(c);},true));
                if(t!=m.You || !m.Priority) continue;
                if(m.CastFromZone(t,c))
                    body.Add(DuelButton("Cast · "+c.Copy.Name+" "+m.Rules(c)?.Cost,()=>{CloseOverlay();Play(c);},true));
                if(c.Zone==Graveyard && m.Program(c.Copy.Name)?.Has(Op.BackTapped)==true)
                    body.Add(DuelButton("Activer · "+c.Copy.Name,()=>{CloseOverlay();ExecuteDuel(()=>m.ReturnTapped(c.Id));},true));
            }
        }
        Overlay(body);
    }
    void DuelMenu()
    {
        var m=duel!;
        List<Choice> list=[new(M("Journal"),Journal),new(M("Reserve"),()=>Browse(Reserve)),
            new(M("Damage"),()=>Info(M("Damage"),string.Join(Environment.NewLine,
                new[]{game,m.Bot}.SelectMany(t=>Enum.GetValues<PlayZone>().SelectMany(z=>t.In(z))
                    .Where(c=>c.Commander).Select(c=>M("CmdDetails",t==game?deck:m.Opponent.Name,c.Copy.Name,m.CommanderDamage(c),m.Tax(c)))))))];
        list.Add(new("Liste adverse",()=>LocalDeck(m.Opponent,DuelMenu)));
        if(!m.Assisted) list.Add(new("Mode assisté",OfferAssist));
        else list.Add(new(M("Token"),()=>Tokens(this,EventArgs.Empty)));
        if(m.Assisted && m.Step is DuelStep.Main or DuelStep.Second)
        {
            list.Add(new(M("EnemyLife"),()=>Choose(M("EnemyLife"),new[]{-5,-1,1,5}
                .Select(n=>new Choice(n.ToString("+0;-0"),()=>Apply(()=>m.Bot.Adjust(n)))).ToList())));
            if(m.CanCorrectLibrary)
            {
                list.Add(new(M("ManualDraw"),()=>Apply(()=>game.Draw())));
                list.Add(new(M("Shuffle"),()=>Apply(game.Shuffle)));
            }
            else if(m.SearchOnStack) list.Add(new("Search Library · reprendre",()=>Browse(Library)));
        }
        if(m.Step!=DuelStep.Result)
            list.Add(new(M("Concede"),async ()=>{
                dialog=true;
                try {if(await Owner.DisplayAlertAsync(M("Concede"),M("Forfeit"),T("Ok"),T("Cancel")))
                    {m.Concede();message="";Render();}}
                finally {dialog=false;}
            }));
        list.Add(new(M("Quit"),()=>Confirm(restart)));
        Choose(M("Tools"),list);
    }
}
