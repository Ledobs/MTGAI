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
        turnJournal.Record(m);
        Challenge.Text="Journal IA";
        int count=new[]{m.You,m.Bot}.Sum(t=>t.In(Field).Count(p=>p.Prepared)+t.In(Graveyard).Concat(t.In(Exile)).Count(c=>m.ZoneEffect(t,c)!=""));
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
            m.StackItems.Count>0?"Pass Priority":
            m.Step==DuelStep.Upkeep?(m.SkipNormalDraw?"Vers la phase principale":m.HumanTurn?"Vers ta pioche":"Vers la pioche IA"):
            m.Step==DuelStep.Draw?(m.HumanTurn?"Vers ta phase principale":"Phase principale IA"):
            m.Step==DuelStep.End?(m.HumanTurn?"Terminer ton tour":"Fin du tour IA"):
            m.HumanTurn && m.Step==DuelStep.Second?"Fin du tour":
            m.HumanTurn && m.Step==DuelStep.Main?"To Combat":"Pass Priority");
        Title.Text=$"{m.Mode} · T{m.Turn} · {(m.HumanTurn?"Ton tour":"Tour IA")}   |   Priorité · {(m.Priority?"toi":"—")}   |   {m.Wins} – {m.Losses}";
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
        string mark=c.Silenced?"0/2 · base":c.CopiedFrom!=null?"Copie · "+c.CopiedFrom:c.Prepared?"Prepared":c.Loyalty>0?"Loyalty "+c.Loyalty:
            match.IsLand(c) && c.SpellFace!=null?c.SpellFace.Type:c.Attached!=null?"Aura · +"+c.ExtraMana:match.AdditionalMana(c) is {Length:>0} mana?"Tap · +"+mana:
            c.Granted.Contains("Deathtouch")?"Deathtouch":"";
        if(mark!="") Place(Panel(TextLine(mark,11),"#F7CF8E","#EB432A27"),new(r.Left,r.Top,r.Width,20),1002);
        if(!match.Creature(c)) return;
        var grants=c.Silenced?Array.Empty<string>():match.ZoneGrants(match.You.Find(c.Id)!=null?match.You:match.Bot).Select(g=>g.Grant).Distinct().ToArray();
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

    void CommandCard(PlayCard leader,Rect area,bool rival)
    {
        Place(Panel(new Grid(),"#F3BE78","#AE38283D"),new(area.X-3,area.Y-3,area.Width+6,area.Height+6));
        Put(leader,area,rival);
        Place(Panel(TextLine($"+{duel!.Tax(leader)} · {duel.CommanderDamage(leader)} bl.",11),"#D6AC71","#ED392318"),
            new(area.Left,area.Bottom-18,area.Width,18),1002);
    }

    double DrawRival(double w,double edge)
    {
        var match=duel!;
        var bot=match.Bot;
        double top=Math.Max(95,edge*.46);
        double ch=Math.Max(40,top-35),cw=ch/1.397;
        var cards=bot.In(Field).OrderByDescending(match.IsLand).ToArray();
        double rail=w>=850?Math.Clamp(cw+20,105,145):0;
        int hand=bot.Hand.Count;
        var title=TextLine($"IA · {bot.Life} PV    |    Hand {hand}    |    Library {bot.Remaining}    |    Graveyard {bot.In(Graveyard).Length}    |    Exile {bot.In(Exile).Length+cards.Count(p=>p.Prepared)}    |    Mana direct {match.Resources(false)} ({match.Pool(false).Length} Mana Pool)    •    Toi · {match.Resources(true)} mana direct ({match.Pool(true).Length} Mana Pool)",w>=1100?14:11,"#FFE6CC");
        title.BackgroundColor=Color.FromArgb("#DD201B29");
        Place(title,new(0,0,w,26));
        var leaders=bot.In(PlayZone.Command);
        double cardH=Math.Min(ch-20,Math.Min(165,w*.125)),cardW=cardH/1.397;
        double commandWidth=match.Opponent.Leaders>0?Math.Max(112,(cardW+10)*Math.Max(1,leaders.Length)+6):0;
        if(commandWidth>0)
        {
            Place(Panel(new Grid(),"#9D754A","#B81D1726"),new(3,28,commandWidth,top-31));
            Place(TextLine("Command Zone",12,"#FFDAA4"),new(3,29,commandWidth,20));
            if(leaders.Length==0) Place(TextLine("♛",26,"#8E7794"),new(3,50,commandWidth,top-54));
            for(int i=0;i<leaders.Length;i++)
            {
                double left=3+(commandWidth-leaders.Length*(cardW+10))/2+5+i*(cardW+10);
                CommandCard(leaders[i],new(left,52,cardW,cardH),true);
            }
            commandWidth+=10;
        }
        if(rail>0)
        {
            // Only public counts are used to draw the opponent's face-down hand.
            double x=w-rail,mid=x+rail/2;
            Place(Panel(new Grid(),"#926455","#B51A1524"),new(x+2,28,rail-5,top-31));
            if(top>135)
            {
                int count=Math.Min(7,hand);
                for(int i=0;i<count;i++)
                {
                    double offset=i-(count-1)*.5;
                    var back=Panel(TextLine("◇",17,"#EBC78D"),"#BFA16D","#322944");
                    back.Rotation=offset*6;
                    Place(back,new(mid-16+offset*9,38+Math.Abs(offset)*2,32,45));
                }
                Place(TextLine("Hand · "+hand,12,"#EEDACB"),new(x,88,rail,18));
            }
            Place(Panel(TextLine("IA   "+bot.Life+" PV",15,"#FFCCC0"),"#C5836B","#4C2834"),
                new(x+9,top-40,rail-18,30));
        }
        double room=Math.Max(ch+6,w-commandWidth-rail-8);
        double step=Math.Min(ch+5,(room-ch)/Math.Max(1,cards.Length-1));
        double start=commandWidth+4+Math.Max(0,(room-ch-step*(cards.Length-1))/2);
        if(cards.Length==0 && commandWidth>0)
            Place(Panel(TextLine("IA   ·   "+match.Opponent.Name,13,"#FDE6CB"),"#856649","#AB23192C"),
                new(commandWidth+room/2-Math.Min(166,room*.32),top*.5,Math.Min(332,room*.64),30));
        for(int i=0;i<cards.Length;i++)
            Put(cards[i],new Rect(start+(ch-cw)/2+i*step,31,cw,ch),true);
        string DrawReport()
        {
            var now=match.HandSnapshot();
            var draw=match.Log.LastOrDefault(e=>e.Draw is {TurnDraw:true} d && d.Turn==match.Turn);
            if(draw?.Hands is not {} h) return "Pioche normale empêchée ou remplacée";
            string counts=match.HumanTurn?$"Ta main {h.You-1} → {h.You} · IA {h.Bot}":$"Main IA {h.Bot-1} → {h.Bot} · ta main {h.You}";
            return counts+(h==now?"":" · d’autres actions ont suivi");
        }
        string hint=match.Step switch {
            DuelStep.Opening when match.Owed>0=>M("BottomOwed",match.Owed),
            DuelStep.Opening=>M(match.Starts?"First":"SecondPlayer"),
            DuelStep.Attack when match.Declaring && match.AttackCost>0=>
                "Coût d’attaque · {"+match.AttackCost+"} · "+(match.CanAffordAttack?"Confirme pour payer.":"Mana insuffisant. Retire des attaquants."),
            DuelStep.Block when selectedAttacker is Guid id=>M("SelectBlock",bot.Find(id)?.Copy.Name??""),
            DuelStep.Result=>match.Mode+" · "+EventText(match.Log.Last())+" · "+match.ResultReason,
            _ when match.Choice==Decision.Discard=>match.DiscardPrompt,
            _ when match.PendingSearch!=null=>"Search Library · clique sur ta Library ou appuie sur N pour reprendre le choix.",
            _ when match.Choice!=Decision.None=>"Choix en attente · N pour revenir",
            _ when match.SplitLocked=>"Split second · mana abilities permises · N · Pass Priority",
            _ when match.StackItems.LastOrDefault() is {Human:true,Effect.Plan.Steps:[{Search:not null}]} tutor=>
                tutor.Source.Copy.Name+" sur le Stack · N · Pass Priority pour ouvrir la recherche si l’IA passe aussi. Aucune pioche requise.",
            _ when match.StackItems.LastOrDefault() is {} head=>"Stack · "+(head.Human?"Toi":"IA")+" · "+head.Source.Copy.Name+" · "+TrainingMatch.EffectLabel(head)+
                (match.BotPassed?"   |   L’IA a passé. Réponds ou appuie sur N pour résoudre ce seul élément.":"   |   Réponds ou appuie sur N. Si l’IA passe aussi, seul cet élément se résout."),
            _ when match.Declaring=>match.Step==DuelStep.Attack?"Clique sur les attaquants, puis confirme.":"Choisis un attaquant puis un ou plusieurs bloqueurs.",
            DuelStep.Upkeep=>$"Tour {match.Turn} · "+(match.HumanTurn?"Ton entretien":"Entretien de l’IA")+
                (match.SkipNormalDraw?" · Étape de pioche sautée.":match.HumanTurn?" · Après les passes, tu piocheras sauf effet contraire.":" · La prochaine pioche normale est celle de l’IA."),
            DuelStep.Draw=>$"Tour {match.Turn} · "+(match.HumanTurn?"Ton étape de pioche":"Étape de pioche de l’IA")+
                " · "+DrawReport(),
            DuelStep.End=>match.HumanTurn?
                $"Fin de ton tour · {match.You.Hand.Count} cartes en main · défausse prévue {Math.Max(0,match.You.Hand.Count-match.HandLimit(match.You))} · prochain tour IA":
                $"Fin du tour IA · seule la main de l’IA est vérifiée au nettoyage · ton entretien suivra",
            DuelStep.Main or DuelStep.Second when match.HumanTurn=>M("Hint"+match.Step),
            _=>match.Phase+" · Stack vide · N pour laisser le jeu avancer si l’IA passe aussi." };
        var prompt=TextLine(message.Length>0?message:hint,14,message.Length>0?"#FFBA8C":"#91EFD7");
        prompt.BackgroundColor=Color.FromArgb("#F0191E2B");
        Place(prompt,new(0,top,w,27));
        var recent=match.Attackers.Count>0 && match.Step is not (DuelStep.Damage or DuelStep.FirstStrike or DuelStep.Result)?"Prévision par frappe · "+match.Forecast:string.Join("   ·   ",match.Log.TakeLast(3).Select(EventText));
        if(match.HasEmblem(true) || match.HasEmblem(false))
            recent="Emblème · "+(match.HasEmblem(true)?"Toi ":"")+(match.HasEmblem(false)?"IA ":"")+" · "+recent;
        if(match.Step==DuelStep.Draw && match.StackItems.Count>0) recent=DrawReport()+"   ·   "+recent;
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
        if(issue=="Unsupported") OfferAssist(operation);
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
            {
                duel=new(match.Player,match.Opponent,analysis.Cards,
                    match.Life,match.Target==2,Random.Shared.Next(2)==0,strict:match.Strict,format:match.Format,practice:true){LearnedOpponent=match.LearnedOpponent,LanguageOpponent=match.LanguageOpponent,PauseAfterResolution=match.PauseAfterResolution};
                duel.Stops.UnionWith(match.Stops);
            }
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
            var prepared=t.In(Field).Where(c=>c.Prepared).ToArray();
            body.Add(Line((t==m.You?"Toi":"IA")+$"   ·   Graveyard {t.In(Graveyard).Length}   ·   Exile {t.In(Exile).Length+prepared.Length}","#FFCB91",18));
            foreach(var source in prepared)
            {
                var face=m.Rules(source)!.Prepare!;
                body.Add(Line(face.Name+" · Exile · copie préparée par "+source.Copy.Name,"#A2F5D9",17));
                if(t==m.You && m.Priority) body.Add(DuelButton("Cast · "+face.Name+" "+face.Cost,()=>PreparedSpell(source),true));
            }
            if(cards.Length==0 && prepared.Length==0) body.Add(Line("Aucune carte dans ces zones."));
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
                list.Add(new(M("ManualDraw"),()=>Apply(()=>duel!.ManualDraw())));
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
