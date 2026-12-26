using DeckLab.Domain;
using static DeckLab.Client.Words;

namespace DeckLab.Client;

public sealed class CardCamera : View { }

public partial class MainPage
{
    CancellationTokenSource? scanSession;
#if ANDROID
    Task<ScanIndex>? scanIndex;
    DateTimeOffset? scanStamp;
    CardVision? vision;
    bool wasAwake;
    static async Task<CardVision> LoadVision()
    {
        using var source=await FileSystem.OpenAppPackageFileAsync("ons.rpl");
        using var reader=new StreamReader(source);
        using var buffer=new MemoryStream(Convert.FromBase64String(await reader.ReadToEndAsync()));
        return CardVision.Load(buffer);
    }
#endif
    Printing? scanCard;
    PrintKey[] alternatives = [];
    string finish = "";
    int scanQty, added;
    bool autoMatch;
    bool artMatch, symbolMatch;

    async void OpenScan(object? sender, EventArgs args)
    {
        if (writing || ScanPanel.IsVisible) return;
        if (edition == null) { OpenCatalog(sender,args); return; }
#if ANDROID
        if (await Permissions.CheckStatusAsync<Permissions.Camera>() != PermissionStatus.Granted)
        {
            if (!await DisplayAlertAsync(T("Scan"),T("CameraInfo"),T("Confirm"),T("Cancel"))) return;
            if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
            {
                await DisplayAlertAsync(T("Scan"),T("CameraDenied"),T("Ok"));
                return;
            }
        }
#else
        await Task.CompletedTask;
#endif
        added = 0;
        ScanPanel.IsVisible = true;
        RestartScan(sender,args);
    }

    void StopReading()
    {
#if ANDROID
        if (scanSession != null) DeviceDisplay.Current.KeepScreenOn = wasAwake;
#endif
        scanSession?.Cancel();
        scanSession = null;
#if ANDROID
        if (CameraHost.Content?.Handler is CardCameraHandler handler) handler.Stop();
#endif
        CameraHost.Content = null;
    }

    void CloseScan(object? sender,EventArgs e)
    {
        if (writing) return;
        StopReading();
        ScanPanel.IsVisible = false;
        ScanLocation.Text = "";
        ScanPhoto.Url = null;
#if ANDROID
        scanIndex = null;
#endif
        scanCard = null;
    }

    void ScanFallback(object? sender,EventArgs e)
    {
        if (writing) return;
        CloseScan(sender,e);
        OpenCatalog(sender,e);
    }

    void RestartScan(object? sender,EventArgs e)
    {
        if (writing) return;
        StopReading();
        scanCard = null;
        scanQty = 1;
        alternatives = [];
        artMatch = symbolMatch = false;
        ScanReview.IsVisible = ScanAccept.IsEnabled = false;
        CameraArea.IsVisible = true;
        ScanPhoto.Url = null;
        ScanHint.Text = T("ScanWait",added);
        StartReading();
    }

    async void StartReading()
    {
#if ANDROID
        if (scanSession != null || suspended || !ScanPanel.IsVisible) return;
        using var job = new CancellationTokenSource();
        scanSession = job;
        try
        {
            wasAwake=DeviceDisplay.Current.KeepScreenOn;
            DeviceDisplay.Current.KeepScreenOn=true;
            var camera = new CardCamera();
            CameraHost.Content = camera;
            if (scanIndex == null || scanStamp != edition?.AsOf || scanIndex.IsFaulted)
            {
                scanStamp = edition?.AsOf;
                scanIndex = Task.Run(catalog.BuildIndex);
            }
            for (int n=0; !camera.IsLoaded && n<100; n++) await Task.Delay(50,job.Token);
            job.Token.ThrowIfCancellationRequested();
            if (camera.Handler is not CardCameraHandler handler) throw new InvalidOperationException();
            handler.Start();
            vision ??= await Task.Run(LoadVision);
            job.Token.ThrowIfCancellationRequested();
            var index = await scanIndex.WaitAsync(job.Token);
            job.Token.ThrowIfCancellationRequested();
            ScanHint.Text = T("FrameCard",added);
            int empty = 0, stable = 0, attempts = 0;
            Guid last = Guid.Empty;
            while (!job.IsCancellationRequested)
            {
                await Task.Delay(470,job.Token);
                var reading = await handler.Read().WaitAsync(job.Token);
                job.Token.ThrowIfCancellationRequested();
                if (reading is not { } captured)
                {
                    if (++empty>15) throw new InvalidOperationException();
                    continue;
                }
                empty=0;
                var parsed=index.Read(captured.Text);
                var visual=parsed.Exact ? null : await Task.Run(()=>vision.Find(captured.Frame,job.Token),job.Token);
                job.Token.ThrowIfCancellationRequested();
                var match=index.Combine(parsed,visual);
                if (match.Matches.Length==0)
                {
                    last=Guid.Empty;
                    stable=0;
                    ScanHint.Text=T(++attempts%6<3 ? "ScanFocus" : "ScanLight",attempts);
                    continue;
                }
                var best = match.Matches[0];
                stable = last == best.Id ? stable+1 : 1;
                last = best.Id;
                if (!parsed.Exact && stable<2)
                {
                    ScanHint.Text=T("ScanChecking",best.Name);
                    continue;
                }
                var print = await Task.Run(() => catalog.GetPrint(best.Id));
                job.Token.ThrowIfCancellationRequested();
                if (print == null || print.Finishes.Length == 0) continue;
                alternatives = match.Matches;
                autoMatch = match.Exact;
                artMatch = visual is { ArtMatch:true } && visual.Id==best.Id;
                symbolMatch = artMatch && visual!.SymbolMatch;
                StopReading();
                ShowScan(print);
                return;
            }
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (scanSession != job) return;
            System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
            StopReading();
            ScanHint.Text = T("ScanError");
        }
#else
        await Task.CompletedTask;
#endif
    }

    void ShowScan(Printing card)
    {
        scanCard = card;
        finish = card.Finishes.Contains("nonfoil") ? "nonfoil" : card.Finishes[0];
        CameraArea.IsVisible = false;
        ScanReview.IsVisible = true;
        ScanPhoto.Url = card.Front;
        ScanTitle.Text = card.Name;
        ScanEdition.Text = $"{card.Code}  ·  {card.Number}  ·  {card.SetName}  ›";
        ScanAccept.IsEnabled = autoMatch || alternatives.Length == 1;
        RefreshScan();
    }

    void RefreshScan()
    {
        if (scanCard is not { } card || edition == null) return;
        ScanCount.Text = scanQty.ToString();
        var cents = card.Quote(edition,finish).CadCents;
        ScanFinish.Text = T(finish)+"  ·  "+(cents is long n ? Money(scanQty*n/100m) : "—");
        ScanHint.Text = T(symbolMatch ? "ScanSymbol" : artMatch && !ScanAccept.IsEnabled ? "ScanArt" :
            autoMatch ? "PrintRead" : ScanAccept.IsEnabled ? "CheckPrint" : "PickPrint",
            view.Copies.Count(c=>c.Market?.Card.Id == card.Id),added);
    }

    async void OtherEdition(object? sender,EventArgs e)
    {
        if (scanCard == null || writing) return;
        var options = alternatives;
        if (options.Length == 1)
        {
            var name = scanCard.Name;
            options = (await Task.Run(()=>catalog.Search(name,0,100))).Where(p=>p.Name==name)
                .Select(p=>new PrintKey(p.Id,p.Name,p.Code,p.Number)).ToArray();
        }
        if (options.Length == 0) { ScanFallback(sender,e); return; }
        var index = await SelectOption(T("ChooseEdition"),options.Select((p,i) =>
            $"{i+1}. {p.Code}  ·  {p.Number}  ·  {p.Name}").ToArray());
        if (index < 0) return;
        var print = await Task.Run(()=>catalog.GetPrint(options[index].Id));
        if (print == null || print.Finishes.Length == 0) return;
        artMatch = symbolMatch = autoMatch = false;
        ShowScan(print);
        ScanAccept.IsEnabled = true;
        RefreshScan();
    }

    async void OtherFinish(object? sender,EventArgs e)
    {
        if (scanCard is not { } card || writing) return;
        int index = await SelectOption(T("PickFinish"),card.Finishes.Select(f=>T(f)).ToArray());
        if (index >= 0) { finish=card.Finishes[index]; RefreshScan(); }
    }

    void LessScan(object? sender,EventArgs e) { scanQty = Math.Max(1,scanQty-1); RefreshScan(); }
    void MoreScan(object? sender,EventArgs e) { scanQty = Math.Min(99,scanQty+1); RefreshScan(); }

    async void SaveScan(object? sender,EventArgs e)
    {
        if (writing || scanCard is not { } card || !ScanAccept.IsEnabled || !ScanPanel.IsVisible) return;
        var location = ScanLocation.Text?.Trim();
        if (string.IsNullOrWhiteSpace(location))
        {
            if (Array.IndexOf(Boxes,card.Color) < 0) { ScanHint.Text=T("ScanPlace"); return; }
            location = T("Box"+card.Color);
        }
        var batch = Enumerable.Range(0,scanQty).Select(_ => new ActionData(ActionKind.AddPrinting,Guid.NewGuid(),
            card.Name,location,SetCode:card.Code,Number:card.Number,Printing:new(card.Id,finish))).ToArray();
        writing = true;
        ScanPanel.IsEnabled = false;
        try
        {
            await Task.Run(()=>inventory.RecordBatch(batch));
            added += batch.Length;
            scanCard = null;
            ScanAccept.IsEnabled = false;
            await Refresh();
        }
        catch (Exception ex) { Failure(ex,"Error"); ScanHint.Text = T("Error"); return; }
        finally { writing=false; ScanPanel.IsEnabled=true; }
        RestartScan(sender,e);
    }
}
