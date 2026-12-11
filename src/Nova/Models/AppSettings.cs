using System.Collections.Generic;

namespace Nova.Models;

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;

    public List<PresenceProfile> Profiles { get; set; } = new();
    public string? ActiveProfileId { get; set; }

    // Genel
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool AutoConnect { get; set; } = true;
    public bool WasPresenting { get; set; }

    // Görünüm
    public string Background { get; set; } = "crown";
    public string CustomBackgroundPath { get; set; } = "";
    public double BackgroundDim { get; set; } = 0.0;
    public double BackgroundBlur { get; set; } = 0.0;
    public string Accent { get; set; } = "gold";
    public bool Animations { get; set; } = true;

    // Müzik (YouTube Music)
    public MusicSettings Music { get; set; } = new();

    // Güncellemeler
    public bool AutoUpdate { get; set; } = true;
    public string UpdateFeedOverride { get; set; } = "";
}
