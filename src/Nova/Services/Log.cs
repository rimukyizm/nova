using System;
using System.IO;

namespace Nova.Services;

/// <summary>Basit, dönen (1 MB) metin günlüğü: %AppData%\Nova\nova.log</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static readonly string FilePath = Path.Combine(SettingsStore.DataDir, "nova.log");

    public static void Write(string message)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(SettingsStore.DataDir);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 1_000_000)
                    File.Move(FilePath, FilePath + ".old", overwrite: true);
                File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
            catch
            {
                // günlük yazılamazsa uygulama çalışmaya devam eder
            }
        }
    }
}
