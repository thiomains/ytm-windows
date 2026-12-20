using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;

// Nicht ausgeliefertes Dev-Tool (nicht in der Lösung): schneidet InnerTube-Antworten mit der
// gespeicherten Sitzung der App mit. Die Sitzung wird nur gelesen (Save ist ein No-op), rotierende
// Cookies landen nicht auf Platte. Rohdaten enthalten persönliche Daten und bleiben in dumps/
// (gitignored); Fixtures entstehen daraus mit sanitize.py.
//
//   dotnet run -- dumps [all [Suchbegriff]]     alle Endpunkte für die Fixtures
//   dotnet run -- dumps nextcont <videoId>      next + eine Fortsetzung
//   dotnet run -- dumps search                  Suche: Top-Karten, Korrekturen, Filter, Verlauf
//   dotnet run -- dumps track <videoId>         Songtext und „Ähnliche Titel“ eines Titels
//   dotnet run -- dumps playlists               Test-Playlist anlegen, bearbeiten, löschen (3B)
//   dotnet run -- dumps query <Name> <Suchbegriff> [params]   eine einzelne Suche (landet im Suchverlauf!)
//   dotnet run -- dumps forget <Suchbegriff>    Suchbegriff wieder aus dem Suchverlauf entfernen
//   dotnet run -- dumps browse <Name> <browseId> [params]     eine einzelne Seite (Künstler, „Mehr“, Profil, Album)
//   dotnet run -- dumps post <Name> <Endpoint> <JSON-Body>   beliebige Anfrage (z. B. Charts mit formData)
//   dotnet run -- dumps cont <Name> <Token>     Fortsetzung bzw. Sortierung (reloadContinuationData) per Browse
var outDir = args.Length > 0 ? args[0] : "dumps";
Directory.CreateDirectory(outDir);
var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YtmWindows");
var session = new SessionService(new ReadOnlyStore(new DpapiSessionStore(Path.Combine(data, "session.bin"))));
if (session.Load() is null) { Console.WriteLine("Keine Sitzung"); return 1; }
var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, UseCookies = false });
var c = new InnerTubeClient(http, session) { DumpDirectory = Path.Combine(outDir, "_dump"), Language = "de", Region = "DE" };

async Task<JsonElement> Save(string name, string endpoint, JsonObject body)
{
    using var doc = await c.PostAsync(endpoint, body);
    File.WriteAllText(Path.Combine(outDir, name + ".json"), JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine($"{name}: ok");
    return doc.RootElement.Clone();
}
string? First(JsonElement e, string key) => Find(e, key).Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : null).FirstOrDefault(s => s != null);
IEnumerable<JsonElement> Find(JsonElement e, string key)
{
    if (e.ValueKind == JsonValueKind.Object)
        foreach (var p in e.EnumerateObject())
        {
            if (p.Name == key) yield return p.Value;
            foreach (var x in Find(p.Value, key)) yield return x;
        }
    else if (e.ValueKind == JsonValueKind.Array)
        foreach (var i in e.EnumerateArray()) foreach (var x in Find(i, key)) yield return x;
}

var mode = args.Length > 1 ? args[1] : "all";
if (mode == "nextcont")
{
    var vid = args[2];
    var body = new JsonObject { ["videoId"] = vid, ["playlistId"] = "RDAMVM" + vid, ["isAudioOnly"] = true, ["enablePersistentPlaylistPanel"] = true };
    var first = await Save("next", "next", (JsonObject)body.DeepClone());
    var tok = Find(first, "nextRadioContinuationData").Select(x => x.GetProperty("continuation").GetString()).First()!;
    var b2 = new JsonObject { ["playlistId"] = "RDAMVM" + vid, ["isAudioOnly"] = true, ["enablePersistentPlaylistPanel"] = true, ["continuation"] = tok };
    await Save("next_continuation", "next", b2);
    return 0;
}
if (mode == "track")
{
    // Songtext und „Ähnliche Titel“ (3A.6/3A.7): next für den Titel, dann die beiden Browse-Seiten aus den Tabs
    var vid = args[2];
    var next = await Save("_track_next", "next", new() { ["videoId"] = vid, ["isAudioOnly"] = true });
    foreach (var tab in Find(next, "tabRenderer"))
    {
        var be = Find(tab, "browseEndpoint").FirstOrDefault();
        if (be.ValueKind != JsonValueKind.Object) continue;
        var id = be.GetProperty("browseId").GetString()!;
        var name = id.StartsWith("MPLY") ? "lyrics" : id.StartsWith("MPTR") ? "related" : null;
        if (name is not null) await Save(name, "browse", new() { ["browseId"] = id });
    }
    return 0;
}
if (mode == "forget")
{
    // Testanfrage wieder aus dem Suchverlauf des Kontos nehmen (query landet dort wie im Web)
    using var sugg = await c.PostAsync("music/get_search_suggestions", new() { ["input"] = "" });
    var removed = 0;
    foreach (var h in Find(sugg.RootElement, "historySuggestionRenderer"))
        if (string.Equals(First(h.GetProperty("suggestion"), "text"), args[2], StringComparison.OrdinalIgnoreCase)
            && First(h, "feedbackToken") is { } fb)
        {
            using var _ = await c.PostAsync("feedback", new() { ["feedbackTokens"] = new JsonArray(fb) });
            removed++;
        }
    Console.WriteLine($"entfernt: {removed}");
    return 0;
}
if (mode == "playlists")
{
    // Playlists verwalten (3B): legt eine private Test-Playlist an, bearbeitet sie und löscht sie wieder.
    // Titel aus der Coldplay-Suche, nichts aus dem eigenen Geschmack.
    string[] vids = ["rqCP4Invnrs", "JXmyDJpZhAw", "6nHdfxH-M88", "WioZjEkRxkg"];
    await Save("_account", "account/account_menu", new());
    await Save("_library_playlists", "browse", new() { ["browseId"] = "FEmusic_liked_playlists" });
    await Save("playlist_add_dialog", "playlist/get_add_to_playlist", new() { ["videoIds"] = new JsonArray(vids[0]) });
    var created = await Save("playlist_create", "playlist/create", new()
    {
        ["title"] = "ytm-windows Test", ["description"] = "Testliste", ["privacyStatus"] = "PRIVATE",
        ["videoIds"] = new JsonArray(vids[0], vids[1]),
    });
    var pid = created.GetProperty("playlistId").GetString()!;
    JsonObject Edit(params JsonObject[] actions) => new() { ["playlistId"] = pid, ["actions"] = new JsonArray(actions) };
    JsonObject A(params (string Key, string Value)[] kv) { var o = new JsonObject(); foreach (var (k, v) in kv) o[k] = v; return o; }
    try
    {
        await Save("playlist_edit_add", "browse/edit_playlist", Edit(A(("action", "ACTION_ADD_VIDEO"), ("addedVideoId", vids[2]))));
        await Save("playlist_edit_add_duplicate", "browse/edit_playlist", Edit(A(("action", "ACTION_ADD_VIDEO"), ("addedVideoId", vids[0]))));
        await Save("playlist_edit_add_anyway", "browse/edit_playlist", Edit(A(("action", "ACTION_ADD_VIDEO"), ("addedVideoId", vids[1]), ("dedupeOption", "DEDUPE_OPTION_SKIP"))));
        var page = await Save("playlist_own", "browse", new() { ["browseId"] = "VL" + pid });
        var sets = Find(page, "playlistSetVideoId").Select(x => x.GetString()!).Distinct().ToList();
        var ids = Find(page, "playlistItemData").Select(x => x.GetProperty("videoId").GetString()!).ToList();
        Console.WriteLine($"Zeilen: {sets.Count}");
        if (sets.Count >= 3)
        {
            await Save("playlist_edit_move", "browse/edit_playlist", Edit(A(("action", "ACTION_MOVE_VIDEO_BEFORE"), ("setVideoId", sets[2]), ("movedSetVideoIdSuccessor", sets[0]))));
            await Save("playlist_edit_move_end", "browse/edit_playlist", Edit(A(("action", "ACTION_MOVE_VIDEO_BEFORE"), ("setVideoId", sets[0]))));
            await Save("playlist_edit_remove", "browse/edit_playlist", Edit(A(("action", "ACTION_REMOVE_VIDEO"), ("setVideoId", sets[1]), ("removedVideoId", ids[1]))));
        }
        await Save("playlist_edit_meta", "browse/edit_playlist", Edit(
            A(("action", "ACTION_SET_PLAYLIST_NAME"), ("playlistName", "ytm-windows Test 2")),
            A(("action", "ACTION_SET_PLAYLIST_DESCRIPTION"), ("playlistDescription", "Neue Beschreibung")),
            A(("action", "ACTION_SET_PLAYLIST_PRIVACY"), ("playlistPrivacy", "UNLISTED"))));
        await Save("playlist_own_after", "browse", new() { ["browseId"] = "VL" + pid });
        await Save("playlist_add_dialog_after", "playlist/get_add_to_playlist", new() { ["videoIds"] = new JsonArray(vids[0]) });
    }
    finally
    {
        await Save("playlist_delete", "playlist/delete", new() { ["playlistId"] = pid });
    }
    return 0;
}
if (mode == "bigcreate")
{
    // 3A.5: Wie viele Titel nimmt playlist/create bzw. edit_playlist auf einmal? Wegwerf-Playlist, danach gelöscht.
    var n = int.Parse(args[2]);
    var ids = new List<string>();
    using (var liked = await c.PostAsync("browse", new() { ["browseId"] = "VLLM" }))
    {
        ids.AddRange(Find(liked.RootElement, "playlistItemData").Select(x => x.GetProperty("videoId").GetString()!));
        var tok = Find(liked.RootElement, "continuationCommand").Select(x => x.GetProperty("token").GetString()).FirstOrDefault();
        while (ids.Count < n && tok is not null)
        {
            using var more = await c.PostAsync("browse", new() { ["continuation"] = tok });
            ids.AddRange(Find(more.RootElement, "playlistItemData").Select(x => x.GetProperty("videoId").GetString()!));
            tok = Find(more.RootElement, "continuationCommand").Select(x => x.GetProperty("token").GetString()).FirstOrDefault();
        }
    }
    ids = ids.Distinct().Take(n).ToList();
    Console.WriteLine($"Titel: {ids.Count}");
    string? pid = null;
    try
    {
        using var created = await c.PostAsync("playlist/create", new() { ["title"] = "ytm-windows Grosstest", ["privacyStatus"] = "PRIVATE",
            ["videoIds"] = new JsonArray(ids.Select(v => (JsonNode)v!).ToArray()) });
        pid = created.RootElement.GetProperty("playlistId").GetString()!;
        await Task.Delay(3000);
        var count = 0;
        using (var page = await c.PostAsync("browse", new() { ["browseId"] = "VL" + pid }))
        {
            count = Find(page.RootElement, "playlistItemData").Count();
            Console.WriteLine("Untertitel: " + string.Join(" | ", Find(page.RootElement, "secondSubtitle").Select(x => x.GetRawText()[..Math.Min(120, x.GetRawText().Length)])));
        }
        Console.WriteLine($"create: erste Seite {count} Zeilen");
    }
    catch (Exception ex) { Console.WriteLine("create: " + ex.Message); }
    finally
    {
        if (pid is not null) { using var _ = await c.PostAsync("playlist/delete", new() { ["playlistId"] = pid }); Console.WriteLine("gelöscht"); }
    }
    return 0;
}
if (mode == "dedupecheck")
{
    // Block mit einem neuen und einem schon enthaltenen Titel: kommt der neue trotz STATUS_FAILED hinein?
    using var created = await c.PostAsync("playlist/create", new() { ["title"] = "ytm-windows Dedupe", ["privacyStatus"] = "PRIVATE",
        ["videoIds"] = new JsonArray("rqCP4Invnrs") });
    var pid = created.RootElement.GetProperty("playlistId").GetString()!;
    try
    {
        await Task.Delay(2000);
        var actions = new JsonArray(
            new JsonObject { ["action"] = "ACTION_ADD_VIDEO", ["addedVideoId"] = "JXmyDJpZhAw", ["dedupeOption"] = "DEDUPE_OPTION_CHECK" },
            new JsonObject { ["action"] = "ACTION_ADD_VIDEO", ["addedVideoId"] = "rqCP4Invnrs", ["dedupeOption"] = "DEDUPE_OPTION_CHECK" });
        using (var edit = await c.PostAsync("browse/edit_playlist", new() { ["playlistId"] = pid, ["actions"] = actions }))
        {
            Console.WriteLine("status: " + First(edit.RootElement, "status"));
            File.WriteAllText(Path.Combine(outDir, "dedupe_mixed.json"), edit.RootElement.GetRawText());
            Console.WriteLine("Skip-Knopf schickt: " + string.Join(",", Find(edit.RootElement, "addedVideoId").Select(x => x.GetString())));
        }
        await Task.Delay(3000);
        using var page = await c.PostAsync("browse", new() { ["browseId"] = "VL" + pid });
        Console.WriteLine("Zeilen: " + string.Join(",", Find(page.RootElement, "playlistItemData").Select(x => x.GetProperty("videoId").GetString())));
    }
    finally
    {
        using var _ = await c.PostAsync("playlist/delete", new() { ["playlistId"] = pid });
        Console.WriteLine("gelöscht");
    }
    return 0;
}
if (mode == "query")
{
    var body = new JsonObject { ["query"] = args[3] };
    if (args.Length > 4) body["params"] = args[4];
    await Save(args[2], "search", body);
    return 0;
}
if (mode == "post")
{
    await Save(args[2], args[3], (JsonObject)JsonNode.Parse(args[4])!);
    return 0;
}
if (mode == "cont")
{
    await Save(args[2], "browse", new JsonObject { ["continuation"] = args[3] });
    return 0;
}
if (mode == "browse")
{
    var body = new JsonObject { ["browseId"] = args[3] };
    if (args.Length > 4) body["params"] = args[4];
    // Zum Erkennen persönlicher Daten braucht sanitize.py Konto und eigene Playlists
    if (!File.Exists(Path.Combine(outDir, "_account.json"))) await Save("_account", "account/account_menu", new());
    if (!File.Exists(Path.Combine(outDir, "_library_playlists.json")))
        await Save("_library_playlists", "browse", new() { ["browseId"] = "FEmusic_liked_playlists" });
    await Save(args[2], "browse", body);
    return 0;
}
if (mode == "search")
{
    // Suche (2E): Top-Karten verschiedener Art, „Meintest du“, alle Filterlisten, Fortsetzung, Verlauf
    await Save("_account", "account/account_menu", new());
    await Save("_library_playlists", "browse", new() { ["browseId"] = "FEmusic_liked_playlists" });
    var all = await Save("search_all", "search", new() { ["query"] = "Coldplay" });
    await Save("search_top_song", "search", new() { ["query"] = "viva la vida coldplay" });
    await Save("search_top_album", "search", new() { ["query"] = "coldplay parachutes album" });
    await Save("search_corrected", "search", new() { ["query"] = "coldpaly" });
    await Save("search_did_you_mean", "search", new() { ["query"] = "colplay yelow" });
    foreach (var ch in Find(all, "chipCloudChipRenderer"))
    {
        var label = First(ch, "text");
        var se = Find(ch, "searchEndpoint").FirstOrDefault();
        if (label is null || se.ValueKind != JsonValueKind.Object) continue;
        var slug = "search_filter_" + string.Concat(label.ToLowerInvariant().Where(char.IsLetter));
        var list = await Save(slug, "search", new() { ["query"] = se.GetProperty("query").GetString(), ["params"] = se.GetProperty("params").GetString() });
        if (label is "Titel")
        {
            var tok = Find(list, "nextContinuationData").Select(x => x.GetProperty("continuation").GetString()).FirstOrDefault()
                      ?? Find(list, "continuationCommand").Select(x => x.GetProperty("token").GetString()).FirstOrDefault();
            if (tok is not null)
            {
                using var doc = await c.ContinueAsync("search", new YtmWindows.Core.Models.ContinuationToken(tok, Find(list, "nextContinuationData").Any()));
                File.WriteAllText(Path.Combine(outDir, "search_filter_titel_continuation.json"), JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine("search_filter_titel_continuation: ok");
            }
        }
    }
    await Save("search_suggestions", "music/get_search_suggestions", new() { ["input"] = "Coldplay" });
    await Save("search_suggestions_empty", "music/get_search_suggestions", new() { ["input"] = "" });
    return 0;
}
var home = await Save("home", "browse", new() { ["browseId"] = "FEmusic_home" });
var token = Find(home, "continuationCommand").Select(x => x.GetProperty("token").GetString()).FirstOrDefault()
            ?? Find(home, "nextContinuationData").Select(x => x.GetProperty("continuation").GetString()).FirstOrDefault();
Console.WriteLine("home continuation: " + (token is null ? "-" : "ja"));
if (token is not null) await Save("home_continuation", "browse", new() { ["continuation"] = token });
var chip = Find(home, "chipCloudChipRenderer").Skip(1).FirstOrDefault();
if (chip.ValueKind == JsonValueKind.Object)
{
    var be = Find(chip, "browseEndpoint").First();
    var body = new JsonObject { ["browseId"] = be.GetProperty("browseId").GetString() };
    if (be.TryGetProperty("params", out var pa)) body["params"] = pa.GetString();
    Console.WriteLine("chip: " + First(chip, "text"));
    await Save("home_chip", "browse", body);
}
var q = args.Length > 2 ? args[2] : "Coldplay";
var search = await Save("search_all", "search", new() { ["query"] = q });
// Filter "Titel" aus den Chips der Antwort
foreach (var ch in Find(search, "chipCloudChipRenderer"))
{
    var label = First(ch, "text");
    var se = Find(ch, "searchEndpoint").FirstOrDefault();
    Console.WriteLine($"  chip {label}");
    if (label is "Titel" or "Songs" && se.ValueKind == JsonValueKind.Object)
    {
        await Save("search_songs", "search", new() { ["query"] = se.GetProperty("query").GetString(), ["params"] = se.GetProperty("params").GetString() });
        break;
    }
}
await Save("search_suggestions", "music/get_search_suggestions", new() { ["input"] = q });
var artistId = Find(search, "browseId").Select(x => x.GetString()).FirstOrDefault(s => s?.StartsWith("UC") == true);
Console.WriteLine("artist: " + artistId);
if (artistId is not null) await Save("artist", "browse", new() { ["browseId"] = artistId });
var videoId = Find(search, "watchEndpoint").Select(x => x.TryGetProperty("videoId", out var v) ? v.GetString() : null).FirstOrDefault(s => s != null);
Console.WriteLine("video: " + videoId);
if (videoId is not null)
    await Save("next", "next", new()
    {
        ["videoId"] = videoId, ["playlistId"] = "RDAMVM" + videoId, ["isAudioOnly"] = true,
        ["enablePersistentPlaylistPanel"] = true, ["tunerSettingValue"] = "AUTOMIX_SETTING_NORMAL",
    });
await Save("playlist_liked", "browse", new() { ["browseId"] = "VLLM" });
await Save("_account", "account/account_menu", new());
await Save("_library_playlists", "browse", new() { ["browseId"] = "FEmusic_liked_playlists" });
return 0;

sealed class ReadOnlyStore(ISessionStore inner) : ISessionStore
{
    public CookieSession? Load() => inner.Load();
    public void Save(CookieSession session) { }
    public void Delete() { }
}
