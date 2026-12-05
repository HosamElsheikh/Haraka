namespace Haraka.Tests;

/// <summary>Water reminders run every day inside their window: weekends, evenings, after "Done for today". Not in a game.</summary>
public sealed class WaterScheduleTests
{
    static readonly DateTime Saturday8pm = new(2030, 1, 5, 20, 0, 0);
    static readonly DateTime Tuesday8pm = new(2030, 1, 8, 20, 0, 0);

    static Moment At(DateTime now, bool workday = false, bool closed = false, bool inGame = false, bool fasting = false) =>
        new(now, TimeSpan.Zero, workday, closed, Paused: false, Meeting: false, CameraOn: false,
            MeetingStarted: DateTime.MinValue, MeetingJustEnded: false, Ramadan: fasting, Fasting: fasting, Prayers: null, Weather: null,
            BreakOpen: false, BreakSoon: false, InGame: inGame);

    static (WaterCoach Coach, Attention Attention) Coach()
    {
        var a = new Attention { Headless = true };
        return (new WaterCoach(new Settings { Water = { Sound = false } }, a) { FetchWeather = false }, a);
    }

    /// <summary>Sits at the PC from `start` for `minutes`; true if a water card came up.</summary>
    static bool CardWithin((WaterCoach Coach, Attention Attention) c, DateTime start, int minutes, Func<DateTime, Moment> moment)
    {
        for (var t = start; t <= start.AddMinutes(minutes); t = t.AddMinutes(1))
        {
            using var _ = Clock.Use(new FakeClock(t));
            var m = moment(t);
            c.Coach.Tick(m);
            c.Attention.Tick(m);
            if (c.Coach.CardOpen) { c.Coach.CloseCard(); return true; }
        }
        return false;
    }

    [Fact]
    public void Weekend_evening_gets_water_reminders()
    {
        Assert.True(CardWithin(Coach(), Saturday8pm, 20, t => At(t)));
    }

    [Fact]
    public void Weekday_evening_after_work_gets_them_too()
    {
        Assert.True(CardWithin(Coach(), Tuesday8pm, 20, t => At(t, workday: true)));
    }

    [Fact]
    public void Done_for_today_stops_the_work_reminders_not_the_water()
    {
        Assert.True(CardWithin(Coach(), Tuesday8pm, 20, t => At(t, workday: true, closed: true)));
    }

    [Fact]
    public void Not_during_a_game_but_right_after_it()
    {
        var c = Coach();
        Assert.False(CardWithin(c, Saturday8pm, 40, t => At(t, inGame: true)));    // a whole game: nothing
        Assert.True(CardWithin(c, Saturday8pm.AddMinutes(41), 1, t => At(t)));     // game over: the reminder that was due
    }

    [Fact]
    public void Not_outside_the_window_or_while_fasting()
    {
        Assert.False(CardWithin(Coach(), new DateTime(2030, 1, 5, 23, 5, 0), 50, t => At(t)));       // after 23:00
        Assert.False(CardWithin(Coach(), new DateTime(2030, 1, 5, 6, 0, 0), 100, t => At(t)));       // before 8:00
        Assert.False(CardWithin(Coach(), Saturday8pm.AddHours(-6), 30, t => At(t, fasting: true)));  // Ramadan, fasting
    }

    [Fact]
    public void The_goal_covers_the_whole_window()
    {
        var c = Coach();
        Assert.Equal(Hydration.WorkdayTargetMl(null, 15, false), c.Coach.TargetMl);   // 8:00–23:00
        Assert.True(c.Coach.TargetMl > Hydration.WorkdayTargetMl(null, 8, false));
    }
}
