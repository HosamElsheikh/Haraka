using System.Globalization;

namespace Haraka;

/// <summary>Which days are workdays: your choice in the tray menu, or automatic from your country.</summary>
public static class WorkWeek
{
    public const int SunToThu = 0b0011111;   // bit per DayOfWeek, Sunday = bit 0
    public const int MonToFri = 0b0111110;

    // Countries whose weekend is Friday + Saturday.
    static readonly string[] FriSatCountries =
        { "Egypt", "Saudi Arabia", "Kuwait", "Qatar", "Bahrain", "Oman", "Jordan", "Iraq", "Yemen", "Algeria", "Libya", "Syria", "Israel", "Palestine", "Sudan" };
    static readonly string[] FriSatRegions = { "EG", "SA", "KW", "QA", "BH", "OM", "JO", "IQ", "YE", "DZ", "LY", "SY", "IL", "PS", "SD" };

    /// <summary>From the country of your location (or, until that's known, Windows' region setting).</summary>
    public static int Auto(Settings s)
    {
        string place = s.WaterPlace;
        string country = place.Contains(',') ? place[(place.LastIndexOf(',') + 1)..].Trim() : place.Trim();
        if (country.Length > 0) return FriSatCountries.Contains(country) ? SunToThu : MonToFri;
        try { return FriSatRegions.Contains(RegionInfo.CurrentRegion.TwoLetterISORegionName) ? SunToThu : MonToFri; }
        catch { return MonToFri; }
    }

    public static int Mask(Settings s) => s.WorkDays >= 0 ? s.WorkDays : Auto(s);
    public static bool IsWorkday(Settings s, DateTime day) => (Mask(s) & (1 << (int)day.DayOfWeek)) != 0;
}

/// <summary>Ramadan: from the Umm al-Qura calendar (Automatic), or switched on / off by hand for local moon sighting.</summary>
public static class Ramadan
{
    static readonly UmAlQuraCalendar Hijri = new();

    public static bool IsRamadan(DateTime day, string mode)
    {
        if (mode == "On") return true;
        if (mode == "Off") return false;
        try { return Hijri.GetMonth(day) == 9; }
        catch (ArgumentOutOfRangeException) { return false; }   // outside the calendar's range (before 1900 / after 2077)
    }

    /// <summary>Between Fajr and Maghrib. Without prayer times (no location yet): roughly 4 AM to 6 PM.</summary>
    public static bool Fasting(DateTime now, PrayerDay? prayers) =>
        prayers is not null ? now >= prayers.Fajr && now < prayers.Maghrib : now.Hour >= 4 && now.Hour < 18;
}

/// <summary>Everything the day coach needs to know, gathered by the tray app once per second.</summary>
public sealed record DayContext(
    DateTime Now, bool Workday, bool DayClosed, bool Meeting, bool CameraOn, DateTime MeetingStarted,
    bool OnBreak, bool Paused, TimeSpan Idle, TimeSpan Remaining, TimeSpan SinceLastBreak, bool BreakSoon,
    PrayerDay? Prayers, WeatherNow? Weather, bool Ramadan, int WaterMl, int WaterTargetMl);

/// <summary>
/// The rest of a healthy working-from-home day, around the exercise breaks: lunch away from the desk and a short walk
/// after it, an end-of-day wrap-up (and a nudge if you keep working long after), a 20-20-20 eye rest, a weekly desk
/// check, standing up on audio-only calls, using a gap before a run of meetings for your break, and in Ramadan a
/// gentle rehydration card after iftar and the workout moved to after iftar.
/// Shows one card at a time, never during a break, and the small nudges only when no other card is on screen.
/// </summary>
public sealed class DayCoach
{
    readonly Settings _s;
    readonly CalendarFeed _calendar;
    readonly Action<BreakKind?> _startBreak;
    readonly Action _stoodUp;
    readonly Action<TimeSpan> _holdBreaks;
    readonly Action _closeDay;
    InfoToast? _card;

    // Per-day state (reset at midnight).
    string _day = "";
    int _lunchAsks, _stopNudges;
    bool _lunchDone, _walkShown, _wrapShown, _iftarWaterShown, _iftarWorkoutShown;
    DateTime _lunchNext = DateTime.MinValue, _deskNext = DateTime.MinValue;
    DateTime? _lunchStart, _nextStop;
    DateTime _audioCallFor = DateTime.MinValue, _busyRunFor = DateTime.MinValue;
    DateTime _eyeSince = DateTime.Now;

    static readonly TimeSpan EyeInterval = TimeSpan.FromMinutes(20);

    public DayCoach(Settings s, CalendarFeed calendar, Action<BreakKind?> startBreak, Action stoodUp, Action<TimeSpan> holdBreaks, Action closeDay)
    {
        _s = s; _calendar = calendar; _startBreak = startBreak; _stoodUp = stoodUp; _holdBreaks = holdBreaks; _closeDay = closeDay;
    }

    public bool CardOpen => _card is not null;

    static string Iso(DateTime d) => $"{ISOWeek.GetYear(d)}-W{ISOWeek.GetWeekOfYear(d):00}";

    void RollDay(DateTime now)
    {
        string today = now.ToString("yyyy-MM-dd");
        if (_day == today) return;
        _day = today;
        _lunchAsks = _stopNudges = 0;
        _lunchDone = _walkShown = _wrapShown = _iftarWaterShown = _iftarWorkoutShown = false;
        _lunchNext = _deskNext = DateTime.MinValue;
        _lunchStart = _nextStop = null;
    }

    /// <summary>A break (or a stand-up) just happened: the eye-rest clock starts over.</summary>
    public void RestedEyes() => _eyeSince = DateTime.Now;

    public void Tick(DayContext c)
    {
        var now = c.Now;
        RollDay(now);

        // The eye-rest clock counts continuous screen time; looking away from the PC for a minute resets it.
        if (c.Idle >= TimeSpan.FromSeconds(60) || c.OnBreak) _eyeSince = now;

        if (_card is not null || c.OnBreak || c.Paused) return;
        bool atDesk = c.Idle < TimeSpan.FromSeconds(60) || c.Meeting;
        if (!atDesk) return;
        int nowMin = now.Hour * 60 + now.Minute;
        bool cornerFree = ToastStack.Count == 0;

        // ----- Ramadan (every day) -----
        if (c.Ramadan && c.Prayers is PrayerDay p && !c.Meeting)
        {
            if (!_iftarWaterShown && now >= p.Maghrib.AddMinutes(20) && now < p.Maghrib.AddHours(3))
            {
                _iftarWaterShown = true;
                Show(new InfoToast(InfoToast.Gold, "After iftar  ·  الإفطار",
                    "Rehydrate gradually: a glass or two now, then a glass every hour or so until suhoor, rather than a lot at once.",
                    "", new[] { "OK" }, InfoToast.Crescent, autoCloseSeconds: 60), _ => { });
                return;
            }
            if (c.Workday && !_iftarWorkoutShown && _s.FinisherDate != _day && now >= p.Maghrib.AddMinutes(90) && now < p.Maghrib.AddHours(4) && !c.BreakSoon)
            {
                _iftarWorkoutShown = true;
                Show(new InfoToast(InfoToast.Mint, "Light workout after iftar?",
                    "In Ramadan the end-of-day workout moves here, once you've eaten and rested. Go easy: answer \"Hard\" if it is.",
                    "", new[] { "Start", "Not today" }, InfoToast.StandUpArt, autoCloseSeconds: 90),
                    a => { if (a == 0) _startBreak(BreakKind.Finisher); });
                return;
            }
        }

        if (!c.Workday || c.DayClosed) return;

        // ----- In a meeting: only the "stand while you listen" suggestion -----
        if (c.Meeting)
        {
            if (_s.StandOnCalls && !c.CameraOn && c.MeetingStarted != _audioCallFor && now - c.MeetingStarted >= TimeSpan.FromMinutes(3) && cornerFree)
            {
                _audioCallFor = c.MeetingStarted;
                Show(new InfoToast(InfoToast.Mint, "Audio-only call: stand up",
                    "Your camera's off, so nobody sees you: stand or pace while you listen. It's the easiest movement of the day.",
                    "", new[] { "Standing", "Not now" }, InfoToast.WalkArt, autoCloseSeconds: 45),
                    a => { if (a == 0) _stoodUp(); });
            }
            return;
        }

        // ----- A run of meetings coming up: take the break in the gap before it -----
        if (_calendar.Configured && _calendar.Next(now) is BusyBlock next && !c.BreakSoon)
        {
            var until = next.Start - now;
            var run = _calendar.RunFrom(next);
            if (until > TimeSpan.FromMinutes(5) && until <= TimeSpan.FromMinutes(15) && run.End - run.Start >= TimeSpan.FromMinutes(60)
                && c.SinceLastBreak >= TimeSpan.FromMinutes(10) && c.Remaining > TimeSpan.FromMinutes(5) && _busyRunFor != run.Start)
            {
                _busyRunFor = run.Start;
                Show(new InfoToast(InfoToast.Mint, "Meetings ahead: move now",
                    $"You're busy from {run.Start:t} to {run.End:t}. Take your break now, while you have the gap?",
                    "", new[] { "Break now", "Skip" }, InfoToast.StandUpArt, autoCloseSeconds: 60),
                    a => { if (a == 0) _startBreak(null); });
                return;
            }
        }

        // ----- End of the workday -----
        if (_s.WrapUp && !_wrapShown && nowMin >= _s.WorkEndMinutes && nowMin < _s.WorkEndMinutes + 240 && !c.BreakSoon)
        {
            _wrapShown = true;
            ShowWrapUp(c);
            return;
        }
        if (_s.WrapUp && _wrapShown && _nextStop is DateTime stopAt && now >= stopAt && _stopNudges < 3)
        {
            _stopNudges++;
            int over = Math.Max(1, nowMin - _s.WorkEndMinutes);
            Show(new InfoToast(InfoToast.Dawn, "Still working?",
                $"You're {Duration(over)} past your end time. Wrap up while you still have energy for the evening; tomorrow's you will thank you.",
                "", new[] { "Wrapping up", "15 more min" }, InfoToast.SunsetArt, autoCloseSeconds: 90),
                a =>
                {
                    if (a == 0) { _nextStop = null; _closeDay(); }
                    else _nextStop = DateTime.Now.AddMinutes(a == 1 ? 15 : 30);
                });
            return;
        }

        // ----- Lunch, and a short walk after it -----
        if (!c.Ramadan && _s.LunchMinutes >= 0 && !_lunchDone && _lunchAsks < 3 && nowMin >= _s.LunchMinutes && nowMin < _s.LunchMinutes + 120
            && now >= _lunchNext && !c.BreakSoon)
        {
            _lunchAsks++;
            Show(new InfoToast(InfoToast.Dawn, "Lunch time",
                "Step away from the screen for 20 minutes and eat away from your desk. Reminders pause while you're gone.",
                "", new[] { "Going now", "In 15 min" }, InfoToast.PlateArt, autoCloseSeconds: 60),
                a =>
                {
                    if (a == 0)
                    {
                        _lunchDone = true;
                        _lunchStart = DateTime.Now;
                        _holdBreaks(TimeSpan.FromMinutes(30));
                        History.Today(_s).Lunch = true;
                        History.Save(force: true);
                    }
                    else _lunchNext = DateTime.Now.AddMinutes(15);
                });
            return;
        }
        if (_lunchStart is DateTime ls && !_walkShown && now >= ls.AddMinutes(20) && now < ls.AddMinutes(120) && c.Idle < TimeSpan.FromSeconds(60))
        {
            _walkShown = true;
            Show(new InfoToast(InfoToast.Mint, "A walk after lunch",
                "10 to 15 minutes of walking now blunts the blood-sugar rise after eating. Around the house, the stairs or outside. " + WalkWeather(c),
                "", new[] { "Walking", "Not today" }, InfoToast.WalkArt, autoCloseSeconds: 90, height: 176),
                a =>
                {
                    if (a != 0) return;
                    _holdBreaks(TimeSpan.FromMinutes(15));
                    _stoodUp();
                    History.Today(_s).Walks++;
                    History.Save(force: true);
                });
            return;
        }

        // ----- Small nudges: only when the corner is clear and no break is about to start -----
        if (!cornerFree || c.BreakSoon) return;

        if (_s.DeskCheck && _s.DeskCheckWeek != Iso(now) && now >= _deskNext
            && nowMin >= _s.WorkStartMinutes + 60 && nowMin < _s.WorkEndMinutes - 60)
        {
            Show(new InfoToast(InfoToast.Mint, "Weekly desk check",
                "Top of the screen at eye level, about an arm's length away. Elbows near 90°, wrists straight. Feet flat, lower back supported. " +
                "Window to the side, not behind the screen.",
                "", new[] { "All good", "Later" }, InfoToast.MonitorArt, autoCloseSeconds: 90, height: 196),
                a =>
                {
                    if (a == 0) { _s.DeskCheckWeek = Iso(DateTime.Now); _s.Save(); }
                    else _deskNext = DateTime.Now.AddHours(a == 1 ? 2 : 1);
                });
            return;
        }

        if (_s.EyeRest && now - _eyeSince >= EyeInterval && c.Remaining > TimeSpan.FromMinutes(3))
        {
            _eyeSince = now;
            History.Today(_s).EyeRests++;
            Show(new InfoToast(InfoToast.Dawn, "Eye rest  ·  20-20-20",
                "Look at something about 6 m (20 ft) away for 20 seconds, and blink a few times.",
                "", new[] { "Done" }, InfoToast.EyeArt, autoCloseSeconds: 25), _ => RestedEyes());
        }
    }

    void Show(InfoToast card, Action<int> answered)
    {
        _card = card;
        card.FormClosed += (_, _) =>
        {
            int a = card.Answer;
            _card = null;
            answered(a);
        };
        card.Show();
    }

    public void Close() => _card?.Close();

    static string Duration(int minutes) =>
        minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";

    /// <summary>A walking tip that fits the weather and the time of day.</summary>
    static string WalkWeather(DayContext c)
    {
        if (c.Weather is not WeatherNow w) return "";
        int t = (int)Math.Round(w.FeelsLikeC);
        bool dark = c.Prayers is PrayerDay p && c.Now >= p.Maghrib;
        if (t >= 33) return dark ? $"It's {t}° even now: keep it short and drink water." : $"It's {t}° out: stay indoors or in the shade.";
        if (t <= 8) return $"It's {t}° out: dress warm, or walk indoors.";
        return $"It's {t}° out: nice for a few minutes outside.";
    }

    /// <summary>The evening walk suggestion on the wrap-up card.</summary>
    static string EveningWalk(DayContext c)
    {
        var sunset = c.Prayers?.Maghrib;
        if (c.Weather is not WeatherNow w) return "End the day with a 20-minute walk.";
        int t = (int)Math.Round(w.FeelsLikeC);
        if (t >= 33) return sunset is DateTime s && c.Now < s ? $"{t}° out: walk after sunset ({s:t}) when it cools." : $"{t}° out: an evening walk once it cools.";
        if (t <= 8) return $"{t}° out: dress warm for a 20-minute walk.";
        return $"{t}° out: a good time for a 20-minute walk outside.";
    }

    void ShowWrapUp(DayContext c)
    {
        var rec = History.Today(_s);
        rec.WaterMl = c.WaterMl;
        int active = (int)Math.Round(rec.ExerciseSeconds / 60.0);
        const char nb = ' ';   // keeps a number and its unit on the same line
        var parts = new List<string> { $"{rec.Breaks}{nb}break{(rec.Breaks == 1 ? "" : "s")}", $"{active}{nb}active{nb}min" };
        if (!c.Ramadan && _s.WaterEnabled && c.WaterTargetMl > 0) parts.Add($"water {c.WaterMl / 1000.0:0.0}{nb}of{nb}{c.WaterTargetMl / 1000.0:0.0}{nb}L");
        parts.Add(rec.Workout ? "workout done" : "no workout");
        string body = string.Join(" · ", parts) + ".";

        // Last workday of the week: the week in one line.
        if (!WorkWeek.IsWorkday(_s, c.Now.AddDays(1)))
        {
            var w = History.Week(_s);
            body += $"\nThis week: {w.ActiveMinutes}{nb}active{nb}min, {w.Breaks}{nb}breaks, {w.Workouts}{nb}workout{(w.Workouts == 1 ? "" : "s")}.";
        }
        body += "\n" + EveningWalk(c);

        Show(new InfoToast(InfoToast.Dawn, $"Workday done  ·  {c.Now:dddd}", body, "",
            new[] { "Done for today", "Working late" }, InfoToast.SunsetArt, autoCloseSeconds: 120, height: 214),
            a =>
            {
                if (a == 0) _closeDay();
                else _nextStop = DateTime.Now.AddMinutes(a == 1 ? 45 : 30);
            });
    }
}
