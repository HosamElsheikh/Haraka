namespace Haraka.Tests;

/// <summary>Games: nothing during one, a stretch break right after it.</summary>
public sealed class GameTests
{
    static readonly DateTime T0 = new(2030, 1, 5, 20, 0, 0);   // a Saturday evening

    static Moment At(DateTime now, bool inGame, bool paused = false, bool breakOpen = false) =>
        new(now, TimeSpan.Zero, Workday: false, DayClosed: false, paused, Meeting: false, CameraOn: false,
            MeetingStarted: DateTime.MinValue, MeetingJustEnded: false, Ramadan: false, Fasting: false, Prayers: null, Weather: null,
            breakOpen, BreakSoon: false, InGame: inGame);

    sealed class FakeWindow : IPausable
    {
        public bool Open, Hidden;
        public int Resumed;
        public bool Suspend() { if (!Open) return false; Hidden = true; return true; }
        public void Resume() { Hidden = false; Resumed++; }
    }

    sealed class FakeBreaks : IBreaks, IPausable
    {
        public bool Open, Hidden;
        public int Resumed;
        public bool Suspend() { if (!Open) return false; Hidden = true; return true; }
        public void Resume() { Hidden = false; Resumed++; }
        public readonly List<BreakKind?> Started = new();
        public TimeSpan Remaining => TimeSpan.FromMinutes(30);
        public TimeSpan SinceLastBreak => TimeSpan.FromHours(1);
        public void Start(BreakKind? kind) => Started.Add(kind);
        public void StoodUp() { }
        public DateTime LastCallCard => DateTime.MinValue;
        public void CallCardShown() { }
        public void Hold(TimeSpan span) { }
        public void ResetSitTimer() { }
        public bool Resting { get; set; }
        public event Action<BreakOutcome>? Ended;
        public void End(BreakOutcome o) => Ended?.Invoke(o);
    }

    [Fact]
    public void No_after_game_break_on_a_rest_day()
    {
        var s = new Settings();
        var breaks = new FakeBreaks { Resting = true };
        var coach = new GameCoach(s, new Attention(), breaks);
        var now = T0;
        for (int sec = 0; sec <= 30 * 60; sec += 5, now = now.AddSeconds(5)) coach.Tick(At(now, coach.Update(now, running: true)));
        Idle(coach, now, TimeSpan.FromMinutes(10));
        Assert.Empty(breaks.Started);
        Assert.False(coach.Pending);
    }

    /// <summary>Plays a game of `minutes`, then lets time pass with the game closed; returns the coach.</summary>
    static (GameCoach Coach, FakeBreaks Breaks, DateTime Now) PlayGame(int minutes, Settings? s = null)
    {
        s ??= new Settings();
        var breaks = new FakeBreaks();
        var coach = new GameCoach(s, new Attention(), breaks);
        var now = T0;
        for (int sec = 0; sec <= minutes * 60; sec += 5, now = now.AddSeconds(5))
        {
            bool inGame = coach.Update(now, running: true);
            Assert.True(inGame);
            coach.Tick(At(now, inGame));
        }
        return (coach, breaks, now);
    }

    static DateTime Idle(GameCoach coach, DateTime now, TimeSpan span)
    {
        for (var end = now + span; now < end; now = now.AddSeconds(5))
            coach.Tick(At(now, coach.Update(now, running: false)));
        return now;
    }

    [Fact]
    public void No_break_during_a_game_and_one_after_it()
    {
        var (coach, breaks, now) = PlayGame(30);
        Assert.Empty(breaks.Started);                         // nothing for the whole game

        now = Idle(coach, now, TimeSpan.FromSeconds(10));
        Assert.Empty(breaks.Started);                         // the game process only just closed: wait (reconnects)

        Idle(coach, now, TimeSpan.FromSeconds(30));
        Assert.Equal(new BreakKind?[] { BreakKind.Game }, breaks.Started);   // then exactly one after-game break
    }

    [Fact]
    public void A_reconnect_is_still_the_same_game()
    {
        var (coach, breaks, now) = PlayGame(20);
        now = Idle(coach, now, TimeSpan.FromSeconds(10));     // crashed…
        for (int i = 0; i < 60; i++, now = now.AddSeconds(5)) // …and back in for 5 more minutes
            coach.Tick(At(now, coach.Update(now, running: true)));
        Assert.Empty(breaks.Started);
        Idle(coach, now, TimeSpan.FromMinutes(1));
        Assert.Single(breaks.Started);
    }

    [Fact]
    public void Short_games_and_remakes_get_no_break()
    {
        var (coach, breaks, now) = PlayGame(4);
        Idle(coach, now, TimeSpan.FromMinutes(1));
        Assert.Empty(breaks.Started);
    }

    [Fact]
    public void Turned_off_means_no_break()
    {
        var s = new Settings { Games = { AfterGameBreak = false } };
        var (coach, breaks, now) = PlayGame(30, s);
        Idle(coach, now, TimeSpan.FromMinutes(1));
        Assert.Empty(breaks.Started);
    }

    [Fact]
    public void Straight_into_the_next_game_means_the_break_waits_for_its_end()
    {
        var s = new Settings();
        var breaks = new FakeBreaks();
        var coach = new GameCoach(s, new Attention(), breaks);
        var now = T0;
        void Play(int minutes, bool running)
        {
            for (int i = 0; i < minutes * 12; i++, now = now.AddSeconds(5))
                coach.Tick(At(now, coach.Update(now, running), paused: false, breakOpen: true));   // break window can't open yet
        }
        Play(30, true);
        Play(1, false);                 // game over: a break is waiting (the window is busy, so it can't open)
        Assert.True(coach.Pending);
        Play(25, true);                 // queued straight into the next one
        Assert.False(coach.Pending);
        Assert.Empty(breaks.Started);
    }

    [Fact]
    public void A_snoozed_after_game_break_comes_back_but_not_during_a_game()
    {
        var (coach, breaks, now) = PlayGame(30);
        now = Idle(coach, now, TimeSpan.FromMinutes(1));
        Assert.Single(breaks.Started);
        breaks.End(new BreakOutcome(BreakResult.Snoozed, BreakKind.Game, 0));
        Assert.True(coach.Pending);
    }

    /// <summary>Runs `minutes` of game, then 30 s after it, through a coach that can pause the break and the reader.</summary>
    static void GameWith(GameCoach coach, FakeBreaks breaks, int minutes, Action? duringGame = null)
    {
        var now = T0;
        for (int i = 0; i <= minutes * 12; i++, now = now.AddSeconds(5))
        {
            bool inGame = coach.Update(now, running: true);
            if (i == 1) duringGame?.Invoke();
            coach.Tick(At(now, inGame, breakOpen: breaks.Open));
        }
        for (int i = 0; i < 6; i++, now = now.AddSeconds(5))
            coach.Tick(At(now, coach.Update(now, running: false), breakOpen: breaks.Open));
    }

    [Fact]
    public void Azkar_you_were_reading_step_aside_for_the_game_and_come_back_after_it()
    {
        var breaks = new FakeBreaks();
        var reader = new FakeWindow { Open = true };
        var coach = new GameCoach(new Settings(), new Attention(), breaks, breaks, reader);
        GameWith(coach, breaks, 25, duringGame: () =>
        {
            Assert.True(reader.Hidden);                   // gone the moment the game starts
            Assert.Equal(1, coach.SuspendedCount);
        });
        Assert.False(reader.Hidden);                      // back after the game, where you were
        Assert.Equal(1, reader.Resumed);
    }

    [Fact]
    public void A_break_you_were_in_comes_back_and_counts_as_the_after_game_break()
    {
        var breaks = new FakeBreaks { Open = true };
        var coach = new GameCoach(new Settings(), new Attention(), breaks, breaks, new FakeWindow());
        GameWith(coach, breaks, 25, duringGame: () => Assert.True(breaks.Hidden));
        Assert.False(breaks.Hidden);
        Assert.Equal(1, breaks.Resumed);
        breaks.Open = false;                              // you finish it
        coach.Tick(At(T0.AddHours(1), inGame: false));
        Assert.Empty(breaks.Started);                     // and no second break on top
    }

    [Fact]
    public void A_call_hides_the_azkar_and_the_break_and_brings_them_back_when_it_ends()
    {
        var breaks = new FakeBreaks { Open = true };
        var reader = new FakeWindow { Open = true };
        var coach = new GameCoach(new Settings(), new Attention(), breaks, breaks, reader);
        var now = T0;
        coach.Update(now, running: false, inCall: false);
        for (int i = 0; i < 10; i++, now = now.AddMinutes(1))
        {
            coach.Update(now, running: false, inCall: true);
            Assert.True(reader.Hidden && breaks.Hidden);   // gone for the whole call
        }
        coach.Update(now, running: false, inCall: false);
        Assert.False(reader.Hidden || breaks.Hidden);     // back right after it, where you were
        Assert.Equal((1, 1), (reader.Resumed, breaks.Resumed));
        Assert.False(coach.Pending);                      // a call isn't a game: no after-game break
    }

    [Fact]
    public void Nothing_open_means_nothing_to_bring_back()
    {
        var breaks = new FakeBreaks();
        var reader = new FakeWindow();
        var coach = new GameCoach(new Settings(), new Attention(), breaks, breaks, reader);
        GameWith(coach, breaks, 25, duringGame: () => Assert.Equal(0, coach.SuspendedCount));
        Assert.Equal(0, reader.Resumed + breaks.Resumed);
        Assert.Equal(new BreakKind?[] { BreakKind.Game }, breaks.Started);   // just the usual after-game break
    }

    [Fact]
    public void A_paused_break_window_keeps_its_step_and_seconds()
    {
        using var form = new BreakForm(new Settings(), canSnooze: true, BreakKind.Day);
        _ = form.Handle;
        Thread.Sleep(300);
        form.Pause();
        var before = form.Position;
        Thread.Sleep(600);                                 // "the game"
        Assert.Equal(before, form.Position);              // the clock stood still
        Assert.False(form.Visible);
        form.Continue();
        Thread.Sleep(200);
        Assert.Equal(before.Step, form.Position.Step);
        Assert.True(form.Position.Seconds > before.Seconds);   // and runs again from there
    }

    [Theory]
    [InlineData(Priority.Ambient)]
    [InlineData(Priority.Nudge)]
    [InlineData(Priority.Important)]
    [InlineData(Priority.Urgent)]
    public void Nothing_pops_up_during_a_game(Priority p)
    {
        var a = new Attention();
        Assert.False(a.May(p, At(T0, inGame: true), meetingCard: true));
        Assert.True(a.May(Priority.Urgent, At(T0, inGame: false)));
    }

    [Fact]
    public void In_a_game_the_athan_is_the_quiet_one()
    {
        Assert.True(At(T0, inGame: true).Quiet);
    }

    [Fact]
    public void The_after_game_break_stretches_the_gaming_spots()
    {
        var s = new Settings();
        foreach (int round in new[] { 0, 1 })
        {
            var plan = Planner.Plan(round, BreakKind.Game, s);
            Assert.Equal(5, plan.Count);
            Assert.Contains(plan, p => p.Ex.Name == "GMB wrist prep");                  // wrists after mouse and keyboard
            Assert.Contains(plan, p => p.Ex.Category == Category.LowerBack);
            Assert.Contains(plan, p => p.Ex.Category == Category.Hamstring);
            Assert.Contains(plan, p => p.Ladder?.Id is "squat" or "pushup");            // and one real set
        }
    }
}
