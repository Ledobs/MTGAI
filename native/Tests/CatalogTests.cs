using System.IO.Compression;
using System.Text;
using System.Text.Json;
using DeckLab.Domain;
using DeckLab.Persistence;
using Xunit;

namespace DeckLab.Tests;

public class CatalogTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory().FullName;
    ScryfallStore Catalog => new(Path.Combine(dir,"test.sqlite"));
    static readonly DateTimeOffset Stamp = DateTimeOffset.UtcNow.AddDays(-1);
    static readonly ExchangeRate Rate = new(DateOnly.FromDateTime(Stamp.UtcDateTime),1.5m);
    static readonly Guid Id = Guid.NewGuid();

    static string Line(Guid id,string set = "lab",string[]? colors = null,string[]? finishes = null) =>
        JsonSerializer.Serialize(new { id, name = "Northern Beacon", set, set_name="Laboratory", collector_number="007a",
            released_at="2002-10-07", type_line="Sorcery", oracle_text="Test", games = new[]{"paper"}, lang="en", colors=colors ?? ["G"], finishes=finishes ?? ["nonfoil","foil","etched"],
            prices = new { usd="1.01",usd_foil="3.00",usd_etched=(string?)null },
            card_faces = new[]{new {image_uris=new {normal="front"}},new {image_uris=new {normal="back"}}} });

    static MemoryStream Archive(params string[] lines)
    {
        var data = new MemoryStream();
        using(var gzip = new GZipStream(data, CompressionMode.Compress,leaveOpen:true))
            gzip.Write(Encoding.UTF8.GetBytes(string.Join("\n",lines)));
        data.Position = 0;
        return data;
    }

    [Fact]
    public void FrontFaceMatchesOnlyWithinExactSetAndNumber()
    {
        using var data=Archive(Line(Id).Replace("Northern Beacon","Northern Beacon // Nightfall"));
        Catalog.Import(data,Stamp,Rate,default,minimum:1);
        var lines=ListImport.Parse("1 Northern Beacon (LAB) 007a\n1 Northern Beacon (XYZ) 007a\n1 Northern Beacon (LAB) 1").Lines;
        var copy=new Copy(Guid.NewGuid(),"Northern Beacon // Nightfall","LAB","007a",[],[]){Printing=new(Id,"nonfoil")};
        var deck=Guid.NewGuid();
        var view=Catalog.Enrich(new Snapshot([copy],[],0,null) { Lists=new Dictionary<Guid,DeckLine[]> { [deck]=lines } });
        var plan=view.Plans[deck];
        Assert.Equal(Id,plan[0].Print?.Id);
        Assert.Equal(1,plan[0].Owned);
        Assert.Null(plan[1].Print);
        Assert.Null(plan[2].Print);
    }

    [Fact]
    public void OfflinePrintingAndFxRespectFinishNumberLanguageAndColor()
    {
        using var data = Archive(Line(Id),Line(Guid.NewGuid(),"more",["U","G"]),Line(Guid.NewGuid(),"last",[]));
        var info=Catalog.Import(data,Stamp,Rate,default,minimum:1);
        Assert.Equal(3,info.Count);
        Assert.Equal("C",Catalog.Search("last",0,12).Single().Color);
        Assert.Equal("M",Catalog.Search("more",0,12).Single().Color);
        var card = Catalog.Search("beacon lab 007a",0,1).Single();
        Assert.Equal("007a",card.Number);
        Assert.Equal("G",card.Color);
        Assert.Equal("front",card.Front);
        Assert.Equal("back",card.Back);
        Assert.Null(card.Quote(info).CadCents);
        Assert.Null(card.Quote(info,"etched").CadCents);
        Assert.Equal(152L,card.Quote(info,"nonfoil").CadCents);
        Assert.Equal(450L,card.Quote(info,"foil").CadCents);
        Assert.Null(card.Quote(info with { Rate=null },"foil").CadCents);
        Assert.True(info.Stale);
    }

    [Fact]
    public void InvalidOrOlderArchiveCannotOverwriteLastGoodCatalog()
    {
        using var good=Archive(Line(Id));
        var info=Catalog.Import(good,Stamp,Rate,default,minimum:1);
        using var bad=Archive(Line(Guid.NewGuid()),"{");
        Assert.ThrowsAny<JsonException>(()=>Catalog.Import(bad,Stamp,Rate,default,minimum:1));
        Assert.Throws<InvalidDataException>(()=>Catalog.Import(bad,Stamp.AddDays(-1),Rate,default,minimum:1));
        Assert.Equal(info,Catalog.Info());
        Assert.Equal(Id,Catalog.Search("Beacon",0,2).Single().Id);
        Assert.Equal(2026,CatalogNetwork.FileStamp("default-cards-20261224100634.jsonl.gz").Year);
    }

    [Fact]
    public void NoGuessOnAmbiguousOrMismatchedPrintingAndManualValueWins()
    {
        using var files=new Demo();
        var inv=files.Open("copies");
        var id=Demo.AddCopy(inv);
        using var data = Archive(Line(Id),Line(Guid.NewGuid()));
        Catalog.Import(data,Stamp,Rate,default,minimum:1);
        Assert.Null(Catalog.Enrich(inv.Snapshot()).Copies.Single().Market);
        inv.Record(new(ActionKind.Identify,id,"Northern Beacon",SetCode:"LAB",Number:"007a",Printing:new(Id,"foil")));
        Assert.Equal(450,Catalog.Enrich(inv.Snapshot()).Copies.Single().Value);
        inv.Record(new(ActionKind.Appraise,id,CadCents:120));
        var item = Catalog.Enrich(inv.Snapshot()).Copies.Single();
        Assert.Equal(120,item.Value);
        Assert.Equal(450,item.Market!.CadCents);
        Assert.Equal(1.20m,SummaryValue.From([item,item]).Cad);
    }

    [Fact]
    public void ReplacementSurvivesOfflineMovesAndResyncWithoutTransferringDeckLinks()
    {
        using var files=new Demo();
        var pc=files.Open("pc");
        var mobile=files.Open("mobile");
        var old=Demo.AddCopy(pc);
        foreach (var name in new[]{"Alpha","Bravo"})
            pc.Record(new(ActionKind.Link,old,Deck:Demo.AddDeck(pc,name)));
        mobile.Apply(pc.ReadAfter([],64));
        mobile.Record(new(ActionKind.Move,old,Location:"Box"));
        var added=Guid.NewGuid();
        var incoming=new ActionData(ActionKind.AddPrinting,added,"Example","Green",SetCode:"X",Number:"77",Printing:new(Id,"nonfoil"));
        Assert.Throws<InvalidDataException>(()=>pc.RecordBatch([new(ActionKind.RemoveCopy,old),incoming with { Number="" }]));
        Assert.Equal(old,pc.Snapshot().Copies.Single().Id);
        pc.RecordBatch([new(ActionKind.RemoveCopy,old),incoming]);
        pc.Apply(mobile.ReadAfter(pc.Clock(),64));
        mobile.Apply(pc.ReadAfter(mobile.Clock(),64));
        mobile.Apply(pc.ReadAfter([],64).Where(e=>e.Device==pc.Device).ToList());
        foreach (var state in new[]{pc.Snapshot(),mobile.Snapshot()})
        {
            Assert.Equal(2,state.Decks.Count);
            var copy=Assert.Single(state.Copies);
            Assert.Equal(added,copy.Id);
            Assert.Equal(incoming.Printing,copy.Printing);
            Assert.Empty(copy.Decks);
            Assert.Equal("Green",copy.Latest.Name);
        }
    }

    [Fact]
    public void SetProgressCountsUniquePrintsAndPricesEachPhysicalCopy()
    {
        using var data = Archive(Line(Id),Line(Guid.NewGuid()),Line(Guid.NewGuid(),"other"));
        Catalog.Import(data,Stamp,Rate,default,minimum:1);
        using var files = new Demo();
        var db = files.Open("test");
        foreach (var finish in new[] { "nonfoil","foil" })
            db.Record(new(ActionKind.AddPrinting, Guid.NewGuid(), "Northern Beacon", "Shelf",
                SetCode:"LAB",Number:"007a",Printing:new(Id,finish)));
        Demo.AddCopy(db);
        var cards = Catalog.Enrich(db.Snapshot()).Copies;
        var progress = SetProgress.Measure(Catalog.Sets(),cards.Concat(cards));
        var lab = progress.Single(p=>p.Set.Code=="LAB");
        Assert.Equal(1,lab.Owned);
        Assert.Equal(1,lab.Missing);
        Assert.Equal(0.5,lab.Fraction);
        Assert.Equal(6.02m,lab.Value.Cad);
        Assert.Equal(0,progress.Single(p=>p.Set.Code=="OTHER").Owned);
        Assert.Equal(new DateOnly(2002,10,7),lab.Set.Released);
        Assert.Equal(2,Catalog.InSet("lab").Count);
        Assert.Equal("Test",Catalog.InSet("lab").First().Oracle);
    }

    sealed class FakeManifest(DateTimeOffset stamp) : HttpMessageHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Requests++;
            Assert.Equal("api.scryfall.com",request.RequestUri!.Host);
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(JsonSerializer.Serialize(new
            {
                updated_at = stamp, type="default_cards", compressed_size=100,
                jsonl_download_uri="https://data.scryfall.io/default-cards/test.jsonl.gz"
            })) });
        }
    }

    sealed class MissingRate : IExchangeRates
    {
        public Task<ExchangeRate> Latest(CancellationToken token) => throw new HttpRequestException();
    }

    [Fact]
    public async Task StartupUsesOneManifestForConcurrentChecksAndKeepsRateWhenUnavailable()
    {
        using var data=Archive(Line(Id));
        var previous=Catalog.Import(data,Stamp,Rate,default,minimum:1);
        var handler = new FakeManifest(Stamp);
        using var http = new HttpClient(handler);
        var network = new CatalogNetwork(Catalog,dir,http,new MissingRate());
        var responses = await Task.WhenAll(network.Update(default),network.Update(default));
        Assert.All(responses,result => Assert.Equal(previous,result));
        Assert.Equal(1,handler.Requests);
    }

    public void Dispose() => Directory.Delete(dir,true);
}
