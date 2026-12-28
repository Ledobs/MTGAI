#if WINDOWS
using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Domain.PlayZone;
namespace DeckLab.Client;
public partial class PlayDesk
{
    internal static Window Sandbox(string dir,string mode)
    {
        var page=new ContentPage();
        var win=new Window(page){Title="Replenish · "+mode,Width=mode=="precon"?1920:1422,Height=mode=="precon"?1080:768};
        page.Loaded+=async (_,_)=>{
            var cache=Path.Combine(Path.GetTempPath(),"ReplenishDuelImages");
            Directory.CreateDirectory(cache);
            CardPhoto.Network=new(new ScryfallStore(Path.Combine(cache,"empty.sqlite")),cache);
            var data=new AnalysisSources(dir){Rules=new(Path.Combine(dir,"..","rules20"))};
            await Task.Run(()=>data.Load(false,default,true));
            var lines=ListImport.Parse(File.ReadAllText(Directory.GetFiles(dir,"*MoxField*.txt").First())).Lines;
            lines[0]=lines[0] with {Zone=DeckZone.Commander};
            var player=new TrainingDeck("Dina-blood-massacre","Commander",lines);
            var other=TrainingLibrary.Included.First(d=>d.Name.Contains("Rograkh Silas Storm Combo"));
            bool traceTurns=mode is "turns26" or "turns26-first";
            if(mode is "imported" or "import-lobby" || traceTurns)
            {
                var pathToList=Environment.GetEnvironmentVariable("REPLENISH_IMPORTED");
                if(!File.Exists(pathToList)){page.Content=new Label {Text="Liste d’essai absente"};return;}
                var imported=System.Text.Json.JsonSerializer.Deserialize<DeckLine[]>(File.ReadAllText(pathToList))!;
                var raw=new TrainingDeck("Jetskaï · essai local","Commander",imported);
                player=mode=="import-lobby"?raw:raw.CommanderOptions(data.Cards).First();
            }
            if(mode is "superior" or "imported") other=TrainingLibrary.Included.Single(d=>d.PublicId=="Mt8wIwcy0kie4A1o6pQHog");
            if(mode=="precon") other=TrainingLibrary.Included.First(d=>d.Source=="SCD");
            if(mode is "local" or "import-lobby") other=player;
            if(mode is "draw" or "tutors") other=new TrainingDeck("Témoin","",[new DeckLine("Forest",99,"","","nonfoil",DeckZone.Main),lines[0]]);
            if(mode is "dina21" or "combat21" or "walker21" or "prepared21")
                other=new TrainingDeck("Entraînement · Forest","Commander",[
                    new DeckLine("Forest",98,"","","nonfoil",DeckZone.Main),
                    new DeckLine("Dina, Soul Steeper",1,"","","nonfoil",DeckZone.Main),
                    lines[0] with {Name="Rograkh, Son of Rohgahh",Code="",Number=""}]);
            if(mode=="60") player=other=TrainingLibrary.Included.First(d=>d.Fits(false));
            if(mode=="zones")
                player=player with {Lines=lines.Select(l=>l.Name=="Culling the Weak"?l with {Name="Eternal Scourge",Code="",Number=""}:l).ToArray()};
            if(mode=="draw24") other=new TrainingDeck("Étape de pioche · test","Commander",[
                new DeckLine("Commercial District",99,"","","nonfoil",DeckZone.Main),
                lines[0] with {Name="Etali, Primal Conqueror",Code="",Number=""}]);
            bool randomAI=mode=="random-ai" || traceTurns;
            if(randomAI) other=TrainingLibrary.RandomPublic(TrainingLibrary.Included,d=>d.Fits(true) && d.Missing(data.Cards).Length==0,1)!;
            if(traceTurns && Environment.GetEnvironmentVariable("REPLENISH_TEST_DECK") is {} testId)
                other=TrainingLibrary.Included.Single(d=>d.PublicId==testId);
            int randomSeed=traceTurns && int.TryParse(Environment.GetEnvironmentVariable("REPLENISH_TEST_SEED"),out int chosen)?chosen:1;
            var m=new TrainingMatch(player,other,data.Cards,mode=="60"?20:40,false,mode=="turns26-first" || !randomAI && mode is not ("rog" or "draw" or "draw24"),randomAI?randomSeed:52080){LanguageOpponent=randomAI,LearnedOpponent=randomAI || mode=="draw24"};
            if(m.LanguageOpponent) _=LocalOpponent.Shared.Prepare();
            if(traceTurns || mode=="draw24") m.GuideTurns();
            if(mode=="zones")
            {
                var t=m.You;
                foreach(var c in t.In(Hand)) t.Move(c.Id,Library,bottom:true);
                int n=0;
                foreach(var name in new[]{"Dina, Soul Steeper","Forest","Swamp","Swamp"})
                    t.Move(t.In(Library).First(c=>c.Copy.Name==name).Id,Field,.09*n++,.5);
                foreach(var (name,zone) in new[]{("Brawn",Graveyard),("Teacher's Pest",Graveyard),("Bloodghast",Graveyard),
                    ("Eternal Scourge",Exile),("Bojuka Bog",Hand)})
                    t.Move(t.In(Library).First(c=>c.Copy.Name==name).Id,zone);
                m.Advance();
            }
            if(mode is "dina21" or "combat21" or "walker21" or "prepared21")
            {
                bool combat=mode is "combat21" or "prepared21",walker=mode=="walker21";
                foreach(var side in new[]{m.You,m.Bot})
                    foreach(var card in side.In(Hand)) side.Move(card.Id,Library,bottom:true);
                var t=m.You;
                int n=0;
                foreach(var name in combat?new[]{"Swamp","Swamp","Swamp","Swamp","Swamp","Swamp","Swamp","Brawn"}:
                    walker?new[]{"Forest","Forest","Swamp","Swamp","Brawn"}:
                    new[]{"Forest","Forest","Swamp","Swamp","Swamp","Swamp","Brawn","Dina, Soul Steeper"})
                    t.Move(t.In(Library).First(c=>c.Copy.Name==name).Id,Field,.96-.104*n++,.65);
                foreach(var name in combat?new[]{"Stensian Sanguinist","Sudden Spoiling"}:
                    walker?new[]{"Vraska, Golgari Queen"}:new[]{"Utopia Sprawl","Plumb the Forbidden"})
                    t.Move(t.In(Library).First(c=>c.Copy.Name==name).Id,Hand);
                if(combat || walker) m.Bot.Move(m.Bot.In(Library).First(c=>c.Copy.Name=="Dina, Soul Steeper").Id,Field,tapped:true);
                m.Advance();
                while(m.Step==DuelStep.Upkeep) m.Advance();
                if(mode=="prepared21")
                {
                    var source=t.In(Hand).First(c=>c.Copy.Name=="Stensian Sanguinist");
                    var attacker=t.In(Field).First(m.Creature);
                    m.Cast(source,.04,.35);m.Advance();
                    m.Advance();
                    if(m.Step==DuelStep.Combat) m.Advance();
                    m.ToggleAttack(attacker);m.Advance();m.SelectPrepareTarget(attacker.Id);m.Advance();
                    for(int i=0;i<8 && m.Step!=DuelStep.Second && m.Choice==Decision.None;i++) m.Advance();
                }
            }
            if(mode=="tutors")
            {
                var t=m.You;
                foreach(var c in t.In(Hand)) t.Move(c.Id,Library,bottom:true);
                int col=0;
                foreach(var name in new[]{"Swamp","Swamp","Forest","Forest"})
                    t.Move(t.In(Library).First(c=>c.Copy.Name==name).Id,Field,.43+col++*.105,.6);
                foreach(var name in new[]{"Vampiric Tutor","Worldly Tutor","Demonic Tutor"})
                    t.Move(t.In(Library).First(c=>c.Copy.Name==name).Id,Hand);
                m.Stops.Add(DuelStep.Draw);
                m.Advance();
                if(m.Step==DuelStep.Upkeep) m.Advance();
                m.Assist();
            }
            if(mode=="tutor")
            {
                var t=m.You;
                foreach(var c in t.In(Hand)) t.Move(c.Id,Library,bottom:true);
                int col=0;
                foreach(var name in new[]{"Llanowar Wastes","Forest","Forest"})
                    t.Move(t.In(Library).First(c=>c.Copy.Name==name).Id,Field,.63+col++*.105,.6);
                foreach(var name in new[]{"Worldly Tutor","Vito, Thorn of the Dusk Rose"})
                    t.Move(t.In(Library).First(c=>c.Copy.Name==name).Id,Hand);
                t.Adjust(-2);m.Advance();
            }
            if(mode=="pest")
            {
                var t=m.You;
                foreach(var c in t.In(Hand)) t.Move(c.Id,Library,bottom:true);
                int n=0;
                foreach(var name in new[]{"Dina, Soul Steeper","Pest Rescuer","Enduring Tenacity","Veinwitch Coven","Forest","Swamp","Swamp"})
                    t.Move(t.In(Library).First(c=>c.Copy.Name==name).Id,Field,.09*n++,.5);
                t.Move(t.In(Library).First(c=>c.Copy.Name=="Brawn").Id,Graveyard);
                t.Move(t.In(Library).First(c=>c.Copy.Name=="Culling the Weak").Id,Hand);
                m.Stops.Add(DuelStep.Upkeep);m.Advance();
            }
            if(mode=="draw")
            {
                var t=m.You;
                foreach(var c in t.In(Hand)) t.Move(c.Id,Library,bottom:true);
                t.Move(t.In(Library).First(c=>c.Copy.Name=="Sylvan Library").Id,Field);
                foreach(var name in new[]{"Brawn","Worldly Tutor","Vito, Thorn of the Dusk Rose"})
                    t.Move(t.In(Library).First(c=>c.Copy.Name==name).Id,Library);
                m.Stops.Add(DuelStep.Draw);
                m.Advance();
            }
            if(mode=="sylvan")
            {
                m.Advance();
                var t=m.You;
                foreach(var card in t.In(Hand)) t.Move(card.Id,Library,bottom:true);
                foreach(string name in new[]{"Forest","Forest","Sylvan Library","Blood Artist"})
                    t.Move(t.In(Library).First(c=>c.Copy.Name==name).Id,name=="Forest"?Field:Hand,
                        t.Battlefield.Count==0?0:.15,.5);
                m.Stops.Add(DuelStep.Draw);
            }
            var id=Guid.NewGuid();
            var view=new Snapshot(Array.Empty<Copy>(),new Deck[]{new(id,player.Name,player.Source)},0,null){Lists=new Dictionary<Guid,DeckLine[]>{{id,player.Lines}}};
            var desk=new PlayDesk(m.You,player.Name,view,id,data,()=>win.Page=new ContentPage(),()=>{},()=>false,(_,_,_)=>{}) {duel=m};
            if(randomAI || mode is "superior" or "imported")
            {
                var start=new Button {Text="Jouer la partie complète · "+player.Commanders+" contre "+other.Name+" · "+m.Seed};
                var content=new Grid {RowDefinitions={new(GridLength.Auto),new(GridLength.Star)}};
                content.Add(start);content.Add(desk,0,1);
                page.Content=content;
                async void Run(object? sender,EventArgs args)
                {
                    start.IsEnabled=false;
                    desk.InputTransparent=true;
                    try
                    {
                        var path=Path.Combine(dir,"..",$"{(randomAI?"Qwen":mode=="superior"?"Dina":"Import")}-{(randomAI?"Random":"Superior")}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.txt");
                        using var log=new StreamWriter(path,false){AutoFlush=true};
                        log.WriteLine($"{player.Name} / {other.Name} · seed {m.Seed} · {m.Mode}");
                        var pilot=new DuelPilot(m);
                        int cursor=0;
                        while(desk.IsLoaded && m.Step!=DuelStep.Result && (!traceTurns || m.Turn<5 || m.Step<DuelStep.Draw))
                        {
                            if(m.Choice==Decision.Thinking){await Task.Delay(120);continue;}
                            if(traceTurns) log.WriteLine($"État {m.Status} · main {m.You.Hand.Count}/{m.Bot.Hand.Count} · bibliothèque {m.You.Remaining}/{m.Bot.Remaining} · {m.Choice}");
                            var choice=m.Choice;
                            bool drawn=pilot.DrawConfirmed;
                            pilot.Step();
                            desk.SyncDesk();
                            while(cursor<m.Log.Count)
                            {
                                var e=m.Log[cursor++];
                                log.WriteLine($"{e.Context} · {e.Key} · {string.Join(" ",e.Args)} · {e.Detail} · {e.Rule}");
                            }
                            if(choice==Decision.Search) log.WriteLine($"Choix de recherche · {pilot.Searched?.Copy.Name} · dessus confirmé = {m.KnownLibraryTop?.Id==pilot.Searched?.Id}");
                            if(!drawn && pilot.DrawConfirmed) log.WriteLine($"Pioche confirmée en main · {pilot.Searched?.Copy.Name}");
                            start.Text=$"{pilot.Actions} décisions · {m.Status}";
                            if(m.Step!=DuelStep.Result) await Task.Delay(traceTurns?480:randomAI?80:m.Choice==Decision.Search?7000:m.Choice!=Decision.None?800:180);
                        }
                        log.WriteLine($"{pilot.Actions} décisions · {m.Status} · {m.Wins}–{m.Losses} · Qwen {m.ModelDecisions} · relais {m.ModelFallbacks}");
                    }
                    catch(Exception error){start.Text="Arrêt du test · "+error.Message;}
                    finally {desk.InputTransparent=false;}
                }
                if(randomAI) desk.Loaded+=Run;
                else start.Clicked+=Run;
            }
            else page.Content=desk;
            if(mode=="cycle") desk.Loaded+=(_,_)=>desk.OracleDesk(desk.CloseOverlay,
                "Cycling {1}\nWhen you cycle this card, surveil 2.\nProwess");
            if(mode=="modes") desk.Loaded+=(_,_)=>desk.OracleDesk(desk.CloseOverlay,
                "When this creature enters, choose one —\n• Create a 1/1 green Wolf creature token.\n• Target creature gets +2/+1 and gains flying until end of turn.\nIf one or more tokens would be created under your control, twice that many of those tokens are created instead.");
            if(mode=="oracle") desk.Loaded+=(_,_)=>desk.OracleDesk(desk.CloseOverlay);
            if(mode is "lobby" or "import-lobby")
            {
                desk.duel=null;
                desk.Loaded+=(_,_)=>desk.OpenLobby(null,EventArgs.Empty);
            }
        };
        return win;
    }
}
#endif
