using System;
using Microsoft.Win32;

namespace Nova.Services;

/// <summary>Windows açılışında başlatma (HKCU\...\Run).</summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Nova";

    public static string Command => $"\"{Environment.ProcessPath}\" --background";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
        catch
        {
            return false;
        }
    }

    public static void Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(ValueName, Command);
            else if (key.GetValue(ValueName) != null) key.DeleteValue(ValueName, false);
        }
        catch (Exception ex)
        {
            Log.Write("Başlangıç ayarı değiştirilemedi: " + ex.Message);
        }
    }

    /// <summary>Kurulu yol değiştiyse (ör. güncelleme) kaydı tazeler.</summary>
    public static void Refresh(bool enabled)
    {
        if (!enabled) return;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            if (key?.GetValue(ValueName) as string != Command) Set(true);
        }
        catch
        {
            // yoksay
        }
    }
}
