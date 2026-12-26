using DeckLab.Domain;
using DeckLab.Persistence;
using Xunit;

namespace DeckLab.Tests;

public class ListAndScanTests
{
    [Fact]
    public void ImportedDeckPreservesZonesAndNeverCreatesStock()
    {
        const string data = """
            [Commander]
            1 Dina, Essence Brewer (SOC) 1
            Deck
            11x Forest (ONS) 347
            1 Marauding Blight-Priest (ZNR) 112 *F*

            Sideboard:
            1 Marauding Blight-Priest (J22) 439
            """;
        var parsed = ListImport.Parse(data);
        Assert.True(parsed.Valid);
        Assert.Equal("foil",parsed.Lines[2].Finish);
        Assert.Equal(DeckZone.Sideboard,parsed.Lines[3].Zone);
        using var files = new Demo();
        var db = files.Open("pc");
        var id=Guid.NewGuid();
        db.Record(new(ActionKind.ImportDeck,id,"Dina",Lines:parsed.Lines));
        var view=files.Open("pc").Snapshot();
        Assert.Empty(view.Copies);
        Assert.Equal(parsed.Lines,view.Lists[id]);
        Assert.Equal(13,CollectionBrowser.Plans(view).Single().Count);
        var table=new PracticeTable(view,id);
        Assert.Equal(12,table.Hand.Count+table.Remaining);
        while (table.Draw()) { }
        Assert.DoesNotContain(table.Hand,c=>c.SetCode is "J22" or "SOC");
        Assert.Equal(11,table.Hand.Count(c=>c.Name=="Forest"));
    }

    [Fact]
    public void InvalidRowsAreReportedAndDoNotMakeAValidList()
    {
        var result=ListImport.Parse("1 Forest\n0 Swamp\n1 Forest (TST)\ninvalid\n1 Test *Z*");
        Assert.False(result.Valid);
        Assert.Equal(new[] {2,3,4,5},result.Errors);
        Assert.False(ListImport.Parse("Sideboard:\n1 Forest").Valid);
        Assert.False(ListImport.Parse("999 Test\n999 Test\n3 Test").Valid);
        Assert.True(ListImport.Parse("1 Dina, Essence Brewer (SOC) 1 *CMDR*\n1 Forest").Valid);
        Assert.False(ListImport.Parse(string.Concat(Enumerable.Repeat("1 Test\n",501))).Valid);
    }

    [Fact]
    public void FoilAndRegularAreSeparateAndCopiesCannotBeReusedForReserve()
    {
        var lines=ListImport.Parse("1 Test (ONS) 443 *F*\n2 Test (ONS) 443\nSB: 1 Test (ONS) 443").Lines;
        var copy=new Copy(Guid.NewGuid(),"Test","ONS","443",[],[]) { Printing=new(Guid.NewGuid(),"nonfoil") };
        var plan=PlannedCard.Compare(lines,[copy,copy],_=>null);
        Assert.Equal(new[]{0,1,0},plan.Select(p=>p.Owned));
    }

    [Fact]
    public void RecognitionRequiresMatchingNameEditionAndNumberForAutomaticSelection()
    {
        PrintKey first=new(Guid.NewGuid(),"Marauding Blight-Priest","ZNR","112");
        PrintKey other=first with { Id=Guid.NewGuid(),Code="J22",Number="439" };
        var index=new ScanIndex([first,other]);
        var match=index.Read("Marauding Blight Priest\nCreature\nC 0112\nZNR • EN");
        Assert.True(match.Exact);
        Assert.Equal(first,Assert.Single(match.Matches));
        var weak=index.Read("Marauding Blight-Priest\n439/500");
        Assert.False(weak.Exact);
        Assert.Equal(other,weak.Matches[0]);
        Assert.Equal(2,weak.Matches.Length);
        Assert.False(index.Read("Marauding Blight-Priest\nZNR EN\n0439").Exact);
        var translated=index.Read("Nom local\nC 0439\nJ22 • FR");
        Assert.False(translated.Exact);
        Assert.Equal(other,Assert.Single(translated.Matches));
        Assert.Empty(index.Read("unreadable").Matches);
    }

    [Fact]
    public void HighestDamageNeverCombinesPartnersOrSeatsAndSurvivesResume()
    {
        var table=new MatchTable(new("Commander","","",[new("A","",null),new("B","",null),new("C","",null)],
            40,0,0,0,0,0,false),0);
        foreach (int n in new[] {1,-1,5,-5}) table.Change(0,Marker.Life,n);
        for (int i=0;i<4;i++) table.Change(0,Marker.Partner,5,1);
        table.Change(0,Marker.Commander,1,1);
        table.Change(0,Marker.Commander,5,2);
        Assert.Equal((20,1,true),table.HighestCommanderDamage(0));
        Assert.Equal(14,table.Life.Scores[0].Points);
        table.Tick(2800);
        var resumed=new MatchTable(table.Snapshot());
        resumed.Change(0,Marker.Partner,1,1);
        Assert.Equal((21,1,true),resumed.HighestCommanderDamage(0));
        resumed.Change(0,Marker.Life,5);
        Assert.Equal(21,resumed.HighestCommanderDamage(0).Damage);
        resumed.Undo();
        resumed.Undo();
        Assert.Equal(20,resumed.HighestCommanderDamage(0).Damage);
        Assert.Equal(14,resumed.Life.Scores[0].Points);
        Assert.Equal(2800,resumed.Elapsed);
    }
}
