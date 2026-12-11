using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nova.Discord;
using Nova.Models;
using Nova.Music;
using Nova.Services;

namespace Nova.ViewModels;

public sealed partial class SessionRow : ObservableObject
{
    private readonly MusicViewModel _owner;

    public SessionRow(MediaSessionInfo info, bool allowed, MusicViewModel owner)
    {
        Info = info;
        _owner = owner;
        _allowed = allowed;
    }

    public MediaSessionInfo Info { get; }
    public string AppName => Info.AppName;
    public string NowText => Info.Title.Length == 0 ? "Bir şey çalmıyor" : Info.Artist.Length == 0 ? Info.Title : $"{Info.Title} — {Info.Artist}";
    public string Reason => Info.Reason;
    public bool IsYouTubeMusic => Info.IsYouTubeMusic;
    public bool Playing => Info.Playing;

    [ObservableProperty] private bool _allowed;

    partial void OnAllowedChanged(bool value) => _owner.SetAllowed(Info.AppId, value);
}

/// <summary>Müzik sayfası: YouTube Music algılama, ayarlar ve canlı önizleme.</summary>
public sealed partial class MusicViewModel : ObservableObject
{
    private static readonly TimeSpan PauseGrace = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan CoverWait = TimeSpan.FromSeconds(2.5);

    private readonly MusicSettings _s;
    private readonly Action _save;
    private readonly Action _invalidate;
    private readonly DispatcherTimer _tick;
    private readonly DispatcherTimer _grace;
    private readonly Debouncer _appLookup = new(TimeSpan.FromMilliseconds(600));
    private MediaWatcher? _watcher;
    private volatile MusicTrack? _track;
    private volatile MusicTrack? _lastPlaying;
    private DateTimeOffset _pausedSince = DateTimeOffset.MaxValue;
    private volatile string? _coverUrl;
    private string? _coverKey;
    private DateTimeOffset _songSeen;
    private bool _uiActive;
    private bool _pageVisible;
    private string? _loadedCover;

    [ObservableProperty] private bool _isSharing;
    [ObservableProperty] private bool _hasTrack;
    [ObservableProperty] private string _detectStatus = "YouTube Music bekleniyor…";
    [ObservableProperty] private string _previewDetails = "";
    [ObservableProperty] private string? _previewState;
    [ObservableProperty] private string? _previewLargeText;
    [ObservableProperty] private string _elapsedText = "0:00";
    [ObservableProperty] private string _totalText = "0:00";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _showProgressBar;
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private ImageSource? _coverImage;
    [ObservableProperty] private string _coverStatus = "";
    [ObservableProperty] private string _appDisplayName = "YouTube Music";
    [ObservableProperty] private ImageSource? _appIcon;
    [ObservableProperty] private string _appLookupStatus = "";

    public MusicViewModel(MusicSettings settings, Action save, Action invalidate)
    {
        _s = settings;
        _save = save;
        _invalidate = invalidate;
        _isSharing = settings.Enabled;

        _tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) => UpdateProgress();
        _grace = new DispatcherTimer { Interval = PauseGrace };
        _grace.Tick += (_, _) =>
        {
            _grace.Stop();
            _invalidate();
        };
    }

    public ObservableCollection<SessionRow> Sessions { get; } = new();
    public PlaceholderInfo[] PlaceholderList => MusicActivity.Placeholders;

    /// <summary>Paylaşım açık mı değişti; MainViewModel yayını başlatır/durdurur.</summary>
    public event Action? SharingChanged;

    // ───────────── Ayarlar ─────────────

    public string ClientId
    {
        get => _s.ClientId;
        set
        {
            var digits = new string((value ?? "").Where(char.IsDigit).ToArray());
            if (digits == _s.ClientId) return;
            _s.ClientId = digits;
            OnPropertyChanged();
            Changed();
            _appLookup.Run(() => _ = LookupAppAsync());
        }
    }

    public string DetailsTemplate { get => _s.DetailsTemplate; set => SetText(v => _s.DetailsTemplate = v, value); }
    public string StateTemplate { get => _s.StateTemplate; set => SetText(v => _s.StateTemplate = v, value); }
    public string LargeTextTemplate { get => _s.LargeTextTemplate; set => SetText(v => _s.LargeTextTemplate = v, value); }
    public string FallbackImage { get => _s.FallbackImage; set => SetText(v => _s.FallbackImage = v, value); }
    public string SmallImage { get => _s.SmallImage; set => SetText(v => _s.SmallImage = v, value); }
    public string SmallText { get => _s.SmallText; set => SetText(v => _s.SmallText = v, value); }
    public string ButtonLabel { get => _s.ButtonLabel; set => SetText(v => _s.ButtonLabel = v, value); }

    public StatusDisplay StatusDisplay { get => _s.StatusDisplay; set { _s.StatusDisplay = value; OnPropertyChanged(); Changed(); } }
    public bool FindCover { get => _s.FindCover; set { _s.FindCover = value; OnPropertyChanged(); OnTrackChanged(); Changed(); } }
    public bool ShowProgress { get => _s.ShowProgress; set { _s.ShowProgress = value; OnPropertyChanged(); Changed(); } }
    public bool ShowButton { get => _s.ShowButton; set { _s.ShowButton = value; OnPropertyChanged(); Changed(); } }
    public bool ShowPaused { get => _s.ShowPaused; set { _s.ShowPaused = value; OnPropertyChanged(); Changed(); } }

    public bool AcceptAnyBrowser
    {
        get => _s.AcceptAnyBrowser;
        set { _s.AcceptAnyBrowser = value; OnPropertyChanged(); _save(); _watcher?.Refresh(); }
    }

    public string MemberListText => StatusDisplay switch
    {
        StatusDisplay.State => "Dinliyor: " + (PreviewState ?? "sanatçı"),
        StatusDisplay.Details => "Dinliyor: " + (HasTrack ? PreviewDetails : "şarkı adı"),
        _ => "Dinliyor: " + AppDisplayName,
    };

    public bool HasButtonPreview => ShowButton && HasTrack;

    private void SetText(Action<string> set, string? value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        set(value ?? "");
        OnPropertyChanged(name);
        Changed();
    }

    private void Changed()
    {
        _save();
        RaisePreview();
        _invalidate();
    }

    internal void SetAllowed(string appId, bool allowed)
    {
        _s.AllowedApps.RemoveAll(a => string.Equals(a, appId, StringComparison.OrdinalIgnoreCase));
        if (allowed) _s.AllowedApps.Add(appId);
        _save();
        _watcher?.Refresh();
    }

    // ───────────── Komutlar ─────────────

    [RelayCommand]
    private void ToggleSharing() => SetSharing(!IsSharing);

    public void SetSharing(bool on)
    {
        IsSharing = on;
        _s.Enabled = on;
        _save();
        UpdateWatcher();
        SharingChanged?.Invoke();
        _invalidate();
    }

    // ───────────── Yaşam döngüsü ─────────────

    public void SetUiActive(bool active, bool pageVisible)
    {
        _uiActive = active;
        _pageVisible = active && pageVisible;
        UpdateWatcher();
        if (_pageVisible)
        {
            RaisePreview();
            _ = LoadCoverImageAsync();
            if (AppIcon == null) _ = LookupAppAsync();
            _tick.Start();
        }
        else
        {
            _tick.Stop();
            if (!active)
            {
                CoverImage = null;
                AppIcon = null;
                _loadedCover = null;
                Sessions.Clear();
            }
        }
    }

    public void UpdateWatcher()
    {
        var needed = IsSharing || _pageVisible;
        if (needed && _watcher == null)
        {
            _watcher = new MediaWatcher(IsAllowedApp, () => _s.AcceptAnyBrowser);
            _watcher.Changed += OnWatcherChanged;
            _ = _watcher.StartAsync();
        }
        else if (!needed && _watcher != null)
        {
            _watcher.Changed -= OnWatcherChanged;
            _watcher.Stop();
            _watcher = null;
            _track = null;
            _lastPlaying = null;
            Ui(OnTrackChanged);
        }
    }

    public void Shutdown()
    {
        _tick.Stop();
        _grace.Stop();
        if (_watcher == null) return;
        _watcher.Changed -= OnWatcherChanged;
        _watcher.Stop();
        _watcher = null;
    }

    private bool IsAllowedApp(string appId) =>
        _s.AllowedApps.Any(a => string.Equals(a, appId, StringComparison.OrdinalIgnoreCase));

    private void OnWatcherChanged()
    {
        var watcher = _watcher;
        if (watcher == null) return;
        var track = watcher.Current;
        var previous = _track;
        _track = track;
        if (track is { Playing: true }) _lastPlaying = track;
        Ui(() =>
        {
            if (watcher.Error != null) DetectStatus = watcher.Error;
            if (_pageVisible) SyncSessions(watcher);
            OnTrackChanged(previous);
        });
    }

    private void SyncSessions(MediaWatcher watcher)
    {
        var infos = watcher.Sessions;
        if (Sessions.Count == infos.Count && Sessions.Select(r => r.Info).SequenceEqual(infos)) return;
        Sessions.Clear();
        foreach (var info in infos) Sessions.Add(new SessionRow(info, IsAllowedApp(info.AppId), this));
    }

    private void OnTrackChanged() => OnTrackChanged(null);

    private void OnTrackChanged(MusicTrack? previous)
    {
        var track = _track;
        var now = DateTimeOffset.Now;

        if (track == null || track.Playing) _pausedSince = DateTimeOffset.MaxValue;
        else if (_pausedSince == DateTimeOffset.MaxValue) _pausedSince = now;

        var newSong = track != null && !track.SameSong(previous);
        if (newSong) _songSeen = now;

        if (track != null && FindCover)
        {
            var key = track.Artist + "\n" + track.Title;
            if (key != _coverKey)
            {
                _coverKey = key;
                _coverUrl = null;
                CoverStatus = "Kapak aranıyor…";
                _ = ResolveCoverAsync(key, track);
            }
        }
        else if (!FindCover)
        {
            _coverKey = null;
            _coverUrl = null;
            CoverStatus = "";
        }

        if (track != null && !track.Playing && !ShowPaused)
        {
            _grace.Stop();
            _grace.Start();
        }

        // Yeni şarkıda kapağı kısa bir süre bekle ki Discord'a iki kez gitmesin.
        if (!(newSong && FindCover && _coverUrl == null)) _invalidate();
        else _ = InvalidateLaterAsync(track!);

        RaisePreview();
        if (_pageVisible) _ = LoadCoverImageAsync();
    }

    private async Task InvalidateLaterAsync(MusicTrack track)
    {
        await Task.Delay(CoverWait);
        if (ReferenceEquals(_track, track) || track.SameSong(_track)) _invalidate();
    }

    private async Task ResolveCoverAsync(string key, MusicTrack track)
    {
        var url = await CoverArtService.FindAsync(track.Title, track.Artist);
        if (key != _coverKey) return;
        _coverUrl = url;
        CoverStatus = url != null ? "Kapak bulundu" : "Kapak bulunamadı — yedek görsel kullanılıyor";
        _invalidate();
        if (_pageVisible) _ = LoadCoverImageAsync();
    }

    private async Task LoadCoverImageAsync()
    {
        var url = _coverUrl ?? (ActivityBuilder.IsValidUrl(FallbackImage) ? FallbackImage : null);
        if (url == _loadedCover) return;
        _loadedCover = url;
        var image = url == null ? null : await ImageLoader.LoadAsync(url, 240);
        if (url == _loadedCover) CoverImage = image;
    }

    private async Task LookupAppAsync()
    {
        var id = ClientId;
        if (!ActivityBuilder.IsValidClientId(id))
        {
            AppDisplayName = "YouTube Music";
            AppIcon = null;
            AppLookupStatus = id.Length == 0 ? "Boş bırakırsan aktif profilin uygulaması kullanılır" : "Kimlik 17–20 haneli olmalı";
            RaisePreview();
            return;
        }

        AppLookupStatus = "Discord'da aranıyor…";
        var info = await DiscordApi.GetApplicationAsync(id);
        if (id != ClientId) return;
        AppDisplayName = info?.Name ?? "YouTube Music";
        AppLookupStatus = info == null
            ? "Uygulama bulunamadı — kimliği kontrol et"
            : info.Name.Contains("YouTube Music", StringComparison.OrdinalIgnoreCase)
                ? $"✓ {info.Name}"
                : $"✓ {info.Name} — Discord'da “{info.Name} dinliyor” yazar";
        AppIcon = _uiActive && info?.IconUrl is { } url ? await ImageLoader.LoadAsync(url, 128) : null;
        RaisePreview();
    }

    // ───────────── Yayın hedefi (arka plan iş parçacığından çağrılır) ─────────────

    /// <summary>Paylaşılacak şarkı: duraklatılmışsa kısa bir süre son çalanı, sonra (ayara göre) hiçbir şeyi.</summary>
    private MusicTrack? ShownTrack()
    {
        var track = _track;
        if (track == null) return null;
        if (track.Playing || ShowPaused) return track;
        var last = _lastPlaying;
        return DateTimeOffset.Now - _pausedSince < PauseGrace && last != null && last.SameSong(track) ? last : null;
    }

    public PresenceTarget? CreateTarget(PresenceProfile profile)
    {
        var track = ShownTrack();
        if (track == null) return null;
        var clientId = string.IsNullOrWhiteSpace(_s.ClientId) ? profile.ClientId : _s.ClientId;
        var cover = _coverUrl;
        if (_coverKey != track.Artist + "\n" + track.Title) cover = null;
        return new PresenceTarget("Müzik", clientId, _ => MusicActivity.Build(_s, track, cover),
            "Müzik için Uygulama Kimliği eksik — Müzik sayfasından gir");
    }

    public string IdleMessage => _track is { Playing: false } ? "Müzik duraklatıldı" : "YouTube Music bekleniyor";

    // ───────────── Önizleme ─────────────

    private void RaisePreview()
    {
        var track = _track;
        HasTrack = track != null;
        if (track == null)
        {
            DetectStatus = _watcher?.Error ?? "YouTube Music'te bir şarkı başlat — burada görünecek";
            PreviewDetails = "";
            PreviewState = null;
            PreviewLargeText = null;
            ShowProgressBar = false;
            IsPaused = false;
        }
        else
        {
            DetectStatus = track.Playing ? $"Çalıyor • {track.AppName}" : $"Duraklatıldı • {track.AppName}";
            PreviewDetails = MusicActivity.Details(_s, track);
            PreviewState = MusicActivity.State(_s, track);
            PreviewLargeText = MusicActivity.LargeText(_s, track);
            IsPaused = !track.Playing;
            ShowProgressBar = ShowProgress && track.HasDuration;
            UpdateProgress();
        }

        OnPropertyChanged(nameof(MemberListText));
        OnPropertyChanged(nameof(HasButtonPreview));
    }

    private void UpdateProgress()
    {
        var track = _track;
        if (track == null || !track.HasDuration) return;
        var pos = track.Position;
        ElapsedText = Format(pos);
        TotalText = Format(track.Duration);
        Progress = Math.Clamp(pos.TotalSeconds / track.Duration.TotalSeconds, 0, 1);
    }

    private static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    private static void Ui(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null) return;
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }
}
