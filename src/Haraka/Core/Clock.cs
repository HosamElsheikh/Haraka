namespace Haraka;

/// <summary>Where the app's idea of "now" comes from.</summary>
public interface IClock
{
    DateTime Now { get; }
    DateTime UtcNow { get; }
}

/// <summary>The real time.</summary>
public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();
    public DateTime Now => DateTime.Now;
    public DateTime UtcNow => DateTime.UtcNow;
}

/// <summary>A clock that only moves when told to (tests and the day simulator).</summary>
public sealed class FakeClock : IClock
{
    public FakeClock(DateTime start) => Now = start;
    public DateTime Now { get; set; }
    public DateTime UtcNow => DateTime.SpecifyKind(Now, DateTimeKind.Local).ToUniversalTime();
    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>
/// The app-wide clock. Everything that schedules something (breaks, water, prayers, azkar, the daily routine, card
/// expiry, history) reads the time from here instead of <see cref="DateTime.Now"/>, so a test can run a whole day in
/// a couple of seconds with <see cref="Use"/>. Window animations keep their own stopwatches: they're about frames,
/// not the schedule.
/// </summary>
public static class Clock
{
    static IClock _current = SystemClock.Instance;

    public static DateTime Now => _current.Now;
    public static DateTime UtcNow => _current.UtcNow;

    /// <summary>Today as yyyy-MM-dd (the key the settings and history use for "today").</summary>
    public static string Today => Now.ToString("yyyy-MM-dd");

    /// <summary>Use this clock until the returned handle is disposed (then the previous one is back).</summary>
    public static IDisposable Use(IClock clock)
    {
        var previous = _current;
        _current = clock;
        return new Restore(() => _current = previous);
    }

    sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}
