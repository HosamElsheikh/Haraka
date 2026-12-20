namespace Haraka;

/// <summary>What a stretch of the evening is for.</summary>
public enum BlockKind { Unwind, Prayer, Gym, Football, Errands, Dinner, Study, Family, Games, Free, WindDown }

/// <summary>One stretch of the evening: what, from when to when, and a line of advice.</summary>
public sealed record Block(BlockKind Kind, DateTime From, DateTime To, string Title, string Detail)
{
    public TimeSpan Length => To - From;
    /// <summary>"football" + start time: names a block for the cards that announce it (once each).</summary>
    public string Key => $"{Kind}@{From:HHmm}";
}

/// <summary>A day's plan, and what was wanted but didn't fit.</summary>
public sealed record DayPlan(DateTime Day, bool DayOff, List<Block> Blocks, List<BlockKind> DidNotFit)
{
    public Block? At(DateTime t) => Blocks.FirstOrDefault(b => b.Kind != BlockKind.Prayer && b.From <= t && t < b.To);
    public bool Has(BlockKind k) => Blocks.Any(b => b.Kind == k);
    public int Minutes(BlockKind k) => (int)Blocks.Where(b => b.Kind == k).Sum(b => b.Length.TotalMinutes);
}

/// <summary>Everything the plan depends on, so a test can build any day.</summary>
public sealed record PlanInput(DateTime Day, bool Workday, bool WorkdayTomorrow, int WorkEndMinutes, int BedtimeMinutes,
    PrayerDay? Prayers, EveningSettings E, int ShopItems);

/// <summary>
/// Builds the evening, the same way every day so it becomes a habit:
/// <list type="number">
/// <item>Fixed first: prayers (Jumu'ah on Friday), football, dinner, and winding down before bed.</item>
/// <item>Then, into the free time, earliest first: a short unwind after work, the gym, study (at least an hour, every day, in sessions of
/// up to 50 minutes), the shop and time with your family.</item>
/// <item>Games last, latest in the evening: only after the rest has its place, and only on a day off or the night
/// before one (unless you allow work nights too).</item>
/// <item>What's left is free time; what didn't fit is listed, never squeezed.</item>
/// </list>
/// </summary>
public static class EveningPlan
{
    /// <summary>Study every day, at least this long, whatever the settings say.</summary>
    public const int MinStudy = 60;

    const int Session = 50, MinSession = 25, Commute = 30, UnwindMinutes = 20, PrayerMinutes = 15;

    public static DayPlan Build(PlanInput p)
    {
        var e = p.E;
        var day = p.Day.Date;
        bool dayOff = !p.Workday;
        int bed = p.BedtimeMinutes >= 0 ? p.BedtimeMinutes : 23 * 60;
        if (bed < 20 * 60) bed += 24 * 60;   // 00:00–01:00 means after midnight
        var start = day.AddMinutes(dayOff ? 11 * 60 : p.WorkEndMinutes);
        var windDown = day.AddMinutes(bed - 30);
        var end = windDown;
        var blocks = new List<Block>();
        var missed = new List<BlockKind>();
        if (end <= start) return new DayPlan(day, dayOff, blocks, missed);

        // ---- fixed: prayers, football, dinner, wind-down ----
        if (p.Prayers is PrayerDay pd)
            foreach (var pr in new[] { Prayer.Dhuhr, Prayer.Asr, Prayer.Maghrib, Prayer.Isha })
            {
                var at = pd[pr];
                bool jumuah = pr == Prayer.Dhuhr && day.DayOfWeek == DayOfWeek.Friday;
                var from = jumuah ? at.AddMinutes(-30) : at;
                var to = jumuah ? at.AddMinutes(45) : at.AddMinutes(PrayerMinutes);
                if (to <= start || from >= end) continue;
                blocks.Add(new Block(BlockKind.Prayer, from, to, jumuah ? L.T("Jumu'ah") : L.T(pr.ToString()),
                    jumuah ? L.T("Ghusl, go early, read Surat al-Kahf.") : ""));
            }

        Block? football = null;
        if (On(e.FootballDays, day))
        {
            var from = day.AddMinutes(e.FootballMinutes);
            football = new Block(BlockKind.Football, from, from.AddMinutes(e.FootballLength), L.T("Football"),
                L.T("Light meal 1.5–2 h before, 500 ml of water, bring a bottle. After: protein and carbs within an hour."));
            if (football.From >= start && football.To <= day.AddMinutes(bed)) blocks.Add(football);
            else football = null;
        }

        // Dinner at its time; on a football night, a light dinner 90 minutes before kick-off instead.
        var dinnerAt = day.AddMinutes(e.DinnerMinutes);
        if (football is not null && dinnerAt < football.To && dinnerAt.AddMinutes(30) > football.From.AddMinutes(-60))
            dinnerAt = football.From.AddMinutes(-90);
        // Never over a prayer: before it on a football night (still well before kick-off), else right after it.
        if (blocks.FirstOrDefault(x => x.Kind == BlockKind.Prayer && x.From < dinnerAt.AddMinutes(30) && dinnerAt < x.To) is Block clash)
            dinnerAt = football is not null ? clash.From.AddMinutes(-30) : clash.To;
        if (dinnerAt >= start && dinnerAt.AddMinutes(30) <= end)
            blocks.Add(new Block(BlockKind.Dinner, dinnerAt, dinnerAt.AddMinutes(30), football is null ? L.T("Dinner") : L.T("Light dinner"),
                football is null ? L.T("Protein first, half the plate vegetables, then rice or bread.")
                                 : L.T("Before football: chicken or eggs with rice or bread, not too much.")));

        blocks.Add(new Block(BlockKind.WindDown, windDown, day.AddMinutes(bed), L.T("Wind down"),
            L.T("Screens off, witr, the sleep azkar. Tomorrow's plan is ready.")));

        // ---- flexible, earliest first ----
        bool TryPlace(BlockKind kind, int minutes, string title, string detail, bool latest = false, bool overPrayers = false)
        {
            var gap = Gaps(overPrayers ? blocks.Where(b => b.Kind != BlockKind.Prayer).ToList() : blocks, start, end)
                .Where(g => (g.To - g.From).TotalMinutes >= minutes);
            var pick = latest ? gap.LastOrDefault() : gap.FirstOrDefault();
            if (pick == default) return false;
            var from = latest ? pick.To.AddMinutes(-minutes) : pick.From;
            blocks.Add(new Block(kind, from, from.AddMinutes(minutes), title, detail));
            return true;
        }

        // Up to `want` minutes, at least `min`, in the earliest (or latest) gap that has room: the minutes placed, or 0.
        int PlaceUpTo(BlockKind kind, int want, int min, string title, Func<int, string> detail, bool latest = false)
        {
            var gaps = Gaps(blocks, start, end).Where(g => (g.To - g.From).TotalMinutes >= min);
            var pick = latest ? gaps.LastOrDefault() : gaps.FirstOrDefault();
            if (pick == default) return 0;
            int minutes = Math.Min(want, (int)(pick.To - pick.From).TotalMinutes) / 5 * 5;   // whole 5 minutes
            if (minutes < min) return 0;
            var from = latest ? pick.To.AddMinutes(-minutes) : pick.From;
            blocks.Add(new Block(kind, from, from.AddMinutes(minutes), title, detail(minutes)));
            return minutes;
        }

        if (!dayOff)
            TryPlace(BlockKind.Unwind, UnwindMinutes, L.T("Unwind"), L.T("Change, a glass of water, a small snack. Work stays at work."));

        // The gym may run over a prayer (pray there or on the way): in winter Maghrib and Isha leave no 90-minute gap.
        if (On(e.GymDays, day) && e.GymLength > 0 && football is null)
        {
            if (TryPlace(BlockKind.Gym, e.GymLength + Commute, L.T("Gym"), GymSession(e, day), overPrayers: true))
            {
                var gym = blocks[^1];
                var during = blocks.Where(b => b.Kind == BlockKind.Prayer && b.From < gym.To && gym.From < b.To).Select(b => b.Title).ToList();
                if (during.Count > 0)
                    blocks[^1] = gym with { Detail = L.F("Pray {0} at the gym or on the way.", string.Join(" / ", during)) + " " + gym.Detail };
            }
            else missed.Add(BlockKind.Gym);
        }

        // Study: every day, at least an hour (consistency beats long sessions), football night and the gym day too. It comes
        // before the shop, family time and games, in sessions of up to 50 minutes, into whatever gaps there are.
        int study = Math.Max(MinStudy, dayOff ? e.StudyDayOff : e.StudyWorkday);
        string topic = e.StudyTopic.Length > 0 ? e.StudyTopic : L.T("your certification");
        int left = study;
        while (left >= 15)
        {
            int chunk = Math.Min(Session, left);
            if (left - chunk is > 0 and < MinSession) chunk = left;   // no 10-minute leftovers
            // A full session where there's room; the last few minutes of the target may go in a shorter one later on.
            int placed = PlaceUpTo(BlockKind.Study, chunk, Math.Min(MinSession, left), L.T("Study"), _ => L.F("{0}: phone in another room, one topic, notes as you go.", topic));
            if (placed == 0) break;
            left -= placed;
        }
        if (left >= MinSession) missed.Add(BlockKind.Study);

        bool shopDay = e.ShopDay == (int)day.DayOfWeek || p.ShopItems >= 8;
        if (shopDay && !TryPlace(BlockKind.Errands, 45, L.T("Groceries"),
                p.ShopItems > 0 ? L.F("{0} things on the shopping list.", p.ShopItems) : L.T("The weekly shop: check the kitchen with your wife first.")))
            missed.Add(BlockKind.Errands);

        // Family time: the full time where there's room, else at least half an hour (a busy football night).
        if (e.FamilyMinutes > 0 && PlaceUpTo(BlockKind.Family, e.FamilyMinutes, Math.Min(30, e.FamilyMinutes), L.T("Family time"), _ => L.T("Together, phones away.")) == 0)
            missed.Add(BlockKind.Family);

        int games = dayOff || !p.WorkdayTomorrow ? e.GamesDayOff : e.GamesWorkday;
        if (games > 0)
        {
            // Last in the evening, as long as there is room for at least one game.
            if (PlaceUpTo(BlockKind.Games, games, 40, L.T("League"),
                    m => L.F("Up to {0} games. Stop when the time is up: one more never ends well.", Math.Max(1, m / 40)), latest: true) == 0)
                missed.Add(BlockKind.Games);
        }

        foreach (var (from, to) in Gaps(blocks, start, end))
            if ((to - from).TotalMinutes >= 20)
                blocks.Add(new Block(BlockKind.Free, from, to, L.T("Free time"), L.T("Rest, a walk, a call with family, or nothing at all.")));

        blocks.Sort((a, b) => a.From != b.From ? a.From.CompareTo(b.From) : a.Kind.CompareTo(b.Kind));
        return new DayPlan(day, dayOff, blocks, missed);
    }

    static bool On(int mask, DateTime day) => (mask & (1 << (int)day.DayOfWeek)) != 0;

    /// <summary>The free stretches between `start` and `end` (prayers count as taken).</summary>
    static List<(DateTime From, DateTime To)> Gaps(List<Block> blocks, DateTime start, DateTime end)
    {
        var taken = blocks.Where(b => b.To > start && b.From < end).OrderBy(b => b.From).ToList();
        var gaps = new List<(DateTime, DateTime)>();
        var at = start;
        foreach (var b in taken)
        {
            if (b.From > at) gaps.Add((at, b.From));
            if (b.To > at) at = b.To;
        }
        if (end > at) gaps.Add((at, end));
        return gaps;
    }

    // ---------- the gym: a beginner's full-body plan, A and B in turn ----------

    /// <summary>Session A or B: alternates through the week's gym days, and the week after starts with the other one.</summary>
    internal static bool SessionA(EveningSettings e, DateTime day)
    {
        var weekStart = day.Date.AddDays(-(int)day.DayOfWeek);
        int index = Enumerable.Range(0, (int)day.DayOfWeek).Count(i => On(e.GymDays, weekStart.AddDays(i)));
        int week = (int)(weekStart - new DateTime(2026, 1, 4)).TotalDays / 7;
        return (index + week) % 2 == 0;
    }

    public static string GymSession(EveningSettings e, DateTime day) => SessionA(e, day)
        ? L.T("Full body A: goblet squat 3×10, push-ups or chest press 3×8–12, lat pulldown 3×10, Romanian deadlift 3×10, plank 3×30 s, then 10 min incline walk.")
        : L.T("Full body B: leg press 3×12, dumbbell shoulder press 3×10, seated row 3×10, hip thrust 3×10, dead bug 3×8, then 10 min bike.");
}
