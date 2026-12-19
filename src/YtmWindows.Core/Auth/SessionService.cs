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
