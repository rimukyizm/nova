using System;
using System.Threading;

namespace Nova.Services;

/// <summary>Uygulamanın tek kopya çalışmasını sağlar; ikinci açılış mevcut pencereyi öne getirir.</summary>
public static class SingleInstance
{
    private const string MutexName = @"Local\Nova.RichPresence.Instance";
    private const string EventName = @"Local\Nova.RichPresence.Show";

    private static Mutex? _mutex;
    private static EventWaitHandle? _showEvent;

    public static bool TryAcquire()
    {
        _mutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            _mutex.Dispose();
            _mutex = null;
            return false;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        return true;
    }

    public static void SignalExisting()
    {
        try
        {
            using var handle = EventWaitHandle.OpenExisting(EventName);
            handle.Set();
        }
        catch
        {
            // diğer kopya henüz hazır değil
        }
    }

    /// <summary>Başka bir kopya açılmak istendiğinde <paramref name="onShow"/> çağrılır.</summary>
    public static void Listen(Action onShow)
    {
        var handle = _showEvent;
        if (handle == null) return;
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    handle.WaitOne();
                    onShow();
                }
                catch
                {
                    return;
                }
            }
        })
        {
            IsBackground = true,
            Name = "Nova.SingleInstance",
        };
        thread.Start();
    }

    public static void Release()
    {
        try { _mutex?.ReleaseMutex(); }
        catch { /* yoksay */ }
        _mutex?.Dispose();
        _mutex = null;
    }
}
