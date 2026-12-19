using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace YtmWindows.Core.Auth;

public sealed record SessionCookie(
    string Name,
    string Value,
    string Domain,
    string Path = "/",
    DateTimeOffset? Expires = null,
    bool Secure = true,
    bool HttpOnly = false)
{
    public bool MatchesHost(string host)
    {
        var d = Domain.TrimStart('.');
        return host.Equals(d, StringComparison.OrdinalIgnoreCase)
               || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase);
    }

    public bool IsExpired(DateTimeOffset now) => Expires is { } e && e <= now;
}

/// <summary>Die Google-Cookies eines angemeldeten Kontos.</summary>
public sealed class CookieSession
{
    public const string Origin = "https://music.youtube.com";

    public List<SessionCookie> Cookies { get; init; } = [];
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public string? Get(string name) => Cookies.FirstOrDefault(c => c.Name == name)?.Value;

    public bool HasAuthCookies => Get("SAPISID") is not null || Get("__Secure-3PAPISID") is not null;

    public string CookieHeader(string host = "music.youtube.com")
    {
        var now = DateTimeOffset.UtcNow;
        return string.Join("; ", Cookies
            .Where(c => c.MatchesHost(host) && !c.IsExpired(now))
            .GroupBy(c => c.Name).Select(g => g.Last())
            .Select(c => $"{c.Name}={c.Value}"));
    }

    /// <summary>Authorization-Header im Format, das music.youtube.com im Browser sendet.</summary>
    public string? AuthorizationHeader(long? unixSeconds = null)
    {
        var ts = unixSeconds ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var sapisid = Get("SAPISID") ?? Get("__Secure-3PAPISID");
        if (sapisid is null) return null;
        var parts = new List<string> { $"SAPISIDHASH {SapisidHash.Compute(ts, sapisid, Origin)}" };
        if (Get("__Secure-1PAPISID") is { } p1) parts.Add($"SAPISID1PHASH {SapisidHash.Compute(ts, p1, Origin)}");
        if (Get("__Secure-3PAPISID") is { } p3) parts.Add($"SAPISID3PHASH {SapisidHash.Compute(ts, p3, Origin)}");
        return string.Join(' ', parts);
    }

    /// <summary>Übernimmt Set-Cookie-Header, damit rotierende Google-Cookies aktuell bleiben.</summary>
    public bool Apply(IEnumerable<string> setCookieHeaders)
    {
        var changed = false;
        foreach (var header in setCookieHeaders)
        {
            var parts = header.Split(';', StringSplitOptions.TrimEntries);
            var eq = parts[0].IndexOf('=');
            if (eq <= 0) continue;
            var name = parts[0][..eq];
            var value = parts[0][(eq + 1)..];
            var domain = ".youtube.com";
            DateTimeOffset? expires = null;
            foreach (var attr in parts.Skip(1))
            {
                if (attr.StartsWith("Domain=", StringComparison.OrdinalIgnoreCase)) domain = attr[7..];
                else if (attr.StartsWith("Expires=", StringComparison.OrdinalIgnoreCase)
                         && DateTimeOffset.TryParse(attr[8..], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ex))
                    expires = ex;
            }
            var idx = Cookies.FindIndex(c => c.Name == name && c.Domain.TrimStart('.') == domain.TrimStart('.'));
            if (idx >= 0)
            {
                if (Cookies[idx].Value == value) continue;
                Cookies[idx] = Cookies[idx] with { Value = value, Expires = expires ?? Cookies[idx].Expires };
            }
            else Cookies.Add(new SessionCookie(name, value, domain, Expires: expires));
            changed = true;
        }
        return changed;
    }

    /// <summary>Netscape-Format für yt-dlp (--cookies).</summary>
    public string ToNetscapeFormat()
    {
        var sb = new StringBuilder("# Netscape HTTP Cookie File\n");
        foreach (var c in Cookies)
        {
            var domain = c.Domain;
            var prefix = c.HttpOnly ? "#HttpOnly_" : "";
            var sub = c.Domain.StartsWith('.') ? "TRUE" : "FALSE";
            var exp = c.Expires?.ToUnixTimeSeconds() ?? 0;
            sb.Append(prefix).Append(domain).Append('\t').Append(sub).Append('\t').Append(c.Path).Append('\t')
              .Append(c.Secure ? "TRUE" : "FALSE").Append('\t').Append(exp).Append('\t')
              .Append(c.Name).Append('\t').Append(c.Value).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Erzeugt eine Sitzung aus einem kopierten Cookie-Header ("a=b; c=d").</summary>
    public static CookieSession FromCookieHeader(string header)
    {
        var text = header.Trim();
        if (text.StartsWith("cookie:", StringComparison.OrdinalIgnoreCase)) text = text[7..];
        var cookies = text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2 && p[0].Length > 0)
            .Select(p => new SessionCookie(p[0], p[1], ".youtube.com"))
            .ToList();
        return new CookieSession { Cookies = cookies };
    }
}

public static class SapisidHash
{
    public static string Compute(long unixSeconds, string sapisid, string origin)
    {
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes($"{unixSeconds} {sapisid} {origin}"));
        return $"{unixSeconds}_{Convert.ToHexStringLower(hash)}";
    }
}
