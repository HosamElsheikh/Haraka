using System.Text.Json;

namespace Haraka;

/// <summary>What happened on one day. Kept for about a year in %APPDATA%\Haraka\history.json.</summary>
public sealed class DayRecord
{
    public string Date { get; set; } = "";               // yyyy-MM-dd
    public int Breaks { get; set; }                      // exercise breaks completed
    public int Skipped { get; set; }                     // exercise breaks skipped
    public int ExerciseSeconds { get; set; }             // time actually spent on exercises (not the "get ready" pauses)
    public int StandUps { get; set; }                    // "stand up for a minute" cards answered Done, stood on calls
    public int WaterMl { get; set; }
    public bool Workout { get; set; }                    // end-of-day (or after-iftar) workout completed
    public bool Lunch { get; set; }                      // stepped away for lunch
    public int Walks { get; set; }                       // after-lunch / outdoor walks
    public int EyeRests { get; set; }
    public int QuranPages { get; set; }                  // pages of Quran read (the daily reading)
    public bool Duha { get; set; }                       // prayed Duha
    public bool Witr { get; set; }                       // wound down before bed (witr, sleep azkar)
    public Dictionary<string, int> LevelsAtStart { get; set; } = new();   // progression rung per ladder when the day started

    // ---- after work (the evening planner) ----
    public int StudyMinutes { get; set; }                // minutes studied (timed sessions)
    public string Gym { get; set; } = "";                // "done" / "skipped" / "" (not answered)
    public string Football { get; set; } = "";           // "done" / "skipped" / ""
    public List<FoodEntry> Food { get; set; } = new();   // what you ate (estimates)
    public double WeightKg { get; set; }                 // weighed in on this day (0 = not)
}

/// <summary>One thing eaten: a name, its calories and protein (estimates), and when.</summary>
public sealed class FoodEntry
{
    public string Name { get; set; } = "";
    public int Kcal { get; set; }
    public int Protein { get; set; }                     // grams
    public string At { get; set; } = "";                 // HH:mm
}

/// <summary>A summary of several days (the last 7, or the 7 before that).</summary>
public sealed record WeekSummary(int Days, int Breaks, int Skipped, int ActiveMinutes, int StandUps, int AvgWaterMl,
                                 int Workouts, int Walks, int LevelUps);

public static class History
{
    static readonly string FilePath = Path.Combine(Settings.Folder, "history.json");
    static List<DayRecord>? _days;
    static DateTime _savedAt = DateTime.MinValue;

    /// <summary>Tests point this at an in-memory list (and saving is skipped while Settings.DisableSaving is set).</summary>
    internal static void UseForTests(List<DayRecord> days) => _days = days;

    static List<DayRecord> Days
    {
        get
        {
            if (_days is not null) return _days;
            try
            {
                if (File.Exists(FilePath))
                    _days = JsonSerializer.Deserialize<List<DayRecord>>(File.ReadAllText(FilePath));
            }
            catch { /* unreadable: start fresh */ }
            return _days ??= new List<DayRecord>();
        }
    }

    /// <summary>Every day on record (the sync).</summary>
    internal static IReadOnlyList<DayRecord> All => Days;

    /// <summary>The record of a day, made if needed, without starting levels (the sync brings them).</summary>
    internal static DayRecord Record(string date)
    {
        var d = Days.FirstOrDefault(x => x.Date == date);
        if (d is null) Days.Add(d = new DayRecord { Date = date });
        return d;
    }

    /// <summary>Today's record (created on first use each day, with your progression levels at that moment).</summary>
    public static DayRecord Today(ITrainingSettings s)
    {
        _levelsFrom = s;
        return For(Clock.Today, s);
    }

    /// <summary>Today's record, for features that don't see your training levels (the levels come from <see cref="Init"/>).</summary>
    public static DayRecord Today() => For(Clock.Today, _levelsFrom);

    static ITrainingSettings? _levelsFrom;

    /// <summary>Where a new day's starting levels come from (the app's settings).</summary>
    public static void Init(ITrainingSettings s) => _levelsFrom = s;

    internal static DayRecord For(string date, ITrainingSettings? s)
    {
        var d = Days.FirstOrDefault(x => x.Date == date);
        if (d is not null) return d;
        d = new DayRecord { Date = date, LevelsAtStart = Levels(s) };
        Days.Add(d);
        Days.RemoveAll(x => string.CompareOrdinal(x.Date, Clock.Now.AddDays(-400).ToString("yyyy-MM-dd")) < 0);
        Save(force: true);
        return d;
    }

    static Dictionary<string, int> Levels(ITrainingSettings? s) =>
        s is null ? new() : Ladders.All.ToDictionary(l => l.Id, l => Ladders.Current(l, s)?.Index ?? -1);

    /// <summary>Saves now (force) or at most every few minutes (frequent small updates such as water).</summary>
    public static void Save(bool force = false)
    {
        if (Settings.DisableSaving || _days is null) return;
        if (!force && Clock.Now - _savedAt < TimeSpan.FromMinutes(5)) return;
        _savedAt = Clock.Now;
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            Files.Write(FilePath, JsonSerializer.Serialize(_days, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* history is best-effort */ }
    }

    /// <summary>One record per day from `from` to `to` (an empty record for a day with nothing).</summary>
    public static List<DayRecord> Range(DateTime from, DateTime to)
    {
        var list = new List<DayRecord>();
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
        {
            string key = d.ToString("yyyy-MM-dd");
            list.Add(Days.FirstOrDefault(x => x.Date == key) ?? new DayRecord { Date = key });
        }
        return list;
    }

    /// <summary>The 7 days ending `endDaysAgo` days ago (0 = the last 7 days including today).</summary>
    public static WeekSummary Week(ITrainingSettings s, int endDaysAgo = 0, DateTime? today = null)
    {
        var end = (today ?? Clock.Now).Date.AddDays(-endDaysAgo);
        var start = end.AddDays(-6);
        string from = start.ToString("yyyy-MM-dd"), to = end.ToString("yyyy-MM-dd");
        var days = Days.Where(d => string.CompareOrdinal(d.Date, from) >= 0 && string.CompareOrdinal(d.Date, to) <= 0)
                       .OrderBy(d => d.Date).ToList();
        if (days.Count == 0) return new WeekSummary(0, 0, 0, 0, 0, 0, 0, 0, 0);

        // Level-ups: rungs climbed from the first day of the window to the start of the day after it (or now).
        var after = Days.Where(d => string.CompareOrdinal(d.Date, to) > 0).OrderBy(d => d.Date).FirstOrDefault();
        var endLevels = after?.LevelsAtStart ?? Levels(s);
        int ups = 0;
        foreach (var (id, startLevel) in days[0].LevelsAtStart)
            if (endLevels.TryGetValue(id, out int endLevel) && startLevel >= 0 && endLevel > startLevel) ups += endLevel - startLevel;

        var water = days.Where(d => d.WaterMl > 0).Select(d => d.WaterMl).ToList();
        return new WeekSummary(days.Count, days.Sum(d => d.Breaks), days.Sum(d => d.Skipped),
            (int)Math.Round(days.Sum(d => d.ExerciseSeconds) / 60.0), days.Sum(d => d.StandUps),
            water.Count > 0 ? (int)water.Average() : 0, days.Count(d => d.Workout), days.Sum(d => d.Walks), ups);
    }

    public static string Describe(WeekSummary w) => w.Days == 0 ? L.T("no data yet") :
        L.F("{0} active min · {1} breaks", w.ActiveMinutes, w.Breaks) + (w.Skipped > 0 ? " " + L.F("({0} skipped)", w.Skipped) : "") +
        " · " + (w.Workouts == 1 ? L.T("1 workout") : L.F("{0} workouts", w.Workouts)) +
        " · " + (w.Walks == 1 ? L.T("1 walk") : L.F("{0} walks", w.Walks)) +
        (w.AvgWaterMl > 0 ? " · " + L.F("water {0} L/day", (w.AvgWaterMl / 1000.0).ToString("0.0")) : "") +
        (w.LevelUps > 0 ? " · " + (w.LevelUps == 1 ? L.T("1 level-up") : L.F("{0} level-ups", w.LevelUps)) : "");
}
