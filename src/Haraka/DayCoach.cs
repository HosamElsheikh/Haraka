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
                Show(new InfoToast(InfoToast.Gold, "After iftar  ·  الإفطار",
                    "Rehydrate gradually: a glass or two now, then a glass every hour or so until suhoor, rather than a lot at once.",
                    "", new[] { "OK" }, InfoToast.Crescent, autoCloseSeconds: 60), Priority.Important, _ => { });
                return;
            }
            if (m.Workday && !_iftarWorkoutShown && _s.State.FinisherDate != _day && now >= p.Maghrib.AddMinutes(90) && now < p.Maghrib.AddHours(4)
                && _attention.May(Priority.Important, m))
            {
                _iftarWorkoutShown = true;
                Show(new InfoToast(InfoToast.Mint, "Light workout after iftar?",
                    "In Ramadan the end-of-day workout moves here, once you've eaten and rested. Go easy: answer \"Hard\" if it is.",
                    "", new[] { "Start", "Not today" }, InfoToast.StandUpArt, autoCloseSeconds: 90), Priority.Important,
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
                Show(new InfoToast(InfoToast.Mint, "Audio-only call: stand up",
                    "Your camera's off, so nobody sees you: stand or pace while you listen. It's the easiest movement of the day.",
                    "", new[] { "Standing", "Not now" }, InfoToast.WalkArt, autoCloseSeconds: 45), Priority.Ambient,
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
                Show(new InfoToast(InfoToast.Mint, "Meetings ahead: move now",
                    $"You're busy from {run.Start:t} to {run.End:t}. Take your break now, while you have the gap?",
                    "", new[] { "Break now", "Skip" }, InfoToast.StandUpArt, autoCloseSeconds: 60), Priority.Important,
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
            Show(new InfoToast(InfoToast.Dawn, "Still working?",
                $"You're {Duration(over)} past your end time. Wrap up while you still have energy for the evening; tomorrow's you will thank you.",
                "", new[] { "Wrapping up", "15 more min" }, InfoToast.SunsetArt, autoCloseSeconds: 90), Priority.Important,
                a =>
                {
                    if (a == 0) { _nextStop = null; CloseDay(); }
                    else _nextStop = DateTime.Now.AddMinutes(a == 1 ? 15 : 30);
                });
            return;
        }

        // ----- Lunch, and a short walk after it -----
        if (!m.Ramadan && _s.Workday.LunchMinutes >= 0 && !_lunchDone && _lunchAsks < 3 && nowMin >= _s.Workday.LunchMinutes && nowMin < _s.Workday.LunchMinutes + 120
            && now >= _lunchNext && _attention.May(Priority.Important, m))
        {
            _lunchAsks++;
            Show(new InfoToast(InfoToast.Dawn, "Lunch time",
                "Step away from the screen for 20 minutes and eat away from your desk. Reminders pause while you're gone.",
                "", new[] { "Going now", "In 15 min" }, InfoToast.PlateArt, autoCloseSeconds: 60), Priority.Important,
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
            Show(new InfoToast(InfoToast.Mint, "A walk after lunch",
                "10 to 15 minutes of walking now blunts the blood-sugar rise after eating. Around the house, the stairs or outside. " + WalkWeather(m),
                "", new[] { "Walking", "Not today" }, InfoToast.WalkArt, autoCloseSeconds: 90, height: 176), Priority.Nudge,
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
            Show(new InfoToast(InfoToast.Mint, "Weekly desk check",
                "Top of the screen at eye level, about an arm's length away. Elbows near 90°, wrists straight. Feet flat, lower back supported. " +
                "Window to the side, not behind the screen.",
                "", new[] { "All good", "Later" }, InfoToast.MonitorArt, autoCloseSeconds: 90, height: 196), Priority.Ambient,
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
            Show(new InfoToast(InfoToast.Dawn, "Eye rest  ·  20-20-20",
                "Look at something about 6 m (20 ft) away for 20 seconds, and blink a few times.",
                "", new[] { "Done" }, InfoToast.EyeArt, autoCloseSeconds: 25), Priority.Ambient, _ => RestedEyes());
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
        minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";

    /// <summary>A walking tip that fits the weather and the time of day.</summary>
    static string WalkWeather(Moment m)
    {
        if (m.Weather is not WeatherNow w) return "";
        int t = (int)Math.Round(w.FeelsLikeC);
        bool dark = m.Prayers is PrayerDay p && m.Now >= p.Maghrib;
        if (t >= 33) return dark ? $"It's {t}° even now: keep it short and drink water." : $"It's {t}° out: stay indoors or in the shade.";
        if (t <= 8) return $"It's {t}° out: dress warm, or walk indoors.";
        return $"It's {t}° out: nice for a few minutes outside.";
    }

    /// <summary>The evening walk suggestion on the wrap-up card.</summary>
    static string EveningWalk(Moment m)
    {
        var sunset = m.Prayers?.Maghrib;
        if (m.Weather is not WeatherNow w) return "End the day with a 20-minute walk.";
        int t = (int)Math.Round(w.FeelsLikeC);
        if (t >= 33) return sunset is DateTime s && m.Now < s ? $"{t}° out: walk after sunset ({s:t}) when it cools." : $"{t}° out: an evening walk once it cools.";
        if (t <= 8) return $"{t}° out: dress warm for a 20-minute walk.";
        return $"{t}° out: a good time for a 20-minute walk outside.";
    }

    void ShowWrapUp(Moment m)
    {
        var rec = History.Today(_s);
        rec.WaterMl = _water.MlToday;
        int active = (int)Math.Round(rec.ExerciseSeconds / 60.0);
        const char nb = ' ';   // keeps a number and its unit on the same line
        var parts = new List<string> { $"{rec.Breaks}{nb}break{(rec.Breaks == 1 ? "" : "s")}", $"{active}{nb}active{nb}min" };
        int target = _water.TargetMl;
        if (!m.Ramadan && _s.Water.Enabled && target > 0) parts.Add($"water {rec.WaterMl / 1000.0:0.0}{nb}of{nb}{target / 1000.0:0.0}{nb}L");
        parts.Add(rec.Workout ? "workout done" : "no workout");
        string body = string.Join(" · ", parts) + ".";

        // Last workday of the week: the week in one line.
        if (!WorkWeek.IsWorkday(_s, m.Now.AddDays(1)))
        {
            var w = History.Week(_s);
            body += $"\nThis week: {w.ActiveMinutes}{nb}active{nb}min, {w.Breaks}{nb}breaks, {w.Workouts}{nb}workout{(w.Workouts == 1 ? "" : "s")}.";
        }
        body += "\n" + EveningWalk(m);

        Show(new InfoToast(InfoToast.Dawn, $"Workday done  ·  {m.Now:dddd}", body, "",
            new[] { "Done for today", "Working late" }, InfoToast.SunsetArt, autoCloseSeconds: 120, height: 214), Priority.Important,
            a =>
            {
                if (a == 0) CloseDay();
                else _nextStop = DateTime.Now.AddMinutes(a == 1 ? 45 : 30);
            });
    }

    // ---------- tray menus: "My week" and "Daily routine" ----------

    public void AddMenu(MenuBuilder menu)
    {
        AddWeekMenu(menu.Submenu("week", "My week", MenuBuilder.Week));
        AddRoutineMenu(menu.Submenu("routine", "Daily routine", MenuBuilder.Routine));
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
            today.Text = $"Today: {Math.Round(r.ExerciseSeconds / 60.0)} active min · {r.Breaks} breaks" + (r.Skipped > 0 ? $" ({r.Skipped} skipped)" : "") +
                         $" · {r.StandUps} stand-ups · {r.Walks} walk{(r.Walks == 1 ? "" : "s")}" + (r.Workout ? " · workout done" : "");
            week.Text = "Last 7 days: " + History.Describe(History.Week(_s));
            before.Text = "The 7 days before: " + History.Describe(History.Week(_s, endDaysAgo: 7));
        };
    }

    /// <summary>Workdays, lunch, eye rest, calls, desk check, wrap-up, Ramadan, calendar, "Done for today".</summary>
    void AddRoutineMenu(ToolStripMenuItem root)
    {
        ToolStripMenuItem Toggle(string text, Func<bool> get, Action<bool> set) =>
            MenuHelpers.Toggle(text, get, v => { set(v); _s.Save(); Changed?.Invoke(); }, root);

        // Workdays
        var days = new ToolStripMenuItem("Workdays");
        var auto = new ToolStripMenuItem("Automatic (from your country)");
        auto.Click += (_, _) => { _s.Workday.Days = -1; _s.Save(); Changed?.Invoke(); };
        days.DropDownItems.Add(auto);
        days.DropDownItems.Add(new ToolStripSeparator());
        foreach (var d in new[] { DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
        {
            var i = new ToolStripMenuItem(CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(d)) { Tag = d };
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

        var lunch = MenuHelpers.Choice("Lunch reminder", new[] { -1, 12 * 60, 12 * 60 + 30, 13 * 60, 13 * 60 + 30, 14 * 60, 14 * 60 + 30, 15 * 60 },
            v => v < 0 ? "Off" : MenuHelpers.Clock(v), () => _s.Workday.LunchMinutes, v => { _s.Workday.LunchMinutes = v; _s.Save(); });

        // Ramadan
        var ramadan = new ToolStripMenuItem("Ramadan mode");
        var ramadanNow = MenuHelpers.Info();
        ramadan.DropDownItems.Add(ramadanNow);
        ramadan.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (mode, label) in new[] { ("Auto", "Automatic (Umm al-Qura calendar)"), ("On", "On (e.g. Ramadan started a day earlier here)"), ("Off", "Off") })
        {
            var i = new ToolStripMenuItem(label) { Tag = mode };
            i.Click += (_, _) => { _s.Routine.RamadanMode = mode; _s.Save(); Changed?.Invoke(); };
            ramadan.DropDownItems.Add(i);
        }
        ramadan.DropDownItems.Add(new ToolStripSeparator());
        ramadan.DropDownItems.Add(MenuHelpers.Info("In Ramadan: no water reminders while fasting, light breaks only,"));
        ramadan.DropDownItems.Add(MenuHelpers.Info("the workout after iftar, no lunch reminder"));
        ramadan.DropDownOpening += (_, _) =>
        {
            ramadanNow.Text = Ramadan.IsRamadan(DateTime.Now, _s.Routine.RamadanMode) ? "It's Ramadan: Ramadan mode is on today" : "Not Ramadan today";
            foreach (var i in ramadan.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is string md) i.Checked = md == _s.Routine.RamadanMode;
        };

        // Calendar
        var calendar = new ToolStripMenuItem("Calendar (free/busy)");
        var calStatus = MenuHelpers.Info();
        var setLink = new ToolStripMenuItem("Set calendar link…", null, async (_, _) =>
        {
            using var dlg = new LinkPrompt(_s.Routine.CalendarUrl);
            if (dlg.ShowDialog() != DialogResult.OK) return;
            _s.Routine.CalendarUrl = dlg.Link;
            _s.Save();
            await _calendar.RefreshAsync();
            _notify("Calendar", _calendar.Status);
        });
        var refresh = new ToolStripMenuItem("Refresh now", null, async (_, _) =>
        {
            await _calendar.RefreshAsync();
            _notify("Calendar", _calendar.Status);
        });
        var remove = new ToolStripMenuItem("Remove calendar link", null, async (_, _) =>
        {
            _s.Routine.CalendarUrl = "";
            _s.Save();
            await _calendar.RefreshAsync();
        });
        calendar.DropDownItems.AddRange(new ToolStripItem[]
        {
            calStatus, new ToolStripSeparator(), setLink, refresh, remove, new ToolStripSeparator(),
            MenuHelpers.Info("Only busy times are read: breaks move into the gap before a run of meetings"),
        });
        calendar.DropDownOpening += (_, _) =>
        {
            calStatus.Text = _calendar.Status;
            refresh.Enabled = remove.Enabled = _calendar.Configured;
        };

        var closeDay = new ToolStripMenuItem("Done for today");
        closeDay.Click += (_, _) => { if (_s.State.DayClosedDate == TodayString) ReopenDay(); else CloseDay(); };
        root.DropDownOpening += (_, _) =>
            closeDay.Text = _s.State.DayClosedDate == TodayString ? "Resume today's reminders" : "Done for today (stop reminders until tomorrow)";

        root.DropDownItems.AddRange(new ToolStripItem[]
        {
            days, lunch,
            Toggle("Eye rest every 20 minutes (20-20-20)", () => _s.Routine.EyeRest, v => _s.Routine.EyeRest = v),
            Toggle("Stand up on audio-only calls", () => _s.Routine.StandOnCalls, v => _s.Routine.StandOnCalls = v),
            Toggle("Weekly desk check", () => _s.Routine.DeskCheck, v => _s.Routine.DeskCheck = v),
            Toggle("End-of-day wrap-up", () => _s.Routine.WrapUp, v => _s.Routine.WrapUp = v),
            new ToolStripSeparator(),
            ramadan, calendar,
            new ToolStripSeparator(),
            closeDay,
        });
    }
}
