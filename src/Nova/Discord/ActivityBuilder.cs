using System;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Nova.Models;

namespace Nova.Discord;

public sealed record PlaceholderContext(string ProfileName, string? UserName, DateTimeOffset SessionStart);

public sealed record PlaceholderInfo(string Token, string Description);

/// <summary>Profil verisinden Discord SET_ACTIVITY gövdesini ve önizleme metinlerini üretir.</summary>
public static class ActivityBuilder
{
    public static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public const int MaxText = 128;
    public const int MaxButtonLabel = 32;
    public const int MaxUrl = 512;

    public static readonly PlaceholderInfo[] Placeholders =
    {
        new("{saat}", "Şu anki saat (14:05)"),
        new("{tarih}", "Bugünün tarihi (11.12.2026)"),
        new("{gun}", "Haftanın günü (Cuma)"),
        new("{ay}", "Ay adı (Aralık)"),
        new("{sure}", "Yayın süresi (1 sa 12 dk)"),
        new("{profil}", "Aktif profil adı"),
        new("{kullanici}", "Discord görünen adın"),
    };

    public static string Expand(string? text, PlaceholderContext ctx)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('{') < 0) return text ?? "";
        var now = DateTime.Now;
        var sb = new StringBuilder(text);
        sb.Replace("{saat}", now.ToString("HH:mm", Turkish))
          .Replace("{tarih}", now.ToString("dd.MM.yyyy", Turkish))
          .Replace("{gun}", Turkish.TextInfo.ToTitleCase(Turkish.DateTimeFormat.GetDayName(now.DayOfWeek)))
          .Replace("{gün}", Turkish.TextInfo.ToTitleCase(Turkish.DateTimeFormat.GetDayName(now.DayOfWeek)))
          .Replace("{ay}", Turkish.DateTimeFormat.GetMonthName(now.Month))
          .Replace("{sure}", FormatDuration(DateTimeOffset.Now - ctx.SessionStart))
          .Replace("{süre}", FormatDuration(DateTimeOffset.Now - ctx.SessionStart))
          .Replace("{profil}", ctx.ProfileName)
          .Replace("{kullanici}", ctx.UserName ?? "Nova")
          .Replace("{kullanıcı}", ctx.UserName ?? "Nova");
        return sb.ToString();
    }

    public static bool HasDynamicContent(PresenceProfile p)
    {
        static bool Dyn(string? s) => !string.IsNullOrEmpty(s) && s.IndexOf('{') >= 0 &&
            (s.Contains("{saat}") || s.Contains("{sure}") || s.Contains("{süre}") ||
             s.Contains("{tarih}") || s.Contains("{gun}") || s.Contains("{gün}") || s.Contains("{ay}"));

        return Dyn(p.Details) || Dyn(p.State) || Dyn(p.LargeText) || Dyn(p.SmallText) ||
               (p.Button1Enabled && Dyn(p.Button1Label)) || (p.Button2Enabled && Dyn(p.Button2Label));
    }

    public static string FormatDuration(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours} sa {span.Minutes} dk";
        return $"{Math.Max(1, span.Minutes)} dk";
    }

    /// <summary>Discord'un kabul ettiği biçime getirir: boşsa null, en az 2, en fazla <paramref name="max"/> karakter.</summary>
    public static string? Clean(string? value, int max = MaxText)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var s = value.Trim();
        if (s.Length > max) s = s[..max];
        if (s.Length == 1) s += "​";
        return s;
    }

    /// <summary>"github.com/x" veya "discord.gg/x" gibi şemasız bağlantıların başına https:// ekler.</summary>
    public static string NormalizeUrl(string? url)
    {
        var u = (url ?? "").Trim();
        if (u.Length == 0 || u.Contains("://", StringComparison.Ordinal)) return u;
        if (u.Contains(' ') || !u.Contains('.')) return u;
        return "https://" + u.TrimStart('/');
    }

    public static bool IsValidUrl(string? url)
    {
        var n = NormalizeUrl(url);
        return n.Length > 0 && n.Length <= MaxUrl &&
               Uri.TryCreate(n, UriKind.Absolute, out var u) &&
               (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) &&
               u.Host.Contains('.');
    }

    public static bool IsValidClientId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && id.Trim().Length is >= 15 and <= 21 && ulong.TryParse(id.Trim(), out _);

    public static bool TryParseCustomStart(string? text, out DateTimeOffset value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string[] formats = { "dd.MM.yyyy HH:mm", "d.M.yyyy HH:mm", "dd.MM.yyyy H:mm", "dd.MM.yyyy", "HH:mm", "H:mm" };
        if (DateTime.TryParseExact(text.Trim(), formats, Turkish, DateTimeStyles.AssumeLocal, out var dt) ||
            DateTime.TryParse(text.Trim(), Turkish, DateTimeStyles.AssumeLocal, out dt))
        {
            value = new DateTimeOffset(dt);
            return true;
        }

        return false;
    }

    /// <summary>Zaman damgası modunu Unix ms başlangıç/bitiş değerlerine çevirir.</summary>
    public static (long? Start, long? End) ResolveTimestamps(PresenceProfile p, DateTimeOffset sessionStart)
    {
        switch (p.Timestamp)
        {
            case TimestampMode.SinceStart:
                return (sessionStart.ToUnixTimeMilliseconds(), null);
            case TimestampMode.LocalTime:
                return (new DateTimeOffset(DateTime.Today).ToUnixTimeMilliseconds(), null);
            case TimestampMode.CustomStart:
                return TryParseCustomStart(p.CustomStart, out var custom)
                    ? (custom.ToUnixTimeMilliseconds(), null)
                    : (sessionStart.ToUnixTimeMilliseconds(), null);
            case TimestampMode.Countdown:
                var end = sessionStart.AddMinutes(Math.Clamp(p.CountdownMinutes, 1, 60 * 24 * 7));
                return end > DateTimeOffset.Now ? (null, end.ToUnixTimeMilliseconds()) : (null, null);
            default:
                return (null, null);
        }
    }

    public static JsonObject Build(PresenceProfile p, PlaceholderContext ctx)
    {
        var activity = new JsonObject
        {
            ["type"] = (int)p.Type,
            ["status_display_type"] = (int)p.StatusDisplay,
            ["instance"] = false,
        };

        var details = Clean(Expand(p.Details, ctx));
        var state = Clean(Expand(p.State, ctx));
        if (details != null) activity["details"] = details;
        if (state != null) activity["state"] = state;

        var (start, end) = ResolveTimestamps(p, ctx.SessionStart);
        if (start != null || end != null)
        {
            var ts = new JsonObject();
            if (start != null) ts["start"] = start;
            if (end != null) ts["end"] = end;
            activity["timestamps"] = ts;
        }

        var assets = new JsonObject();
        AddIfPresent(assets, "large_image", CleanImage(p.LargeImage));
        AddIfPresent(assets, "large_text", Clean(Expand(p.LargeText, ctx)));
        AddIfPresent(assets, "small_image", CleanImage(p.SmallImage));
        AddIfPresent(assets, "small_text", Clean(Expand(p.SmallText, ctx)));
        if (assets.Count > 0) activity["assets"] = assets;

        if (p.PartyEnabled && p.PartyMax > 0)
        {
            var max = Math.Clamp(p.PartyMax, 1, 999);
            var size = Math.Clamp(p.PartySize, 1, max);
            activity["party"] = new JsonObject
            {
                ["id"] = "nova-" + p.Id,
                ["size"] = new JsonArray(size, max),
            };
        }

        var buttons = new JsonArray();
        AddButton(buttons, p.Button1Enabled, p.Button1Label, p.Button1Url, ctx);
        AddButton(buttons, p.Button2Enabled, p.Button2Label, p.Button2Url, ctx);
        if (buttons.Count > 0) activity["buttons"] = buttons;

        return activity;
    }

    private static void AddButton(JsonArray buttons, bool enabled, string label, string url, PlaceholderContext ctx)
    {
        if (!enabled) return;
        var l = Clean(Expand(label, ctx), MaxButtonLabel);
        if (l == null || !IsValidUrl(url)) return;
        buttons.Add(new JsonObject { ["label"] = l, ["url"] = NormalizeUrl(url) });
    }

    public static string? CleanImage(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (v.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            v.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return v.Length <= 256 ? v : null;
        return v.ToLowerInvariant();
    }

    private static void AddIfPresent(JsonObject obj, string key, string? value)
    {
        if (value != null) obj[key] = value;
    }
}
