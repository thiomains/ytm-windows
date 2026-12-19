using System.Text.Json;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Parsing;

/// <summary>
/// Fehlertolerante Navigation durch InnerTube-JSON. Jede Abfrage liefert null statt zu werfen,
/// weil sich die Struktur der Antworten jederzeit ändern kann.
/// </summary>
internal static class JsonNav
{
    public static JsonElement? P(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : null;

    public static JsonElement? P(this JsonElement? e, string name) => e is { } x ? x.P(name) : null;

    public static JsonElement? I(this JsonElement? e, int index) =>
        e is { ValueKind: JsonValueKind.Array } x && index >= 0 && x.GetArrayLength() > index ? x[index] : null;

    public static JsonElement? Last(this JsonElement? e) =>
        e is { ValueKind: JsonValueKind.Array } x && x.GetArrayLength() > 0 ? x[x.GetArrayLength() - 1] : null;

    public static string? Str(this JsonElement? e) =>
        e is { ValueKind: JsonValueKind.String } x ? x.GetString() : null;

    public static IEnumerable<JsonElement> Arr(this JsonElement? e) =>
        e is { ValueKind: JsonValueKind.Array } x ? x.EnumerateArray() : [];

    /// <summary>Text aus einem "runs"- oder "simpleText"-Objekt.</summary>
    public static string? Text(this JsonElement? e)
    {
        if (e is not { } x) return null;
        if (x.P("simpleText").Str() is { } simple) return simple;
        var runs = x.P("runs");
        if (runs is null) return null;
        var text = string.Concat(runs.Arr().Select(r => r.P("text").Str()));
        return text.Length == 0 ? null : text;
    }

    /// <summary>Alle Werte mit diesem Schlüssel in Dokumentreihenfolge (ohne in Treffer abzusteigen).</summary>
    public static List<JsonElement> FindAll(this JsonElement root, string key)
    {
        var acc = new List<JsonElement>();
        Walk(root, key, acc, firstOnly: false);
        return acc;
    }

    public static List<JsonElement> FindAll(this JsonElement? root, string key) =>
        root is { } r ? r.FindAll(key) : [];

    public static JsonElement? FindFirst(this JsonElement root, string key)
    {
        var acc = new List<JsonElement>(1);
        Walk(root, key, acc, firstOnly: true);
        return acc.Count > 0 ? acc[0] : null;
    }

    public static JsonElement? FindFirst(this JsonElement? root, string key) =>
        root is { } r ? r.FindFirst(key) : null;

    private static bool Walk(JsonElement e, string key, List<JsonElement> acc, bool firstOnly)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                {
                    if (p.NameEquals(key))
                    {
                        acc.Add(p.Value);
                        if (firstOnly) return true;
                    }
                    else if (Walk(p.Value, key, acc, firstOnly)) return true;
                }
                break;
            case JsonValueKind.Array:
                foreach (var x in e.EnumerateArray())
                    if (Walk(x, key, acc, firstOnly)) return true;
                break;
        }
        return false;
    }

    /// <summary>Erstes "thumbnails"-Array unterhalb des Elements.</summary>
    public static IReadOnlyList<Thumbnail> Thumbs(this JsonElement? e)
    {
        var arr = e.FindFirst("thumbnails");
        return arr.Arr()
            .Select(t => (url: t.P("url").Str(), w: t.P("width"), h: t.P("height")))
            .Where(t => !string.IsNullOrEmpty(t.url))
            .Select(t => new Thumbnail(t.url!, Int(t.w), Int(t.h)))
            .ToList();
    }

    private static int Int(JsonElement? e) => e is { ValueKind: JsonValueKind.Number } x && x.TryGetInt32(out var i) ? i : 0;

    public static string? PageType(this JsonElement? endpoint) =>
        endpoint.P("browseEndpoint")
            .P("browseEndpointContextSupportedConfigs")
            .P("browseEndpointContextMusicConfig")
            .P("pageType").Str();

    public static string? BrowseId(this JsonElement? endpoint) =>
        endpoint.P("browseEndpoint").P("browseId").Str();
}
