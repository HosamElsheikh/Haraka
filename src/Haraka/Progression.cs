using System.Globalization;

namespace Haraka;

/// <summary>How a set felt, asked after the break.</summary>
public enum Feel { ReallyEasy = 0, Okay = 1, Hard = 2 }

/// <summary>Which job a ladder does in a workout.</summary>
public enum LadderSlot { Pull, Squat, Hinge, Dip, Push, AntiExtension, AntiRotation, Extension, Flexion, LegRaise, Pelvic }

/// <summary>
/// A progression: the same movement pattern from easiest to hardest, like the Recommended Routine's progressions.
/// Steps are exercise names looked up in <see cref="Exercises.Catalog"/>; rungs whose equipment you don't have are
/// skipped, so the ladder still works (with fewer rungs) until you tick that equipment in the tray menu.
/// </summary>
public sealed record Ladder(string Id, string Family, LadderSlot Slot, string[] StepNames)
{
    /// <summary>Dose steps within each rung (Recommended Routine: start at 3×5, climb to 3×8, then the next rung).</summary>
    public int Doses { get; init; } = 3;
    /// <summary>Good days (Okay or easier) in a row needed to move up.</summary>
    public int GoodDaysToAdvance { get; init; } = 2;
    /// <summary>Minimum days between two moves up to a new rung.</summary>
    public int CooldownDays { get; init; } = 3;
    /// <summary>Where a new user starts.</summary>
    public int DefaultLevel { get; init; }
}

/// <summary>Saved progress on one ladder.</summary>
public sealed class LadderState
{
    public int Level { get; set; } = -1;            // index into the ladder's StepNames (-1 = not started)
    public int Dose { get; set; }                   // 0..Doses-1 within the rung
    public string Day { get; set; } = "";           // last day a rating was given (yyyy-MM-dd)
    public int DayFeel { get; set; } = -1;          // the most cautious rating that day
    public bool Settled { get; set; } = true;       // that day's rating has been applied
    public int Good { get; set; }                   // good days in a row
    public int Hard { get; set; }                   // hard days in a row
    public string LevelUpDay { get; set; } = "";    // day of the last move up to a new rung
    public int SinceLevelUp { get; set; } = 99;     // rated days since that move up
    public string LastHeavy { get; set; } = "";     // last day a Heavy rung (Nordic curls) was planned

    public LadderState Clone() => (LadderState)MemberwiseClone();
}

/// <summary>One exercise placed in a break.</summary>
public sealed record Planned(Exercise Ex, Ladder? Ladder = null, int Level = -1, int LevelCount = 0, bool Rate = false,
                             int Prep = 15, int? Seconds = null, string Target = "")
{
    /// <summary>How long this set runs (warm-up sets are shorter than the exercise's normal set). Two-sided moves keep
    /// their own length (the animation is timed to it), except holds: those run exactly as long as the hold asks.</summary>
    public int Duration => Ex.TwoSided && !Ex.Hold ? Ex.Seconds : Seconds ?? Ex.Seconds;

    /// <summary>What to aim for, shown on the break window: the ladder target, "hold 45 s" for a hold, or the move's
    /// own rep count ("8 slow reps"). Empty for stretches and cardio, where the timer is the whole job.</summary>
    public string Aim => Target.Length > 0 || Ladder?.Slot == LadderSlot.Pelvic ? Target
        : Ex.Hold ? (Ex.TwoSided ? L.F("hold {0} s per side", Duration / 2) : L.F("hold {0} s", Duration))
        : Exercises.Aims.TryGetValue(Ex.Name, out var aim) ? L.T(aim) : "";
}

public static class Ladders
{
    public static readonly Ladder[] All =
    {
        new("row", "Rows", LadderSlot.Pull, new[]
        {
            "Door-frame rows", "Deep door-frame rows", "One-arm door-frame rows",
        }),
        new("pullup", "Pull-up", LadderSlot.Pull, new[]
        {
            "Scapular pulls", "Arch hangs", "Pull-up negatives", "Pull-ups",
        }),
        new("squat", "Squat", LadderSlot.Squat, new[]
        {
            "Assisted squat", "Squats", "Split squat", "Bulgarian split squat",
            "Beginner shrimp squat", "Intermediate shrimp squat", "Advanced shrimp squat",
        }) { DefaultLevel = 1 },
        new("hinge", "Hinge", LadderSlot.Hinge, new[]
        {
            "Romanian deadlift", "Single-leg Romanian deadlift",
            "Banded Nordic curl negatives", "Banded Nordic curls", "Nordic curl negatives", "Nordic curls",
        }),
        new("dip", "Dip", LadderSlot.Dip, new[]
        {
            "Chair dips", "Support hold", "Negative dips", "Dips",
        }),
        new("pushup", "Push-up", LadderSlot.Push, new[]
        {
            "Incline push-ups", "Knee push-ups", "Push-ups", "Decline push-ups",
        }) { DefaultLevel = 1 },
        new("situp", "Sit-up", LadderSlot.Flexion, new[]
        {
            "Crunches", "Sit-ups", "Overhead sit-ups", "V-ups",
        }) { DefaultLevel = 1 },
        new("legraise", "Leg raise", LadderSlot.LegRaise, new[]
        {
            "Bent-knee leg lifts", "Lying leg raises", "Flutter kicks", "Hanging knee raises", "Hanging leg raises",
        }),
        new("antiext", "Plank", LadderSlot.AntiExtension, new[]
        {
            "Plank", "Long-lever plank", "Kneeling ab wheel rollouts",
        }),
        new("antirot", "Side plank / Pallof", LadderSlot.AntiRotation, new[]
        {
            "Side plank (knees)", "Side plank", "Banded Pallof press",
        }),
        new("ext", "Back extension", LadderSlot.Extension, new[]
        {
            "Prone leg lifts", "Arch body hold", "Reverse hyperextension",
        }),
        // Pelvic floor: months-long programme (NHS / physio leaflets), so it moves slowly.
        new("pelvic", "Kegels", LadderSlot.Pelvic, new[]
        {
            "Kegels: 5 × 3 s", "Kegels: 10 × 3 s", "Kegels: 8 × 5 s", "Kegels: 10 × 5 s",
            "Kegels: 10 × 7 s", "Kegels: 10 × 10 s", "Standing kegels: 10 × 10 s",
        }) { Doses = 1, GoodDaysToAdvance = 3, CooldownDays = 7 },
    };

    public static Ladder Get(string id) => All.First(l => l.Id == id);

    public static Exercise? Find(string name) => Exercises.Catalog.FirstOrDefault(e => e.Name == name);

    internal static string Today => Haraka.Clock.Today;

    internal static int DaysSince(string day) => DaysBetween(day, Today);

    static int DaysBetween(string from, string to) =>
        DateTime.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var a) &&
        DateTime.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var b)
            ? (int)(b - a).TotalDays : int.MaxValue;

    /// <summary>The rungs you can actually do: (index in the full ladder, exercise).</summary>
    public static List<(int Index, Exercise Ex)> Available(Ladder l, Gear have)
    {
        var list = new List<(int, Exercise)>();
        for (int i = 0; i < l.StepNames.Length; i++)
            if (Find(l.StepNames[i]) is Exercise e && (e.Needs & ~have) == 0)
                list.Add((i, e));
        return list;
    }

    public static bool IsAvailable(Ladder l, Gear have) => Available(l, have).Count > 0;

    public static LadderState State(Ladder l, ITrainingSettings s)
    {
        if (!s.Training.Progress.TryGetValue(l.Id, out var st)) s.Training.Progress[l.Id] = st = new LadderState();
        return st;
    }

    /// <summary>Your rung, clamped onto one you can do (nearest easier one, else the nearest harder one).</summary>
    public static (int Index, Exercise Ex)? Current(Ladder l, ITrainingSettings s, bool full = false)
    {
        Settle(l, s, Today);
        return Clamp(l, full ? s.Training.Full : s.Training.Have, State(l, s));
    }

    static (int Index, Exercise Ex)? Clamp(Ladder l, Gear have, LadderState st)
    {
        var av = Available(l, have);
        if (av.Count == 0) return null;
        int level = st.Level >= 0 ? st.Level : l.DefaultLevel;
        var easier = av.Where(a => a.Index <= level).ToList();
        return easier.Count > 0 ? easier[^1] : av[0];
    }

    /// <summary>The rung just below yours (the Recommended Routine warms up with an easier variant).</summary>
    public static (int Index, Exercise Ex)? Easier(Ladder l, ITrainingSettings s)
    {
        var cur = Current(l, s);
        if (cur is null) return null;
        var av = Available(l, s.Training.Have);
        int pos = av.FindIndex(a => a.Index == cur.Value.Index);
        return pos > 0 ? av[pos - 1] : cur;
    }

    /// <summary>The highest rung below yours that isn't Heavy (used when a Heavy rung isn't allowed today).</summary>
    public static (int Index, Exercise Ex)? LightAlternative(Ladder l, ITrainingSettings s)
    {
        var cur = Current(l, s);
        if (cur is null) return null;
        var light = Available(l, s.Training.Have).Where(a => a.Index <= cur.Value.Index && !a.Ex.Heavy).ToList();
        return light.Count > 0 ? light[^1] : null;
    }

    // ---------- dose ----------

    /// <summary>What to aim for in this set, e.g. "6-7 slow reps per side" or "hold 30 s".</summary>
    public static string Target(Ladder l, Exercise e, int dose, bool ceiling)
    {
        if (l.Slot == LadderSlot.Pelvic) return "";
        bool perSide = e.TwoSided;
        if (e.Hold)
        {
            int sec = HoldSeconds(e, dose);
            return perSide ? L.F("hold {0} s per side", sec) : L.F("hold {0} s", sec);
        }
        if (ceiling && dose >= l.Doses - 1) return perSide ? L.T("8 reps per side, 3-second lowering") : L.T("8 reps, 3-second lowering");
        return (dose, perSide) switch
        {
            (0, false) => L.T("5 slow reps"), (0, true) => L.T("5 slow reps per side"),
            (1, false) => L.T("6-7 slow reps"), (1, true) => L.T("6-7 slow reps per side"),
            (_, false) => L.T("8 slow reps"), (_, true) => L.T("8 slow reps per side"),
        };
    }

    /// <summary>How long a hold lasts at this dose (per side for two-sided holds). The set's timer runs exactly this long.</summary>
    public static int HoldSeconds(Exercise e, int dose)
    {
        int[] holds = e.TwoSided ? new[] { 15, 20, 25 } : new[] { 20, 30, 40 };
        return holds[Math.Clamp(dose, 0, 2)];
    }

    /// <summary>True when there is no harder rung you can do (top of the ladder, or the next one needs equipment).</summary>
    public static bool AtCeiling(Ladder l, ITrainingSettings s, int index, bool full = false) =>
        !Available(l, full ? s.Training.Full : s.Training.Have).Any(a => a.Index > index);

    // ---------- ratings ----------

    /// <summary>
    /// Records today's rating. Ratings take effect the next time this exercise comes up on a later day, and only the
    /// most cautious rating of each day counts (research: one "session" per day; slow to go up, quick to come down).
    /// </summary>
    public static void Record(Ladder l, ITrainingSettings s, Feel feel)
    {
        string today = Today;
        var st = State(l, s);
        Settle(l, s, today);
        if (st.Day == today && !st.Settled) st.DayFeel = Math.Max(st.DayFeel, (int)feel);
        else { st.Day = today; st.DayFeel = (int)feel; st.Settled = false; }
    }

    /// <summary>Applies a finished day's rating (once). Called lazily whenever the ladder is used again.</summary>
    static void Settle(Ladder l, ITrainingSettings s, string today)
    {
        var st = State(l, s);
        if (st.Settled || st.Day.Length == 0 || st.Day == today || st.DayFeel < 0) return;
        Apply(l, s.Training.Full, st, (Feel)st.DayFeel, st.Day);
        st.Settled = true;
    }

    /// <summary>The rules (from the Recommended Routine's 3×5 → 3×8 climb plus autoregulation research):
    /// Really easy → next dose straight away. Okay → after 2 good days in a row, next dose (or, from the top dose,
    /// the next rung). Hard → first one: hold; two in a row, or any Hard in the first two days after moving up a
    /// rung → one dose back (or back to the previous rung's top dose). Moving up a rung waits a few days after the last.</summary>
    static void Apply(Ladder l, Gear have, LadderState st, Feel feel, string day)
    {
        var av = Available(l, have);
        if (av.Count == 0) return;
        var cur = Clamp(l, have, st)!.Value;
        int pos = av.FindIndex(a => a.Index == cur.Index);
        st.Level = cur.Index;

        if (feel == Feel.Hard)
        {
            st.Good = 0;
            st.Hard++;
            if (st.Hard >= 2 || st.SinceLevelUp < 2)
            {
                st.Hard = 0;
                if (st.Dose > 0) st.Dose--;
                else if (pos > 0) { st.Level = av[pos - 1].Index; st.Dose = l.Doses - 1; st.SinceLevelUp = 99; }
            }
        }
        else
        {
            st.Hard = 0;
            st.Good++;
            bool topDose = st.Dose >= l.Doses - 1;
            if (feel == Feel.ReallyEasy && !topDose) { st.Dose++; st.Good = 0; }
            else if (st.Good >= l.GoodDaysToAdvance)
            {
                if (!topDose) { st.Dose++; st.Good = 0; }
                else if (pos < av.Count - 1 && DaysBetween(st.LevelUpDay, day) >= l.CooldownDays)
                {
                    st.Level = av[pos + 1].Index;
                    st.Dose = 0;
                    st.Good = 0;
                    st.LevelUpDay = day;
                    st.SinceLevelUp = -1;   // becomes 0 below: the first rated day on the new rung is day 1
                }
                // else: ceiling (top of what you can do) or waiting out the cooldown; Good keeps counting
            }
        }
        st.SinceLevelUp = Math.Min(99, st.SinceLevelUp + 1);
    }

    /// <summary>What a rating would do, in words, without saving anything (shown on the finish screen).</summary>
    public static string Preview(Ladder l, ITrainingSettings s, Feel feel)
    {
        var st = State(l, s).Clone();
        string today = Today;
        // Simulate: record today's rating, then settle it as if tomorrow had come.
        if (st.Day == today && !st.Settled) st.DayFeel = Math.Max(st.DayFeel, (int)feel);
        else { st.Day = today; st.DayFeel = (int)feel; st.Settled = false; }
        var before = Clamp(l, s.Training.Full, st);
        if (before is null) return "";
        int beforeDose = st.Dose;
        var after = st.Clone();
        Apply(l, s.Training.Full, after, (Feel)after.DayFeel, today);
        var now = Clamp(l, s.Training.Full, after)!.Value;
        bool ceiling = AtCeiling(l, s, now.Index, full: true);

        if (now.Index > before.Value.Index) return L.F("Next time: {0} ↑", L.T(now.Ex.Name));
        if (now.Index < before.Value.Index) return L.F("Next time: easier, {0} ↓", L.T(now.Ex.Name));
        string target = Target(l, now.Ex, after.Dose, ceiling);
        if (after.Dose > beforeDose) return L.F("Next time: {0} ↑", target);
        if (after.Dose < beforeDose) return L.F("Next time: {0} ↓ (easing off)", target);
        if ((Feel)after.DayFeel == Feel.Hard)
            return after.Hard >= 1 ? L.T("Noted. Same next time; another hard day and it eases off.") : L.T("Same next time.");

        // Good day, no change yet.
        bool topDose = after.Dose >= l.Doses - 1;
        if (topDose && ceiling) return MaxedOutHint(l, s.Training.Full);
        int left = Math.Max(1, l.GoodDaysToAdvance - after.Good);
        if (topDose && after.Good >= l.GoodDaysToAdvance)
            return L.T("Ready for the next step: it unlocks in a day or two.");
        return left == 1 ? L.T("Same next time · 1 more good day to step up") : L.F("Same next time · {0} more good days to step up", left);
    }

    /// <summary>"You've topped out" message, naming the equipment that unlocks the next rung (if any).</summary>
    static string MaxedOutHint(Ladder l, Gear have)
    {
        foreach (var name in l.StepNames)
            if (Find(name) is Exercise e && (e.Needs & ~have) != 0)
                return L.F("Top of what you can do here: {0} would unlock {1}.", GearInfo.Describe(e.Needs & ~have), L.T(e.Name));
        return L.T("Top of this progression: keep the reps slow and controlled.");
    }

    /// <summary>Sets a ladder by hand (tray menu → My levels).</summary>
    public static void SetLevel(Ladder l, ITrainingSettings s, int index)
    {
        var st = State(l, s);
        st.Level = index;
        st.Dose = 0;
        st.Good = st.Hard = 0;
        st.Settled = true;
        st.SinceLevelUp = 99;
    }
}

public static class Planner
{
    const int WarmupPrep = 8;
    const int WarmupSeconds = 30;

    static string Today => Ladders.Today;

    static Planned Warm(Exercise e) => new(e, Prep: WarmupPrep, Seconds: WarmupSeconds);

    /// <summary>A set from a ladder at your level. heavyOk: Nordic curls etc. allowed (end-of-day workout, every 3rd day).</summary>
    static Planned? FromLadder(string id, ITrainingSettings s, bool rate = true, bool easier = false, bool heavyOk = false)
    {
        var l = Ladders.Get(id);
        var step = easier ? Ladders.Easier(l, s) : Ladders.Current(l, s);
        if (step is null) return null;
        var st = Ladders.State(l, s);

        if (step.Value.Ex.Heavy)
        {
            bool allowed = heavyOk && st.LastHeavy != Today &&
                           Ladders.DaysSince(st.LastHeavy) >= 3;   // empty = never = a huge number
            if (allowed) st.LastHeavy = Today;
            else
            {
                step = Ladders.LightAlternative(l, s);
                if (step is null) return null;
                rate = false;   // not your working rung today, so don't let it move your level
            }
        }

        // Office mode can put you on an easier rung than your level (nothing on the floor): fine for today, but it must
        // not move your level, and it starts from the first dose.
        var real = Ladders.Current(l, s, full: true);
        if (real is null || real.Value.Index != step.Value.Index) rate = false;
        int dose = easier || real is null || step.Value.Index != real.Value.Index ? 0 : st.Dose;
        bool ceiling = Ladders.AtCeiling(l, s, step.Value.Index);
        var ex = step.Value.Ex;
        string target = easier && !ex.Hold ? L.T("about 10 easy reps") : Ladders.Target(l, ex, dose, ceiling);
        // A hold's timer is the hold itself: "hold 20 s" runs 20 s (two-sided: that long on each side).
        int? seconds = ex.Hold ? Ladders.HoldSeconds(ex, dose) * (ex.TwoSided ? 2 : 1) : easier ? WarmupSeconds : null;
        return new Planned(ex, l, step.Value.Index, l.StepNames.Length, rate, easier ? WarmupPrep : 15, seconds, target);
    }

    static Exercise Pick(IReadOnlyList<Exercise> list, int i) => list[((i % list.Count) + list.Count) % list.Count];

    static List<Exercise> OfCategory(Category c, Gear have, params string[] except) =>
        Exercises.Catalog.Where(e => e.Category == c && (e.Needs & ~have) == 0 && !except.Contains(e.Name)).ToList();

    /// <summary>
    /// Builds one break. The day is shaped around when your body is strongest:
    ///   WakeUp   (first break of the morning, ~4 min): a cardio circuit (march, jacks, high knees, sky reaches) + a
    ///            calf or hamstring stretch.
    ///   Day      (most of the day, ~3 min): a 45 s exercise snack (every 3rd: mobility) + a lower-back (or calf) and a hamstring
    ///            stretch; every 4th break is a kegel set + one stretch instead.
    ///   Strength (last ~90 min of work, ~4 min): one strength set + one core set + the two stretches.
    ///   Finisher (once, ~30 min before you leave, ~12 min): the Recommended Routine's warm-up, two rounds of a
    ///            pull + squat pair, a hinge (+ dip) set, two core sets, one cool-down stretch.
    ///   Game     (after each game, ~4 min): what a game in the chair needs undoing: shoulders or neck, wrists,
    ///            one easy-going set (squats or push-ups), a lower-back and a hamstring stretch.
    /// </summary>
    public static List<Planned> Plan(int round, BreakKind kind, ITrainingSettings s)
    {
        var have = s.Training.Have;
        // Only what you can do today: your equipment, and nothing on the floor in office mode.
        Exercise? Named(string name) => Ladders.Find(name) is Exercise e && (e.Needs & ~have) == 0 ? e : null;
        // A core slot whose progression has nothing for today (office mode) gets a standing core move instead.
        Planned? Core(Planned? p, string fallback = "Standing cross crunches") => p ?? (Named(fallback) is Exercise c ? new Planned(c) : null);
        var lowBack = OfCategory(Category.LowerBack, have);
        var hams = OfCategory(Category.Hamstring, have);
        var calves = OfCategory(Category.Calf, have);
        var plan = new List<Planned>();
        void Add(Planned? p) { if (p is not null) plan.Add(p); }
        // The third stretch takes turns: lower back one break, calves the next (hamstrings come every time).
        Planned BackOrCalf(int i) => new(i % 2 == 0 ? Pick(lowBack, i / 2) : Pick(calves, i / 2));

        switch (kind)
        {
            case BreakKind.WakeUp:
            {
                // First break of the morning: a short cardio circuit to get the heart rate up after sleep, then one
                // stretch for the legs. Short preps keep it moving.
                foreach (var name in new[] { "March in place", "Jumping jacks", "High knees", "Squat sky reaches", "High knees" })
                    if (Named(name) is Exercise e) Add(new Planned(e, Prep: WarmupPrep, Seconds: 30));
                Add(new Planned(round % 2 == 0 ? Pick(calves, round / 2) : Pick(hams, round / 2), Prep: WarmupPrep));
                break;
            }
            case BreakKind.Finisher:
            {
                // Warm-up, Recommended Routine style (no-equipment stand-ins where needed).
                Add(Warm(Named(have.HasFlag(Gear.Band) ? "Shoulder band warm-up" : "Arm circles") ?? Named("W-to-Y raises")!));
                Add(Warm(Named("Squat sky reaches")!));
                if (Named("GMB wrist prep") is Exercise wrists) Add(Warm(wrists));
                if ((Named("Dead bugs") ?? Named("Standing cross crunches")) is Exercise coreWarm) Add(Warm(coreWarm));
                if (have.HasFlag(Gear.PullUpBar) && Named("Arch hangs") is Exercise arch) Add(Warm(arch));
                if (have.HasFlag(Gear.DipBars) && Named("Support hold") is Exercise hold) Add(Warm(hold));
                Add(FromLadder("squat", s, rate: false, easier: true));
                Add(FromLadder("hinge", s, rate: false, easier: true));

                // Strength: pair 1 (pull + squat) twice, then hinge (+ dip, or rows if pull-ups took pair 1).
                bool bar = Ladders.IsAvailable(Ladders.Get("pullup"), have);
                var pull = FromLadder(bar ? "pullup" : "row", s);
                var squat = FromLadder("squat", s);
                for (int i = 0; i < 2; i++) { Add(pull); Add(squat); }
                Add(FromLadder("hinge", s, heavyOk: true));
                if (Ladders.IsAvailable(Ladders.Get("dip"), have)) Add(FromLadder("dip", s));
                else if (bar) Add(FromLadder("row", s));
                Add(FromLadder("pushup", s));

                // Core: two of the Recommended Routine's core triplet plus sit-ups and leg raises, rotating.
                string[] core = { "antiext", "ext", "antirot", "situp", "legraise" };
                Add(Core(FromLadder(core[round % core.Length], s)));
                Add(Core(FromLadder(core[(round + 1) % core.Length], s), fallback: "Wall sit"));

                // Cool-down: one stretch, alternating lower back / hamstrings.
                Add(new Planned((round % 3) switch { 0 => Pick(lowBack, round / 3), 1 => Pick(hams, round / 3), _ => Pick(calves, round / 3) }));
                break;
            }
            case BreakKind.Game:
            {
                string[] opener = { "Shoulder rolls", "W-to-Y raises", "Neck side stretch", "Overhead reach" };
                Add(new Planned(Named(opener[round % opener.Length])!));
                if (Named("GMB wrist prep") is Exercise wrists) Add(new Planned(wrists));
                Add(FromLadder(round % 2 == 0 ? "squat" : "pushup", s));
                Add(new Planned(Pick(lowBack, round)));
                Add(new Planned(Pick(hams, round)));
                break;
            }
            case BreakKind.Strength:
            {
                var families = new[] { "row", "squat", "pushup", "hinge", "pullup", "dip" }
                    .Where(id => Ladders.IsAvailable(Ladders.Get(id), have)).ToArray();
                if (families.Length > 0) Add(FromLadder(families[(round / 2) % families.Length], s));

                // Core: the triplet ladders plus sit-ups, leg raises and dead bugs for variety.
                var coreOptions = new List<Func<Planned?>>
                {
                    () => FromLadder("antiext", s), () => FromLadder("situp", s), () => FromLadder("ext", s),
                    () => FromLadder("legraise", s), () => FromLadder("antirot", s), () => Named("Dead bugs") is Exercise bugs ? new Planned(bugs) : null,
                };
                Add(Core(coreOptions[round % coreOptions.Count]()));
                Add(BackOrCalf(round));
                Add(new Planned(Pick(hams, round)));
                break;
            }
            default:
            {
                if (round % 4 == 0 && FromLadder("pelvic", s) is Planned kegels)
                {
                    // Kegel sets are long at the higher levels, so they get one stretch instead of two.
                    Add(kegels);
                    Add(new Planned(round % 8 == 0 ? Pick(lowBack, round / 4) : Pick(hams, round / 4)));
                    break;
                }
                if (round % 5 == 2 && Named("Wall sit") is Exercise wallSit) Add(new Planned(wallSit));   // every 5th: a wall sit
                else if (round % 3 == 0) Add(new Planned(Pick(OfCategory(Category.Mobility, have), round / 3)));
                else Add(new Planned(Pick(OfCategory(Category.Warmup, have), round)));
                Add(BackOrCalf(round));
                Add(new Planned(Pick(hams, round)));
                break;
            }
        }
        return plan;
    }
}
