using System.Globalization;
using System.Net;
using System.Text.Json;
using DeckLab.Domain;

namespace DeckLab.Persistence;

public sealed class BankOfCanada(HttpClient http) : IExchangeRates
{
    const string Endpoint = "https://www.bankofcanada.ca/valet/observations/FXUSDCAD/json?recent=1";
    public async Task<ExchangeRate> Latest(CancellationToken token)
    {
        using var data = JsonDocument.Parse(await http.GetByteArrayAsync(Endpoint, token));
        var item = data.RootElement.GetProperty("observations")[0];
        var date = DateOnly.ParseExact(item.GetProperty("d").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        decimal rate = decimal.Parse(item.GetProperty("FXUSDCAD").GetProperty("v").GetString()!,
            NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture);
        if (rate is <= 0 or > 100 || date > DateOnly.FromDateTime(DateTime.UtcNow))
            throw new InvalidDataException("Taux invalide.");
        return new(date,rate);
    }
}

public sealed class CatalogNetwork
{
    const string Manifest = "https://api.scryfall.com/bulk-data/default-cards";
    readonly HttpClient http;
    readonly IExchangeRates rates;
    readonly ScryfallStore store;
    readonly string folder;
    readonly SemaphoreSlim transfers = new(3);
    DateTimeOffset retryAfter;
    readonly SemaphoreSlim updating = new(1,1);

    public CatalogNetwork(ScryfallStore store, string folder, HttpClient? client = null, IExchangeRates? rates = null)
    {
        this.store = store;
        this.folder = folder;
        http = client ?? new HttpClient(new SocketsHttpHandler {
            AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(12)
        }) { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Replenish/0.4.0 (personal MTG catalog)");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json, application/gzip, image/jpeg, */*");
        this.rates = rates ?? new BankOfCanada(http);
    }

    public async Task<CatalogInfo> Update(CancellationToken token, IProgress<int>? progress = null)
    {
        await updating.WaitAsync(token);
        try
        {
            if (DateTimeOffset.UtcNow < retryAfter && store.Info() is { } cached) return cached;
            var result = await Fetch(token,progress);
            retryAfter = DateTimeOffset.UtcNow.AddSeconds(30);
            return result;
        }
        finally { updating.Release(); }
    }

    async Task<CatalogInfo> Fetch(CancellationToken token, IProgress<int>? progress)
    {

        using var json = JsonDocument.Parse(await http.GetByteArrayAsync(Manifest,token));
        var root = json.RootElement;
        var stamp = root.GetProperty("updated_at").GetDateTimeOffset();
        var source = new Uri(root.GetProperty("jsonl_download_uri").GetString()!);
        var size = root.GetProperty("compressed_size").GetInt64();
        if (source.Scheme != "https" || source.Host != "data.scryfall.io" || !source.IsDefaultPort ||
            !source.AbsolutePath.StartsWith("/default-cards/",StringComparison.Ordinal) ||
            size is <= 0 or > 300000000 || root.GetProperty("type").GetString() != "default_cards")
            throw new InvalidDataException();
        var current = store.Info();
        if (current != null && current.AsOf > stamp) return current;
        var rate = current?.Rate;
        try
        {
            var observed = await rates.Latest(token);
            if (rate == null || observed.Date >= rate.Date) rate = observed;
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is HttpRequestException or
            OperationCanceledException or JsonException or KeyNotFoundException or FormatException or
            InvalidDataException or IndexOutOfRangeException or InvalidOperationException) { }
        if (current?.AsOf == stamp) return store.UpdateRate(rate);
        var path = Path.Combine(folder,Guid.NewGuid().ToString("N")+".jsonl.gz");
        try
        {
            using var response = await http.GetAsync(source,HttpCompletionOption.ResponseHeadersRead,token);
            response.EnsureSuccessStatusCode();
            await using (var output = File.Create(path))
            {
                await response.Content.CopyToAsync(output,token);
                if (output.Length != size) throw new InvalidDataException("Taille inattendue.");
            }
            using var input = File.OpenRead(path);
            return store.Import(input,stamp,rate,token,progress);
        }
        finally { File.Delete(path); }
    }

    public static DateTimeOffset FileStamp(string fileName)
    {
        var name = Path.GetFileName(fileName);
        if (!DateTimeOffset.TryParseExact(name,"'default-cards-'yyyyMMddHHmmss'.jsonl.gz'",
            CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,out var stamp))
            throw new InvalidDataException("Nom de fichier invalide.");
        return stamp;
    }

    // Only public Scryfall JPEG URLs are accepted, including for imported archives.
    public async Task<string?> ImageFile(string? url, CancellationToken token)
    {
        if (!Uri.TryCreate(url,UriKind.Absolute,out var uri) || uri.Scheme != "https" ||
            uri.Host != "cards.scryfall.io" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            !uri.AbsolutePath.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase)) return null;
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url!)));
        var dir = Directory.CreateDirectory(Path.Combine(folder,"card-images")).FullName;
        var path = Path.Combine(dir,hash+".jpg");
        if (File.Exists(path)) return path;
        await transfers.WaitAsync(token);
        try
        {
            if (File.Exists(path)) return path;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(18));
            var bytes = await http.GetByteArrayAsync(uri,timeout.Token);
            if (bytes.Length is < 1000 or > 4000000 || bytes[0] != 255 || bytes[1] != 216) return null;
            var tmp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                await File.WriteAllBytesAsync(tmp,bytes,token);
                if (!File.Exists(path)) File.Move(tmp,path);
            }
            finally { File.Delete(tmp); }
            return path;
        }
        finally { transfers.Release(); }
    }
}
