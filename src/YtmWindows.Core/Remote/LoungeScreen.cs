using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;

namespace YtmWindows.Core.Remote;

/// <summary>
/// What this app is to YouTube: an anonymous screen, not tied to the account. YouTube wants <see cref="Secret"/> with every
/// request since December 2026; without it the phone connects but shows nothing.
/// </summary>
public sealed record LoungeScreen(string DeviceId, string? Id = null, string? Secret = null)
{
    public static LoungeScreen New() => new(Guid.NewGuid().ToString());
}

/// <summary>Keeps the screen, so that a phone finds the same one after a restart.</summary>
public interface ILoungeScreenStore
{
    LoungeScreen Load();
    void Save(LoungeScreen screen);
}

/// <summary>A file, encrypted for the Windows user: whoever has the secret can pose as this screen.</summary>
[SupportedOSPlatform("windows")]
public sealed class LoungeScreenStore(string path) : ILoungeScreenStore
{
    public LoungeScreen Load()
    {
        try
        {
            if (File.Exists(path)
                && JsonSerializer.Deserialize<LoungeScreen>(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser)) is { DeviceId.Length: > 0 } screen)
                return screen;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            Log.Error("Could not read the screen for the phone, making a new one", ex);
        }
        return LoungeScreen.New();
    }

    public void Save(LoungeScreen screen)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(screen), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Log.Error("Could not save the screen for the phone", ex);
        }
    }
}
