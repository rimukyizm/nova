using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nova.Services;
using Windows.Media.Control;

namespace Nova.Music;

/// <summary>
/// Windows'un medya kontrollerini (GSMTC) izler: hangi uygulama ne çalıyor, kaçıncı saniyede,
/// çalıyor mu duraklatıldı mı. Aralarından YouTube Music olanı seçer. Olaylar arka plan
/// iş parçacığında gelir; <see cref="Changed"/> de orada tetiklenir.
/// </summary>
public sealed class MediaWatcher : IDisposable
{
    private const int PollMs = 5000;

    private readonly Func<string, bool> _isAllowed;
    private readonly Func<bool> _acceptAnyBrowser;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly Dictionary<string, DateTimeOffset> _sticky = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<GlobalSystemMediaTransportControlsSession> _subscribed = new();

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private Timer? _poll;
    private Timer? _debounce;
    private volatile bool _running;
    private volatile bool _again;
    private volatile MusicTrack? _current;
    private IReadOnlyList<MediaSessionInfo> _sessions = Array.Empty<MediaSessionInfo>();

    public MediaWatcher(Func<string, bool> isAllowed, Func<bool> acceptAnyBrowser)
    {
        _isAllowed = isAllowed;
        _acceptAnyBrowser = acceptAnyBrowser;
    }

    /// <summary>Şu an paylaşılabilecek YouTube Music şarkısı (yoksa null).</summary>
    public MusicTrack? Current => _current;

    /// <summary>Medya kontrollerinde görünen tüm uygulamalar.</summary>
    public IReadOnlyList<MediaSessionInfo> Sessions => _sessions;

    public bool IsRunning => _running;
    public string? Error { get; private set; }

    public event Action? Changed;

    public async Task StartAsync()
    {
        if (_running) return;
        _running = true;
        Error = null;
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (!_running) return;
            _manager = manager;
            manager.SessionsChanged += OnSessionsChanged;
            Resubscribe();
            _debounce = new Timer(_ => _ = RefreshAsync(), null, Timeout.Infinite, Timeout.Infinite);
            _poll = new Timer(_ => _ = RefreshAsync(), null, PollMs, PollMs);
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Log.Write("Medya oturumları okunamadı: " + ex.Message);
            Error = "Windows medya kontrollerine erişilemedi";
            Stop();
            Changed?.Invoke();
        }
    }

    public void Stop()
    {
        _running = false;
        _poll?.Dispose();
        _poll = null;
        _debounce?.Dispose();
        _debounce = null;

        lock (_gate)
        {
            if (_manager != null)
            {
                try { _manager.SessionsChanged -= OnSessionsChanged; }
                catch { /* yoksay */ }
            }

            UnsubscribeAll();
            _manager = null;
            _sticky.Clear();
        }

        _current = null;
        _sessions = Array.Empty<MediaSessionInfo>();
    }

    public void Dispose() => Stop();

    /// <summary>Ayarlar değişti; hemen yeniden değerlendir.</summary>
    public void Refresh() => Schedule(50);

    private void Schedule(int delayMs)
    {
        if (!_running) return;
        try { _debounce?.Change(delayMs, Timeout.Infinite); }
        catch (ObjectDisposedException) { /* durduruldu */ }
    }

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        Resubscribe();
        Schedule(150);
    }

    private void OnSessionEvent<T>(GlobalSystemMediaTransportControlsSession sender, T args) => Schedule(250);

    private void Resubscribe()
    {
        lock (_gate)
        {
            UnsubscribeAll();
            if (_manager == null) return;
            IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions;
            try { sessions = _manager.GetSessions(); }
            catch { return; }

            foreach (var session in sessions)
            {
                try
                {
                    session.MediaPropertiesChanged += OnSessionEvent;
                    session.PlaybackInfoChanged += OnSessionEvent;
                    session.TimelinePropertiesChanged += OnSessionEvent;
                    _subscribed.Add(session);
                }
                catch
                {
                    // kapanmış oturum
                }
            }
        }
    }

    private void UnsubscribeAll()
    {
        foreach (var session in _subscribed)
        {
            try
            {
                session.MediaPropertiesChanged -= OnSessionEvent;
                session.PlaybackInfoChanged -= OnSessionEvent;
                session.TimelinePropertiesChanged -= OnSessionEvent;
            }
            catch
            {
                // yoksay
            }
        }

        _subscribed.Clear();
    }

    private async Task RefreshAsync()
    {
        if (!_running) return;
        if (!await _refreshLock.WaitAsync(0))
        {
            _again = true;
            return;
        }

        try
        {
            do
            {
                _again = false;
                await RefreshCoreAsync();
            } while (_again && _running);
        }
        catch (Exception ex)
        {
            Log.Write("Medya yenileme hatası: " + ex.Message);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task RefreshCoreAsync()
    {
        var manager = _manager;
        if (manager == null) return;

        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions;
        try { sessions = manager.GetSessions(); }
        catch { return; }

        var now = DateTimeOffset.Now;
        List<WindowScanner.WindowTitle>? windows = null;
        var infos = new List<MediaSessionInfo>(sessions.Count);
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Candidate? best = null;

        foreach (var session in sessions)
        {
            string appId;
            try { appId = session.SourceAppUserModelId ?? ""; }
            catch { continue; }
            present.Add(appId);

            GlobalSystemMediaTransportControlsSessionMediaProperties? props = null;
            try { props = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)); }
            catch { /* oturum kapanıyor olabilir */ }

            var title = props?.Title?.Trim() ?? "";
            var artist = props?.Artist?.Trim() ?? "";
            var album = props?.AlbumTitle?.Trim() ?? "";

            bool playing;
            GlobalSystemMediaTransportControlsSessionTimelineProperties? timeline = null;
            try
            {
                playing = session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                timeline = session.GetTimelineProperties();
            }
            catch
            {
                continue;
            }

            var (isYtm, reason) = Classify(appId, title, ref windows, now);
            infos.Add(new MediaSessionInfo(appId, AppNames.Pretty(appId), title, artist, playing, isYtm, reason, AppNames.IsBrowser(appId)));

            if (!isYtm || title.Length == 0) continue;
            var candidate = new Candidate(appId, title, artist, album, playing, timeline);
            if (best == null || (candidate.Playing && !best.Playing)) best = candidate;
        }

        lock (_gate)
        {
            foreach (var key in _sticky.Keys.Where(k => !present.Contains(k)).ToList()) _sticky.Remove(key);
        }

        var track = best == null ? null : BuildTrack(best, now);
        var sessionsChanged = !infos.SequenceEqual(_sessions);
        var trackChanged = !Equals(track, _current);
        _current = track;
        _sessions = infos;

        try { _poll?.Change(sessions.Count > 0 ? PollMs : Timeout.Infinite, sessions.Count > 0 ? PollMs : Timeout.Infinite); }
        catch (ObjectDisposedException) { /* durduruldu */ }

        if (sessionsChanged || trackChanged) Changed?.Invoke();
    }

    private MusicTrack BuildTrack(Candidate c, DateTimeOffset now)
    {
        var duration = TimeSpan.Zero;
        var position = TimeSpan.Zero;
        if (c.Timeline != null)
        {
            duration = c.Timeline.EndTime - c.Timeline.StartTime;
            position = c.Timeline.Position - c.Timeline.StartTime;
            var updated = c.Timeline.LastUpdatedTime;
            var age = now - updated;
            // Konum, son güncellemeden bu yana geçen süre kadar ilerlemiştir (çalıyorsa).
            if (c.Playing && age > TimeSpan.Zero && age < (duration > TimeSpan.Zero ? duration + TimeSpan.FromSeconds(10) : TimeSpan.FromHours(1)))
                position += age;
        }

        if (duration < TimeSpan.Zero) duration = TimeSpan.Zero;
        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        if (duration > TimeSpan.Zero && position > duration) position = duration;

        var startedAt = now - position;
        var pausedAt = c.Playing ? TimeSpan.Zero : position;
        var track = new MusicTrack(c.AppId, AppNames.Pretty(c.AppId), c.Title, c.Artist, c.Album, duration, c.Playing,
            startedAt, pausedAt);

        // Küçük sapmalarda önceki değerleri koru: aynı şarkı aynı yerden sürüyorsa Discord'a yeni güncelleme gitmesin.
        var prev = _current;
        if (prev != null && prev.SameSong(track) && prev.Playing == track.Playing)
        {
            if (track.Playing && Math.Abs((prev.StartedAt - startedAt).TotalSeconds) < 2.5)
                track = track with { StartedAt = prev.StartedAt };
            else if (!track.Playing && Math.Abs((prev.PausedAt - pausedAt).TotalSeconds) < 1.5)
                track = track with { PausedAt = prev.PausedAt, StartedAt = prev.StartedAt };
        }

        if (!track.Playing && prev != null && prev.SameSong(track) && !prev.Playing)
            track = track with { StartedAt = prev.StartedAt };

        return track;
    }

    private (bool IsYtm, string Reason) Classify(string appId, string title, ref List<WindowScanner.WindowTitle>? windows, DateTimeOffset now)
    {
        if (_isAllowed(appId)) return (true, "Elle eklendi");
        if (AppNames.IsYouTubeMusicApp(appId)) return (true, "YouTube Music uygulaması");

        var browser = AppNames.BrowserProcess(appId);
        if (browser == null) return (false, "YouTube Music değil");

        windows ??= WindowScanner.FindYouTubeWindows();
        var ytmWindow = false;
        var youtubeVideo = false;
        var shortTitle = title.Length > 24 ? title[..24] : title;
        foreach (var w in windows)
        {
            if (w.Process != browser) continue;
            if (w.Title.Contains("YouTube Music", StringComparison.OrdinalIgnoreCase)) ytmWindow = true;
            else if (shortTitle.Length > 0 && w.Title.Contains(" - YouTube", StringComparison.OrdinalIgnoreCase) &&
                     w.Title.Contains(shortTitle, StringComparison.OrdinalIgnoreCase))
                youtubeVideo = true;
        }

        lock (_gate)
        {
            if (youtubeVideo)
            {
                // Aynı başlık normal YouTube sekmesinde açık: bu bir video, YouTube Music değil.
                _sticky.Remove(appId);
                return _acceptAnyBrowser() ? (true, "Tarayıcı medyası") : (false, "YouTube videosu (Music değil)");
            }

            if (ytmWindow)
            {
                _sticky[appId] = now;
                return (true, "YouTube Music sekmesi");
            }

            if (_sticky.ContainsKey(appId)) return (true, "YouTube Music (arka plan sekmesi)");
        }

        return _acceptAnyBrowser()
            ? (true, "Tarayıcı medyası")
            : (false, "YouTube Music sekmesi görünmüyor");
    }

    private sealed record Candidate(
        string AppId,
        string Title,
        string Artist,
        string Album,
        bool Playing,
        GlobalSystemMediaTransportControlsSessionTimelineProperties? Timeline);
}

/// <summary>Medya oturumu kimliklerinden (AUMID) uygulama adı ve türü çıkarır.</summary>
public static class AppNames
{
    private static readonly (string Key, string Process, string Name)[] Browsers =
    {
        ("msedge", "msedge", "Microsoft Edge"),
        ("chrome", "chrome", "Google Chrome"),
        ("brave", "brave", "Brave"),
        ("opera", "opera", "Opera"),
        ("vivaldi", "vivaldi", "Vivaldi"),
        ("firefox", "firefox", "Firefox"),
        ("308046b0af4a39cb", "firefox", "Firefox"),
        ("yandex", "browser", "Yandex"),
        ("thorium", "thorium", "Thorium"),
        ("chromium", "chromium", "Chromium"),
    };

    public static bool IsYouTubeMusicApp(string appId)
    {
        var id = appId.ToLowerInvariant();
        return id.Contains("cinhimbnkkaeohfgghhklpknlkffjgod") || // YouTube Music web uygulaması (PWA)
               (id.Contains("youtube") && id.Contains("music")) ||
               id.Contains("ytmdesktop") || id.Contains("ytmusic") || id.Contains("ytm-");
    }

    public static string? BrowserProcess(string appId)
    {
        var id = appId.ToLowerInvariant();
        foreach (var b in Browsers)
            if (id.Contains(b.Key)) return b.Process;
        return null;
    }

    public static bool IsBrowser(string appId) => BrowserProcess(appId) != null;

    public static string Pretty(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return "Bilinmeyen uygulama";
        if (IsYouTubeMusicApp(appId)) return "YouTube Music";
        var id = appId.ToLowerInvariant();
        foreach (var b in Browsers)
            if (id.Contains(b.Key)) return b.Name;

        var name = appId;
        var bang = name.LastIndexOf('!');
        if (bang >= 0 && bang < name.Length - 1) name = name[(bang + 1)..];
        name = name.Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        if (slash >= 0) name = name[(slash + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length > 40) name = name[..40];
        return name.Length == 0 ? appId : char.ToUpperInvariant(name[0]) + name[1..];
    }
}
