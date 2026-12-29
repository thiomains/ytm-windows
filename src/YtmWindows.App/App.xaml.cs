using System.Net;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.App.ViewModels;
using YtmWindows.App.Views;
using YtmWindows.Core;
using YtmWindows.Core.Auth;
using YtmWindows.Core.Demo;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Settings;
using YtmWindows.Core.Streams;
using YtmWindows.Core.Updates;

namespace YtmWindows.App;

public partial class App : Application
{
    /// <summary>
    /// Data folder; <c>YTM_DATA_DIR</c> points it elsewhere, e.g. to test with a second account. In demo mode it is
    /// inside the demo folder, so a demo never touches your own settings or sign-in.
    /// </summary>
    public static string DataDirectory { get; } =
        Environment.GetEnvironmentVariable("YTM_DATA_DIR") is { Length: > 0 } custom ? Path.GetFullPath(custom)
            : DemoMode.Folder is { } demo ? Path.Combine(demo, "data")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YtmWindows");

    /// <summary>Version from Directory.Build.props, without the commit hash the SDK appends.</summary>
    public static string Version { get; } =
        (typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "")
        .Split('+')[0];

    public static IServiceProvider Services { get; private set; } = null!;
    public static MainWindow MainWindow { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
        // With a contrast theme all colours come from Windows (Styles/Contrast), so XAML need not put a box behind every text
        HighContrastAdjustment = ApplicationHighContrastAdjustment.None;
        UnhandledException += (_, e) =>
        {
            Log.Error("Unhandled exception", e.Exception);
            e.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Take over the data folder from before the rename (session, WebView2 profile, yt-dlp)
        var oldData = Path.Combine(Path.GetDirectoryName(DataDirectory)!, "YTMusic");
        if (Directory.Exists(oldData) && !Directory.Exists(DataDirectory))
        {
            try { Directory.Move(oldData, DataDirectory); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // old app is still running: start afresh
        }
        Directory.CreateDirectory(DataDirectory);
        Log.FilePath = Path.Combine(DataDirectory, "log.txt");
        Log.Info($"Start {Version}");
        // A WebView2 profile folder of our own instead of one next to the EXE
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(DataDirectory, "WebView2"));

        Services = ConfigureServices();
        var store = Services.GetRequiredService<SettingsStore>();
        store.Load();
        // Kept in the file, so that closing the app halfway through does not skip the rest
        if (store.IsNew && Services.GetRequiredService<SessionService>().Load() is null) store.Update(s => s with { Onboarding = true });
        if (DemoMode.Tray is not null) store.Update(s => s with { KeepInTray = true });
        var settings = store.Current;
        Loc.Apply(settings.UiLanguage);
        Designs.Load(settings.Design);
        MainWindow = new MainWindow();
        Program.Instance.Listen(MainWindow.AnswerAsync);
        Services.GetRequiredService<RuntimeSetup>().Provided += () => MainWindow.DispatcherQueue.TryEnqueue(() =>
        {
            Services.GetRequiredService<PlaybackService>().RuntimeInstalled();
            if (ShellPage.Current is not null) MainWindow.WarmUp(); // otherwise the shell does it, once the session is known
        });
        if (Program.InTray && settings.KeepInTray) MainWindow.HideWindow();
        else
        {
            DevSnapshot.Show(MainWindow);
            if (Program.Restarted) Foreground.Take(MainWindow);
        }
        _ = MainWindow.StartAsync();
        Services.GetRequiredService<DiscordPresenceService>().Start();
        Services.GetRequiredService<PhoneRemoteService>().Start();
        _ = Services.GetRequiredService<UpdateService>().RunAsync(CancellationToken.None);
    }

    private static ServiceProvider ConfigureServices()
    {
        var s = new ServiceCollection();
        s.AddSingleton(_ => new HttpClient(DemoMode.Folder is { } demo ? new DemoHandler(demo) : new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        })
        { Timeout = TimeSpan.FromSeconds(30) });

        s.AddSingleton(_ => new SettingsStore(Path.Combine(DataDirectory, "settings.json")));
        s.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<SettingsStore>();
            return new UpdateService(new VelopackUpdateClient(), () => settings.Current.AutoUpdate);
        });
        s.AddSingleton<ISessionStore>(_ => DemoMode.IsOn ? new DemoSessionStore()
            : new DpapiSessionStore(Path.Combine(DataDirectory, "session.bin")));
        s.AddSingleton<SessionService>();
        s.AddSingleton<BrowserSignOut>();
        s.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<SettingsStore>();
            var client = new InnerTubeClient(sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<SessionService>())
            {
                DumpDirectory = Environment.GetEnvironmentVariable("YTM_DUMP") == "1"
                    ? Path.Combine(DataDirectory, "dumps") : null,
            };
            client.SetLocale(settings.Current.Language, settings.Current.Region);
            settings.Changed += x => client.SetLocale(x.Language, x.Region);
            return client;
        });
        s.AddSingleton<YouTubeMusicApi>();
        s.AddSingleton<LikeService>();
        s.AddSingleton(sp => new LrcLibClient(sp.GetRequiredService<HttpClient>(),
            $"ytm-windows/{Version} ({VelopackUpdateClient.RepositoryUrl})",
            appId: "VAXr7ZGOzraD0BGywLT9_uOEFkn5PnozCe_nR-ULw28")); // public, from lrclib.net/developers
        s.AddSingleton<TrackPages>();

        s.AddSingleton(sp => new YtDlpManager(sp.GetRequiredService<HttpClient>(), Path.Combine(DataDirectory, "bin")));
        s.AddSingleton(sp => new RuntimeSetup(sp.GetRequiredService<YtDlpManager>()));
        s.AddSingleton(sp => new YtDlpResolver(sp.GetRequiredService<YtDlpManager>(),
            sp.GetRequiredService<SessionService>(), Path.Combine(DataDirectory, "tmp"),
            () => sp.GetRequiredService<SettingsStore>().Current.Quality.YtDlpFormat()));
        s.AddSingleton(sp => new StreamUrlCache(
            DemoMode.Folder is { } demo ? new DemoStreamResolver(demo) : sp.GetRequiredService<YtDlpResolver>(),
            file: new StreamCacheFile(Path.Combine(DataDirectory, "streams.json")),
            key: () => sp.GetRequiredService<SettingsStore>().Current.Quality.YtDlpFormat()));
        s.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<SettingsStore>();
            var heads = new StreamHeads(sp.GetRequiredService<HttpClient>(), Path.Combine(DataDirectory, "songs"),
                () => settings.Current.Quality.ToString(), () => settings.Current.SongCacheMegabytes * 1024L * 1024);
            settings.Changed += _ => Task.Run(heads.Trim);
            return heads;
        });
        s.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<SettingsStore>();
            var preloader = new VisibleSongPreloader(sp.GetRequiredService<StreamUrlCache>(),
                sp.GetRequiredService<StreamHeads>(),
                () => MainWindow is { IsHidden: true } ? PreloadLevel.Off : settings.Current.Preload); // nobody sees the songs
            settings.Changed += _ => preloader.Wake(); // level or quality
            return preloader;
        });
        s.AddSingleton(sp => new ConnectionMonitor(async ct =>
        {
            // An address of YouTube that only says "I am here", without cookies
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            using var request = new HttpRequestMessage(HttpMethod.Head, "https://music.youtube.com/generate_204");
            using var answer = await sp.GetRequiredService<HttpClient>().SendAsync(request, limit.Token).ConfigureAwait(false);
            return true;
        }));
        s.AddSingleton<PlaybackService>();
        s.AddSingleton<DiscordPresenceService>();
        s.AddSingleton<PhoneRemoteService>();

        s.AddSingleton<ShellViewModel>();
        s.AddTransient<HomeViewModel>();
        s.AddTransient<SearchViewModel>();
        s.AddTransient<ArtistViewModel>();
        s.AddTransient<ShelfGridViewModel>();
        s.AddTransient<LibraryViewModel>();
        s.AddTransient<TrackListViewModel>();
        s.AddTransient<HistoryViewModel>();
        return s.BuildServiceProvider();
    }
}
