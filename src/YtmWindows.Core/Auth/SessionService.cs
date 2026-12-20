using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;

namespace YtmWindows.Core.Auth;

public interface ISessionStore
{
    CookieSession? Load();
    void Save(CookieSession session);
    void Delete();
}

/// <summary>Speichert die Cookies mit DPAPI verschlüsselt (nur für diesen Windows-Benutzer lesbar).</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSessionStore(string path) : ISessionStore
{
    private static readonly byte[] Entropy = "YTMusic.Session.v1"u8.ToArray();

    public CookieSession? Load()
    {
        try
        {
            if (!File.Exists(path)) return null;
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<CookieSession>(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException)
        {
            return null;
        }
    }

    public void Save(CookieSession session)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(session), Entropy, DataProtectionScope.CurrentUser);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, overwrite: true);
    }

    public void Delete()
    {
        if (File.Exists(path)) File.Delete(path);
    }
}

/// <summary>Hält die aktuelle Sitzung und speichert Änderungen.</summary>
public sealed class SessionService(ISessionStore store)
{
    private readonly Lock _gate = new();
    public CookieSession? Current { get; private set; }

    public event EventHandler? SignedOut;

    /// <summary>Holt eine frische Sitzung ohne Zutun des Nutzers (z. B. aus dem Anmeldebrowser); null = nicht möglich.</summary>
    public Func<Task<CookieSession?>>? Refresher { get; set; }

    private Task<bool>? _refreshing;
    private DateTimeOffset _lastFailure = DateTimeOffset.MinValue;

    /// <summary>
    /// Versucht, die abgelaufene Sitzung still zu erneuern. Gleichzeitige Aufrufer teilen sich einen Versuch;
    /// nach einem Fehlschlag wird eine Minute lang nicht erneut versucht.
    /// </summary>
    public Task<bool> TryRefreshAsync()
    {
        lock (_gate)
        {
            if (_refreshing is { } running) return running;
            if (Refresher is not { } refresher || DateTimeOffset.UtcNow - _lastFailure < TimeSpan.FromMinutes(1)) return Task.FromResult(false);
            return _refreshing = RunAsync(refresher);
        }
    }

    private async Task<bool> RunAsync(Func<Task<CookieSession?>> refresher)
    {
        await Task.Yield(); // _refreshing ist gesetzt, bevor der Versuch endet
        try
        {
            if (await refresher().ConfigureAwait(false) is { HasAuthCookies: true } fresh)
            {
                SignIn(fresh);
                return true;
            }
        }
        catch (Exception ex) { Log.Error("Sitzung konnte nicht erneuert werden", ex); }
        finally
        {
            lock (_gate) _refreshing = null;
        }
        lock (_gate) _lastFailure = DateTimeOffset.UtcNow;
        return false;
    }

    public CookieSession? Load() => Current = store.Load();

    public void SignIn(CookieSession session)
    {
        Current = session;
        store.Save(session);
    }

    public void SignOut(bool notify = true)
    {
        Current = null;
        store.Delete();
        if (notify) SignedOut?.Invoke(this, EventArgs.Empty);
    }

    public void ApplySetCookies(IEnumerable<string> headers)
    {
        lock (_gate)
        {
            if (Current is { } s && s.Apply(headers)) store.Save(s);
        }
    }
}
