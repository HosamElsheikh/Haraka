namespace Haraka.Tests;

public sealed class WorkWeekTests
{
    [Fact] public void Egypt_works_Sunday_to_Thursday() => Assert.Equal(WorkWeek.SunToThu, WorkWeek.Mask(new Settings { Location = { Place = "Cairo, Egypt" } }));
    [Fact] public void Germany_works_Monday_to_Friday() => Assert.Equal(WorkWeek.MonToFri, WorkWeek.Mask(new Settings { Location = { Place = "Berlin, Germany" } }));

    [Fact]
    public void Friday_is_a_day_off_in_Egypt_and_Sunday_a_workday()
    {
        var s = new Settings { Location = { Place = "Cairo, Egypt" } };
        Assert.False(WorkWeek.IsWorkday(s, new DateTime(2026, 11, 27)));
        Assert.True(WorkWeek.IsWorkday(s, new DateTime(2026, 11, 29)));
    }

    [Fact]
    public void Days_you_pick_override_the_automatic_ones() =>
        Assert.Equal(0b1000001, WorkWeek.Mask(new Settings { Location = { Place = "Cairo, Egypt" }, Workday = { Days = 0b1000001 } }));
}

public sealed class RamadanTests
{
    [Fact] public void First_of_March_2026_is_in_Ramadan_1447() => Assert.True(Ramadan.IsRamadan(new DateTime(2026, 3, 1), "Auto"));
    [Fact] public void Late_November_2026_is_not_Ramadan() => Assert.False(Ramadan.IsRamadan(new DateTime(2026, 11, 26), "Auto"));

    [Fact]
    public void On_and_Off_override_the_calendar()
    {
        Assert.True(Ramadan.IsRamadan(new DateTime(2026, 11, 26), "On"));
        Assert.False(Ramadan.IsRamadan(new DateTime(2026, 3, 1), "Off"));
    }

    [Fact]
    public void Fasting_runs_from_Fajr_to_Maghrib()
    {
        var day = PrayerTimes.Compute(new DateTime(2026, 3, 1), 30.0444, 31.2357, TimeSpan.FromHours(2), PrayerTimes.Find("Egyptian"));
        Assert.True(Ramadan.Fasting(day.Dhuhr, day));
        Assert.False(Ramadan.Fasting(day.Maghrib.AddMinutes(1), day));
        Assert.False(Ramadan.Fasting(day.Fajr.AddMinutes(-1), day));
    }
}

public sealed class HistoryTests
{
    [Fact]
    public void Week_summary_adds_up_and_counts_level_ups()
    {
        History.UseForTests(new List<DayRecord>
        {
            new() { Date = "2030-01-01", Breaks = 8, Skipped = 1, ExerciseSeconds = 1200, WaterMl = 1500, Workout = true, Walks = 1, LevelsAtStart = new() { ["squat"] = 1 } },
            new() { Date = "2030-01-03", Breaks = 6, ExerciseSeconds = 900, WaterMl = 1000, LevelsAtStart = new() { ["squat"] = 1 } },
            new() { Date = "2030-01-09", Breaks = 2, LevelsAtStart = new() { ["squat"] = 2 } },
        });
        var w = History.Week(new Settings(), today: new DateTime(2030, 1, 7));
        Assert.Equal(2, w.Days);
        Assert.Equal(14, w.Breaks);
        Assert.Equal(1, w.Skipped);
        Assert.Equal(35, w.ActiveMinutes);
        Assert.Equal(1250, w.AvgWaterMl);
        Assert.Equal(1, w.Workouts);
        Assert.Equal(1, w.Walks);
        Assert.Equal(1, w.LevelUps);   // squat level 1 → 2 by the start of 9 Jan
    }
}

public sealed class UiTests
{
    [Fact]
    public void Shared_window_icon_survives_windows_being_disposed()
    {
        using (var f1 = new Form { Icon = AppIcon.Shared }) { _ = f1.Handle; }
        using (var f2 = new Form { Icon = AppIcon.Shared }) { _ = f2.Handle; }
        Assert.NotEqual(IntPtr.Zero, AppIcon.Shared.Handle);
        using var bmp = AppIcon.Shared.ToBitmap();
        Assert.NotNull(bmp);
    }
}

public sealed class BreakWindowTests
{
    [Fact]
    public void Saved_size_scales_the_whole_window_and_saved_opacity_is_applied()
    {
        using var normal = new BreakForm(new Settings(), canSnooze: true, BreakKind.Day);
        using var big = new BreakForm(new Settings { Breaks = { WindowScale = 150, WindowOpacity = 70 } }, canSnooze: true, BreakKind.Day);
        Assert.Equal(1.0, normal.Opacity, 2);
        Assert.Equal(0.7, big.Opacity, 2);
        Assert.InRange(big.ClientSize.Width / (double)normal.ClientSize.Width, 1.49, 1.51);
        Assert.InRange(big.ClientSize.Height / (double)normal.ClientSize.Height, 1.49, 1.51);
    }
}
