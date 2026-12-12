using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nova.Discord;
using Nova.Models;
using Nova.Services;

namespace Nova.ViewModels;

/// <summary>Bir profilin düzenlenebilir alanları ve Discord benzeri canlı önizlemesi.</summary>
public sealed partial class ProfileViewModel : ObservableObject
{
    private static readonly string[] PreviewProperties =
    {
        nameof(ActivityHeader), nameof(AppDisplayName), nameof(PreviewDetails), nameof(PreviewState),
        nameof(HasDetails), nameof(HasState), nameof(PreviewLargeText), nameof(PreviewSmallText),
        nameof(HasLargeImage), nameof(HasSmallImage), nameof(Button1Preview), nameof(Button2Preview),
        nameof(Button1Visible), nameof(Button2Visible), nameof(HasButtons), nameof(MemberListText),
        nameof(ClientIdError), nameof(Button1Error), nameof(Button2Error), nameof(CustomStartError),
        nameof(HasPreviewTime), nameof(DetailsLength), nameof(StateLength), nameof(TimestampHint),
    };

    private readonly Func<PlaceholderContext> _context;
    private readonly Debouncer _remoteDebounce = new(TimeSpan.FromMilliseconds(650));
    private readonly Debouncer _imageDebounce = new(TimeSpan.FromMilliseconds(450));
    private int _remoteVersion;
    private int _imageVersion;

    [ObservableProperty] private string? _appName;
    [ObservableProperty] private ImageSource? _appIconSource;
    [ObservableProperty] private string _appLookupStatus = "";
    [ObservableProperty] private bool _appFound;
    [ObservableProperty] private IReadOnlyList<DiscordAsset> _assets = Array.Empty<DiscordAsset>();
    [ObservableProperty] private ImageSource? _largeImageSource;
    [ObservableProperty] private ImageSource? _smallImageSource;
    [ObservableProperty] private string _previewTime = "";

    public ProfileViewModel(PresenceProfile model, Func<PlaceholderContext> context)
    {
        Model = model;
        _context = context;
    }

    public PresenceProfile Model { get; }
    public string Id => Model.Id;

    /// <summary>(profil, Discord kimliği değişti mi)</summary>
    public event Action<ProfileViewModel, bool>? Changed;

    // ───────────── Düzenlenebilir alanlar ─────────────

    public string Name
    {
        get => Model.Name;
        set => Set(Model.Name, value ?? "", v => Model.Name = v);
    }

    public string ClientId
    {
        get => Model.ClientId;
        set
        {
            var clean = new string((value ?? "").Where(char.IsDigit).ToArray());
            if (Set(Model.ClientId, clean, v => Model.ClientId = v, identity: true))
            {
                ScheduleRemote();
            }
            else if (clean != value)
            {
                OnPropertyChanged(); // rakam dışı karakterleri kutudan temizle
            }
        }
    }

    public ActivityKind Type
    {
        get => Model.Type;
        set => Set(Model.Type, value, v => Model.Type = v);
    }

    public StatusDisplay StatusDisplay
    {
        get => Model.StatusDisplay;
        set => Set(Model.StatusDisplay, value, v => Model.StatusDisplay = v);
    }

    public string Details
    {
        get => Model.Details;
        set => Set(Model.Details, value ?? "", v => Model.Details = v);
    }

    public string State
    {
        get => Model.State;
        set => Set(Model.State, value ?? "", v => Model.State = v);
    }

    public string LargeImage
    {
        get => Model.LargeImage;
        set
        {
            if (Set(Model.LargeImage, value ?? "", v => Model.LargeImage = v)) ScheduleImages();
        }
    }

    public string LargeText
    {
        get => Model.LargeText;
        set => Set(Model.LargeText, value ?? "", v => Model.LargeText = v);
    }

    public string SmallImage
    {
        get => Model.SmallImage;
        set
        {
            if (Set(Model.SmallImage, value ?? "", v => Model.SmallImage = v)) ScheduleImages();
        }
    }

    public string SmallText
    {
        get => Model.SmallText;
        set => Set(Model.SmallText, value ?? "", v => Model.SmallText = v);
    }

    public TimestampMode Timestamp
    {
        get => Model.Timestamp;
        set
        {
            if (Set(Model.Timestamp, value, v => Model.Timestamp = v))
            {
                OnPropertyChanged(nameof(IsCustomStart));
                OnPropertyChanged(nameof(IsCountdown));
            }
        }
    }

    public bool IsCustomStart => Timestamp == TimestampMode.CustomStart;

    public string TimestampHint => Timestamp switch
    {
        TimestampMode.None => "Süre gösterilmez.",
        TimestampMode.SinceStart => "Yayını başlattığından (veya profil değiştirdiğinden) beri geçen süre.",
        TimestampMode.LocalTime => "Gece yarısından beri geçen süre — yani anlık saatin gösterilir.",
        TimestampMode.CustomStart => "Belirlediğin tarih ve saatten beri geçen süre.",
        TimestampMode.Countdown => "Yayın başlayınca geri sayar; süre dolunca sayaç kaybolur.",
        _ => "",
    };
    public bool IsCountdown => Timestamp == TimestampMode.Countdown;

    public string CustomStart
    {
        get => Model.CustomStart;
        set => Set(Model.CustomStart, value ?? "", v => Model.CustomStart = v);
    }

    public int CountdownMinutes
    {
        get => Model.CountdownMinutes;
        set => Set(Model.CountdownMinutes, Math.Clamp(value, 1, 60 * 24 * 7), v => Model.CountdownMinutes = v);
    }

    public bool PartyEnabled
    {
        get => Model.PartyEnabled;
        set => Set(Model.PartyEnabled, value, v => Model.PartyEnabled = v);
    }

    public int PartySize
    {
        get => Model.PartySize;
        set => Set(Model.PartySize, Math.Clamp(value, 1, Math.Max(1, PartyMax)), v => Model.PartySize = v);
    }

    public int PartyMax
    {
        get => Model.PartyMax;
        set
        {
            if (Set(Model.PartyMax, Math.Clamp(value, 1, 999), v => Model.PartyMax = v) && PartySize > PartyMax)
                PartySize = PartyMax;
        }
    }

    public bool Button1Enabled
    {
        get => Model.Button1Enabled;
        set => Set(Model.Button1Enabled, value, v => Model.Button1Enabled = v);
    }

    public string Button1Label
    {
        get => Model.Button1Label;
        set => Set(Model.Button1Label, value ?? "", v => Model.Button1Label = v);
    }

    public string Button1Url
    {
        get => Model.Button1Url;
        set => Set(Model.Button1Url, value ?? "", v => Model.Button1Url = v);
    }

    public bool Button2Enabled
    {
        get => Model.Button2Enabled;
        set => Set(Model.Button2Enabled, value, v => Model.Button2Enabled = v);
    }

    public string Button2Label
    {
        get => Model.Button2Label;
        set => Set(Model.Button2Label, value ?? "", v => Model.Button2Label = v);
    }

    public string Button2Url
    {
        get => Model.Button2Url;
        set => Set(Model.Button2Url, value ?? "", v => Model.Button2Url = v);
    }

    [RelayCommand] private void IncPartySize() => PartySize++;
    [RelayCommand] private void DecPartySize() => PartySize--;
    [RelayCommand] private void IncPartyMax() => PartyMax++;
    [RelayCommand] private void DecPartyMax() => PartyMax--;
    [RelayCommand] private void IncCountdown() => CountdownMinutes += 5;
    [RelayCommand] private void DecCountdown() => CountdownMinutes -= 5;

    [RelayCommand]
    private Task RefreshAssets() => RefreshRemoteAsync(force: true);

    // ───────────── Önizleme ─────────────

    public string ActivityHeader => Type switch
    {
        ActivityKind.Listening => "DİNLİYOR",
        ActivityKind.Watching => "İZLİYOR",
        ActivityKind.Competing => "YARIŞIYOR",
        _ => "OYNUYOR",
    };

    public string AppDisplayName => string.IsNullOrWhiteSpace(AppName) ? "Nova" : AppName!;

    public string PreviewDetails => ActivityBuilder.Clean(ActivityBuilder.Expand(Details, _context())) ?? "";

    public string PreviewState
    {
        get
        {
            var state = ActivityBuilder.Clean(ActivityBuilder.Expand(State, _context())) ?? "";
            if (PartyEnabled && state.Length > 0)
                state += $" ({Math.Clamp(PartySize, 1, PartyMax)} / {PartyMax})";
            return state;
        }
    }

    public bool HasDetails => PreviewDetails.Length > 0;
    public bool HasState => PreviewState.Length > 0;
    public int DetailsLength => Details.Length;
    public int StateLength => State.Length;
    public string? PreviewLargeText => ActivityBuilder.Clean(ActivityBuilder.Expand(LargeText, _context()));
    public string? PreviewSmallText => ActivityBuilder.Clean(ActivityBuilder.Expand(SmallText, _context()));
    public bool HasLargeImage => !string.IsNullOrWhiteSpace(LargeImage);
    public bool HasSmallImage => !string.IsNullOrWhiteSpace(SmallImage) && HasLargeImage;
    public bool HasPreviewTime => PreviewTime.Length > 0;

    public string Button1Preview => ActivityBuilder.Clean(ActivityBuilder.Expand(Button1Label, _context()), ActivityBuilder.MaxButtonLabel) ?? "";
    public string Button2Preview => ActivityBuilder.Clean(ActivityBuilder.Expand(Button2Label, _context()), ActivityBuilder.MaxButtonLabel) ?? "";
    public bool Button1Visible => Button1Enabled && Button1Preview.Length > 0 && ActivityBuilder.IsValidUrl(Button1Url);
    public bool Button2Visible => Button2Enabled && Button2Preview.Length > 0 && ActivityBuilder.IsValidUrl(Button2Url);
    public bool HasButtons => Button1Visible || Button2Visible;

    public string MemberListText
    {
        get
        {
            var subject = StatusDisplay switch
            {
                StatusDisplay.State when HasState => ActivityBuilder.Clean(ActivityBuilder.Expand(State, _context())),
                StatusDisplay.Details when HasDetails => PreviewDetails,
                _ => AppDisplayName,
            };
            var verb = Type switch
            {
                ActivityKind.Listening => "dinliyor",
                ActivityKind.Watching => "izliyor",
                ActivityKind.Competing => "yarışıyor",
                _ => "oynuyor",
            };
            return $"{subject} {verb}";
        }
    }

    // ───────────── Doğrulama ─────────────

    public string ClientIdError =>
        ClientId.Length > 0 && !ActivityBuilder.IsValidClientId(ClientId)
            ? "Uygulama Kimliği 17–20 haneli bir sayı olmalı"
            : "";

    public string Button1Error => ButtonError(Button1Enabled, Button1Label, Button1Url);
    public string Button2Error => ButtonError(Button2Enabled, Button2Label, Button2Url);

    public string CustomStartError =>
        IsCustomStart && !ActivityBuilder.TryParseCustomStart(CustomStart, out _)
            ? "Biçim örneği: 11.12.2026 21:30 (geçersizse yayın başlangıcı kullanılır)"
            : "";

    private static string ButtonError(bool enabled, string label, string url)
    {
        if (!enabled) return "";
        if (string.IsNullOrWhiteSpace(label)) return "Buton yazısı gerekli";
        if (label.Trim().Length > ActivityBuilder.MaxButtonLabel) return "Buton yazısı en fazla 32 karakter olabilir";
        if (string.IsNullOrWhiteSpace(url)) return "Bağlantı gerekli — bağlantısız buton Discord'a gönderilmez";
        if (!ActivityBuilder.IsValidUrl(url)) return "Geçerli bir bağlantı gir (ör. github.com/kullanici veya https://…)";
        return "";
    }

    // ───────────── Zaman / uzak veriler ─────────────

    public void Tick(DateTimeOffset sessionStart)
    {
        var (start, end) = ActivityBuilder.ResolveTimestamps(Model, sessionStart);
        var now = DateTimeOffset.Now;
        var text = "";
        if (start != null)
            text = Format(now - DateTimeOffset.FromUnixTimeMilliseconds(start.Value)) + " geçti";
        else if (end != null)
            text = Format(DateTimeOffset.FromUnixTimeMilliseconds(end.Value) - now) + " kaldı";

        if (text != PreviewTime)
        {
            PreviewTime = text;
            OnPropertyChanged(nameof(HasPreviewTime));
        }

        if (now.Second == 0 && ActivityBuilder.HasDynamicContent(Model)) RaisePreview();
    }

    private static string Format(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes:00}:{span.Seconds:00}";
    }

    public void ActivateRemote()
    {
        if (AppLookupStatus.Length == 0 && ActivityBuilder.IsValidClientId(ClientId)) _ = RefreshRemoteAsync();
        else
        {
            ScheduleImages();
            if (AppIconSource == null && AppFound) _ = RefreshRemoteAsync();
        }
    }

    /// <summary>Pencere kapanınca önizleme görsellerini bellekten bırakır.</summary>
    public void ReleaseImages()
    {
        _imageVersion++;
        LargeImageSource = null;
        SmallImageSource = null;
        AppIconSource = null;
    }

    private void ScheduleRemote() => _remoteDebounce.Run(() => _ = RefreshRemoteAsync());

    private void ScheduleImages() => _imageDebounce.Run(() => _ = ResolveImagesAsync());

    public async Task RefreshRemoteAsync(bool force = false)
    {
        var id = ClientId;
        var version = ++_remoteVersion;
        if (!ActivityBuilder.IsValidClientId(id))
        {
            AppName = null;
            AppIconSource = null;
            AppFound = false;
            Assets = Array.Empty<DiscordAsset>();
            AppLookupStatus = "";
            RaisePreview();
            ScheduleImages();
            return;
        }

        if (force) DiscordApi.Forget(id);
        AppLookupStatus = "Discord'da aranıyor…";
        var info = await DiscordApi.GetApplicationAsync(id);
        var assets = await DiscordApi.GetAssetsAsync(id);
        if (version != _remoteVersion) return;

        AppName = info?.Name;
        AppFound = info != null;
        Assets = assets;
        AppLookupStatus = info != null
            ? $"“{info.Name}” bulundu • {assets.Count} görsel varlık"
            : "Bu kimliğe ait bir Discord uygulaması bulunamadı";
        AppIconSource = info?.IconUrl is { } url ? await ImageLoader.LoadAsync(url, 128) : null;
        RaisePreview();
        ScheduleImages();
    }

    private async Task ResolveImagesAsync()
    {
        var version = ++_imageVersion;
        var large = await ResolveImageAsync(LargeImage);
        var small = await ResolveImageAsync(SmallImage);
        if (version != _imageVersion) return;
        LargeImageSource = large;
        SmallImageSource = small;
    }

    private async Task<ImageSource?> ResolveImageAsync(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (v.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            v.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return await ImageLoader.LoadAsync(v, 256);

        var id = ClientId;
        if (!ActivityBuilder.IsValidClientId(id)) return null;
        var assets = Assets.Count > 0 ? Assets : await DiscordApi.GetAssetsAsync(id);
        var match = assets.FirstOrDefault(a => a.Name.Equals(v, StringComparison.OrdinalIgnoreCase));
        return match == null ? null : await ImageLoader.LoadAsync(match.Url(id), 256);
    }

    partial void OnAppNameChanged(string? value)
    {
        OnPropertyChanged(nameof(AppDisplayName));
        OnPropertyChanged(nameof(MemberListText));
    }

    public void RaisePreview()
    {
        foreach (var name in PreviewProperties) OnPropertyChanged(name);
    }

    private bool Set<T>(T current, T value, Action<T> assign, [CallerMemberName] string? name = null, bool identity = false)
    {
        if (EqualityComparer<T>.Default.Equals(current, value)) return false;
        assign(value);
        OnPropertyChanged(name);
        RaisePreview();
        Changed?.Invoke(this, identity);
        return true;
    }
}
