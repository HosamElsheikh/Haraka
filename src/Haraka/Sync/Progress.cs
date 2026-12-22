using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Haraka;

/// <summary>
/// Your progress as two flat lists: counts that add up across PCs (water, breaks, study minutes, food) and values where
/// the latest change wins (levels, Quran page, "rest today", tasks). Keys: "2026-12-22|Breaks", "Ladder|push".
/// </summary>
public sealed class Snapshot
{
    public Dictionary<string, long> Counts { get; set; } = new();
    public Dictionary<string, string?> Values { get; set; } = new();   // null = removed (a deleted task)
}

/// <summary>Reads your progress out of the settings and history, and puts merged progress back.</summary>
internal static class Progress
{
    /// <summary>History older than this isn't kept (as in <see cref="History"/>).</summary>
    public const int KeepDays = 400;

    sealed record Count(string Name, Func<DayRecord, long> Get, Action<DayRecord, long> Set, bool Flag = false);

    static readonly Count[] DayCounts =
    {
        new("Breaks", d => d.Breaks, (d, v) => d.Breaks = (int)v),
        new("Skipped", d => d.Skipped, (d, v) => d.Skipped = (int)v),
        new("ExerciseSeconds", d => d.ExerciseSeconds, (d, v) => d.ExerciseSeconds = (int)v),
        new("StandUps", d => d.StandUps, (d, v) => d.StandUps = (int)v),
        new("WaterMl", d => d.WaterMl, (d, v) => d.WaterMl = (int)v),
        new("Walks", d => d.Walks, (d, v) => d.Walks = (int)v),
        new("EyeRests", d => d.EyeRests, (d, v) => d.EyeRests = (int)v),
        new("QuranPages", d => d.QuranPages, (d, v) => d.QuranPages = (int)v),
        new("StudyMinutes", d => d.StudyMinutes, (d, v) => d.StudyMinutes = (int)v),
        new("Workout", d => d.Workout ? 1 : 0, (d, v) => d.Workout = v > 0, Flag: true),
        new("Lunch", d => d.Lunch ? 1 : 0, (d, v) => d.Lunch = v > 0, Flag: true),
        new("Duha", d => d.Duha ? 1 : 0, (d, v) => d.Duha = v > 0, Flag: true),
        new("Witr", d => d.Witr ? 1 : 0, (d, v) => d.Witr = v > 0, Flag: true),
    };
    static readonly Dictionary<string, Count> CountByName = DayCounts.ToDictionary(c => c.Name);

    static readonly (string Name, Func<DayRecord, string> Get, Action<DayRecord, string> Set)[] DayValues =
    {
        ("Gym", d => d.Gym, (d, v) => d.Gym = v),
        ("Football", d => d.Football, (d, v) => d.Football = v),
        ("WeightKg", d => d.WeightKg > 0 ? d.WeightKg.ToString(CultureInfo.InvariantCulture) : "",
            (d, v) => d.WeightKg = double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var kg) ? kg : 0),
    };

    /// <summary>What was done today, wherever it was done. Not here: what belongs to one PC (its sit timer, its athan, its desk check).</summary>
    static readonly PropertyInfo[] StateProps = new[]
    {
        nameof(AppState.FinisherDate), nameof(AppState.NextExerciseIndex), nameof(AppState.AzkarMorningDate), nameof(AppState.AzkarEveningDate),
        nameof(AppState.DayClosedDate), nameof(AppState.RestDate), nameof(AppState.FastingDate), nameof(AppState.DuhaDate), nameof(AppState.WindDownDate),
    }.Select(n => typeof(AppState).GetProperty(n)!).ToArray();

    /// <summary>The planner's profile and week. Not here: whether this PC shows the planner; tasks are merged one by one.</summary>
    static readonly PropertyInfo[] EveningProps = typeof(EveningSettings).GetProperties()
        .Where(p => p.Name is not (nameof(EveningSettings.Enabled) or nameof(EveningSettings.Tasks))).ToArray();

    static readonly AppState DefaultState = new();
    static readonly EveningSettings DefaultEvening = new();

    public static string Cutoff => Clock.Now.AddDays(-KeepDays).ToString("yyyy-MM-dd");

    static bool IsDay(string key) => key.Length > 10 && key[10] == '|' && char.IsAsciiDigit(key[0]);
    public static bool TooOld(string key) => IsDay(key) && string.CompareOrdinal(key[..10], Cutoff) < 0;
    public static bool IsFlag(string key) => IsDay(key) && CountByName.TryGetValue(key[11..], out var c) && c.Flag;
    /// <summary>Only food can go down (an entry you took off again); any other drop is an old file, not something you did.</summary>
    public static bool MayDrop(string key) => IsDay(key) && key.AsSpan(11).StartsWith("Food|");
    /// <summary>The levels a day started with: bookkeeping, not something you change, so the furthest one counts.</summary>
    public static bool IsStartLevel(string key) => IsDay(key) && key.AsSpan(11).StartsWith("Level|");

    // ---------- reading ----------

    /// <summary>
    /// Your progress now. Only what differs from a fresh install, plus what is in `known` (so going back to a default,
    /// or removing a task, is seen as a change).
    /// </summary>
    public static Snapshot Take(Settings s, Snapshot known)
    {
        var snap = new Snapshot();
        void Value(string key, string value, string fallback)
        {
            if (value != fallback || known.Values.ContainsKey(key)) snap.Values[key] = value;
        }

        // Today's water is counted in the state; the history copy follows it.
        if (s.State.WaterMl > 0 && s.State.WaterDate.Length == 10) History.Record(s.State.WaterDate).WaterMl = s.State.WaterMl;

        var knownDays = known.Counts.Keys.Concat(known.Values.Keys).Where(IsDay).ToLookup(k => k[..10]);
        string cutoff = Cutoff;
        foreach (var d in History.All)
        {
            if (string.CompareOrdinal(d.Date, cutoff) < 0) continue;
            foreach (var c in DayCounts) if (c.Get(d) is var v and not 0) snap.Counts[$"{d.Date}|{c.Name}"] = v;
            foreach (var f in d.Food)
            {
                string key = $"{d.Date}|Food|{JsonSerializer.Serialize(f)}";
                snap.Counts[key] = snap.Counts.GetValueOrDefault(key) + 1;
            }
            foreach (var (name, get, _) in DayValues) Value($"{d.Date}|{name}", get(d), "");
            foreach (var (id, level) in d.LevelsAtStart) if (level >= 0) snap.Values[$"{d.Date}|Level|{id}"] = level.ToString(CultureInfo.InvariantCulture);
            foreach (var key in knownDays[d.Date])
                if (known.Counts.ContainsKey(key)) snap.Counts.TryAdd(key, 0);
        }

        foreach (var p in StateProps) Value("State|" + p.Name, Json(p, s.State), Json(p, DefaultState));
        foreach (var p in EveningProps) Value("Evening|" + p.Name, Json(p, s.Evening), Json(p, DefaultEvening));
        Value("Quran", $"{s.State.Khatmas}|{s.State.QuranPage}|{s.State.QuranDate}", "0|1|");
        foreach (var (id, st) in s.Training.Progress) if (st.Level >= 0) snap.Values["Ladder|" + id] = JsonSerializer.Serialize(st);

        NameTasks(s.Evening.Tasks);
        foreach (var t in s.Evening.Tasks) snap.Values["Task|" + t.Id] = JsonSerializer.Serialize(t);
        foreach (var key in known.Values.Keys) if (key.StartsWith("Task|")) snap.Values.TryAdd(key, null);
        return snap;
    }

    static string Json(PropertyInfo p, object from) => JsonSerializer.Serialize(p.GetValue(from), p.PropertyType);

    /// <summary>Tasks get an id from what they say, so the same task added on both PCs is one task.</summary>
    static void NameTasks(List<TaskItem> tasks)
    {
        var used = tasks.Select(t => t.Id).Where(id => id.Length > 0).ToHashSet();
        foreach (var t in tasks.Where(t => t.Id.Length == 0))
            for (int i = 0; t.Id.Length == 0; i++)
            {
                string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{t.List}|{t.Added}|{t.Text}|{i}")))[..16];
                if (used.Add(id)) t.Id = id;
            }
    }

    // ---------- writing ----------

    /// <summary>Puts merged progress into the settings and history. Things already as they should be are left alone.</summary>
    /// <returns>Whether anything changed.</returns>
    public static bool Apply(Settings s, Snapshot now, Snapshot merged)
    {
        bool changed = false;
        foreach (var key in now.Counts.Keys.Union(merged.Counts.Keys).ToList())
        {
            long value = merged.Counts.GetValueOrDefault(key);
            if (!IsDay(key) || TooOld(key) || now.Counts.GetValueOrDefault(key) == value) continue;
            string date = key[..10], name = key[11..];
            if (name.StartsWith("Food|")) SetFood(History.Record(date), name[5..], value);
            else if (CountByName.TryGetValue(name, out var c))
            {
                c.Set(History.Record(date), value);
                if (name == "WaterMl" && date == s.State.WaterDate) s.State.WaterMl = (int)value;
                if (name == "Breaks" && date == Clock.Today) { s.State.StatsDate = date; s.State.BreaksToday = (int)value; }
            }
            else continue;
            changed = true;
        }
        foreach (var (key, value) in merged.Values)
        {
            if (TooOld(key) || now.Values.GetValueOrDefault(key) == value) continue;
            try { changed |= SetValue(s, key, value); }
            catch (Exception e) when (e is JsonException or FormatException) { /* from a version that writes it differently: keep ours */ }
        }
        return changed;
    }

    static void SetFood(DayRecord d, string json, long count)
    {
        if (JsonSerializer.Deserialize<FoodEntry>(json) is not FoodEntry food) return;
        var same = d.Food.Where(f => JsonSerializer.Serialize(f) == json).ToList();
        foreach (var extra in same.Skip((int)count)) d.Food.RemoveAt(d.Food.FindIndex(f => ReferenceEquals(f, extra)));
        for (int i = same.Count; i < count; i++)
        {
            int at = d.Food.FindIndex(f => string.CompareOrdinal(f.At, food.At) > 0);   // in the order eaten
            d.Food.Insert(at < 0 ? d.Food.Count : at, i == same.Count ? food : JsonSerializer.Deserialize<FoodEntry>(json)!);
        }
    }

    static bool SetValue(Settings s, string key, string? value)
    {
        if (IsDay(key))
        {
            string name = key[11..];
            if (value is null) return false;
            if (name.StartsWith("Level|")) { History.Record(key[..10]).LevelsAtStart[name[6..]] = int.Parse(value, CultureInfo.InvariantCulture); return true; }
            foreach (var (n, _, set) in DayValues) if (n == name) { set(History.Record(key[..10]), value); return true; }
            return false;
        }
        if (key == "Quran")
        {
            var parts = value?.Split('|');
            if (parts is not { Length: 3 }) return false;
            s.State.Khatmas = int.Parse(parts[0], CultureInfo.InvariantCulture);
            s.State.QuranPage = int.Parse(parts[1], CultureInfo.InvariantCulture);
            s.State.QuranDate = parts[2];
            return true;
        }
        int bar = key.IndexOf('|');
        if (bar < 0) return false;
        string kind = key[..bar], id = key[(bar + 1)..];
        switch (kind)
        {
            case "State": return Set(StateProps, s.State, id, value);
            case "Evening": return Set(EveningProps, s.Evening, id, value);
            case "Ladder":
                if (value is null || JsonSerializer.Deserialize<LadderState>(value) is not LadderState st) return false;
                s.Training.Progress[id] = st;
                return true;
            case "Task":
                var mine = s.Evening.Tasks.Find(t => t.Id == id);
                if (value is null) return mine is not null && s.Evening.Tasks.Remove(mine);
                if (JsonSerializer.Deserialize<TaskItem>(value) is not TaskItem task) return false;
                if (mine is null) { task.Id = id; s.Evening.Tasks.Add(task); }
                else (mine.Text, mine.List, mine.Added, mine.Done) = (task.Text, task.List, task.Added, task.Done);   // the planner may hold on to it
                return true;
            default: return false;   // from a newer version
        }
    }

    static bool Set(PropertyInfo[] props, object target, string name, string? value)
    {
        var p = props.FirstOrDefault(x => x.Name == name);
        if (p is null || value is null) return false;
        p.SetValue(target, JsonSerializer.Deserialize(value, p.PropertyType));
        return true;
    }

    // ---------- which value wins when neither is newer ----------

    /// <summary>Progress made before the PCs were connected has no time: the one further along counts.</summary>
    public static int Compare(string key, string? a, string? b)
    {
        if (a is null || b is null) return (a is null ? 0 : 1) - (b is null ? 0 : 1);
        int c = Rank(key, a).CompareTo(Rank(key, b));
        return c != 0 ? c : string.CompareOrdinal(a, b);
    }

    static double Rank(string key, string v)
    {
        try
        {
            if (key.StartsWith("Ladder|")) return JsonSerializer.Deserialize<LadderState>(v) is LadderState st ? st.Level * 100 + st.Dose : -1;
            if (key == "Quran") { var p = v.Split('|'); return double.Parse(p[0], CultureInfo.InvariantCulture) * 1000 + double.Parse(p[1], CultureInfo.InvariantCulture); }
        }
        catch (Exception e) when (e is JsonException or FormatException) { return -1; }
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;
    }
}
