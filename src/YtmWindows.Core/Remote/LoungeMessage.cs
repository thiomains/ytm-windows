using System.Globalization;
using System.Text;
using System.Text.Json;

namespace YtmWindows.Core.Remote;

/// <summary>A command from the phone, for example <c>setPlaylist</c>. <see cref="Id"/> counts up within a session.</summary>
public sealed record LoungeCommand(int Id, string Name, JsonElement Data)
{
    /// <summary>YouTube sends every value as text, but numbers and booleans are read as well.</summary>
    public string? Text(string key) =>
        Data.ValueKind != JsonValueKind.Object || !Data.TryGetProperty(key, out var v) ? null
        : v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(),
            _ => null,
        };

    public double? Number(string key) =>
        double.TryParse(Text(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null;
}

/// <summary>A message to the phone, for example <c>nowPlaying</c>.</summary>
public sealed record LoungeMessage(string Name, params (string Key, object? Value)[] Data)
{
    /// <summary>Form fields for a request that carries these messages; <paramref name="offset"/> counts all sent before.</summary>
    public static List<KeyValuePair<string, string>> ToForm(IReadOnlyList<LoungeMessage> messages, int offset)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("count", Format(messages.Count)),
            new("ofs", Format(offset)),
        };
        for (var i = 0; i < messages.Count; i++)
        {
            form.Add(new($"req{i}__sc", messages[i].Name));
            foreach (var (key, value) in messages[i].Data)
                if (value is not null) form.Add(new($"req{i}_{key}", Format(value)));
        }
        return form;
    }

    private static string Format(object value) => value switch
    {
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };
}

/// <summary>
/// Cuts the endless answer of the lounge into commands. It is a row of <c>length, line break, JSON array</c>, and the
/// pieces that arrive end anywhere. The brackets are counted instead of trusting the length.
/// </summary>
public sealed class LoungeReader
{
    private const int MaxLength = 4_000_000;

    private readonly StringBuilder _array = new();
    private int _depth;
    private bool _inText, _escaped;

    public List<LoungeCommand> Read(ReadOnlySpan<char> piece)
    {
        var commands = new List<LoungeCommand>();
        foreach (var c in piece)
        {
            if (_depth == 0 && c != '[') continue; // the length and line breaks
            _array.Append(c);
            if (_inText)
            {
                if (_escaped) _escaped = false;
                else if (c == '\\') _escaped = true;
                else if (c == '"') _inText = false;
            }
            else if (c == '"') _inText = true;
            else if (c is '[' or '{') _depth++;
            else if (c is ']' or '}' && --_depth == 0)
            {
                Parse(_array.ToString(), commands);
                _array.Clear();
            }
            if (_array.Length > MaxLength) throw new InvalidDataException("The answer of the lounge does not end.");
        }
        return commands;
    }

    private static void Parse(string json, List<LoungeCommand> commands)
    {
        using var doc = JsonDocument.Parse(json);
        foreach (var entry in doc.RootElement.EnumerateArray())
        {
            // [12, ["setVolume", {"volume": "40"}]]
            if (entry.ValueKind != JsonValueKind.Array || entry.GetArrayLength() < 2 || !entry[0].TryGetInt32(out var id)) continue;
            var body = entry[1];
            if (body.ValueKind != JsonValueKind.Array || body.GetArrayLength() == 0 || body[0].ValueKind != JsonValueKind.String) continue;
            commands.Add(new LoungeCommand(id, body[0].GetString()!, body.GetArrayLength() > 1 ? body[1].Clone() : default));
        }
    }
}
