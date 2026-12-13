namespace Haraka.Tests;

/// <summary>The "how did it feel?" rules: slow to go up, quick to come down, one rating per day.</summary>
public sealed class ProgressionTests : IDisposable
{
    readonly FakeClock _clock = new(new DateTime(2030, 1, 7, 15, 0, 0));
    readonly IDisposable _using;

    public ProgressionTests() => _using = Clock.Use(_clock);
    public void Dispose() => _using.Dispose();

    void NextDay() => _clock.Advance(TimeSpan.FromDays(1));
    static string Cur(Settings s, Ladder l) => Ladders.Current(l, s)!.Value.Ex.Name;
    static int Dose(Settings s, Ladder l) { Ladders.Current(l, s); return Ladders.State(l, s).Dose; }

    [Fact]
    public void Squat_ladder_climbs_slowly_and_eases_off_quickly()
    {
        var s = new Settings();
        var squat = Ladders.Get("squat");

        Assert.Equal("Squats", Cur(s, squat));                 // new user starts on Squats
        Assert.Equal(0, Dose(s, squat));                       // at the first dose (5 slow reps)

        Ladders.Record(squat, s, Feel.Okay); NextDay();
        Assert.Equal(0, Dose(s, squat));                       // one Okay day: no change yet
        Ladders.Record(squat, s, Feel.Okay); NextDay();
        Assert.Equal(1, Dose(s, squat));                       // two Okay days in a row: next dose
        Ladders.Record(squat, s, Feel.ReallyEasy); NextDay();
        Assert.Equal(2, Dose(s, squat));                       // Really easy: next dose straight away
        Ladders.Record(squat, s, Feel.Okay); NextDay();
        Ladders.Record(squat, s, Feel.Okay); NextDay();
        Assert.NotEqual("Squats", Cur(s, squat));              // two good days at the top dose: next rung
        Assert.Equal(0, Dose(s, squat));                       // a new rung starts at the first dose

        Ladders.Record(squat, s, Feel.Hard); NextDay();
        Assert.Equal("Squats", Cur(s, squat));                 // Hard right after moving up: back down...
        Assert.Equal(2, Dose(s, squat));                       // ...to the previous rung's top dose

        Ladders.Record(squat, s, Feel.Hard); NextDay();
        Assert.Equal(2, Dose(s, squat));                       // one Hard day (not just after a move up): hold
        Ladders.Record(squat, s, Feel.Hard); NextDay();
        Assert.Equal(1, Dose(s, squat));                       // two Hard days in a row: one dose back

        Ladders.Record(squat, s, Feel.ReallyEasy);
        Ladders.Record(squat, s, Feel.Hard);
        NextDay();
        Assert.Equal(1, Dose(s, squat));                       // Really easy then Hard the same day counts as Hard
    }

    [Fact]
    public void Preview_leaves_progress_untouched()
    {
        var s = new Settings();
        var squat = Ladders.Get("squat");
        Ladders.Record(squat, s, Feel.Okay); NextDay();
        var before = Ladders.State(squat, s).Clone();
        Ladders.Preview(squat, s, Feel.ReallyEasy);
        var after = Ladders.State(squat, s);
        Assert.Equal((before.Dose, before.Level, before.Day), (after.Dose, after.Level, after.Day));
    }

    [Fact]
    public void Equipment_you_lack_is_skipped_and_the_hint_names_it()
    {
        var s = new Settings();
        var antirot = Ladders.Get("antirot");
        var available = Ladders.Available(antirot, Gear.Floor);
        Assert.DoesNotContain(available, a => a.Ex.Name == "Banded Pallof press");

        Ladders.SetLevel(antirot, s, available[^1].Index);
        Ladders.State(antirot, s).Dose = 2;
        Assert.Contains("band", Ladders.Preview(antirot, s, Feel.ReallyEasy), StringComparison.OrdinalIgnoreCase);

        s.Training.Gear = Gear.Band;
        Assert.Contains(Ladders.Available(antirot, s.Training.Have), a => a.Ex.Name == "Banded Pallof press");
    }

    [Fact]
    public void Kegels_need_three_good_days_and_wait_a_week_between_rungs()
    {
        var s = new Settings();
        var pelvic = Ladders.Get("pelvic");
        string k0 = Cur(s, pelvic);
        for (int i = 0; i < 2; i++) { Ladders.Record(pelvic, s, Feel.Okay); NextDay(); }
        Assert.Equal(k0, Cur(s, pelvic));                      // two good days are not enough
        Ladders.Record(pelvic, s, Feel.Okay); NextDay();
        string k1 = Cur(s, pelvic);
        Assert.NotEqual(k0, k1);                               // three good days move up
        for (int i = 0; i < 3; i++) { Ladders.Record(pelvic, s, Feel.ReallyEasy); NextDay(); }
        Assert.Equal(k1, Cur(s, pelvic));                      // no second move up within 7 days
    }

    [Fact]
    public void Nordic_curls_only_in_the_end_of_day_workout_and_not_two_days_running()
    {
        var s = new Settings { Training = { Gear = Gear.FootAnchor } };
        var hinge = Ladders.Get("hinge");
        Ladders.SetLevel(hinge, s, Array.IndexOf(hinge.StepNames, "Nordic curls"));

        var strength = Enumerable.Range(0, 12)
            .Select(r => Planner.Plan(r, BreakKind.Strength, s).FirstOrDefault(p => p.Ladder?.Id == "hinge"))
            .First(p => p is not null)!;
        Assert.False(strength.Ex.Heavy);                       // a strength break swaps them for a lighter hinge...
        Assert.False(strength.Rate);                           // ...that doesn't move your level

        Assert.Contains(Planner.Plan(0, BreakKind.Finisher, s), p => p.Ladder?.Id == "hinge" && p.Rate && p.Ex.Heavy);
        NextDay();
        Assert.All(Planner.Plan(0, BreakKind.Finisher, s).Where(p => p.Ladder?.Id == "hinge"), p => Assert.False(p.Ex.Heavy));
    }

    [Fact]
    public void Every_ladder_rung_is_a_real_exercise()
    {
        var missing = Ladders.All.SelectMany(l => l.StepNames).Where(n => Ladders.Find(n) is null);
        Assert.Empty(missing);
    }

    public static TheoryData<Gear> GearSets => new()
    {
        Gear.None,
        Gear.Band,
        Gear.PullUpBar | Gear.DipBars | Gear.Band | Gear.AbWheel | Gear.Bench | Gear.FootAnchor | Gear.Table,
    };

    [Theory]
    [MemberData(nameof(GearSets))]
    public void Every_break_plan_has_exercises_and_only_uses_equipment_you_have(Gear gear)
    {
        foreach (var kind in Enum.GetValues<BreakKind>())
            for (int round = 0; round < 8; round++)
            {
                var plan = Planner.Plan(round, kind, new Settings { Training = { Gear = gear } });
                Assert.True(plan.Count >= 2, $"{kind} round {round}: only {plan.Count} exercises");
                Assert.All(plan, p => Assert.Equal(Gear.None, p.Ex.Needs & ~(gear | Gear.Floor)));
            }
    }

    // ---------- office mode ----------

    [Fact]
    public void Every_floor_exercise_name_exists() =>
        Assert.All(Exercises.FloorNames, n => Assert.NotNull(Ladders.Find(n)));

    [Theory]
    [MemberData(nameof(GearSets))]
    public void Office_mode_never_puts_you_on_the_floor(Gear gear)
    {
        foreach (var kind in Enum.GetValues<BreakKind>())
            for (int round = 0; round < 12; round++)
            {
                var plan = Planner.Plan(round, kind, new Settings { Training = { Gear = gear, Office = true } });
                Assert.True(plan.Count >= 2, $"{kind} round {round}: only {plan.Count} exercises");
                Assert.All(plan, p => Assert.False(p.Ex.Needs.HasFlag(Gear.Floor), $"{kind} round {round}: {p.Ex.Name}"));
            }
    }

    [Fact]
    public void Office_sets_dont_move_your_level()
    {
        var s = new Settings { Training = { Office = true } };
        var push = Ladders.Get("pushup");
        Assert.Equal("Knee push-ups", Ladders.Current(push, s, full: true)!.Value.Ex.Name);   // your level: on the floor
        Assert.Equal("Incline push-ups", Cur(s, push));                                        // today, in the office: the desk
        var plan = Enumerable.Range(0, 8).SelectMany(r => Planner.Plan(r, BreakKind.Finisher, s));
        Assert.All(plan.Where(p => p.Ladder == push), p => Assert.False(p.Rate));             // so it isn't rated
        s.Training.Office = false;
        Assert.Equal("Knee push-ups", Cur(s, push));                                           // back home: same level
    }

    // ---------- what the set asks for matches its timer ----------

    [Theory]
    [MemberData(nameof(GearSets))]
    public void A_hold_runs_exactly_as_long_as_it_says_and_rep_moves_say_how_many(Gear gear)
    {
        foreach (var kind in Enum.GetValues<BreakKind>())
            for (int round = 0; round < 8; round++)
                foreach (var p in Planner.Plan(round, kind, new Settings { Training = { Gear = gear } }))
                {
                    if (p.Ex.Hold)
                    {
                        string want = p.Ex.TwoSided ? $"hold {p.Duration / 2} s per side" : $"hold {p.Duration} s";
                        Assert.Equal(want, p.Aim);                                                // "hold 20 s" runs 20 s
                    }
                    else if (Exercises.Aims.ContainsKey(p.Ex.Name) || p.Ladder is { Slot: not LadderSlot.Pelvic })
                        Assert.False(p.Aim.Length == 0, $"{kind} round {round}: {p.Ex.Name} says no count");
                }
    }

    [Fact]
    public void Plank_at_the_first_dose_is_a_20_second_set_and_side_plank_15_s_a_side()
    {
        var s = new Settings();
        var plank = Planner.Plan(0, BreakKind.Strength, s).First(p => p.Ex.Name == "Plank");
        Assert.Equal(20, plank.Duration);
        Assert.Equal("hold 20 s", plank.Aim);
        var side = Planner.Plan(1, BreakKind.Finisher, s).First(p => p.Ex.Name == "Side plank (knees)");
        Assert.Equal(30, side.Duration);
        Assert.Equal("hold 15 s per side", side.Aim);
        var sky = Planner.Plan(0, BreakKind.WakeUp, s).First(p => p.Ex.Name == "Squat sky reaches");
        Assert.Equal("8 slow reps", sky.Aim);
    }

    [Fact]
    public void Every_rep_aim_names_a_real_exercise()
    {
        foreach (var name in Exercises.Aims.Keys) Assert.Contains(Exercises.Catalog, e => e.Name == name);
    }
}
