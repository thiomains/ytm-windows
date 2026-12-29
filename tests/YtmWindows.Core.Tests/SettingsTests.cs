using System.Text.Json;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;
using YtmWindows.Core.Remote;
using YtmWindows.Core.Settings;
using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Tests;

/// <summary>Settings (4.1) and everything that depends on them.</summary>
public class SettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ytm-settings-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "settings.json");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var s = new SettingsStore(FilePath).Load();
        Assert.Equal(new AppSettings(), s);
        Assert.Equal(AudioQuality.High, s.Quality);
        Assert.True(s.ReportPlayback);
        Assert.True(s.SyncedLyrics);
        Assert.True(s.QueueBeforeList); // as in the app on phones
        Assert.False(s.SidebarCollapsed); // full side bar until the user folds it
        Assert.Equal(AppDesign.YouTube, s.Design);
        Assert.False(s.DiscordPresence); // others see it, so only when asked for
        Assert.False(s.PhoneRemote); // opens the computer to the network
    }

    [Fact]
    public void Changes_are_saved_and_read_back()
    {
        var store = new SettingsStore(FilePath);
        AppSettings? seen = null;
        store.Changed += x => seen = x;
        store.Update(s => s with { Quality = AudioQuality.Low, Language = "en", Region = "US", Start = StartView.Explore, Volume = 35, MixerVolume = 0.05, SidebarCollapsed = true, DiscordPresence = true, Design = AppDesign.Islands });
        Assert.Equal(AudioQuality.Low, seen?.Quality);

        var again = new SettingsStore(FilePath).Load();
        Assert.Equal(AudioQuality.Low, again.Quality);
        Assert.Equal("en", again.Language);
        Assert.Equal(StartView.Explore, again.Start);
        Assert.Equal(35, again.Volume);
        Assert.Equal(0.05, again.MixerVolume);
        Assert.True(again.SidebarCollapsed);
        Assert.True(again.DiscordPresence);
        Assert.Equal(AppDesign.Islands, again.Design);
        Assert.Contains("\"Low\"", File.ReadAllText(FilePath)); // readable, not as a number
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void The_first_start_is_known_until_something_is_saved()
    {
        var store = new SettingsStore(FilePath);
        store.Load();
        Assert.True(store.IsNew);
        Assert.False(store.Current.Onboarding); // existing users without the entry are never asked
        store.Update(s => s with { Onboarding = true });

        var again = new SettingsStore(FilePath);
        Assert.True(again.Load().Onboarding); // closed halfway through: the questions come again
        Assert.False(again.IsNew);
    }

    [Fact]
    public void Unchanged_update_does_not_raise_changed()
    {
        var store = new SettingsStore(FilePath);
        var count = 0;
        store.Changed += _ => count++;
        store.Update(s => s with { Autoplay = false });
        store.Update(s => s with { Autoplay = false });
        Assert.Equal(1, count);
    }

    [Fact]
    public void Broken_file_falls_back_to_defaults()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ das ist kein JSON");
        Assert.Equal(new AppSettings(), new SettingsStore(FilePath).Load());
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData(" Küche & Bad ", "Küche & Bad")]
    [InlineData("a\r\nb\0", "ab")]
    public void The_name_for_phones_is_one_line_or_the_default(string? typed, string? saved)
    {
        var store = new SettingsStore(FilePath);
        store.Update(s => s with { PhoneName = typed, Volume = 1 });
        Assert.Equal(saved, store.Current.PhoneName);
        Assert.Equal(saved, new SettingsStore(FilePath).Load().PhoneName);
    }

    [Fact]
    public void A_long_name_for_phones_is_cut_between_characters()
    {
        Assert.Equal("YTM my-pc", AppSettings.DefaultPhoneName("my-pc"));
        var name = (new AppSettings { PhoneName = string.Concat(Enumerable.Repeat("🎵", 60)) }).Sanitized().PhoneName!;
        Assert.Equal(string.Concat(Enumerable.Repeat("🎵", AppSettings.MaxPhoneName)), name);
    }

    [Fact]
    public void Invalid_values_are_cleaned()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{"Quality":"Bogus","Start":99,"Language":"de-DE-x","Region":"1","Volume":400}""");
        // Unknown name → error on reading → default; valid names with odd values are cleaned up
        Assert.Equal(new AppSettings(), new SettingsStore(FilePath).Load());

        File.WriteAllText(FilePath, """{"Quality":"Normal","Language":"de-DE-x","Region":"1","Volume":400,"MixerVolume":5}""");
        var s = new SettingsStore(FilePath).Load();
        Assert.Equal(AudioQuality.Normal, s.Quality);
        Assert.Null(s.Language);
        Assert.Null(s.Region);
        Assert.Equal(100, s.Volume);
        Assert.Equal(1, s.MixerVolume);
    }

    [Fact]
    public void Quality_picks_the_ytdlp_format()
    {
        Assert.StartsWith("bestaudio[ext=webm]", AudioQuality.High.YtDlpFormat());
        Assert.Contains("abr<=160", AudioQuality.Normal.YtDlpFormat());
        Assert.StartsWith("worstaudio", AudioQuality.Low.YtDlpFormat());
    }

    [Fact]
    public void Loudness_comes_from_player_response_and_only_lowers()
    {
        var fixture = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "player.json"));
        using var doc = JsonDocument.Parse(fixture);
        Assert.Equal(4.62, MusicParser.ParseLoudnessDb(doc.RootElement)!.Value, 2);
        Assert.Null(MusicParser.ParseLoudnessDb(JsonDocument.Parse("{}").RootElement));

        Assert.Equal(1, Loudness.Gain(null));
        Assert.Equal(1, Loudness.Gain(-6.0));            // quieter than the reference level: do not raise
        Assert.Equal(0.5, Loudness.Gain(6.02), 2);        // +6 dB → half the volume
        Assert.Equal(0.05, Loudness.Gain(80));            // never completely silent
        Assert.Equal(1, Loudness.Gain(double.NaN));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.05, 36.84)] // the old 5 %
    [InlineData(0.125, 50)]
    [InlineData(1, 100)]
    [InlineData(7, 100)]
    public void Volume_slider_follows_the_ear(double amplitude, double slider) => Assert.Equal(slider, VolumeCurve.Slider(amplitude));

    [Fact]
    public void Volume_slider_stands_where_it_was_after_a_restart()
    {
        for (var slider = 0; slider <= 100; slider++)
            Assert.Equal(slider, VolumeCurve.Slider(VolumeCurve.Amplitude(slider)));
        Assert.Equal(0, VolumeCurve.Amplitude(-5));
        Assert.Equal(1, VolumeCurve.Amplitude(400));
    }

    [Fact]
    public async Task Stream_cache_can_be_cleared()
    {
        var calls = 0;
        var cache = new StreamUrlCache(new CountingResolver(() => calls++));
        await cache.ResolveAsync("a");
        await cache.ResolveAsync("a");
        Assert.Equal(1, calls);
        cache.Clear();
        await cache.ResolveAsync("a");
        Assert.Equal(2, calls);
    }

    private sealed class CountingResolver(Action onCall) : IStreamResolver
    {
        public Task<StreamInfo> ResolveAsync(string videoId, CancellationToken ct = default)
        {
            onCall();
            return Task.FromResult(new StreamInfo(videoId, new Uri("https://example.test/a"), "webm", "opus", null,
                DateTimeOffset.UtcNow.AddHours(5), new Dictionary<string, string>()));
        }
    }

    [Fact]
    public async Task Stream_urls_survive_a_restart_until_they_expire()
    {
        var calls = 0;
        var file = new StreamCacheFile(Path.Combine(_dir, "streams.json"));
        var first = new StreamUrlCache(new CountingResolver(() => calls++), file: file, key: () => "high");
        await first.ResolveAsync("a");
        await WaitFor(() => File.Exists(Path.Combine(_dir, "streams.json")));

        var second = new StreamUrlCache(new CountingResolver(() => calls++), file: file, key: () => "high");
        var info = await second.ResolveAsync("a");
        Assert.Equal(1, calls); // no second call
        Assert.Equal("webm", info.Extension);
        Assert.Equal("https://example.test/a", info.Url.AbsoluteUri);

        // Another format → the addresses do not apply
        var other = new StreamUrlCache(new CountingResolver(() => calls++), file: file, key: () => "low");
        await other.ResolveAsync("a");
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Expired_stream_urls_are_not_loaded_and_clear_empties_the_file()
    {
        var path = Path.Combine(_dir, "streams.json");
        var file = new StreamCacheFile(path);
        var now = DateTimeOffset.UtcNow;
        file.Save("k", [new StreamInfo("old", new Uri("https://example.test/old"), "webm", "opus", null, now.AddMinutes(5),
            new Dictionary<string, string>()), new StreamInfo("fresh", new Uri("https://example.test/f"), "webm", "opus",
            TimeSpan.FromSeconds(200), now.AddHours(4), new Dictionary<string, string> { ["User-Agent"] = "x", ["Cookie"] = "geheim" }, 1234) { LoudnessDb = 1.5 }]);

        var loaded = file.Load("k", now + TimeSpan.FromMinutes(10));
        var fresh = Assert.Single(loaded);
        Assert.Equal("fresh", fresh.VideoId);
        Assert.Equal(1234, fresh.ContentLength);
        Assert.Equal(1.5, fresh.LoudnessDb);
        Assert.Equal("x", fresh.HttpHeaders["User-Agent"]);
        Assert.False(fresh.HttpHeaders.ContainsKey("Cookie")); // nothing like credentials on the disk
        Assert.DoesNotContain("geheim", File.ReadAllText(path));
        Assert.Equal(TimeSpan.FromSeconds(200), fresh.Duration);

        var cache = new StreamUrlCache(new CountingResolver(() => { }), file: file, key: () => "k");
        cache.Clear();
        Assert.Empty(file.Load("k", now));
        File.WriteAllText(path, "kaputt");
        Assert.Empty(file.Load("k", now));
    }

    [Theory]
    [InlineData("{}", 1024)]
    [InlineData("""{"SongCacheMegabytes":-5}""", 256)]
    [InlineData("""{"SongCacheMegabytes":999999}""", 5120)]
    public void Disk_space_for_songs_stays_within_limits(string json, int expected)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, json);
        Assert.Equal(expected, new SettingsStore(FilePath).Load().SongCacheMegabytes);
    }

    [Theory]
    [InlineData("""{"PrefetchHome":false}""", PreloadLevel.Off)]
    [InlineData("""{"PrefetchHome":true}""", PreloadLevel.Medium)]
    [InlineData("""{"Preload":"High"}""", PreloadLevel.High)]
    public void The_old_preload_switch_becomes_a_level(string json, PreloadLevel expected)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, json);
        var store = new SettingsStore(FilePath);
        Assert.Equal(expected, store.Load().Preload);

        store.Update(s => s with { Preload = PreloadLevel.Low });
        Assert.Equal(PreloadLevel.Low, new SettingsStore(FilePath).Load().Preload);
        Assert.DoesNotContain("PrefetchHome", File.ReadAllText(FilePath));
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
        await Task.Delay(50);
    }

    private sealed class FuncResolver(Func<string, Task<StreamInfo>> f) : IStreamResolver
    {
        public Task<StreamInfo> ResolveAsync(string videoId, CancellationToken ct = default) => f(videoId);
    }

    [Fact]
    public void Known_phones_survive_a_restart_and_other_changes()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new SettingsStore(path);
            store.Update(s => s with { KnownPhones = [new("1", " My\nphone ", true), new("", "no ID", true), new("2", "", false)] });
            KnownPhone[] expected = [new("1", "Myphone", true), new("2", "", false)];
            Assert.Equal(expected, store.Current.KnownPhones);

            var before = store.Current.KnownPhones;
            store.Update(s => s with { Autoplay = !s.Autoplay });
            Assert.Same(before, store.Current.KnownPhones); // otherwise every change would look like a decision

            Assert.Equal(expected, new SettingsStore(path).Load().KnownPhones);
            store.Update(s => s with { KnownPhones = [.. Enumerable.Range(0, 60).Select(i => new KnownPhone($"{i}", "", true))] });
            Assert.Equal(("10", 50), (store.Current.KnownPhones[0].Id, store.Current.KnownPhones.Count));
        }
        finally { File.Delete(path); }
    }
}
