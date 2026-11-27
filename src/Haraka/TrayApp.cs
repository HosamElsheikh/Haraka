namespace Haraka;

/// <summary>
/// Lives in the system tray. Once a second it works out the shared picture of "now" (<see cref="Moment"/>) and lets
/// each feature act on it; the features bring their own menus and status. What may appear on screen, and when, is
/// decided in one place: <see cref="Attention"/>. App-wide settings (pause, workday hours, sounds, start with Windows)
/// live here.
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    readonly Settings _s = Settings.Load();
    readonly NotifyIcon _tray;
    readonly Icon _icon;
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    readonly ToolStripMenuItem _status = new() { Enabled = false };
    readonly ToolStripMenuItem _pause = new("Pause for 1 hour");
    readonly ToolStripMenuItem _autoStart = new("Start with Windows");

    readonly Attention _attention = new();
    readonly CalendarFeed _calendar;
    readonly BreakCoach _breaks;
    readonly WaterCoach _water;
    readonly PrayerCoach _prayer;
    readonly AzkarCoach _azkar;
    readonly DayCoach _day;
    readonly IFeature[] _tickOrder;     // water, prayer, azkar, the daily routine, then the breaks
    readonly IFeature[] _statusOrder;   // "… breaks today · water … · iftar … · Dhuhr …"

    DateTime? _pausedUntil;
    Moment? _last;

    public TrayApp()
    {
        if (!Settings.DisableSaving) AutoStart.MigrateFromStandUp();   // renamed from StandUp: keep starting with Windows
        bool firstRun = !_s.App.FirstRunDone;
        if (firstRun)
        {
            AutoStart.Set(true);
            _s.App.FirstRunDone = true;
            _s.Save();
        }
        Sounds.Theme = Sounds.Themes.Contains(_s.App.SoundTheme) ? _s.App.SoundTheme : Sounds.DefaultTheme;

        _icon = AppIcon.Create();
        _tray = new NotifyIcon { Icon = _icon, Visible = true, Text = "Haraka" };

        // ---- the features ----
        _calendar = new CalendarFeed(_s);
        _prayer = new PrayerCoach(_s, _attention);
        _breaks = new BreakCoach(_s, _attention, _calendar, _prayer.PrayerWithin, Notify);
        _water = new WaterCoach(_s, _attention, Notify);
        _azkar = new AzkarCoach(_s, _attention);
        _day = new DayCoach(_s, _calendar, _attention, _breaks, _water, Notify);
        _tickOrder = new IFeature[] { _water, _prayer, _azkar, _day, _breaks };
        _statusOrder = new IFeature[] { _breaks, _water, _prayer };

        // What a finished break means for the others.
        _breaks.Ended += o =>
        {
            if (o.Kind == BreakKind.Finisher && o.Result == BreakResult.Completed) _water.AfterWorkout();
            if (o.Result == BreakResult.Completed) _azkar.OnBreakCompleted();   // the morning azkar follow the first exercise
        };
        _breaks.Changed += UpdateStatus;
        _water.Changed += UpdateStatus;
        _prayer.Changed += UpdateStatus;
        _day.Changed += UpdateStatus;

        // ---- the tray menu ----
        var menu = new MenuBuilder();
        menu.Add(MenuBuilder.Status, _status);
        menu.Separator(MenuBuilder.Status);
        _pause.Click += (_, _) => { if (_pausedUntil is null) Pause(TimeSpan.FromHours(1)); else Resume(); };
        menu.Add(MenuBuilder.Pause, _pause);
        menu.Separator(MenuBuilder.Pause);
        foreach (var f in new IFeature[] { _breaks, _day, _water, _prayer, _azkar }) f.AddMenu(menu);
        menu.Separator(MenuBuilder.Gear);
        menu.Add(MenuBuilder.Schedule, MenuHelpers.Choice("Workday starts at", new[] { 7 * 60, 7 * 60 + 30, 8 * 60, 8 * 60 + 30, 9 * 60, 9 * 60 + 30, 10 * 60 },
            MenuHelpers.Clock, () => _s.Workday.StartMinutes, v => { _s.Workday.StartMinutes = v; _s.Save(); UpdateStatus(); }));
        menu.Add(MenuBuilder.Schedule, MenuHelpers.Choice("Workday ends at", new[] { 15 * 60 + 30, 16 * 60, 16 * 60 + 30, 17 * 60, 17 * 60 + 30, 18 * 60 },
            MenuHelpers.Clock, () => _s.Workday.EndMinutes, v => { _s.Workday.EndMinutes = v; _s.Save(); UpdateStatus(); }));
        menu.Add(MenuBuilder.App, SoundMenu());
        menu.Add(MenuBuilder.App, ShareMenu());
        _autoStart.Click += (_, _) => { AutoStart.Set(!AutoStart.IsEnabled); _autoStart.Checked = AutoStart.IsEnabled; };
        menu.Add(MenuBuilder.App, _autoStart);
        menu.Separator(MenuBuilder.App);
        menu.Add(MenuBuilder.Exit, new ToolStripMenuItem("Exit", null, (_, _) => ExitThread()));

        var strip = new ContextMenuStrip();
        strip.Items.AddRange(menu.Build().ToArray());
        strip.Opening += (_, _) => { UpdateStatus(); _autoStart.Checked = AutoStart.IsEnabled; };
        _tray.ContextMenuStrip = strip;
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            UpdateStatus();
            _tray.ShowBalloonTip(3000, "Haraka", _status.Text ?? "", ToolTipIcon.None);
        };

        UpdateStatus();
        _tick.Tick += (_, _) => Tick();
        _tick.Start();

        if (firstRun)
            Notify("Haraka is running",
                $"I'll remind you to move every {_s.Breaks.SitMinutes} minutes and start with Windows. Right-click the tray icon for options.");
    }

    void Notify(string title, string text) => _tray.ShowBalloonTip(4000, title, text, ToolTipIcon.Info);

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
        // Cards wait for a break that's about to start (e.g. the 4 PM workout): they come after it.
        bool breakSoon = !paused && workday && !closed && _breaks.DueSoon(now, ramadan);

        var m = new Moment(now, Idle.Get(), workday, closed, paused, meeting, Meetings.CameraOn, Meetings.Started, Meetings.JustEnded,
            ramadan, ramadan && Ramadan.Fasting(now, prayers), prayers, _water.Weather, _breaks.IsOpen, breakSoon);
        _last = m;

        _calendar.Tick();
        foreach (var f in _tickOrder) f.Tick(m);
        UpdateStatus();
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
        _breaks.ResetSitTimer();
        UpdateStatus();
    }

    void UpdateStatus()
    {
        History.Today(_s).WaterMl = _water.MlToday;
        History.Save();   // at most every few minutes
        var m = _last ?? new Moment(DateTime.Now, TimeSpan.Zero, WorkWeek.IsWorkday(_s, DateTime.Now), _s.State.DayClosedDate == DateTime.Now.ToString("yyyy-MM-dd"),
            _pausedUntil != null, false, false, DateTime.MinValue, false, false, false, _prayer.TodayTimes(), null, _breaks.IsOpen, false);
        string line = _pausedUntil is DateTime u ? $"Paused until {u.ToLocalTime():t}" : _breaks.Line(m);
        var parts = new List<string> { line };
        foreach (var f in _statusOrder)
            if (f.Status(m) is { Length: > 0 } s) parts.Add(s);
        _status.Text = string.Join("  ·  ", parts);
        var tip = $"Haraka — {line}";
        _tray.Text = tip.Length > 120 ? tip[..120] : tip;
    }

    /// <summary>Share your setup with a friend: preferences only (never your location, calendar link, levels or history).</summary>
    ToolStripMenuItem ShareMenu()
    {
        var root = new ToolStripMenuItem("Share settings");
        root.DropDownItems.Add(new ToolStripMenuItem("Export my settings…", null, (_, _) =>
        {
            using var dlg = new SaveFileDialog { Title = "Export Haraka settings", Filter = "Haraka settings|*.json", FileName = "haraka-settings.json" };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            File.WriteAllText(dlg.FileName, _s.Export());
            Notify("Settings exported", "Only your preferences: no location, calendar link, levels or history.");
        }));
        root.DropDownItems.Add(new ToolStripMenuItem("Import settings…", null, (_, _) =>
        {
            using var dlg = new OpenFileDialog { Title = "Import Haraka settings", Filter = "Haraka settings|*.json" };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            if (!_s.Import(File.ReadAllText(dlg.FileName)))
            {
                Notify("Not imported", "That file isn't a Haraka settings export.");
                return;
            }
            _s.Save();
            Sounds.Theme = Sounds.Themes.Contains(_s.App.SoundTheme) ? _s.App.SoundTheme : Sounds.DefaultTheme;
            _breaks.ResetSitTimer();
            UpdateStatus();
            Notify("Settings imported", "Your location, calendar, levels and history were kept.");
        }));
        root.DropDownItems.Add(new ToolStripSeparator());
        root.DropDownItems.Add(MenuHelpers.Info("Preferences only: never your location, calendar link, levels or history"));
        return root;
    }

    ToolStripMenuItem SoundMenu()
    {
        var root = new ToolStripMenuItem("Notification sound");
        foreach (var theme in Sounds.Themes)
        {
            var item = new ToolStripMenuItem(theme == Sounds.DefaultTheme ? $"{theme} (default)" : theme) { Tag = theme };
            item.Click += (_, _) =>
            {
                Sounds.Theme = _s.App.SoundTheme = theme;
                _s.Save();
                Sounds.Play(SoundCue.BreakStart);   // preview the choice
            };
            root.DropDownItems.Add(item);
        }
        root.DropDownItems.Add(new ToolStripSeparator());
        root.DropDownItems.Add(new ToolStripMenuItem("Preview all sounds (start, next, switch sides, done)", null, async (_, _) =>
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
        // The top-level menu's own Opening handler (status line, Start with Windows) first.
        typeof(ToolStripDropDown).GetMethod("OnOpening", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(_tray.ContextMenuStrip!, new object[] { new System.ComponentModel.CancelEventArgs() });
        Walk(_tray.ContextMenuStrip!.Items, "");
        foreach (var f in _tickOrder) f.Close();
        return lines;
    }

    protected override void ExitThreadCore()
    {
        _tick.Stop();
        foreach (var f in _tickOrder) f.Close();
        History.Save(force: true);
        _tray.Visible = false;
        _tray.Dispose();
        _icon.Dispose();
        base.ExitThreadCore();
    }
}
