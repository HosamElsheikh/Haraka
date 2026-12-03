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
        string place = s.Location.Place;
        string country = place.Contains(',') ? place[(place.LastIndexOf(',') + 1)..].Trim() : place.Trim();
        if (country.Length > 0) return FriSatCountries.Contains(country) ? SunToThu : MonToFri;
        try { return FriSatRegions.Contains(RegionInfo.CurrentRegion.TwoLetterISORegionName) ? SunToThu : MonToFri; }
        catch { return MonToFri; }
    }

    public static int Mask(Settings s) => s.Workday.Days >= 0 ? s.Workday.Days : Auto(s);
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

    /// <summary>
    /// A day you fast: Ramadan, a day you said "I'm fasting today", or Monday / Thursday if you fast those. Between Fajr
    /// and Maghrib: no water reminders, fewer and lighter breaks, no end-of-day workout, no lunch reminder.
    /// </summary>
    public static bool IsFastDay(Settings s, DateTime day)
    {
        if (IsRamadan(day, s.Routine.RamadanMode)) return true;
        string d = day.ToString("yyyy-MM-dd");
        if (s.State.FastingDate == d) return true;
        if (s.State.FastingDate == "-" + d) return false;   // "not fasting today" on a Monday / Thursday
        return s.Routine.FastMonThu && day.DayOfWeek is DayOfWeek.Monday or DayOfWeek.Thursday;
    }

    /// <summary>Tray → Fasting mode → "I'm fasting today": switches today on or off (a Monday / Thursday too).</summary>
    public static void ToggleToday(Settings s, DateTime day)
    {
        string d = day.ToString("yyyy-MM-dd");
        bool on = IsFastDay(s, day);
        s.State.FastingDate = "";
        if (IsFastDay(s, day) != !on) s.State.FastingDate = on ? "-" + d : d;
    }

    /// <summary>Between Fajr and Maghrib. Without prayer times (no location yet): roughly 4 AM to 6 PM.</summary>
    public static bool Fasting(DateTime now, PrayerDay? prayers) =>
        prayers is not null ? now >= prayers.Fajr && now < prayers.Maghrib : now.Hour >= 4 && now.Hour < 18;
}

/// <summary>
/// The rest of a healthy working-from-home day, around the exercise breaks: lunch away from the desk and a short walk
/// after it, an end-of-day wrap-up (and a nudge if you keep working long after), a 20-20-20 eye rest, a weekly desk
/// check, standing up on audio-only calls, using a gap before a run of meetings for your break, and in Ramadan a
/// gentle rehydration card after iftar and the workout moved to after iftar. Also "Done for today", and the
/// "Daily routine" and "My week" menus. Shows one card at a time; the arbiter decides when each may appear.
/// </summary>
public sealed class DayCoach : IFeature
{
    readonly Settings _s;
    readonly CalendarFeed _calendar;
    readonly Attention _attention;
    readonly IBreaks _breaks;
    readonly WaterCoach _water;
    readonly Action<string, string> _notify;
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

    public event Action? Changed;

    public DayCoach(Settings s, CalendarFeed calendar, Attention attention, IBreaks breaks, WaterCoach water, Action<string, string> notify)
    {
        _s = s; _calendar = calendar; _attention = attention; _breaks = breaks; _water = water; _notify = notify;
        _breaks.Ended += o => { if (o.Result == BreakResult.Completed) RestedEyes(); };
    }

    static string Iso(DateTime d) => $"{ISOWeek.GetYear(d)}-W{ISOWeek.GetWeekOfYear(d):00}";
    static string TodayString => DateTime.Now.ToString("yyyy-MM-dd");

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

    /// <summary>You stood up for a call or a walk: the sit timer starts over and so does the eye-rest clock.</summary>
    void StoodUp()
    {
        _breaks.StoodUp();
        RestedEyes();
    }

    // ---------- "Done for today" ----------

    /// <summary>"Done for today": no more exercise, water or routine reminders today (prayer and azkar continue).</summary>
    public void CloseDay()
    {
        _s.State.DayClosedDate = TodayString;
        _s.Save();
        _attention.ClearNonUrgent();
        History.Today(_s).WaterMl = _water.MlToday;
        History.Save(force: true);
        Changed?.Invoke();
    }

    public void ReopenDay()
    {
        _s.State.DayClosedDate = "";
        _s.Save();
        _breaks.ResetSitTimer();
        Changed?.Invoke();
    }

    // ---------- once a second ----------

    public void Tick(Moment m)
    {
        var now = m.Now;
        RollDay(now);

        // The eye-rest clock counts continuous screen time; looking away from the PC for a minute resets it.
        if (m.Idle >= TimeSpan.FromSeconds(60) || m.BreakOpen) _eyeSince = now;

        if (_card is not null || !m.AtDesk) return;
        int nowMin = m.Minutes;

        // ----- Ramadan (every day) -----
        if (m.Ramadan && m.Prayers is PrayerDay p)
        {
            if (!_iftarWaterShown && now >= p.Maghrib.AddMinutes(20) && now < p.Maghrib.AddHours(3) && _attention.May(Priority.Important, m))
            {
                _iftarWaterShown = true;
                Show(new InfoToast(InfoToast.Gold, L.Rtl ? "بعد الإفطار" : "After iftar  ·  الإفطار",
                    L.T("Rehydrate gradually: a glass or two now, then a glass every hour or so until suhoor, rather than a lot at once."),
                    "", new[] { L.T("OK") }, InfoToast.Crescent, autoCloseSeconds: 60), Priority.Important, _ => { });
                return;
            }
            if (m.Workday && !_iftarWorkoutShown && _s.State.FinisherDate != _day && now >= p.Maghrib.AddMinutes(90) && now < p.Maghrib.AddHours(4)
                && _attention.May(Priority.Important, m))
            {
                _iftarWorkoutShown = true;
                Show(new InfoToast(InfoToast.Mint, L.T("Light workout after iftar?"),
                    L.T("In Ramadan the end-of-day workout moves here, once you've eaten and rested. Go easy: answer \"Hard\" if it is."),
                    "", new[] { L.T("Start"), L.T("Not today") }, InfoToast.StandUpArt, autoCloseSeconds: 90), Priority.Important,
                    a => { if (a == 0) _breaks.Start(BreakKind.Finisher); });
                return;
            }
        }

        if (!m.Workday || m.DayClosed) return;

        // ----- In a meeting: only the "stand while you listen" suggestion -----
        if (m.Meeting)
        {
            if (_s.Routine.StandOnCalls && !m.CameraOn && m.MeetingStarted != _audioCallFor && now - m.MeetingStarted >= TimeSpan.FromMinutes(3)
                && _attention.May(Priority.Ambient, m, meetingCard: true))
            {
                _audioCallFor = m.MeetingStarted;
                Show(new InfoToast(InfoToast.Mint, L.T("Audio-only call: stand up"),
                    L.T("Your camera's off, so nobody sees you: stand or pace while you listen. It's the easiest movement of the day."),
                    "", new[] { L.T("Standing"), L.T("Not now") }, InfoToast.WalkArt, autoCloseSeconds: 45), Priority.Ambient,
                    a => { if (a == 0) StoodUp(); });
            }
            return;
        }

        // ----- A run of meetings coming up: take the break in the gap before it -----
        if (_calendar.Configured && _calendar.Next(now) is BusyBlock next && _attention.May(Priority.Important, m))
        {
            var until = next.Start - now;
            var run = _calendar.RunFrom(next);
            if (until > TimeSpan.FromMinutes(5) && until <= TimeSpan.FromMinutes(15) && run.End - run.Start >= TimeSpan.FromMinutes(60)
                && _breaks.SinceLastBreak >= TimeSpan.FromMinutes(10) && _breaks.Remaining > TimeSpan.FromMinutes(5) && _busyRunFor != run.Start)
            {
                _busyRunFor = run.Start;
                Show(new InfoToast(InfoToast.Mint, L.T("Meetings ahead: move now"),
                    L.F("You're busy from {0} to {1}. Take your break now, while you have the gap?", run.Start.ToString("t"), run.End.ToString("t")),
                    "", new[] { L.T("Break now"), L.T("Skip") }, InfoToast.StandUpArt, autoCloseSeconds: 60), Priority.Important,
                    a => { if (a == 0) _breaks.Start(null); });
                return;
            }
        }

        // ----- End of the workday -----
        if (_s.Routine.WrapUp && !_wrapShown && nowMin >= _s.Workday.EndMinutes && nowMin < _s.Workday.EndMinutes + 240 && _attention.May(Priority.Important, m))
        {
            _wrapShown = true;
            ShowWrapUp(m);
            return;
        }
        if (_s.Routine.WrapUp && _wrapShown && _nextStop is DateTime stopAt && now >= stopAt && _stopNudges < 3 && _attention.May(Priority.Important, m))
        {
            _stopNudges++;
            int over = Math.Max(1, nowMin - _s.Workday.EndMinutes);
            Show(new InfoToast(InfoToast.Dawn, L.T("Still working?"),
                L.F("You're {0} past your end time. Wrap up while you still have energy for the evening; tomorrow's you will thank you.", Duration(over)),
                "", new[] { L.T("Wrapping up"), L.T("15 more min") }, InfoToast.SunsetArt, autoCloseSeconds: 90), Priority.Important,
                a =>
                {
                    if (a == 0) { _nextStop = null; CloseDay(); }
                    else _nextStop = DateTime.Now.AddMinutes(a == 1 ? 15 : 30);
                });
            return;
        }

        // ----- Lunch, and a short walk after it -----
        if (!m.Ramadan && !m.Fasting && _s.Workday.LunchMinutes >= 0 && !_lunchDone && _lunchAsks < 3 && nowMin >= _s.Workday.LunchMinutes && nowMin < _s.Workday.LunchMinutes + 120
            && now >= _lunchNext && _attention.May(Priority.Important, m))
        {
            _lunchAsks++;
            Show(new InfoToast(InfoToast.Dawn, L.T("Lunch time"),
                L.T("Step away from the screen for 20 minutes and eat away from your desk. Reminders pause while you're gone."),
                "", new[] { L.T("Going now"), L.T("In 15 min") }, InfoToast.PlateArt, autoCloseSeconds: 60), Priority.Important,
                a =>
                {
                    if (a == 0)
                    {
                        _lunchDone = true;
                        _lunchStart = DateTime.Now;
                        _breaks.Hold(TimeSpan.FromMinutes(30));
                        History.Today(_s).Lunch = true;
                        History.Save(force: true);
                    }
                    else _lunchNext = DateTime.Now.AddMinutes(15);
                });
            return;
        }
        if (_lunchStart is DateTime ls && !_walkShown && now >= ls.AddMinutes(20) && now < ls.AddMinutes(120) && m.Idle < TimeSpan.FromSeconds(60)
            && _attention.May(Priority.Nudge, m))
        {
            _walkShown = true;
            Show(new InfoToast(InfoToast.Mint, L.T("A walk after lunch"),
                L.T("10 to 15 minutes of walking now blunts the blood-sugar rise after eating. Around the house, the stairs or outside.") + " " + WalkWeather(m),
                "", new[] { L.T("Walking"), L.T("Not today") }, InfoToast.WalkArt, autoCloseSeconds: 90, height: 176), Priority.Nudge,
                a =>
                {
                    if (a != 0) return;
                    _breaks.Hold(TimeSpan.FromMinutes(15));
                    StoodUp();
                    History.Today(_s).Walks++;
                    History.Save(force: true);
                });
            return;
        }

        // ----- Small nudges: only when the corner is clear and no break is about to start -----
        if (_s.Routine.DeskCheck && _s.State.DeskCheckWeek != Iso(now) && now >= _deskNext
            && nowMin >= _s.Workday.StartMinutes + 60 && nowMin < _s.Workday.EndMinutes - 60 && _attention.May(Priority.Ambient, m))
        {
            Show(new InfoToast(InfoToast.Mint, L.T("Weekly desk check"),
                L.T("Top of the screen at eye level, about an arm's length away. Elbows near 90°, wrists straight. Feet flat, lower back supported. Window to the side, not behind the screen."),
                "", new[] { L.T("All good"), L.T("Later") }, InfoToast.MonitorArt, autoCloseSeconds: 90, height: 196), Priority.Ambient,
                a =>
                {
                    if (a == 0) { _s.State.DeskCheckWeek = Iso(DateTime.Now); _s.Save(); }
                    else _deskNext = DateTime.Now.AddHours(a == 1 ? 2 : 1);
                });
            return;
        }

        if (_s.Routine.EyeRest && now - _eyeSince >= EyeInterval && _breaks.Remaining > TimeSpan.FromMinutes(3) && _attention.May(Priority.Ambient, m))
        {
            _eyeSince = now;
            History.Today(_s).EyeRests++;
            Show(new InfoToast(InfoToast.Dawn, L.T("Eye rest  ·  20-20-20"),
                L.T("Look at something about 6 m (20 ft) away for 20 seconds, and blink a few times."),
                "", new[] { L.T("Done") }, InfoToast.EyeArt, autoCloseSeconds: 25), Priority.Ambient, _ => RestedEyes());
        }
    }

    void Show(InfoToast card, Priority priority, Action<int> answered)
    {
        _card = _attention.Track(card, priority);
        card.FormClosed += (_, _) =>
        {
            int a = card.Answer;
            _card = null;
            answered(a);
        };
        card.Show();
    }

    public void Close() => _card?.Close();

    public string? Status(Moment m) => null;

    static string Duration(int minutes) =>
        minutes < 60 ? L.F("{0} min", minutes) : minutes % 60 == 0 ? L.F("{0} h", minutes / 60) : L.F("{0} h {1} min", minutes / 60, minutes % 60);

    /// <summary>A walking tip that fits the weather and the time of day.</summary>
    static string WalkWeather(Moment m)
    {
        if (m.Weather is not WeatherNow w) return "";
        int t = (int)Math.Round(w.FeelsLikeC);
        bool dark = m.Prayers is PrayerDay p && m.Now >= p.Maghrib;
        if (t >= 33) return dark ? L.F("It's {0}° even now: keep it short and drink water.", t) : L.F("It's {0}° out: stay indoors or in the shade.", t);
        if (t <= 8) return L.F("It's {0}° out: dress warm, or walk indoors.", t);
        return L.F("It's {0}° out: nice for a few minutes outside.", t);
    }

    /// <summary>The evening walk suggestion on the wrap-up card.</summary>
    static string EveningWalk(Moment m)
    {
        var sunset = m.Prayers?.Maghrib;
        if (m.Weather is not WeatherNow w) return L.T("End the day with a 20-minute walk.");
        int t = (int)Math.Round(w.FeelsLikeC);
        if (t >= 33) return sunset is DateTime s && m.Now < s ? L.F("{0}° out: walk after sunset ({1}) when it cools.", t, s.ToString("t")) : L.F("{0}° out: an evening walk once it cools.", t);
        if (t <= 8) return L.F("{0}° out: dress warm for a 20-minute walk.", t);
        return L.F("{0}° out: a good time for a 20-minute walk outside.", t);
    }

    void ShowWrapUp(Moment m)
    {
        var rec = History.Today(_s);
        rec.WaterMl = _water.MlToday;
        int active = (int)Math.Round(rec.ExerciseSeconds / 60.0);
        const char nb = ' ';   // keeps a number and its unit on the same line
        static string Keep(string s) => s.Replace(' ', nb);
        var parts = new List<string> { Keep(rec.Breaks == 1 ? L.T("1 break") : L.F("{0} breaks", rec.Breaks)), Keep(L.F("{0} active min", active)) };
        int target = _water.TargetMl;
        if (!m.Ramadan && _s.Water.Enabled && target > 0) parts.Add(L.F("water {0} of {1} L", (rec.WaterMl / 1000.0).ToString("0.0"), Keep((target / 1000.0).ToString("0.0"))));
        parts.Add(rec.Workout ? L.T("workout done") : L.T("no workout"));
        string body = string.Join(" · ", parts) + ".";

        // Last workday of the week: the week in one line.
        if (!WorkWeek.IsWorkday(_s, m.Now.AddDays(1)))
        {
            var w = History.Week(_s);
            body += "\n" + L.F("This week: {0}, {1}, {2}.", Keep(L.F("{0} active min", w.ActiveMinutes)), Keep(L.F("{0} breaks", w.Breaks)),
                Keep(w.Workouts == 1 ? L.T("1 workout") : L.F("{0} workouts", w.Workouts)));
        }
        body += "\n" + EveningWalk(m);

        Show(new InfoToast(InfoToast.Dawn, L.F("Workday done  ·  {0}", L.Day(m.Now.DayOfWeek)), body, "",
            new[] { L.T("Done for today"), L.T("Working late") }, InfoToast.SunsetArt, autoCloseSeconds: 120, height: 214), Priority.Important,
            a =>
            {
                if (a == 0) CloseDay();
                else _nextStop = DateTime.Now.AddMinutes(a == 1 ? 45 : 30);
            });
    }

    // ---------- tray menus: "My week" and "Daily routine" ----------

    public void AddMenu(MenuBuilder menu)
    {
        AddWeekMenu(menu.Submenu("week", L.T("My week"), MenuBuilder.Week));
        AddRoutineMenu(menu.Submenu("routine", L.T("Daily routine"), MenuBuilder.Routine));
    }

    /// <summary>Today, the last 7 days, and the 7 before (so you can see the trend).</summary>
    void AddWeekMenu(ToolStripMenuItem root)
    {
        var today = MenuHelpers.Info();
        var week = MenuHelpers.Info();
        var before = MenuHelpers.Info();
        root.DropDownItems.AddRange(new ToolStripItem[] { today, week, before });
        root.DropDownOpening += (_, _) =>
        {
            var r = History.Today(_s);
            today.Text = L.F("Today: {0} active min · {1} breaks", Math.Round(r.ExerciseSeconds / 60.0), r.Breaks) + (r.Skipped > 0 ? " " + L.F("({0} skipped)", r.Skipped) : "") +
                         " · " + L.F("{0} stand-ups", r.StandUps) + " · " + (r.Walks == 1 ? L.T("1 walk") : L.F("{0} walks", r.Walks)) + (r.Workout ? " · " + L.T("workout done") : "");
            week.Text = L.F("Last 7 days: {0}", History.Describe(History.Week(_s)));
            before.Text = L.F("The 7 days before: {0}", History.Describe(History.Week(_s, endDaysAgo: 7)));
        };
    }

    /// <summary>Workdays, lunch, eye rest, calls, desk check, wrap-up, Ramadan, calendar, "Done for today".</summary>
    void AddRoutineMenu(ToolStripMenuItem root)
    {
        ToolStripMenuItem Toggle(string text, Func<bool> get, Action<bool> set) =>
            MenuHelpers.Toggle(text, get, v => { set(v); _s.Save(); Changed?.Invoke(); }, root);

        // Workdays
        var days = new ToolStripMenuItem(L.T("Workdays"));
        var auto = new ToolStripMenuItem(L.T("Automatic (from your country)"));
        auto.Click += (_, _) => { _s.Workday.Days = -1; _s.Save(); Changed?.Invoke(); };
        days.DropDownItems.Add(auto);
        days.DropDownItems.Add(new ToolStripSeparator());
        foreach (var d in new[] { DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
        {
            var i = new ToolStripMenuItem(L.Day(d)) { Tag = d };
            i.Click += (_, _) => { _s.Workday.Days = WorkWeek.Mask(_s) ^ (1 << (int)d); _s.Save(); Changed?.Invoke(); };
            days.DropDownItems.Add(i);
        }
        days.DropDownOpening += (_, _) =>
        {
            auto.Checked = _s.Workday.Days < 0;
            int mask = WorkWeek.Mask(_s);
            foreach (var i in days.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is DayOfWeek d) i.Checked = (mask & (1 << (int)d)) != 0;
        };

        var lunch = MenuHelpers.Choice(L.T("Lunch reminder"), new[] { -1, 12 * 60, 12 * 60 + 30, 13 * 60, 13 * 60 + 30, 14 * 60, 14 * 60 + 30, 15 * 60 },
            v => v < 0 ? L.T("Off") : MenuHelpers.Clock(v), () => _s.Workday.LunchMinutes, v => { _s.Workday.LunchMinutes = v; _s.Save(); });

        // Ramadan
        var ramadan = new ToolStripMenuItem(L.T("Ramadan mode"));
        var ramadanNow = MenuHelpers.Info();
        ramadan.DropDownItems.Add(ramadanNow);
        ramadan.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (mode, label) in new[] { ("Auto", L.T("Automatic (Umm al-Qura calendar)")), ("On", L.T("On (e.g. Ramadan started a day earlier here)")), ("Off", L.T("Off")) })
        {
            var i = new ToolStripMenuItem(label) { Tag = mode };
            i.Click += (_, _) => { _s.Routine.RamadanMode = mode; _s.Save(); Changed?.Invoke(); };
            ramadan.DropDownItems.Add(i);
        }
        ramadan.DropDownItems.Add(new ToolStripSeparator());
        ramadan.DropDownItems.Add(MenuHelpers.Info(L.T("In Ramadan: no water reminders while fasting, light breaks only,")));
        ramadan.DropDownItems.Add(MenuHelpers.Info(L.T("the workout after iftar, no lunch reminder")));
        ramadan.DropDownOpening += (_, _) =>
        {
            ramadanNow.Text = Ramadan.IsRamadan(DateTime.Now, _s.Routine.RamadanMode) ? L.T("It's Ramadan: Ramadan mode is on today") : L.T("Not Ramadan today");
            foreach (var i in ramadan.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is string md) i.Checked = md == _s.Routine.RamadanMode;
        };

        // Fasting (outside Ramadan too: Monday / Thursday, the white days, making up a day...)
        var fasting = new ToolStripMenuItem(L.T("Fasting mode"));
        var fastToday = new ToolStripMenuItem(L.T("I'm fasting today"), null, (_, _) =>
        {
            Ramadan.ToggleToday(_s, DateTime.Now);
            _s.Save();
            Changed?.Invoke();
        });
        var fastMonThu = new ToolStripMenuItem(L.T("Every Monday and Thursday"), null, (_, _) =>
        {
            _s.Routine.FastMonThu = !_s.Routine.FastMonThu;
            _s.Save();
            Changed?.Invoke();
        });
        fasting.DropDownItems.AddRange(new ToolStripItem[]
        {
            fastToday, fastMonThu, new ToolStripSeparator(),
            MenuHelpers.Info(L.T("From Fajr to Maghrib: no water reminders, breaks half as often")),
            MenuHelpers.Info(L.T("and light ones only, no end-of-day workout, no lunch reminder")),
        });
        fasting.DropDownOpening += (_, _) =>
        {
            fastToday.Checked = Ramadan.IsFastDay(_s, DateTime.Now);
            fastToday.Enabled = !Ramadan.IsRamadan(DateTime.Now, _s.Routine.RamadanMode);   // in Ramadan it's on anyway
            fastMonThu.Checked = _s.Routine.FastMonThu;
        };

        // Calendar
        var calendar = new ToolStripMenuItem(L.T("Calendar (free/busy)"));
        var calStatus = MenuHelpers.Info();
        var setLink = new ToolStripMenuItem(L.T("Set calendar link…"), null, async (_, _) =>
        {
            using var dlg = new LinkPrompt(_s.Routine.CalendarUrl);
            if (dlg.ShowDialog() != DialogResult.OK) return;
            _s.Routine.CalendarUrl = dlg.Link;
            _s.Save();
            await _calendar.RefreshAsync();
            _notify(L.T("Calendar"), _calendar.Status);
        });
        var refresh = new ToolStripMenuItem(L.T("Refresh now"), null, async (_, _) =>
        {
            await _calendar.RefreshAsync();
            _notify(L.T("Calendar"), _calendar.Status);
        });
        var remove = new ToolStripMenuItem(L.T("Remove calendar link"), null, async (_, _) =>
        {
            _s.Routine.CalendarUrl = "";
            _s.Save();
            await _calendar.RefreshAsync();
        });
        calendar.DropDownItems.AddRange(new ToolStripItem[]
        {
            calStatus, new ToolStripSeparator(), setLink, refresh, remove, new ToolStripSeparator(),
            MenuHelpers.Info(L.T("Only busy times are read: breaks move into the gap before a run of meetings")),
        });
        calendar.DropDownOpening += (_, _) =>
        {
            calStatus.Text = _calendar.Status;
            refresh.Enabled = remove.Enabled = _calendar.Configured;
        };

        var closeDay = new ToolStripMenuItem(L.T("Done for today"));
        closeDay.Click += (_, _) => { if (_s.State.DayClosedDate == TodayString) ReopenDay(); else CloseDay(); };
        root.DropDownOpening += (_, _) =>
            closeDay.Text = _s.State.DayClosedDate == TodayString ? L.T("Resume today's reminders") : L.T("Done for today (stop reminders until tomorrow)");

        root.DropDownItems.AddRange(new ToolStripItem[]
        {
            days, lunch,
            Toggle(L.T("Eye rest every 20 minutes (20-20-20)"), () => _s.Routine.EyeRest, v => _s.Routine.EyeRest = v),
            Toggle(L.T("Stand up on audio-only calls"), () => _s.Routine.StandOnCalls, v => _s.Routine.StandOnCalls = v),
            Toggle(L.T("Weekly desk check"), () => _s.Routine.DeskCheck, v => _s.Routine.DeskCheck = v),
            Toggle(L.T("End-of-day wrap-up"), () => _s.Routine.WrapUp, v => _s.Routine.WrapUp = v),
            new ToolStripSeparator(),
            ramadan, fasting, calendar,
            new ToolStripSeparator(),
            closeDay,
        });
    }
}
