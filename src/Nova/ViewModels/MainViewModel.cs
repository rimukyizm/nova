using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nova.Discord;
using Nova.Models;
using Nova.Services;
using Nova.Themes;

namespace Nova.ViewModels;

public sealed partial class AccentChoice : ObservableObject
{
    [ObservableProperty] private bool _isSelected;

    public AccentChoice(AccentOption option) => Option = option;
    public AccentOption Option { get; }
    public string Key => Option.Key;
    public string Name => Option.Name;
    public Brush Swatch => Option.SwatchGradient;
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Debouncer _save = new(TimeSpan.FromMilliseconds(700));
    private readonly DispatcherTimer _clock;
    private readonly DispatcherTimer _toastTimer;
    private readonly DispatcherTimer _updateTimer;
    private readonly DateTimeOffset _previewStart = DateTimeOffset.Now;
    private volatile PresenceProfile _active;
    private Action? _dialogAction;
    private string? _avatarUrl;

    [ObservableProperty] private ProfileViewModel _selectedProfile;
    [ObservableProperty] private string _currentPage = "studio";

    [ObservableProperty] private bool _isPresenting;
    [ObservableProperty] private PresenceState _connectionState = PresenceState.Idle;
    [ObservableProperty] private string _statusText = "Yayın kapalı";
    [ObservableProperty] private string? _userDisplayName;
    [ObservableProperty] private string? _userHandle;
    [ObservableProperty] private ImageSource? _userAvatar;
    [ObservableProperty] private string _lastUpdateText = "";

    [ObservableProperty] private string? _toastMessage;
    [ObservableProperty] private bool _isToastVisible;

    [ObservableProperty] private bool _isDialogOpen;
    [ObservableProperty] private string _dialogTitle = "";
    [ObservableProperty] private string _dialogMessage = "";
    [ObservableProperty] private string _dialogConfirmText = "Tamam";

    [ObservableProperty] private string _updateStatus = "";
    [ObservableProperty] private bool _isUpdateReady;
    [ObservableProperty] private string? _updateVersion;
    [ObservableProperty] private bool _isCheckingUpdates;
    [ObservableProperty] private string _updateFeedText = "";

    [ObservableProperty] private ImageSource? _backgroundImage;
    [ObservableProperty] private bool _isCutoutBackground = true;
    [ObservableProperty] private Thickness _cutoutMargin;

    public MainViewModel(AppSettings settings)
    {
        _settings = settings;

        foreach (var profile in settings.Profiles) Profiles.Add(CreateProfileVm(profile));
        _selectedProfile = Profiles.FirstOrDefault(p => p.Id == settings.ActiveProfileId) ?? Profiles[0];
        _active = _selectedProfile.Model;

        Presence = new PresenceService(ResolvePresence);
        Music = new MusicViewModel(settings.Music, Save, () => Presence?.Invalidate());
        Music.SharingChanged += () => _ = SyncPresenceRunningAsync();
        Presence.Changed += () => Ui(SyncPresence);
        Presence.Notice += message => Ui(() => ShowToast(message));

        Updates = new UpdateService(settings.UpdateFeedOverride);
        Updates.Changed += () => Ui(SyncUpdates);
        _updateFeedText = settings.UpdateFeedOverride;

        BackgroundOptions = new List<BackgroundOption>
        {
            new("crown", "Altın Taç", "Assets/Backgrounds/crown.png", true, new Thickness(0, 36, 0, 0)),
            new("silver", "Gümüş", "Assets/Backgrounds/silver.png", true, new Thickness(0, 36, 0, 0)),
            new("standing", "Nowa", "Assets/Backgrounds/standing.png", true, new Thickness(0, 70, 330, 0)),
            new("noir", "Gece", "Assets/Backgrounds/noir.jpg", false, default),
            new("amethyst", "Ametist", "Assets/Backgrounds/amethyst.jpg", false, default),
            new("sakura", "Sakura", "Assets/Backgrounds/sakura.jpg", false, default),
            new("custom", "Kendi görselin", null, false, default),
        };

        Accents = ThemeManager.Accents.Select(a => new AccentChoice(a)).ToList();

        _clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => SelectedProfile.Tick(SessionStartForPreview);

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.4) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            IsToastVisible = false;
        };

        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(3) };
        _updateTimer.Tick += (_, _) =>
        {
            if (AutoUpdate) _ = Updates.CheckAsync(false);
        };

        ApplyAccent();
        SyncUpdates();
    }

    /// <summary>
    /// Pencere açıkken görselleri yükler ve önizleme saatini çalıştırır; pencere kapanınca
    /// hepsini bırakır. Böylece tepsideki Nova yalnızca Discord bağlantısını taşır.
    /// </summary>
    public bool IsUiActive { get; private set; }

    public void SetUiActive(bool active)
    {
        if (IsUiActive == active) return;
        IsUiActive = active;
        if (active)
        {
            foreach (var option in BackgroundOptions)
            {
                if (option.Resource != null)
                    option.Thumb = ImageLoader.LoadPack($"Assets/Backgrounds/{Path.GetFileNameWithoutExtension(option.Resource)}_thumb.jpg", 320);
            }

            ApplyBackground();
            _avatarUrl = null;
            SyncPresence();
            SelectedProfile.Tick(SessionStartForPreview);
            SelectedProfile.ActivateRemote();
            Music.SetUiActive(true, CurrentPage == "music");
            _clock.Start();
        }
        else
        {
            _clock.Stop();
            BackgroundImage = null;
            UserAvatar = null;
            _avatarUrl = null;
            foreach (var option in BackgroundOptions) option.Thumb = null;
            foreach (var profile in Profiles) profile.ReleaseImages();
            Music.SetUiActive(false, false);
            ImageLoader.Clear();
        }
    }

    public ObservableCollection<ProfileViewModel> Profiles { get; } = new();
    public PresenceService Presence { get; }
    public MusicViewModel Music { get; }
    public UpdateService Updates { get; }
    public IReadOnlyList<BackgroundOption> BackgroundOptions { get; }
    public IReadOnlyList<AccentChoice> Accents { get; }
    public IReadOnlyList<PlaceholderInfo> PlaceholderList => ActivityBuilder.Placeholders;
    public string AppVersion => Updates.CurrentVersion;
    public string DataFolder => SettingsStore.DataDir;

    /// <summary>App katmanının dinlediği istekler.</summary>
    public event Action? ExitRequested;
    public event Action? RestartForUpdateRequested;
    public event Action<string>? UpdateDownloaded;
    public event Action? TrayStateChanged;

    private DateTimeOffset SessionStartForPreview => Presence.IsRunning ? Presence.SessionStart : _previewStart;

    // ───────────── Ayarlar (doğrudan bağlanan) ─────────────

    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set
        {
            _settings.StartWithWindows = value;
            StartupService.Set(value);
            OnPropertyChanged();
            Save();
        }
    }

    public bool StartMinimized
    {
        get => _settings.StartMinimized;
        set { _settings.StartMinimized = value; OnPropertyChanged(); Save(); }
    }

    public bool CloseToTray
    {
        get => _settings.CloseToTray;
        set { _settings.CloseToTray = value; OnPropertyChanged(); Save(); }
    }

    public bool AutoConnect
    {
        get => _settings.AutoConnect;
        set { _settings.AutoConnect = value; OnPropertyChanged(); Save(); }
    }

    public bool AutoUpdate
    {
        get => _settings.AutoUpdate;
        set
        {
            _settings.AutoUpdate = value;
            OnPropertyChanged();
            Save();
            if (value) _ = Updates.CheckAsync(false);
        }
    }

    public bool Animations
    {
        get => _settings.Animations;
        set { _settings.Animations = value; OnPropertyChanged(); Save(); }
    }

    public double BackgroundDim
    {
        get => _settings.BackgroundDim;
        set { _settings.BackgroundDim = Math.Clamp(value, 0, 0.9); OnPropertyChanged(); Save(); }
    }

    public double BackgroundBlur
    {
        get => _settings.BackgroundBlur;
        set { _settings.BackgroundBlur = Math.Clamp(value, 0, 40); OnPropertyChanged(); Save(); }
    }

    public bool CloseToTraySetting => _settings.CloseToTray;
    public bool ShouldStartHidden => _settings.StartMinimized;
    public bool ShouldAutoConnect => _settings.AutoConnect;
    public bool WasPresenting => _settings.WasPresenting;

    // ───────────── Başlatma ─────────────

    public void StartBackgroundWork(bool resumePresence)
    {
        StartupService.Refresh(_settings.StartWithWindows);
        if (resumePresence || _settings.AutoConnect) StartPresence();
        if (Music.IsSharing)
        {
            Music.UpdateWatcher();
            Presence.Start();
        }
        _updateTimer.Start();
        if (_settings.AutoUpdate)
        {
            var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            first.Tick += (_, _) =>
            {
                first.Stop();
                _ = Updates.CheckAsync(false);
            };
            first.Start();
        }
    }

    // ───────────── Komutlar ─────────────

    [RelayCommand]
    private async Task TogglePresence()
    {
        if (IsPresenting) await StopPresenceAsync();
        else StartPresence();
    }

    public void StartPresence()
    {
        if (!ActivityBuilder.IsValidClientId(SelectedProfile.ClientId))
        {
            CurrentPage = "studio";
            ShowToast("Önce Discord Uygulama Kimliğini gir — Rehber'de nasıl alınacağı anlatılıyor");
        }

        IsPresenting = true;
        Presence.Start();
        _settings.WasPresenting = true;
        Save();
        SyncPresence();
    }

    public async Task StopPresenceAsync(bool remember = true)
    {
        IsPresenting = false;
        if (remember)
        {
            _settings.WasPresenting = false;
            Save();
        }

        await SyncPresenceRunningAsync();
    }

    /// <summary>Profil ya da müzik paylaşımından biri açıksa yayın döngüsü çalışır.</summary>
    private async Task SyncPresenceRunningAsync()
    {
        if (IsPresenting || Music.IsSharing) Presence.Start();
        else await Presence.StopAsync();
        SyncPresence();
    }

    /// <summary>Kapanışta: ayarları değiştirmeden her şeyi durdurur.</summary>
    public async Task ShutdownAsync()
    {
        Music.Shutdown();
        await Presence.StopAsync();
    }

    /// <summary>Yayın döngüsü her turda sorar: müzik çalıyorsa müzik, yoksa profil, o da yoksa bekle.</summary>
    private PresencePlan ResolvePresence()
    {
        var profile = _active.Clone();
        if (Music.IsSharing && Music.CreateTarget(profile) is { } music) return new PresencePlan(music, "");
        if (IsPresenting)
        {
            var dynamic = ActivityBuilder.HasDynamicContent(profile) || profile.Timestamp == TimestampMode.Countdown;
            var target = new PresenceTarget("Profil", profile.ClientId,
                user => ActivityBuilder.Build(profile, new PlaceholderContext(profile.Name, user, Presence.SessionStart)),
                "Uygulama Kimliği eksik — Stüdyo'dan girin", dynamic ? 30_000 : System.Threading.Timeout.Infinite);
            return new PresencePlan(target, "");
        }

        return new PresencePlan(null, Music.IsSharing ? Music.IdleMessage : "Yayın kapalı");
    }

    [RelayCommand]
    private void Navigate(string page) => CurrentPage = page;

    partial void OnCurrentPageChanged(string value)
    {
        if (IsUiActive) Music.SetUiActive(true, value == "music");
    }

    [RelayCommand]
    private void AddProfile()
    {
        var number = Profiles.Count + 1;
        var name = $"Profil {number}";
        while (Profiles.Any(p => p.Name == name)) name = $"Profil {++number}";
        var model = new PresenceProfile
        {
            Name = name,
            ClientId = SelectedProfile.ClientId,
            Details = "Yeni bir hikâye",
            State = "{saat}",
        };
        AddAndSelect(model);
        ShowToast($"“{name}” oluşturuldu");
    }

    [RelayCommand]
    private void DuplicateProfile()
    {
        var copy = SelectedProfile.Model.Clone(SelectedProfile.Name + " (kopya)");
        AddAndSelect(copy);
        ShowToast("Profil kopyalandı");
    }

    [RelayCommand]
    private void DeleteProfile()
    {
        if (Profiles.Count <= 1)
        {
            ShowToast("En az bir profil kalmalı");
            return;
        }

        var target = SelectedProfile;
        Confirm("Profili sil", $"“{target.Name}” profili kalıcı olarak silinecek. Emin misin?", "Sil", () =>
        {
            var index = Profiles.IndexOf(target);
            Profiles.Remove(target);
            _settings.Profiles.Remove(target.Model);
            SelectedProfile = Profiles[Math.Clamp(index - 1, 0, Profiles.Count - 1)];
            Save();
            ShowToast("Profil silindi");
        });
    }

    [RelayCommand]
    private void SelectBackground(string key)
    {
        // "Kendi görselin" her tıklamada yeni görsel sorar; vazgeçilirse varsa mevcut görsel kullanılır.
        if (key == "custom")
        {
            if (ChooseCustomBackgroundCore()) return;
            if (string.IsNullOrEmpty(_settings.CustomBackgroundPath) || !File.Exists(_settings.CustomBackgroundPath)) return;
        }

        _settings.Background = key;
        if (IsUiActive) ApplyBackground();
        Save();
    }

    [RelayCommand]
    private void ChooseCustomBackground() => ChooseCustomBackgroundCore();

    private bool ChooseCustomBackgroundCore()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Arka plan görseli seç",
            Filter = "Görseller|*.png;*.jpg;*.jpeg;*.bmp;*.webp|Tüm dosyalar|*.*",
        };
        if (dialog.ShowDialog() != true) return false;

        try
        {
            var dir = Path.Combine(SettingsStore.DataDir, "backgrounds");
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, $"custom-{DateTime.Now:yyyyMMddHHmmssfff}{Path.GetExtension(dialog.FileName)}");
            File.Copy(dialog.FileName, target, overwrite: true);
            foreach (var old in Directory.GetFiles(dir, "custom-*").Where(f => f != target))
            {
                try { File.Delete(old); }
                catch { /* kullanımda olabilir */ }
            }

            _settings.CustomBackgroundPath = target;
            _settings.Background = "custom";
            ApplyBackground();
            Save();
            ShowToast("Arka plan güncellendi");
            return true;
        }
        catch (Exception ex)
        {
            ShowToast("Görsel kopyalanamadı: " + ex.Message);
            return false;
        }
    }

    [RelayCommand]
    private void SelectAccent(string key)
    {
        _settings.Accent = key;
        ApplyAccent();
        Save();
    }

    [RelayCommand]
    private async Task CheckUpdates()
    {
        if (!Updates.IsInstalled)
        {
            ShowToast("Güncellemeler kurulu Nova'da çalışır (Setup ile yükleyin)");
            return;
        }

        if (string.IsNullOrWhiteSpace(Updates.Feed))
        {
            ShowToast("Önce bir güncelleme kaynağı girin");
            return;
        }

        await Updates.CheckAsync(true);
        if (!Updates.IsReady) ShowToast(Updates.Status);
    }

    [RelayCommand]
    private void ApplyUpdate() => RestartForUpdateRequested?.Invoke();

    [RelayCommand]
    private void ApplyUpdateFeed()
    {
        _settings.UpdateFeedOverride = UpdateFeedText.Trim();
        Save();
        Updates.Configure(_settings.UpdateFeedOverride);
        ShowToast(string.IsNullOrEmpty(_settings.UpdateFeedOverride)
            ? "Varsayılan güncelleme kaynağı kullanılacak"
            : "Güncelleme kaynağı kaydedildi");
        _ = Updates.CheckAsync(true);
    }

    [RelayCommand]
    private void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast("Açılamadı: " + ex.Message);
        }
    }

    [RelayCommand]
    private void OpenDataFolder() => OpenUrl(SettingsStore.DataDir);

    [RelayCommand]
    private void ExportProfiles()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Profilleri dışa aktar",
            FileName = $"nova-profiller-{DateTime.Now:yyyyMMdd}.json",
            Filter = "Nova profilleri|*.json",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(_settings.Profiles, SettingsStore.JsonOptions));
            ShowToast($"{_settings.Profiles.Count} profil dışa aktarıldı");
        }
        catch (Exception ex)
        {
            ShowToast("Dışa aktarılamadı: " + ex.Message);
        }
    }

    [RelayCommand]
    private void ImportProfiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Profilleri içe aktar",
            Filter = "Nova profilleri|*.json|Tüm dosyalar|*.*",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var imported = JsonSerializer.Deserialize<List<PresenceProfile>>(File.ReadAllText(dialog.FileName), SettingsStore.JsonOptions)
                           ?? new List<PresenceProfile>();
            var count = 0;
            foreach (var profile in imported.Where(p => p != null))
            {
                var fresh = profile.Clone();
                var temp = new AppSettings { Profiles = { fresh } };
                SettingsStore.Normalize(temp);
                AddAndSelect(fresh);
                count++;
            }

            ShowToast(count > 0 ? $"{count} profil içe aktarıldı" : "Dosyada profil bulunamadı");
        }
        catch (Exception ex)
        {
            ShowToast("İçe aktarılamadı: " + ex.Message);
        }
    }

    [RelayCommand]
    private void DialogConfirm()
    {
        IsDialogOpen = false;
        var action = _dialogAction;
        _dialogAction = null;
        action?.Invoke();
    }

    [RelayCommand]
    private void DialogCancel()
    {
        IsDialogOpen = false;
        _dialogAction = null;
    }

    [RelayCommand]
    private void Exit() => ExitRequested?.Invoke();

    // ───────────── Yardımcılar ─────────────

    public void SelectProfileById(string id)
    {
        var match = Profiles.FirstOrDefault(p => p.Id == id);
        if (match != null) SelectedProfile = match;
    }

    public void ShowToast(string message)
    {
        ToastMessage = message;
        IsToastVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    public void Confirm(string title, string message, string confirmText, Action action)
    {
        DialogTitle = title;
        DialogMessage = message;
        DialogConfirmText = confirmText;
        _dialogAction = action;
        IsDialogOpen = true;
    }

    public void Save() => _save.Run(() => SettingsStore.Save(_settings));

    public void FlushSave()
    {
        _save.Flush();
        SettingsStore.Save(_settings);
    }

    public void MarkPresenting(bool presenting) => _settings.WasPresenting = presenting;

    private void AddAndSelect(PresenceProfile model)
    {
        _settings.Profiles.Add(model);
        var vm = CreateProfileVm(model);
        Profiles.Add(vm);
        SelectedProfile = vm;
        Save();
    }

    private ProfileViewModel CreateProfileVm(PresenceProfile model)
    {
        var vm = new ProfileViewModel(model, () => new PlaceholderContext(model.Name, Presence?.User?.DisplayName, SessionStartForPreview));
        vm.Changed += OnProfileChanged;
        return vm;
    }

    private void OnProfileChanged(ProfileViewModel profile, bool identity)
    {
        Save();
        if (ReferenceEquals(profile, SelectedProfile))
        {
            Presence.Invalidate();
            TrayStateChanged?.Invoke();
        }
    }

    partial void OnSelectedProfileChanged(ProfileViewModel value)
    {
        if (value == null) return;
        _active = value.Model;
        _settings.ActiveProfileId = value.Id;
        Presence.Invalidate(resetSession: true);
        value.Tick(SessionStartForPreview);
        value.ActivateRemote();
        value.RaisePreview();
        Save();
        TrayStateChanged?.Invoke();
    }

    private void SyncPresence()
    {
        var running = IsPresenting || Music.IsSharing;
        ConnectionState = running ? Presence.State : PresenceState.Idle;
        StatusText = running ? FriendlyStatus() : "Yayın kapalı";

        var user = Presence.User;
        UserDisplayName = user?.DisplayName;
        UserHandle = user == null ? null : "@" + user.Username;
        if (IsUiActive && user?.AvatarUrl != _avatarUrl)
        {
            _avatarUrl = user?.AvatarUrl;
            if (_avatarUrl == null) UserAvatar = null;
            else _ = LoadAvatarAsync(_avatarUrl);
        }

        LastUpdateText = Presence.LastUpdate is { } t && running ? $"Son güncelleme {t.LocalDateTime:HH:mm:ss}" : "";
        SelectedProfile.RaisePreview();
        TrayStateChanged?.Invoke();
    }

    private string FriendlyStatus() => Presence.State switch
    {
        PresenceState.Connected => Presence.StatusMessage is "Bağlı" or "Yayında"
            ? Presence.ActiveSource == "Müzik" ? "Müzik yayında" : "Yayında"
            : Presence.StatusMessage,
        PresenceState.Connecting => "Bağlanıyor…",
        _ => Presence.StatusMessage,
    };

    private async Task LoadAvatarAsync(string url)
    {
        var image = await ImageLoader.LoadAsync(url, 128);
        if (url == _avatarUrl) UserAvatar = image;
    }

    private void SyncUpdates()
    {
        UpdateStatus = Updates.Status;
        IsCheckingUpdates = Updates.IsBusy;
        var wasReady = IsUpdateReady;
        IsUpdateReady = Updates.IsReady;
        UpdateVersion = Updates.PendingVersion;
        OnPropertyChanged(nameof(AppVersion));
        if (!wasReady && IsUpdateReady && UpdateVersion != null) UpdateDownloaded?.Invoke(UpdateVersion);
    }

    private void ApplyAccent()
    {
        ThemeManager.Apply(_settings.Accent);
        foreach (var a in Accents) a.IsSelected = a.Key == ThemeManager.Find(_settings.Accent).Key;
    }

    private void ApplyBackground()
    {
        var option = BackgroundOptions.FirstOrDefault(o => o.Key == _settings.Background) ?? BackgroundOptions[0];
        if (option.IsCustom && !File.Exists(_settings.CustomBackgroundPath)) option = BackgroundOptions[0];
        foreach (var o in BackgroundOptions) o.IsSelected = ReferenceEquals(o, option);

        IsCutoutBackground = option.IsCutout;
        CutoutMargin = option.CutoutMargin;
        if (option.IsCustom)
        {
            var path = _settings.CustomBackgroundPath;
            BackgroundImage = null;
            _ = LoadCustomAsync(path);
            var custom = BackgroundOptions.First(o => o.IsCustom);
            _ = SetCustomThumbAsync(custom, path);
        }
        else
        {
            BackgroundImage = ImageLoader.LoadPack(option.Resource!);
        }
    }

    private async Task LoadCustomAsync(string path)
    {
        var image = await ImageLoader.LoadAsync(path, 2200);
        if (_settings.CustomBackgroundPath == path) BackgroundImage = image;
    }

    private static async Task SetCustomThumbAsync(BackgroundOption option, string path) =>
        option.Thumb = await ImageLoader.LoadAsync(path, 320);

    private static void Ui(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null) return;
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }
}
