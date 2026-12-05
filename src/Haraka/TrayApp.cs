namespace Haraka;

/// <summary>
/// Lives in the system tray as three icons: workouts (the logo), water, and prayer and azkar, each with its own menu
/// and status; pause, the app settings and Exit are in all three. Once a second it works out the shared picture of "now" (<see cref="Moment"/>) and lets
/// each feature act on it; the features bring their own menus and status. What may appear on screen, and when, is
/// decided in one place: <see cref="Attention"/>. App-wide settings (pause, workday hours, sounds, start with Windows)
/// live here.
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    readonly Settings _s = Settings.Load();
    readonly NotifyIcon _tray;                 // workouts: the main icon (notifications come from it)
    readonly NotifyIcon _waterTray, _prayerTray;
    readonly Icon[] _icons;
    readonly List<ToolStripMenuItem> _pauseItems = new(), _autoStartItems = new();
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    readonly ToolStripMenuItem _status = new() { Enabled = false };

    readonly Attention _attention = new();
    readonly CalendarFeed _calendar;
    readonly BreakCoach _breaks;
    readonly WaterCoach _water;
    readonly PrayerCoach _prayer;
    readonly AzkarCoach _azkar;
    readonly DayCoach _day;
    readonly GameCoach _games;
    readonly Updater _updater;
    readonly List<ToolStripMenuItem> _updateItems = new();
    readonly IFeature[] _tickOrder;     // water, prayer, azkar, the daily routine, then the breaks
    readonly IFeature[] _statusOrder;   // "… breaks today · water … · iftar … · Dhuhr …"

    DateTime? _pausedUntil;
    string? _exitReason;   // for haraka.log
    Moment? _last;

    public TrayApp()
    {
        L.Init(_s.App.Language);
        if (!Settings.DisableSaving) AutoStart.MigrateFromStandUp();   // renamed from StandUp: keep starting with Windows
        bool firstRun = !_s.App.FirstRunDone;
        if (firstRun)
        {
            AutoStart.Set(true);
            _s.App.FirstRunDone = true;
            _s.Save();
        }
        Sounds.Theme = Sounds.Themes.Contains(_s.App.SoundTheme) ? _s.App.SoundTheme : Sounds.DefaultTheme;

        // Created prayer → water → workouts, so Windows shows them in that order with the logo nearest the clock.
        _icons = new[] { AppIcon.Create(32, AppIcon.Kind.Prayer), AppIcon.Create(32, AppIcon.Kind.Water), AppIcon.Create(32, AppIcon.Kind.Workouts) };
        _prayerTray = new NotifyIcon { Icon = _icons[0], Visible = true, Text = "Haraka" };
        _waterTray = new NotifyIcon { Icon = _icons[1], Visible = true, Text = "Haraka" };
        _tray = new NotifyIcon { Icon = _icons[2], Visible = true, Text = "Haraka" };
        _updater = new Updater(Notify, exe => RestartInto(exe, "updating to a new version", "--updated"));
        Updater.CleanUp();
        if (Updater.InstalledExe is string installed) AutoStart.PointAt(installed);   // start with Windows = the copy that updates

        // ---- the features ----
        _calendar = new CalendarFeed(_s);
        _prayer = new PrayerCoach(_s, _attention);
        _breaks = new BreakCoach(_s, _attention, _calendar, _prayer.PrayerWithin, Notify);
        _water = new WaterCoach(_s, _attention, Notify);
        _azkar = new AzkarCoach(_s, _attention);
        _day = new DayCoach(_s, _calendar, _attention, _breaks, _water, Notify);
        _games = new GameCoach(_s, _attention, _breaks, _breaks, _azkar);
        _tickOrder = new IFeature[] { _water, _prayer, _azkar, _day, _games, _breaks };
        _statusOrder = new IFeature[] { _games, _breaks };

        // What a finished break means for the others.
        _breaks.Ended += o =>
        {
            if (o.Kind == BreakKind.Finisher && o.Result == BreakResult.Completed) _water.AfterWorkout();
        };
        _breaks.Changed += UpdateStatus;
        _water.Changed += UpdateStatus;
        _prayer.Changed += UpdateStatus;
        _day.Changed += UpdateStatus;
        _games.Changed += UpdateStatus;

        // ---- the tray menus: workouts, water, prayer and azkar ----
        var menu = new MenuBuilder();
        menu.Add(MenuBuilder.Status, _status);
        menu.Separator(MenuBuilder.Status);
        foreach (var f in new IFeature[] { _breaks, _day, _games }) f.AddMenu(menu);
        menu.Separator(MenuBuilder.Gear);
        menu.Add(MenuBuilder.Schedule, MenuHelpers.Choice(L.T("Workday starts at"), new[] { 7 * 60, 7 * 60 + 30, 8 * 60, 8 * 60 + 30, 9 * 60, 9 * 60 + 30, 10 * 60 },
            MenuHelpers.Clock, () => _s.Workday.StartMinutes, v => { _s.Workday.StartMinutes = v; _s.Save(); UpdateStatus(); }));
        menu.Add(MenuBuilder.Schedule, MenuHelpers.Choice(L.T("Workday ends at"), new[] { 15 * 60 + 30, 16 * 60, 16 * 60 + 30, 17 * 60, 17 * 60 + 30, 18 * 60 },
            MenuHelpers.Clock, () => _s.Workday.EndMinutes, v => { _s.Workday.EndMinutes = v; _s.Save(); UpdateStatus(); }));
        AddShared(menu);

        var waterMenu = new MenuBuilder();
        _water.AddMenu(waterMenu);
        AddShared(waterMenu);

        var prayerMenu = new MenuBuilder();
        _prayer.AddMenu(prayerMenu);
        _azkar.AddMenu(prayerMenu);
        AddShared(prayerMenu);

        Hook(_tray, menu.Build().ToList(), null, () => _status.Text);
        Hook(_waterTray, waterMenu.BuildFlat("water", out var waterOpening), waterOpening, () => WaterLine);
        Hook(_prayerTray, prayerMenu.BuildFlat("prayer", out var prayerOpening), prayerOpening, () => PrayerLine);

        UpdateStatus();
        _tick.Tick += (_, _) => Tick();
        _tick.Start();
        Microsoft.Win32.SystemEvents.SessionEnding += (_, e) =>
        {
            _breaks.SaveTimer();   // the sit timer carries on after the restart
            Crash.Note(e.Reason == Microsoft.Win32.SessionEndReasons.Logoff ? "Windows is signing out" : "Windows is shutting down or restarting");
        };

        if (Program.Restarted)
            Notify(L.T("Haraka restarted after a problem"), L.F("What happened is in {0}", Crash.LogPath));
        else if (Program.Updated)
            Notify(L.T("Haraka updated"), L.F("Now on version {0}.", Updater.Current));
        else if (firstRun)
            Notify(L.T("Haraka is running"),
                L.F("I'll remind you to move every {0} minutes and start with Windows. Right-click the tray icon for options.", _s.Breaks.SitMinutes));
    }

    void Notify(string title, string text) => _tray.ShowBalloonTip(4000, title, text, ToolTipIcon.Info);

    /// <summary>In every tray menu: pause, the app settings (in a Haraka submenu) and Exit.</summary>
    void AddShared(MenuBuilder menu)
    {
        var pause = new ToolStripMenuItem(_pausedUntil is null ? L.T("Pause for 1 hour") : L.T("Resume reminders"));
        pause.Click += (_, _) => { if (_pausedUntil is null) Pause(TimeSpan.FromHours(1)); else Resume(); };
        _pauseItems.Add(pause);
        menu.Separator(MenuBuilder.App);
        menu.Add(MenuBuilder.App, pause);

        var app = new ToolStripMenuItem(L.T("Haraka"));
        var autoStart = new ToolStripMenuItem(L.T("Start with Windows"));
        autoStart.Click += (_, _) => { AutoStart.Set(!AutoStart.IsEnabled); RefreshShared(); };
        _autoStartItems.Add(autoStart);
        var update = new ToolStripMenuItem(_updater.MenuText, null, (_, _) => _ = _updater.CheckAsync(manual: true));
        _updateItems.Add(update);
        app.DropDownItems.AddRange(new ToolStripItem[] { SoundMenu(), ShareMenu(), LanguageMenu(), autoStart, update });
        menu.Add(MenuBuilder.App, app);
        menu.Separator(MenuBuilder.Exit);
        menu.Add(MenuBuilder.Exit, new ToolStripMenuItem(L.T("Exit"), null, (_, _) => { _exitReason = "exited from the tray menu"; ExitThread(); }));
    }

    void RefreshShared()
    {
        foreach (var p in _pauseItems) p.Text = _pausedUntil is null ? L.T("Pause for 1 hour") : L.T("Resume reminders");
        foreach (var a in _autoStartItems) a.Checked = AutoStart.IsEnabled;
        foreach (var u in _updateItems) u.Text = _updater.MenuText;
    }

    /// <summary>Gives a tray icon its menu; left-click shows its status line.</summary>
    void Hook(NotifyIcon icon, List<ToolStripItem> items, Action? opening, Func<string?> status)
    {
        var strip = new ContextMenuStrip { RightToLeft = L.Rtl ? RightToLeft.Yes : RightToLeft.No };
        strip.Items.AddRange(items.ToArray());
        strip.Opening += (_, _) => { UpdateStatus(); RefreshShared(); opening?.Invoke(); };
        icon.ContextMenuStrip = strip;
        icon.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            UpdateStatus();
            icon.ShowBalloonTip(3000, "Haraka", status() ?? "", ToolTipIcon.None);
        };
    }

    string WaterLine => _last is Moment m && _water.Status(m) is { } w ? w : L.T("Water reminders");
    string PrayerLine => _last is Moment m && _prayer.Status(m) is { } p ? p : L.T("Prayer times and azkar");

    static void Tip(NotifyIcon icon, string text) => icon.Text = text.Length > 120 ? text[..120] : text;

    /// <summary>The shared picture of "now", then every feature acts on it.</summary>
    void Tick()
    {
        if (_pausedUntil is DateTime until && DateTime.UtcNow >= until) Resume();

        var now = DateTime.Now;
        bool paused = _pausedUntil != null;
        bool workday = WorkWeek.IsWorkday(_s, now);
        bool closed = _s.State.DayClosedDate == now.ToString("yyyy-MM-dd");
        bool ramadan = Ramadan.IsRamadan(now, _s.Routine.RamadanMode);
        var prayers = _prayer.TodayTimes();
        bool meeting = Meetings.InMeeting;
        bool inGame = _games.Update(now, Games.Running, inCall: meeting);   // the break / azkar step aside for a game or a call
        // Cards wait for a break that's about to start (e.g. the 4 PM workout): they come after it.
        bool fasting = Ramadan.IsFastDay(_s, now) && Ramadan.Fasting(now, prayers);   // Ramadan or fasting mode, Fajr to Maghrib
        bool breakSoon = !paused && workday && !closed && !inGame && _breaks.DueSoon(now, ramadan || fasting);

        var m = new Moment(now, Idle.Get(), workday, closed, paused, meeting, Meetings.CameraOn, Meetings.Started, Meetings.JustEnded,
            ramadan, fasting, prayers, _water.Weather, _breaks.IsOpen, breakSoon, inGame);
        _last = m;

        _calendar.Tick();
        foreach (var f in _tickOrder) f.Tick(m);
        // A downloaded update installs only when a restart interrupts nothing: no break, azkar, call, game, athan or card.
        _updater.Tick(!m.BreakOpen && !m.Meeting && !m.InGame && !AthanPlayer.IsPlaying && !_attention.ExclusiveOpen && _attention.CardCount == 0);
        UpdateStatus();
    }

    void Pause(TimeSpan duration)
    {
        _pausedUntil = DateTime.UtcNow + duration;
        RefreshShared();
        UpdateStatus();
    }

    void Resume()
    {
        _pausedUntil = null;
        RefreshShared();
        _breaks.ResetSitTimer();
        UpdateStatus();
    }

    void UpdateStatus()
    {
        History.Today(_s).WaterMl = _water.MlToday;
        History.Save();   // at most every few minutes
        var m = _last ?? new Moment(DateTime.Now, TimeSpan.Zero, WorkWeek.IsWorkday(_s, DateTime.Now), _s.State.DayClosedDate == DateTime.Now.ToString("yyyy-MM-dd"),
            _pausedUntil != null, false, false, DateTime.MinValue, false, false, false, _prayer.TodayTimes(), null, _breaks.IsOpen, false);
        string line = _pausedUntil is DateTime u ? L.F("Paused until {0}", u.ToLocalTime().ToString("t")) : _breaks.Line(m);
        var parts = new List<string> { line };
        foreach (var f in _statusOrder)
            if (f.Status(m) is { Length: > 0 } s) parts.Add(s);
        _status.Text = string.Join("  ·  ", parts);
        Tip(_tray, $"Haraka — {line}");
        // Hovering the water icon also shows the weather: "Partly cloudy, 29° · Cairo" / "Feels like 31° · 22% humidity".
        Tip(_waterTray, $"Haraka — {WaterLine}" + (_water.Weather is WeatherNow w ? "\n" + WaterCoach.CardWeather(w) : ""));
        Tip(_prayerTray, $"Haraka — {PrayerLine}");
    }

    /// <summary>Share your setup with a friend: preferences only (never your location, calendar link, levels or history).</summary>
    ToolStripMenuItem ShareMenu()
    {
        var root = new ToolStripMenuItem(L.T("Share settings"));
        root.DropDownItems.Add(new ToolStripMenuItem(L.T("Export my settings…"), null, (_, _) =>
        {
            using var dlg = new SaveFileDialog { Title = L.T("Export Haraka settings"), Filter = L.T("Haraka settings") + "|*.json", FileName = "haraka-settings.json" };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            File.WriteAllText(dlg.FileName, _s.Export());
            Notify(L.T("Settings exported"), L.T("Only your preferences: no location, calendar link, levels or history."));
        }));
        root.DropDownItems.Add(new ToolStripMenuItem(L.T("Import settings…"), null, (_, _) =>
        {
            using var dlg = new OpenFileDialog { Title = L.T("Import Haraka settings"), Filter = L.T("Haraka settings") + "|*.json" };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            if (!_s.Import(File.ReadAllText(dlg.FileName)))
            {
                Notify(L.T("Not imported"), L.T("That file isn't a Haraka settings export."));
                return;
            }
            _s.Save();
            Sounds.Theme = Sounds.Themes.Contains(_s.App.SoundTheme) ? _s.App.SoundTheme : Sounds.DefaultTheme;
            _breaks.ResetSitTimer();
            UpdateStatus();
            Notify(L.T("Settings imported"), L.T("Your location, calendar, levels and history were kept."));
        }));
        root.DropDownItems.Add(new ToolStripSeparator());
        root.DropDownItems.Add(MenuHelpers.Info(L.T("Preferences only: never your location, calendar link, levels or history")));
        return root;
    }

    /// <summary>Automatic (Windows' language), English or Arabic. Changing it restarts the app in the new language.</summary>
    ToolStripMenuItem LanguageMenu()
    {
        var root = new ToolStripMenuItem(L.T("Language") + (L.Rtl ? "" : "  ·  اللغة"));
        var options = new[] { ("", L.T("Automatic (Windows' language)")) }.Concat(L.Languages.Select(l => (l.Code, l.Name))).ToArray();
        foreach (var (code, name) in options)
        {
            var item = new ToolStripMenuItem(name) { Tag = code };
            item.Click += (_, _) =>
            {
                if (_s.App.Language == code) return;
                _s.App.Language = code;
                _s.Save();
                Restart();
            };
            root.DropDownItems.Add(item);
        }
        root.DropDownOpening += (_, _) =>
        {
            foreach (var i in root.DropDownItems.OfType<ToolStripMenuItem>()) i.Checked = (string)i.Tag! == _s.App.Language;
        };
        return root;
    }

    /// <summary>Starts a new copy (which waits for this one to exit, see Program) and exits.</summary>
    void Restart()
    {
        if (Settings.DisableSaving || Environment.ProcessPath is not string exe) return;
        RestartInto(exe, "restarting (language change)");
    }

    /// <summary>Starts exe (it waits for this copy to exit, see Program), then exits; the sit timer carries over.</summary>
    void RestartInto(string exe, string reason, string extra = "")
    {
        System.Diagnostics.Process.Start(exe, $"--after {Environment.ProcessId} {extra}".TrimEnd());
        _exitReason = reason;
        ExitThread();
    }

    ToolStripMenuItem SoundMenu()
    {
        var root = new ToolStripMenuItem(L.T("Notification sound"));
        foreach (var theme in Sounds.Themes)
        {
            var item = new ToolStripMenuItem(theme == Sounds.DefaultTheme ? L.F("{0} (default)", L.T(theme)) : L.T(theme)) { Tag = theme };
            item.Click += (_, _) =>
            {
                Sounds.Theme = _s.App.SoundTheme = theme;
                _s.Save();
                Sounds.Play(SoundCue.BreakStart);   // preview the choice
            };
            root.DropDownItems.Add(item);
        }
        root.DropDownItems.Add(new ToolStripSeparator());
        root.DropDownItems.Add(new ToolStripMenuItem(L.T("Preview all sounds (start, next, switch sides, done)"), null, async (_, _) =>
        {
            foreach (var cue in new[] { SoundCue.BreakStart, SoundCue.NextExercise, SoundCue.SwitchSides, SoundCue.BreakEnd })
            {
                Sounds.Play(cue);
                await Task.Delay(1700);
            }
        }));
        root.DropDownOpening += (_, _) =>
        {
            foreach (var i in root.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is string t) i.Checked = t == Sounds.Theme;
        };
        return root;
    }

    /// <summary>
    /// Haraka.exe --smoke &lt;file&gt;: builds the real tray app (with your settings, never saving them), runs its once-a-second
    /// logic a few times and opens every menu, writing the status line and menu texts. Catches wiring mistakes the unit
    /// tests can't see.
    /// </summary>
    internal List<string> Smoke()
    {
        var lines = new List<string>();
        for (int i = 0; i < 3; i++) Tick();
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
        // Each tray menu: its own Opening handler (status lines, check marks) first, then every item.
        var opening = typeof(ToolStripDropDown).GetMethod("OnOpening", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        foreach (var (name, icon) in new[] { ("Workouts", _tray), ("Water", _waterTray), ("Prayer and azkar", _prayerTray) })
        {
            lines.Add($"=== {name} tray · {icon.Text}");
            opening.Invoke(icon.ContextMenuStrip!, new object[] { new System.ComponentModel.CancelEventArgs() });
            Walk(icon.ContextMenuStrip!.Items, "");
        }
        foreach (var f in _tickOrder) f.Close();
        return lines;
    }

    protected override void ExitThreadCore()
    {
        Crash.Note(_exitReason ?? "exited");
        _tick.Stop();
        foreach (var f in _tickOrder) f.Close();
        _breaks.SaveTimer();
        History.Save(force: true);
        foreach (var t in new[] { _tray, _waterTray, _prayerTray }) { t.Visible = false; t.Dispose(); }
        foreach (var i in _icons) i.Dispose();
        base.ExitThreadCore();
    }
}
