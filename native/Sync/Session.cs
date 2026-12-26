using System.Buffers.Binary;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DeckLab.Domain;

namespace DeckLab.Sync;

public static class Identity
{
    public static byte[] Create()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN=DeckLab-{Guid.NewGuid():N}", key,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddYears(5));
        return certificate.Export(X509ContentType.Pkcs12);
    }

    public static X509Certificate2 Open(byte[] pfx) => X509CertificateLoader.LoadPkcs12(pfx, null);
    public static string Pin(X509Certificate certificate) => certificate.GetCertHashString(HashAlgorithmName.SHA256);
}

// One TLS connection per operation. Enrollment never exchanges inventory.
// During enrollment the two owners must compare both certificate fingerprints out of band.
public sealed class Session(IJournal journal, X509Certificate2 identity, bool server)
{
    public const int Protocol = 1;
    const int BatchSize = 64;
    const int MaxFrame = 1_048_576;
    sealed record Hello(int Version, bool Pairing, Guid Device);
    sealed record Batch(Change[] Entries);

    public async Task<string> Pair(Stream stream, Func<string,Task<bool>> confirm,
        CancellationToken token, string? expectedServer = null)
    {
        using var tls = await Authenticate(stream, expectedServer, true, token);
        await Negotiate(tls, true, token);
        string remote = Identity.Pin(tls.RemoteCertificate!);
        string local = Identity.Pin(identity);
        string code = server ? $"{local[..16]} · {remote[..16]}" : $"{remote[..16]} · {local[..16]}";
        bool approved = await confirm(code).WaitAsync(token);
        await Send(tls, approved, token);
        if (!await Receive<bool>(tls, token) || !approved)
            throw new AuthenticationException("Appairage refusé.");
        return remote;
    }

    public async Task Exchange(Stream stream, string trustedPeer, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trustedPeer);
        using var tls = await Authenticate(stream, trustedPeer, false, token);
        await Negotiate(tls, false, token);
        // Strict turns avoid a deadlock even when both journals exceed the socket buffer.
        Dictionary<Guid,long> peerClock;
        if (server)
        {
            await Pull(tls, token);
            peerClock = await Push(tls, token);
        }
        else
        {
            peerClock = await Push(tls, token);
            await Pull(tls, token);
        }
        await Send(tls, true, token);
        if (!await Receive<bool>(tls, token)) throw new InvalidDataException();
        journal.Acknowledge(peerClock);
    }

    async Task<SslStream> Authenticate(Stream stream, string? pin, bool enrollment, CancellationToken ct)
    {
        var tls = new SslStream(stream, leaveInnerStreamOpen:true);
        bool Verify(object sender, X509Certificate? cert, X509Chain? chain, SslPolicyErrors errors)
        {
            if (cert is not X509Certificate2 remote || DateTime.UtcNow < remote.NotBefore.ToUniversalTime()
                || DateTime.UtcNow > remote.NotAfter.ToUniversalTime()) return false;
            var presented = Identity.Pin(cert);
            if (presented == Identity.Pin(identity)) return false;
            // Private self-signed certificates. Only enrollment can accept an unpinned key,
            // with explicit confirmation on both devices before saving any peer identity.
            return pin is null ? enrollment : presented == pin;
        }
        try
        {
            if (server)
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = identity, ClientCertificateRequired = true,
                    RemoteCertificateValidationCallback = Verify,
                    AllowTlsResume = false, EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
                }, ct);
            else
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "decklab.local", ClientCertificates = [identity],
                    LocalCertificateSelectionCallback = (_,_,_,_,_) => identity,
                    RemoteCertificateValidationCallback = Verify,
                    AllowTlsResume = false, EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
                }, ct);
            if (!tls.IsMutuallyAuthenticated || !tls.IsEncrypted || tls.RemoteCertificate is null ||
                (pin is not null && Identity.Pin(tls.RemoteCertificate) != pin))
                throw new AuthenticationException();
            return tls;
        }
        catch { tls.Dispose(); throw; }
    }

    async Task Negotiate(Stream stream, bool pairing, CancellationToken ct)
    {
        await Send(stream, new Hello(Protocol, pairing, journal.Device), ct);
        var peer = await Receive<Hello>(stream, ct);
        if (peer.Version != Protocol || peer.Pairing != pairing || peer.Device == journal.Device ||
            peer.Device == Guid.Empty)
            throw new InvalidDataException("Version, mode ou identifiant incompatible.");
    }

    async Task<Dictionary<Guid,long>> Push(Stream stream, CancellationToken ct)
    {
        while (true)
        {
            var cursor = await Receive<Dictionary<Guid,long>>(stream, ct);
            if (cursor.Count > 256 || cursor.Values.Any(n => n < 0)) throw new InvalidDataException();
            var rows = journal.ReadAfter(cursor, BatchSize);
            // A full imported list is one atomic event. Keep it within a single bounded frame.
            int index = rows.ToList().FindIndex(c => c.Data.Kind == ActionKind.ImportDeck);
            int count = index < 0 ? rows.Count : Math.Max(1,index);
            await Send(stream, new Batch(rows.Take(count).ToArray()), ct);
            if (rows.Count == 0) return cursor;
        }
    }

    async Task Pull(Stream stream, CancellationToken ct)
    {
        while (true)
        {
            await Send(stream, journal.Clock(), ct);
            var batch = await Receive<Batch>(stream, ct);
            if (batch.Entries is null || batch.Entries.Length > BatchSize || batch.Entries.Any(c => c is null))
                throw new InvalidDataException();
            if (batch.Entries.Length == 0) return;
            journal.Apply(batch.Entries);
        }
    }

    static async Task Send<T>(Stream transport, T message, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        if (bytes.Length > MaxFrame) throw new InvalidDataException();
        byte[] size = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, bytes.Length);
        await transport.WriteAsync(size, ct);
        await transport.WriteAsync(bytes, ct);
    }

    static async Task<T> Receive<T>(Stream transport, CancellationToken ct)
    {
        var size = new byte[4];
        await transport.ReadExactlyAsync(size, ct);
        int length = BinaryPrimitives.ReadInt32BigEndian(size);
        if (length is < 1 or > MaxFrame) throw new InvalidDataException();
        var bytes = new byte[length];
        await transport.ReadExactlyAsync(bytes, ct);
        return JsonSerializer.Deserialize<T>(bytes) ?? throw new InvalidDataException();
    }
}
