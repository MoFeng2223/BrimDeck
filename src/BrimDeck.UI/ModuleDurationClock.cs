using System.Windows;
using System.Windows.Media;
using BrimDeck.Modules;

namespace BrimDeck;

/// <summary>A seconds-resolution duration rendered in the current island clock style.</summary>
public interface IModuleDurationClock
{
    FrameworkElement Element { get; }
    double ReservedWidth { get; }
    void SetSeconds(long seconds);
}

public sealed partial class ModuleViewContext
{
    internal Func<Color, int, double, IModuleDurationClock>? DurationClockFactory { get; set; }

    /// <summary>Creates a native duration clock when the view is mounted on an island.</summary>
    public IModuleDurationClock? CreateDurationClock(Color color, int minuteDigits = 2, double scale = 1)
    {
        ObjectDisposedException.ThrowIf(_ended || Lifetime.IsCancellationRequested, this);
        if (!Owner.Dispatcher.CheckAccess()) throw new ModuleApiException("ui-thread-required", "Clock views belong to the UI thread.");
        return DurationClockFactory?.Invoke(color, Math.Clamp(minuteDigits, 2, 17), scale);
    }
}
