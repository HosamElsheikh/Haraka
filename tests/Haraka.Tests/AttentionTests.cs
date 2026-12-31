namespace Haraka.Tests;

/// <summary>The arbiter's rules: what may appear on screen, and when.</summary>
public sealed class AttentionTests
{
    static Moment At(bool paused = false, bool meeting = false, bool breakOpen = false, bool breakSoon = false) =>
        new(new DateTime(2030, 1, 6, 11, 0, 0), TimeSpan.Zero, Workday: true, DayClosed: false, paused, meeting, CameraOn: false,
            MeetingStarted: DateTime.MinValue, MeetingJustEnded: false, Ramadan: false, Fasting: false, Prayers: null, Weather: null,
            breakOpen, breakSoon);

    static Form Card(Attention a, Priority p, string? key = null) =>
        a.Show(new CardRequest { Key = key ?? p.ToString(), Priority = p, Create = () => new Form { ShowInTaskbar = false } });

    [Fact]
    public void Urgent_cards_always_show()
    {
        var a = new Attention { Headless = true };
        Assert.True(a.May(Priority.Urgent, At(paused: true, meeting: true, breakOpen: true, breakSoon: true)));
    }

    [Theory]
    [InlineData(Priority.Ambient)]
    [InlineData(Priority.Nudge)]
    [InlineData(Priority.Important)]
    public void Nothing_else_while_a_break_window_is_open_or_paused(Priority p)
    {
        var a = new Attention { Headless = true };
        Assert.False(a.May(p, At(breakOpen: true), meetingCard: true));
        Assert.False(a.May(p, At(paused: true), meetingCard: true));
    }

    [Fact]
    public void Nothing_else_while_an_exclusive_window_is_open()
    {
        var a = new Attention { Headless = true };
        using var reader = new Form();
        a.Exclusive(reader);
        Assert.False(a.May(Priority.Nudge, At()));
        Assert.True(a.May(Priority.Urgent, At()));
    }

    [Fact]
    public void In_a_meeting_only_cards_meant_for_meetings()
    {
        var a = new Attention { Headless = true };
        Assert.False(a.May(Priority.Nudge, At(meeting: true)));
        Assert.True(a.May(Priority.Nudge, At(meeting: true), meetingCard: true));
        Assert.False(a.May(Priority.Important, At(meeting: true)));
    }

    [Fact]
    public void Right_before_a_break_only_nudges()
    {
        var a = new Attention { Headless = true };
        Assert.True(a.May(Priority.Nudge, At(breakSoon: true)));
        Assert.False(a.May(Priority.Important, At(breakSoon: true)));
        Assert.False(a.May(Priority.Ambient, At(breakSoon: true)));
    }

    [Fact]
    public void Ambient_cards_only_when_the_corner_is_empty()
    {
        var a = new Attention { Headless = true };
        Assert.True(a.May(Priority.Ambient, At()));
        using var water = Card(a, Priority.Nudge);
        Assert.False(a.May(Priority.Ambient, At()));
        Assert.True(a.May(Priority.Nudge, At()));
    }

    [Fact]
    public void A_starting_break_clears_every_card_except_urgent_ones_and_says_why()
    {
        var a = new Attention { Headless = true };
        var nudge = Card(a, Priority.Nudge);
        var athan = Card(a, Priority.Urgent);
        bool closedForBreak = false;
        nudge.FormClosed += (_, _) => closedForBreak = a.ClosingForBreak;

        a.ClearForBreak();

        Assert.True(nudge.IsDisposed || !nudge.Visible);
        Assert.True(closedForBreak);
        Assert.False(athan.IsDisposed);
        Assert.False(a.ClosingForBreak);
        Assert.Equal(1, a.CardCount);
        athan.Dispose();
    }

    // ---- how long cards stay ----

    static readonly DateTime Noon = new(2030, 1, 6, 12, 0, 0);

    /// <summary>Ticks the arbiter once a second for this long.</summary>
    static void Run(Attention a, FakeClock clock, TimeSpan span)
    {
        for (var end = clock.Now + span; clock.Now < end; clock.Advance(TimeSpan.FromSeconds(1))) a.Tick(At());
    }

    [Fact]
    public void Every_card_goes_after_five_seconds_even_while_the_athan_plays()
    {
        var clock = new FakeClock(Noon);
        using var _ = Clock.Use(clock);
        var a = new Attention { Headless = true };
        a.Show(new CardRequest
        {
            Key = "prayer", Priority = Priority.Urgent, Lifetime = PrayerCoach.CardLifetime,
            Create = () => new Form { ShowInTaskbar = false },
        });
        a.Show(new CardRequest
        {
            Key = "long", Priority = Priority.Important, Lifetime = TimeSpan.FromMinutes(10),
            Create = () => new Form { ShowInTaskbar = false },
        });

        Assert.Equal(TimeSpan.FromSeconds(5), Attention.MaxLifetime);
        Run(a, clock, TimeSpan.FromSeconds(3));
        Assert.True(a.Showing("prayer"));
        Run(a, clock, TimeSpan.FromSeconds(3));
        Assert.False(a.Showing("prayer"));   // the athan plays on; its card is gone
        Assert.False(a.Showing("long"));     // a longer lifetime asked for is capped
    }

    [Fact]
    public void The_water_card_stays_twenty_seconds()
    {
        var clock = new FakeClock(Noon);
        using var _ = Clock.Use(clock);
        var a = new Attention { Headless = true };
        new WaterCoach(new Settings { Water = { Sound = false } }, a) { FetchWeather = false }.ShowNow();

        Run(a, clock, TimeSpan.FromSeconds(19));
        Assert.True(a.Showing("water"));
        Run(a, clock, TimeSpan.FromSeconds(3));
        Assert.False(a.Showing("water"));
    }

    [Fact]
    public void Every_card_has_its_own_deadline_even_if_the_loop_stalls()
    {
        var card = new CardRequest { Key = "k", Priority = Priority.Nudge, Lifetime = TimeSpan.FromSeconds(12), Create = () => new Form() };
        Assert.Equal(TimeSpan.FromSeconds(7), Attention.DeadlineOf(card));
    }
}
