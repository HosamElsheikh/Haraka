namespace Haraka.Tests;

/// <summary>Morning azkar after Fajr (until Dhuhr), evening azkar after Asr; every day, never in a game.</summary>
public sealed class AzkarScheduleTests
{
    static readonly DateTime D = DateTime.Today;
    static DateTime At(int h, int m) => D.AddHours(h).AddMinutes(m);

    // Cairo, late November.
    static readonly PrayerDay Cairo = new(At(4, 59), At(6, 31), At(11, 43), At(14, 36), At(16, 55), At(18, 17));

    static Moment Now(DateTime t, bool inGame = false, PrayerDay? prayers = null, bool noPrayers = false) =>
        new(t, TimeSpan.Zero, Workday: true, DayClosed: false, Paused: false, Meeting: false, CameraOn: false,
            MeetingStarted: DateTime.MinValue, MeetingJustEnded: false, Ramadan: false, Fasting: false,
            Prayers: noPrayers ? null : prayers ?? Cairo, Weather: null, BreakOpen: false, BreakSoon: false, InGame: inGame);

    static (AzkarCoach Coach, Attention Attention) Coach(Settings? s = null)
    {
        var a = new Attention { Headless = true };
        return (new AzkarCoach(s ?? new Settings(), a), a);
    }

    /// <summary>One second: the coach says what it wants, the arbiter decides; true if the azkar card came up.</summary>
    static bool Offered((AzkarCoach Coach, Attention Attention) c, Moment m)
    {
        c.Coach.Tick(m);
        c.Attention.Tick(m);
        bool shown = c.Coach.Offering;
        c.Attention.Close("azkar");
        return shown;
    }

    [Fact]
    public void Windows_follow_the_prayer_times()
    {
        Assert.Equal((At(5, 19), At(11, 43)), AzkarCoach.Window(true, Cairo, At(9, 0), 16 * 60));
        Assert.Equal((At(14, 56), D.AddDays(1)), AzkarCoach.Window(false, Cairo, At(9, 0), 16 * 60));
    }

    [Fact]
    public void Morning_azkar_not_before_Fajr_then_after_it()
    {
        Assert.False(Offered(Coach(), Now(At(3, 30))));          // before Fajr
        Assert.False(Offered(Coach(), Now(At(5, 5))));           // Fajr, still praying
        Assert.True(Offered(Coach(), Now(At(5, 30))));           // after Fajr
        Assert.True(Offered(Coach(), Now(At(9, 0))));            // sitting down at work later: still morning
    }

    [Fact]
    public void Morning_azkar_end_at_Dhuhr()
    {
        Assert.False(Offered(Coach(), Now(At(12, 30))));
    }

    [Fact]
    public void Evening_azkar_only_after_Asr()
    {
        var c = Coach(new Settings { State = { AzkarMorningDate = D.ToString("yyyy-MM-dd") } });   // morning already read
        Assert.False(Offered(c, Now(At(13, 0))));                // before Asr
        Assert.False(Offered(c, Now(At(14, 40))));               // Asr, still praying
        Assert.True(Offered(c, Now(At(15, 0))));                 // after Asr
        Assert.True(Offered(Coach(), Now(At(21, 0))));           // and later that evening
    }

    [Fact]
    public void Once_read_not_offered_again_that_day()
    {
        var today = D.ToString("yyyy-MM-dd");
        var c = Coach(new Settings { State = { AzkarMorningDate = today, AzkarEveningDate = today } });
        Assert.False(Offered(c, Now(At(7, 0))));
        Assert.False(Offered(c, Now(At(16, 0))));
    }

    [Fact]
    public void Not_in_a_game_but_after_it()
    {
        var c = Coach();
        Assert.False(Offered(c, Now(At(15, 0), inGame: true)));
        Assert.True(Offered(c, Now(At(15, 40))));
    }

    [Fact]
    public void Without_prayer_times_the_4_pm_split_is_the_fallback()
    {
        Assert.True(Offered(Coach(), Now(At(10, 0), noPrayers: true)));
        var c = Coach(new Settings { State = { AzkarMorningDate = D.ToString("yyyy-MM-dd") } });
        Assert.False(Offered(c, Now(At(15, 30), noPrayers: true)));
        Assert.True(Offered(c, Now(At(16, 30), noPrayers: true)));
    }
}
