using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nova.Models;

namespace Nova.Services;

/// <summary>
/// Ayarları %AppData%\Nova\settings.json içinde tutar. Kurulum klasörü güncellemelerde
/// değiştiği için veriler bilerek oradan ayrı saklanır.
/// </summary>
public static class SettingsStore
{
    public static readonly string DataDir =
        Environment.GetEnvironmentVariable("NOVA_DATA_DIR") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nova");

    public static readonly string FilePath = Path.Combine(DataDir, "settings.json");

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly object Gate = new();

    public static AppSettings Load()
    {
        AppSettings? settings = null;
        try
        {
            if (File.Exists(FilePath))
                settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions);
        }
        catch (Exception ex)
        {
            Log.Write("Ayarlar okunamadı: " + ex.Message);
            TryBackupCorrupt();
        }

        settings ??= new AppSettings();
        Normalize(settings);
        return settings;
    }

    public static void Normalize(AppSettings settings)
    {
        settings.Profiles ??= new();
        settings.Profiles.RemoveAll(p => p is null);
        if (settings.Profiles.Count == 0)
            settings.Profiles.Add(PresenceProfile.CreateDefault());

        foreach (var p in settings.Profiles)
        {
            if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString("N");
            p.Name = string.IsNullOrWhiteSpace(p.Name) ? "Profil" : p.Name;
            p.ClientId ??= ""; p.Details ??= ""; p.State ??= "";
            p.LargeImage ??= ""; p.LargeText ??= ""; p.SmallImage ??= ""; p.SmallText ??= "";
            p.CustomStart ??= ""; p.Button1Label ??= ""; p.Button1Url ??= "";
            p.Button2Label ??= ""; p.Button2Url ??= "";
        }

        // Aynı kimliğe sahip kopyaları ayır
        foreach (var dup in settings.Profiles.GroupBy(p => p.Id).Where(g => g.Count() > 1).SelectMany(g => g.Skip(1)))
            dup.Id = Guid.NewGuid().ToString("N");

        if (settings.ActiveProfileId is null || settings.Profiles.All(p => p.Id != settings.ActiveProfileId))
            settings.ActiveProfileId = settings.Profiles[0].Id;

        settings.BackgroundDim = Math.Clamp(settings.BackgroundDim, 0, 0.9);
        settings.BackgroundBlur = Math.Clamp(settings.BackgroundBlur, 0, 40);
        settings.Background ??= "crown";
        settings.CustomBackgroundPath ??= "";
        settings.Accent ??= "gold";
        settings.UpdateFeedOverride ??= "";

        var m = settings.Music ??= new MusicSettings();
        m.ClientId ??= ""; m.DetailsTemplate ??= "{sarki}"; m.StateTemplate ??= "{sanatci}";
        m.LargeTextTemplate ??= ""; m.FallbackImage ??= ""; m.SmallImage ??= ""; m.SmallText ??= "";
        m.ButtonLabel ??= "YouTube Music'te dinle";
        m.AllowedApps ??= new();
        m.AllowedApps.RemoveAll(string.IsNullOrWhiteSpace);
    }

    public static void Save(AppSettings settings)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOptions));
                File.Move(tmp, FilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                Log.Write("Ayarlar kaydedilemedi: " + ex.Message);
            }
        }
    }

    private static void TryBackupCorrupt()
    {
        try
        {
            File.Copy(FilePath, FilePath + $".bozuk-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true);
        }
        catch
        {
            // yedek alınamadıysa sessizce devam
        }
    }
}
