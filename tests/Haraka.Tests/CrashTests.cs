namespace Haraka.Tests;

/// <summary>The crash log, and the "don't restart in a loop" rule.</summary>
public sealed class CrashTests : IDisposable
{
    readonly string _log = Path.Combine(Path.GetTempPath(), $"haraka-crash-{Guid.NewGuid():N}.log");

    public void Dispose() { if (File.Exists(_log)) File.Delete(_log); }

    static Exception Boom()
    {
        try { throw new InvalidOperationException("boom"); }
        catch (Exception e) { return e; }
    }

    [Fact]
    public void A_crash_is_written_down_with_its_time_and_details()
    {
        var at = new DateTime(2030, 1, 5, 21, 14, 3);
        Crash.Log(Boom(), _log, at, restarting: true);
        var text = File.ReadAllText(_log);
        Assert.Contains("=== 2030-01-05 21:14:03 ===", text);
        Assert.Contains("restarted", text);
        Assert.Contains("InvalidOperationException: boom", text);
        Assert.Contains(nameof(Boom), text);   // the stack trace says where
    }

    [Fact]
    public void It_restarts_until_three_crashes_in_ten_minutes()
    {
        var t = new DateTime(2030, 1, 5, 21, 0, 0);
        Assert.True(Crash.ShouldRestart(_log, t));                    // never crashed
        Crash.Log(Boom(), _log, t, true);
        Crash.Log(Boom(), _log, t.AddMinutes(2), true);
        Assert.True(Crash.ShouldRestart(_log, t.AddMinutes(3)));      // two recent crashes: still restart
        Crash.Log(Boom(), _log, t.AddMinutes(4), true);
        Assert.False(Crash.ShouldRestart(_log, t.AddMinutes(5)));     // a third: stop, so it can't loop
        Assert.True(Crash.ShouldRestart(_log, t.AddMinutes(15)));     // old crashes don't count forever
    }

    [Fact]
    public void The_log_stays_small()
    {
        var t = new DateTime(2030, 1, 5, 21, 0, 0);
        var big = new Exception(new string('x', 20_000));
        for (int i = 0; i < 40; i++) Crash.Log(big, _log, t.AddHours(i), true);
        Assert.InRange(new FileInfo(_log).Length, 1, 256 * 1024);
        Assert.StartsWith("=== ", File.ReadAllText(_log));             // trimmed at an entry, not mid-way
    }
}
