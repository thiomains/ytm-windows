using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Web.WebView2.Core;
using YtmWindows.App.ViewModels;
using YtmWindows.Core;
using YtmWindows.Core.Auth;

namespace YtmWindows.App.Views;

public sealed partial class LoginPage : Page
{
    // Derselbe Weg wie der Anmelden-Knopf auf music.youtube.com: setzt auch die youtube.com-Cookies.
    private const string LoginUrl =
        "https://accounts.google.com/ServiceLogin?ltmpl=music&service=youtube&passive=true" +
        "&continue=https%3A%2F%2Fwww.youtube.com%2Fsignin%3Faction_handle_signin%3Dtrue%26app%3Ddesktop" +
        "%26next%3Dhttps%253A%252F%252Fmusic.youtube.com%252F";

    private readonly SessionService _session = App.Services.GetRequiredService<SessionService>();
    private readonly YouTubeMusicApi _api = App.Services.GetRequiredService<YouTubeMusicApi>();
    private bool _webReady;
    private bool _completing;

    public LoginPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            App.MainWindow.SetTitleBar(DragArea);
            App.MainWindow.SetPassthrough([]);
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ShowMessage(e.Parameter as string);
    }

    private void ShowMessage(string? text, InfoBarSeverity severity = InfoBarSeverity.Warning)
    {
        MessageBar.Message = text ?? "";
        MessageBar.Severity = severity;
        MessageBar.IsOpen = !string.IsNullOrEmpty(text);
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        Welcome.Visibility = Visibility.Collapsed;
        WebHost.Visibility = Visibility.Visible;
        WebProgress.IsActive = true;
        try
        {
            if (!_webReady)
            {
                await Web.EnsureCoreWebView2Async();
                Web.CoreWebView2.Settings.AreDevToolsEnabled = false;
                Web.CoreWebView2.Settings.IsStatusBarEnabled = false;
                Web.CoreWebView2.NavigationStarting += (_, _) => WebProgress.IsActive = true;
                Web.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
                _webReady = true;
            }
            if (ShellViewModel.ClearWebCookiesOnNextLogin)
            {
                Web.CoreWebView2.CookieManager.DeleteAllCookies();
                ShellViewModel.ClearWebCookiesOnNextLogin = false;
            }
            Web.CoreWebView2.Navigate(LoginUrl);
        }
        catch (Exception ex)
        {
            Log.Error("WebView2 konnte nicht gestartet werden", ex);
            BackToWelcome("Der Anmeldebrowser (WebView2) konnte nicht gestartet werden. Du kannst die Cookies auch unter „Erweitert“ einfügen.");
        }
    }

    private async void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        WebProgress.IsActive = false;
        if (_completing || !Uri.TryCreate(sender.Source, UriKind.Absolute, out var uri)) return;
        if (!uri.Host.Equals("music.youtube.com", StringComparison.OrdinalIgnoreCase)) return;

        var cookies = await sender.CookieManager.GetCookiesAsync("https://music.youtube.com");
        var session = new CookieSession
        {
            Cookies = cookies.Select(c => new SessionCookie(
                c.Name, c.Value, c.Domain, c.Path,
                c.IsSession ? null : DateTimeOffset.FromUnixTimeMilliseconds((long)(c.Expires * 1000)),
                c.IsSecure, c.IsHttpOnly)).ToList(),
        };
        if (!session.HasAuthCookies) return; // noch nicht angemeldet
        await CompleteAsync(session);
    }

    private async void ApplyCookies_Click(object sender, RoutedEventArgs e)
    {
        var session = CookieSession.FromCookieHeader(CookieBox.Text);
        if (!session.HasAuthCookies)
        {
            ShowMessage("Im eingefügten Text fehlt das Cookie „SAPISID“.");
            return;
        }
        await CompleteAsync(session);
    }

    private async Task CompleteAsync(CookieSession session)
    {
        _completing = true;
        WebStatus.Text = "Konto wird geprüft …";
        WebProgress.IsActive = true;
        try
        {
            _session.SignIn(session);
            var account = await _api.GetAccountAsync();
            if (account is null)
            {
                _session.SignOut(notify: false);
                BackToWelcome("Die Anmeldung wurde von YouTube Music nicht akzeptiert. Bitte versuche es erneut.");
                return;
            }
            Log.Info("Angemeldet");
            App.MainWindow.ShowShell(account);
        }
        catch (Exception ex)
        {
            Log.Error("Anmeldung fehlgeschlagen", ex);
            BackToWelcome(ex is HttpRequestException ? "Keine Verbindung zu YouTube Music." : ex.Message);
        }
        finally { _completing = false; }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => BackToWelcome(null);

    private void BackToWelcome(string? message)
    {
        WebHost.Visibility = Visibility.Collapsed;
        Welcome.Visibility = Visibility.Visible;
        WebProgress.IsActive = false;
        WebStatus.Text = "Bei Google anmelden";
        ShowMessage(message, InfoBarSeverity.Error);
    }

    private void AdvancedToggle_Click(object sender, RoutedEventArgs e) =>
        AdvancedPanel.Visibility = AdvancedPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
}
