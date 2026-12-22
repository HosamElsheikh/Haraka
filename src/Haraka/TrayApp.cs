namespace Haraka;

/// <summary>
/// Lives in the system tray as three icons: workouts (the logo), water, and prayer and azkar, each with its own menu
/// and status; pause, the app settings and Exit are in all three. The work itself happens in <see cref="Engine"/>
/// (features, the arbiter, the once-a-second loop); this class is the shell around it: icons, menus, the status line,
/// updates and restarts. Nothing here uses Windows notifications: messages are small cards that go away by themselves.
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    readonly Settings _s = Settings.Load();
    readonly Engine _engine;
    readonly NotifyIcon _tray;                 // workouts: the main icon
    readonly NotifyIcon _waterTray, _prayerTray, _eveningTray;
    readonly Icon[] _icons;
    readonly List<ToolStripMenuItem> _pauseItems = new(), _autoStartItems = new(), _updateItems = new();
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    readonly EventWaitHandle? _show;   // rung by a second copy (opened from Search / Start): open settings
    readonly ToolStripMenuItem _status = new() { Enabled = false };
    readonly Updater _updater;
    readonly IFeature[] _statusOrder;   // "… breaks today · in a game"

    string? _exitReason;   // for haraka.log
    SettingsForm? _settingsForm;
    WeekForm? _weekForm;
    PlannerForm? _planner;

    Attention Attention => _engine.Attention;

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

        // Created after work → prayer → water → workouts, so Windows shows them in that order with the logo nearest the clock.
        _icons = new[] { AppIcon.Create(32, AppIcon.Kind.Prayer), AppIcon.Create(32, AppIcon.Kind.Water), AppIcon.Create(32, AppIcon.Kind.Workouts),
                         AppIcon.Create(32, AppIcon.Kind.Evening) };
        _eveningTray = new NotifyIcon { Icon = _icons[3], Visible = false, Text = "Haraka" };   // shown after work (UpdateStatus)
        _prayerTray = new NotifyIcon { Icon = _icons[0], Visible = true, Text = "Haraka" };
        _waterTray = new NotifyIcon { Icon = _icons[1], Visible = true, Text = "Haraka" };
        _tray = new NotifyIcon { Icon = _icons[2], Visible = true, Text = "Haraka" };

        _engine = new Engine(_s, new WindowsProbe(_s));
        _engine.Changed += UpdateStatus;
        _engine.Evening.OpenRequested += OpenPlanner;
        _statusOrder = new IFeature[] { _engine.Games, _engine.Breaks };
        // The updater has already started the new copy (and heard from it): this one just leaves.
        _updater = new Updater(Notify, _ => { _exitReason = "updating to a new version"; ExitThread(); });
        Updater.CleanUp();
        if (Updater.InstalledExe is string installed) AutoStart.PointAt(installed);   // start with Windows = the copy that updates
        if (!Settings.DisableSaving && Environment.ProcessPath is string exe)
            StartMenu.Ensure(Updater.InstalledExe ?? exe, installed: Updater.InstalledExe is not null);   // findable in Windows Search
        if (!Settings.DisableSaving) _show = ShowSignal.Listen();
        if (Program.TestUpdate is string testExe)
            try { _updater.Stage(testExe, Program.TestUpdateCrash); }
            catch (Exception e) { Crash.Note($"--test-update failed: {e.Message}"); }

        // ---- the tray menus: workouts, water, prayer and azkar ----
        var menu = new MenuBuilder();
        menu.Add(MenuBuilder.Status, _status);
        menu.Separator(MenuBuilder.Status);
        foreach (var f in new IFeature[] { _engine.Breaks, _engine.Day, _engine.Games }) f.AddMenu(menu);
        menu.Submenu("week", L.T("My week"), MenuBuilder.Week).DropDownItems.Add(
            new ToolStripMenuItem(L.T("Open My week…"), null, (_, _) => OpenWeek()));
        menu.Separator(MenuBuilder.Gear);
        menu.Add(MenuBuilder.Schedule, MenuHelpers.Choice(L.T("Workday starts at"), new[] { 7 * 60, 7 * 60 + 30, 8 * 60, 8 * 60 + 30, 9 * 60, 9 * 60 + 30, 10 * 60 },
            MenuHelpers.Clock, () => _s.Workday.StartMinutes, v => { _s.Workday.StartMinutes = v; _s.Save(); UpdateStatus(); }));
        menu.Add(MenuBuilder.Schedule, MenuHelpers.Choice(L.T("Workday ends at"), new[] { 15 * 60 + 30, 16 * 60, 16 * 60 + 30, 17 * 60, 17 * 60 + 30, 18 * 60 },
            MenuHelpers.Clock, () => _s.Workday.EndMinutes, v => { _s.Workday.EndMinutes = v; _s.Save(); UpdateStatus(); }));
        AddShared(menu);

        var waterMenu = new MenuBuilder();
        _engine.Water.AddMenu(waterMenu);
        AddShared(waterMenu);

        var prayerMenu = new MenuBuilder();
        _engine.Prayer.AddMenu(prayerMenu);
        _engine.Azkar.AddMenu(prayerMenu);
        _engine.Faith.AddMenu(prayerMenu);
        AddShared(prayerMenu);

        var eveningMenu = new MenuBuilder();
        _engine.Evening.AddMenu(eveningMenu);
        AddShared(eveningMenu);

        Hook(_eveningTray, eveningMenu.BuildFlat("evening", out var eveningOpening), eveningOpening, AppIcon.Kind.Evening, () => EveningLine,
            leftClick: () => OpenPlanner("tonight"));
        Hook(_tray, menu.Build().ToList(), null, AppIcon.Kind.Workouts, () => _status.Text,
            () => _engine.Breaks.StatusCard(_engine.Peek(), _engine.Water.MlToday, OpenWeek));
        Hook(_waterTray, waterMenu.BuildFlat("water", out var waterOpening), waterOpening, AppIcon.Kind.Water, () => WaterLine,
            () => _engine.Water.StatusCard(_engine.Peek()));
        Hook(_prayerTray, prayerMenu.BuildFlat("prayer", out var prayerOpening), prayerOpening, AppIcon.Kind.Prayer, () => PrayerLine,
            () => _engine.Prayer.StatusCard(_engine.Peek()));

        UpdateStatus();
        _tick.Tick += (_, _) => Tick();
        _tick.Start();
        Microsoft.Win32.SystemEvents.SessionEnding += (_, e) =>
        {
            _engine.Sync.Close();
            _engine.Breaks.SaveTimer();   // the sit timer carries on after the restart
            Crash.Note(e.Reason == Microsoft.Win32.SessionEndReasons.Logoff ? "Windows is signing out" : "Windows is shutting down or restarting");
        };

        if (Program.Restarted)
            Notify(L.T("Haraka restarted after a problem"), L.F("What happened is in {0}", Crash.LogPath));
        else if (Program.RolledBack is string bad)
            Notify(L.T("Update undone"), L.F("Version {0} kept crashing, so Haraka went back to this one. It won't install that version again.", bad));
        else if (Program.Updated)
            Notify(L.T("Haraka updated"), L.F("Now on version {0}.", Updater.Current));

        // A new install gets the short setup; an existing one hears about the settings window once.
        if (_s.State.SetupVersion.Length == 0 && !Settings.DisableSaving)
        {
            if (firstRun) BeginInvokeOnce(() => SetupWizard.Run(_s, OnSettingsChanged));
            else Notify(L.T("New: a settings window"), L.T("Everything in one place: tray menu → Haraka → Settings."));
            _s.State.SetupVersion = Updater.Current.ToString();
            _s.Save();
        }
    }

    /// <summary>Runs an action once the message loop is going (a window shown from the constructor would come too early).</summary>
    void BeginInvokeOnce(Action a)
    {
        var t = new System.Windows.Forms.Timer { Interval = 1500 };
        t.Tick += (_, _) => { t.Stop(); t.Dispose(); a(); };
        t.Start();
    }

    /// <summary>A message from Haraka: a small card at a calm moment, gone after a few seconds (never the Windows notification centre).</summary>
    void Notify(string title, string text) => Attention.Notice(title, text);

    /// <summary>In every tray menu: pause, the app settings (in a Haraka submenu) and Exit.</summary>
    void AddShared(MenuBuilder menu)
    {
        var pause = new ToolStripMenuItem(_engine.PausedUntil is null ? L.T("Pause for 1 hour") : L.T("Resume reminders"));
        pause.Click += (_, _) => { if (_engine.PausedUntil is null) _engine.Pause(TimeSpan.FromHours(1)); else _engine.Resume(); RefreshShared(); };
        _pauseItems.Add(pause);
        menu.Separator(MenuBuilder.App);
        menu.Add(MenuBuilder.App, pause);

        var app = new ToolStripMenuItem(L.T("Haraka"));
        var autoStart = new ToolStripMenuItem(L.T("Start with Windows"));
        autoStart.Click += (_, _) => { AutoStart.Set(!AutoStart.IsEnabled); RefreshShared(); };
        _autoStartItems.Add(autoStart);
        var update = new ToolStripMenuItem(_updater.MenuText, null, (_, _) => _ = _updater.CheckAsync(manual: true));
        _updateItems.Add(update);
        app.DropDownItems.AddRange(new ToolStripItem[]
        {
            new ToolStripMenuItem(L.T("Settings…"), null, (_, _) => OpenSettings()),
            new ToolStripMenuItem(L.T("My week…"), null, (_, _) => OpenWeek()),
            new ToolStripSeparator(),
            SoundMenu(), ShareMenu(), LanguageMenu(), autoStart, update,
        });
        menu.Add(MenuBuilder.App, app);
        menu.Separator(MenuBuilder.Exit);
        menu.Add(MenuBuilder.Exit, new ToolStripMenuItem(L.T("Exit"), null, (_, _) => { _exitReason = "exited from the tray menu"; ExitThread(); }));
    }

    void OpenSettings()
    {
        if (_settingsForm is { IsDisposed: false }) { _settingsForm.Activate(); return; }
        _settingsForm = new SettingsForm(_s, OnSettingsChanged, restart: Restart, _engine.Sync);
        _settingsForm.Show();
    }

    /// <summary>The after-work planner, at a page ("tonight", "week", "lists", "food", "me").</summary>
    void OpenPlanner(string page)
    {
        if (_planner is not { IsDisposed: false })
        {
            _planner = new PlannerForm(_s, _engine.Evening);
            _planner.Show();
        }
        _planner.Open(page);
        _planner.Activate();
    }

    void OpenWeek()
    {
        if (_weekForm is { IsDisposed: false }) { _weekForm.Activate(); return; }
        _weekForm = new WeekForm(_s);
        _weekForm.Show();
    }

    /// <summary>A setting changed in the settings window or the setup: sounds, icons and the status line follow.</summary>
    void OnSettingsChanged()
    {
        Sounds.Theme = Sounds.Themes.Contains(_s.App.SoundTheme) ? _s.App.SoundTheme : Sounds.DefaultTheme;
        UpdateStatus();
    }

    void RefreshShared()
    {
        foreach (var p in _pauseItems) p.Text = _engine.PausedUntil is null ? L.T("Pause for 1 hour") : L.T("Resume reminders");
        foreach (var a in _autoStartItems) a.Checked = AutoStart.IsEnabled;
        foreach (var u in _updateItems) u.Text = _updater.MenuText;
    }

    /// <summary>
    /// Gives a tray icon its menu; left-click shows its status in a small card that goes away by itself (the icon's own
    /// card when it has one: the water glass with the weather, the next prayer with its countdown).
    /// </summary>
    void Hook(NotifyIcon icon, List<ToolStripItem> items, Action? opening, AppIcon.Kind kind, Func<string?> status, Func<CardRequest?>? card = null,
        Action? leftClick = null)
    {
        var strip = new ContextMenuStrip { RightToLeft = L.Rtl ? RightToLeft.Yes : RightToLeft.No };
        strip.Items.AddRange(items.ToArray());
        strip.Opening += (_, _) => { UpdateStatus(); RefreshShared(); opening?.Invoke(); };
        icon.ContextMenuStrip = strip;
        icon.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (leftClick is not null) { leftClick(); return; }   // the planner opens straight away
            UpdateStatus();
            if (card?.Invoke() is CardRequest own) { Attention.Show(own); return; }
            string text = status() ?? "";
            Attention.Show(new CardRequest
            {
                Key = "status",
                Priority = Priority.Nudge,
                Create = () => new InfoToast(InfoToast.Mint, "Haraka", text, "", new[] { L.T("OK") }, InfoToast.Logo(kind)),
            });
        };
    }

    string WaterLine => _engine.Last is Moment m && _engine.Water.Status(m) is { } w ? w : L.T("Water reminders");
    string EveningLine => _engine.Last is Moment m && _engine.Evening.Status(m) is { } x ? x : L.T("After work");
    string PrayerLine => _engine.Last is Moment m && _engine.Prayer.Status(m) is { } p ? p : L.T("Prayer times and azkar");

    static void Tip(NotifyIcon icon, string text) => icon.Text = text.Length > 120 ? text[..120] : text;

    void Tick()
    {
        if (Crash.Exiting) return;
        if (_show?.WaitOne(0) == true) OpenSettings();
        var m = _engine.Tick();
        _updater.Tick(_engine.QuietForUpdate);
        UpdateStatus();   // after an update started the new copy this copy is gone: UpdateStatus does nothing then
    }

    void UpdateStatus()
    {
        if (Crash.Exiting) return;   // the tray icons are being (or have been) disposed
        History.Today(_s).WaterMl = _engine.Water.MlToday;
        History.Save();   // at most every few minutes
        var m = _engine.Peek();
        string line = _engine.PausedUntil is DateTime u ? L.F("Paused until {0}", u.ToLocalTime().ToString("t")) : _engine.Breaks.Line(m);
        var parts = new List<string> { line };
        foreach (var f in _statusOrder)
            if (f.Status(m) is { Length: > 0 } s) parts.Add(s);
        _status.Text = string.Join("  ·  ", parts);
        Tip(_tray, $"Haraka — {line}");
        // Hovering the water icon also shows the weather: "Partly cloudy, 29° · Cairo" / "Feels like 31° · 22% humidity".
        Tip(_waterTray, $"Haraka — {WaterLine}" + (_engine.Water.Weather is WeatherNow w ? "\n" + WaterCoach.CardWeather(w) : ""));
        Tip(_prayerTray, $"Haraka — {PrayerLine}");
        Tip(_eveningTray, $"Haraka — {EveningLine}");
        // A feature you switched off takes its icon with it (the workouts icon always stays: it has Settings and Exit).
        _waterTray.Visible = _s.Water.Enabled;
        _prayerTray.Visible = _s.Prayers.Athan || _s.Azkar.Enabled || _s.Faith.Enabled;
        // After work: on a workday only once you press "Done for today"; on a day off, all day.
        _eveningTray.Visible = _engine.Evening.AfterWork(_engine.Peek());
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
            _engine.Breaks.ResetSitTimer();
            OnSettingsChanged();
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
        // The new windows build (and lay out) without errors.
        using (var settings = new SettingsForm(_s, () => { }, () => { })) lines.Add($"Settings window: {settings.PageCount} pages");
        using (var week = new WeekForm(_s)) lines.Add("My week window: built");
        _engine.Close();
        return lines;
    }

    protected override void ExitThreadCore()
    {
        Crash.Exiting = true;
        Crash.Note(_exitReason ?? "exited");
        _tick.Stop();
        _show?.Dispose();
        _engine.Close();
        foreach (var t in new[] { _tray, _waterTray, _prayerTray, _eveningTray }) { t.Visible = false; t.Dispose(); }
        foreach (var i in _icons) i.Dispose();
        base.ExitThreadCore();
    }
}
