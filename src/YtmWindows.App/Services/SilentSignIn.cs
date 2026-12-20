using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using YtmWindows.Core;
using YtmWindows.Core.Auth;

namespace YtmWindows.App.Services;

/// <summary>
/// Erneuert die Sitzung ohne Anmeldebildschirm: ein unsichtbarer Anmeldebrowser (derselbe Profilordner wie die
/// Anmeldeseite) durchläuft den Google-Anmeldeweg; ist das Google-Konto dort noch angemeldet, liefert er frische Cookies.
/// </summary>
public static class SilentSignIn
{
    // Derselbe Weg wie der Anmelden-Knopf auf music.youtube.com (siehe LoginPage)
    public const string LoginUrl =
        "https://accounts.google.com/ServiceLogin?ltmpl=music&service=youtube&passive=true" +
        "&continue=https%3A%2F%2Fwww.youtube.com%2Fsignin%3Faction_handle_signin%3Dtrue%26app%3Ddesktop" +
        "%26next%3Dhttps%253A%252F%252Fmusic.youtube.com%252F";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public static CookieSession ToSession(IEnumerable<CoreWebView2Cookie> cookies) => new()
    {
        Cookies = cookies.Select(c => new SessionCookie(
            c.Name, c.Value, c.Domain, c.Path,
            c.IsSession ? null : DateTimeOffset.FromUnixTimeMilliseconds((long)(c.Expires * 1000)),
            c.IsSecure, c.IsHttpOnly)).ToList(),
    };

    /// <summary>Läuft auf dem Oberflächen-Thread; null, wenn das Google-Konto im Browser nicht mehr angemeldet ist.</summary>
    public static Task<CookieSession?> RunAsync(DispatcherQueue ui, Func<Panel?> host)
    {
        var tcs = new TaskCompletionSource<CookieSession?>();
        if (!ui.TryEnqueue(async () =>
        {
            try { tcs.SetResult(await RunOnUiAsync(host())); }
            catch (Exception ex) { Log.Error("Stille Anmeldung fehlgeschlagen", ex); tcs.SetResult(null); }
        })) tcs.SetResult(null);
        return tcs.Task;
    }

    private static async Task<CookieSession?> RunOnUiAsync(Panel? host)
    {
        if (host is null) return null;
        var web = new WebView2 { Width = 2, Height = 2, Opacity = 0, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        host.Children.Add(web);
        try
        {
            await web.EnsureCoreWebView2Async();
            var done = new TaskCompletionSource<CookieSession?>();
            web.CoreWebView2.NavigationCompleted += async (sender, _) =>
            {
                if (!Uri.TryCreate(sender.Source, UriKind.Absolute, out var uri)
                    || !uri.Host.Equals("music.youtube.com", StringComparison.OrdinalIgnoreCase)) return;
                var session = ToSession(await sender.CookieManager.GetCookiesAsync("https://music.youtube.com"));
                if (session.HasAuthCookies) done.TrySetResult(session);
            };
            web.CoreWebView2.Navigate(LoginUrl);
            var finished = await Task.WhenAny(done.Task, Task.Delay(Timeout));
            return finished == done.Task ? done.Task.Result : null;
        }
        finally
        {
            host.Children.Remove(web);
            web.Close();
        }
    }
}
