namespace Haraka.Tests;

/// <summary>
/// The reminders don't wait for each other: water, azkar and Quran come at their own times whether or not you have
/// exercised yet. The one thing they share is the screen: none of them shows over the exercise window.
/// </summary>
public sealed partial class DaySimulatorTests
{
    /// <summary>A real morning: the PC starts at 8:23, everything is switched on, the first break is due at 8:53.</summary>
    static readonly DateTime SignIn = Monday.AddHours(8).AddMinutes(23);

    static readonly string[] Reminders = { "water", "azkar", "faith" };

    static Sim Morning(Action<Settings>? setup = null) => new(SignIn, s =>
    {
        s.Faith.Enabled = true; s.Faith.QuranPages = 4; s.Faith.QuranAfter = "Fajr";
        s.Routine.Enabled = true;
        setup?.Invoke(s);
    }, located: true);

    /// <summary>When each card first shows; stops at the first break, or after `limit`.</summary>
    static Dictionary<string, DateTime> FirstShown(Sim sim, TimeSpan limit)
    {
        var first = new Dictionary<string, DateTime>();
        for (var end = sim.Clock.Now + limit; sim.Clock.Now < end && !sim.Engine.Breaks.IsOpen;)
        {
            sim.Run(TimeSpan.FromSeconds(1));
            foreach (var k in sim.A.Keys) first.TryAdd(k, sim.Clock.Now);
        }
        return first;
    }

    // ---- they don't wait for the first exercise ----

    [Fact]
    public void Water_azkar_and_Quran_all_come_before_the_first_exercise()
    {
        using var sim = Morning();
        var first = FirstShown(sim, Min(60));
        Assert.True(sim.Engine.Breaks.IsOpen, "the first break did come, after them");
        foreach (var key in Reminders)
        {
            Assert.True(first.ContainsKey(key), $"{key} waited for the exercise");
            Assert.True(first[key] - SignIn >= Min(2), $"{key} came while still signing in, where nobody sees it");
        }
    }

    [Theory]
    [InlineData("water")]
    [InlineData("azkar")]
    [InlineData("faith")]
    public void A_reminder_comes_at_the_same_time_whatever_else_is_on(string key)
    {
        DateTime When(Action<Settings> setup)
        {
            using var sim = Morning(setup);
            var first = FirstShown(sim, Min(29));
            Assert.True(first.ContainsKey(key), $"no {key} card");
            return first[key];
        }
        var together = When(_ => { });
        var withoutBreaks = When(s => s.Breaks.Enabled = false);
        var alone = When(s =>
        {
            s.Breaks.Enabled = s.Routine.Enabled = s.Prayers.Athan = false;
            s.Water.Enabled = key == "water"; s.Azkar.Enabled = key == "azkar"; s.Faith.Enabled = key == "faith";
        });
        Assert.Equal(together, withoutBreaks);
        Assert.Equal(together, alone);
    }

    [Theory]
    [InlineData("off")]
    [InlineData("rest day")]
    [InlineData("day off")]
    [InlineData("done for today")]
    public void Without_any_exercise_the_reminders_still_come(string why)
    {
        using var sim = Morning(s =>
        {
            if (why == "off") s.Breaks.Enabled = false;
            if (why == "rest day") s.State.RestDate = SignIn.ToString("yyyy-MM-dd");
            if (why == "day off") s.Workday.Days = 0;
            if (why == "done for today") s.State.DayClosedDate = SignIn.ToString("yyyy-MM-dd");
        });
        var first = FirstShown(sim, Min(60));
        Assert.False(sim.Engine.Breaks.IsOpen);
        foreach (var key in Reminders) Assert.True(first.ContainsKey(key), $"no {key} card");
    }

    [Fact]
    public void A_break_held_back_by_lunch_does_not_hold_the_others()
    {
        using var sim = new Sim(Monday.AddHours(8), s => s.Water.Enabled = false, located: true);
        sim.S.Azkar.Enabled = false;
        sim.Run(Min(25));
        sim.Engine.Breaks.Hold(Min(40));                           // due at 30 min, but it can't open before 65
        sim.Run(Min(10));
        Assert.False(sim.Engine.Breaks.IsOpen);
        sim.S.Azkar.Enabled = true;
        Assert.True(sim.RunUntil("azkar", TimeSpan.FromSeconds(5)), "azkar waited for a break that isn't coming yet");
    }

    [Fact]
    public void A_break_held_back_by_a_prayer_does_not_hold_the_others()
    {
        using var sim = new Sim(Monday.AddHours(3), s => { s.Water.Enabled = false; s.Azkar.Enabled = false; }, located: true);
        var asr = sim.Prayers.Asr;
        sim.Jump(asr.AddMinutes(-39));
        sim.Run(Min(33));                                          // the break fell due 9 minutes before Asr
        Assert.False(sim.Engine.Breaks.IsOpen);
        Assert.False(sim.Engine.Last!.BreakSoon);
        sim.Run(asr.AddSeconds(-30) - sim.Clock.Now);
        Assert.True(sim.Engine.Last!.BreakSoon);                   // now it really is about to open
    }

    [Fact]
    public void A_break_hidden_by_a_call_does_not_hold_the_water()
    {
        using var sim = new Sim(Monday.AddHours(10), s => s.Azkar.Enabled = false);
        sim.Run(Min(31));
        Assert.True(sim.Engine.Breaks.IsOpen);
        sim.Probe.Call = new CallInfo(true, false, sim.Clock.Now, false, "Zoom");   // the call hides the exercise window
        Assert.True(sim.RunUntil("water", Min(30)), "water waited for an exercise you can't do during the call");

        sim.Probe.Call = CallInfo.None;                            // hung up with the card still up: the exercise is back
        sim.Run(TimeSpan.FromSeconds(1));
        Assert.True(sim.Engine.Breaks.OnScreen);
        Assert.Empty(sim.A.Keys);                                  // and the card has stepped aside
    }

    // ---- but never over an exercise ----

    [Theory]
    [InlineData(BreakResult.Completed)]
    [InlineData(BreakResult.Skipped)]
    [InlineData(BreakResult.Snoozed)]
    public void In_a_whole_day_no_reminder_shows_over_an_exercise(BreakResult answer)
    {
        using var sim = Morning();
        DateTime? opened = null;
        int breaks = 0;
        var shown = new Dictionary<string, int>();
        var was = new HashSet<string>();
        sim.Run(TimeSpan.FromHours(10), () =>
        {
            // Two calls, one of them starting in the middle of whatever is going on.
            var t = sim.Clock.Now.TimeOfDay;
            bool call = t >= new TimeSpan(9, 0, 0) && t < new TimeSpan(9, 50, 0) || t >= new TimeSpan(14, 5, 0) && t < new TimeSpan(14, 30, 0);
            if (call != sim.Probe.Call.InCall) sim.Probe.Call = call ? new CallInfo(true, false, sim.Clock.Now, false, "Zoom") : CallInfo.None;

            var keys = sim.A.Keys.ToHashSet();
            foreach (var k in keys.Except(was)) shown[k] = shown.GetValueOrDefault(k) + 1;
            was = keys;

            if (sim.Engine.Breaks.Window is not BreakForm window) { opened = null; return; }
            if (opened is null) { opened = sim.Clock.Now; breaks++; Assert.DoesNotContain("prayer", keys); }   // never opens over the athan card
            if (sim.Engine.Breaks.OnScreen)
                Assert.All(keys, k => Assert.StartsWith("prayer", k));   // only the athan and its heads-up: prayer times don't move
            if (sim.Engine.Breaks.OnScreen && sim.Clock.Now - opened >= Min(6)) window.Finish(answer, 100);
        });
        Assert.True(breaks >= 5, $"only {breaks} breaks");
        foreach (var key in Reminders) Assert.True(shown.GetValueOrDefault(key) >= 2, $"{key}: {shown.GetValueOrDefault(key)} cards all day");
    }

    [Fact]
    public void A_break_waits_for_the_athan_card_to_go()
    {
        using var sim = new Sim(Monday.AddHours(3), s => { s.Water.Enabled = false; s.Azkar.Enabled = false; }, located: true);
        sim.Jump(sim.Prayers.Dhuhr.AddMinutes(-35));               // the break falls due 5 minutes before Dhuhr
        Assert.True(sim.RunUntil("prayer", Min(36)));
        Assert.False(sim.Engine.Breaks.IsOpen);
        sim.Run(TimeSpan.FromSeconds(8));
        Assert.False(sim.A.Showing("prayer"));
        Assert.True(sim.Engine.Breaks.IsOpen);
    }
}
