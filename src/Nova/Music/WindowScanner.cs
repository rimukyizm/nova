using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Nova.Music;

/// <summary>Görünür üst düzey pencerelerin başlıklarını okur (yalnızca "YouTube" geçenler).</summary>
internal static class WindowScanner
{
    public readonly record struct WindowTitle(string Process, string Title);

    public static List<WindowTitle> FindYouTubeWindows()
    {
        var result = new List<WindowTitle>();
        var names = new Dictionary<uint, string>();
        var buffer = new StringBuilder(512);

        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            var length = GetWindowTextLength(hwnd);
            if (length < 7 || length > 500) return true;

            buffer.Clear();
            GetWindowText(hwnd, buffer, buffer.Capacity);
            var title = buffer.ToString();
            if (title.IndexOf("YouTube", StringComparison.OrdinalIgnoreCase) < 0) return true;

            GetWindowThreadProcessId(hwnd, out var pid);
            if (!names.TryGetValue(pid, out var process))
            {
                try
                {
                    using var p = Process.GetProcessById((int)pid);
                    process = p.ProcessName.ToLowerInvariant();
                }
                catch
                {
                    process = "";
                }

                names[pid] = process;
            }

            result.Add(new WindowTitle(process, title));
            return true;
        }, IntPtr.Zero);

        return result;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
}
