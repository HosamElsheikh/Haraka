namespace Haraka;

/// <summary>Lives in the system tray, counts seated time, and opens the break window.</summary>
public sealed class TrayApp : ApplicationContext
{
    readonly Settings _s = Settings.Load();
    readonly NotifyIcon _tray;
    readonly Icon _icon;
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    readonly ToolStripMenuItem _status = new() { Enabled = false };
    readonly ToolStripMenuItem _pause = new("Pause for 1 hour");
    readonly ToolStripMenuItem _autoStart = new("Start with Windows");
    readonly ToolStripMenuItem _sitMenu = new("Sit interval");
    readonly ToolStripMenuItem _breakMenu = new("Break length");
    readonly ToolStripMenuItem _soundMenu = new("Notification sound");
    readonly ToolStripMenuItem _workEndMenu = new("Workday ends at");
    readonly ToolStripMenuItem _gearMenu = new("My equipment");
    readonly ToolStripMenuItem _levelsMenu = new("My levels");
    readonly ToolStripMenuItem _waterMenu = new("Water reminders");
    readonly ToolStripMenuItem _workStartMenu = new("Workday starts at");
    readonly ToolStripMenuItem _prayerMenu = new("Prayer times and azkar");
    readonly ToolStripMenuItem _routineMenu = new("Daily routine");
    readonly ToolStripMenuItem _weekMenu = new("My week");
    readonly WaterCoach _water;
    readonly PrayerCoach _prayer;
    readonly AzkarCoach _azkar;
    readonly CalendarFeed _calendar;
    readonly DayCoach _day;

    // Worked out once per tick (the water coach and the status line use them too).
    bool _workday = true, _dayClosed, _ramadan, _fasting;
    DateTime _holdBreaksUntil = DateTime.MinValue;   // lunch / after-lunch walk: no break window until then

    InfoToast? _miniToast;         // the "stand up for a minute" card shown instead of an exercise window during a meeting
    DateTime _nextMini = DateTime.MinValue;
    TimeSpan _remaining;
    DateTime _finisherHoldUntil;   // a snoozed end-of-day workout waits until this time
    DateTime _lastBreakEnd = DateTime.MinValue;
    DateTime _lastTick = DateTime.UtcNow;
    DateTime? _pausedUntil;
    bool _away, _warned;
    int _snoozes;
    BreakForm? _break;

    public TrayApp()
    {
        if (!Settings.DisableSaving) AutoStart.MigrateFromStandUp();   // renamed from StandUp: keep starting with Windows
        bool firstRun = !_s.FirstRunDone;
        if (firstRun)
        {
            AutoStart.Set(true);
            _s.FirstRunDone = true;
            _s.Save();
        }

        BuildChoiceMenu(_sitMenu, new[] { 25, 30, 45, 60 }, 30, () => _s.SitMinutes, v => { _s.SitMinutes = v; ResetSitTimer(); });
        BuildChoiceMenu(_breakMenu, new[] { 2, 3, 5 }, 3, () => _s.BreakMinutes, v => _s.BreakMinutes = v);
        _water = new WaterCoach(_s);
        _water.Changed += UpdateStatus;
        _water.Quiet = () => Meetings.InMeeting;   // the water card still appears in a meeting, but without its sound
        _water.Active = () => _workday && !_dayClosed && !_fasting;
        _prayer = new PrayerCoach(_s);
        _prayer.Changed += UpdateStatus;
        _azkar = new AzkarCoach(_s);
        _calendar = new CalendarFeed(_s);
        _day = new DayCoach(_s, _calendar, k => { if (_break == null) StartBreak(k); }, StoodUp,
            span => _holdBreaksUntil = DateTime.Now + span, CloseDay);
        BuildPrayerMenu();
        BuildRoutineMenu();
        BuildWeekMenu();
        BuildWorkStartMenu();
        BuildWorkEndMenu();
        BuildGearMenu();
        BuildLevelsMenu();
        BuildWaterMenu();

        BuildSoundMenu();

        _pause.Click += (_, _) => { if (_pausedUntil is null) Pause(TimeSpan.FromHours(1)); else Resume(); };
        _autoStart.Click += (_, _) => { AutoStart.Set(!AutoStart.IsEnabled); _autoStart.Checked = AutoStart.IsEnabled; };

        var menu = new ContextMenuStrip();
        menu.Items.Add(_status);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Take a break now", null, (_, _) => StartBreak());
        menu.Items.Add("Start the end-of-day workout now", null, (_, _) => StartBreak(BreakKind.Finisher));
        menu.Items.Add(_pause);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_weekMenu);
        menu.Items.Add(_routineMenu);
        menu.Items.Add(_waterMenu);
        menu.Items.Add(_prayerMenu);
        menu.Items.Add(_levelsMenu);
        menu.Items.Add(_gearMenu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_sitMenu);
        menu.Items.Add(_breakMenu);
        menu.Items.Add(_workStartMenu);
        menu.Items.Add(_workEndMenu);
        menu.Items.Add(_soundMenu);
        menu.Items.Add(_autoStart);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        menu.Opening += (_, _) => { UpdateStatus(); _autoStart.Checked = AutoStart.IsEnabled; };

        _icon = AppIcon.Create();
        _tray = new NotifyIcon { Icon = _icon, Visible = true, Text = "Haraka", ContextMenuStrip = menu };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            UpdateStatus();
            _tray.ShowBalloonTip(3000, "Haraka", _status.Text, ToolTipIcon.None);
        };

        ResetSitTimer();
        UpdateStatus();
        _tick.Tick += OnTick;
        _tick.Start();

        if (firstRun)
            _tray.ShowBalloonTip(5000, "Haraka is running",
                $"I'll remind you to move every {_s.SitMinutes} minutes and start with Windows. Right-click the tray icon for options.",
                ToolTipIcon.Info);
    }

    void OnTick(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        var elapsed = now - _lastTick;   // wall-clock based, so timer drift and sleep don't matter
        _lastTick = now;

        // What kind of day it is: workday or day off, closed with "Done for today", Ramadan and fasting.
        var local = DateTime.Now;
        _workday = WorkWeek.IsWorkday(_s, local);
        _dayClosed = _s.DayClosedDate == Today;
        _ramadan = Ramadan.IsRamadan(local, _s.RamadanMode);
        _fasting = _ramadan && Ramadan.Fasting(local, _prayer.TodayTimes());

        // Water reminders run on their own clock; they wait while a break window is open or reminders are paused.
        _water.Tick(busy: _break != null || _pausedUntil != null, Idle.Get());
        _calendar.Tick();

        // Prayer and azkar have their own clocks too. In a meeting (or paused) the athan is quiet and short and azkar wait.
        bool meeting = Meetings.InMeeting;
        bool quiet = meeting || _pausedUntil != null;
        _prayer.Tick(quiet);
        // Azkar also hold back when an exercise break is about to start (e.g. the 4 PM workout): they come after it.
        bool breaksOn = _pausedUntil == null && _workday && !_dayClosed;
        bool breakSoon = breaksOn && (FinisherDue() || _remaining <= TimeSpan.FromMinutes(1));
        _azkar.Tick(busy: _break != null, quiet, Idle.Get(), breakSoon);

        // The rest of the day's routine: lunch, walks, wrap-up, eye rest, desk check, calls, Ramadan.
        _day.Tick(new DayContext(local, _workday, _dayClosed, meeting, Meetings.CameraOn, Meetings.Started,
            _break != null, _pausedUntil != null, Idle.Get(), _remaining, local - _lastBreakEnd, breakSoon,
            _prayer.TodayTimes(), _water.Weather, _ramadan, _water.MlToday, _water.TargetMl));

        if (_break != null) return;

        if (_pausedUntil is DateTime until)
        {
            if (now >= until) Resume(); else UpdateStatus();
            return;
        }

        // Day off, or "Done for today": no exercise reminders (the tray menu's "Take a break now" still works).
        if (!_workday || _dayClosed)
        {
            // No exercise breaks on a day off, so the morning azkar come once you're at the PC instead.
            if (!_workday && Idle.Get() < TimeSpan.FromSeconds(60)) _azkar.OfferMorningOnDayOff();
            UpdateStatus();
            return;
        }

        var awayThreshold = TimeSpan.FromMinutes(_s.AwayResetMinutes);
        if (elapsed > awayThreshold) _away = true; // PC was asleep / locked for a while

        var idle = Idle.Get();
        if (idle >= awayThreshold && !meeting)   // listening in a meeting without typing isn't being away
        {
            _away = true;
            UpdateStatus();
            return;
        }
        if (_away)
        {
            // You were up and away from the desk; that counts as a break.
            _away = false;
            ResetSitTimer();
            UpdateStatus();
            return;
        }

        // Only pop the window while you're actually at the keyboard (in a meeting you're present without typing).
        bool atDesk = idle < TimeSpan.FromSeconds(60) || meeting;

        // The end-of-day workout has a fixed time (30 min before you finish), whatever the sit timer says.
        if (FinisherDue() && atDesk)
        {
            BreakDue(BreakKind.Finisher);
            if (_break != null) return;
        }

        _remaining -= elapsed;

        // Calendar: if a meeting starts before this break would be over, but there's still room for it now, take it now.
        if (!meeting && atDesk && _remaining > TimeSpan.Zero && _remaining <= TimeSpan.FromMinutes(10) && _calendar.Next(local) is BusyBlock nb)
        {
            var untilMeeting = nb.Start - local;
            var breakLength = TimeSpan.FromMinutes(_s.BreakMinutes);
            if (untilMeeting > breakLength + TimeSpan.FromMinutes(1) && untilMeeting < _remaining + breakLength)
            {
                BreakDue(null);
                if (_break != null) return;
            }
        }

        if (!_warned && _remaining > TimeSpan.Zero && _remaining <= TimeSpan.FromMinutes(1) && !meeting)
        {
            _warned = true;
            _tray.ShowBalloonTip(4000, "Break in 1 minute", "Finish your thought, then stand up.", ToolTipIcon.Info);
        }

        if (_remaining <= TimeSpan.Zero && atDesk)
            BreakDue(null);

        UpdateStatus();
    }

    /// <summary>
    /// An exercise break is due. In a Teams meeting you get a small stand-up card instead (no window, no sound), and the
    /// real break waits until the meeting is over, plus a minute to hang up.
    /// </summary>
    void BreakDue(BreakKind? kind)
    {
        if (_azkar.ReaderOpen) return;   // reading the azkar: the break waits until you close the reader
        if (DateTime.Now < _holdBreaksUntil) return;   // at lunch / on the after-lunch walk
        // A prayer within 10 minutes: you'll be up for it anyway, and a break now would just be cut short.
        if (_prayer.PrayerWithin(TimeSpan.FromMinutes(10))) return;
        if (Meetings.InMeeting) ShowMiniStandUp();
        else if (!Meetings.JustEnded) StartBreak(kind);
    }

    void ShowMiniStandUp()
    {
        if (_miniToast is not null || _break != null || DateTime.Now < _nextMini) return;
        string body = Meetings.CameraOn
            ? "You're in a meeting, so no exercise window. If you can, stand, roll your shoulders and take a few slow breaths."
            : "You're in a meeting with your camera off: stand up and stay standing for the rest of the call.";
        _miniToast = new InfoToast(InfoToast.Mint, "Stand up for a minute", body,
            "", new[] { "Done", "Later" }, InfoToast.StandUpArt, autoCloseSeconds: 45);
        _miniToast.FormClosed += (_, _) =>
        {
            int answer = _miniToast!.Answer;
            _miniToast = null;
            if (answer == 0) StoodUp();   // the sit timer starts over; no stand-up card for a full sit interval
            else _nextMini = DateTime.Now.AddMinutes(answer == 1 ? 10 : 15);   // Later: 10 min. Ignored: 15 min.
        };
        _miniToast.Show();
    }

    void StartBreak(BreakKind? kind = null)
    {
        if (_break != null) return;
        _water.Close();   // a water card still on screen gets out of the way (it'll ask again a bit later)
        _miniToast?.Close();
        _day.Close();             // so does a routine card (lunch, eye rest...: each asks again later)
        _azkar.PauseForBreak();   // an azkar card waits and comes back after the break
        var k = kind ?? KindForNow();
        Sounds.Play(SoundCue.BreakStart);
        _break = new BreakForm(_s, canSnooze: _snoozes < _s.MaxSnoozes, k);
        _break.FormClosed += (_, _) =>
        {
            var result = _break!.Result;
            int seconds = _break.ExerciseSeconds;
            _break = null;
            OnBreakEnded(result, k, seconds);
        };
        _break.Show();
        UpdateStatus();
    }

    static int NowMinutes => DateTime.Now.Hour * 60 + DateTime.Now.Minute;
    static string Today => DateTime.Now.ToString("yyyy-MM-dd");

    /// <summary>"2 h 13 min" / "25 min" until a time.</summary>
    static string Until(DateTime t)
    {
        var d = t - DateTime.Now;
        if (d < TimeSpan.Zero) d = TimeSpan.Zero;
        return d.TotalHours >= 1 ? $"{(int)d.TotalHours} h {d.Minutes} min" : $"{Math.Max(1, (int)Math.Ceiling(d.TotalMinutes))} min";
    }

    /// <summary>
    /// Strength peaks in the late afternoon, so the last ~90 minutes of the workday get strength breaks;
    /// the rest of the day gets short, light ones.
    /// </summary>
    BreakKind KindForNow()
    {
        if (_ramadan) return BreakKind.Day;   // fasting: light movement and stretches only (strength moves to after iftar)
        int now = NowMinutes, end = _s.WorkEndMinutes;
        return now >= end - 90 && now < end + 60 ? BreakKind.Strength : BreakKind.Day;
    }

    bool FinisherDue()
    {
        int now = NowMinutes, end = _s.WorkEndMinutes;
        return !_ramadan                                  // in Ramadan the workout is offered after iftar instead
            && _s.FinisherDate != Today
            && now >= end - 30 && now < end + 60          // don't fire at 9 pm if the PC was left on
            && DateTime.Now >= _finisherHoldUntil
            && DateTime.Now - _lastBreakEnd >= TimeSpan.FromMinutes(10);   // not right on top of another break
    }

    void OnBreakEnded(BreakResult result, BreakKind kind, int exerciseSeconds)
    {
        _lastBreakEnd = DateTime.Now;
        var rec = History.Today(_s);
        if (kind == BreakKind.Finisher)
        {
            if (result == BreakResult.Snoozed) _finisherHoldUntil = DateTime.Now.AddMinutes(_s.SnoozeMinutes);
            else { _s.FinisherDate = Today; _s.Save(); }   // done or skipped: don't ask again today
            if (result == BreakResult.Completed) { _water.AfterWorkout(); rec.Workout = true; }
        }
        switch (result)
        {
            case BreakResult.Completed:
                _snoozes = 0;
                RollStatsDay();
                _s.BreaksToday++;
                _s.Save();
                ResetSitTimer();
                rec.Breaks++;
                rec.ExerciseSeconds += exerciseSeconds;
                _day.RestedEyes();
                _azkar.OnBreakCompleted();   // the morning azkar come after the first exercise of the day
                break;
            case BreakResult.Skipped:
                rec.Skipped++;
                _snoozes = 0;
                ResetSitTimer();
                break;
            case BreakResult.Snoozed:
                _snoozes++;
                _remaining = TimeSpan.FromMinutes(_s.SnoozeMinutes);
                _warned = true;
                _lastTick = DateTime.UtcNow;
                break;
            default:
                _snoozes = 0;
                ResetSitTimer();
                break;
        }
        History.Save(force: true);
        UpdateStatus();
    }

    /// <summary>You stood up (stand-up card, standing on a call, a walk): the sit timer starts over, no stand-up card for a while.</summary>
    void StoodUp()
    {
        _snoozes = 0;
        ResetSitTimer();
        _nextMini = DateTime.Now.AddMinutes(_s.SitMinutes);
        _day.RestedEyes();
        History.Today(_s).StandUps++;
        History.Save(force: true);
        UpdateStatus();
    }

    /// <summary>"Done for today": no more exercise, water or routine reminders today (prayer and azkar continue).</summary>
    void CloseDay()
    {
        _s.DayClosedDate = Today;
        _s.Save();
        _dayClosed = true;
        _water.Close();
        _miniToast?.Close();
        History.Today(_s).WaterMl = _water.MlToday;
        History.Save(force: true);
        UpdateStatus();
    }

    void ReopenDay()
    {
        _s.DayClosedDate = "";
        _s.Save();
        _dayClosed = false;
        ResetSitTimer();
        UpdateStatus();
    }

    void ResetSitTimer()
    {
        _remaining = TimeSpan.FromMinutes(_s.SitMinutes);
        _warned = false;
        _lastTick = DateTime.UtcNow;
    }

    void Pause(TimeSpan duration)
    {
        _pausedUntil = DateTime.UtcNow + duration;
        _pause.Text = "Resume reminders";
        UpdateStatus();
    }

    void Resume()
    {
        _pausedUntil = null;
        _pause.Text = "Pause for 1 hour";
        ResetSitTimer();
        UpdateStatus();
    }

    void RollStatsDay()
    {
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (_s.StatsDate == today) return;
        _s.StatsDate = today;
        _s.BreaksToday = 0;
        _s.Save();
    }

    void UpdateStatus()
    {
        RollStatsDay();
        if (_water is not null)
        {
            History.Today(_s).WaterMl = _water.MlToday;
            History.Save();   // at most every few minutes
        }
        string line =
            _break != null ? "On a break" :
            _pausedUntil is DateTime u ? $"Paused until {u.ToLocalTime():t}" :
            !_workday ? "Day off: no break reminders" :
            _dayClosed ? "Done for today" :
            Meetings.InMeeting ? "In a Teams meeting: stand-up cards only" :
            DateTime.Now < _holdBreaksUntil ? $"Lunch / walk: breaks resume at {_holdBreaksUntil:t}" :
            _away ? "Away — timer resets when you're back" :
            $"Next break in {Math.Max(1, (int)Math.Ceiling(_remaining.TotalMinutes))} min";
        _status.Text = $"{line}  ·  {_s.BreaksToday} breaks today" +
                       (_fasting && _prayer is not null && _prayer.TodayTimes() is PrayerDay pd ? $"  ·  iftar in {Until(pd.Maghrib)}" :
                        _water is not null && _s.WaterEnabled ? $"  ·  water {_water.MlToday}/{_water.TargetMl} ml" : "") +
                       (_prayer is not null && _s.AthanEnabled && _prayer.Next() is var (np, at) ? $"  ·  {PrayerCoach.Name(np, at)} {at:t}" : "");
        var tip = $"Haraka — {line}";
        if (_tray != null) _tray.Text = tip.Length > 120 ? tip[..120] : tip;
    }

    void BuildChoiceMenu(ToolStripMenuItem parent, int[] values, int recommended, Func<int> get, Action<int> set)
    {
        foreach (var v in values)
        {
            var item = new ToolStripMenuItem(v == recommended ? $"{v} min (recommended)" : $"{v} min") { Tag = v };
            item.Click += (_, _) => { set(v); _s.Save(); UpdateStatus(); };
            parent.DropDownItems.Add(item);
        }
        parent.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in parent.DropDownItems) i.Checked = (int)i.Tag! == get();
        };
    }

    void BuildWorkEndMenu()
    {
        foreach (var m in new[] { 15 * 60 + 30, 16 * 60, 16 * 60 + 30, 17 * 60, 17 * 60 + 30, 18 * 60 })
        {
            var item = new ToolStripMenuItem(DateTime.Today.AddMinutes(m).ToString("t")) { Tag = m };
            item.Click += (_, _) => { _s.WorkEndMinutes = m; _s.Save(); UpdateStatus(); };
            _workEndMenu.DropDownItems.Add(item);
        }
        _workEndMenu.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in _workEndMenu.DropDownItems) i.Checked = (int)i.Tag! == _s.WorkEndMinutes;
        };
    }

    void BuildWorkStartMenu()
    {
        foreach (var m in new[] { 7 * 60, 7 * 60 + 30, 8 * 60, 8 * 60 + 30, 9 * 60, 9 * 60 + 30, 10 * 60 })
        {
            var item = new ToolStripMenuItem(DateTime.Today.AddMinutes(m).ToString("t")) { Tag = m };
            item.Click += (_, _) => { _s.WorkStartMinutes = m; _s.Save(); UpdateStatus(); };
            _workStartMenu.DropDownItems.Add(item);
        }
        _workStartMenu.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in _workStartMenu.DropDownItems) i.Checked = (int)i.Tag! == _s.WorkStartMinutes;
        };
    }

    void BuildWaterMenu()
    {
        var info = new ToolStripMenuItem { Enabled = false };
        var weather = new ToolStripMenuItem { Enabled = false };
        var drank = new ToolStripMenuItem($"I drank a glass ({Hydration.GlassMl} ml)", null, (_, _) => _water.Log(Hydration.GlassMl));
        var drankHalf = new ToolStripMenuItem("I drank half a glass (125 ml)", null, (_, _) => _water.Log(125));
        var now = new ToolStripMenuItem("Show a water reminder now", null, (_, _) => _water.ShowNow());
        var goal = new ToolStripMenuItem("Daily goal during work");
        foreach (var (ml, label) in new[] { (0, "Automatic (from the weather)"), (1000, "1.0 L"), (1500, "1.5 L"), (2000, "2.0 L") })
        {
            var g = new ToolStripMenuItem(label) { Tag = ml };
            g.Click += (_, _) => { _s.WaterGoalMlOverride = ml; _s.Save(); UpdateStatus(); };
            goal.DropDownItems.Add(g);
        }
        goal.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem g in goal.DropDownItems) g.Checked = (int)g.Tag! == _s.WaterGoalMlOverride;
        };
        var on = new ToolStripMenuItem("Reminders on", null, (_, _) => { _s.WaterEnabled = !_s.WaterEnabled; _s.Save(); UpdateStatus(); });
        var sound = new ToolStripMenuItem("Water sound", null, (_, _) =>
        {
            _s.WaterSound = !_s.WaterSound;
            _s.Save();
            if (_s.WaterSound) Sounds.PlayWater();   // preview
        });
        var city = new ToolStripMenuItem("Set my city…", null, async (_, _) =>
        {
            using var dlg = new CityPrompt(_s.WaterCity);
            if (dlg.ShowDialog() != DialogResult.OK) return;
            _s.WaterCity = dlg.City;
            _s.Save();
            await _water.RefreshWeatherAsync();
            _tray.ShowBalloonTip(4000, "Water reminders", "Weather location: " + _water.LocationNote, ToolTipIcon.Info);
        });
        var credits = new ToolStripMenuItem(WeatherService.Credits) { Enabled = false };

        _waterMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            info, weather, new ToolStripSeparator(), drank, drankHalf, now, new ToolStripSeparator(), on, sound, goal, city,
            new ToolStripSeparator(), credits,
        });
        _waterMenu.DropDownOpening += (_, _) =>
        {
            info.Text = $"Today: {_water.MlToday} of {_water.TargetMl} ml during work" +
                        (_s.WaterGoalMlOverride > 0 ? " (your goal)" : " (from the weather)");
            weather.Text = _water.Weather is WeatherNow w
                ? $"{Math.Round(w.FeelsLikeC)}° feels-like (high {Math.Round(w.TodayMaxFeelsLikeC)}°), {Math.Round(w.HumidityPct)}% humidity · {_water.LocationNote}"
                : "Weather: " + _water.LocationNote;
            on.Checked = _s.WaterEnabled;
            sound.Checked = _s.WaterSound;
        };
    }

    void BuildPrayerMenu()
    {
        var next = new ToolStripMenuItem { Enabled = false };
        var place = new ToolStripMenuItem { Enabled = false };
        var times = Enum.GetValues<Prayer>().Select(_ => new ToolStripMenuItem { Enabled = false }).ToArray();
        var sunrise = new ToolStripMenuItem { Enabled = false };
        var meeting = new ToolStripMenuItem { Enabled = false };

        var athanOn = new ToolStripMenuItem("Athan at prayer time", null, (_, _) => { _s.AthanEnabled = !_s.AthanEnabled; _s.Save(); UpdateStatus(); });
        var which = new ToolStripMenuItem("Athan for");
        foreach (var p in Enum.GetValues<Prayer>())
        {
            var item = new ToolStripMenuItem(p.ToString()) { Tag = p };
            item.Click += (_, _) => { _s.AthanPrayers ^= 1 << (int)p; _s.Save(); };
            which.DropDownItems.Add(item);
        }
        which.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in which.DropDownItems) i.Checked = (_s.AthanPrayers & (1 << (int)(Prayer)i.Tag!)) != 0;
        };

        var method = new ToolStripMenuItem("Calculation method");
        foreach (var name in new[] { PrayerTimes.Auto }.Concat(PrayerTimes.Methods.Select(m => m.Name)))
        {
            var item = new ToolStripMenuItem(name == PrayerTimes.Auto ? "Automatic (by country)" : name) { Tag = name };
            item.Click += (_, _) => { _s.AthanMethod = name; _s.Save(); UpdateStatus(); };
            method.DropDownItems.Add(item);
        }
        method.DropDownOpening += (_, _) =>
        {
            bool known = PrayerTimes.Methods.Any(m => m.Name == _s.AthanMethod);
            foreach (ToolStripMenuItem i in method.DropDownItems)
                i.Checked = (string)i.Tag! == (known ? _s.AthanMethod : PrayerTimes.Auto);
        };

        var file = new ToolStripMenuItem("Choose athan recording…", null, (_, _) =>
        {
            using var dlg = new OpenFileDialog
            {
                Title = "Choose your athan recording",
                Filter = "Audio files|*.mp3;*.wav;*.wma;*.m4a|All files|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            _s.AthanFile = dlg.FileName;
            _s.Save();
            _prayer.Test();
        });
        var chime = new ToolStripMenuItem("Use the built-in chime instead", null, (_, _) => { _s.AthanFile = ""; _s.Save(); });
        var test = new ToolStripMenuItem("Test the athan now", null, (_, _) => _prayer.Test());

        // In a meeting: quiet, and only the opening "الله أكبر الله أكبر" (the first few seconds of the recording).
        var inMeeting = new ToolStripMenuItem("Athan in meetings");
        var lengths = new[] { 8, 10, 12, 15, 18, 22, 26 }.Select(sec =>
        {
            var i = new ToolStripMenuItem($"First {sec} seconds") { Tag = sec };
            i.Click += (_, _) => { _s.AthanMeetingSeconds = sec; _s.Save(); _prayer.Test(meeting: true); };
            return i;
        }).ToArray();
        var volumes = new[] { 10, 15, 25, 35, 50 }.Select(pct =>
        {
            var i = new ToolStripMenuItem($"Volume {pct}%") { Tag = pct };
            i.Click += (_, _) => { _s.AthanMeetingVolume = pct; _s.Save(); _prayer.Test(meeting: true); };
            return i;
        }).ToArray();
        inMeeting.DropDownItems.Add(new ToolStripMenuItem("Plays the first الله أكبر الله أكبر, quietly") { Enabled = false });
        inMeeting.DropDownItems.Add(new ToolStripSeparator());
        inMeeting.DropDownItems.AddRange(lengths);
        inMeeting.DropDownItems.Add(new ToolStripSeparator());
        inMeeting.DropDownItems.AddRange(volumes);
        inMeeting.DropDownItems.Add(new ToolStripSeparator());
        inMeeting.DropDownItems.Add(new ToolStripMenuItem("Test the meeting athan now", null, (_, _) => _prayer.Test(meeting: true)));
        inMeeting.DropDownOpening += (_, _) =>
        {
            foreach (var i in lengths) i.Checked = (int)i.Tag! == _s.AthanMeetingSeconds;
            foreach (var i in volumes) i.Checked = (int)i.Tag! == _s.AthanMeetingVolume;
        };

        var azkarOn = new ToolStripMenuItem("Morning and evening azkar", null, (_, _) => { _s.AzkarEnabled = !_s.AzkarEnabled; _s.Save(); });
        var evening = new ToolStripMenuItem("Evening azkar from");
        foreach (var m in new[] { 15 * 60, 15 * 60 + 30, 16 * 60, 16 * 60 + 30, 17 * 60 })
        {
            var item = new ToolStripMenuItem(DateTime.Today.AddMinutes(m).ToString("t")) { Tag = m };
            item.Click += (_, _) => { _s.AzkarEveningMinutes = m; _s.AzkarEveningDate = ""; _s.Save(); };
            evening.DropDownItems.Add(item);
        }
        evening.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in evening.DropDownItems) i.Checked = (int)i.Tag! == _s.AzkarEveningMinutes;
        };
        var morningNow = new ToolStripMenuItem("Read the morning azkar now", null, (_, _) => _azkar.ShowNow(morning: true));
        var eveningNow = new ToolStripMenuItem("Read the evening azkar now", null, (_, _) => _azkar.ShowNow(morning: false));

        _prayerMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            next, place, new ToolStripSeparator(),
            times[0], sunrise, times[1], times[2], times[3], times[4], new ToolStripSeparator(),
            athanOn, which, method, file, chime, test, inMeeting, HeadsUpMenu(), new ToolStripSeparator(),
            azkarOn, evening, morningNow, eveningNow, new ToolStripSeparator(),
            meeting,
        });
        _prayerMenu.DropDownOpening += (_, _) =>
        {
            var day = _prayer.TodayTimes();
            var n = _prayer.Next();
            next.Text = day is null ? "Waiting for your location…" :
                        n is var (np, at) ? $"Next: {np} at {at:t}" : "All of today's prayers have passed";
            place.Text = $"{_prayer.PlaceName} · {_prayer.Method.Name}";
            foreach (var p in Enum.GetValues<Prayer>()) times[(int)p].Text = day is null ? p.ToString() : $"{p,-8} {day[p]:t}";
            sunrise.Text = day is null ? "Sunrise" : $"Sunrise  {day.Sunrise:t}";
            athanOn.Checked = _s.AthanEnabled;
            azkarOn.Checked = _s.AzkarEnabled;
            chime.Enabled = _s.AthanFile.Length > 0;
            file.Text = AthanPlayer.FindFile(_s) is string f ? $"Athan recording: {Path.GetFileName(f)} (change…)" : "Choose athan recording…";
            meeting.Text = Meetings.InMeeting ? "Teams meeting detected: athan is quiet and short, azkar wait" : "No Teams meeting detected";
        };
    }

    /// <summary>Tray → Prayer times → Heads-up before prayers: how long before (and before Jumu'ah on Fridays).</summary>
    ToolStripMenuItem HeadsUpMenu()
    {
        var root = new ToolStripMenuItem("Heads-up before prayers");
        var before = new[] { 0, 5, 10, 15, 20 }.Select(m =>
        {
            var i = new ToolStripMenuItem(m == 0 ? "Off" : $"{m} minutes before") { Tag = m };
            i.Click += (_, _) => { _s.PrayerHeadsUpMinutes = m; _s.Save(); };
            return i;
        }).ToArray();
        var friday = new ToolStripMenuItem("Before Jumu'ah (Fridays)");
        foreach (var m in new[] { 0, 20, 30, 45, 60 })
        {
            var i = new ToolStripMenuItem(m == 0 ? "Same as other prayers" : $"{m} minutes before") { Tag = m };
            i.Click += (_, _) => { _s.JumuahHeadsUpMinutes = m; _s.Save(); };
            friday.DropDownItems.Add(i);
        }
        friday.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in friday.DropDownItems) i.Checked = (int)i.Tag! == _s.JumuahHeadsUpMinutes;
        };
        root.DropDownItems.AddRange(before);
        root.DropDownItems.Add(new ToolStripSeparator());
        root.DropDownItems.Add(friday);
        root.DropDownOpening += (_, _) => { foreach (var i in before) i.Checked = (int)i.Tag! == _s.PrayerHeadsUpMinutes; };
        return root;
    }

    /// <summary>Tray → Daily routine: workdays, lunch, eye rest, calls, desk check, wrap-up, Ramadan, calendar.</summary>
    void BuildRoutineMenu()
    {
        ToolStripMenuItem Toggle(string text, Func<bool> get, Action<bool> set)
        {
            var i = new ToolStripMenuItem(text);
            i.Click += (_, _) => { set(!get()); _s.Save(); UpdateStatus(); };
            _routineMenu.DropDownOpening += (_, _) => i.Checked = get();
            return i;
        }

        // Workdays
        var days = new ToolStripMenuItem("Workdays");
        var auto = new ToolStripMenuItem("Automatic (from your country)");
        auto.Click += (_, _) => { _s.WorkDays = -1; _s.Save(); UpdateStatus(); };
        days.DropDownItems.Add(auto);
        days.DropDownItems.Add(new ToolStripSeparator());
        var order = new[] { DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };
        foreach (var d in order)
        {
            var i = new ToolStripMenuItem(System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(d)) { Tag = d };
            i.Click += (_, _) => { _s.WorkDays = WorkWeek.Mask(_s) ^ (1 << (int)d); _s.Save(); UpdateStatus(); };
            days.DropDownItems.Add(i);
        }
        days.DropDownOpening += (_, _) =>
        {
            auto.Checked = _s.WorkDays < 0;
            int mask = WorkWeek.Mask(_s);
            foreach (var i in days.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is DayOfWeek d) i.Checked = (mask & (1 << (int)d)) != 0;
        };

        // Lunch
        var lunch = new ToolStripMenuItem("Lunch reminder");
        foreach (var m in new[] { -1, 12 * 60, 12 * 60 + 30, 13 * 60, 13 * 60 + 30, 14 * 60, 14 * 60 + 30, 15 * 60 })
        {
            var i = new ToolStripMenuItem(m < 0 ? "Off" : DateTime.Today.AddMinutes(m).ToString("t")) { Tag = m };
            i.Click += (_, _) => { _s.LunchMinutes = m; _s.Save(); };
            lunch.DropDownItems.Add(i);
        }
        lunch.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in lunch.DropDownItems) i.Checked = (int)i.Tag! == _s.LunchMinutes;
        };

        // Ramadan
        var ramadan = new ToolStripMenuItem("Ramadan mode");
        var ramadanNow = new ToolStripMenuItem { Enabled = false };
        ramadan.DropDownItems.Add(ramadanNow);
        ramadan.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (mode, label) in new[] { ("Auto", "Automatic (Umm al-Qura calendar)"), ("On", "On (e.g. Ramadan started a day earlier here)"), ("Off", "Off") })
        {
            var i = new ToolStripMenuItem(label) { Tag = mode };
            i.Click += (_, _) => { _s.RamadanMode = mode; _s.Save(); UpdateStatus(); };
            ramadan.DropDownItems.Add(i);
        }
        ramadan.DropDownItems.Add(new ToolStripSeparator());
        ramadan.DropDownItems.Add(new ToolStripMenuItem("In Ramadan: no water reminders while fasting, light breaks only,") { Enabled = false });
        ramadan.DropDownItems.Add(new ToolStripMenuItem("the workout after iftar, no lunch reminder") { Enabled = false });
        ramadan.DropDownOpening += (_, _) =>
        {
            ramadanNow.Text = Ramadan.IsRamadan(DateTime.Now, _s.RamadanMode) ? "It's Ramadan: Ramadan mode is on today" : "Not Ramadan today";
            foreach (var i in ramadan.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is string m) i.Checked = m == _s.RamadanMode;
        };

        // Calendar
        var calendar = new ToolStripMenuItem("Calendar (free/busy)");
        var calStatus = new ToolStripMenuItem { Enabled = false };
        var setLink = new ToolStripMenuItem("Set calendar link…", null, async (_, _) =>
        {
            using var dlg = new LinkPrompt(_s.CalendarUrl);
            if (dlg.ShowDialog() != DialogResult.OK) return;
            _s.CalendarUrl = dlg.Link;
            _s.Save();
            await _calendar.RefreshAsync();
            _tray.ShowBalloonTip(4000, "Calendar", _calendar.Status, ToolTipIcon.Info);
        });
        var refresh = new ToolStripMenuItem("Refresh now", null, async (_, _) =>
        {
            await _calendar.RefreshAsync();
            _tray.ShowBalloonTip(4000, "Calendar", _calendar.Status, ToolTipIcon.Info);
        });
        var remove = new ToolStripMenuItem("Remove calendar link", null, async (_, _) =>
        {
            _s.CalendarUrl = "";
            _s.Save();
            await _calendar.RefreshAsync();
        });
        calendar.DropDownItems.AddRange(new ToolStripItem[]
        {
            calStatus, new ToolStripSeparator(), setLink, refresh, remove, new ToolStripSeparator(),
            new ToolStripMenuItem("Only busy times are read: breaks move into the gap before a run of meetings") { Enabled = false },
        });
        calendar.DropDownOpening += (_, _) =>
        {
            calStatus.Text = _calendar.Status;
            refresh.Enabled = remove.Enabled = _calendar.Configured;
        };

        var closeDay = new ToolStripMenuItem("Done for today");
        closeDay.Click += (_, _) => { if (_dayClosed) ReopenDay(); else CloseDay(); };
        _routineMenu.DropDownOpening += (_, _) => closeDay.Text = _dayClosed ? "Resume today's reminders" : "Done for today (stop reminders until tomorrow)";

        _routineMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            days, lunch,
            Toggle("Eye rest every 20 minutes (20-20-20)", () => _s.EyeRest, v => _s.EyeRest = v),
            Toggle("Stand up on audio-only calls", () => _s.StandOnCalls, v => _s.StandOnCalls = v),
            Toggle("Weekly desk check", () => _s.DeskCheck, v => _s.DeskCheck = v),
            Toggle("End-of-day wrap-up", () => _s.WrapUp, v => _s.WrapUp = v),
            new ToolStripSeparator(),
            ramadan, calendar,
            new ToolStripSeparator(),
            closeDay,
        });
    }

    /// <summary>Tray → My week: today, the last 7 days, and the 7 before (so you can see the trend).</summary>
    void BuildWeekMenu()
    {
        var today = new ToolStripMenuItem { Enabled = false };
        var week = new ToolStripMenuItem { Enabled = false };
        var before = new ToolStripMenuItem { Enabled = false };
        _weekMenu.DropDownItems.AddRange(new ToolStripItem[] { today, week, before });
        _weekMenu.DropDownOpening += (_, _) =>
        {
            var r = History.Today(_s);
            today.Text = $"Today: {Math.Round(r.ExerciseSeconds / 60.0)} active min · {r.Breaks} breaks" + (r.Skipped > 0 ? $" ({r.Skipped} skipped)" : "") +
                         $" · {r.StandUps} stand-ups · {r.Walks} walk{(r.Walks == 1 ? "" : "s")}" + (r.Workout ? " · workout done" : "");
            week.Text = "Last 7 days: " + History.Describe(History.Week(_s));
            before.Text = "The 7 days before: " + History.Describe(History.Week(_s, endDaysAgo: 7));
        };
    }

    /// <summary>
    /// Where you are on each progression (set by your "how did it feel?" answers); pick a rung to move there by hand.
    /// Rebuilt every time it opens, so it reflects new equipment and today's ratings.
    /// </summary>
    void BuildLevelsMenu()
    {
        _levelsMenu.DropDownItems.Add(new ToolStripMenuItem("(loading)"));   // so the arrow shows
        _levelsMenu.DropDownOpening += (_, _) =>
        {
            _levelsMenu.DropDownItems.Clear();
            foreach (var l in Ladders.All)
            {
                var cur = Ladders.Current(l, _s);
                if (cur is null) continue;   // needs equipment you haven't ticked
                var st = Ladders.State(l, _s);
                string target = Ladders.Target(l, cur.Value.Ex, st.Dose, Ladders.AtCeiling(l, _s, cur.Value.Index));
                var item = new ToolStripMenuItem($"{l.Family}: {cur.Value.Ex.Name}" + (target.Length > 0 ? $" · {target}" : ""));
                foreach (var (index, ex) in Ladders.Available(l, _s.Gear))
                {
                    var rung = new ToolStripMenuItem($"{index + 1}. {ex.Name}") { Checked = index == cur.Value.Index };
                    rung.Click += (_, _) => { Ladders.SetLevel(l, _s, index); _s.Save(); };
                    item.DropDownItems.Add(rung);
                }
                var locked = l.StepNames.Select((n, i) => (n, i)).Where(x => Ladders.Find(x.n) is Exercise e && (e.Needs & ~_s.Gear) != 0).ToList();
                if (locked.Count > 0)
                {
                    item.DropDownItems.Add(new ToolStripSeparator());
                    foreach (var (n, i) in locked)
                        item.DropDownItems.Add(new ToolStripMenuItem($"{i + 1}. {n} (needs {GearInfo.Describe(Ladders.Find(n)!.Needs & ~_s.Gear)})") { Enabled = false });
                }
                _levelsMenu.DropDownItems.Add(item);
            }
            _levelsMenu.DropDownItems.Add(new ToolStripSeparator());
            _levelsMenu.DropDownItems.Add(new ToolStripMenuItem("Levels change from your answers after each break") { Enabled = false });
        };
    }

    /// <summary>Tick what you own; exercises needing anything unticked are skipped (ladders step around them).</summary>
    void BuildGearMenu()
    {
        foreach (var (gear, name, unlocks) in GearInfo.Items)
        {
            var item = new ToolStripMenuItem(name) { Tag = gear, ToolTipText = "Unlocks: " + unlocks, CheckOnClick = false };
            item.Click += (_, _) =>
            {
                _s.Gear ^= gear;
                _s.Save();
                if (_s.Gear.HasFlag(gear))
                    _tray.ShowBalloonTip(4000, $"{name}: unlocked", "Now in your workouts: " + unlocks + ".", ToolTipIcon.Info);
            };
            _gearMenu.DropDownItems.Add(item);
        }
        _gearMenu.DropDownItems.Add(new ToolStripSeparator());
        _gearMenu.DropDownItems.Add(new ToolStripMenuItem("A door frame is assumed (door-frame rows)") { Enabled = false });
        _gearMenu.DropDownOpening += (_, _) =>
        {
            foreach (var i in _gearMenu.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is Gear g) i.Checked = _s.Gear.HasFlag(g);
        };
        _gearMenu.DropDown.ShowItemToolTips = true;
    }

    void BuildSoundMenu()
    {
        Sounds.Theme = Sounds.Themes.Contains(_s.SoundTheme) ? _s.SoundTheme : Sounds.DefaultTheme;
        foreach (var theme in Sounds.Themes)
        {
            var item = new ToolStripMenuItem(theme == Sounds.DefaultTheme ? $"{theme} (default)" : theme) { Tag = theme };
            item.Click += (_, _) =>
            {
                Sounds.Theme = _s.SoundTheme = theme;
                _s.Save();
                Sounds.Play(SoundCue.BreakStart); // preview the choice
            };
            _soundMenu.DropDownItems.Add(item);
        }
        _soundMenu.DropDownItems.Add(new ToolStripSeparator());
        var preview = new ToolStripMenuItem("Preview all sounds (start, next, switch sides, done)");
        preview.Click += async (_, _) =>
        {
            foreach (var cue in new[] { SoundCue.BreakStart, SoundCue.NextExercise, SoundCue.SwitchSides, SoundCue.BreakEnd })
            {
                Sounds.Play(cue);
                await Task.Delay(1700);
            }
        };
        _soundMenu.DropDownItems.Add(preview);
        _soundMenu.DropDownOpening += (_, _) =>
        {
            foreach (var i in _soundMenu.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is string t) i.Checked = t == Sounds.Theme;
        };
    }

    /// <summary>
    /// Haraka.exe --smoke &lt;file&gt;: builds the real tray app (with your settings, never saving them), runs its once-a-second
    /// logic a few times and opens every menu, writing the status line and menu texts. Catches wiring mistakes the
    /// self-test can't see.
    /// </summary>
    internal List<string> Smoke()
    {
        var lines = new List<string>();
        for (int i = 0; i < 3; i++) OnTick(null, EventArgs.Empty);
        lines.Add("Status: " + _status.Text);
        // WinForms raises DropDownOpening from OnDropDownShow (what happens when you hover a submenu).
        var open = typeof(ToolStripDropDownItem).GetMethod("OnDropDownShow",
                       System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                   ?? throw new InvalidOperationException("OnDropDownShow not found");
        void Walk(ToolStripItemCollection items, string indent)
        {
            foreach (ToolStripItem item in items)
            {
                if (item is ToolStripSeparator) continue;
                if (item is ToolStripDropDownItem dd) open.Invoke(dd, new object[] { EventArgs.Empty });
                lines.Add($"{indent}{(item is ToolStripMenuItem { Checked: true } ? "[x] " : "")}{item.Text}");
                if (item is ToolStripDropDownItem d2 && d2.DropDownItems.Count > 0) Walk(d2.DropDownItems, indent + "    ");
            }
        }
        // The top-level menu's own Opening handler (status line, Start with Windows) first.
        typeof(ToolStripDropDown).GetMethod("OnOpening", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(_tray.ContextMenuStrip!, new object[] { new System.ComponentModel.CancelEventArgs() });
        Walk(_tray.ContextMenuStrip!.Items, "");
        _water.Close(); _prayer.Close(); _azkar.Close(); _day.Close(); _miniToast?.Close();
        return lines;
    }

    protected override void ExitThreadCore()
    {
        _tick.Stop();
        _break?.Close();
        _water.Close();
        _prayer.Close();
        _azkar.Close();
        _day.Close();
        _miniToast?.Close();
        History.Save(force: true);
        _tray.Visible = false;
        _tray.Dispose();
        _icon.Dispose();
        base.ExitThreadCore();
    }
}
