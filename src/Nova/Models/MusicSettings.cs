using System.Collections.Generic;

namespace Nova.Models;

/// <summary>YouTube Music paylaşımının kalıcı ayarları.</summary>
public sealed class MusicSettings
{
    /// <summary>Paylaşım açık mı (yeniden açılışta hatırlanır).</summary>
    public bool Enabled { get; set; }

    /// <summary>Müzik için ayrı Discord uygulaması (adı "YouTube Music" olmalı). Boşsa aktif profilinki kullanılır.</summary>
    public string ClientId { get; set; } = "";

    public string DetailsTemplate { get; set; } = "{sarki}";
    public string StateTemplate { get; set; } = "{sanatci}";
    public string LargeTextTemplate { get; set; } = "{album}";
    public StatusDisplay StatusDisplay { get; set; } = StatusDisplay.Details;

    /// <summary>Kapağı şarkı adı ve sanatçıyla iTunes / Deezer'da ara.</summary>
    public bool FindCover { get; set; } = true;

    /// <summary>Kapak bulunamazsa kullanılacak görsel (Art Assets anahtarı veya bağlantı).</summary>
    public string FallbackImage { get; set; } = "";

    public string SmallImage { get; set; } = "";
    public string SmallText { get; set; } = "YouTube Music";

    public bool ShowProgress { get; set; } = true;
    public bool ShowButton { get; set; } = true;
    public string ButtonLabel { get; set; } = "YouTube Music'te dinle";

    /// <summary>Duraklatılınca etkinliği "Duraklatıldı" olarak göstermeye devam et.</summary>
    public bool ShowPaused { get; set; }

    /// <summary>Tarayıcıdan gelen her medyayı YouTube Music say.</summary>
    public bool AcceptAnyBrowser { get; set; }

    /// <summary>Kullanıcının elle eklediği uygulama kimlikleri (AUMID).</summary>
    public List<string> AllowedApps { get; set; } = new();
}
