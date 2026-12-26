using DeckLab.Domain;
using DeckLab.Persistence;
using static DeckLab.Domain.PlayZone;
using Xunit;

namespace DeckLab.Tests;
public class DuelReplayTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task DinaRograkhReplay()
    {
        if(Environment.GetEnvironmentVariable("REPLENISH_FIXTURES") is not {} dir) return;
        var data=new AnalysisSources(dir);
        Assert.True(await data.Load(false,default,true));
        var d=TrainingLibrary.Included.Single(d=>d.Name.Contains("Rograkh Silas Storm Combo"));
        var lines=ListImport.Parse(File.ReadAllText(Directory.GetFiles(dir,"*MoxField*.txt").First())).Lines;
        lines[0]=lines[0] with {Zone=DeckZone.Commander};
        var player=new TrainingDeck("Dina","",lines);
        Assert.Equal(99,player.Main);Assert.Single(lines,r=>r.Zone==DeckZone.Commander);
        Assert.Contains(lines,l=>l.Name.StartsWith("Beledros") && l.Zone==DeckZone.Main);
        Assert.Contains(lines,l=>l.Name.StartsWith("Ayara") && l.Zone==DeckZone.Main);
        Assert.Equal("79hYZQUBdUaA9xD8zLX4vQ",d.PublicId);
        foreach(var list in new[]{player,d})
        {
            var scripts=list.Lines.Where(l=>l.Zone is DeckZone.Main or DeckZone.Commander)
                .Select(l=>TrainingOracle.Compile(data.Cards[DeckStudy.Canonical(l.Name)])).ToArray();
            if(list==player)
            {
                string[] expected=["Stensian Sanguinist","Plumb the Forbidden","Vraska, Golgari Queen","Sudden Spoiling","Utopia Sprawl","Priest of Forgotten Gods","Yawgmoth, Thran Physician","Pest Infestation","Bitter Triumph","The Sackville-Bagginses","Starscape Cleric","South Wind Avatar","Gyome, Master Chef","The Meathook Massacre","Creakwood Liege",
                    "Wight of the Reliquary","Cabal Coffers","Mirri's Guile","Nykthos, Shrine to Nyx","Asceticism","Cauldron of Essence",
                    "Attrition","Hapatra, Vizier of Poisons","Dina's Guidance","Assassin's Trophy","Gorma, the Gullet","Toxic Deluge",
                    "Twilight Mire","Mazirek, Kraul Death Priest","Awakening Zone","Jadar, Ghoulcaller of Nephalia"];
                foreach(var name in expected)
                {
                    var script=TrainingOracle.Compile(data.Cards[name]);
                    Assert.False(script.Has(Op.Unknown),name+" · "+script.Missing);
                }
                foreach(var card in scripts.Where(s=>s.Has(Op.Unknown))) output.WriteLine(card.Face+" · "+card.Missing);
            }
            scripts=scripts.DistinctBy(s=>s.Face,StringComparer.OrdinalIgnoreCase).ToArray();
            if(list==player) Assert.Equal(80,scripts.Length);
            var clauses=scripts.SelectMany(s=>s.Instructions).ToArray();
            output.WriteLine($"{list.Name} · {scripts.Length} lignes · {scripts.Count(s=>s.Status=="Pris en charge")} reconnues · {scripts.Count(s=>s.Status=="Partiel")} partielles · {scripts.Count(s=>s.Status=="Inconnu")} inconnues · {clauses.Count(c=>c.Code!=Op.Unknown)}/{clauses.Length} clauses");
        }
        foreach(string name in new[]{"Woodland Cemetery","Vernal Fen","Deathcap Glade","Opt","Consider","Monastery Swiftspear","Tranquil Thicket","Parallel Lives","Anointed Procession","Branching Evolution","Doubling Season","Primal Vigor","Worldly Tutor","Llanowar Wastes","Vito, Thorn of the Dusk Rose","Demonic Tutor","Vampiric Tutor","Opposition Agent","Marsh Flats","Natural Order","Talisman of Indulgence","Pest Rescuer","Dina, Soul Steeper","Enduring Tenacity","Veinwitch Coven","Brawn","Tend the Pests",
            "Slimefoot, the Stowaway","Beledros Witherbloom","Tendershoot Dryad","Bastion of Remembrance","Bontu's Monument","Exquisite Blood","Culling the Weak","Darkmoss Bridge","Cankerbloom","Ayara, First of Locthwain",
            "Filth","Wonder","Valor","Anger","Bojuka Bog","Bloodghast","Teacher's Pest","Urborg, Tomb of Yawgmoth","Yavimaya, Cradle of Growth",
            "Misthollow Griffin","Eternal Scourge","Squee, the Immortal","Gravecrawler","Reassembling Skeleton","Tormod's Crypt","Pull from Eternity"})
        {
            var script=TrainingOracle.Compile(data.Cards[name]);
            Assert.True(!script.Has(Op.Unknown),name+" · "+script.Missing);
        }
        Assert.Equal(EffectKind.ChooseDrawn,TrainingOracle.Compile(data.Cards["Sylvan Library"]).Instructions.Single().Plan!.Steps.Last().Kind);
        Assert.True(TrainingOracle.Compile(data.Cards[TrainingMatch.Brewer]).Has(Op.Grow));
        foreach(bool first in new[]{true,false})
        {
            var m=new TrainingMatch(player,d,data.Cards,40,false,first,52080);
            Assert.Empty(m.You.Battlefield);Assert.Empty(m.Bot.Battlefield);
            Assert.Equal(2,m.Bot.In(Command).Length);Assert.Single(m.You.In(Command));Assert.Equal(8,m.You.In(Reserve).Length);
            Assert.DoesNotContain(m.Log,e=>e.Key=="BotPlay");
            var rog=m.Bot.In(Command).Single(c=>c.Copy.Name.Contains("Rograkh"));
            Assert.Equal("{0}",m.Rules(rog)!.Cost);Assert.Equal(0,m.Tax(rog));
            var sw=System.Diagnostics.Stopwatch.StartNew();
            int i=0;
            do
            {
                if(m.Choice==Decision.Assistance) m.Assist();
                else if(m.Choice==Decision.GraveTarget) m.ChooseGraveyard(false);
                else if(m.Choice==Decision.MayReturn) m.MayReturn(true);
                else if(m.Choice==Decision.OptionalSacrifice) m.OfferPermanent(null);
                else if(m.Choice==Decision.SearchOffer) m.AcceptSearch(true);
                else if(m.Choice==Decision.Search) m.ChooseSearch(m.SearchOptions.FirstOrDefault()?.Id);
                else if(m.Choice==Decision.CounterPayment) m.CounterPay(true);
                else if(m.Choice==Decision.Inspect) m.Arrange(m.Inspected.Select(c=>c.Id).ToArray(),[]);
                else if(m.Choice==Decision.ProgramMode) m.SelectProgramMode(m.TriggerModes.First());
                else if(m.Choice==Decision.Proliferate) m.Proliferate();
                else if(m.Choice==Decision.ProgramTarget) m.SelectProgramTarget(m.ProgramTargets(true,m.AwaitingTarget!.Effect.Plan!).First().Id);
                else if(m.Choice==Decision.ProgramOption) m.AcceptProgram(true);
                else if(m.Choice==Decision.Review) m.Acknowledge();
                else if(m.Choice==Decision.Order) m.OrderTriggers(Enumerable.Range(0,m.OrderOptions.Length).ToArray());
                else if(m.Choice==Decision.RecoverTarget) m.ChooseRecovery(m.You.In(Graveyard).First(m.Creature).Id);
                else if(m.Choice==Decision.RecoverPay) m.Recover(false);
                else if(m.Choice==Decision.Discard) m.Discard(m.You.Hand[0].Id);
                else m.Advance();
                i++;
            }while(i<80 && (!m.HumanTurn || m.Step!=DuelStep.Main || m.You.Turn<(first?2:1)));
            sw.Stop();
            output.WriteLine($"52080 · humain commence {first} · {i} décisions · {sw.Elapsed.TotalMilliseconds:F1} ms · {string.Join("/",m.Bot.Battlefield.Select(c=>c.Name))}");
            foreach(var e in m.Log) output.WriteLine(e.Context+" · "+e.Key+" · "+string.Join(" ",e.Args)+" · "+e.Rule);
            Assert.Equal(Field,m.Bot.Find(rog.Id)!.Zone);
            Assert.Equal(2,m.Tax(rog));
            Assert.Contains(m.Log,e=>e.Rule.Contains("107.4d") && e.Detail.Contains("aucune source"));
            Assert.True(m.Undo(confirmed:true));Assert.Equal(d.MoxfieldUrl,m.Opponent.MoxfieldUrl);
            Assert.True(m.Redo());Assert.Equal(d.MoxfieldUrl,m.Opponent.MoxfieldUrl);
        }
    }
}
