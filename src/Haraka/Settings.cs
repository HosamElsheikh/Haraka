using System.Text.Json;
using System.Text.Json.Nodes;

namespace Haraka;

// ---------------------------------------------------------------------------------------------------------------------
// Settings, one section per feature. Preferences (what you chose) are kept apart from State (what the app records), so
// an export carries only preferences, and a feature only needs to know its own section.
// Versions: 1-2 = one flat list (StandUp), 3 = sections. Older files are upgraded when loaded.
// ---------------------------------------------------------------------------------------------------------------------

/// <summary>The exercise breaks: how often, how long, snoozes.</summary>
public sealed class BreakSettings
{
    public bool Enabled { get; set; } = true;           // exercise breaks at all (off: Haraka is water / prayer / azkar only)
    public int SitMinutes { get; set; } = 30;          // time seated before a reminder
    public int BreakMinutes { get; set; } = 3;         // length of a regular (day / strength) break
    public int SnoozeMinutes { get; set; } = 5;
    public int MaxSnoozes { get; set; } = 2;           // in a row, then the snooze button is disabled
    public int AwayResetMinutes { get; set; } = 30;    // no keyboard/mouse (or PC asleep) this long = a break, the sit timer starts over
    public int WindowOpacity { get; set; } = 100;      // break window opacity, percent (right-click the window to change)
    public int WindowScale { get; set; } = 100;        // break window size, percent of normal; the layout scales as a whole
}

/// <summary>Your working day.</summary>
public sealed class WorkdaySettings
{
    public int StartMinutes { get; set; } = 8 * 60 + 30;   // minutes after midnight
    public int EndMinutes { get; set; } = 16 * 60 + 30;
    public int Days { get; set; } = -1;                    // bit per DayOfWeek (Sunday = bit 0); -1 = automatic from your country
    public int LunchMinutes { get; set; } = 13 * 60;       // lunch card time; -1 = off
}

/// <summary>Your equipment and where you are on each progression.</summary>
public sealed class TrainingSettings
{
    public Gear Gear { get; set; }
    public Dictionary<string, LadderState> Progress { get; set; } = new();   // progression ladder id → your level
    public bool Office { get; set; }                    // office mode: standing / desk exercises only, nothing on the floor

    /// <summary>What today's workouts can use: your equipment, plus the floor unless you're in office mode.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public Gear Have => Gear | (Office ? Gear.None : Gear.Floor);
    /// <summary>Your equipment and the floor: what your levels are measured against (office mode doesn't move them).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public Gear Full => Gear | Gear.Floor;
}

public sealed class WaterSettings
{
    public bool Enabled { get; set; } = true;
    public bool Sound { get; set; } = true;
    public int GoalMlOverride { get; set; }             // 0 = automatic (from the weather)
    public int FromMinutes { get; set; } = 8 * 60;      // reminders from this time…
    public int UntilMinutes { get; set; } = 23 * 60;    // …until this time, every day (workdays, weekends, evenings)
}

/// <summary>Where you are (for the weather and prayer times). Looked up at most once a day, or when the typed city changes.</summary>
public sealed class LocationSettings
{
    public string City { get; set; } = "";              // "" = locate automatically from the internet connection
    public double Lat { get; set; }
    public double Lon { get; set; }
    public string Place { get; set; } = "";             // "Cairo, Egypt"
    public string PlaceDate { get; set; } = "";
    public string PlaceKey { get; set; } = "";          // the typed city this cache belongs to ("" = automatic)
}

public sealed class PrayerSettings
{
    public bool Athan { get; set; } = true;
    public string Method { get; set; } = "Auto";        // calculation method (see PrayerTimes.Methods); Auto = by country
    public int AthanPrayers { get; set; } = 0b11111;    // which prayers sound the athan (bit per Prayer: Fajr..Isha)
    public int MeetingSeconds { get; set; } = 10;       // in a meeting: play only this much (the first "الله أكبر الله أكبر")
    public int MeetingVolume { get; set; } = 25;        // in a meeting: volume in percent
    public string AthanFile { get; set; } = "";         // your own recording ("" = athan.mp3/.wav in the settings folder, else a chime)
    public int HeadsUpMinutes { get; set; } = 10;       // card this long before each prayer (0 = off)
    public int JumuahHeadsUpMinutes { get; set; } = 30; // on Friday, before Dhuhr / Jumu'ah (0 = same as other prayers)
}

public sealed class AzkarSettings
{
    public bool Enabled { get; set; } = true;
    public int EveningMinutes { get; set; } = 16 * 60;  // evening azkar from this time on
}

/// <summary>Breaks after games (League of Legends): nothing during a game, a stretch break right after it.</summary>
public sealed class GameSettings
{
    public bool AfterGameBreak { get; set; } = true;    // stretch break when a game ends
    public int MinMinutes { get; set; } = 10;           // only after games at least this long (skips remakes)
    public List<string> Processes { get; set; } = new() { "League of Legends" };   // process names (no .exe) that mean "in a game"
    public bool FullScreen { get; set; } = true;        // any game running full screen (Direct3D exclusive) counts as a game too
}

/// <summary>What counts as a call, and keeping quiet while you present or share your screen.</summary>
public sealed class DetectSettings
{
    public string CallApps { get; set; } = "Any";       // "Any": any app using the microphone or camera; "Teams": Microsoft Teams only
    public bool QuietWhenPresenting { get; set; } = true;   // full screen, presentation mode or sharing your screen: nothing pops up
}

/// <summary>Quran reading, Duha, the sunnah prayers and winding down after Isha.</summary>
public sealed class FaithSettings
{
    public bool Enabled { get; set; } = true;           // the whole group (Quran, Duha, sunnah notes, wind-down)
    public int QuranPages { get; set; } = 4;            // daily reading goal in pages (0 = no Quran reminder)
    public string QuranAfter { get; set; } = "Fajr";    // the reminder comes after this prayer
    public bool Duha { get; set; } = true;              // Duha reminder mid-morning
    public bool Sunnah { get; set; } = true;            // the sunnah prayers on each athan card
    public int BedtimeMinutes { get; set; } = 23 * 60;  // wind-down card 30 minutes before (-1 = off); never before Isha
}

/// <summary>The daily routine around the breaks.</summary>
public sealed class RoutineSettings
{
    public bool Enabled { get; set; } = true;           // the daily routine cards at all (lunch, eye rest, wrap-up...)
    public bool EyeRest { get; set; } = true;           // 20-20-20 eye rest
    public bool StandOnCalls { get; set; } = true;      // suggest standing on audio-only calls
    public bool DeskCheck { get; set; } = true;         // weekly desk / posture check
    public bool WrapUp { get; set; } = true;            // end-of-day wrap-up and "still working?" nudges
    public string RamadanMode { get; set; } = "Auto";   // Auto (Umm al-Qura calendar) / On / Off
    public bool FastMonThu { get; set; }                // fasting mode every Monday and Thursday
    public string CalendarUrl { get; set; } = "";       // published free/busy ICS link ("" = none). Private: never exported.
}

/// <summary>
/// After work: you (for calories), the shape of your week (football, gym, study, games, the weekly shop) and your lists.
/// Personal: never exported.
/// </summary>
public sealed class EveningSettings
{
    public bool Enabled { get; set; } = true;           // the planner, its tray icon and its cards

    // You: for the calorie and protein targets (0 = not entered yet).
    public string Sex { get; set; } = "Male";           // Male / Female
    public int Age { get; set; }
    public int HeightCm { get; set; }
    public double WeightKg { get; set; }
    public string Goal { get; set; } = "Lose";          // Lose / Maintain / Gain

    // Your week. Days are a bit per DayOfWeek (Sunday = bit 0); times are minutes after midnight.
    public int FootballDays { get; set; } = 1 << (int)DayOfWeek.Monday;
    public int FootballMinutes { get; set; } = 20 * 60;
    public int FootballLength { get; set; } = 120;
    public int GymDays { get; set; } = (1 << (int)DayOfWeek.Sunday) | (1 << (int)DayOfWeek.Wednesday) | (1 << (int)DayOfWeek.Saturday);
    public int GymLength { get; set; } = 60;             // in the gym; the plan adds the way there and back
    public string StudyTopic { get; set; } = "";
    public int StudyWorkday { get; set; } = 60;          // minutes on a work evening
    public int StudyDayOff { get; set; } = 90;
    public int GamesWorkday { get; set; }                // League on a work night (0 = none)
    public int GamesDayOff { get; set; } = 120;          // on a day off, or the night before one
    public int ShopDay { get; set; } = (int)DayOfWeek.Thursday;   // the weekly shop (-1 = only when the list is long)
    public int DinnerMinutes { get; set; } = 19 * 60 + 30;
    public int FamilyMinutes { get; set; } = 60;         // time together, phones away (0 = not planned)

    public List<TaskItem> Tasks { get; set; } = new();
}

/// <summary>One thing to do or buy.</summary>
public sealed class TaskItem
{
    public string Id { get; set; } = "";                // the same on every PC (given by the sync)
    public string Text { get; set; } = "";
    public string List { get; set; } = "Shop";          // Shop / Home / Work / Me
    public string Added { get; set; } = "";             // yyyy-MM-dd
    public string Done { get; set; } = "";              // yyyy-MM-dd it was ticked off ("" = still to do)
}

public sealed class AppSettings
{
    public string SoundTheme { get; set; } = "Chimes";
    public string Language { get; set; } = "";          // "" = Windows' language, "en", "ar"
    public bool FirstRunDone { get; set; }
    public string SyncFolder { get; set; } = "";        // the cloud folder your PCs share ("" = no sync); never exported
    public string SyncSecret { get; set; } = "";        // its password, readable only by your Windows account on this PC; never exported
}

/// <summary>What the app records as it goes (not preferences, never exported).</summary>
public sealed class AppState
{
    public string FinisherDate { get; set; } = "";      // day the end-of-day workout was last done (yyyy-MM-dd)
    public int NextExerciseIndex { get; set; }          // break counter; picks the next exercise mix
    public string StatsDate { get; set; } = "";
    public int BreaksToday { get; set; }
    public string WaterDate { get; set; } = "";         // day the water count below belongs to
    public int WaterMl { get; set; }                    // water logged today (ml)
    public string AthanDay { get; set; } = "";          // day the list below belongs to
    public string AthanDone { get; set; } = "";         // prayers already announced that day, e.g. "Fajr,Dhuhr"
    public string AzkarMorningDate { get; set; } = "";  // day the morning / evening azkar were last opened
    public string AzkarEveningDate { get; set; } = "";
    public string DeskCheckWeek { get; set; } = "";     // ISO week the last desk check was done (yyyy-Www)
    public string DayClosedDate { get; set; } = "";     // "Done for today" pressed on this day
    public string RestDate { get; set; } = "";          // "Rest today" (sick, sore, after a match): no workouts on this day
    public string FastingDate { get; set; } = "";       // "I'm fasting today" on this day ("-" + day = not fasting that Monday / Thursday)
    public double SitLeftSeconds { get; set; } = -1;    // the sit timer when Haraka last exited (-1 = none), so a restart carries on
    public DateTime SitSavedUtc { get; set; }
    public int QuranPage { get; set; } = 1;             // where you are in the mushaf (Madani, 604 pages)
    public int Khatmas { get; set; }                    // times you finished the Quran with Haraka
    public string QuranDate { get; set; } = "";         // day today's reading was done
    public string DuhaDate { get; set; } = "";
    public string WindDownDate { get; set; } = "";
    public string SyncStamp { get; set; } = "";         // the last sync these settings hold (see SyncCoach)
    public string SetupVersion { get; set; } = "";      // the first-run setup was finished (or skipped) in this version
}

// ---------------------------------------------------------------------------------------------------------------------
// What each feature may see. A feature gets its own view of the settings, so it can only read and change its own
// sections (the compiler checks it). Settings implements them all; the views read through it, so an import that
// replaces a section is seen at once.
// ---------------------------------------------------------------------------------------------------------------------

public interface ISaves { void Save(); }
public interface IStateSettings { AppState State { get; } }
public interface IWorkWeekSettings { WorkdaySettings Workday { get; } LocationSettings Location { get; } }
public interface IFastingSettings : IStateSettings { RoutineSettings Routine { get; } }
public interface ITrainingSettings : ISaves, IStateSettings { BreakSettings Breaks { get; } TrainingSettings Training { get; } }
public interface IBreakSettings : ITrainingSettings, IWorkWeekSettings { }
public interface IWaterSettings : ISaves, IFastingSettings, IWorkWeekSettings { WaterSettings Water { get; } }
public interface IPrayerSettings : ISaves { PrayerSettings Prayers { get; } LocationSettings Location { get; } AppState State { get; } FaithSettings Faith { get; } }
public interface IAzkarSettings : ISaves { AzkarSettings Azkar { get; } AppState State { get; } }
public interface IFaithSettings : ISaves { FaithSettings Faith { get; } AppState State { get; } }
public interface IGameSettings : ISaves { GameSettings Games { get; } BreakSettings Breaks { get; } }
public interface IDaySettings : ITrainingSettings, IWorkWeekSettings, IFastingSettings { WaterSettings Water { get; } }
public interface IEveningSettings : ISaves, IWorkWeekSettings { EveningSettings Evening { get; } FaithSettings Faith { get; } }

public sealed class Settings : IBreakSettings, IWaterSettings, IPrayerSettings, IAzkarSettings, IFaithSettings, IGameSettings, IDaySettings, IEveningSettings
{
    public const int CurrentVersion = 3;

    public int Version { get; set; } = CurrentVersion;
    public BreakSettings Breaks { get; set; } = new();
    public WorkdaySettings Workday { get; set; } = new();
    public TrainingSettings Training { get; set; } = new();
    public WaterSettings Water { get; set; } = new();
    public LocationSettings Location { get; set; } = new();
    public PrayerSettings Prayers { get; set; } = new();
    public AzkarSettings Azkar { get; set; } = new();
    public RoutineSettings Routine { get; set; } = new();
    public GameSettings Games { get; set; } = new();
    public DetectSettings Detect { get; set; } = new();
    public FaithSettings Faith { get; set; } = new();
    public EveningSettings Evening { get; set; } = new();
    public AppSettings App { get; set; } = new();
    public AppState State { get; set; } = new();

    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Haraka");
    static readonly string FilePath = Path.Combine(Dir, "settings.json");

    /// <summary>%APPDATA%\Haraka: settings, history, and where an athan.mp3 of your own can go.</summary>
    public static string Folder => Dir;

    /// <summary>The app was called StandUp before; its data folder was %APPDATA%\StandUp.</summary>
    static readonly string OldDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StandUp");

    /// <summary>Previews and tests set this so they can never overwrite your real settings file.</summary>
    public static bool DisableSaving;

    /// <summary>
    /// First start after the rename: copies settings, history and your athan recording from %APPDATA%\StandUp to
    /// %APPDATA%\Haraka (the old folder is left as it was). Skipped once the new folder has settings, and in tests.
    /// </summary>
    static void MigrateOldFolder()
    {
        if (DisableSaving || File.Exists(FilePath) || !Directory.Exists(OldDir)) return;
        try
        {
            Directory.CreateDirectory(Dir);
            foreach (var file in Directory.GetFiles(OldDir))
            {
                var to = Path.Combine(Dir, Path.GetFileName(file));
                if (!File.Exists(to)) File.Copy(file, to);
            }
        }
        catch { /* best-effort: the app still starts with defaults */ }
    }

    public static Settings Load()
    {
        MigrateOldFolder();
        try
        {
            if (File.Exists(FilePath))
            {
                var s = Parse(File.ReadAllText(FilePath), out bool upgraded);
                if (upgraded)
                {
                    // Keep the old file next to the new one, just in case.
                    try { if (!DisableSaving) File.Copy(FilePath, FilePath + ".v2.bak", overwrite: true); } catch { }
                    s.Save();
                }
                return s;
            }
        }
        catch { /* corrupt file: fall back to defaults */ }
        return new Settings();
    }

    /// <summary>Reads a settings file of any version and upgrades it to the current one.</summary>
    internal static Settings Parse(string json, out bool upgraded)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? new JsonObject();
        int version = root["Version"]?.GetValue<int>() ?? 0;
        Settings s;
        if (version >= 3)
        {
            s = root.Deserialize<Settings>() ?? new Settings();
            upgraded = false;
        }
        else
        {
            s = FromFlat(root.Deserialize<FlatV2>() ?? new FlatV2(), version);
            upgraded = true;
        }
        // An athan recording you picked inside the old StandUp folder now lives in the new one.
        if (s.Prayers.AthanFile.StartsWith(OldDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            s.Prayers.AthanFile = Path.Combine(Dir, s.Prayers.AthanFile[(OldDir.Length + 1)..]);
        // "Away" used to mean 5 minutes without input, which reset the sit timer far too easily: the default is now 30.
        if (s.Breaks.AwayResetMinutes == 5) s.Breaks.AwayResetMinutes = 30;
        return s;
    }

    public void Save()
    {
        if (DisableSaving) return;
        try
        {
            Directory.CreateDirectory(Dir);
            Files.Write(FilePath, JsonSerializer.Serialize(this, Indented));
        }
        catch { /* settings are best-effort */ }
    }

    // ---------- export / import (share your setup with a friend) ----------

    /// <summary>
    /// Your preferences as a file to share: breaks, workday, water, prayer, azkar, routine and sound choices. Never your
    /// location, calendar link, athan file path, levels, equipment or anything the app recorded.
    /// </summary>
    public string Export()
    {
        var copy = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(this))!;
        var o = new JsonObject
        {
            ["HarakaSettings"] = CurrentVersion,
            ["Breaks"] = JsonSerializer.SerializeToNode(copy.Breaks),
            ["Workday"] = JsonSerializer.SerializeToNode(copy.Workday),
            ["Water"] = JsonSerializer.SerializeToNode(copy.Water),
            ["Prayers"] = JsonSerializer.SerializeToNode(copy.Prayers),
            ["Azkar"] = JsonSerializer.SerializeToNode(copy.Azkar),
            ["Routine"] = JsonSerializer.SerializeToNode(copy.Routine),
            ["Games"] = JsonSerializer.SerializeToNode(copy.Games),
            ["Detect"] = JsonSerializer.SerializeToNode(copy.Detect),
            ["Faith"] = JsonSerializer.SerializeToNode(copy.Faith),
            ["SoundTheme"] = copy.App.SoundTheme,
        };
        ((JsonObject)o["Prayers"]!).Remove("AthanFile");      // a path on this PC
        ((JsonObject)o["Routine"]!).Remove("CalendarUrl");    // private: works like a password
        return o.ToJsonString(Indented);
    }

    /// <summary>Takes the preferences from an exported file; keeps your own location, calendar, athan file, levels and history.</summary>
    /// <returns>false if the file isn't a Haraka settings export.</returns>
    public bool Import(string json)
    {
        JsonObject? o;
        try { o = JsonNode.Parse(json) as JsonObject; } catch (JsonException) { return false; }
        if (o?["HarakaSettings"] is null) return false;
        T Read<T>(string key, T current) where T : class => o[key] is JsonObject n ? n.Deserialize<T>() ?? current : current;

        string athanFile = Prayers.AthanFile, calendar = Routine.CalendarUrl;
        Breaks = Read("Breaks", Breaks);
        Workday = Read("Workday", Workday);
        Water = Read("Water", Water);
        Prayers = Read("Prayers", Prayers);
        Azkar = Read("Azkar", Azkar);
        Routine = Read("Routine", Routine);
        Games = Read("Games", Games);
        Detect = Read("Detect", Detect);
        Faith = Read("Faith", Faith);
        if (o["SoundTheme"]?.GetValue<string>() is string theme) App.SoundTheme = theme;
        Prayers.AthanFile = athanFile;
        Routine.CalendarUrl = calendar;
        return true;
    }

    // ---------- versions 1-2: one flat list (StandUp) ----------

    /// <summary>The flat settings file of StandUp (versions 1 and 2), only used to upgrade it.</summary>
    sealed class FlatV2
    {
        public int SitMinutes { get; set; } = 30;
        public int BreakMinutes { get; set; } = 3;
        public int WorkEndMinutes { get; set; } = 16 * 60 + 30;
        public string FinisherDate { get; set; } = "";
        public Gear Gear { get; set; }
        public Dictionary<string, LadderState> Progress { get; set; } = new();
        public int WorkStartMinutes { get; set; } = 8 * 60 + 30;
        public bool WaterEnabled { get; set; } = true;
        public bool WaterSound { get; set; } = true;
        public string WaterCity { get; set; } = "";
        public string WaterDate { get; set; } = "";
        public int WaterMl { get; set; }
        public int WaterGoalMlOverride { get; set; }
        public double WaterLat { get; set; }
        public double WaterLon { get; set; }
        public string WaterPlace { get; set; } = "";
        public string WaterPlaceDate { get; set; } = "";
        public string WaterPlaceKey { get; set; } = "";
        public bool AthanEnabled { get; set; } = true;
        public string AthanMethod { get; set; } = "Auto";
        public int AthanPrayers { get; set; } = 0b11111;
        public int AthanMeetingSeconds { get; set; } = 10;
        public int AthanMeetingVolume { get; set; } = 25;
        public string AthanFile { get; set; } = "";
        public string AthanDay { get; set; } = "";
        public string AthanDone { get; set; } = "";
        public bool AzkarEnabled { get; set; } = true;
        public int AzkarEveningMinutes { get; set; } = 16 * 60;
        public string AzkarMorningDate { get; set; } = "";
        public string AzkarEveningDate { get; set; } = "";
        public int WorkDays { get; set; } = -1;
        public int PrayerHeadsUpMinutes { get; set; } = 10;
        public int JumuahHeadsUpMinutes { get; set; } = 30;
        public int LunchMinutes { get; set; } = 13 * 60;
        public bool EyeRest { get; set; } = true;
        public bool StandOnCalls { get; set; } = true;
        public bool DeskCheck { get; set; } = true;
        public string DeskCheckWeek { get; set; } = "";
        public bool WrapUp { get; set; } = true;
        public string DayClosedDate { get; set; } = "";
        public string RamadanMode { get; set; } = "Auto";
        public string CalendarUrl { get; set; } = "";
        public int SnoozeMinutes { get; set; } = 5;
        public int MaxSnoozes { get; set; } = 2;
        public int AwayResetMinutes { get; set; } = 5;
        public bool FirstRunDone { get; set; }
        public int NextExerciseIndex { get; set; }
        public string SoundTheme { get; set; } = "Chimes";
        public string StatsDate { get; set; } = "";
        public int BreaksToday { get; set; }
    }

    static Settings FromFlat(FlatV2 f, int version)
    {
        // v2: regular breaks became short (the long workout moved to the end of the day).
        if (version < 2)
        {
            if (f.BreakMinutes > 5) f.BreakMinutes = 5;
            if (f.BreakMinutes == 5) f.BreakMinutes = 3;
        }
        return new Settings
        {
            Breaks = new() { SitMinutes = f.SitMinutes, BreakMinutes = f.BreakMinutes, SnoozeMinutes = f.SnoozeMinutes, MaxSnoozes = f.MaxSnoozes, AwayResetMinutes = f.AwayResetMinutes },
            Workday = new() { StartMinutes = f.WorkStartMinutes, EndMinutes = f.WorkEndMinutes, Days = f.WorkDays, LunchMinutes = f.LunchMinutes },
            Training = new() { Gear = f.Gear, Progress = f.Progress },
            Water = new() { Enabled = f.WaterEnabled, Sound = f.WaterSound, GoalMlOverride = f.WaterGoalMlOverride },
            Location = new() { City = f.WaterCity, Lat = f.WaterLat, Lon = f.WaterLon, Place = f.WaterPlace, PlaceDate = f.WaterPlaceDate, PlaceKey = f.WaterPlaceKey },
            Prayers = new()
            {
                Athan = f.AthanEnabled, Method = f.AthanMethod, AthanPrayers = f.AthanPrayers, MeetingSeconds = f.AthanMeetingSeconds,
                MeetingVolume = f.AthanMeetingVolume, AthanFile = f.AthanFile, HeadsUpMinutes = f.PrayerHeadsUpMinutes, JumuahHeadsUpMinutes = f.JumuahHeadsUpMinutes,
            },
            Azkar = new() { Enabled = f.AzkarEnabled, EveningMinutes = f.AzkarEveningMinutes },
            Routine = new() { EyeRest = f.EyeRest, StandOnCalls = f.StandOnCalls, DeskCheck = f.DeskCheck, WrapUp = f.WrapUp, RamadanMode = f.RamadanMode, CalendarUrl = f.CalendarUrl },
            App = new() { SoundTheme = f.SoundTheme, FirstRunDone = f.FirstRunDone },
            State = new()
            {
                FinisherDate = f.FinisherDate, NextExerciseIndex = f.NextExerciseIndex, StatsDate = f.StatsDate, BreaksToday = f.BreaksToday,
                WaterDate = f.WaterDate, WaterMl = f.WaterMl, AthanDay = f.AthanDay, AthanDone = f.AthanDone,
                AzkarMorningDate = f.AzkarMorningDate, AzkarEveningDate = f.AzkarEveningDate, DeskCheckWeek = f.DeskCheckWeek, DayClosedDate = f.DayClosedDate,
            },
        };
    }
}
