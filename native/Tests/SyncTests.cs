using System.Net;
using System.Net.Sockets;
using DeckLab.Domain;
using DeckLab.Sync;
using Xunit;

namespace DeckLab.Tests;

public class SyncTests
{
    [Fact]
    public async Task ImportsBetweenScanBatchesTransferExactlyOnce()
    {
        using var files = new Demo();
        using var desktop = Identity.Open(Identity.Create());
        using var mobile = Identity.Open(Identity.Create());
        var a=files.Open("pc");
        var b=files.Open("phone");
        var deck=Guid.NewGuid();
        var list=ListImport.Parse(string.Concat(Enumerable.Repeat("1 Test (ONS) 247\n",500))).Lines;
        var printing=new PrintRef(Guid.NewGuid(),"foil");
        ActionData Scan() => new(ActionKind.AddPrinting,Guid.NewGuid(),"Test","Box",
            SetCode:"ONS",Number:"247",Printing:printing);
        a.RecordBatch([Scan(),Scan()]);
        a.Record(new(ActionKind.ImportDeck,deck,"Plan",Lines:list));
        a.Record(Scan());
        for (int n=0;n<2;n++)
            await Connect((s,t)=>new Session(a,desktop,true).Exchange(s,Identity.Pin(mobile),t),
                (s,t)=>new Session(b,mobile,false).Exchange(s,Identity.Pin(desktop),t));
        var view=b.Snapshot();
        Assert.Equal(list,view.Lists[deck]);
        Assert.Equal(3,view.Copies.Count);
        Assert.All(view.Copies,c=>Assert.Equal(printing,c.Printing));
        Assert.Equal(a.Clock(),b.Clock());
    }

    sealed class CutAfterCommit(IJournal inner) : IJournal
    {
        public Guid Device => inner.Device;
        public Dictionary<Guid, long> Clock() => inner.Clock();
        public IReadOnlyList<Change> ReadAfter(Dictionary<Guid,long> known, int limit) => inner.ReadAfter(known,limit);
        public void Acknowledge(Dictionary<Guid,long> known) => inner.Acknowledge(known);
        public void Apply(IReadOnlyList<Change> changes)
        {
            inner.Apply(changes);
            throw new IOException("Interruption simulée après COMMIT et avant accusé de réception");
        }
    }

    [Fact]
    public async Task DisconnectAfterCommitThenRestartAndResumeTwice()
    {
        using var temp = new Demo();
        using var first = Identity.Open(Identity.Create());
        using var second = Identity.Open(Identity.Create());
        var a = temp.Open("pc");
        var b = temp.Open("mobile");
        for (int i = 0; i < 67; i++) Demo.AddCopy(a);
        var win = new Session(a,first,true);
        Task Run(IJournal phone) => Connect(
            (s,t) => win.Exchange(s,Identity.Pin(second),t),
            (s,t) => new Session(phone,second,false).Exchange(s,Identity.Pin(first),t));
        await Assert.ThrowsAnyAsync<IOException>(() => Run(new CutAfterCommit(b)));
        Assert.Equal(64, b.Snapshot().Copies.Count);
        Assert.Null(a.Snapshot().LastSync);
        await Run(temp.Open("mobile"));
        await Run(temp.Open("mobile"));
        Assert.Equal(67,b.Snapshot().Copies.Count);
        Assert.Equal(0, a.Snapshot().Pending);
        Assert.Equal(a.Clock(), b.Clock());
    }

    static async Task Connect(Func<Stream, CancellationToken, Task> host, Func<Stream, CancellationToken, Task> client)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var mobile = new TcpClient();
        var incoming = listener.AcceptTcpClientAsync(deadline.Token);
        await mobile.ConnectAsync((IPEndPoint)listener.LocalEndpoint, deadline.Token);
        using var pc = await incoming;
        static async Task OnSocket(TcpClient socket, Func<Stream,CancellationToken,Task> run, CancellationToken ct)
        {
            using var stream = socket.GetStream();
            await run(stream, ct);
        }
        await Task.WhenAll(OnSocket(pc, host, deadline.Token), OnSocket(mobile, client, deadline.Token));
    }

    [Fact]
    public async Task ExistingPhoneReceivesRetirementAndPrintingOverTlsWithoutDuplicating()
    {
        using var files = new Demo();
        using var desktopKey = Identity.Open(Identity.Create());
        using var phoneKey = Identity.Open(Identity.Create());
        var desktop = files.Open("desktop");
        var phone = files.Open("mobile");
        var first = Demo.AddCopy(desktop);
        var shared = Demo.AddCopy(desktop);
        foreach (string name in new[] {"Alpha","Bravo"})
        {
            var plan = Demo.AddDeck(desktop,name);
            desktop.Record(new(ActionKind.Link,first,Deck:plan));
            desktop.Record(new(ActionKind.Link,shared,Deck:plan));
        }
        var host = new Session(desktop,desktopKey,true);
        var client = new Session(phone,phoneKey,false);
        Task Sync() => Connect((s,t) => host.Exchange(s,Identity.Pin(phoneKey),t),
            (s,t) => client.Exchange(s,Identity.Pin(desktopKey),t));
        await Sync();
        desktop.ForgetReceipt();
        var printing = new PrintRef(Guid.NewGuid(),"nonfoil");
        var newId = Guid.NewGuid();
        desktop.RecordBatch([new(ActionKind.RemoveCopy,first),
            new(ActionKind.AddPrinting,newId,"Synthetic Green","Boîte verte",SetCode:"LAB",Number:"007b",Printing:printing)]);
        await Sync();
        await Sync();
        Assert.Equal(0,desktop.Snapshot().Pending);
        var state = files.Open("mobile").Snapshot();
        Assert.Equal(2,state.Copies.Count);
        Assert.Equal(2,state.Decks.Count);
        Assert.Equal(2,state.Copies.Single(c => c.Id == shared).Decks.Count);
        var added = state.Copies.Single(c => c.Id == newId);
        Assert.Equal("Boîte verte",added.Latest.Name);
        Assert.Equal(printing,added.Printing);
        Assert.Empty(added.Decks);
    }

    [Fact]
    public async Task PairThenExchangeAcrossTwoIndependentDatabases()
    {
        using var temp = new Demo();
        using var pc = Identity.Open(Identity.Create());
        using var phone = Identity.Open(Identity.Create());
        var a = temp.Open("pc");
        var b = temp.Open("mobile");
        var copy = Demo.AddCopy(a);
        var win = new Session(a, pc, true);
        var android = new Session(b, phone, false);
        string? pinA=null, pinB=null, onPc=null, onPhone=null;
        await Connect(async (s,t) => pinB = await win.Pair(s, code => {onPc=code; return Task.FromResult(true);}, t),
            async (s,t) => pinA = await android.Pair(s, code => {onPhone=code; return Task.FromResult(true);}, t, Identity.Pin(pc)));
        Assert.Equal(onPc, onPhone);
        Assert.Equal(Identity.Pin(pc), pinA);
        Assert.Equal(Identity.Pin(phone), pinB);
        Assert.Empty(b.Snapshot().Copies);

        Task Sync() => Connect((s,t) => win.Exchange(s,pinB!,t), (s,t) => android.Exchange(s,pinA!,t));
        await Sync();
        Assert.Equal(copy, b.Snapshot().Copies.Single().Id);
        var alpha = Demo.AddDeck(b, "Alpha");
        var bravo = Demo.AddDeck(b, "Bravo");
        foreach (var deck in new[]{alpha,bravo}) b.Record(new(ActionKind.Link,copy,Deck:deck));
        b.Record(new(ActionKind.Move, copy, Deck:alpha));
        for(int i=0;i<70;i++) Demo.AddCopy(a);
        await Sync();
        var row = a.Snapshot().Copies.Single(c => c.Id == copy);
        Assert.Equal(Readiness.Retrieve, row.For(bravo));
        Assert.Equal(71, b.Snapshot().Copies.Count);
        a.Record(new(ActionKind.Move, copy, Deck:bravo));
        await Sync();
        await Sync();
        foreach(var db in new[]{a,b})
        {
            var final = db.Snapshot();
            Assert.NotNull(final.LastSync);
            Assert.Equal(0, final.Pending);
            row = final.Copies.Single(c => c.Id == copy);
            Assert.Equal(2, row.Decks.Count);
            Assert.Equal("Bravo", row.Latest.Name);
            Assert.Equal(Readiness.Retrieve,row.For(alpha));
        }
    }

    [Fact]
    public async Task UnknownCertificateOrRejectedInvitationTransfersNothing()
    {
        using var temp = new Demo();
        using var first = Identity.Open(Identity.Create());
        using var second = Identity.Open(Identity.Create());
        var a = temp.Open("pc");
        var b = temp.Open("other");
        Demo.AddCopy(a);
        var win = new Session(a, first, true);
        var remote = new Session(b, second, false);
        var rejected = await Record.ExceptionAsync(() => Connect(
            (s,t) => win.Pair(s,_=> Task.FromResult(false),t),
            (s,t) => remote.Pair(s,_=>Task.FromResult(true),t)));
        Assert.IsType<System.Security.Authentication.AuthenticationException>(rejected);
        var error = await Record.ExceptionAsync(() => Connect(
            (s,t) => win.Exchange(s,new string('A',64),t),
            (s,t) => remote.Exchange(s,Identity.Pin(first),t)));
        Assert.True(error is System.Security.Authentication.AuthenticationException or IOException, error?.ToString());
        Assert.Empty(b.Clock());
        Assert.Null(a.Snapshot().LastSync);
    }
}
