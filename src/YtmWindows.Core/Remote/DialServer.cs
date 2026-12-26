using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security;
using System.Text;

namespace YtmWindows.Core.Remote;

/// <summary>
/// Makes this computer show up in the cast menu of phones in the same network, with DIAL: they ask around by multicast, are
/// told an address and leave a pairing code there. Everything after that goes through <see cref="LoungeConnection"/>.
/// Only answers private addresses and turns away web pages, which could otherwise hand in a code of their own.
/// </summary>
public sealed class DialServer : IAsyncDisposable
{
    public const string Service = "urn:dial-multiscreen-org:service:dial:1";
    private const string AppPath = "/apps/YouTube";
    private const int MaxHeader = 8192, MaxBody = 4096, MaxAtOnce = 16;
    private static readonly IPAddress Group = IPAddress.Parse("239.255.255.250");
    private const int GroupPort = 1900;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private readonly string _name, _id;
    private readonly Func<string, CancellationToken, Task> _onCode;
    private readonly bool _localOnly;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _slots = new(MaxAtOnce, MaxAtOnce);
    private TcpListener? _listener;
    private Socket? _search;
    private readonly HashSet<int> _joined = [];
    private Task _running = Task.CompletedTask;

    /// <param name="id">Stays the same over restarts, so that phones recognise the computer.</param>
    /// <param name="onCode">Pairs with the phone that left this code.</param>
    /// <param name="localOnly">For tests: stay on 127.0.0.1, so that the firewall does not ask.</param>
    public DialServer(string name, string id, Func<string, CancellationToken, Task> onCode, bool localOnly = false)
    {
        _name = name;
        _id = id;
        _onCode = onCode;
        _localOnly = localOnly;
    }

    public int Port => ((IPEndPoint)_listener!.LocalEndpoint).Port;

    /// <exception cref="SocketException">The network does not allow it.</exception>
    public void Start()
    {
        var address = _localOnly ? IPAddress.Loopback : IPAddress.Any;
        _listener = new TcpListener(address, 0);
        _listener.Start();
        _running = Task.Run(ServeAsync);

        _search = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        // Windows itself listens on this port as well
        _search.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _search.Bind(new IPEndPoint(address, GroupPort));
        if (_localOnly) _search.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group, address));
        else
        {
            JoinNetworks();
            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        }
        _running = Task.WhenAll(_running, Task.Run(AnswerSearchesAsync));
    }

    private void OnNetworkChanged(object? sender, EventArgs e) => JoinNetworks();

    /// <summary>Multicast has to be asked for on every network card, also on one that comes later (Wi-Fi after standby).</summary>
    private void JoinNetworks()
    {
        lock (_joined)
        {
            var present = new HashSet<int>();
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (card.OperationalStatus != OperationalStatus.Up || !card.SupportsMulticast || card.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (!card.Supports(NetworkInterfaceComponent.IPv4)) continue; // Windows lists a dozen hidden ones
                try
                {
                    var index = card.GetIPProperties().GetIPv4Properties().Index;
                    present.Add(index);
                    if (_joined.Contains(index)) continue;
                    _search?.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group, index));
                    _joined.Add(index);
                }
                catch (Exception ex) when (ex is SocketException or NetworkInformationException or ObjectDisposedException)
                {
                    Log.Info($"No phone search on {card.NetworkInterfaceType}: {ex.Message}");
                }
            }
            _joined.IntersectWith(present); // Windows ends the membership with the card
        }
    }

    private async Task AnswerSearchesAsync()
    {
        var ct = _stop.Token;
        var buffer = new byte[2048];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var got = await _search!.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), ct).ConfigureAwait(false);
                var from = (IPEndPoint)got.RemoteEndPoint;
                if (!IsPrivate(from.Address) || !IsSearch(Encoding.ASCII.GetString(buffer, 0, got.ReceivedBytes))) continue;
                var answer = SearchAnswer(LocalAddressFor(from), Port, _id);
                await _search.SendToAsync(Encoding.ASCII.GetBytes(answer), SocketFlags.None, from, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { await Task.Delay(100, CancellationToken.None).ConfigureAwait(false); } // e.g. the asking phone is gone
        }
    }

    /// <summary>The address of this computer in the network of the phone.</summary>
    private static IPAddress LocalAddressFor(IPEndPoint remote)
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        probe.Connect(remote); // sends nothing, only picks the way
        return ((IPEndPoint)probe.LocalEndPoint!).Address;
    }

    internal static bool IsSearch(string request)
    {
        if (!request.StartsWith("M-SEARCH ", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var line in request.Split('\n'))
            if (line.StartsWith("ST:", StringComparison.OrdinalIgnoreCase))
                return line[3..].Trim() is Service or "ssdp:all";
        return false;
    }

    internal static string SearchAnswer(IPAddress address, int port, string id) =>
        $"HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=1800\r\nEXT:\r\nLOCATION: http://{address}:{port}/dd.xml\r\n" +
        $"SERVER: Windows/10.0 UPnP/1.1 ytm-windows/1.0\r\nST: {Service}\r\nUSN: uuid:{id}::{Service}\r\n\r\n";

    /// <summary>Home networks, link-local addresses and this computer.</summary>
    internal static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    private async Task ServeAsync()
    {
        var ct = _stop.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await _slots.WaitAsync(ct).ConfigureAwait(false);
                TcpClient client;
                try { client = await _listener!.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
                catch { _slots.Release(); throw; }
                _ = ServeOneAsync(client, ct);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { await Task.Delay(100, CancellationToken.None).ConfigureAwait(false); }
        }
    }

    private async Task ServeOneAsync(TcpClient client, CancellationToken stop)
    {
        try
        {
            using (client)
            {
                if (client.Client.RemoteEndPoint is not IPEndPoint from || !IsPrivate(from.Address)) return;
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(RequestTimeout);
                var stream = client.GetStream();
                if (await ReadAsync(stream, limit.Token).ConfigureAwait(false) is not { } request) return;
                var address = ((IPEndPoint)client.Client.LocalEndPoint!).Address;
                var answer = await AnswerAsync(request, $"http://{address}:{Port}", limit.Token).ConfigureAwait(false);
                await stream.WriteAsync(Encoding.UTF8.GetBytes(answer), limit.Token).ConfigureAwait(false);
                client.Client.Shutdown(SocketShutdown.Send);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { } // the phone hung up
        catch (Exception ex) { Log.Error("Could not answer a phone", ex); }
        finally { _slots.Release(); }
    }

    internal sealed record Request(string Method, string Path, Dictionary<string, string> Headers, string Body);

    private static async Task<Request?> ReadAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[MaxHeader + MaxBody];
        int length = 0, end;
        while ((end = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (length >= MaxHeader) return null;
            var n = await stream.ReadAsync(buffer.AsMemory(length, MaxHeader - length), ct).ConfigureAwait(false);
            if (n == 0) return null;
            length += n;
        }
        var lines = Encoding.ASCII.GetString(buffer, 0, end).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
            if (line.IndexOf(':') is var colon and > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();

        var size = headers.TryGetValue("Content-Length", out var text) && int.TryParse(text, out var parsed) ? parsed : 0;
        if (size is < 0 or > MaxBody) return null;
        var body = end + 4;
        while (length < body + size)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(length, body + size - length), ct).ConfigureAwait(false);
            if (n == 0) return null;
            length += n;
        }
        return new Request(first[0], first[1].Split('?')[0], headers, Encoding.UTF8.GetString(buffer, body, size));
    }

    private async Task<string> AnswerAsync(Request request, string self, CancellationToken ct)
    {
        if (!IsAllowed(request.Headers)) return Answer("403 Forbidden");
        switch (request.Method, request.Path.TrimEnd('/'))
        {
            case ("GET", "/dd.xml"):
                return Answer("200 OK", Description(), $"Application-URL: {self}/apps/");
            case ("GET", AppPath):
                return Answer("200 OK", AppState);
            case ("POST", AppPath):
                if (CodeFrom(request.Body) is not { } code)
                {
                    Log.Info("A phone called without YouTube Music");
                    return Answer("503 Service Unavailable");
                }
                try { await _onCode(code, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
                {
                    Log.Info($"Could not pair with the phone: {ex.GetType().Name}: {ex.Message}");
                    return Answer("503 Service Unavailable");
                }
                Log.Info("A phone has found this computer");
                return Answer("201 Created", "", $"LOCATION: {self}{AppPath}/run");
            default:
                return Answer("404 Not Found");
        }
    }

    /// <summary>
    /// Browsers name the page a request comes from; apps send nothing, or their package. The host has to be an address,
    /// because a page can point a name of its own at this computer.
    /// </summary>
    internal static bool IsAllowed(Dictionary<string, string> headers)
    {
        if (headers.TryGetValue("Origin", out var origin) && !origin.StartsWith("package:", StringComparison.OrdinalIgnoreCase)
            && origin is not ("https://www.youtube.com" or "https://music.youtube.com")) return false;
        return !headers.TryGetValue("Host", out var host) || IPAddress.TryParse(host.Split(':')[0], out _);
    }

    /// <summary>The code of YouTube Music; null for the YouTube app, whose phones cannot join this screen.</summary>
    internal static string? CodeFrom(string body)
    {
        string? code = null, theme = null, topic = null;
        foreach (var pair in body.Split('&'))
        {
            if (pair.IndexOf('=') is not (var at and > 0)) continue;
            var value = WebUtility.UrlDecode(pair[(at + 1)..]);
            switch (pair[..at])
            {
                case "pairingCode": code = value; break;
                case "theme": theme = value; break;
                case "topic": topic = value; break;
            }
        }
        // Since December 2026 YouTube Music sends the theme of YouTube and names itself in the topic
        return code is { Length: > 0 } && (theme == "m" || topic == "music") ? code : null;
    }

    private string Description() => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <root xmlns="urn:schemas-upnp-org:device-1-0"><specVersion><major>1</major><minor>0</minor></specVersion><device><deviceType>urn:dial-multiscreen-org:device:dial:1</deviceType><friendlyName>{SecurityElement.Escape(_name)}</friendlyName><manufacturer>Generic</manufacturer><modelName>SmartTV</modelName><UDN>uuid:{_id}</UDN></device></root>
        """;

    private const string AppState = """
        <?xml version="1.0" encoding="UTF-8"?>
        <service xmlns="urn:dial-multiscreen-org:schemas:dial" dialVer="1.7"><name>YouTube</name><options allowStop="false"/><state>running</state><link rel="run" href="run"/></service>
        """;

    private static string Answer(string status, string body = "", string? header = null) =>
        $"HTTP/1.1 {status}\r\nContent-Type: text/xml; charset=\"utf-8\"\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n" +
        (header is null ? "" : header + "\r\n") + "Connection: close\r\n\r\n" + body;

    public async ValueTask DisposeAsync()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener?.Stop();
        _search?.Dispose();
        await _running.ConfigureAwait(false);
    }
}
