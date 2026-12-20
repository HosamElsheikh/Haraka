namespace Haraka.Tests;

/// <summary>The after-work planner: the shape of each evening, and the calorie maths.</summary>
public sealed class EveningTests
{
    // 2030-01-06 is a Sunday. Work Sunday to Thursday (Egypt), 8:30–16:30, bed at 23:00.
    static readonly DateTime Sunday = new(2030, 1, 6);

    static PrayerDay Cairo(DateTime day) => PrayerTimes.Compute(day, 30.06, 31.25, TimeSpan.FromHours(2), PrayerTimes.Find("Egyptian"));

    static DayPlan Plan(DateTime day, EveningSettings? e = null, int shop = 0)
    {
        bool Work(DateTime d) => d.DayOfWeek is not (DayOfWeek.Friday or DayOfWeek.Saturday);
        return EveningPlan.Build(new PlanInput(day, Work(day), Work(day.AddDays(1)), 16 * 60 + 30, 23 * 60, Cairo(day), e ?? new EveningSettings(), shop));
    }

    [Fact]
    public void Monday_is_football_at_eight_with_a_light_dinner_before_and_no_gym()
    {
        var plan = Plan(Sunday.AddDays(1));
        var football = Assert.Single(plan.Blocks, b => b.Kind == BlockKind.Football);
        Assert.Equal(Sunday.AddDays(1).AddHours(20), football.From);
        Assert.False(plan.Has(BlockKind.Gym));
        var dinner = Assert.Single(plan.Blocks, b => b.Kind == BlockKind.Dinner);
        Assert.True(dinner.To <= football.From.AddMinutes(-60));   // eaten at least an hour before kick-off
        Assert.True(plan.Minutes(BlockKind.Study) >= 60);          // an hour of study, football night too
        Assert.Empty(plan.DidNotFit);                              // family time shrinks to fit, but stays
    }

    [Fact]
    public void Gym_days_get_the_gym_and_a_full_study_hour()
    {
        var plan = Plan(Sunday);
        var gym = Assert.Single(plan.Blocks, b => b.Kind == BlockKind.Gym);
        Assert.Equal(90, (int)gym.Length.TotalMinutes);            // 60 in the gym + the way there and back
        Assert.True(gym.From >= Sunday.AddMinutes(16 * 60 + 30));   // after work
        Assert.Equal(60, plan.Minutes(BlockKind.Study));
        Assert.Empty(plan.DidNotFit);
    }

    [Fact]
    public void League_only_when_the_next_day_is_off_and_last_in_the_evening()
    {
        Assert.False(Plan(Sunday).Has(BlockKind.Games));                    // work tomorrow
        var thursday = Plan(Sunday.AddDays(4));                             // Friday off tomorrow
        var games = Assert.Single(thursday.Blocks, b => b.Kind == BlockKind.Games);
        Assert.True(thursday.Blocks.Where(b => b.Kind is BlockKind.Study or BlockKind.Family).All(b => b.To <= games.From));
        Assert.True(Plan(Sunday.AddDays(5)).Has(BlockKind.Games));          // Friday
    }

    [Fact]
    public void Thursday_has_the_weekly_shop_and_a_long_list_adds_one_any_day()
    {
        Assert.True(Plan(Sunday.AddDays(4)).Has(BlockKind.Errands));
        Assert.False(Plan(Sunday.AddDays(2)).Has(BlockKind.Errands));
        Assert.True(Plan(Sunday.AddDays(2), shop: 9).Has(BlockKind.Errands));
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    public void Planned_blocks_never_overlap_and_end_before_bed(int offset)
    {
        var plan = Plan(Sunday.AddDays(offset));
        var flexible = plan.Blocks.Where(b => b.Kind is not (BlockKind.Prayer or BlockKind.Football)).OrderBy(b => b.From).ToList();
        for (int i = 1; i < flexible.Count; i++) Assert.True(flexible[i].From >= flexible[i - 1].To, $"{flexible[i - 1].Key} overlaps {flexible[i].Key}");
        Assert.All(plan.Blocks, b => Assert.True(b.To <= Sunday.AddDays(offset).AddHours(23)));
        // Nothing flexible is planned over a prayer (the gym may be: you pray there).
        foreach (var pr in plan.Blocks.Where(b => b.Kind == BlockKind.Prayer))
            Assert.DoesNotContain(flexible, b => b.Kind is not (BlockKind.WindDown or BlockKind.Gym) && b.From < pr.To && pr.From < b.To);
    }

    [Fact]
    public void Friday_has_jumuah_and_the_day_plan_starts_late_morning()
    {
        var friday = Plan(Sunday.AddDays(5));
        Assert.True(friday.DayOff);
        Assert.Contains(friday.Blocks, b => b.Kind == BlockKind.Prayer && b.Length >= TimeSpan.FromMinutes(60));
        Assert.True(friday.Blocks.Min(b => b.From) >= Sunday.AddDays(5).AddHours(11));
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    public void At_least_an_hour_of_study_every_day_whatever_the_settings(int offset)
    {
        var plan = Plan(Sunday.AddDays(offset), new EveningSettings { StudyWorkday = 0, StudyDayOff = 30 });
        Assert.True(plan.Minutes(BlockKind.Study) >= EveningPlan.MinStudy, $"{plan.Day.DayOfWeek}: {plan.Minutes(BlockKind.Study)} min");
        Assert.DoesNotContain(BlockKind.Study, plan.DidNotFit);
    }

    [Fact]
    public void The_planner_waits_until_you_say_work_is_done()
    {
        static Moment At(bool workday, bool closed) => new(Sunday.AddHours(17), TimeSpan.Zero, workday, closed, false, false, false,
            DateTime.MinValue, false, false, false, null, null, false, false);
        var coach = new EveningCoach(new Settings(), new Attention { Headless = true }, _ => null);
        Assert.False(coach.AfterWork(At(workday: true, closed: false)));   // a workday, still working: hidden
        Assert.True(coach.AfterWork(At(workday: true, closed: true)));     // "Done for today"
        Assert.True(coach.AfterWork(At(workday: false, closed: false)));   // a day off: all day
    }

    [Fact]
    public void Gym_sessions_alternate_A_and_B()
    {
        var e = new EveningSettings();
        Assert.NotEqual(EveningPlan.SessionA(e, Sunday), EveningPlan.SessionA(e, Sunday.AddDays(3)));   // Sunday, Wednesday
        Assert.NotEqual(EveningPlan.SessionA(e, Sunday.AddDays(3)), EveningPlan.SessionA(e, Sunday.AddDays(6)));
    }

    // ---- calories ----

    static EveningSettings Me() => new() { Age = 30, HeightCm = 178, WeightKg = 90, Goal = "Lose" };

    [Fact]
    public void Resting_burn_is_mifflin_st_jeor()
    {
        Assert.Equal(1868, Nutrition.Bmr(Me()));   // 10×90 + 6.25×178 − 5×30 + 5 = 1867.5
    }

    [Fact]
    public void Losing_fat_means_at_most_500_under_and_a_football_day_allows_more()
    {
        var e = Me();
        var rest = Nutrition.Day(e, new DayRecord(), null);
        Assert.Equal((int)Math.Round(1868 * 1.25), rest.Burn);
        Assert.InRange(rest.Burn - rest.Target, 400, 505);
        Assert.Equal(160, rest.ProteinTarget);   // 1.8 g/kg

        var footballPlan = Plan(Sunday.AddDays(1));
        var football = Nutrition.Day(e, new DayRecord(), footballPlan);
        Assert.True(football.Target > rest.Target + 500);                       // two hours of football
        var skipped = Nutrition.Day(e, new DayRecord { Football = "skipped" }, footballPlan);
        Assert.Equal(rest.Target, skipped.Target);
    }

    [Fact]
    public void No_target_until_you_say_who_you_are()
    {
        var day = Nutrition.Day(new EveningSettings(), new DayRecord { Food = { new FoodEntry { Kcal = 300, Protein = 12 } } }, null);
        Assert.Equal(0, day.Target);
        Assert.Equal(300, day.Eaten);
    }

    [Fact]
    public void The_target_never_drops_below_the_floor()
    {
        var small = new EveningSettings { Age = 60, HeightCm = 150, WeightKg = 45, Sex = "Female", Goal = "Lose" };
        Assert.Equal(1200, Nutrition.Day(small, new DayRecord(), null).Target);
    }
}
