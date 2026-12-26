using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace YtmWindows.Core.Remote;

/// <summary>
/// Connection to YouTube's lounge, where televisions and phones meet. This app joins as a screen of YouTube Music: commands
/// come in over a request that stays open, messages go out one after the other. Runs in the background until disposed and
/// joins again after errors. The protocol is not documented; the open source project yt-cast-receiver (MIT) showed how it works.
/// </summary>
public sealed class LoungeConnection : IAsyncDisposable
{
    private const string BaseUrl = "https://www.youtube.com/api/lounge/";
    private const string App = "ytcr";
    /// <summary>YouTube Music; "cl" would be YouTube. A screen only takes phones of the same theme.</summary>
    private const string Theme = "m";

    // "mlm" lets "repeat one" through, if the phone names it as well; without it YouTube keeps setLoopMode to itself
    private const string Capabilities = "dsp,mic,dpa,ntb,mus,mlm";

    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LastRetry = TimeSpan.FromMinutes(1);
    /// <summary>YouTube sends a sign of life about twice a minute; without one the network is gone, e.g. after standby.</summary>
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(100);
    private static readonly TimeSpan StableAfter = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan GoodbyeTimeout = TimeSpan.FromSeconds(1);

    private readonly HttpClient _http;
    private readonly ILoungeScreenStore _store;
    private readonly string _name;
    private readonly Action<IReadOnlyList<LoungeCommand>> _onCommands;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<IReadOnlyList<LoungeMessage>> _outbox = Channel.CreateUnbounded<IReadOnlyList<LoungeMessage>>();
    private readonly Task _loop;
    private TaskCompletionSource<Session> _session = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="onCommands">Called on a background thread, in order. Must not block.</param>
    public LoungeConnection(HttpClient http, ILoungeScreenStore store, string name,
        Action<IReadOnlyList<LoungeCommand>> onCommands, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _http = http;
        _store = store;
        _name = name;
        _onCommands = onCommands;
        _delay = delay ?? Task.Delay;
        Screen = store.Load();
        _loop = Task.Run(RunAsync);
    }

    public LoungeScreen Screen { get; private set; }

    public bool IsConnected { get; private set; }

    /// <summary>Raised on a background thread. After a new connection the phone has to be told everything again.</summary>
    public event Action<bool>? ConnectedChanged;

    /// <summary>Returns at once. Without a connection the messages are dropped: they would be outdated later.</summary>
    public void Send(params IReadOnlyList<LoungeMessage> messages)
    {
        if (IsConnected && messages.Count > 0) _outbox.Writer.TryWrite(messages);
    }

    /// <summary>A phone found this computer in the network and gave it a code; YouTube brings both together with it.</summary>
    public async Task PairAsync(string code, CancellationToken ct)
    {
        var session = await _session.Task.WaitAsync(ct).ConfigureAwait(false);
        using var answer = await PostAsync("pairing/register_pairing_code",
            [.. PairingFields(session), new("pairing_code", code)], ct).ConfigureAwait(false);
        answer.EnsureSuccessStatusCode();
    }

    /// <summary>Code to type into the phone ("Link with TV code"), for networks in which it does not find this computer.</summary>
    public async Task<string> GetCodeAsync(CancellationToken ct)
    {
        var session = await _session.Task.WaitAsync(ct).ConfigureAwait(false);
        using var answer = await PostAsync("pairing/get_pairing_code?ctx=pair",
            [.. PairingFields(session), new("lounge_token", session.Token), new("screenId", session.Screen.Id!)], ct).ConfigureAwait(false);
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).Trim();
    }

    private List<KeyValuePair<string, string>> PairingFields(Session session) =>
    [
        new("access_type", "permanent"), new("app", App), new("screen_id", session.Screen.Id!), new("screen_name", _name),
        new("device_id", session.Screen.DeviceId), .. SecretFields(session.Screen),
    ];

    private static KeyValuePair<string, string>[] SecretFields(LoungeScreen screen) => screen.Secret is null ? [] :
        [new("screenIdSecret", screen.Secret), new("enforce_screen_id_secret_validation", "true")];

    private async Task RunAsync()
    {
        var ct = _stop.Token;
        var retry = FirstRetry;
        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            try
            {
                await ServeAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                // The messages of HttpClient name the host at most, never the address with its token
                Log.Info($"Connection for the phone ended: {ex.GetType().Name}: {ex.Message}");
            }
            SetConnected(null);
            if (DateTime.UtcNow - started > StableAfter) retry = FirstRetry;
            try { await _delay(retry, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            retry = retry * 2 < LastRetry ? retry * 2 : LastRetry;
        }
    }

    /// <summary>One session, from joining until YouTube ends it or an error does.</summary>
    private async Task ServeAsync(CancellationToken ct)
    {
        var (screen, token) = await JoinAsync(ct).ConfigureAwait(false);
        var session = new Session(screen, token);
        var first = await BindAsync(session, ct).ConfigureAwait(false);
        while (_outbox.Reader.TryRead(out _)) { } // written for the previous session
        SetConnected(session);
        Log.Info("Ready for the phone");
        _onCommands(first);

        // The token lasts two weeks; a new session gets a new one
        using var end = CancellationTokenSource.CreateLinkedTokenSource(ct);
        end.CancelAfter(TimeSpan.FromDays(12));
        var listening = ListenAsync(session, end.Token);
        var sending = SendAllAsync(session, end.Token);
        var done = await Task.WhenAny(listening, sending).ConfigureAwait(false);
        await end.CancelAsync().ConfigureAwait(false);
        try { await Task.WhenAll(listening, sending).ConfigureAwait(false); }
        catch (Exception) when (done.Exception is not null || ct.IsCancellationRequested) { }
        catch (OperationCanceledException) { }
        await done.ConfigureAwait(false);
    }

    private async Task<(LoungeScreen Screen, string Token)> JoinAsync(CancellationToken ct)
    {
        // A saved screen that YouTube no longer knows is replaced
        if (Screen is { Id: not null, Secret: not null } known && await TokenAsync(known.Id, ct).ConfigureAwait(false) is { } saved)
            return (known, saved);

        using var answer = await _http.GetAsync(BaseUrl + "pairing/generate_screen_id?enable_screen_id_secret_generation=true", ct).ConfigureAwait(false);
        answer.EnsureSuccessStatusCode();
        var text = (await answer.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).Trim();
        if (text.StartsWith('{'))
        {
            using var doc = JsonDocument.Parse(text);
            Screen = Screen with { Id = doc.RootElement.GetProperty("screenId").GetString(), Secret = doc.RootElement.GetProperty("screenIdSecret").GetString() };
        }
        else Screen = Screen with { Id = text, Secret = null }; // the old form, not saved: YouTube Music does not follow it
        var token = await TokenAsync(Screen.Id!, ct).ConfigureAwait(false) ?? throw new InvalidDataException("No token for the new screen.");
        if (Screen.Secret is not null) _store.Save(Screen);
        return (Screen, token);
    }

    private async Task<string?> TokenAsync(string screenId, CancellationToken ct)
    {
        using var answer = await PostAsync("pairing/get_lounge_token_batch", [new("screen_ids", screenId)], ct).ConfigureAwait(false);
        if (answer.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return null;
        answer.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return doc.RootElement.TryGetProperty("screens", out var screens) && screens.GetArrayLength() > 0
            && screens[0].TryGetProperty("loungeToken", out var token) ? token.GetString() : null;
    }

    private async Task<List<LoungeCommand>> BindAsync(Session session, CancellationToken ct)
    {
        using var answer = await PostAsync(session.Address(_name, ("RID", session.NextRequest()), ("CVER", "1"), ("deviceInfo", DeviceInfo)),
            [new("count", "0")], ct).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.Forbidden)
        {
            // The secret does not fit (any more): start over with a new screen
            Screen = Screen with { Id = null, Secret = null };
        }
        answer.EnsureSuccessStatusCode();
        var commands = new LoungeReader().Read(await answer.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        foreach (var c in commands)
        {
            session.LastId = Math.Max(session.LastId, c.Id);
            // Both stand outside an object: [0, ["c", "<session>", "", 8]], [1, ["S", "<group>"]]
            if (c.Data.ValueKind != JsonValueKind.String) continue;
            if (c.Name == "c") session.Id = c.Data.GetString();
            else if (c.Name == "S") session.Group = c.Data.GetString();
        }
        if (session.Id is null || session.Group is null) throw new InvalidDataException("The lounge did not open a session.");
        return commands;
    }

    private async Task ListenAsync(Session session, CancellationToken ct)
    {
        var buffer = new char[4096];
        while (true)
        {
            var asked = DateTime.UtcNow;
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
            idle.CancelAfter(Silence);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get,
                    BaseUrl + session.Address(_name, ("RID", "rpc"), ("SID", session.Id!), ("CI", "0"), ("AID", $"{session.LastId}"),
                        ("gsessionid", session.Group!), ("TYPE", "xmlhttp")));
                using var answer = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false);
                answer.EnsureSuccessStatusCode(); // 400 or 404: the session is over
                using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false), Encoding.UTF8);
                var parser = new LoungeReader();
                while (await reader.ReadAsync(buffer, idle.Token).ConfigureAwait(false) is var n and > 0)
                {
                    idle.CancelAfter(Silence);
                    var commands = parser.Read(buffer.AsSpan(0, n));
                    commands.RemoveAll(c => c.Id <= session.LastId); // sent again after a break in the line
                    if (commands.Count == 0) continue;
                    session.LastId = commands[^1].Id;
                    if (commands.Any(c => c.Name != "noop")) _onCommands(commands);
                }
                // YouTube closes the request every few minutes; the next one goes on after the last command
                if (DateTime.UtcNow - asked < FirstRetry) await _delay(FirstRetry, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException("Nothing heard from the lounge.");
            }
        }
    }

    private async Task SendAllAsync(Session session, CancellationToken ct)
    {
        await foreach (var messages in _outbox.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            await SendAsync(session, messages, ct).ConfigureAwait(false);
    }

    private async Task SendAsync(Session session, IReadOnlyList<LoungeMessage> messages, CancellationToken ct)
    {
        using var answer = await PostAsync(session.Address(_name, ("RID", session.NextRequest()), ("SID", session.Id!), ("AID", $"{session.LastId}"),
            ("gsessionid", session.Group!)), LoungeMessage.ToForm(messages, session.Sent), ct).ConfigureAwait(false);
        answer.EnsureSuccessStatusCode();
        session.Sent += messages.Count;
    }

    private async Task<HttpResponseMessage> PostAsync(string address, IEnumerable<KeyValuePair<string, string>> fields, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(fields);
        return await _http.PostAsync(BaseUrl + address, content, ct).ConfigureAwait(false);
    }

    private void SetConnected(Session? session)
    {
        if (session is not null)
        {
            IsConnected = true;
            _session.TrySetResult(session);
        }
        else
        {
            if (!IsConnected) return;
            IsConnected = false;
            _session = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        ConnectedChanged?.Invoke(IsConnected);
    }

    /// <summary>Tells the phone that this screen is gone, then ends.</summary>
    public async ValueTask DisposeAsync()
    {
        var last = _session.Task is { IsCompletedSuccessfully: true } t ? t.Result : null;
        await _stop.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
        if (last is null) return;
        try
        {
            using var brief = new CancellationTokenSource(GoodbyeTimeout);
            await SendAsync(last, [new LoungeMessage("loungeScreenDisconnected")], brief.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }
    }

    private static readonly string DeviceInfo = JsonSerializer.Serialize(new
    {
        brand = "Generic",
        model = "SmartTV",
        year = 0,
        os = "Windows",
        osVersion = "10.0",
        chipset = "",
        clientName = "TVHTML5",
        dialAdditionalDataSupportLevel = "unsupported",
        mdxDialServerType = "MDX_DIAL_SERVER_TYPE_UNKNOWN",
    });

    private sealed class Session(LoungeScreen screen, string token)
    {
        private int _request = Random.Shared.Next(41000, 50000);

        public LoungeScreen Screen { get; } = screen;
        public string Token { get; } = token;
        public string? Id { get; set; }
        public string? Group { get; set; }
        /// <summary>Last command received; YouTube then forgets the ones up to it.</summary>
        public int LastId { get; set; } = -1;
        public int Sent { get; set; }

        public string NextRequest() => $"{_request++}";

        public string Address(string name, params (string Key, string Value)[] more)
        {
            (string Key, string Value)[] all =
            [
                ("device", "LOUNGE_SCREEN"), ("id", Screen.DeviceId), ("obfuscatedGaiaId", ""), ("name", name), ("app", App),
                ("theme", Theme), ("capabilities", Capabilities), ("cst", Theme), ("mdxVersion", "2"), ("loungeIdToken", Token),
                ("VER", "8"), ("v", "2"), ("t", "1"), ("zx", Guid.NewGuid().ToString("N")[..12]),
                .. SecretFields(Screen).Select(f => (f.Key, f.Value)), .. more,
            ];
            return "bc/bind?" + string.Join('&', all.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        }
    }
}
