using System.Text.Json;

namespace Haraka;

public sealed class Settings
{
    public int SitMinutes { get; set; } = 30;       // time seated before a reminder
    public int BreakMinutes { get; set; } = 3;      // length of a regular (day / strength) break
    public int WorkEndMinutes { get; set; } = 16 * 60 + 30;  // when the workday ends (minutes after midnight)
    public string FinisherDate { get; set; } = "";  // day the end-of-day workout was last done (yyyy-MM-dd)
    public int Version { get; set; }                // settings migrations
    public Gear Gear { get; set; }                  // equipment you have (tray menu → My equipment)
    public Dictionary<string, LadderState> Progress { get; set; } = new();  // progression ladder id → your level
    public int WorkStartMinutes { get; set; } = 8 * 60 + 30;           // when the workday starts (water reminders)

    // Water reminders
    public bool WaterEnabled { get; set; } = true;
    public bool WaterSound { get; set; } = true;
    public string WaterCity { get; set; } = "";     // "" = locate automatically from the internet connection
    public string WaterDate { get; set; } = "";     // day the counters below belong to (yyyy-MM-dd)
    public int WaterMl { get; set; }                // water logged today (ml)
    public int WaterGoalMlOverride { get; set; }    // 0 = automatic (from the weather)
    // Cached location (looked up at most once a day, or when the typed city changes)
    public double WaterLat { get; set; }
    public double WaterLon { get; set; }
    public string WaterPlace { get; set; } = "";
    public string WaterPlaceDate { get; set; } = "";
    public string WaterPlaceKey { get; set; } = "";  // the typed city this cache belongs to ("" = automatic)
    // Prayer times, athan and azkar
    public bool AthanEnabled { get; set; } = true;
    public string AthanMethod { get; set; } = "Auto";                // calculation method (see PrayerTimes.Methods); Auto = by country
    public int AthanPrayers { get; set; } = 0b11111;                 // which prayers sound the athan (bit per Prayer: Fajr..Isha)
    public int AthanMeetingSeconds { get; set; } = 10;              // in a meeting: play only this much (the first "الله أكبر الله أكبر")
    public int AthanMeetingVolume { get; set; } = 25;                // in a meeting: volume in percent
    public string AthanFile { get; set; } = "";                      // your own athan recording ("" = athan.mp3/.wav next to settings, else a chime)
    public string AthanDay { get; set; } = "";                       // day the list below belongs to (yyyy-MM-dd)
    public string AthanDone { get; set; } = "";                      // prayers already announced that day, e.g. "Fajr,Dhuhr"
    public bool AzkarEnabled { get; set; } = true;
    public int AzkarEveningMinutes { get; set; } = 16 * 60;          // evening azkar from this time on (minutes after midnight)
    public string AzkarMorningDate { get; set; } = "";               // day the morning / evening azkar were last opened
    public string AzkarEveningDate { get; set; } = "";

    // Daily routine (DayCoach)
    public int WorkDays { get; set; } = -1;                          // bit per DayOfWeek (Sunday = bit 0); -1 = automatic from your country
    public int PrayerHeadsUpMinutes { get; set; } = 10;              // card this long before each prayer (0 = off)
    public int JumuahHeadsUpMinutes { get; set; } = 30;              // on Friday, before Dhuhr / Jumu'ah (0 = same as other prayers)
    public int LunchMinutes { get; set; } = 13 * 60;                 // lunch card time (minutes after midnight; -1 = off)
    public bool EyeRest { get; set; } = true;                        // 20-20-20 eye rest
    public bool StandOnCalls { get; set; } = true;                   // suggest standing on audio-only calls
    public bool DeskCheck { get; set; } = true;                      // weekly desk / posture check
    public string DeskCheckWeek { get; set; } = "";                  // ISO week the last desk check was done (yyyy-Www)
    public bool WrapUp { get; set; } = true;                         // end-of-day wrap-up and "still working?" nudges
    public string DayClosedDate { get; set; } = "";                  // "Done for today" pressed on this day (yyyy-MM-dd)
    public string RamadanMode { get; set; } = "Auto";                // Auto (Umm al-Qura calendar) / On / Off
    public string CalendarUrl { get; set; } = "";                    // published free/busy ICS link ("" = no calendar)

    public int SnoozeMinutes { get; set; } = 5;
    public int MaxSnoozes { get; set; } = 2;        // in a row, then the snooze button is disabled
    public int AwayResetMinutes { get; set; } = 5;  // no keyboard/mouse this long = you got up, timer resets
    public bool FirstRunDone { get; set; }
    public int NextExerciseIndex { get; set; }      // break counter; picks the next exercise mix
    public string SoundTheme { get; set; } = "Chimes";
    public string StatsDate { get; set; } = "";
    public int BreaksToday { get; set; }

    static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Haraka");
    static readonly string FilePath = Path.Combine(Dir, "settings.json");

    /// <summary>%APPDATA%\Haraka: settings, and where an athan.mp3 of your own can go.</summary>
    public static string Folder => Dir;

    /// <summary>The app was called StandUp before; its data folder was %APPDATA%\StandUp.</summary>
    static readonly string OldDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StandUp");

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
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings { Version = 2 };
                if (s.Version < 2)
                {
                    // v2: regular breaks became short (the long workout moved to the end of the day).
                    if (s.BreakMinutes > 5) s.BreakMinutes = 5;
                    if (s.BreakMinutes == 5) s.BreakMinutes = 3;
                    s.Version = 2;
                }
                // An athan recording you picked inside the old folder now lives in the new one.
                if (s.AthanFile.StartsWith(OldDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    s.AthanFile = Path.Combine(Dir, s.AthanFile[(OldDir.Length + 1)..]);
                return s;
            }
        }
        catch { /* corrupt file: fall back to defaults */ }
        return new Settings { Version = 2 };
    }

    /// <summary>Previews and self-tests set this so they can never overwrite your real settings file.</summary>
    public static bool DisableSaving;

    public void Save()
    {
        if (DisableSaving) return;
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* settings are best-effort */ }
    }
}
