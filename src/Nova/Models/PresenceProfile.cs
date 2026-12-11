using System;

namespace Nova.Models;

/// <summary>Discord'un RPC üzerinden kabul ettiği aktivite türleri.</summary>
public enum ActivityKind
{
    Playing = 0,
    Listening = 2,
    Watching = 3,
    Competing = 5,
}

/// <summary>Üye listesinde hangi metnin gösterileceği (status_display_type).</summary>
public enum StatusDisplay
{
    Name = 0,
    State = 1,
    Details = 2,
}

public enum TimestampMode
{
    None,
    SinceStart,
    LocalTime,
    CustomStart,
    Countdown,
}

/// <summary>Bir zengin durum (Rich Presence) profilinin kalıcı verisi.</summary>
public sealed class PresenceProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Nova";
    public string ClientId { get; set; } = "";

    public ActivityKind Type { get; set; } = ActivityKind.Playing;
    public StatusDisplay StatusDisplay { get; set; } = StatusDisplay.Name;

    public string Details { get; set; } = "";
    public string State { get; set; } = "";

    public string LargeImage { get; set; } = "";
    public string LargeText { get; set; } = "";
    public string SmallImage { get; set; } = "";
    public string SmallText { get; set; } = "";

    public TimestampMode Timestamp { get; set; } = TimestampMode.SinceStart;
    public string CustomStart { get; set; } = "";
    public int CountdownMinutes { get; set; } = 60;

    public bool PartyEnabled { get; set; }
    public int PartySize { get; set; } = 1;
    public int PartyMax { get; set; } = 4;

    public bool Button1Enabled { get; set; }
    public string Button1Label { get; set; } = "";
    public string Button1Url { get; set; } = "";
    public bool Button2Enabled { get; set; }
    public string Button2Label { get; set; } = "";
    public string Button2Url { get; set; } = "";

    public PresenceProfile Clone(string? newName = null)
    {
        var copy = (PresenceProfile)MemberwiseClone();
        copy.Id = Guid.NewGuid().ToString("N");
        if (newName != null) copy.Name = newName;
        return copy;
    }

    public static PresenceProfile CreateDefault() => new()
    {
        Name = "Nova",
        Details = "Nova ile yıldızların arasında",
        State = "Saat {saat} • {gun}",
        LargeText = "Nova",
        Timestamp = TimestampMode.SinceStart,
    };
}
