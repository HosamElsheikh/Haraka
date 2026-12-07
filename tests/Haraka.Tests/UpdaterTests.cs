namespace Haraka.Tests;

public sealed class UpdaterTests
{
    const string Latest = """
    {
      "tag_name": "v1.0.21", "draft": false, "prerelease": false,
      "assets": [
        { "name": "notes.txt", "browser_download_url": "https://github.com/HosamElsheikh/Haraka/releases/download/v1.0.21/notes.txt" },
        { "name": "Haraka.exe", "digest": "sha256:ABCDEF0123",
          "browser_download_url": "https://github.com/HosamElsheikh/Haraka/releases/download/v1.0.21/Haraka.exe" }
      ]
    }
    """;

    [Fact]
    public void The_latest_release_gives_its_version_and_the_exe_download()
    {
        var r = Updater.Pick(Latest)!;
        Assert.Equal(new Version(1, 0, 21), r.Version);
        Assert.EndsWith("/v1.0.21/Haraka.exe", r.Url);
        Assert.Equal("ABCDEF0123", r.Sha256);
    }

    [Theory]
    [InlineData("""{ "tag_name": "v1.0.22", "draft": false, "prerelease": true, "assets": [] }""")]          // a pre-release
    [InlineData("""{ "tag_name": "v1.0.22", "assets": [ { "name": "other.zip", "browser_download_url": "https://github.com/x" } ] }""")]   // no exe
    [InlineData("""{ "tag_name": "nightly", "assets": [] }""")]                                               // not a version
    [InlineData("""{ "tag_name": "v1.0.22", "assets": [ { "name": "Haraka.exe", "browser_download_url": "https://evil.example/Haraka.exe" } ] }""")]   // not from GitHub
    public void Anything_else_is_not_an_update(string json) => Assert.Null(Updater.Pick(json));

    [Fact]
    public void Versions_compare_by_build_number()
    {
        Assert.True(Updater.ParseTag("v1.0.21") > Updater.ParseTag("v1.0.9"));
        Assert.Equal(Updater.ParseTag("1.0.21"), Updater.ParseTag("v1.0.21"));
        Assert.Equal(new Version(1, 0, 0), Updater.Current);   // a local build without a stamped version
    }

    [Fact]
    public void Only_the_installed_copy_updates_itself() => Assert.Null(Updater.InstalledExe);   // tests run from the build folder

    static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "haraka-updater-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Only_a_crash_of_the_new_version_rolls_it_back()
    {
        var dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "Haraka.old.exe"), "old");
            File.WriteAllText(Path.Combine(dir, "update.txt"), $"1.0.28 1.0.29 {Now.Ticks}");
            // The old copy crashing on its way out (what used to undo every update): not the update's fault.
            Assert.Null(Updater.RollBackTarget(dir, new Version(1, 0, 28), Now.AddSeconds(1), out var why));
            Assert.Contains("not the update", why);
            // The new version crashing in its first 10 minutes: back to the old one.
            Assert.Equal(Path.Combine(dir, "Haraka.old.exe"), Updater.RollBackTarget(dir, new Version(1, 0, 29), Now.AddMinutes(3), out _));
            // After 10 minutes it's a normal crash (restart, no rollback).
            Assert.Null(Updater.RollBackTarget(dir, new Version(1, 0, 29), Now.AddMinutes(11), out _));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void An_update_copies_itself_over_the_exe_and_keeps_the_old_one()
    {
        var dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "Haraka.exe"), "v28");
            File.WriteAllText(Path.Combine(dir, "Haraka.new.exe"), "v29");
            var exe = Updater.Promote(Path.Combine(dir, "Haraka.new.exe"), dir, new Version(1, 0, 29), "1.0.28", null, Now);
            Assert.Equal(Path.Combine(dir, "Haraka.exe"), exe);
            Assert.Equal("v29", File.ReadAllText(Path.Combine(dir, "Haraka.exe")));
            Assert.Equal("v28", File.ReadAllText(Path.Combine(dir, "Haraka.old.exe")));
            Assert.Equal("v29", File.ReadAllText(Path.Combine(dir, "Haraka.new.exe")));   // left alone: it's still running
            Assert.Equal(new Updater.UpdateMarker("1.0.28", "1.0.29", Now), Updater.Marker(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_rollback_puts_the_old_one_back_and_skips_the_bad_version()
    {
        var dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "Haraka.exe"), "v29");
            File.WriteAllText(Path.Combine(dir, "Haraka.old.exe"), "v28");
            File.WriteAllText(Path.Combine(dir, "update.txt"), $"1.0.28 1.0.29 {Now.Ticks}");
            var exe = Updater.Promote(Path.Combine(dir, "Haraka.old.exe"), dir, new Version(1, 0, 28), null, "1.0.29", Now);
            Assert.Equal(Path.Combine(dir, "Haraka.exe"), exe);
            Assert.Equal("v28", File.ReadAllText(Path.Combine(dir, "Haraka.exe")));
            Assert.Null(Updater.Marker(dir));
            Assert.Equal(new Version(1, 0, 29), Updater.Skipped(exe!));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_installed_exe_itself_is_never_promoted()
    {
        var dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "Haraka.exe"), "v29");
            Assert.Null(Updater.Promote(Path.Combine(dir, "Haraka.exe"), dir, new Version(1, 0, 29), null, null, Now));
            Assert.Null(Updater.Promote(Path.Combine(Path.GetTempPath(), "Haraka.new.exe"), dir, new Version(1, 0, 29), null, null, Now));
        }
        finally { Directory.Delete(dir, true); }
    }

    static BreakCoach Breaks(Settings s) => new(s, new Attention { Headless = true }, new CalendarFeed(() => ""), _ => false);

    [Fact]
    public void After_a_restart_the_sit_timer_carries_on()
    {
        var now = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
        var s = new Settings();
        s.State.SitLeftSeconds = 20 * 60;
        s.State.SitSavedUtc = now.AddMinutes(-2);   // Haraka was off for 2 minutes
        var b = Breaks(new Settings());
        var coach = Breaks(s);
        // The constructor restored it against the real clock; restore again against a fixed one to check the numbers.
        s.State.SitLeftSeconds = 20 * 60;
        coach.RestoreTimer(now);
        Assert.Equal(TimeSpan.FromMinutes(18), coach.Remaining);
        Assert.Equal(-1, s.State.SitLeftSeconds);   // used once
        Assert.Equal(TimeSpan.FromMinutes(s.Breaks.SitMinutes), b.Remaining);   // nothing saved: a full timer
    }

    [Fact]
    public void Off_longer_than_the_away_time_starts_the_timer_over()
    {
        var now = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
        var s = new Settings();
        var coach = Breaks(s);
        s.State.SitLeftSeconds = 5 * 60;
        s.State.SitSavedUtc = now.AddMinutes(-(s.Breaks.AwayResetMinutes + 1));
        coach.RestoreTimer(now);
        Assert.Equal(TimeSpan.FromMinutes(s.Breaks.SitMinutes), coach.Remaining);
    }
}

public sealed class FastingTests
{
    static readonly DateTime Monday = new(2026, 12, 7, 10, 0, 0), Tuesday = new(2026, 12, 8, 10, 0, 0);
    static Settings NotRamadan() => new() { Routine = { RamadanMode = "Off" } };

    [Fact]
    public void Fasting_today_is_just_for_today()
    {
        var s = NotRamadan();
        Assert.False(Ramadan.IsFastDay(s, Tuesday));
        Ramadan.ToggleToday(s, Tuesday);
        Assert.True(Ramadan.IsFastDay(s, Tuesday));
        Assert.False(Ramadan.IsFastDay(s, Tuesday.AddDays(1)));
        Ramadan.ToggleToday(s, Tuesday);
        Assert.False(Ramadan.IsFastDay(s, Tuesday));
    }

    [Fact]
    public void Mondays_and_thursdays_and_skipping_one()
    {
        var s = NotRamadan();
        s.Routine.FastMonThu = true;
        Assert.True(Ramadan.IsFastDay(s, Monday));
        Assert.True(Ramadan.IsFastDay(s, Monday.AddDays(3)));   // Thursday
        Assert.False(Ramadan.IsFastDay(s, Tuesday));
        Ramadan.ToggleToday(s, Monday);                           // not fasting this Monday
        Assert.False(Ramadan.IsFastDay(s, Monday));
        Assert.True(Ramadan.IsFastDay(s, Monday.AddDays(7)));    // next Monday it's on again
    }

    [Fact]
    public void Ramadan_is_always_a_fast_day() =>
        Assert.True(Ramadan.IsFastDay(new Settings { Routine = { RamadanMode = "On" } }, Tuesday));
}
