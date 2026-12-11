using System;
using System.Text;
using System.Text.Json.Nodes;
using Nova.Discord;
using Nova.Models;

namespace Nova.Music;

/// <summary>Çalan şarkıdan Spotify benzeri bir "Dinliyor" etkinliği üretir.</summary>
public static class MusicActivity
{
    public static readonly PlaceholderInfo[] Placeholders =
    {
        new("{sarki}", "Şarkı adı"),
        new("{sanatci}", "Sanatçı"),
        new("{album}", "Albüm (YouTube Music verirse)"),
        new("{uygulama}", "Çalan uygulama (Brave, YouTube Music…)"),
    };

    public static string Expand(string? template, MusicTrack t)
    {
        if (string.IsNullOrEmpty(template)) return "";
        if (template.IndexOf('{') < 0) return template;
        var sb = new StringBuilder(template);
        sb.Replace("{sarki}", t.Title).Replace("{şarkı}", t.Title)
          .Replace("{sanatci}", t.Artist).Replace("{sanatçı}", t.Artist)
          .Replace("{album}", t.Album).Replace("{albüm}", t.Album)
          .Replace("{uygulama}", t.AppName);
        return sb.ToString().Trim().Trim('•', '-', '|', '·').Trim();
    }

    public static string SearchUrl(MusicTrack t)
    {
        var query = $"{t.Artist} {t.Title}".Trim();
        var url = "https://music.youtube.com/search?q=" + Uri.EscapeDataString(query);
        return url.Length <= ActivityBuilder.MaxUrl ? url : "https://music.youtube.com/";
    }

    public static string Details(MusicSettings s, MusicTrack t) =>
        ActivityBuilder.Clean(Expand(s.DetailsTemplate, t)) ?? ActivityBuilder.Clean(t.Title) ?? "YouTube Music";

    public static string? State(MusicSettings s, MusicTrack t)
    {
        var state = ActivityBuilder.Clean(Expand(s.StateTemplate, t));
        if (t.Playing) return state;
        return ActivityBuilder.Clean(state == null ? "Duraklatıldı" : "Duraklatıldı • " + state);
    }

    public static string? LargeText(MusicSettings s, MusicTrack t) => ActivityBuilder.Clean(Expand(s.LargeTextTemplate, t));

    public static JsonObject Build(MusicSettings s, MusicTrack t, string? coverUrl)
    {
        var activity = new JsonObject
        {
            ["type"] = (int)ActivityKind.Listening,
            ["status_display_type"] = (int)s.StatusDisplay,
            ["instance"] = false,
            ["details"] = Details(s, t),
        };

        var state = State(s, t);
        if (state != null) activity["state"] = state;

        if (t.Playing && s.ShowProgress && t.HasDuration)
        {
            activity["timestamps"] = new JsonObject
            {
                ["start"] = t.StartedAt.ToUnixTimeMilliseconds(),
                ["end"] = t.EndsAt.ToUnixTimeMilliseconds(),
            };
        }

        var assets = new JsonObject();
        var large = coverUrl ?? ActivityBuilder.CleanImage(s.FallbackImage);
        if (large != null)
        {
            assets["large_image"] = large;
            var largeText = LargeText(s, t);
            if (largeText != null) assets["large_text"] = largeText;
        }

        var small = ActivityBuilder.CleanImage(s.SmallImage);
        if (small != null)
        {
            assets["small_image"] = small;
            var smallText = t.Playing ? ActivityBuilder.Clean(s.SmallText) : "Duraklatıldı";
            if (smallText != null) assets["small_text"] = smallText;
        }

        if (assets.Count > 0) activity["assets"] = assets;

        if (s.ShowButton)
        {
            var label = ActivityBuilder.Clean(s.ButtonLabel, ActivityBuilder.MaxButtonLabel);
            if (label != null)
                activity["buttons"] = new JsonArray(new JsonObject { ["label"] = label, ["url"] = SearchUrl(t) });
        }

        return activity;
    }
}
