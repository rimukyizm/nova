using System;
using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Nova.Services;

/// <summary>
/// Nova tepsideyken belleği sisteme geri verir: tam bir GC + LOH sıkıştırması ve
/// çalışma kümesinin (working set) boşaltılması. Pencere açıkken hiçbir şey yapmaz.
/// </summary>
public static class MemoryTrimmer
{
    private static DispatcherTimer? _pending;

    /// <summary>Kısa bir gecikmeyle (arayüz tamamen kapandıktan sonra) iki kez kırpar.</summary>
    public static void Schedule()
    {
        _pending?.Stop();
        var step = 0;
        _pending = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(1.5) };
        _pending.Tick += (_, _) =>
        {
            Trim();
            if (++step == 1)
            {
                _pending!.Interval = TimeSpan.FromSeconds(20); // geç kalan nesneler için ikinci tur
                return;
            }

            _pending!.Stop();
            _pending = null;
        };
        _pending.Start();
    }

    public static void Cancel()
    {
        _pending?.Stop();
        _pending = null;
    }

    public static void Trim()
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            using var self = Process.GetCurrentProcess();
            EmptyWorkingSet(self.Handle);
            Log.Write($"Bellek kırpıldı — yönetilen yığın {GC.GetTotalMemory(false) / 1048576.0:0.0} MB");
        }
        catch (Exception ex)
        {
            Log.Write("Bellek kırpılamadı: " + ex.Message);
        }
    }

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr process);
}
