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

/// <summary>Stores the cookies encrypted with DPAPI (only readable for this Windows user).</summary>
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

/// <summary>Holds the current session and saves changes.</summary>
public sealed class SessionService(ISessionStore store)
{
    private readonly Lock _gate = new();
    public CookieSession? Current { get; private set; }

    public event EventHandler? SignedOut;

    /// <summary>Gets a fresh session without the user's help (e.g. from the sign-in browser); null = not possible.</summary>
    public Func<Task<CookieSession?>>? Refresher { get; set; }

    private Task<bool>? _refreshing;
    /// <summary>Goes up with every sign-out, so that an attempt from before it does not sign in again.</summary>
    private int _signOuts;
    private DateTimeOffset _lastFailure = DateTimeOffset.MinValue;

    /// <summary>
    /// Tries to renew the expired session silently. Simultaneous callers share one attempt;
    /// after a failure there is no new attempt for a minute.
    /// </summary>
    public Task<bool> TryRefreshAsync()
    {
        lock (_gate)
        {
            if (Current is null) return Task.FromResult(false); // signed out: only the user signs in again
            if (_refreshing is { } running) return running;
            if (Refresher is not { } refresher || DateTimeOffset.UtcNow - _lastFailure < TimeSpan.FromMinutes(1)) return Task.FromResult(false);
            return _refreshing = RunAsync(refresher, _signOuts);
        }
    }

    private async Task<bool> RunAsync(Func<Task<CookieSession?>> refresher, int signOuts)
    {
        await Task.Yield(); // _refreshing is set before the attempt ends
        try
        {
            if (await refresher().ConfigureAwait(false) is { HasAuthCookies: true } fresh)
            {
                lock (_gate)
                {
                    if (signOuts != _signOuts) return false;
                    SignIn(fresh);
                }
                return true;
            }
        }
        catch (Exception ex) { Log.Error("Could not renew session", ex); }
        finally
        {
            lock (_gate) _refreshing = null;
        }
        lock (_gate) _lastFailure = DateTimeOffset.UtcNow;
        return false;
    }

    /// <summary>The fresh session was refused as well: wait before the next attempt, as after one that failed.</summary>
    public void RenewalWasUseless()
    {
        lock (_gate) _lastFailure = DateTimeOffset.UtcNow;
    }

    public CookieSession? Load() => Current = store.Load();

    public void SignIn(CookieSession session)
    {
        lock (_gate)
        {
            Current = session;
            store.Save(session);
        }
    }

    public void SignOut(bool notify = true)
    {
        lock (_gate) // an answer that is just coming in would save its cookies again
        {
            _signOuts++;
            Current = null;
            store.Delete();
        }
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
