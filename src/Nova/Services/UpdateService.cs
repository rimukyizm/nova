using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace Nova.Services;

/// <summary>
/// Velopack tabanlı otomatik güncelleme. Kaynak; GitHub deposu, bir web adresi
/// ya da yerel/ağ klasörü olabilir. İndirilen güncelleme uygulama yeniden
/// başlarken (veya kullanıcı isterse hemen) kurulur.
/// </summary>
public sealed class UpdateService
{
    private readonly SemaphoreSlim _busy = new(1, 1);
    private UpdateManager? _manager;
    private UpdateInfo? _pending;

    public UpdateService(string? feedOverride) => Configure(feedOverride);

    public event Action? Changed;

    /// <summary>Güncelleme indirildi ve kuruluma hazır (sürüm numarası ile).</summary>
    public event Action<string>? UpdateReady;

    public string CurrentVersion { get; private set; } = "1.0.0";
    public bool IsInstalled { get; private set; }
    public string Feed { get; private set; } = "";
    public string Status { get; private set; } = "";
    public bool IsReady => _pending != null;
    public bool IsBusy { get; private set; }
    public string? PendingVersion => _pending?.TargetFullRelease.Version.ToString();

    public static string BuiltInFeed =>
        typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "NovaUpdateFeed")?.Value ?? "";

    public void Configure(string? feedOverride)
    {
        Feed = string.IsNullOrWhiteSpace(feedOverride) ? BuiltInFeed : feedOverride.Trim();
        _manager = null;
        _pending = null;

        var asmVersion = typeof(UpdateService).Assembly.GetName().Version;
        CurrentVersion = asmVersion == null ? "1.0.0" : $"{asmVersion.Major}.{asmVersion.Minor}.{asmVersion.Build}";

        try
        {
            var probe = new UpdateManager(new SimpleFileSource(new DirectoryInfo(Path.GetTempPath())));
            IsInstalled = probe.IsInstalled;
            if (probe.CurrentVersion != null) CurrentVersion = probe.CurrentVersion.ToString();
            if (probe.UpdatePendingRestart != null)
                Status = $"Sürüm {probe.UpdatePendingRestart.Version} bir sonraki açılışta kurulacak";
        }
        catch (Exception ex)
        {
            Log.Write("Güncelleme yöneticisi başlatılamadı: " + ex.Message);
            IsInstalled = false;
        }

        if (!IsInstalled)
        {
            Status = "Geliştirici sürümü — güncellemeler yalnızca kurulu uygulamada çalışır";
        }
        else if (string.IsNullOrWhiteSpace(Feed))
        {
            Status = "Güncelleme kaynağı tanımlı değil (Ayarlar > Güncellemeler)";
        }
        else
        {
            try
            {
                _manager = new UpdateManager(CreateSource(Feed));
                if (string.IsNullOrEmpty(Status)) Status = "Nova güncel";
            }
            catch (Exception ex)
            {
                Status = "Güncelleme kaynağı geçersiz: " + ex.Message;
                Log.Write(Status);
            }
        }

        Changed?.Invoke();
    }

    private static IUpdateSource CreateSource(string feed)
    {
        if (feed.Contains("github.com", StringComparison.OrdinalIgnoreCase))
            return new GithubSource(feed.TrimEnd('/'), null!, false, null!);
        if (feed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            feed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return new SimpleWebSource(feed);
        return new SimpleFileSource(new DirectoryInfo(Environment.ExpandEnvironmentVariables(feed)));
    }

    public async Task CheckAsync(bool userInitiated)
    {
        if (_manager == null)
        {
            if (userInitiated) Changed?.Invoke();
            return;
        }

        if (_pending != null || !await _busy.WaitAsync(0)) return;
        try
        {
            IsBusy = true;
            SetStatus("Güncellemeler denetleniyor…");
            var info = await _manager.CheckForUpdatesAsync();
            if (info == null)
            {
                SetStatus($"Nova güncel • son denetim {DateTime.Now:HH:mm}");
                return;
            }

            var version = info.TargetFullRelease.Version.ToString();
            SetStatus($"Sürüm {version} indiriliyor…");
            await _manager.DownloadUpdatesAsync(info, p => SetStatus($"Sürüm {version} indiriliyor… %{p}"));
            _pending = info;
            SetStatus($"Sürüm {version} hazır");
            UpdateReady?.Invoke(version);
        }
        catch (Exception ex)
        {
            Log.Write("Güncelleme denetimi başarısız: " + ex);
            SetStatus(userInitiated ? "Güncelleme denetlenemedi: " + ex.Message : "Güncelleme sunucusuna ulaşılamadı");
        }
        finally
        {
            IsBusy = false;
            _busy.Release();
            Changed?.Invoke();
        }
    }

    /// <summary>Güncellemeyi hemen kurar ve uygulamayı yeniden başlatır.</summary>
    public void ApplyAndRestart(params string[] args)
    {
        if (_manager == null || _pending == null) return;
        _manager.ApplyUpdatesAndRestart(_pending.TargetFullRelease, args);
    }

    /// <summary>Uygulama kapanırken bekleyen güncellemeyi sessizce kurar.</summary>
    public void ApplyOnExit()
    {
        if (_manager == null || _pending == null) return;
        try
        {
            _manager.WaitExitThenApplyUpdates(_pending.TargetFullRelease, true, false, Array.Empty<string>());
        }
        catch (Exception ex)
        {
            Log.Write("Çıkışta güncelleme kurulamadı: " + ex.Message);
        }
    }

    private void SetStatus(string status)
    {
        Status = status;
        Changed?.Invoke();
    }
}
