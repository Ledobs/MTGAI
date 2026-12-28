using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public partial class PlayDesk
{
    TrainingMatch? duel;
    readonly DuelJournal turnJournal=new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Replenish","Duels"));
    Guid? selectedAttacker;
    string message="";
    static Button DuelButton(string text,Action click,bool primary=false)
    {
        var button=new Button{Text=text,MinimumHeightRequest=40,FontAttributes=FontAttributes.Bold};
        if(primary) {button.BackgroundColor=Color.FromArgb("#FFB369");button.TextColor=Color.FromArgb("#211426");}
        button.Clicked+=(_,_)=>click();
        return button;
    }
    static Label Line(string text,string ink="#EDECF7",double size=15)=>new()
        {Text=text,TextColor=Color.FromArgb(ink),FontSize=size,LineBreakMode=LineBreakMode.WordWrap};
    void Overlay(View content)
    {
        ClearPointer();
        if(content.Parent is Grid old) old.Remove(content);
        Lobby.Content=new ScrollView{Content=new Grid{Padding=22,MaximumWidthRequest=810,
            HorizontalOptions=LayoutOptions.Fill,Children={content}}};
        Lobby.IsVisible=true;
    }
    void CloseOverlay() {Lobby.IsVisible=false;Lobby.Content=null;}
    static Picker PickOne(string[] names,int first=0)=>new()
    {
        ItemsSource=names,SelectedIndex=first,FontSize=16,TextColor=Colors.White,
        BackgroundColor=Color.FromArgb("#252438"),HeightRequest=44
    };

    async void OpenLobby(object? sender,EventArgs e)
    {
        if(duel!=null) { Journal();return; }
        if(TrainingDeck.From(collection,playerId) is not {} player) return;
        if(analysis.Cards.Count==0)
        {
            try { await Task.Run(()=>analysis.Load(false,default,oracleOnly:true)); }
            catch(Exception ex){Info(M("AI"),ex.Message);return;}
            if(!IsLoaded) return;
        }
        var options=player.CommanderOptions(analysis.Cards);
        if(options.Length==0){SetupDuel(player);return;}
        var body=new VerticalStackLayout{Spacing=12};
        body.Add(DuelButton(T("Return"),CloseOverlay));
        body.Add(Line(player.Name+" · 100 cartes","#FFCB91",22));
        body.Add(Line("Aucun commandant indiqué. Choisis une carte pour la Command Zone de ce duel. La liste enregistrée restera intacte."));
        foreach(var option in options)
            body.Add(DuelButton("Commander · "+option.Commanders,()=>SetupDuel(option),option==options[0]));
        body.Add(DuelButton("Jouer en construit · garder les 100 cartes",()=>SetupDuel(player)));
        Overlay(body);
    }
    void SetupDuel(TrainingDeck player)
    {
        bool commander=player.Leaders>0;
        if(!player.CanPractice)
        {
            Info(M("AI"),$"Il faut une liste valide, au moins sept cartes principales et au plus deux commandants. Liste actuelle · {player.Main} cartes et {player.Leaders} commandant(s).");return;
        }
        var format=PickOne(commander?["Commander  ·  40 PV · duel · le premier joueur saute sa première Draw Step","Duel Commander historique · 20 PV · maison"]:
            [M("Constructed"),"Standard","Pioneer","Modern","Legacy","Vintage","Pauper"]);
        if(!commander && Array.FindIndex(format.ItemsSource.Cast<string>().ToArray(),x=>x.Equals(player.Source,StringComparison.OrdinalIgnoreCase)) is int known && known>0)
            format.SelectedIndex=known;
        var series=PickOne([M("One"),M("Three")],commander?0:1);
        var coin=PickOne([M("RandomFirst"),M("MeFirst"),M("AiFirst")]);
        var precons=TrainingLibrary.Included.Where(d=>d.Source!="Moxfield" && d.Fits(commander)).ToArray();
        var local=collection.Decks.Select(d=>TrainingDeck.From(collection,d.Id)!).SelectMany(d=>commander && d.Leaders==0?d.CommanderOptions(analysis.Cards):new[]{d})
            .Where(d=>d.CanPractice && (d.Leaders>0)==commander).OrderBy(d=>d.Name).ToArray();
        var sources=new List<string>{M("Precon"),M("Collection"),M("Public"),M("Files")};
        if(commander) sources.Add("Archive cEDH hors ligne · choisir une liste");
        var archive=TrainingLibrary.Included.Where(d=>d.Source=="Moxfield").OrderBy(d=>d.Name).ToArray();
        sources[2]="Moxfield · adversaire aléatoire";
        var source=PickOne(sources.ToArray(),commander?2:0);
        var brain=PickOne(LocalOpponent.Available?["Autojeu · stratégie locale","Autojeu + Qwen local","Tactique classique"]:["Autojeu · stratégie locale","Tactique classique"]);
        var mode=PickOne(["Entraînement · reprises permises","Simulation stricte · validation locale","Test assisté · compléter les effets manuellement"]);
        var seed=new Entry{Placeholder="Seed facultatif · laisser vide pour un nouveau tirage",TextColor=Colors.White};
        var choice=PickOne(precons.Select(d=>d.Name).ToArray());
        var note=Line("","#AABED7",14);
        var warning=Line("","#FFCC91");
        var run=DuelButton(M("Start"),()=>{},true);
        var back=DuelButton(T("Return"),CloseOverlay);
        var setup=new VerticalStackLayout{Spacing=9};
        var section=new Grid{ColumnDefinitions={new(GridLength.Star),new(GridLength.Star)},ColumnSpacing=12};
        section.Add(series);
        section.Add(coin,1);
        setup.Add(back);
        setup.Add(Line(M("DuelTitle",deck),"#FFCB91",24));
        if(commander) setup.Add(Line("Command Zone · "+player.Commanders,"#91ECD6"));
        setup.Add(Line(M("Settings"),"#AEBDD3",13));
        setup.Add(format);setup.Add(mode);setup.Add(seed);
        setup.Add(section);
        setup.Add(Line(M("Rival"),"#AEBDD3",13));
        setup.Add(source);setup.Add(choice);setup.Add(note);
        setup.Add(brain);
        setup.Add(Line("Autojeu utilise la stratégie apprise sur les listes Moxfield. Qwen peut revoir les choix de sorts et d’attaquants. Les blocages restent automatiques.","#D2CFE7",14));
        setup.Add(warning);setup.Add(run);
        setup.Add(DuelButton("Interpréter une carte",()=>OracleDesk(()=>Overlay(setup))));
        void RefreshChoice()
        {
            int kind=source.SelectedIndex;
            choice.IsVisible=kind is 0 or 1 or 4;
            choice.ItemsSource=kind==4?archive.Select(d=>d.Name).ToArray():kind==0?precons.Select(x=>x.Name+"   ·   "+x.Source).ToArray():
                local.Select(x=>x.Name+"   ·   "+(commander?x.Commanders:(x.Main+x.Leaders).ToString())).ToArray();
            choice.SelectedIndex=choice.Items.Count==0?-1:0;
            note.Text=kind switch {
                0=>M("PreNote"),1=>M("LocalNote"),2=>commander?"Tirage parmi les listes publiques compatibles. Archive locale disponible hors connexion.":M("SixtyNote"),4=>"Copie cEDH du 25 décembre 2026",_=>M("FileNote") };
            warning.Text="";
            run.Text=kind==3?M("ChooseFiles"):M("Start");
        }
        RefreshChoice();
        source.SelectedIndexChanged+=(_,_)=>RefreshChoice();
        run.Clicked+=async (_,_)=>
        {
            int kind=source.SelectedIndex, i=choice.SelectedIndex;
            if((kind<2 || kind==4) && i<0) return;
            setup.IsEnabled=false;
            warning.Text=M("Loading");
            try
            {
                var formatKey=commander?"commander":format.SelectedIndex==0?"":format.Items[format.SelectedIndex].ToLowerInvariant();
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var ct=timeout.Token;
                if(analysis.Cards.Count==0) await Task.Run(()=>analysis.Load(false,ct,oracleOnly:true),ct);
                var index=analysis.Cards;
                if(index.Count==0) {warning.Text=M("NoOracle");return;}
                bool Fits(TrainingDeck d)=>(mode.SelectedIndex==1?d.Fits(commander):
                    d.CanPractice && (d.Leaders>0)==commander) && d.Missing(index).Length==0;

                int? shuffle=int.TryParse(seed.Text,out var n)?n:null;
                if(!string.IsNullOrWhiteSpace(seed.Text) && shuffle==null){warning.Text="Le seed doit être un entier.";return;}
                // Keep the number used for the Moxfield draw as well as the deal.
                shuffle??=Random.Shared.Next();
                TrainingDeck? other=null;
                if(kind==0) other=precons[i];
                if(kind==1) other=local[i];
                if(kind==4) other=archive[i];
                if(kind==2)
                {
                    TrainingDeck[] pool=[];
                    string? agent=Environment.GetEnvironmentVariable("REPLENISH_MOXFIELD_AGENT");
                    if(!string.IsNullOrWhiteSpace(agent))
                    {
                        try { other=await TrainingLibrary.Live(agent,formatKey==""?"standard":formatKey,ct,Fits,shuffle); }
                        catch(Exception ex) when(!ct.IsCancellationRequested) {System.Diagnostics.Debug.WriteLine(ex.Message);}
                    }
                    if(other==null && commander)
                    {
                        try {pool=await TrainingLibrary.Latest(ct);}
                        catch(Exception ex) when(!ct.IsCancellationRequested) {System.Diagnostics.Debug.WriteLine(ex.Message);}
                        other=TrainingLibrary.RandomPublic(pool,Fits,shuffle)??TrainingLibrary.RandomPublic(archive,Fits,shuffle);
                    }
                    if(other==null) {warning.Text=M("NoPublic");return;}
                }
                if(kind==3)
                {
                    var files=await FilePicker.Default.PickMultipleAsync(new PickOptions{PickerTitle=T("OpenTxt")});
                    List<TrainingDeck> pool=[];
                    if(files==null) return;
                    foreach(var file in files.Take(150))
                    {
                        var f=new FileInfo(file.FullPath);
                        if(f.Length>256000 || !f.Extension.Equals(".txt",StringComparison.OrdinalIgnoreCase)) continue;
                        var parsed=ListImport.Parse(await File.ReadAllTextAsync(f.FullName,ct));
                        if(!parsed.Valid) continue;
                        var lines=parsed.Lines;
                        TrainingDeck item=new(System.IO.Path.GetFileNameWithoutExtension(f.Name),"TXT",lines);
                        if(commander && item.Leaders==0)
                            item=item.CommanderOptions(index).FirstOrDefault()??item;
                        if(Fits(item)) pool.Add(item);
                    }
                    other=pool.OrderBy(_=>Random.Shared.Next()).FirstOrDefault();
                }
                if(other==null) {warning.Text=M("NoRival");return;}
                string[] missing=[..player.Missing(index),..other.Missing(index)];
                if(missing.Length>0){warning.Text=M("Missing",string.Join(", ",missing.Take(4)));return;}
                if(game.CanUndo && !await Owner.DisplayAlertAsync(M("Finish"),M("Temporary"),T("Ok"),T("Cancel"))) return;
                if(!IsLoaded) return;
                string profile=commander && format.SelectedIndex==1?"duel":formatKey;
                Preview(player,other,profile,mode.SelectedIndex==1,()=>
                {
                    duel=new(player,other,index,commander && format.SelectedIndex==0?40:20,
                        series.SelectedIndex==1,coin.SelectedIndex switch {1=>true,2=>false,_=>Random.Shared.Next(2)==0},
                        shuffle,mode.SelectedIndex==1,profile,practice:true){LearnedOpponent=brain.SelectedIndex<brain.Items.Count-1,LanguageOpponent=LocalOpponent.Available && brain.SelectedIndex==1};
                    duel.GuideTurns();
                    if(duel.LanguageOpponent) _=LocalOpponent.Shared.Prepare();
                    if(mode.SelectedIndex==2) duel.Assist();
                    SyncDesk();
                },()=>Overlay(setup));
            }
            catch(OperationCanceledException) {warning.Text=M("Retry");}
            catch(Exception ex) { System.Diagnostics.Debug.WriteLine(ex);warning.Text=M("Retry"); }
            finally { setup.IsEnabled=true;if(warning.Text==M("Loading")) warning.Text=""; }
        };
        Overlay(setup);
    }
    string EventText(DuelEvent item)=>item.Key switch {
        "Trace"=>item.Args[0].ToString()!,
        "Refused"=>"Refus · "+Issue(item.Args[0].ToString()!),
        _=>M(item.Key,item.Args)};
    async void OpenUrl(string url)
    {
        try {if(!await Launcher.Default.OpenAsync(new Uri(url))) Info("Lien","Navigateur indisponible.");}
        catch(Exception){Info("Lien","Impossible d’ouvrir la page. Tu peux copier son adresse.");}
    }
    async void CopyUrl(TrainingDeck d)
    {
        if(d.MoxfieldUrl is not {} url) return;
        try {await Clipboard.Default.SetTextAsync(url);message="Lien copié · "+url;Render();}
        catch(Exception){Info("Copier le lien",url);}
    }
    void ShowDeck(object? sender,EventArgs e)
    {
        var d=duel!.Opponent;
        if(d.MoxfieldUrl is {} url) OpenUrl(url);else LocalDeck(d,CloseOverlay);
    }
    void CopyDeck(object? sender,EventArgs e)=>CopyUrl(duel!.Opponent);
    void DeckLinks(VerticalStackLayout body,TrainingDeck d,Action back)
    {
        if(d.MoxfieldUrl is {} url)
        {
            body.Add(DuelButton(d.Name,()=>OpenUrl(url)));
            var row=new HorizontalStackLayout{Spacing=8};
            row.Add(DuelButton("Voir sur Moxfield ↗",()=>OpenUrl(url)));
            row.Add(DuelButton("Copier le lien",()=>CopyUrl(d)));body.Add(row);
        }
        else body.Add(Line(d.Name+" · Lien Moxfield indisponible","#FFCB91",17));
        body.Add(Line((d.Revision!=null?"Archive cEDH · "+d.Revision[..Math.Min(8,d.Revision.Length)]:d.Source)+
            (d.Copied!=null?" · copie "+d.Copied:"")+(d.ListDate!=null?" · liste "+d.ListDate:"")));
        body.Add(DuelButton("Liste locale et couverture Oracle",()=>LocalDeck(d,back)));
    }
    Script? ReadProgram(string name)=>analysis.Cards.TryGetValue(DeckStudy.Canonical(name),out var r)?TrainingOracle.Compile(r):null;
    string Coverage(TrainingDeck d)
    {
        var cards=d.Lines.Where(l=>l.Zone is DeckZone.Main or DeckZone.Commander).Select(l=>ReadProgram(l.Name)).ToArray();
        var clauses=cards.OfType<Script>().SelectMany(s=>s.Instructions).ToArray();
        return $"{cards.Count(s=>s?.Status=="Pris en charge")}/{cards.Length} lignes reconnues · {cards.Count(s=>s?.Status=="Partiel")} partielles · {cards.Count(s=>s==null || s.Status=="Inconnu")} inconnues · {clauses.Count(o=>o.Code!=Op.Unknown)}/{clauses.Length} clauses · {clauses.Count(o=>o.Interpretation!=null)} par IA sémantique";
    }
    void LocalDeck(TrainingDeck d,Action back)
    {
        var body=new VerticalStackLayout{Spacing=8};
        body.Add(DuelButton("Retour",back));body.Add(Line(d.Name,"#FFCB91",21));
        body.Add(Line(Coverage(d)));
        foreach(var l in d.Lines)
        {
            var p=ReadProgram(l.Name);
            body.Add(Line($"{l.Quantity} × {l.Name} · {(l.Zone==DeckZone.Commander?"Commandement":l.Zone==DeckZone.Main?"Deck":"Réserve")} · {p?.Status??"Absent"}","#9AEDD5"));
            if(p!=null) body.Add(Line(string.Join("\n",p.Instructions.Select(i=>(i.Code==Op.Unknown?"? ":"✓ ")+i.Clause+(i.Plan==null?"":"\n   ↳ "+i.Plan.Description))),"#D0CBDD",14));
        }
        Overlay(body);
    }
    void Preview(TrainingDeck player,TrainingDeck other,string profile,bool strict,Action start,Action back)
    {
        var body=new VerticalStackLayout{Spacing=8};
        body.Add(DuelButton("Retour au choix",back));
        body.Add(Line((profile==""?"Construit libre":profile)+" · Oracle local "+analysis.OracleDate?.ToString("yyyy-MM-dd"),"#FFCB91",20));
        if(other.Source.StartsWith("Moxfield")) body.Add(Line(other.Source=="Moxfield API"?"Moxfield · accès direct":
            other.Revision==TrainingLibrary.IncludedRevision?"Moxfield · archive embarquée":"Moxfield · archive publique","#91ECD6"));
        DeckLinks(body,other,()=>Overlay(body));body.Add(Line(Coverage(other)));
        body.Add(DuelButton(player.Name+" · couverture",()=>LocalDeck(player,()=>Overlay(body))));
        body.Add(Line(Coverage(player)));
        var issues=new[]{player,other}.SelectMany(d=>TrainingOracle.Verify(d,analysis.Cards,profile).Select(i=>d.Name+" · "+i)).ToArray();
        if(issues.Length>0) body.Add(Line("Profil non validé · "+string.Join(" / ",issues.Take(8)),"#FFC589"));
        if(!player.Fits(player.Leaders>0) || !other.Fits(player.Leaders>0))
            body.Add(Line("Taille libre · test hors format. La liste reste inchangée.","#FFCC91"));
        body.Add(Line("L’IA privilégie les capacités reconnues. Le mode assisté permet de compléter manuellement les effets signalés. Le mode strict ne certifie pas la légalité en tournoi."));
        if(!strict || issues.Length==0) body.Add(DuelButton(strict?"Commencer en simulation stricte":"Commencer l’entraînement",start,true));
        Overlay(body);
    }
    void Journal()
    {
        if(duel==null) return;
        var body=new VerticalStackLayout{Spacing=9};
        body.Add(DuelButton(T("Return"),CloseOverlay));
        body.Add(Line(duel.Status+" · "+TrainingMatch.RulesEdition,"#FFCB91",19));
        body.Add(Line((duel.Format==""?"Construit libre":duel.Format)+" · "+duel.Strategy.Description));
        if(duel.LearnedOpponent) body.Add(Line($"Stratégie par autojeu · {duel.PolicyDecisions} comparaisons de coups","#91ECD6"));
        if(duel.LearnedOpponent && duel.CommanderShare>=.5)
            body.Add(Line("Autojeu · les blessures de commandant sont une piste de victoire pour cette liste.","#91ECD6"));
        if(duel.LanguageOpponent) body.Add(Line($"Qwen local · {duel.ModelDecisions} décision(s) · {duel.ModelFallbacks} relais tactique(s)","#91ECD6"));
        body.Add(Line("Seed · "+duel.Seed));
        body.Add(Line(turnJournal.Failed?"Enregistrement du journal local indisponible.":"Journal local des tours · "+turnJournal.FileName,"#B5CBE1",13));
        DeckLinks(body,duel.Opponent,Journal);
        body.Add(DuelButton("Interpréter une carte",()=>OracleDesk(Journal)));
        var info=Line(analysis.Rules.Ready?"Index de règles disponible hors ligne":"Index absent · actualise les sources pour vérifier les citations.");
        body.Add(info);
        var oracle=analysis.Cards;
        var lists=new[]{duel.Player,duel.Opponent};
        async Task UpdateQueue()
        {
            try
            {
                await Task.Run(()=>analysis.Rules.QueueMissing(lists.SelectMany(d=>d.Lines)
                    .Select(l=>oracle.GetValueOrDefault(DeckStudy.Canonical(l.Name))).OfType<OracleCard>()));
            }
            catch(Exception ex){info.Text="File de clauses indisponible · "+ex.Message;}
        }
        if(analysis.Rules.Ready) _=UpdateQueue();
        var update=DuelButton("Actualiser les règles et les rulings",()=>{});
        CancellationTokenSource? job=null;
        update.Clicked+=async (_,_)=>{
            if(job!=null){job.Cancel();return;}
            using var cts=new CancellationTokenSource();
            job=cts;
            update.Text="Annuler l’indexation";
            info.Text="Import des données publiques de Wizards et Scryfall…";
            try
            {
                await analysis.Rules.Update(analysis.OraclePath,cts.Token);
                info.Text="Sources vérifiées et indexées · "+TrainingMatch.RulesEdition;
                await UpdateQueue();
            }
            catch(OperationCanceledException){info.Text="Import interrompu. Dernier index conservé.";}
            catch(Exception ex){info.Text="Import impossible · "+ex.Message+" · dernier index conservé.";}
            finally {job=null;update.Text="Actualiser les règles et les rulings";}
        };
        body.Add(update);
        body.Add(DuelButton(deck+" · couverture",()=>LocalDeck(duel.Player,Journal)));
        int page=0;
        var rows=new VerticalStackLayout{Spacing=6};
        void MoreRows()
        {
            foreach(var e in duel.Log.Reverse().Skip(page++*25).Take(25))
            {
                var row=new Grid{ColumnDefinitions={new(GridLength.Star),new(205)},ColumnSpacing=5};
                row.Add(Line(EventText(e),e.Key=="Refused"?"#FFC284":"#E3E4EB"));
                row.Add(DuelButton("Pourquoi cette action ?",()=>Explain(e)),1);
                rows.Add(row);
                if(duel.Available(e.DecisionId) && duel.Log.First(v=>v.DecisionId==e.DecisionId)==e)
                    rows.Add(DuelButton("Reprendre avant cette décision",()=>RewindTo(e.DecisionId)));
            }
        }
        body.Add(rows);MoreRows();
        if(duel.Log.Count>25) body.Add(DuelButton("Afficher les événements précédents",MoreRows));
        Overlay(body);
    }
    void Explain(DuelEvent e)
    {
        var b=new VerticalStackLayout{Spacing=9};
        b.Add(DuelButton("Retour au journal",Journal));
        b.Add(Line(EventText(e),"#FFCB91",21));b.Add(Line(e.Context));
        var q=new Entry{Placeholder="Ta question sur cette action",TextColor=Colors.White};
        var answer=Line("","#9BEFD4",17);
        int request=0;
        var sources=new VerticalStackLayout{Spacing=6};
        async void Reply(string question)
        {
            int serial=++request;
            sources.Clear();
            try
            {
                var result=await Task.Run(()=>DuelAnswers.Explain(analysis.Rules,e,question));
                if(serial!=request) return;
                answer.Text=result.Text;
                if(analysis.OracleDate is DateTime date && result.Citations.Any(h=>h.Kind=="Oracle" &&
                    string.CompareOrdinal(h.Date,date.ToUniversalTime().ToString("yyyy-MM-dd"))<0))
                    answer.Text+="\nIndex Oracle antérieur au cache. Actualise les sources.";
                foreach(var hit in result.Citations)
                {
                    sources.Add(DuelButton(hit.Kind+" · "+hit.Section+" · "+hit.Date+" ↗",()=>OpenUrl(hit.Url)));
                    sources.Add(Line(hit.Body,"#CAD3E3",14));
                }
            }
            catch(Exception ex) { if(serial==request) answer.Text="Index inaccessible · "+ex.Message; }
        }
        b.Add(q);b.Add(DuelButton("Poser la question",()=>Reply(q.Text??"")));
        foreach(var label in new[]{"Est-ce permis ?","Comment le coût a-t-il été payé ?","Pourquoi l’IA a-t-elle fait ce choix ?"})
            b.Add(DuelButton(label,()=>Reply(label)));
        b.Add(answer);b.Add(sources);Reply("permis");
        if(e.Key=="Refused") b.Add(Line(DuelRulings.Explain(e)));
        if(e.Oracle!="") b.Add(Line("Oracle consigné · "+e.Oracle));
        if((EventText(e)+e.Oracle).Contains("Pest Rescuer")) b.Add(DuelButton("Pest Rescuer · Wizards",()=>OpenUrl("https://magic.wizards.com/en/news/feature/secrets-of-strixhaven-release-notes")));
        if((EventText(e)+e.Oracle).Contains("Sylvan Library")) b.Add(DuelButton("Dominaria Remastered · p. 34–35",()=>OpenUrl(TrainingMatch.LibraryUrl)));
        Overlay(b);
    }
}
