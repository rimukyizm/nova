using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Nova.Discord;
using Nova.Services;

namespace Nova.Music;

/// <summary>
/// Albüm kapağı bulur. Windows kapağı yalnızca resim verisi olarak verir, Discord ise bağlantı
/// ister; bu yüzden şarkı adı ve sanatçıyla iTunes'ta, bulamazsa Deezer'da arar. Yanlış kapak
/// göstermemek için sanatçı ve şarkı adının ikisi de eşleşmelidir.
/// </summary>
public static partial class CoverArtService
{
    private static readonly ConcurrentDictionary<string, Task<string?>> Cache = new();

    public static Task<string?> FindAsync(string title, string artist)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist)) return Task.FromResult<string?>(null);
        var key = (artist + "\n" + title).ToLowerInvariant();
        if (Cache.Count > 300) Cache.Clear();
        return Cache.GetOrAdd(key, _ => LookupAsync(key, title, artist));
    }

    private static async Task<string?> LookupAsync(string key, string rawTitle, string rawArtist)
    {
        var artist = CleanArtist(rawArtist);
        var title = CleanTitle(rawTitle, artist);
        var failed = false;

        try
        {
            var region = RegionInfo.CurrentRegion.TwoLetterISORegionName;
            var url = await FromITunesAsync(title, artist, region);
            if (url == null && !region.Equals("US", StringComparison.OrdinalIgnoreCase))
                url = await FromITunesAsync(title, artist, "US");
            if (url != null) return url;
        }
        catch (Exception ex)
        {
            failed = true;
            Log.Write("iTunes kapak araması başarısız: " + ex.Message);
        }

        try
        {
            var url = await FromDeezerAsync(title, artist);
            if (url != null) return url;
        }
        catch (Exception ex)
        {
            failed = true;
            Log.Write("Deezer kapak araması başarısız: " + ex.Message);
        }

        // Ağ hatasında sonucu önbellekte tutma, sonra tekrar denensin.
        if (failed) Cache.TryRemove(key, out _);
        return null;
    }

    private static async Task<string?> FromITunesAsync(string title, string artist, string country)
    {
        var term = Uri.EscapeDataString($"{artist} {title}");
        var url = $"https://itunes.apple.com/search?term={term}&media=music&entity=song&limit=10&country={country.ToLowerInvariant()}";
        using var doc = JsonDocument.Parse(await DiscordApi.SharedHttp.GetStringAsync(url));
        if (!doc.RootElement.TryGetProperty("results", out var results)) return null;

        foreach (var item in results.EnumerateArray())
        {
            var name = Str(item, "trackName");
            var by = Str(item, "artistName");
            var art = Str(item, "artworkUrl100");
            if (art.Length == 0 || !Matches(title, artist, name, by)) continue;
            return art.Replace("100x100bb", "600x600bb", StringComparison.Ordinal);
        }

        return null;
    }

    private static async Task<string?> FromDeezerAsync(string title, string artist)
    {
        var q = Uri.EscapeDataString($"artist:\"{artist}\" track:\"{title}\"");
        var url = $"https://api.deezer.com/search?q={q}&limit=10";
        var found = await ParseDeezerAsync(url, title, artist);
        if (found != null) return found;

        q = Uri.EscapeDataString($"{artist} {title}");
        return await ParseDeezerAsync($"https://api.deezer.com/search?q={q}&limit=10", title, artist);
    }

    private static async Task<string?> ParseDeezerAsync(string url, string title, string artist)
    {
        using var doc = JsonDocument.Parse(await DiscordApi.SharedHttp.GetStringAsync(url));
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;

        foreach (var item in data.EnumerateArray())
        {
            var name = Str(item, "title");
            var by = item.TryGetProperty("artist", out var a) ? Str(a, "name") : "";
            var cover = item.TryGetProperty("album", out var al) ? Str(al, "cover_big") : "";
            if (cover.Length == 0 || !Matches(title, artist, name, by)) continue;
            return cover;
        }

        return null;
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    // ───────────── Eşleştirme ─────────────

    internal static bool Matches(string qTitle, string qArtist, string rTitle, string rArtist)
    {
        var a1 = Key(qArtist);
        var a2 = Key(rArtist);
        var artistOk = a1.Length >= 2 && a2.Length >= 2 && (a1.Contains(a2) || a2.Contains(a1));
        if (!artistOk) return false;

        var t1 = Key(CleanTitle(qTitle, qArtist));
        var t2 = Key(CleanTitle(rTitle, rArtist));
        return t1.Length >= 2 && t2.Length >= 2 && (t1 == t2 || t1.StartsWith(t2, StringComparison.Ordinal) || t2.StartsWith(t1, StringComparison.Ordinal));
    }

    /// <summary>"Sanatçı - Topic", "SanatçıVEVO", "A, B &amp; C" gibi biçimlerden ilk sanatçıyı çıkarır.</summary>
    internal static string CleanArtist(string artist)
    {
        var a = artist.Trim();
        a = TopicSuffix().Replace(a, "");
        a = VevoSuffix().Replace(a, "");
        var cut = ArtistSeparator().Match(a);
        if (cut.Success && cut.Index > 1) a = a[..cut.Index];
        return a.Trim();
    }

    /// <summary>Parantezleri, "feat." kısmını ve video başlıklarındaki "Sanatçı - " önekini atar.</summary>
    internal static string CleanTitle(string title, string artist)
    {
        var t = Brackets().Replace(title, " ");
        var feat = Featuring().Match(t);
        if (feat.Success && feat.Index > 1) t = t[..feat.Index];

        var dash = t.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0)
        {
            var left = t[..dash];
            var right = t[(dash + 3)..];
            var ak = Key(artist);
            var lk = Key(left);
            if (ak.Length >= 2 && lk.Length >= 2 && (lk.Contains(ak) || ak.Contains(lk))) t = right;
            else if (VersionSuffix().IsMatch(right)) t = left;
        }

        return Spaces().Replace(t, " ").Trim();
    }

    /// <summary>Karşılaştırma anahtarı: küçük harf, aksansız, yalnızca harf ve rakam.</summary>
    internal static string Key(string s)
    {
        var normalized = s.ToLowerInvariant().Replace('ı', 'i').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        }

        var key = sb.ToString();
        return key.StartsWith("the", StringComparison.Ordinal) && key.Length > 5 ? key[3..] : key;
    }

    [GeneratedRegex(@"\s*-\s*Topic$", RegexOptions.IgnoreCase)]
    private static partial Regex TopicSuffix();

    [GeneratedRegex(@"\s*VEVO$", RegexOptions.IgnoreCase)]
    private static partial Regex VevoSuffix();

    [GeneratedRegex(@"\s*(,|&|\bx\b|\bfeat\.?|\bft\.?|\bve\b|\band\b)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex ArtistSeparator();

    [GeneratedRegex(@"[\(\[\{【][^\)\]\}】]*[\)\]\}】]")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"\s+(feat\.?|ft\.?|featuring)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex Featuring();

    [GeneratedRegex(@"remaster|live|version|edit|mix|sürüm|canlı", RegexOptions.IgnoreCase)]
    private static partial Regex VersionSuffix();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();
}
