using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace Nova.Services;

/// <summary>
/// Bildirim alanı simgesi — doğrudan Shell_NotifyIcon ile. WinForms yüklenmez (daha az RAM);
/// menü, uygulamanın kendi koyu temalı WPF bağlam menüsüdür ve yalnızca açıldığında oluşturulur.
/// </summary>
public sealed class TrayService : IDisposable
{
    private const int WM_APP_TRAY = 0x8000 + 1;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONUP = 0x0205;
    private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    private const int NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_INFO = 0x10;
    private const int NIIF_USER = 0x4, NIIF_LARGE_ICON = 0x20;

    private readonly HwndSource _host;
    private readonly int _taskbarCreated;
    private IntPtr _icon;
    private string _tip = "Nova";
    private bool _presenting;
    private List<(string Id, string Name)> _profiles = new();
    private string _activeId = "";
    private bool _balloonShown;
    private bool _disposed;

    public TrayService()
    {
        // Görünmez, görev çubuğunda yer almayan küçük bir pencere: tepsi mesajlarını alır.
        _host = new HwndSource(new HwndSourceParameters("NovaTrayHost")
        {
            Width = 0,
            Height = 0,
            PositionX = -32000,
            PositionY = -32000,
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP
            ExtendedWindowStyle = 0x00000080,         // WS_EX_TOOLWINDOW
        });
        _host.AddHook(WndProc);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _icon = LoadTrayIcon();
        Add();
    }

    public event Action? ShowRequested;
    public event Action? ToggleRequested;
    public event Action? ExitRequested;
    public event Action<string>? ProfileRequested;

    public void Update(bool presenting, string status, IEnumerable<(string Id, string Name)> profiles, string activeId)
    {
        _presenting = presenting;
        _profiles = new List<(string, string)>(profiles);
        _activeId = activeId;
        var tip = $"Nova — {status}";
        if (tip.Length > 120) tip = tip[..120];
        if (tip == _tip) return;
        _tip = tip;
        var data = CreateData(NIF_TIP);
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    public void ShowBackgroundHint()
    {
        if (_balloonShown) return;
        _balloonShown = true;
        Notify("Nova arka planda", "Yayın sürüyor. Simgeye tıklayarak Nova'yı tekrar açabilirsin.");
    }

    public void Notify(string title, string text)
    {
        var data = CreateData(NIF_INFO);
        data.szInfoTitle = title;
        data.szInfo = text;
        data.dwInfoFlags = NIIF_USER | NIIF_LARGE_ICON;
        data.hBalloonIcon = _icon;
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    private void Add()
    {
        var data = CreateData(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        Shell_NotifyIcon(NIM_ADD, ref data);
    }

    private NOTIFYICONDATA CreateData(int flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _host.Handle,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = WM_APP_TRAY,
        hIcon = _icon,
        szTip = _tip,
        szInfo = "",
        szInfoTitle = "",
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_APP_TRAY)
        {
            switch (lParam.ToInt32() & 0xFFFF)
            {
                case WM_LBUTTONUP:
                    ShowRequested?.Invoke();
                    break;
                case WM_RBUTTONUP:
                    ShowMenu();
                    break;
            }

            handled = true;
        }
        else if (msg == _taskbarCreated)
        {
            Add(); // Explorer yeniden başladıysa simgeyi geri koy
        }

        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        var menu = new ContextMenu { Placement = PlacementMode.AbsolutePoint, StaysOpen = false };
        GetCursorPos(out var pt);
        var dip = _host.CompositionTarget?.TransformFromDevice.Transform(new Point(pt.X, pt.Y)) ?? new Point(pt.X, pt.Y);
        menu.HorizontalOffset = dip.X;
        menu.VerticalOffset = dip.Y;

        menu.Items.Add(Item("Nova'yı aç", () => ShowRequested?.Invoke(), bold: true));
        menu.Items.Add(new Separator { Opacity = 0.2, Margin = new Thickness(6, 4, 6, 4) });
        menu.Items.Add(Item(_presenting ? "Yayını durdur" : "Yayını başlat", () => ToggleRequested?.Invoke()));
        if (_profiles.Count > 1)
        {
            foreach (var (id, name) in _profiles)
            {
                var captured = id;
                menu.Items.Add(Item((id == _activeId ? "✦  " : "     ") + name, () => ProfileRequested?.Invoke(captured)));
            }
        }

        menu.Items.Add(new Separator { Opacity = 0.2, Margin = new Thickness(6, 4, 6, 4) });
        menu.Items.Add(Item("Çıkış", () => ExitRequested?.Invoke()));

        // Menünün dışına tıklanınca kapanabilmesi için ön plana al.
        SetForegroundWindow(_host.Handle);
        menu.IsOpen = true;
    }

    private static MenuItem Item(string text, Action action, bool bold = false)
    {
        var item = new MenuItem { Header = text };
        if (bold) item.FontWeight = FontWeights.ExtraBold;
        item.Click += (_, _) => action();
        return item;
    }

    private static IntPtr LoadTrayIcon()
    {
        var size = GetSystemMetrics(49 /* SM_CXSMICON */);
        var handles = new IntPtr[1];
        var ids = new int[1];
        var path = Environment.ProcessPath;
        if (path != null && PrivateExtractIcons(path, 0, size, size, handles, ids, 1, 0) > 0 && handles[0] != IntPtr.Zero)
            return handles[0];
        return LoadIcon(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var data = CreateData(0);
        Shell_NotifyIcon(NIM_DELETE, ref data);
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
        _icon = IntPtr.Zero;
        _host.RemoveHook(WndProc);
        _host.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATA data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, int[] ids, int count, int flags);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
