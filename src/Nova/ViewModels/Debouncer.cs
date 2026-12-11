using System;
using System.Windows.Threading;

namespace Nova.ViewModels;

/// <summary>Arka arkaya gelen çağrıları tek bir çağrıda toplar (UI iş parçacığında).</summary>
public sealed class Debouncer
{
    private readonly DispatcherTimer _timer;
    private Action? _action;

    public Debouncer(TimeSpan delay)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = delay };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            var action = _action;
            _action = null;
            action?.Invoke();
        };
    }

    public void Run(Action action)
    {
        _action = action;
        _timer.Stop();
        _timer.Start();
    }

    public void Flush()
    {
        if (!_timer.IsEnabled) return;
        _timer.Stop();
        var action = _action;
        _action = null;
        action?.Invoke();
    }
}
