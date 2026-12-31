namespace Haraka.Tests;

/// <summary>
/// Whole days, second by second: the real engine (every feature plus the arbiter) on a fake clock and fake Windows
/// signals (calls, games, presenting). Cards never reach the screen and nothing goes online.
/// </summary>
public sealed partial class DaySimulatorTests
{
    static readonly DateTime Monday = new(2030, 3, 4);   // not in Ramadan (that year it runs through January)

    /// <summary>One simulated PC: a clock, what Windows would tell us, and the engine.</summary>
    sealed class Sim : IDisposable
    {
        public readonly FakeClock Clock;
        public readonly FakeProbe Probe = new();
        public readonly Settings S;
        public readonly Engine Engine;
        readonly IDisposable _clock;

        public Sim(DateTime start, Action<Settings>? setup = null, bool located = false)
        {
            S = new Settings();
            S.Workday.Days = WorkWeek.MonToFri;
            S.Routine.Enabled = false;    // each test switches on what it looks at
            S.Faith.Enabled = false;
            S.Water.Sound = false;
            if (located) { S.Location.Place = "Cairo, Egypt"; S.Location.Lat = 30.04; S.Location.Lon = 31.24; }
            setup?.Invoke(S);
            Clock = new FakeClock(start);
            _clock = Haraka.Clock.Use(Clock);
            Engine = new Engine(S, Probe, headless: true);
        }

        public Attention A => Engine.Attention;
        public PrayerDay Prayers => Engine.Prayer.TodayTimes() ?? throw new InvalidOperationException("no location");

        /// <summary>Lets time pass one second at a time; `each` sees every second.</summary>
        public void Run(TimeSpan span, Action? each = null)
        {
            var end = Clock.Now + span;
            while (Clock.Now < end)
            {
                Clock.Advance(TimeSpan.FromSeconds(1));
                Engine.Tick();
                each?.Invoke();
            }
        }

        /// <summary>Runs until a card with this key is on screen; false if it never came within `limit`.</summary>
        public bool RunUntil(string key, TimeSpan limit)
        {
            var end = Clock.Now + limit;
            while (Clock.Now < end)
            {
                Clock.Advance(TimeSpan.FromSeconds(1));
                Engine.Tick();
                if (A.Showing(key)) return true;
            }
            return false;
        }

        public void Jump(DateTime to) => Clock.Now = to;

        public void Dispose()
        {
            Engine.Close();
            _clock.Dispose();
        }
    }

    static TimeSpan Min(double m) => TimeSpan.FromMinutes(m);

    // ---- cards go away by themselves ----

    [Fact]
    public void The_prayer_card_goes_away_by_itself()
    {
        using var sim = new Sim(Monday.AddHours(3), s => s.Breaks.Enabled = false, located: true);
        sim.Jump(sim.Prayers.Dhuhr.AddSeconds(-2));
        Assert.True(sim.RunUntil("prayer", TimeSpan.FromSeconds(10)));
        sim.Run(PrayerCoach.CardLifetime - TimeSpan.FromSeconds(5));
        Assert.True(sim.A.Showing("prayer"));                     // still there just before its time is up
        sim.Run(TimeSpan.FromSeconds(10));
        Assert.False(sim.A.Showing("prayer"));                    // unanswered, gone
    }

    [Fact]
    public void The_prayer_heads_up_goes_away_by_itself()
    {
        using var sim = new Sim(Monday.AddHours(3), s => { s.Breaks.Enabled = false; s.Prayers.HeadsUpMinutes = 10; }, located: true);
        sim.Jump(sim.Prayers.Asr.AddMinutes(-10).AddSeconds(-2));
        Assert.True(sim.RunUntil("prayer-soon", TimeSpan.FromSeconds(10)));
        sim.Run(PrayerCoach.HeadsUpLifetime + TimeSpan.FromSeconds(2));
        Assert.False(sim.A.Showing("prayer-soon"));
    }

    [Fact]
    public void The_azkar_card_goes_away_by_itself_and_comes_back_later()
    {
        using var sim = new Sim(Monday.AddHours(3), s => s.Breaks.Enabled = false, located: true);
        sim.Jump(sim.Prayers.Fajr.AddMinutes(30));
        Assert.True(sim.RunUntil("azkar", TimeSpan.FromSeconds(10)));
        sim.Run(AzkarCoach.CardLifetime + TimeSpan.FromSeconds(2));
        Assert.False(sim.A.Showing("azkar"));
        sim.Run(Min(20));
        Assert.False(sim.A.Showing("azkar"));                     // ignored: not straight back
        Assert.True(sim.RunUntil("azkar", Min(15)));              // but again about half an hour later
    }

    [Fact]
    public void The_water_card_goes_away_by_itself()
    {
        using var sim = new Sim(Monday.AddHours(10), s => s.Breaks.Enabled = false);
        Assert.True(sim.RunUntil("water", Min(20)));
        sim.Run(WaterCoach.CardLifetime + TimeSpan.FromSeconds(2));
        Assert.False(sim.A.Showing("water"));
    }

    [Fact]
    public void App_messages_are_small_cards_that_fade()
    {
        using var sim = new Sim(Monday.AddHours(10), s => s.Breaks.Enabled = false);
        sim.A.Notice("Settings imported", "From your other PC.");
        sim.Run(TimeSpan.FromSeconds(1));
        Assert.True(sim.A.Showing("notice"));
        sim.Run(TimeSpan.FromSeconds(12));
        Assert.False(sim.A.Showing("notice"));
        Assert.Equal(0, sim.A.NoticesWaiting);
    }

    // ---- left-click on the tray icons ----

    [Fact]
    public void The_prayer_status_says_how_long_until_the_next_prayer()
    {
        using var sim = new Sim(Monday.AddHours(9), s => s.Breaks.Enabled = false, located: true);
        sim.Run(TimeSpan.FromSeconds(2));
        var dhuhr = sim.Prayers.Dhuhr;
        Assert.Equal($"Dhuhr {dhuhr:t} (in {MenuHelpers.Until(dhuhr)})", sim.Engine.Prayer.Status(sim.Engine.Peek()));
        Assert.NotNull(sim.Engine.Prayer.StatusCard(sim.Engine.Peek()));
        Assert.NotNull(sim.Engine.Prayer.TimesCard());
    }

    [Fact]
    public void After_isha_the_next_prayer_is_tomorrows_fajr()
    {
        using var sim = new Sim(Monday.AddHours(23).AddMinutes(30), s => s.Breaks.Enabled = false, located: true);
        sim.Run(TimeSpan.FromSeconds(2));
        Assert.Null(sim.Engine.Prayer.Next());
        var next = sim.Engine.Prayer.NextAny();
        Assert.NotNull(next);
        Assert.Equal(Prayer.Fajr, next.Value.Prayer);
        Assert.Equal(Monday.AddDays(1).Date, next.Value.At.Date);
    }

    [Fact]
    public void The_water_icon_card_leads_with_todays_progress_and_offers_a_glass()
    {
        using var sim = new Sim(Monday.AddHours(10), s => s.Breaks.Enabled = false);
        var card = sim.Engine.Water.StatusCard(sim.Engine.Peek());
        Assert.Equal("status", card.Key);
        using var toast = Assert.IsType<InfoToast>(card.Create());
        Assert.Equal("0", toast.StatusLines!.Big);
        Assert.Equal("Drank a glass", toast.Buttons[0]);
    }

    [Fact]
    public void The_prayer_icon_card_leads_with_the_time_then_the_countdown_when_close()
    {
        using var sim = new Sim(Monday.AddHours(9), s => s.Breaks.Enabled = false, located: true);
        sim.Run(TimeSpan.FromSeconds(2));
        var dhuhr = sim.Prayers.Dhuhr;
        using (var far = (InfoToast)sim.Engine.Prayer.StatusCard(sim.Engine.Peek())!.Create())
        {
            Assert.Equal(dhuhr.ToString("t"), far.StatusLines!.Big);
            Assert.False(far.StatusLines.BigAccent);
        }
        sim.Jump(dhuhr.AddMinutes(-10));
        using var near = (InfoToast)sim.Engine.Prayer.StatusCard(sim.Engine.Peek())!.Create();
        Assert.Equal("10 min", near.StatusLines!.Big);
        Assert.True(near.StatusLines.BigAccent);
    }

    [Fact]
    public void The_workouts_icon_card_shows_the_next_break_or_the_call()
    {
        using var sim = new Sim(Monday.AddHours(10));
        sim.Run(Min(1));
        using (var working = (InfoToast)sim.Engine.Breaks.StatusCard(sim.Engine.Peek(), 0, () => { }).Create())
        {
            Assert.StartsWith("Next break", working.StatusLines!.Label);
            Assert.Equal("Break now", working.Buttons[0]);
        }
        sim.Probe.Call = new CallInfo(true, false, sim.Clock.Now, false, "Zoom");
        sim.Run(Min(5));
        using var call = (InfoToast)sim.Engine.Breaks.StatusCard(sim.Engine.Peek(), 0, () => { }).Create();
        Assert.Equal("In a call · Zoom", call.StatusLines!.Label);
        Assert.Equal("Stand-up card in 40 min", call.StatusLines.Extra);
    }

    [Fact]
    public void Durations_never_say_zero_minutes()
    {
        Assert.Equal("1 h", MenuHelpers.Span(TimeSpan.FromHours(1)));
        Assert.Equal("1 h 5 min", MenuHelpers.Span(TimeSpan.FromMinutes(65)));
        Assert.Equal("25 min", MenuHelpers.Span(TimeSpan.FromMinutes(24.5)));
    }

    // ---- calls, games, presenting ----

    [Fact]
    public void The_audio_only_call_card_waits_until_45_minutes_into_the_call()
    {
        using var sim = new Sim(Monday.AddHours(10), s =>
        {
            s.Breaks.Enabled = false; s.Water.Enabled = false;
            s.Routine.Enabled = true; s.Routine.StandOnCalls = true; s.Routine.EyeRest = false; s.Routine.DeskCheck = false;
        });
        sim.Probe.Call = new CallInfo(true, false, sim.Clock.Now, false, "Zoom");   // camera off
        sim.Run(Min(44), () => Assert.Equal(0, sim.A.CardCount));
        Assert.True(sim.RunUntil("day", Min(2)));
    }

    [Theory]
    [InlineData(30, true)]    // "Stand up for a minute" comes first and you press Done: the audio-only card must not follow it
    [InlineData(46, false)]   // the audio-only card comes first, the break is due a minute later: its card waits
    public void Only_one_stand_up_card_in_a_camera_off_call(int sitMinutes, bool done)
    {
        using var sim = new Sim(Monday.AddHours(9), s =>
        {
            s.Breaks.SitMinutes = sitMinutes; s.Water.Enabled = false; s.Routine.Enabled = true; s.Routine.StandOnCalls = true;
            s.Routine.EyeRest = false; s.Routine.DeskCheck = false;
        });
        sim.Probe.Call = new CallInfo(true, false, sim.Clock.Now, false, "Zoom");   // camera off
        sim.Run(Min(44), () => Assert.Equal(0, sim.A.CardCount));
        Assert.True(sim.RunUntil(done ? "standup" : "day", Min(2)));
        if (done) { sim.Engine.Breaks.StoodUp(); sim.A.Close("standup"); }          // what pressing Done does
        else sim.Run(TimeSpan.FromSeconds(8));                                        // ignored: it goes by itself
        sim.Run(Min(13), () => Assert.Empty(sim.A.Keys));
    }

    [Fact]
    public void A_break_due_in_a_call_is_a_stand_up_card_then_the_break_comes_after_the_call()
    {
        using var sim = new Sim(Monday.AddHours(10));
        sim.Run(Min(20));
        sim.Probe.Call = new CallInfo(true, false, sim.Clock.Now, false, "Zoom");
        sim.Run(Min(44), () => Assert.False(sim.A.Showing("standup")));   // not in the first 45 minutes of the call
        Assert.False(sim.Engine.Breaks.IsOpen);                    // no exercise window over a call
        Assert.True(sim.RunUntil("standup", Min(2)));
        Assert.False(sim.Engine.Breaks.IsOpen);
        sim.Run(Min(5));
        Assert.False(sim.Engine.Breaks.IsOpen);

        sim.Probe.Call = CallInfo.None;                            // hung up
        sim.Run(TimeSpan.FromSeconds(5));
        Assert.True(sim.Engine.Breaks.IsOpen);
    }

    [Fact]
    public void Nothing_pops_up_while_presenting_and_it_comes_after()
    {
        using var sim = new Sim(Monday.AddHours(10), s => s.Breaks.Enabled = false);
        sim.Probe.Presenting = true;
        sim.A.Notice("Haraka updated", "Version 2.");
        sim.Run(Min(20), () => Assert.Equal(0, sim.A.CardCount));   // water falls due at 15 min
        sim.Probe.Presenting = false;
        Assert.True(sim.RunUntil("water", Min(2)));
        Assert.True(sim.RunUntil("notice", Min(2)));
    }

    [Fact]
    public void Nothing_pops_up_during_a_game_not_even_a_break()
    {
        using var sim = new Sim(Monday.AddHours(10), s => s.Games.AfterGameBreak = false);
        sim.Probe.GameRunning = true;
        sim.Run(Min(45), () =>
        {
            Assert.Equal(0, sim.A.CardCount);
            Assert.False(sim.Engine.Breaks.IsOpen);
        });
    }

    [Fact]
    public void The_athan_still_plays_in_a_game_but_without_a_card()
    {
        using var sim = new Sim(Monday.AddHours(3), s => s.Breaks.Enabled = false, located: true);
        sim.Probe.GameRunning = true;
        sim.Jump(sim.Prayers.Maghrib.AddMinutes(-1));
        sim.Run(Min(3), () => Assert.False(sim.A.Showing("prayer")));
        Assert.Contains("Maghrib", sim.S.State.AthanDone);   // it did play (short and quiet)
    }

    // ---- switches ----

    [Fact]
    public void A_feature_switched_off_shows_nothing()
    {
        using var sim = new Sim(Monday.AddHours(10), s => { s.Water.Enabled = false; s.Breaks.Enabled = false; });
        sim.Run(Min(60), () => Assert.False(sim.A.Showing("water")));
    }

    [Fact]
    public void Breaks_switched_off_means_no_break_window()
    {
        using var sim = new Sim(Monday.AddHours(10), s => { s.Breaks.Enabled = false; s.Water.Enabled = false; });
        sim.Run(Min(45), () =>
        {
            Assert.False(sim.Engine.Breaks.IsOpen);
            Assert.False(sim.A.Showing("break-soon"));
        });
    }

    // ---- rest day ----

    [Fact]
    public void A_rest_day_turns_breaks_into_short_walks()
    {
        using var sim = new Sim(Monday.AddHours(10), s => s.Water.Enabled = false);
        sim.S.State.RestDate = sim.Clock.Now.ToString("yyyy-MM-dd");
        Assert.True(sim.Engine.Breaks.Resting);
        Assert.True(sim.RunUntil("rest-walk", Min(35)), "the walk card comes when the break would");
        Assert.False(sim.Engine.Breaks.IsOpen);                    // never the exercise window
        Assert.False(sim.A.Showing("break-soon"));
    }

    [Fact]
    public void A_rest_day_keeps_the_stand_up_card_in_calls()
    {
        using var sim = new Sim(Monday.AddHours(10), s => s.Water.Enabled = false);
        sim.S.State.RestDate = sim.Clock.Now.ToString("yyyy-MM-dd");
        sim.Run(Min(20));
        sim.Probe.Call = new CallInfo(true, false, sim.Clock.Now, false, "Zoom");
        Assert.True(sim.RunUntil("standup", Min(47)));
        sim.Probe.Call = CallInfo.None;
        sim.Run(Min(2));
        Assert.False(sim.Engine.Breaks.IsOpen);                    // no exercise window after the call either
    }

    [Fact]
    public void A_rest_day_ends_at_midnight()
    {
        using var sim = new Sim(Monday.AddHours(10), s => s.Water.Enabled = false);
        sim.S.State.RestDate = sim.Clock.Now.ToString("yyyy-MM-dd");
        sim.Jump(Monday.AddDays(1).AddHours(10));
        Assert.False(sim.Engine.Breaks.Resting);
        sim.Run(Min(35));
        Assert.True(sim.Engine.Breaks.IsOpen);                     // the next day the exercise window is back
    }

    // ---- Quran and sunnah ----

    [Fact]
    public void The_Quran_reminder_comes_after_the_chosen_prayer_and_fades()
    {
        using var sim = new Sim(Monday.AddHours(3), s =>
        {
            s.Breaks.Enabled = false; s.Water.Enabled = false; s.Azkar.Enabled = false;
            s.Faith.Enabled = true; s.Faith.Duha = false; s.Faith.BedtimeMinutes = -1; s.Faith.QuranAfter = "Asr";
        }, located: true);
        var from = FaithCoach.QuranFrom(sim.Prayers, "Asr");
        sim.Jump(from.AddMinutes(-5));
        sim.Run(Min(4), () => Assert.False(sim.A.Showing("faith")));
        Assert.True(sim.RunUntil("faith", Min(2)));
        sim.Run(TimeSpan.FromSeconds(95));
        Assert.False(sim.A.Showing("faith"));
    }

    [Fact]
    public void Duha_is_offered_between_sunrise_and_Dhuhr()
    {
        using var sim = new Sim(Monday.AddHours(3), s =>
        {
            s.Breaks.Enabled = false; s.Water.Enabled = false; s.Azkar.Enabled = false;
            s.Faith.Enabled = true; s.Faith.QuranPages = 0; s.Faith.BedtimeMinutes = -1;
        }, located: true);
        var (from, until) = FaithCoach.DuhaWindow(sim.Prayers);
        Assert.True(from > sim.Prayers.Sunrise && until < sim.Prayers.Dhuhr);
        sim.Jump(from.AddMinutes(-3));
        sim.Run(Min(2), () => Assert.False(sim.A.Showing("faith")));
        Assert.True(sim.RunUntil("faith", Min(2)));
    }

    [Fact]
    public void Reading_moves_the_page_on_and_counts_a_khatma()
    {
        var s = new Settings { Faith = { QuranPages = 20 }, State = { QuranPage = 600 } };
        using var clock = Clock.Use(new FakeClock(Monday.AddHours(16)));
        History.Init(s);
        var coach = new FaithCoach(s, new Attention { Headless = true });
        coach.ReadToday();
        Assert.Equal(1, s.State.Khatmas);
        Assert.Equal(16, s.State.QuranPage);                      // read 600..604 and 1..15: next is 16
        Assert.Equal(Clock.Today, s.State.QuranDate);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(21, 1)]
    [InlineData(22, 2)]
    [InlineData(581, 29)]
    [InlineData(582, 30)]
    [InlineData(604, 30)]
    public void Juz_of_a_page(int page, int juz) => Assert.Equal(juz, FaithCoach.Juz(page));

    [Fact]
    public void Wind_down_never_before_Isha()
    {
        var p = new PrayerDay(Monday.AddHours(5), Monday.AddHours(6.5), Monday.AddHours(12), Monday.AddHours(15), Monday.AddHours(17.5), Monday.AddHours(22));
        var w = FaithCoach.WindDownWindow(p, Monday, 22 * 60);
        Assert.NotNull(w);
        Assert.Equal(Monday.AddHours(22).AddMinutes(20), w.Value.From);
        Assert.Null(FaithCoach.WindDownWindow(p, Monday, -1));
    }
}
