namespace Haraka;

/// <summary>
/// Building blocks for the settings window and the first-run setup, in the app's dark look: a vertical page of rows
/// (a check box, a label with a drop-down, a text box, a note), each saving as soon as it changes.
/// </summary>
internal static class SettingsUi
{
    public static readonly Color Back = Color.FromArgb(24, 27, 38), Field = Color.FromArgb(44, 49, 66), Text = Color.FromArgb(240, 242, 247),
                                 Muted = Color.FromArgb(160, 170, 192), Mint = Color.FromArgb(79, 209, 165);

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

    /// <summary>A page: rows stacked from the top, scrolling when they don't fit.</summary>
    public static FlowLayoutPanel Page() => new()
    {
        Dock = DockStyle.Fill,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoScroll = true,
        Padding = new Padding(16, 12, 16, 12),
        BackColor = Back,
    };

    public static void Heading(Control page, string text) => page.Controls.Add(new Label
    {
        Text = text, AutoSize = true, Font = new Font("Segoe UI Semibold", 11f), ForeColor = Mint, Margin = new Padding(0, 10, 0, 4),
    });

    public static void Note(Control page, string text) => page.Controls.Add(new Label
    {
        Text = text, AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = Muted, Margin = new Padding(0, 2, 0, 8),
    });

    public static CheckBox Check(Control page, string text, Func<bool> get, Action<bool> set, Action changed)
    {
        var c = new CheckBox { Text = text, Checked = get(), AutoSize = true, ForeColor = Text, Margin = new Padding(0, 4, 0, 4) };
        c.CheckedChanged += (_, _) => { set(c.Checked); changed(); };
        page.Controls.Add(c);
        return c;
    }

    public static ComboBox Choice<T>(Control page, string label, IEnumerable<T> values, Func<T, string> name, Func<T> get, Action<T> set, Action changed)
        where T : notnull
    {
        var row = Row(page, label);
        var items = values.ToList();
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, BackColor = Field, ForeColor = Text, FlatStyle = FlatStyle.Flat };
        foreach (var v in items) box.Items.Add(name(v));
        int at = items.FindIndex(v => EqualityComparer<T>.Default.Equals(v, get()));
        if (at < 0) { box.Items.Add(name(get())); items.Add(get()); at = items.Count - 1; }   // a value set by hand: keep it
        box.SelectedIndex = at;
        box.SelectedIndexChanged += (_, _) => { if (box.SelectedIndex >= 0) { set(items[box.SelectedIndex]); changed(); } };
        row.Controls.Add(box);
        return box;
    }

    public static TextBox Input(Control page, string label, Func<string> get, Action<string> set, Action changed, int width = 300)
    {
        var row = Row(page, label);
        var box = new TextBox { Text = get(), Width = width, BackColor = Field, ForeColor = Text, BorderStyle = BorderStyle.FixedSingle };
        void Commit() { if (box.Text.Trim() != get()) { set(box.Text.Trim()); changed(); } }
        box.Leave += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { Commit(); e.SuppressKeyPress = true; } };
        row.Controls.Add(box);
        return box;
    }

    static FlowLayoutPanel Row(Control page, string label)
    {
        var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 3, 0, 3), BackColor = Back };
        row.Controls.Add(new Label { Text = label, Width = 220, AutoEllipsis = true, ForeColor = Text, TextAlign = ContentAlignment.MiddleLeft, Height = 26 });
        page.Controls.Add(row);
        return row;
    }

    public static Button Button(string text, Tone tone)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI Semibold", 9.5f), Cursor = Cursors.Hand, Height = 32, Width = 120 };
        Tones.Apply(b, tone, Mint, Back);
        return b;
    }

    public static string Minutes(int v) => L.F("{0} min", v);

    // ---- pages shared by the settings window and the first-run setup ----

    public static void WorkdayRows(Control p, Settings s, Action changed)
    {
        Choice(p, L.T("Workday starts at"), new[] { 7 * 60, 7 * 60 + 30, 8 * 60, 8 * 60 + 30, 9 * 60, 9 * 60 + 30, 10 * 60 }, MenuHelpers.Clock,
            () => s.Workday.StartMinutes, v => s.Workday.StartMinutes = v, changed);
        Choice(p, L.T("Workday ends at"), new[] { 15 * 60 + 30, 16 * 60, 16 * 60 + 30, 17 * 60, 17 * 60 + 30, 18 * 60 }, MenuHelpers.Clock,
            () => s.Workday.EndMinutes, v => s.Workday.EndMinutes = v, changed);
        Choice(p, L.T("Workdays"), new[] { -1, WorkWeek.SunToThu, WorkWeek.MonToFri },
            v => v == -1 ? L.T("Automatic (from your country)") : v == WorkWeek.SunToThu ? L.T("Sunday to Thursday") : v == WorkWeek.MonToFri ? L.T("Monday to Friday") : L.T("Your own days (tray menu)"),
            () => s.Workday.Days, v => s.Workday.Days = v, changed);
    }

    public static void FeatureRows(Control p, Settings s, Action changed)
    {
        Check(p, L.T("Exercise breaks every 30 minutes"), () => s.Breaks.Enabled, v => s.Breaks.Enabled = v, changed);
        Check(p, L.T("Daily routine (lunch, eye rest, wrap-up…)"), () => s.Routine.Enabled, v => s.Routine.Enabled = v, changed);
        Check(p, L.T("Water reminders"), () => s.Water.Enabled, v => s.Water.Enabled = v, changed);
        Check(p, L.T("Athan at prayer time"), () => s.Prayers.Athan, v => s.Prayers.Athan = v, changed);
        Check(p, L.T("Morning and evening azkar"), () => s.Azkar.Enabled, v => s.Azkar.Enabled = v, changed);
        Check(p, L.T("Quran and sunnah reminders"), () => s.Faith.Enabled, v => s.Faith.Enabled = v, changed);
        Check(p, L.T("Stretch break after each game"), () => s.Games.AfterGameBreak, v => s.Games.AfterGameBreak = v, changed);
    }

    public static void GearRows(Control p, Settings s, Action changed)
    {
        foreach (var (gear, name, unlocks) in GearInfo.Items)
            Check(p, $"{L.T(name)}  ·  {L.F("Unlocks: {0}", L.T(unlocks))}", () => s.Training.Gear.HasFlag(gear),
                v => s.Training.Gear = v ? s.Training.Gear | gear : s.Training.Gear & ~gear, changed);
    }
}

/// <summary>
/// Every setting in one window, a page per feature, each change saved at once. The tray menus keep the quick actions
/// (take a break now, I drank a glass, test the athan); this window is for setting things up.
/// </summary>
public sealed class SettingsForm : Form
{
    readonly Settings _s;
    readonly Action _changed;
    readonly TabControl _tabs;

    public int PageCount => _tabs.TabPages.Count;

    /// <param name="changed">Something changed (the tray app refreshes sounds, icons and the status line).</param>
    /// <param name="restart">Restarts Haraka (a new language).</param>
    public SettingsForm(Settings s, Action changed, Action restart)
    {
        _s = s;
        _changed = () => { s.Save(); changed(); };
        SettingsUi.Style(this, L.T("Haraka settings"), new Size(640, 560));
        _tabs = new TabControl { Dock = DockStyle.Fill, RightToLeftLayout = L.Rtl, Padding = new Point(12, 6) };
        Controls.Add(_tabs);

        Add(L.T("Features"), p =>
        {
            SettingsUi.Note(p, L.T("Switch off what you don't need. A feature that's off shows no cards, and its tray icon goes away."));
            SettingsUi.FeatureRows(p, s, _changed);
        });
        Add(L.T("Workday"), p =>
        {
            SettingsUi.WorkdayRows(p, s, _changed);
            SettingsUi.Choice(p, L.T("Lunch reminder"), new[] { -1, 12 * 60, 12 * 60 + 30, 13 * 60, 13 * 60 + 30, 14 * 60, 14 * 60 + 30, 15 * 60 },
                v => v < 0 ? L.T("Off") : MenuHelpers.Clock(v), () => s.Workday.LunchMinutes, v => s.Workday.LunchMinutes = v, _changed);
            SettingsUi.Heading(p, L.T("Daily routine"));
            SettingsUi.Check(p, L.T("Eye rest every 20 minutes (20-20-20)"), () => s.Routine.EyeRest, v => s.Routine.EyeRest = v, _changed);
            SettingsUi.Check(p, L.T("Stand up on audio-only calls"), () => s.Routine.StandOnCalls, v => s.Routine.StandOnCalls = v, _changed);
            SettingsUi.Check(p, L.T("Weekly desk check"), () => s.Routine.DeskCheck, v => s.Routine.DeskCheck = v, _changed);
            SettingsUi.Check(p, L.T("End-of-day wrap-up"), () => s.Routine.WrapUp, v => s.Routine.WrapUp = v, _changed);
            SettingsUi.Input(p, L.T("Calendar link (free/busy ICS)"), () => s.Routine.CalendarUrl, v => s.Routine.CalendarUrl = v, _changed);
        });
        Add(L.T("Breaks"), p =>
        {
            SettingsUi.Choice(p, L.T("Sit interval"), new[] { 25, 30, 45, 60 }, SettingsUi.Minutes, () => s.Breaks.SitMinutes, v => s.Breaks.SitMinutes = v, _changed);
            SettingsUi.Choice(p, L.T("Break length"), new[] { 2, 3, 5 }, SettingsUi.Minutes, () => s.Breaks.BreakMinutes, v => s.Breaks.BreakMinutes = v, _changed);
            SettingsUi.Choice(p, L.T("Snooze"), new[] { 3, 5, 10 }, SettingsUi.Minutes, () => s.Breaks.SnoozeMinutes, v => s.Breaks.SnoozeMinutes = v, _changed);
            SettingsUi.Check(p, L.T("Office mode (nothing on the floor)"), () => s.Training.Office, v => s.Training.Office = v, _changed);
            SettingsUi.Heading(p, L.T("My equipment"));
            SettingsUi.GearRows(p, s, _changed);
        });
        Add(L.T("Water"), p =>
        {
            SettingsUi.Choice(p, L.T("Daily goal"), new[] { 0, 1000, 1500, 2000, 2500 },
                ml => ml == 0 ? L.T("Automatic (from the weather)") : L.F("{0} L", (ml / 1000.0).ToString("0.0")),
                () => s.Water.GoalMlOverride, v => s.Water.GoalMlOverride = v, _changed);
            SettingsUi.Choice(p, L.T("Remind me from"), new[] { 6, 7, 8, 9, 10, 11, 12 }.Select(h => h * 60), MenuHelpers.Clock,
                () => s.Water.FromMinutes, v => s.Water.FromMinutes = v, _changed);
            SettingsUi.Choice(p, L.T("Until"), new[] { 20, 21, 22, 23, 24 }.Select(h => h * 60), MenuHelpers.Clock,
                () => s.Water.UntilMinutes, v => s.Water.UntilMinutes = v, _changed);
            SettingsUi.Check(p, L.T("Water sound"), () => s.Water.Sound, v => s.Water.Sound = v, _changed);
            SettingsUi.Input(p, L.T("My city (empty = automatic)"), () => s.Location.City, v => s.Location.City = v, _changed);
        });
        Add(L.T("Prayer"), p =>
        {
            SettingsUi.Choice(p, L.T("Calculation method"), new[] { PrayerTimes.Auto }.Concat(PrayerTimes.Methods.Select(x => x.Name)),
                n => n == PrayerTimes.Auto ? L.T("Automatic (by country)") : L.T(n), () => s.Prayers.Method, v => s.Prayers.Method = v, _changed);
            SettingsUi.Choice(p, L.T("Heads-up before prayers"), new[] { 0, 5, 10, 15, 20 },
                v => v == 0 ? L.T("Off") : L.F("{0} minutes before", v), () => s.Prayers.HeadsUpMinutes, v => s.Prayers.HeadsUpMinutes = v, _changed);
            SettingsUi.Choice(p, L.T("Before Jumu'ah (Fridays)"), new[] { 0, 20, 30, 45, 60 },
                v => v == 0 ? L.T("Same as other prayers") : L.F("{0} minutes before", v), () => s.Prayers.JumuahHeadsUpMinutes, v => s.Prayers.JumuahHeadsUpMinutes = v, _changed);
            SettingsUi.Heading(p, L.T("Athan in meetings"));
            SettingsUi.Choice(p, L.T("Length"), new[] { 8, 10, 12, 15, 18, 22, 26 }, v => L.F("First {0} seconds", v),
                () => s.Prayers.MeetingSeconds, v => s.Prayers.MeetingSeconds = v, _changed);
            SettingsUi.Choice(p, L.T("Volume"), new[] { 10, 15, 25, 35, 50 }, v => L.F("Volume {0}%", v),
                () => s.Prayers.MeetingVolume, v => s.Prayers.MeetingVolume = v, _changed);
            SettingsUi.Heading(p, L.T("Quran and sunnah"));
            SettingsUi.Choice(p, L.T("Daily reading"), new[] { 0, 1, 2, 4, 5, 10, 20 },
                v => v == 0 ? L.T("Off") : v == 20 ? L.T("One juz' (20 pages)") : L.F("{0} pages", v), () => s.Faith.QuranPages, v => s.Faith.QuranPages = v, _changed);
            SettingsUi.Choice(p, L.T("Remind me after"), Enum.GetNames<Prayer>(), n => L.T(n), () => s.Faith.QuranAfter, v => s.Faith.QuranAfter = v, _changed);
            SettingsUi.Check(p, L.T("Duha reminder"), () => s.Faith.Duha, v => s.Faith.Duha = v, _changed);
            SettingsUi.Check(p, L.T("Sunnah prayers on the athan card"), () => s.Faith.Sunnah, v => s.Faith.Sunnah = v, _changed);
            SettingsUi.Choice(p, L.T("Wind-down before bed"), new[] { -1, 21 * 60 + 30, 22 * 60, 22 * 60 + 30, 23 * 60, 23 * 60 + 30, 24 * 60 },
                v => v < 0 ? L.T("Off") : L.F("Bedtime {0}", MenuHelpers.Clock(v % (24 * 60))), () => s.Faith.BedtimeMinutes, v => s.Faith.BedtimeMinutes = v, _changed);
        });
        Add(L.T("Calls and games"), p =>
        {
            SettingsUi.Choice(p, L.T("A call is"), new[] { "Any", "Teams" },
                v => v == "Teams" ? L.T("Microsoft Teams only") : L.T("Any app using the microphone or camera"),
                () => s.Detect.CallApps, v => s.Detect.CallApps = v, _changed);
            SettingsUi.Note(p, L.T("In a call: no exercise window, only small cards meant for calls; the athan plays quietly."));
            SettingsUi.Check(p, L.T("Nothing pops up while I present or share my screen"), () => s.Detect.QuietWhenPresenting, v => s.Detect.QuietWhenPresenting = v, _changed);
            SettingsUi.Note(p, L.T("Covers full-screen apps, presentation mode, and the sharing bars of Teams, Zoom and browsers."));
            SettingsUi.Heading(p, L.T("Games"));
            SettingsUi.Check(p, L.T("Any game running full screen counts as a game"), () => s.Games.FullScreen, v => s.Games.FullScreen = v, _changed);
            SettingsUi.Input(p, L.T("Game programs (comma-separated)"), () => string.Join(", ", s.Games.Processes),
                v => s.Games.Processes = v.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), _changed);
            SettingsUi.Choice(p, L.T("Only after games of at least"), new[] { 0, 5, 10, 15, 20 }, v => v == 0 ? L.T("Any length") : SettingsUi.Minutes(v),
                () => s.Games.MinMinutes, v => s.Games.MinMinutes = v, _changed);
        });
        Add(L.T("App"), p =>
        {
            SettingsUi.Choice(p, L.T("Notification sound"), Sounds.Themes, t => L.T(t), () => s.App.SoundTheme,
                v => { s.App.SoundTheme = Sounds.Theme = v; Sounds.Play(SoundCue.BreakStart); }, _changed);
            SettingsUi.Choice(p, L.T("Language"), new[] { "" }.Concat(L.Languages.Select(l => l.Code)),
                c => c == "" ? L.T("Automatic (Windows' language)") : L.Languages.First(l => l.Code == c).Name,
                () => s.App.Language, v => { s.App.Language = v; s.Save(); restart(); }, _changed);
            SettingsUi.Check(p, L.T("Start with Windows"), () => AutoStart.IsEnabled, AutoStart.Set, () => { });
            var setup = SettingsUi.Button(L.T("Run the setup again"), Tone.Touch);
            setup.Width = 200;
            setup.Margin = new Padding(0, 14, 0, 0);
            setup.Click += (_, _) => SetupWizard.Run(s, changed);
            p.Controls.Add(setup);
        });
    }

    void Add(string title, Action<FlowLayoutPanel> build)
    {
        var page = new TabPage(title) { BackColor = SettingsUi.Back, ForeColor = SettingsUi.Text };
        var panel = SettingsUi.Page();
        build(panel);
        page.Controls.Add(panel);
        _tabs.TabPages.Add(page);
    }
}

/// <summary>
/// The first start: four short steps (your day, what you own, what you want, where you are) instead of a balloon that
/// says "right-click the tray icon". Everything can be changed later in the settings window.
/// </summary>
public sealed class SetupWizard : Form
{
    readonly Panel _host = new() { Dock = DockStyle.Fill, BackColor = SettingsUi.Back };
    readonly List<(string Title, Action<FlowLayoutPanel> Build)> _steps = new();
    readonly Label _title = new() { Dock = DockStyle.Top, Height = 48, Font = new Font("Segoe UI Semibold", 14f), ForeColor = SettingsUi.Mint, Padding = new Padding(16, 12, 16, 0) };
    readonly Button _back, _next, _skip;
    int _step;

    public static void Run(Settings s, Action changed) => new SetupWizard(s, changed).Show();

    SetupWizard(Settings s, Action changed)
    {
        Action save = () => { s.Save(); changed(); };
        SettingsUi.Style(this, L.T("Welcome to Haraka"), new Size(600, 520));
        _steps.Add((L.T("Your day"), p =>
        {
            SettingsUi.Note(p, L.T("Haraka gets you moving every 30 minutes, with a stronger workout at the end of the day. When does your workday run?"));
            SettingsUi.WorkdayRows(p, s, save);
        }));
        _steps.Add((L.T("What you own"), p =>
        {
            SettingsUi.Note(p, L.T("Nothing is needed: a door frame is enough. Tick what you have and the workouts use it."));
            SettingsUi.GearRows(p, s, save);
            SettingsUi.Check(p, L.T("Office mode (nothing on the floor)"), () => s.Training.Office, v => s.Training.Office = v, save);
        }));
        _steps.Add((L.T("What you want"), p => SettingsUi.FeatureRows(p, s, save)));
        _steps.Add((L.T("Where you are"), p =>
        {
            SettingsUi.Note(p, L.T("Your city sets the weather (for water) and the prayer times. Leave it empty to find it from your connection."));
            SettingsUi.Input(p, L.T("My city (empty = automatic)"), () => s.Location.City, v => s.Location.City = v, save);
            SettingsUi.Note(p, L.T("That's it. Everything is in the tray menu → Haraka → Settings."));
        }));

        _skip = SettingsUi.Button(L.T("Skip"), Tone.Danger);
        _back = SettingsUi.Button(L.T("Back"), Tone.Touch);
        _next = SettingsUi.Button(L.T("Next"), Tone.Primary);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 10, 12, 10), BackColor = SettingsUi.Back };
        bar.Controls.AddRange(new Control[] { _next, _back, _skip });   // right to left: Next at the end of the row
        Controls.Add(_host);
        Controls.Add(_title);
        Controls.Add(bar);

        _skip.Click += (_, _) => Close();
        _back.Click += (_, _) => Go(_step - 1);
        _next.Click += (_, _) => { if (_step == _steps.Count - 1) Close(); else Go(_step + 1); };
        Go(0);
    }

    void Go(int step)
    {
        _step = Math.Clamp(step, 0, _steps.Count - 1);
        Focus();   // a text box that loses focus saves what you typed
        _host.Controls.Clear();
        var page = SettingsUi.Page();
        _steps[_step].Build(page);
        _host.Controls.Add(page);
        _title.Text = $"{_step + 1}/{_steps.Count}  ·  {_steps[_step].Title}";
        _back.Enabled = _step > 0;
        _next.Text = _step == _steps.Count - 1 ? L.T("Done") : L.T("Next");
    }
}
