using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using DeckLab.Domain;
using DeckLab.Sync;
using QRCoder;
using System.Runtime.InteropServices;

namespace DeckLab.Client;

// Only this adapter knows about the key store, the operating system and the network UI.
internal sealed class LocalLink(IInventory inventory)
{
    const int Port = 48731;
    const string Key = "decklab.identity.1", Trusted = "decklab.peer.1";
    public string? Peer { get; private set; }
    public string Host => Preferences.Default.Get("last.host", "");

    public async Task Initialize() => Peer = await SecureStorage.Default.GetAsync(Trusted);

    public void Forget()
    {
        SecureStorage.Default.Remove(Trusted);
        Peer = null;
        Preferences.Default.Remove("last.host");
        inventory.ForgetReceipt();
    }

    static bool Private(IPAddress address)
    {
        byte[] b = address.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || b[0] == 192 && b[1] == 168 ||
            b[0] == 172 && b[1] is >= 16 and <= 31);
    }

#if WINDOWS
    // netlistmgr.h, INetworkConnection (dual). GetAdapterId returns a GUID,
    // which cannot be marshalled as a dynamic IDispatch result on Windows.
    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface INetworkConnection
    {
        [return: MarshalAs(UnmanagedType.Interface)] object GetNetwork();
        [return: MarshalAs(UnmanagedType.VariantBool)] bool GetInternet();
        [return: MarshalAs(UnmanagedType.VariantBool)] bool GetConnected();
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
    }

    static IPAddress? PrivateAdapter()
    {
        // Windows Network List Manager. Fail closed on public, unknown or disconnected networks.
        var type = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"), true)!;
        dynamic manager = Activator.CreateInstance(type)!;
        foreach (INetworkConnection connection in manager.GetNetworkConnections())
        {
            dynamic network = connection.GetNetwork();
            if ((int)network.GetCategory() != 1) continue;
            Guid id = connection.GetAdapterId();
            var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
                n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet &&
                Guid.TryParse(n.Id, out var adapter) && adapter == id);
            var ip = nic?.GetIPProperties().UnicastAddresses.FirstOrDefault(a => Private(a.Address));
            if (ip != null) return ip.Address;
        }
        return null;
    }
#endif
    public async Task Run(bool pairing, string target, Action<string,byte[]?> ready,
        Func<string,Task<bool>> confirm, CancellationToken token)
    {
        if (pairing == (Peer != null)) throw new InvalidOperationException();
        var saved = await SecureStorage.Default.GetAsync(Key);
        if (saved == null)
        {
            if (Peer != null) throw new InvalidOperationException("Une nouvelle association est requise.");
            saved = Convert.ToBase64String(await Task.Run(Identity.Create, token));
            await SecureStorage.Default.SetAsync(Key, saved);
        }
        using var certificate = Identity.Open(Convert.FromBase64String(saved));
        using var socket = await Connect(target, pairing, Identity.Pin(certificate), ready, token);
        using var stream = socket.GetStream();
        var session = new Session(inventory, certificate, OperatingSystem.IsWindows());
        if (pairing)
        {
            string? expected = OperatingSystem.IsAndroid() ? target.Split('#').ElementAtOrDefault(1) : null;
            var pin = await session.Pair(stream, confirm, token, expected);
            token.ThrowIfCancellationRequested();
            await SecureStorage.Default.SetAsync(Trusted, pin);
            Peer = pin;
            inventory.ForgetReceipt();
        }
        else
            await Task.Run(() => session.Exchange(stream, Peer!, token), token);
#if ANDROID
        Preferences.Default.Set("last.host", target.Split('#')[0]);
#endif
    }

    static async Task<TcpClient> Connect(string target, bool pairing, string fingerprint,
        Action<string,byte[]?> ready, CancellationToken ct)
    {
#if WINDOWS
        var local = PrivateAdapter() ?? throw new InvalidOperationException("private");
        using var listener = new TcpListener(local, Port);
        listener.Start(1);
        ready(local.ToString(), pairing ? PngByteQRCodeHelper.GetQRCode(
            local + "#" + fingerprint, QRCodeGenerator.ECCLevel.M, 5) : null);
        var connection = await listener.AcceptTcpClientAsync(ct);
        try
        {
            if (connection.Client.RemoteEndPoint is not IPEndPoint endpoint || !Private(endpoint.Address)
                || !local.Equals(PrivateAdapter())) throw new InvalidOperationException("private");
            return connection;
        }
        catch { connection.Dispose(); throw; }
#elif ANDROID
        if (!Connectivity.Current.ConnectionProfiles.Contains(ConnectionProfile.WiFi))
            throw new InvalidOperationException("wifi");
        if (OperatingSystem.IsAndroidVersionAtLeast(37) &&
            await Permissions.RequestAsync<LocalNetworkPermission>() != PermissionStatus.Granted)
            throw new InvalidOperationException("permission");
        if (!IPAddress.TryParse(target.Split('#')[0], out var address) || !Private(address))
            throw new InvalidOperationException("ip");
        ready(address.ToString(), null);
        var connection = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            await connection.ConnectAsync(address, Port, ct);
            return connection;
        }
        catch { connection.Dispose(); throw; }
#endif
    }
}
