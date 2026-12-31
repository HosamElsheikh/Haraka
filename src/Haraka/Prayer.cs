using System.Runtime.InteropServices;
using System.Text;

namespace Haraka;

public enum Prayer { Fajr, Dhuhr, Asr, Maghrib, Isha }

/// <summary>A calculation method: the sun's angle below the horizon for Fajr and Isha (or Isha a fixed time after Maghrib).</summary>
public sealed record PrayerMethod(string Name, double FajrAngle, double IshaAngle, int IshaMinutesAfterMaghrib = 0);

public sealed record PrayerDay(DateTime Fajr, DateTime Sunrise, DateTime Dhuhr, DateTime Asr, DateTime Maghrib, DateTime Isha)
{
    public DateTime this[Prayer p] => p switch
    {
        Prayer.Fajr => Fajr, Prayer.Dhuhr => Dhuhr, Prayer.Asr => Asr, Prayer.Maghrib => Maghrib, _ => Isha,
    };
}

/// <summary>
/// Prayer times worked out on the PC from your location and the sun's position (the standard astronomical method used by
/// PrayTimes.org), so there is no web service to depend on. Asr uses the standard (Shafi'i/Maliki/Hanbali) shadow length.
/// </summary>
public static class PrayerTimes
{
    public static readonly PrayerMethod[] Methods =
    {
        new("Kuwait", 18, 17.5),
        new("Muslim World League", 18, 17),
        new("Egyptian", 19.5, 17.5),
        new("Umm al-Qura (Makkah)", 18.5, 0, 90),
        new("Karachi", 18, 18),
        new("ISNA (North America)", 15, 15),
    };

    public static PrayerMethod Find(string name) => Methods.FirstOrDefault(m => m.Name == name) ?? Methods[1];

    public const string Auto = "Auto";

    /// <summary>The method to use: the one you picked, or (Auto) the usual one for the country of your location.</summary>
    public static PrayerMethod Resolve(string setting, string placeName)
    {
        if (setting != Auto && Methods.Any(m => m.Name == setting)) return Find(setting);
        string country = placeName.Contains(',') ? placeName[(placeName.LastIndexOf(',') + 1)..].Trim() : placeName.Trim();
        return country switch
        {
            "Egypt" => Find("Egyptian"),
            "Kuwait" => Find("Kuwait"),
            "Saudi Arabia" => Find("Umm al-Qura (Makkah)"),
            "Pakistan" or "India" or "Bangladesh" or "Afghanistan" => Find("Karachi"),
            "United States" or "Canada" => Find("ISNA (North America)"),
            _ => Find("Muslim World League"),
        };
    }

    static double Rad(double d) => d * Math.PI / 180;
    static double Deg(double r) => r * 180 / Math.PI;
    static double Fix(double a, double b) { a -= b * Math.Floor(a / b); return a < 0 ? a + b : a; }

    static double Julian(int y, int m, int d)
    {
        if (m <= 2) { y--; m += 12; }
        double a = Math.Floor(y / 100.0), b = 2 - a + Math.Floor(a / 4);
        return Math.Floor(365.25 * (y + 4716)) + Math.Floor(30.6001 * (m + 1)) + d + b - 1524.5;
    }

    /// <summary>Declination (degrees) and equation of time (hours) for a Julian date.</summary>
    static (double Decl, double Eqt) Sun(double jd)
    {
        double d = jd - 2451545.0;
        double g = Fix(357.529 + 0.98560028 * d, 360);
        double q = Fix(280.459 + 0.98564736 * d, 360);
        double l = Fix(q + 1.915 * Math.Sin(Rad(g)) + 0.020 * Math.Sin(Rad(2 * g)), 360);
        double e = 23.439 - 0.00000036 * d;
        double ra = Fix(Deg(Math.Atan2(Math.Cos(Rad(e)) * Math.Sin(Rad(l)), Math.Cos(Rad(l)))) / 15, 24);
        return (Deg(Math.Asin(Math.Sin(Rad(e)) * Math.Sin(Rad(l)))), q / 15 - ra);
    }

    /// <summary>All of the day's times for a place. date: the local calendar day; utcOffset: that day's offset from UTC.</summary>
    public static PrayerDay Compute(DateTime date, double lat, double lon, TimeSpan utcOffset, PrayerMethod method)
    {
        double jd = Julian(date.Year, date.Month, date.Day) - lon / 360;
        double MidDay(double t) => Fix(12 - Sun(jd + t).Eqt, 24);
        double AngleTime(double angle, double t, bool before)
        {
            double decl = Sun(jd + t).Decl;
            double term = (-Math.Sin(Rad(angle)) - Math.Sin(Rad(decl)) * Math.Sin(Rad(lat))) / (Math.Cos(Rad(decl)) * Math.Cos(Rad(lat)));
            double h = Deg(Math.Acos(Math.Clamp(term, -1, 1))) / 15;
            return MidDay(t) + (before ? -h : h);
        }
        double AsrTime(double t)
        {
            double decl = Sun(jd + t).Decl;
            double angle = -Deg(Math.Atan(1 / (1 + Math.Tan(Rad(Math.Abs(lat - decl))))));
            return AngleTime(angle, t, before: false);
        }

        // Two passes: the sun's position at the prayer itself, not at a guess, decides the time.
        double fajr = 5, sunrise = 6, dhuhr = 12, asr = 13, sunset = 18, isha = 18;
        for (int i = 0; i < 2; i++)
        {
            fajr = AngleTime(method.FajrAngle, fajr / 24, before: true);
            sunrise = AngleTime(0.833, sunrise / 24, before: true);
            dhuhr = MidDay(dhuhr / 24);
            asr = AsrTime(asr / 24);
            sunset = AngleTime(0.833, sunset / 24, before: false);
            isha = method.IshaMinutesAfterMaghrib > 0 ? sunset + method.IshaMinutesAfterMaghrib / 60.0
                                                      : AngleTime(method.IshaAngle, isha / 24, before: false);
        }

        double shift = utcOffset.TotalHours - lon / 15;
        DateTime At(double hours) => date.Date.AddMinutes(Math.Round((hours + shift) * 60));
        return new PrayerDay(At(fajr), At(sunrise), At(dhuhr), At(asr), At(sunset), At(isha));
    }
}

/// <summary>
/// Plays your own athan recording (mp3, wav, wma...) through Windows' built-in media playback, which can be stopped at any
/// time. With no recording it plays a soft chime; no athan recording is bundled with the app.
/// </summary>
public static class AthanPlayer
{
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    static extern int mciSendString(string command, StringBuilder? result, int resultLength, IntPtr callback);

    static bool _open, _chime;
    static DateTime _chimeEnds;

    /// <summary>
    /// The recording to use: the one picked in the tray menu, else athan.mp3/.wav/.wma in the settings folder or next to
    /// the exe, else the recording built into the exe (unpacked to the settings folder the first time).
    /// </summary>
    public static string? FindFile(IPrayerSettings s)
    {
        if (s.Prayers.AthanFile.Length > 0 && File.Exists(s.Prayers.AthanFile)) return s.Prayers.AthanFile;
        foreach (var dir in new[] { Settings.Folder, AppContext.BaseDirectory })
            foreach (var ext in new[] { ".mp3", ".wav", ".wma", ".m4a" })
            {
                var p = Path.Combine(dir, "athan" + ext);
                if (File.Exists(p)) return p;
            }
        return Unpack();
    }

    /// <summary>Is a recording built into this exe?</summary>
    internal static bool Bundled => typeof(AthanPlayer).Assembly.GetManifestResourceInfo(BundledName) is not null;

    const string BundledName = "Haraka.Athan.athan.mp3";

    /// <summary>Writes the built-in recording out (the player needs a file). In tests: to a temp folder, never your settings.</summary>
    internal static string? Unpack()
    {
        using var stream = typeof(AthanPlayer).Assembly.GetManifestResourceStream(BundledName);
        if (stream is null) return null;
        try
        {
            var dir = Settings.DisableSaving ? Path.Combine(Path.GetTempPath(), "haraka-test") : Settings.Folder;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "athan.mp3");
            var temp = path + ".part";
            using (var f = File.Create(temp)) stream.CopyTo(f);
            File.Move(temp, path, overwrite: true);
            return path;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static bool IsPlaying
    {
        get
        {
            if (_chime) return Clock.Now < _chimeEnds;
            if (!_open) return false;
            var sb = new StringBuilder(64);
            return mciSendString("status athan mode", sb, sb.Capacity, IntPtr.Zero) == 0 && sb.ToString() == "playing";
        }
    }

    static int Send(string command) => mciSendString(command, null, 0, IntPtr.Zero);

    static System.Windows.Forms.Timer? _fade;

    /// <summary>
    /// Plays the athan. meeting = quietly (your meeting volume) and only the opening "الله أكبر الله أكبر": the first few
    /// seconds of the recording (your meeting length), fading out over the last 1.5 s.
    /// </summary>
    /// <returns>true if it is playing a recording, false if it fell back to the chime.</returns>
    public static bool Play(IPrayerSettings s, bool meeting)
    {
        Stop();
        if (Sounds.Silent) return false;
        var file = FindFile(s);
        if (file is not null && Open(file))
        {
            int volume = meeting ? Math.Clamp(s.Prayers.MeetingVolume, 5, 100) * 10 : 1000;   // MCI volume: 0..1000
            Send($"setaudio athan volume to {volume}");
            Send("set athan time format milliseconds");
            if (meeting)
            {
                // Timed on our own clock, not "play ... to <ms>": Windows' mp3 player can misjudge positions (it reads the
                // bundled 180 s recording as 270 s long), which cut the athan off after about 7 s instead of 10.
                int ms = Math.Clamp(s.Prayers.MeetingSeconds, 3, 60) * 1000;
                if (Send("play athan from 0") == 0) { FadeOut(volume, ms); return true; }
            }
            else if (Send("play athan") == 0) return true;
            Stop();
        }
        Sounds.PlayPrayerChime(quiet: meeting);
        _chime = true;
        _chimeEnds = Clock.Now.AddSeconds(meeting ? 3 : 9);
        return false;
    }

    /// <summary>
    /// Opens the recording with the DirectShow player ("mpegvideo"), which plays mp3/wav/wma and supports volume; if that
    /// fails, lets Windows pick a player for the extension (no volume control then).
    /// </summary>
    static bool Open(string file)
    {
        _open = Send($"open \"{file}\" type mpegvideo alias athan") == 0 || Send($"open \"{file}\" alias athan") == 0;
        return _open;
    }

    /// <summary>Lowers the volume to nothing over the last 1.5 s before the clip ends, so the cut isn't abrupt.</summary>
    static void FadeOut(int volume, int endMs)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _fade = new System.Windows.Forms.Timer { Interval = 100 };
        _fade.Tick += (_, _) =>
        {
            double left = endMs - clock.Elapsed.TotalMilliseconds;
            if (left <= 0) { Stop(); return; }
            if (left < 1500) Send($"setaudio athan volume to {(int)(volume * left / 1500)}");
        };
        _fade.Start();
    }

    /// <summary>Haraka.exe --athan-check: opens the recording exactly as at prayer time (without playing it) and reports it.</summary>
    public static string Check(IPrayerSettings s)
    {
        var file = FindFile(s);
        if (file is null) return "No athan recording found: the bell chime would play.";
        Stop();
        if (!Open(file)) return $"Windows could not open {file}: the bell chime would play instead.";
        Send("set athan time format milliseconds");
        var sb = new StringBuilder(64);
        mciSendString("status athan length", sb, sb.Capacity, IntPtr.Zero);
        bool volume = Send("setaudio athan volume to 250") == 0;
        Stop();
        long.TryParse(sb.ToString(), out long ms);
        return $"Recording: {file}\nLength: {ms / 1000.0:0.0} s\nVolume control (quiet meeting athan): {(volume ? "works" : "NOT available")}\n" +
               $"In meetings: first {s.Prayers.MeetingSeconds} s at {s.Prayers.MeetingVolume}% volume";
    }

    public static void Stop()
    {
        _fade?.Stop();
        _fade?.Dispose();
        _fade = null;
        if (_open)
        {
            Send("stop athan");
            Send("close athan");
            _open = false;
        }
        _chime = false;
    }
}

/// <summary>
/// Announces each of the five prayers when its time comes: a small card in the corner and the athan. In a meeting (or while
/// you have reminders paused) the athan plays quietly and only its opening "الله أكبر الله أكبر". A prayer is announced at most once a day, and
/// only if the app was running when its time came (not for times that already passed before you started the PC).
/// </summary>
public sealed class PrayerCoach : IFeature
{
    static readonly Dictionary<Prayer, string> Arabic = new()
    {
        [Prayer.Fajr] = "الفجر", [Prayer.Dhuhr] = "الظهر", [Prayer.Asr] = "العصر", [Prayer.Maghrib] = "المغرب", [Prayer.Isha] = "العشاء",
    };
    static readonly TimeSpan Window = TimeSpan.FromMinutes(3);

    readonly IPrayerSettings _s;
    PrayerDay? _day;
    string _dayKey = "";

    public event Action? Changed;

    readonly Attention _attention;
    internal const string CardKey = "prayer";
    const string HeadsUpKey = "prayer-soon";

    public PrayerCoach(IPrayerSettings s, Attention attention)
    {
        _s = s; _attention = attention;
    }

    static string Today => Clock.Now.ToString("yyyy-MM-dd");

    /// <summary>Where the times are for: the location the water reminders found (or the city you typed there).</summary>
    public string PlaceName => _s.Location.Place.Length > 0 ? _s.Location.Place : L.T("not found yet (needs an internet connection once)");

    public PrayerMethod Method => PrayerTimes.Resolve(_s.Prayers.Method, _s.Location.Place);

    /// <summary>Today's times for your cached location and method (recalculated when any of those change); null until a location is known.</summary>
    public PrayerDay? TodayTimes()
    {
        if (_s.Location.Place.Length == 0) return null;
        var method = Method;
        string key = $"{Today}|{_s.Location.Lat:0.###}|{_s.Location.Lon:0.###}|{method.Name}";
        if (_day is null || key != _dayKey)
        {
            var now = Clock.Now;
            _day = PrayerTimes.Compute(now, _s.Location.Lat, _s.Location.Lon, TimeZoneInfo.Local.GetUtcOffset(now), method);
            _dayKey = key;
        }
        return _day;
    }

    /// <summary>The next prayer still to come today (null after Isha, or before a location is known).</summary>
    public (Prayer Prayer, DateTime At)? Next()
    {
        if (TodayTimes() is not PrayerDay day) return null;
        var now = Clock.Now;
        foreach (var p in Enum.GetValues<Prayer>())
            if (day[p] > now) return (p, day[p]);
        return null;
    }

    bool Done(Prayer p) => _s.State.AthanDay == Today && _s.State.AthanDone.Split(',').Contains(p.ToString());

    void MarkDone(Prayer p)
    {
        if (_s.State.AthanDay != Today) { _s.State.AthanDay = Today; _s.State.AthanDone = ""; }
        _s.State.AthanDone = _s.State.AthanDone.Length == 0 ? p.ToString() : _s.State.AthanDone + "," + p;
        _s.Save();
    }

    /// <summary>On Fridays Dhuhr is Jumu'ah.</summary>
    public static string Name(Prayer p, DateTime day) => p == Prayer.Dhuhr && day.DayOfWeek == DayOfWeek.Friday ? "Jumu'ah" : p.ToString();

    /// <summary>The card title: "Dhuhr  ·  الظهر" in English, just "الظهر" in Arabic.</summary>
    static string Title(Prayer p, DateTime day) => L.Rtl ? ArabicName(p, day) : $"{Name(p, day)}  ·  {ArabicName(p, day)}";

    /// <summary>The prayer's name in the interface language.</summary>
    static string Shown(Prayer p, DateTime day) => L.Rtl ? ArabicName(p, day) : Name(p, day);
    static string ArabicName(Prayer p, DateTime day) => p == Prayer.Dhuhr && day.DayOfWeek == DayOfWeek.Friday ? "الجمعة" : Arabic[p];

    bool Enabled(Prayer p) => _s.Prayers.Athan && (_s.Prayers.AthanPrayers & (1 << (int)p)) != 0;

    /// <summary>
    /// A prayer you have the athan on for comes within `span` (the tray app holds an exercise break then: you'll be up
    /// for the prayer anyway, and a break right before it would just be interrupted).
    /// </summary>
    public bool PrayerWithin(TimeSpan span)
    {
        if (TodayTimes() is not PrayerDay day) return false;
        var now = Clock.Now;
        return Enum.GetValues<Prayer>().Any(p => Enabled(p) && day[p] > now && day[p] - now <= span);
    }

    /// <summary>How long before a prayer the heads-up comes (Friday's Dhuhr uses the Jumu'ah setting).</summary>
    TimeSpan HeadsUpLead(Prayer p, DateTime day)
    {
        int min = p == Prayer.Dhuhr && day.DayOfWeek == DayOfWeek.Friday && _s.Prayers.JumuahHeadsUpMinutes > 0
            ? _s.Prayers.JumuahHeadsUpMinutes : _s.Prayers.HeadsUpMinutes;
        return TimeSpan.FromMinutes(Math.Max(0, min));
    }

    readonly HashSet<Prayer> _headsUpDone = new();
    string _headsUpDay = "";

    /// <summary>Called every second. quiet = in a meeting or reminders paused: a quiet, short athan (first takbir only).</summary>
    public void Tick(Moment m)
    {
        bool quiet = m.Quiet;
        if (!_s.Prayers.Athan || TodayTimes() is not PrayerDay day) return;
        var now = Clock.Now;
        if (_headsUpDay != Today) { _headsUpDay = Today; _headsUpDone.Clear(); }

        // The heads-up: "Dhuhr in 10 minutes", so you can wrap up a call or a task. Never over a game or a presentation.
        if (!_attention.Showing(CardKey) && !_attention.Showing(HeadsUpKey) && !m.Hidden)
            foreach (var p in Enum.GetValues<Prayer>())
            {
                if (!Enabled(p) || _headsUpDone.Contains(p) || Done(p)) continue;
                var lead = HeadsUpLead(p, now);
                var left = day[p] - now;
                if (lead > TimeSpan.Zero && left <= lead && left > TimeSpan.FromMinutes(1))
                {
                    _attention.Want(HeadsUp(p, day[p], left, quiet));
                    break;
                }
            }

        if (_attention.Showing(CardKey)) return;
        foreach (var p in Enum.GetValues<Prayer>())
        {
            if (!Enabled(p) || Done(p)) continue;
            var at = day[p];
            if (now >= at && now - at <= Window)
            {
                MarkDone(p);
                if (m.Hidden) AthanPlayer.Play(_s, meeting: true);   // a game or a presentation: the short, quiet athan, and no card
                else Announce(p, at, quiet, test: false);
                return;
            }
        }
    }

    /// <summary>
    /// The athan card and the heads-up go after a few seconds like every card; the athan plays on (stop it from the card
    /// while it's up, or from the tray menu: Prayer → Stop athan).
    /// </summary>
    internal static readonly TimeSpan CardLifetime = Attention.MaxLifetime, HeadsUpLifetime = Attention.MaxLifetime;

    CardRequest HeadsUp(Prayer p, DateTime at, TimeSpan left, bool quiet) => new()
    {
        Key = HeadsUpKey,
        Priority = Priority.Urgent,
        Lifetime = HeadsUpLifetime,
        Create = () =>
        {
            int minutes = (int)Math.Round(left.TotalMinutes);
            string body = Name(p, at) == "Jumu'ah"
                ? L.F("Dhuhr is at {0}. Time to get ready for Jumu'ah.", at.ToString("t"))
                : L.F("At {0}. A good moment to wrap up what you're doing.", at.ToString("t"));
            if (quiet) body += " " + L.T("You're in a meeting: plan your exit.");
            string heading = L.F("{0} in {1} minutes", Shown(p, at), minutes) + (L.Rtl ? "" : $"  ·  {ArabicName(p, at)}");
            return new InfoToast(InfoToast.Gold, heading, body, "", new[] { L.T("OK") }, InfoToast.Crescent);
        },
        Shown = _ =>
        {
            _headsUpDone.Add(p);
            if (!quiet) Sounds.PlayAzkarChime();
        },
    };

    /// <summary>Tray menu → Test: sounds the athan now (meeting: the quiet, short version) to check volume and length.</summary>
    public void Test(bool meeting = false) => Announce(Prayer.Dhuhr, Clock.Now, quiet: meeting, test: true);

    public void Close() => AthanPlayer.Stop();

    /// <summary>The regular sunnah prayers (ar-rawatib) that go with a prayer, or "".</summary>
    internal static string Sunnah(Prayer p, DateTime day) => p switch
    {
        Prayer.Fajr => L.T("Sunnah: 2 rak'ahs before."),
        Prayer.Dhuhr when day.DayOfWeek != DayOfWeek.Friday => L.T("Sunnah: 4 rak'ahs before, 2 after."),
        Prayer.Maghrib or Prayer.Isha => L.T("Sunnah: 2 rak'ahs after."),
        _ => "",
    };

    void Announce(Prayer p, DateTime at, bool quiet, bool test)
    {
        bool hasRecording = AthanPlayer.FindFile(_s) is not null;
        AthanPlayer.Play(_s, meeting: quiet);   // a recording, or the chime if there is none

        string body = test ? (quiet ? L.T("Test of the meeting athan (quiet, first takbir only).") : L.T("This is a test of the athan sound."))
            : L.F("It's time for {0} prayer ({1}).", Shown(p, at), at.ToString("t"));
        if (quiet && !test) body += " " + L.T("Quiet and short: you're in a meeting.");
        if (!test && _s.Faith.Enabled && _s.Faith.Sunnah && Sunnah(p, at) is { Length: > 0 } sunnah) body += " " + sunnah;
        string note = !hasRecording ? L.T("A bell chime plays until you pick an athan recording (tray menu).") : "";

        // Urgent and due at its exact time: shown now (a test replaces the card that is up).
        _attention.Show(new CardRequest
        {
            Key = CardKey,
            Priority = Priority.Urgent,
            Lifetime = CardLifetime,   // the card goes, the athan plays on
            Create = () => new InfoToast(InfoToast.Gold, Title(p, at), body, note, new[] { L.T("Stop athan") }, InfoToast.Crescent),
            Shown = card => card.FormClosed += (_, _) =>
            {
                if (((InfoToast)card).Answer == 0) AthanPlayer.Stop();   // "Stop athan"
                Changed?.Invoke();
            },
        });
    }

    /// <summary>"iftar in 2 h 13 min" while fasting, and the next prayer with the time left ("Dhuhr 11:42 AM (in 1 h 5 min)").</summary>
    public string? Status(Moment m)
    {
        var parts = new List<string>();
        bool iftar = m.Fasting && TodayTimes() is PrayerDay pd && pd.Maghrib > Clock.Now;
        if (iftar) parts.Add(L.F("iftar in {0}", MenuHelpers.Until(TodayTimes()!.Maghrib)));
        if (_s.Prayers.Athan && Next() is var (np, at))
            // While fasting the iftar countdown already says how long until Maghrib.
            parts.Add(iftar && np == Prayer.Maghrib ? $"{Shown(np, at)} {at:t}" : L.F("{0} {1} (in {2})", Shown(np, at), at.ToString("t"), MenuHelpers.Until(at)));
        return parts.Count > 0 ? string.Join("  ·  ", parts) : null;
    }

    /// <summary>The next prayer from now: today's, or tomorrow's Fajr after Isha. Null before a location is known.</summary>
    internal (Prayer Prayer, DateTime At)? NextAny()
    {
        if (Next() is { } today) return today;
        if (_s.Location.Place.Length == 0) return null;
        var tomorrow = Clock.Now.Date.AddDays(1);
        var day = PrayerTimes.Compute(tomorrow, _s.Location.Lat, _s.Location.Lon, TimeZoneInfo.Local.GetUtcOffset(tomorrow), Method);
        return (Prayer.Fajr, day.Fajr);
    }

    /// <summary>
    /// Left-click on the prayer icon: just the next prayer ("Dhuhr in 1 h 13 min", at 11:46 AM) and, while fasting, the
    /// iftar countdown on its own line. All of today's times are in the right-click menu (<see cref="TimesCard"/>).
    /// Null before a location is known (the plain status card shows then).
    /// </summary>
    public CardRequest? StatusCard(Moment m)
    {
        if (NextAny() is not var (p, at)) return null;
        var now = Clock.Now;
        bool soon = at - now <= SoonWindow;
        string place = _s.Location.Place.Split(',')[0];
        string label = Shown(p, at) + (L.Rtl ? "" : "  ·  " + ArabicName(p, at)) + (at.Date > now.Date ? "  ·  " + L.T("tomorrow") : "");
        string extra = "";
        bool extraGold = false;
        if (m.Fasting && TodayTimes() is PrayerDay day && day.Maghrib > now && p != Prayer.Maghrib)
        {
            extra = L.F("Iftar {0} · in {1}", day.Maghrib.ToString("t"), MenuHelpers.Until(day.Maghrib));
            extraGold = true;
        }
        else if (soon) extra = L.T("A good moment to wrap up what you're doing.");
        var lines = soon
            ? new InfoToast.Lines(label, MenuHelpers.Until(at), L.F("at {0} · {1}", at.ToString("t"), place), Extra: extra, BigAccent: true, ExtraAccent: extraGold)
            : new InfoToast.Lines(label, at.ToString("t"), L.F("in {0} · {1}", MenuHelpers.Until(at), place), Extra: extra, ExtraAccent: extraGold);
        return new CardRequest
        {
            Key = "status",
            Priority = Priority.Nudge,
            Create = () => new InfoToast(InfoToast.Gold, lines, new[] { L.T("OK"), L.T("Today's times") }, InfoToast.Crescent),
            Shown = card => card.FormClosed += (_, _) =>
            {
                if (((InfoToast)card).Answer == 1 && TimesCard() is CardRequest times) _attention.Show(times);
            },
        };
    }

    /// <summary>Within this of the prayer, the card leads with the countdown instead of the time.</summary>
    internal static readonly TimeSpan SoonWindow = TimeSpan.FromMinutes(15);

    /// <summary>Right-click → "Show today's prayer times": the day's six times in an aligned table, the next one highlighted.</summary>
    public CardRequest? TimesCard()
    {
        if (TodayTimes() is not PrayerDay d) return null;
        var next = Next()?.Prayer;
        (string, string, bool) Cell(Prayer p) => (Shown(p, d[p]), d[p].ToString("t"), p == next);
        var cells = new[] { Cell(Prayer.Fajr), (L.T("Sunrise"), d.Sunrise.ToString("t"), false), Cell(Prayer.Dhuhr),
            Cell(Prayer.Asr), Cell(Prayer.Maghrib), Cell(Prayer.Isha) };
        return Card(L.T("Today's prayer times"), "", height: 184, cells);
    }

    CardRequest Card(string title, string body, int height, (string, string, bool)[]? table = null) => new()
    {
        Key = "status",
        Priority = Priority.Nudge,
        Create = () => new InfoToast(InfoToast.Gold, title, body, _s.Location.Place.Split(',')[0], new[] { L.T("OK") }, InfoToast.Crescent, height)
        {
            Table = table,
        },
    };

    /// <summary>The prayer half of tray → "Prayer times and azkar" (the azkar coach adds the rest).</summary>
    public void AddMenu(MenuBuilder menu)
    {
        var root = menu.Submenu("prayer", L.T("Prayer times and azkar"), MenuBuilder.Prayer);
        var next = MenuHelpers.Info();
        var showTimes = new ToolStripMenuItem(L.T("Show today's prayer times"), null, (_, _) =>
        {
            if (TimesCard() is CardRequest card) _attention.Show(card);
            else _attention.Notice(L.T("Prayer times and azkar"), L.T("Waiting for your location…"));
        });
        var place = MenuHelpers.Info();
        var times = Enum.GetValues<Prayer>().Select(_ => MenuHelpers.Info()).ToArray();
        var sunrise = MenuHelpers.Info();

        var athanOn = new ToolStripMenuItem(L.T("Athan at prayer time"), null, (_, _) => { _s.Prayers.Athan = !_s.Prayers.Athan; _s.Save(); Changed?.Invoke(); });
        var which = new ToolStripMenuItem(L.T("Athan for"));
        foreach (var p in Enum.GetValues<Prayer>())
        {
            var item = new ToolStripMenuItem(L.T(p.ToString())) { Tag = p };
            item.Click += (_, _) => { _s.Prayers.AthanPrayers ^= 1 << (int)p; _s.Save(); };
            which.DropDownItems.Add(item);
        }
        which.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in which.DropDownItems) i.Checked = (_s.Prayers.AthanPrayers & (1 << (int)(Prayer)i.Tag!)) != 0;
        };

        var method = MenuHelpers.Choice(L.T("Calculation method"), new[] { PrayerTimes.Auto }.Concat(PrayerTimes.Methods.Select(x => x.Name)),
            name => name == PrayerTimes.Auto ? L.T("Automatic (by country)") : L.T(name),
            () => PrayerTimes.Methods.Any(x => x.Name == _s.Prayers.Method) ? _s.Prayers.Method : PrayerTimes.Auto,
            name => { _s.Prayers.Method = name; _s.Save(); Changed?.Invoke(); });

        var file = new ToolStripMenuItem(L.T("Choose athan recording…"), null, (_, _) =>
        {
            using var dlg = new OpenFileDialog
            {
                Title = L.T("Choose your athan recording"),
                Filter = "Audio files|*.mp3;*.wav;*.wma;*.m4a|All files|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            _s.Prayers.AthanFile = dlg.FileName;
            _s.Save();
            Test();
        });
        var chime = new ToolStripMenuItem(L.T("Use the built-in chime instead"), null, (_, _) => { _s.Prayers.AthanFile = ""; _s.Save(); });
        var test = new ToolStripMenuItem(L.T("Test the athan now"), null, (_, _) => Test());
        var stop = new ToolStripMenuItem(L.T("Stop athan"), null, (_, _) => AthanPlayer.Stop());

        // In a meeting: quiet, and only the opening "الله أكبر الله أكبر" (the first few seconds of the recording).
        var inMeeting = new ToolStripMenuItem(L.T("Athan in meetings"));
        var lengths = new[] { 8, 10, 12, 15, 18, 22, 26 }.Select(sec =>
        {
            var i = new ToolStripMenuItem(L.F("First {0} seconds", sec)) { Tag = sec };
            i.Click += (_, _) => { _s.Prayers.MeetingSeconds = sec; _s.Save(); Test(meeting: true); };
            return i;
        }).ToArray();
        var volumes = new[] { 10, 15, 25, 35, 50 }.Select(pct =>
        {
            var i = new ToolStripMenuItem(L.F("Volume {0}%", pct)) { Tag = pct };
            i.Click += (_, _) => { _s.Prayers.MeetingVolume = pct; _s.Save(); Test(meeting: true); };
            return i;
        }).ToArray();
        inMeeting.DropDownItems.Add(MenuHelpers.Info(L.T("Plays the first الله أكبر الله أكبر, quietly")));
        inMeeting.DropDownItems.Add(new ToolStripSeparator());
        inMeeting.DropDownItems.AddRange(lengths);
        inMeeting.DropDownItems.Add(new ToolStripSeparator());
        inMeeting.DropDownItems.AddRange(volumes);
        inMeeting.DropDownItems.Add(new ToolStripSeparator());
        inMeeting.DropDownItems.Add(new ToolStripMenuItem(L.T("Test the meeting athan now"), null, (_, _) => Test(meeting: true)));
        inMeeting.DropDownOpening += (_, _) =>
        {
            foreach (var i in lengths) i.Checked = (int)i.Tag! == _s.Prayers.MeetingSeconds;
            foreach (var i in volumes) i.Checked = (int)i.Tag! == _s.Prayers.MeetingVolume;
        };

        // Heads-up before prayers, and before Jumu'ah on Fridays.
        var headsUp = new ToolStripMenuItem(L.T("Heads-up before prayers"));
        var before = new[] { 0, 5, 10, 15, 20 }.Select(min =>
        {
            var i = new ToolStripMenuItem(min == 0 ? L.T("Off") : L.F("{0} minutes before", min)) { Tag = min };
            i.Click += (_, _) => { _s.Prayers.HeadsUpMinutes = min; _s.Save(); };
            return i;
        }).ToArray();
        var friday = MenuHelpers.Choice(L.T("Before Jumu'ah (Fridays)"), new[] { 0, 20, 30, 45, 60 },
            min => min == 0 ? L.T("Same as other prayers") : L.F("{0} minutes before", min),
            () => _s.Prayers.JumuahHeadsUpMinutes, min => { _s.Prayers.JumuahHeadsUpMinutes = min; _s.Save(); });
        headsUp.DropDownItems.AddRange(before);
        headsUp.DropDownItems.Add(new ToolStripSeparator());
        headsUp.DropDownItems.Add(friday);
        headsUp.DropDownOpening += (_, _) => { foreach (var i in before) i.Checked = (int)i.Tag! == _s.Prayers.HeadsUpMinutes; };

        root.DropDownItems.AddRange(new ToolStripItem[]
        {
            next, showTimes, place, new ToolStripSeparator(),
            times[0], sunrise, times[1], times[2], times[3], times[4], new ToolStripSeparator(),
            stop, athanOn, which, method, file, chime, test, inMeeting, headsUp, new ToolStripSeparator(),
        });
        root.DropDownOpening += (_, _) =>
        {
            var day = TodayTimes();
            var n = Next();
            next.Text = day is null ? L.T("Waiting for your location…") :
                        n is var (np, at) ? L.F("Next: {0} at {1}", L.T(np.ToString()), at.ToString("t")) : L.T("All of today's prayers have passed");
            place.Text = $"{PlaceName} · {L.T(Method.Name)}";
            foreach (var p in Enum.GetValues<Prayer>()) times[(int)p].Text = day is null ? L.T(p.ToString()) : $"{L.T(p.ToString()),-8} {day[p]:t}";
            sunrise.Text = day is null ? L.T("Sunrise") : $"{L.T("Sunrise"),-8} {day.Sunrise:t}";
            athanOn.Checked = _s.Prayers.Athan;
            stop.Visible = AthanPlayer.IsPlaying;
            chime.Enabled = _s.Prayers.AthanFile.Length > 0;
            file.Text = AthanPlayer.FindFile(_s) is string f ? L.F("Athan recording: {0} (change…)", Path.GetFileName(f)) : L.T("Choose athan recording…");
        };
    }
}
