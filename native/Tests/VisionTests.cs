using DeckLab.Domain;
using Xunit;

namespace DeckLab.Tests;

public class VisionTests
{
    [Fact]
    public void AndroidOnslaughtPackIsCompleteAndReadable()
    {
        using var source=typeof(VisionTests).Assembly.GetManifestResourceStream("ons.rpl");
        Assert.NotNull(source);
        using var reader=new StreamReader(source);
        using var data=new MemoryStream(Convert.FromBase64String(reader.ReadToEnd()));
        var index=CardVision.Load(data);
        Assert.Equal(351,index.Count);
        Assert.Equal(data.Length,data.Position);
        Assert.Null(index.Find(Scene(icon:false,empty:true)));
    }

    // Synthetic contrast pattern. No card photo or personal data in the tests.
    static ScanFrame Scene(bool shade=false,bool icon=true,bool empty=false)
    {
        int[] pixels=new int[488*680];
        for(int y=0,k=0;y<680;y++)
        for(int x=0;x<488;x++,k++)
        {
            var luminance=160;
            if (!empty && x is >=50 and <438 && y is >=65 and <370)
                luminance=(int)(125+60*Math.Sin(x*.034+y*.012)+50*Math.Cos((x*.016-y*.04)));
            if (icon && x>=407 && x<=433 && y>=380 && y<=399 &&
                (x<=411 || x>426 || y==390 || y<384)) luminance=12;
            if (shade && x<190) luminance=(int)(luminance*.55);
            pixels[k]=luminance*0x10101;
        }
        return new ScanFrame(488,680,pixels);
    }

    [Fact]
    public void BinaryRoundTripAndShadowedCardDistinguishMissingSymbol()
    {
        var id=Guid.NewGuid();
        var index=new CardVision();
        index.AddClassic(id,Scene());
        using var stream=new MemoryStream();
        index.Save(stream);
        stream.Position=0;
        var loaded=CardVision.Load(stream);
        var hit=loaded.Find(Scene(shade:true));
        Assert.Equal(id,hit?.Id);
        Assert.True(hit?.SymbolMatch);
        var other=loaded.Find(Scene(icon:false));
        Assert.True(other?.ArtMatch);
        Assert.False(other?.SymbolMatch);
        Assert.Null(loaded.Find(Scene(icon:false,empty:true)));
        Assert.Throws<OperationCanceledException>(()=>loaded.Find(Scene(),new CancellationToken(true)));
    }

    [Fact]
    public void SameArtDoesNotProveTheEditionAndAnExactPrintedCodeTakesPrecedence()
    {
        PrintKey original=new(Guid.NewGuid(),"Biorhythm","ONS","247",2002);
        PrintKey reprint=new(Guid.NewGuid(),"Biorhythm","9ED","231",2005);
        var index=new ScanIndex([original,reprint]);
        var visual=new VisualHit(original.Id,.94f,.31f,.17f);
        var weak=index.Combine(index.Read(""),visual);
        Assert.False(weak.Exact);
        Assert.Equal(2,weak.Matches.Length);
        var strong=visual with {Symbol=.87f};
        var match=index.Combine(index.Read(""),strong);
        Assert.True(match.Exact);
        Assert.Equal(original,match.Matches[0]);
        Assert.Equal(reprint,Assert.Single(index.Combine(index.Read("Biorhythm\n9ED EN\n231"),strong).Matches));
        Assert.Empty(index.Combine(index.Read(""),strong with {Margin=.001f}).Matches);
        Assert.Empty(index.Combine(index.Read(""),strong with {Id=Guid.NewGuid()}).Matches);
    }

    [Fact]
    public void ClassicFooterAndRulesBoxCanRescueIllegibleTitles()
    {
        PrintKey first=new(Guid.NewGuid(),"Gravel Slinger","ONS","33",2002);
        PrintKey second=new(Guid.NewGuid(),"Other Card","SET","33",2003);
        var index=new ScanIndex([first,second]);
        var clue=index.Read("Illus. Kev Walker\n© 1993-2002 Wizards 33/350");
        Assert.False(clue.Exact);
        Assert.Equal(first,Assert.Single(clue.Matches));
        Assert.Equal(first,Assert.Single(index.Read("Creature — Soldier\nT: Gravel Slinger deals 1 damage").Matches));
        Assert.Empty(index.Read("1/3").Matches);
    }
}
