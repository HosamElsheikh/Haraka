namespace Haraka;

/// <summary>
/// Building blocks for the settings window and the first-run setup, in the app's dark look: pages of rounded cards,
/// each row a setting (a switch, a drop-down or a text field) that saves as soon as it changes.
/// </summary>
internal static class SettingsUi
{
    public static readonly Color Back = Ui.Window, Field = Ui.Field, Text = Ui.Text, Muted = Color.FromArgb(160, 170, 192), Mint = Ui.Mint;

    public static void Style(Form f, string title, Size size)
    {
        f.Text = title;
        f.Icon = AppIcon.Shared;
        f.RightToLeft = L.Rtl ? RightToLeft.Yes : RightToLeft.No;
        f.RightToLeftLayout = L.Rtl;
        f.StartPosition = FormStartPosition.CenterScreen;
        f.AutoScaleMode = AutoScaleMode.Dpi;
        f.Font = new Font("Segoe UI", 9.5f);
        f.BackColor = Back;
        f.ForeColor = Text;
        f.ClientSize = size;
        f.MinimumSize = new Size(480, 400);
    }

    public static void Check(SettingsPage page, string text, Func<bool> get, Action<bool> set, Action changed, string? detail = null)
    {
        var t = new Toggle();
        t.Set(get());
        t.CheckedChanged += (_, _) => { set(t.Checked); changed(); };
        page.Row(text, t, detail);
    }

    public static void Choice<T>(SettingsPage page, string label, IEnumerable<T> values, Func<T, string> name, Func<T> get, Action<T> set, Action changed)
        where T : notnull
    {
        var items = values.ToList();
        var box = new Picker();
        foreach (var v in items) box.Items.Add(name(v));
        int at = items.FindIndex(v => EqualityComparer<T>.Default.Equals(v, get()));
        if (at < 0) { box.Items.Add(name(get())); items.Add(get()); at = items.Count - 1; }   // a value set by hand: keep it
        box.Set(at);
        box.SelectedIndexChanged += (_, _) => { if (box.SelectedIndex >= 0) { set(items[box.SelectedIndex]); changed(); } };
        page.Row(label, box);
    }

    public static void Input(SettingsPage page, string label, Func<string> get, Action<string> set, Action changed, string? placeholder = null)
    {
        var field = new TextField();
        var box = field.Box;
        box.Text = get();
        if (placeholder is not null) box.PlaceholderText = placeholder;
        void Commit() { if (box.Text.Trim() != get()) { set(box.Text.Trim()); changed(); } }
        box.Leave += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { Commit(); e.SuppressKeyPress = true; } };
        page.Row(label, field);
    }

    public static string Minutes(int v) => L.F("{0} min", v);

    // ---- pages shared by the settings window and the first-run setup ----

    public static void WorkdayRows(SettingsPage p, Settings s, Action changed)
    {
        Choice(p, L.T("Workday starts at"), new[] { 7 * 60, 7 * 60 + 30, 8 * 60, 8 * 60 + 30, 9 * 60, 9 * 60 + 30, 10 * 60 }, MenuHelpers.Clock,
            () => s.Workday.StartMinutes, v => s.Workday.StartMinutes = v, changed);
        Choice(p, L.T("Workday ends at"), new[] { 15 * 60 + 30, 16 * 60, 16 * 60 + 30, 17 * 60, 17 * 60 + 30, 18 * 60 }, MenuHelpers.Clock,
            () => s.Workday.EndMinutes, v => s.Workday.EndMinutes = v, changed);
        Choice(p, L.T("Workdays"), new[] { -1, WorkWeek.SunToThu, WorkWeek.MonToFri },
            v => v == -1 ? L.T("Automatic (from your country)") : v == WorkWeek.SunToThu ? L.T("Sunday to Thursday") : v == WorkWeek.MonToFri ? L.T("Monday to Friday") : L.T("Your own days (tray menu)"),
            () => s.Workday.Days, v => s.Workday.Days = v, changed);
    }

    public static void FeatureRows(SettingsPage p, Settings s, Action changed)
    {
        Check(p, L.T("Exercise breaks every 30 minutes"), () => s.Breaks.Enabled, v => s.Breaks.Enabled = v, changed);
        Check(p, L.T("Daily routine (lunch, eye rest, wrap-up…)"), () => s.Routine.Enabled, v => s.Routine.Enabled = v, changed);
        Check(p, L.T("Water reminders"), () => s.Water.Enabled, v => s.Water.Enabled = v, changed);
        Check(p, L.T("Athan at prayer time"), () => s.Prayers.Athan, v => s.Prayers.Athan = v, changed);
        Check(p, L.T("Morning and evening azkar"), () => s.Azkar.Enabled, v => s.Azkar.Enabled = v, changed);
        Check(p, L.T("Quran and sunnah reminders"), () => s.Faith.Enabled, v => s.Faith.Enabled = v, changed);
        Check(p, L.T("Stretch break after each game"), () => s.Games.AfterGameBreak, v => s.Games.AfterGameBreak = v, changed);
        Check(p, L.T("After-work planner (study, gym, food, lists)"), () => s.Evening.Enabled, v => s.Evening.Enabled = v, changed);
    }

    public static void GearRows(SettingsPage p, Settings s, Action changed)
    {
        foreach (var (gear, name, unlocks) in GearInfo.Items)
            Check(p, L.T(name), () => s.Training.Gear.HasFlag(gear),
                v => s.Training.Gear = v ? s.Training.Gear | gear : s.Training.Gear & ~gear, changed, L.F("Unlocks: {0}", L.T(unlocks)));
    }
}

/// <summary>
/// Every setting in one window: a sidebar with a page per feature, each change saved at once. The tray menus keep the
/// quick actions (take a break now, I drank a glass, test the athan); this window is for setting things up.
/// </summary>
public sealed class SettingsForm : Form
{
    readonly NavList _nav = new() { Dock = DockStyle.Left };
    readonly Panel _host = new() { Dock = DockStyle.Fill, BackColor = Ui.Window };
    readonly List<SettingsPage> _pages = new();

    public int PageCount => _pages.Count;

    /// <param name="changed">Something changed (the tray app refreshes sounds, icons and the status line).</param>
    /// <param name="restart">Restarts Haraka (a new language).</param>
    public SettingsForm(Settings s, Action changed, Action restart, SyncCoach? sync = null)
    {
        Ui.AllowDarkApp();
        Action save = () => { s.Save(); changed(); };
        SettingsUi.Style(this, L.T("Haraka settings"), new Size(920, 640));
        Ui.HandMirrored(this);
        if (L.Rtl) _nav.Dock = DockStyle.Right;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(LogicalToDeviceUnits(920), LogicalToDeviceUnits(640));
        MinimumSize = new Size(LogicalToDeviceUnits(720), LogicalToDeviceUnits(480));
        _nav.Width = LogicalToDeviceUnits(232);
        _nav.Footer = L.F("Version {0}", Updater.Current);
        _nav.SelectedIndexChanged += (_, _) => ShowPage(_nav.SelectedIndex);
        Controls.Add(_host);
        Controls.Add(_nav);

        Add(L.T("Features"), NavList.Glyph(""), L.T("Switch off what you don't need. A feature that's off shows no cards, and its tray icon goes away."), p =>
            SettingsUi.FeatureRows(p, s, save));
        Add(L.T("Workday"), NavList.Glyph(""), L.T("When your day runs, and the small habits around it."), p =>
        {
            SettingsUi.WorkdayRows(p, s, save);
            SettingsUi.Choice(p, L.T("Lunch reminder"), new[] { -1, 12 * 60, 12 * 60 + 30, 13 * 60, 13 * 60 + 30, 14 * 60, 14 * 60 + 30, 15 * 60 },
                v => v < 0 ? L.T("Off") : MenuHelpers.Clock(v), () => s.Workday.LunchMinutes, v => s.Workday.LunchMinutes = v, save);
            p.Heading(L.T("Daily routine"));
            SettingsUi.Check(p, L.T("Eye rest every 20 minutes (20-20-20)"), () => s.Routine.EyeRest, v => s.Routine.EyeRest = v, save);
            SettingsUi.Check(p, L.T("Stand up on audio-only calls"), () => s.Routine.StandOnCalls, v => s.Routine.StandOnCalls = v, save);
            SettingsUi.Check(p, L.T("Weekly desk check"), () => s.Routine.DeskCheck, v => s.Routine.DeskCheck = v, save);
            SettingsUi.Check(p, L.T("End-of-day wrap-up"), () => s.Routine.WrapUp, v => s.Routine.WrapUp = v, save);
            SettingsUi.Input(p, L.T("Calendar link (free/busy ICS)"), () => s.Routine.CalendarUrl, v => s.Routine.CalendarUrl = v, save, "https://…");
        });
        Add(L.T("Breaks"), NavList.Glyph(""), L.T("How often you move, and what you can use."), p =>
        {
            RestRow(p, s, save);
            SettingsUi.Choice(p, L.T("Sit interval"), new[] { 25, 30, 45, 60 }, SettingsUi.Minutes, () => s.Breaks.SitMinutes, v => s.Breaks.SitMinutes = v, save);
            SettingsUi.Choice(p, L.T("Break length"), new[] { 2, 3, 5 }, SettingsUi.Minutes, () => s.Breaks.BreakMinutes, v => s.Breaks.BreakMinutes = v, save);
            SettingsUi.Choice(p, L.T("Snooze"), new[] { 3, 5, 10 }, SettingsUi.Minutes, () => s.Breaks.SnoozeMinutes, v => s.Breaks.SnoozeMinutes = v, save);
            SettingsUi.Check(p, L.T("Office mode (nothing on the floor)"), () => s.Training.Office, v => s.Training.Office = v, save);
            p.Heading(L.T("My equipment"));
            SettingsUi.GearRows(p, s, save);
        });
        Add(L.T("Water"), NavList.Drop, L.T("Your daily goal and when to be reminded."), p =>
        {
            SettingsUi.Choice(p, L.T("Daily goal"), new[] { 0, 1000, 1500, 2000, 2500 },
                ml => ml == 0 ? L.T("Automatic (from the weather)") : L.F("{0} L", (ml / 1000.0).ToString("0.0")),
                () => s.Water.GoalMlOverride, v => s.Water.GoalMlOverride = v, save);
            SettingsUi.Choice(p, L.T("Remind me from"), new[] { 6, 7, 8, 9, 10, 11, 12 }.Select(h => h * 60), MenuHelpers.Clock,
                () => s.Water.FromMinutes, v => s.Water.FromMinutes = v, save);
            SettingsUi.Choice(p, L.T("Until"), new[] { 20, 21, 22, 23, 24 }.Select(h => h * 60), MenuHelpers.Clock,
                () => s.Water.UntilMinutes, v => s.Water.UntilMinutes = v, save);
            SettingsUi.Check(p, L.T("Water sound"), () => s.Water.Sound, v => s.Water.Sound = v, save);
            SettingsUi.Input(p, L.T("My city (empty = automatic)"), () => s.Location.City, v => s.Location.City = v, save);
        });
        Add(L.T("Prayer"), NavList.Crescent, L.T("Prayer times, the athan, and daily worship."), p =>
        {
            SettingsUi.Choice(p, L.T("Calculation method"), new[] { PrayerTimes.Auto }.Concat(PrayerTimes.Methods.Select(x => x.Name)),
                n => n == PrayerTimes.Auto ? L.T("Automatic (by country)") : L.T(n), () => s.Prayers.Method, v => s.Prayers.Method = v, save);
            SettingsUi.Choice(p, L.T("Heads-up before prayers"), new[] { 0, 5, 10, 15, 20 },
                v => v == 0 ? L.T("Off") : L.F("{0} minutes before", v), () => s.Prayers.HeadsUpMinutes, v => s.Prayers.HeadsUpMinutes = v, save);
            SettingsUi.Choice(p, L.T("Before Jumu'ah (Fridays)"), new[] { 0, 20, 30, 45, 60 },
                v => v == 0 ? L.T("Same as other prayers") : L.F("{0} minutes before", v), () => s.Prayers.JumuahHeadsUpMinutes, v => s.Prayers.JumuahHeadsUpMinutes = v, save);
            p.Heading(L.T("Athan in meetings"));
            SettingsUi.Choice(p, L.T("Length"), new[] { 8, 10, 12, 15, 18, 22, 26 }, v => L.F("First {0} seconds", v),
                () => s.Prayers.MeetingSeconds, v => s.Prayers.MeetingSeconds = v, save);
            SettingsUi.Choice(p, L.T("Volume"), new[] { 10, 15, 25, 35, 50 }, v => L.F("Volume {0}%", v),
                () => s.Prayers.MeetingVolume, v => s.Prayers.MeetingVolume = v, save);
            p.Heading(L.T("Quran and sunnah"));
            SettingsUi.Choice(p, L.T("Daily reading"), new[] { 0, 1, 2, 4, 5, 10, 20 },
                v => v == 0 ? L.T("Off") : v == 20 ? L.T("One juz' (20 pages)") : L.F("{0} pages", v), () => s.Faith.QuranPages, v => s.Faith.QuranPages = v, save);
            SettingsUi.Choice(p, L.T("Remind me after"), Enum.GetNames<Prayer>(), n => L.T(n), () => s.Faith.QuranAfter, v => s.Faith.QuranAfter = v, save);
            SettingsUi.Check(p, L.T("Duha reminder"), () => s.Faith.Duha, v => s.Faith.Duha = v, save);
            SettingsUi.Check(p, L.T("Sunnah prayers on the athan card"), () => s.Faith.Sunnah, v => s.Faith.Sunnah = v, save);
            SettingsUi.Choice(p, L.T("Wind-down before bed"), new[] { -1, 21 * 60 + 30, 22 * 60, 22 * 60 + 30, 23 * 60, 23 * 60 + 30, 24 * 60 },
                v => v < 0 ? L.T("Off") : L.F("Bedtime {0}", MenuHelpers.Clock(v % (24 * 60))), () => s.Faith.BedtimeMinutes, v => s.Faith.BedtimeMinutes = v, save);
        });
        Add(L.T("Calls and games"), NavList.Glyph(""), L.T("What counts as busy, so nothing interrupts you."), p =>
        {
            SettingsUi.Choice(p, L.T("A call is"), new[] { "Any", "Teams" },
                v => v == "Teams" ? L.T("Microsoft Teams only") : L.T("Any app using the microphone or camera"),
                () => s.Detect.CallApps, v => s.Detect.CallApps = v, save);
            p.Note(L.T("In a call: no exercise window, only small cards meant for calls; the athan plays quietly."));
            SettingsUi.Check(p, L.T("Nothing pops up while I present or share my screen"), () => s.Detect.QuietWhenPresenting, v => s.Detect.QuietWhenPresenting = v, save);
            p.Note(L.T("Covers full-screen apps, presentation mode, and the sharing bars of Teams, Zoom and browsers."));
            p.Heading(L.T("Games"));
            SettingsUi.Check(p, L.T("Any game running full screen counts as a game"), () => s.Games.FullScreen, v => s.Games.FullScreen = v, save);
            SettingsUi.Input(p, L.T("Game programs (comma-separated)"), () => string.Join(", ", s.Games.Processes),
                v => s.Games.Processes = v.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), save);
            SettingsUi.Choice(p, L.T("Only after games of at least"), new[] { 0, 5, 10, 15, 20 }, v => v == 0 ? L.T("Any length") : SettingsUi.Minutes(v),
                () => s.Games.MinMinutes, v => s.Games.MinMinutes = v, save);
        });
        Add(L.T("App"), NavList.Glyph(""), L.T("Sound, language and startup."), p =>
        {
            SettingsUi.Choice(p, L.T("Notification sound"), Sounds.Themes, t => L.T(t), () => s.App.SoundTheme,
                v => { s.App.SoundTheme = Sounds.Theme = v; Sounds.Play(SoundCue.BreakStart); }, save);
            SettingsUi.Choice(p, L.T("Language"), new[] { "" }.Concat(L.Languages.Select(l => l.Code)),
                c => c == "" ? L.T("Automatic (Windows' language)") : L.Languages.First(l => l.Code == c).Name,
                () => s.App.Language, v => { s.App.Language = v; s.Save(); restart(); }, save);
            SettingsUi.Check(p, L.T("Start with Windows"), () => AutoStart.IsEnabled, AutoStart.Set, () => { });
            var setup = new PillButton(L.T("Run again"), Tone.Touch);
            setup.Click += (_, _) => SetupWizard.Run(s, changed);
            p.Row(L.T("Setup"), setup, L.T("Go through the first-start questions again."));
        });
        Add(L.T("Sync"), NavList.Glyph("\uE895"), L.T("One progress on all your PCs: water, breaks, levels, Quran, food and lists."), p => SyncRows(p, s, save, sync));
        ShowPage(0);
    }

    /// <summary>The folder your PCs share, its password, and how the sync is doing.</summary>
    static void SyncRows(SettingsPage p, Settings s, Action save, SyncCoach? sync)
    {
        const string choose = "?";
        var drives = SyncCoach.OneDrives().Select(d => (d.Name, Path: Path.Combine(d.Path, "Haraka"))).ToList();
        string Name(string v) => v == "" ? L.T("Off") : v == choose ? L.T("Choose a folder…") : drives.FirstOrDefault(d => d.Path == v).Name ?? v;
        var values = new[] { "" }.Concat(drives.Select(d => d.Path)).ToList();
        if (s.App.SyncFolder.Length > 0 && !values.Contains(s.App.SyncFolder)) values.Add(s.App.SyncFolder);
        values.Add(choose);

        var folder = new Picker();
        foreach (var v in values) folder.Items.Add(Name(v));
        folder.Set(values.IndexOf(s.App.SyncFolder));
        void Use(string v)
        {
            if (!values.Contains(v)) { values.Insert(values.Count - 1, v); folder.Items.Insert(folder.Items.Count - 1, Name(v)); }
            folder.Set(values.IndexOf(v));
            s.App.SyncFolder = v;
            save();
        }
        folder.SelectedIndexChanged += (_, _) =>
        {
            if (folder.SelectedIndex < 0) return;
            string v = values[folder.SelectedIndex];
            if (v == choose)
            {
                using var dialog = new FolderBrowserDialog { Description = L.T("The folder your cloud app syncs"), UseDescriptionForTitle = true };
                if (dialog.ShowDialog(folder.FindForm()) != DialogResult.OK) { folder.Set(values.IndexOf(s.App.SyncFolder)); return; }
                v = Path.GetFileName(dialog.SelectedPath) == "Haraka" ? dialog.SelectedPath : Path.Combine(dialog.SelectedPath, "Haraka");
            }
            Use(v);
        };
        p.Row(L.T("Shared folder"), folder, L.T("The same OneDrive account on every PC. Haraka makes its own folder inside."));

        var link = new TextField();
        link.Box.PlaceholderText = L.T("Path or OneDrive link");
        var use = new PillButton(L.T("Use it"), Tone.Touch);
        string linkAbout = L.T("Instead of picking it: a path, or the address of a folder in your own OneDrive for work.");
        var linkRow = p.Row(L.T("Or paste the folder's link"), PlannerForm.Group(link, use), linkAbout);
        void UseLink()
        {
            if (link.Box.Text.Trim().Length == 0) return;
            if (FolderLink.Resolve(link.Box.Text, FolderLink.Libraries(), out var problem) is string found)
            {
                Use(found);
                link.Box.Text = "";
                linkRow.Detail = L.F("Using {0}", found);
            }
            else linkRow.Detail = problem;
            p.PerformLayout();
        }
        use.Click += (_, _) => UseLink();
        link.Box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { UseLink(); e.SuppressKeyPress = true; } };

        var field = new TextField();
        field.Box.UseSystemPasswordChar = true;
        bool Saved() => s.App.SyncSecret.Length > 0;
        string Hint() => Saved() ? L.T("Saved. Type to change it") : "";
        field.Box.PlaceholderText = Hint();
        var keep = new PillButton(L.T("Save"), Tone.Primary);
        var password = p.Row(L.T("Sync password"), PlannerForm.Group(field, keep));
        string About() => Saved() ? L.T("Saved on this PC, encrypted for your Windows account. You won't be asked again.")
            : L.F("At least {0} characters, the same on every PC. Your files are encrypted with it.", SyncCoach.MinPassword);
        password.Detail = About();
        void Commit()
        {
            if (field.Box.Text.Length == 0) return;
            bool ok = SyncCoach.SetPassword(s, field.Box.Text);
            password.Detail = ok ? About() : L.F("Too short: at least {0} characters.", SyncCoach.MinPassword);
            p.PerformLayout();
            if (!ok) return;
            field.Box.Text = "";
            field.Box.PlaceholderText = Hint();
            save();
        }
        keep.Click += (_, _) => Commit();
        field.Box.Leave += (_, _) => Commit();
        field.Box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { Commit(); e.SuppressKeyPress = true; } };

        var now = new PillButton(L.T("Sync now"), Tone.Touch);
        now.Click += (_, _) => { Commit(); sync?.Soon(); };
        var row = p.Row(L.T("Status"), now, SyncLine(sync));
        var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (_, _) => { if (SyncLine(sync) is var line && line != row.Detail) { row.Detail = line; p.PerformLayout(); } };
        timer.Start();
        p.Disposed += (_, _) => timer.Dispose();
        p.Note(L.T("Forgot the password? Set a new one on every PC: each keeps its own progress. Equipment, location, sounds and window size stay separate."));
    }

    static string SyncLine(SyncCoach? sync) => sync?.Status switch
    {
        SyncStatus.NeedsPassword => L.T("Type the password to start."),
        SyncStatus.Working => L.T("Syncing…"),
        SyncStatus.Ok when sync.Others.Count > 0 => L.F("Synced at {0} with {1}", sync.LastSync?.ToString("t") ?? "", string.Join(", ", sync.Others)),
        SyncStatus.Ok => L.T("This PC is ready. Now set up the same folder and password on the other one."),
        SyncStatus.NoFolder => L.T("The folder isn't there. Is OneDrive signed in on this PC?"),
        SyncStatus.WrongPassword => L.T("Another PC's file has a different password. Type the same one on both."),
        SyncStatus.Failed => L.T("Couldn't use the folder. Haraka tries again every minute."),
        _ => L.T("Off"),
    };

    /// <summary>
    /// "Rest today": sick, sore, or back from a match. No exercise breaks or workouts until tomorrow, only short
    /// walk-around cards; water, prayer and the routine carry on. Press it again to change your mind.
    /// </summary>
    static void RestRow(SettingsPage p, Settings s, Action changed)
    {
        bool Resting() => s.State.RestDate == Clock.Today;
        var button = new PillButton(L.T("Rest today"), Tone.Primary);
        var row = p.Row(L.T("Rest day"), button);
        void Refresh()
        {
            button.Text = Resting() ? L.T("Back to workouts") : L.T("Rest today");
            button.Width = Math.Max(button.LogicalToDeviceUnits(96), TextRenderer.MeasureText(button.Text, button.Font).Width + button.LogicalToDeviceUnits(36));
            row.Detail = Resting()
                ? L.T("Resting today: no exercises or workout until tomorrow, just short stand-up walks. Water and prayer carry on.")
                : L.T("Sick, sore, or back from a match? No exercises or workout for the rest of today, just short walks.");
            button.Invalidate();
            row.PerformLayout();
            row.Invalidate();
        }
        button.Click += (_, _) =>
        {
            s.State.RestDate = Resting() ? "" : Clock.Today;
            changed();
            Refresh();
        };
        Refresh();
    }

    void Add(string title, Action<Graphics, RectangleF, Color> icon, string subtitle, Action<SettingsPage> build)
    {
        var page = new SettingsPage(title, subtitle) { Visible = false };
        build(page);
        _pages.Add(page);
        _host.Controls.Add(page);
        _nav.Add(new NavList.Item(title, icon));
    }

    /// <summary>Shows a page (also from the --settings-preview renderer).</summary>
    internal void ShowPage(int index)
    {
        Focus();   // a text box that loses focus saves what you typed
        for (int i = 0; i < _pages.Count; i++) _pages[i].Visible = i == index;
        _nav.SelectedIndex = index;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.DarkTitleBar(this, Ui.Sidebar); }

    /// <summary>Closing the window straight after typing saves the text box too (it saves when it loses focus).</summary>
    protected override void OnFormClosing(FormClosingEventArgs e) { ActiveControl = null; base.OnFormClosing(e); }

    /// <summary>Haraka.exe --settings-preview &lt;folder&gt;: a PNG of every settings page and setup step (nothing is saved).</summary>
    internal static void RenderPreview(string dir)
    {
        Directory.CreateDirectory(dir);
        Settings.DisableSaving = true;
        var s = Settings.Load();
        using (var form = new SettingsForm(s, () => { }, () => { }) { StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) })
        {
            form.Show();
            for (int i = 0; i < form.PageCount; i++)
            {
                form.ShowPage(i);
                Snapshot(form, Path.Combine(dir, $"settings-{i + 1}.png"));
            }
            // An open drop-down (a separate window, so this one is taken from the screen).
            form.ShowPage(1);
            form.Activate();
            var picker = form._pages[1].Controls.OfType<Card>().First().Rows.Select(r => r.Editor).OfType<Picker>().First();
            picker.Open();
            for (int i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(20); }
            using var shot = new Bitmap(form.Width, form.Height);
            using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(form.Location, Point.Empty, form.Size);
            shot.Save(Path.Combine(dir, "settings-menu.png"));
        }
        using var wizard = new SetupWizard(s, () => { }) { StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) };
        wizard.Show();
        for (int i = 0; i < wizard.StepCount; i++)
        {
            wizard.Go(i);
            Snapshot(wizard, Path.Combine(dir, $"setup-{i + 1}.png"));
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    internal static void Snapshot(Form f, string file)
    {
        f.PerformLayout();
        for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
        using var bmp = new Bitmap(f.Width, f.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            PrintWindow(f.Handle, hdc, 2);   // PW_RENDERFULLCONTENT: the title bar too
            g.ReleaseHdc(hdc);
        }
        bmp.Save(file);
    }
}

/// <summary>
/// The first start: four short steps (your day, what you own, what you want, where you are) instead of a balloon that
/// says "right-click the tray icon". Everything can be changed later in the settings window.
/// </summary>
public sealed class SetupWizard : Form
{
    readonly Panel _host = new() { Dock = DockStyle.Fill, BackColor = Ui.Window };
    readonly List<(string Title, string Intro, Action<SettingsPage> Build)> _steps = new();
    readonly StepBar _bar;
    readonly PillButton _back, _next, _skip;
    int _step;

    public static void Run(Settings s, Action changed) => new SetupWizard(s, changed).Show();

    internal int StepCount => _steps.Count;

    internal SetupWizard(Settings s, Action changed)
    {
        Ui.AllowDarkApp();
        Action save = () => { s.Save(); changed(); };
        SettingsUi.Style(this, L.T("Welcome to Haraka"), new Size(640, 560));
        Ui.HandMirrored(this);
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(LogicalToDeviceUnits(680), LogicalToDeviceUnits(600));
        _steps.Add((L.T("Your day"), L.T("Haraka gets you moving every 30 minutes, with a stronger workout at the end of the day. When does your workday run?"),
            p => SettingsUi.WorkdayRows(p, s, save)));
        _steps.Add((L.T("What you own"), L.T("Nothing is needed: a door frame is enough. Tick what you have and the workouts use it."), p =>
        {
            SettingsUi.GearRows(p, s, save);
            SettingsUi.Check(p, L.T("Office mode (nothing on the floor)"), () => s.Training.Office, v => s.Training.Office = v, save);
        }));
        _steps.Add((L.T("What you want"), L.T("Switch off what you don't need. A feature that's off shows no cards, and its tray icon goes away."),
            p => SettingsUi.FeatureRows(p, s, save)));
        _steps.Add((L.T("Where you are"), L.T("Your city sets the weather (for water) and the prayer times. Leave it empty to find it from your connection."), p =>
        {
            SettingsUi.Input(p, L.T("My city (empty = automatic)"), () => s.Location.City, v => s.Location.City = v, save);
            p.Note(L.T("That's it. Everything is in the tray menu → Haraka → Settings."));
        }));

        _skip = new PillButton(L.T("Skip"), Tone.Danger);
        _back = new PillButton(L.T("Back"), Tone.Touch);
        _next = new PillButton(L.T("Next"), Tone.Primary);
        _bar = new StepBar(_steps.Count, _skip, _back, _next) { Dock = DockStyle.Bottom, Height = LogicalToDeviceUnits(68) };
        Controls.Add(_host);
        Controls.Add(_bar);

        _skip.Click += (_, _) => Close();
        _back.Click += (_, _) => Go(_step - 1);
        _next.Click += (_, _) => { if (_step == _steps.Count - 1) Close(); else Go(_step + 1); };
        Go(0);
    }

    internal void Go(int step)
    {
        _step = Math.Clamp(step, 0, _steps.Count - 1);
        Focus();   // a text box that loses focus saves what you typed
        foreach (Control c in _host.Controls.Cast<Control>().ToList()) c.Dispose();
        var (title, intro, build) = _steps[_step];
        var page = new SettingsPage(title, intro, L.F("Step {0} of {1}", _step + 1, _steps.Count));
        build(page);
        _host.Controls.Add(page);
        _bar.Step = _step;
        _back.Enabled = _step > 0;
        _next.Text = _step == _steps.Count - 1 ? L.T("Done") : L.T("Next");
        _next.Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.DarkTitleBar(this, Ui.Sidebar); }

    /// <summary>The wizard's bottom bar: progress dots on one side, Skip / Back / Next on the other.</summary>
    sealed class StepBar : Panel
    {
        readonly int _count;
        readonly Control[] _buttons;
        int _step;

        public StepBar(int count, params Control[] buttons)
        {
            _count = count;
            _buttons = buttons;
            BackColor = Ui.Sidebar;
            DoubleBuffered = true;
            Controls.AddRange(buttons);
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int Step { get => _step; set { _step = value; Invalidate(); } }

        int Px(int v) => LogicalToDeviceUnits(v);

        protected override void OnLayout(LayoutEventArgs e)
        {
            int x = Width - Px(24);
            foreach (var b in _buttons.Reverse())   // Next at the far end, then Back, then Skip
            {
                x -= b.Width;
                var r = new Rectangle(x, (Height - b.Height) / 2, b.Width, b.Height);
                b.Bounds = Ui.Mirror(r, Width);
                x -= Px(8);
            }
            base.OnLayout(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.Smooth(g);
            using (var line = new Pen(Ui.Line, 1)) g.DrawLine(line, 0, 0, Width, 0);
            int x = Px(28), cy = Height / 2;
            for (int i = 0; i < _count; i++)
            {
                int w = i == _step ? Px(22) : Px(8);
                var dot = Ui.Mirror(new Rectangle(x, cy - Px(4), w, Px(8)), Width);
                using var path = Ui.Round(dot, Px(4));
                using var b = new SolidBrush(i == _step ? Ui.Mint : i < _step ? Ui.Mix(Ui.Mint, Ui.Sidebar, 0.55f) : Ui.FieldLine);
                g.FillPath(b, path);
                x += w + Px(6);
            }
        }
    }
}
