using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nova.Services;
using Nova.ViewModels;

namespace Nova;

public partial class App : Application
{
    private MainViewModel _vm = null!;
    private TrayService? _tray;
    private MainWindow? _window;
    private bool _exiting;

    public bool StartHidden { get; init; }
    public bool ResumePresence { get; init; }
    public string? RenderTarget { get; init; }
    public string RenderPage { get; init; } = "studio";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Write("Gözlenmeyen görev hatası: " + args.Exception);
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Write("Ölümcül hata: " + args.ExceptionObject);

        _vm = new MainViewModel(SettingsStore.Load());

        if (RenderTarget != null)
        {
            RunRenderMode(RenderTarget);
            return;
        }

        _tray = new TrayService();
        _tray.ShowRequested += ShowMainWindow;
        _tray.ToggleRequested += () => _vm.TogglePresenceCommand.Execute(null);
        _tray.ExitRequested += () => _ = ExitAsync();
        _tray.ProfileRequested += id => _vm.SelectProfileById(id);

        _vm.TrayStateChanged += UpdateTray;
        _vm.ExitRequested += () => _ = ExitAsync();
        _vm.RestartForUpdateRequested += () => _ = RestartForUpdateAsync();
        _vm.UpdateDownloaded += OnUpdateDownloaded;

        SingleInstance.Listen(() => Dispatcher.BeginInvoke(ShowMainWindow));

        var hidden = StartHidden || _vm.ShouldStartHidden;
        if (!hidden) ShowMainWindow();
        _vm.StartBackgroundWork(ResumePresence && _vm.WasPresenting);
        UpdateTray();
        if (hidden) MemoryTrimmer.Schedule();
    }

    private void ShowMainWindow()
    {
        if (_exiting) return;
        if (_window == null)
        {
            MemoryTrimmer.Cancel();
            _vm.SetUiActive(true);
            _window = new MainWindow(_vm);
            _window.Closing += OnWindowClosing;
            _window.Closed += OnWindowClosed;
        }

        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;
        _window.Topmost = false;
        _window.Focus();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_exiting || _vm.CloseToTraySetting) return; // pencere gerçekten kapanır, Nova tepside sürer
        e.Cancel = true;
        _ = ExitAsync();
    }

    /// <summary>Pencere kapandı: arayüzü ve görselleri bellekten at, çalışma kümesini kırp.</summary>
    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is MainWindow closed)
        {
            closed.Closing -= OnWindowClosing;
            closed.Closed -= OnWindowClosed;
            closed.DataContext = null;
        }

        _window = null;
        MainWindow = null;
        if (_exiting) return;
        _vm.SetUiActive(false);
        _vm.FlushSave();
        _tray?.ShowBackgroundHint();
        MemoryTrimmer.Schedule();
    }

    private void UpdateTray()
    {
        if (_tray == null) return;
        var profiles = new List<(string, string)>();
        foreach (var p in _vm.Profiles) profiles.Add((p.Id, p.Name));
        _tray.Update(_vm.IsPresenting, _vm.StatusText, profiles, _vm.SelectedProfile.Id);
    }

    private void OnUpdateDownloaded(string version)
    {
        // Pencere kapalıyken (tepside) güncelleme sessizce kurulur ve yayın kaldığı yerden sürer.
        if (_vm.AutoUpdate && (_window == null || !_window.IsVisible))
        {
            _ = RestartForUpdateAsync();
            return;
        }

        _vm.ShowToast($"Nova {version} hazır — yeniden başlatınca kurulacak");
    }

    private async Task ShutdownPresenceAsync()
    {
        var presenting = _vm.IsPresenting;
        try
        {
            await _vm.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch
        {
            // Discord yanıt vermezse yine de kapan
        }

        _vm.MarkPresenting(presenting);
        _vm.FlushSave();
    }

    private async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;
        await ShutdownPresenceAsync();
        _vm.Updates.ApplyOnExit();
        _tray?.Dispose();
        _tray = null;
        _window?.Close();
        Shutdown();
    }

    private async Task RestartForUpdateAsync()
    {
        if (_exiting) return;
        _exiting = true;
        var presenting = _vm.IsPresenting;
        var hidden = _window == null || !_window.IsVisible;
        await ShutdownPresenceAsync();
        _tray?.Dispose();
        _tray = null;

        var args = new List<string>();
        if (presenting) args.Add("--resume");
        if (hidden) args.Add("--background");

        try
        {
            _vm.Updates.ApplyAndRestart(args.ToArray());
        }
        catch (Exception ex)
        {
            Log.Write("Güncelleme uygulanamadı: " + ex);
        }

        Shutdown();
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Write("Arayüz hatası: " + e.Exception);
        e.Handled = true;
        try { _vm?.ShowToast("Beklenmeyen bir hata oluştu: " + e.Exception.Message); }
        catch { /* yoksay */ }
    }

    /// <summary>Geliştirme: pencereyi PNG olarak kaydedip kapanır (Nova.exe --render out.png --page studio).</summary>
    private void RunRenderMode(string target)
    {
        _vm.CurrentPage = RenderPage;
        _vm.SetUiActive(true);
        var window = new MainWindow(_vm) { ShowActivated = false };
        window.Show();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                var root = (FrameworkElement)window;
                var dpi = VisualTreeHelper.GetDpi(window);
                var bitmap = new RenderTargetBitmap(
                    (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX),
                    (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
                    dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                bitmap.Render(root);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(target);
                encoder.Save(stream);
            }
            catch (Exception ex)
            {
                File.WriteAllText(target + ".error.txt", ex.ToString());
            }

            Shutdown();
        };
        timer.Start();
    }
}
