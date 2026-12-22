namespace Haraka;

/// <summary>
/// The after-work planner, in the settings window's style: a sidebar and five pages.
/// <list type="bullet">
/// <item>Tonight: the evening hour by hour, with study to start, the gym and football to tick off, and today's food.</item>
/// <item>This week: each day's main things, and the week's totals.</item>
/// <item>Lists: shopping (for home and the kitchen), home, work and personal tasks.</item>
/// <item>Food: what you ate against your target, one-click usual foods, your weight.</item>
/// <item>About me: age, height, weight and goal, and the shape of your week.</item>
/// </list>
/// Everything is saved as you go.
/// </summary>
public sealed class PlannerForm : Form
{
    public static readonly string[] Pages = { "tonight", "week", "lists", "food", "me" };
    internal static readonly string[] Lists = { "Shop", "Home", "Work", "Me" };

    readonly Settings _s;
    readonly EveningCoach _coach;
    readonly NavList _nav = new() { Dock = DockStyle.Left };
    readonly Panel _host = new() { Dock = DockStyle.Fill, BackColor = Ui.Window };
    readonly (string Title, Action<Graphics, RectangleF, Color> Icon, Func<SettingsPage> Build)[] _builders;
    SettingsPage? _page;
    int _index = -1;
    string _focusAfter = "";   // a text field to focus once the page is rebuilt ("add-task")

    public PlannerForm(Settings s, EveningCoach coach)
    {
        _s = s;
        _coach = coach;
        Ui.AllowDarkApp();
        SettingsUi.Style(this, L.T("Haraka — after work"), new Size(900, 660));
        Ui.HandMirrored(this);
        if (L.Rtl) _nav.Dock = DockStyle.Right;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(LogicalToDeviceUnits(900), LogicalToDeviceUnits(660));
        MinimumSize = new Size(LogicalToDeviceUnits(720), LogicalToDeviceUnits(480));
        _nav.Width = LogicalToDeviceUnits(220);
        _nav.Footer = L.T("Plans around your prayers");
        _nav.Subtitle = L.T("After work");
        _builders = new (string, Action<Graphics, RectangleF, Color>, Func<SettingsPage>)[]
        {
            (L.T("Tonight"), NavList.Glyph("\uE787"), Tonight),
            (L.T("This week"), NavList.Glyph("\uE8BF"), Week),
            (L.T("Lists"), NavList.Glyph("\uE9D5"), ListsPage),
            (L.T("Food"), NavList.Glyph("\uEB51"), Food),
            (L.T("About me"), NavList.Glyph("\uE77B"), Me),
        };
        foreach (var b in _builders) _nav.Add(new NavList.Item(b.Title, b.Icon));
        _nav.SelectedIndexChanged += (_, _) => { if (_nav.SelectedIndex != _index) ShowPage(_nav.SelectedIndex); };
        Controls.Add(_host);
        Controls.Add(_nav);
        _coach.Changed += OnChanged;
        FormClosed += (_, _) => _coach.Changed -= OnChanged;
        ShowPage(0);
    }

    /// <summary>Opens a page by name ("tonight", "week", "lists", "food", "me").</summary>
    public void Open(string page)
    {
        int i = Array.IndexOf(Pages, page);
        ShowPage(i < 0 ? 0 : i);
    }

    void OnChanged()
    {
        // "About me" is a form you're typing in: it isn't rebuilt under your fingers.
        // Later, not now: the button or switch that caused this is still handling its click.
        if (!IsDisposed && IsHandleCreated && _index is >= 0 and not 4) BeginInvoke(() => { if (!IsDisposed) ShowPage(_index); });
    }

    void ShowPage(int index)
    {
        int scroll = index == _index && _page is not null ? -_page.AutoScrollPosition.Y : 0;
        _index = index;
        var page = _builders[index].Build();
        _host.SuspendLayout();
        _host.Controls.Add(page);
        _page?.Dispose();
        _page = page;
        _host.ResumeLayout();
        if (scroll > 0) page.AutoScrollPosition = new Point(0, scroll);
        _nav.SelectedIndex = index;
    }

    void Changed() { _s.Save(); _coach.Replan(); }

    static PillButton Button(string text, Tone tone, Action click)
    {
        var b = new PillButton(text, tone);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Several controls side by side as one row editor.</summary>
    internal static Control Group(params Control[] controls)
    {
        var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Ui.Card, Margin = Padding.Empty, Padding = Padding.Empty };
        foreach (var c in controls) { c.Margin = new Padding(4, 0, 4, 0); p.Controls.Add(c); }
        p.PerformLayout();
        p.Size = p.PreferredSize;
        return p;
    }

    static TextField Field(int width, string placeholder = "")
    {
        var f = new TextField();
        f.Width = f.LogicalToDeviceUnits(width);
        if (placeholder.Length > 0) f.Box.PlaceholderText = placeholder;
        return f;
    }

    static string Range(Block b) => $"{b.From:t} – {b.To:t}";

    // ---------- Tonight ----------

    SettingsPage Tonight()
    {
        var plan = _coach.Today;
        var rec = History.Today();
        string subtitle = L.Day(plan.Day.DayOfWeek) + "  ·  " + (plan.Has(BlockKind.Football) ? L.T("football night")
            : plan.Has(BlockKind.Gym) ? L.T("gym day") : plan.DayOff ? L.T("day off") : L.T("a work evening"));
        var p = new SettingsPage(plan.DayOff ? L.T("Your day") : L.T("Tonight"), subtitle, L.T("AFTER WORK"));

        var energy = _coach.Energy();
        int studyGoal = plan.Minutes(BlockKind.Study);
        p.Heading(L.T("Today so far"));
        p.Row(L.T("Food"), Button(L.T("Log food"), Tone.Touch, () => ShowPage(3)), energy.Target > 0
            ? L.F("{0} of {1} kcal · protein {2} of {3} g", energy.Eaten.ToString("N0"), energy.Target.ToString("N0"), energy.Protein, energy.ProteinTarget)
            : L.T("Add your age, height and weight (About me) for a calorie target."));
        var studyButton = _coach.StudyingSince is null
            ? Button(L.T("Start studying"), Tone.Primary, _coach.StartStudy)
            : Button(L.F("Stop ({0})", MenuHelpers.Span(_coach.Studied)), Tone.Danger, _coach.StopStudy);
        p.Row(L.T("Study"), studyButton, L.F("{0} of {1} min today", rec.StudyMinutes, studyGoal));

        p.Heading(L.T("The plan"));
        var now = Clock.Now;
        foreach (var b in plan.Blocks)
        {
            string title = $"{Range(b)}   {b.Title}" + (b.From <= now && now < b.To && b.Kind != BlockKind.Prayer ? "   ◀ " + L.T("now") : "");
            Control? editor = b.Kind switch
            {
                BlockKind.Gym => Tick(rec.Gym, BlockKind.Gym, L.T("Went")),
                BlockKind.Football => Tick(rec.Football, BlockKind.Football, L.T("Played")),
                BlockKind.Errands => Button(L.T("Open list"), Tone.Touch, () => ShowPage(2)),
                _ => null,
            };
            p.Row(title, editor, b.Detail.Length > 0 ? b.Detail : null);
        }
        if (plan.DidNotFit.Count > 0)
            p.Note(L.F("Didn't fit today: {0}. Try a shorter study block or an earlier dinner (About me).",
                string.Join(", ", plan.DidNotFit.Select(KindName))));
        return p;
    }

    Control Tick(string state, BlockKind kind, string done) => state switch
    {
        "done" => Button("✓ " + done, Tone.Primary, () => _coach.Mark(kind, "")),
        "skipped" => Button(L.T("Skipped"), Tone.Danger, () => _coach.Mark(kind, "")),
        _ => Group(Button(L.T("Skip"), Tone.Danger, () => _coach.Mark(kind, "skipped")), Button(done, Tone.Touch, () => _coach.Mark(kind, "done"))),
    };

    static string KindName(BlockKind k) => k switch
    {
        BlockKind.Gym => L.T("Gym"),
        BlockKind.Study => L.T("Study"),
        BlockKind.Errands => L.T("Groceries"),
        BlockKind.Family => L.T("Family time"),
        BlockKind.Games => L.T("League"),
        _ => k.ToString(),
    };

    // ---------- This week ----------

    SettingsPage Week()
    {
        var p = new SettingsPage(L.T("This week"), L.T("The same rhythm every week, so it becomes a habit."), L.T("AFTER WORK"));
        var today = Clock.Now.Date;
        var plans = Enumerable.Range(0, 7).Select(i => _coach.Plan(today.AddDays(i))).ToList();
        int gym = plans.Count(x => x.Has(BlockKind.Gym)), football = plans.Count(x => x.Has(BlockKind.Football));
        double study = plans.Sum(x => x.Minutes(BlockKind.Study)) / 60.0, games = plans.Sum(x => x.Minutes(BlockKind.Games)) / 60.0;
        p.Heading(L.T("Next 7 days"));
        p.Row(L.F("{0} gym · {1} football · {2} h study · {3} h League", gym, football, study.ToString("0.#"), games.ToString("0.#")), null,
            L.T("Fat loss comes mostly from food; the gym keeps your muscle while you lose it, football is your cardio."));
        foreach (var plan in plans)
        {
            var main = plan.Blocks.Where(b => b.Kind is BlockKind.Gym or BlockKind.Football or BlockKind.Errands or BlockKind.Games)
                .Select(b => $"{b.Title} {b.From:t}").ToList();
            int st = plan.Minutes(BlockKind.Study);
            if (st > 0) main.Add(L.F("study {0} min", st));
            string day = plan.Day == today ? L.T("Today") : $"{L.Day(plan.Day.DayOfWeek)} {plan.Day.Day}";
            p.Row(day + (plan.DayOff ? "  ·  " + L.T("day off") : ""), null, main.Count > 0 ? string.Join("  ·  ", main) : L.T("Rest and family"));
        }
        p.Heading(L.T("Why this shape"));
        p.Note(L.T("Gym three times a week, full body, never on a football day. Study a little every work evening (it adds up to more than one long weekend session), more on days off. League when the next day is off, after the important things, with a stop time. The weekly shop on Thursday. Change any of it under About me."));
        return p;
    }

    // ---------- Lists ----------

    static string ListName(string list) => list switch
    {
        "Shop" => L.T("Shopping (home and kitchen)"),
        "Home" => L.T("Home"),
        "Work" => L.T("Work"),
        _ => L.T("Personal"),
    };

    SettingsPage ListsPage()
    {
        var p = new SettingsPage(L.T("Lists"), L.T("Shopping for home and the kitchen, and the things to do. Ticked items go the next day."), L.T("AFTER WORK"));
        var text = Field(250, L.T("What to buy or do"));
        var which = new Picker();
        foreach (var l in Lists) which.Items.Add(l == "Shop" ? L.T("Shopping") : ListName(l));
        which.Set(0);
        which.Width = which.LogicalToDeviceUnits(190);
        void Add()
        {
            if (text.Box.Text.Trim().Length == 0) return;
            _focusAfter = "add-task";
            _coach.AddTask(text.Box.Text, Lists[Math.Max(0, which.SelectedIndex)]);
        }
        text.Box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { Add(); e.SuppressKeyPress = true; } };
        p.Row(L.T("Add"), Group(text, which, Button(L.T("Add"), Tone.Primary, Add)));
        if (_focusAfter == "add-task") { _focusAfter = ""; BeginInvoke(() => text.Box.Focus()); }

        foreach (var list in Lists)
        {
            var items = _s.Evening.Tasks.Where(t => t.List == list).OrderBy(t => t.Done.Length > 0).ToList();
            if (items.Count == 0) continue;
            p.Heading($"{ListName(list)}  ({items.Count(t => t.Done.Length == 0)})");
            foreach (var t in items)
            {
                var done = new Toggle();
                done.Set(t.Done.Length > 0);
                done.CheckedChanged += (_, _) => _coach.Toggle(t);
                p.Row((t.Done.Length > 0 ? "✓ " : "") + t.Text, Group(Button(L.T("Remove"), Tone.Danger, () => _coach.Remove(t)), done));
            }
        }
        if (_s.Evening.Tasks.Count == 0) p.Note(L.T("Nothing yet. Ask your wife what the kitchen needs, and add it here as you hear it."));
        return p;
    }

    // ---------- Food ----------

    SettingsPage Food()
    {
        var e = _s.Evening;
        var energy = _coach.Energy();
        var rec = History.Today();
        var p = new SettingsPage(L.T("Food"), L.T("Estimates, good enough to steer by: watch the weekly trend of your weight."), L.T("AFTER WORK"));

        p.Heading(L.T("Today"));
        if (energy.Target > 0)
        {
            p.Row(L.F("{0} kcal left", energy.Left.ToString("N0")), null,
                L.F("Eaten {0} of {1} kcal · protein {2} of {3} g", energy.Eaten.ToString("N0"), energy.Target.ToString("N0"), energy.Protein, energy.ProteinTarget));
            p.Row(L.F("You burn about {0} kcal today", energy.Burn.ToString("N0")), null,
                L.F("Resting {0} · daily life {1} · exercise {2} (breaks, walks, gym, football)", energy.Bmr.ToString("N0"),
                    ((int)Math.Round(energy.Bmr * 0.25)).ToString("N0"), energy.ActiveKcal.ToString("N0")));
        }
        else p.Note(L.T("Add your age, height and weight under About me, and Haraka works out your targets."));

        var preset = new Picker();
        foreach (var (name, kcal, protein) in Nutrition.Presets) preset.Items.Add($"{L.T(name)}  ·  {kcal} kcal");
        preset.Set(0);
        preset.Width = preset.LogicalToDeviceUnits(300);
        p.Row(L.T("Usual food"), Group(preset, Button(L.T("Add"), Tone.Primary, () =>
        {
            var (name, kcal, protein) = Nutrition.Presets[Math.Max(0, preset.SelectedIndex)];
            _coach.Eat(L.T(name), kcal, protein);
        })));
        var what = Field(170, L.T("Something else"));
        var kcalField = Field(70, "kcal");
        var proteinField = Field(80, L.T("protein g"));
        p.Row(L.T("Other"), Group(what, kcalField, proteinField, Button(L.T("Add"), Tone.Touch, () =>
        {
            int.TryParse(kcalField.Box.Text, out int k);
            int.TryParse(proteinField.Box.Text, out int pr);
            _coach.Eat(what.Box.Text.Length > 0 ? what.Box.Text : L.T("Food"), k, pr);
        })));

        if (rec.Food.Count > 0)
        {
            p.Heading(L.T("Eaten today"));
            foreach (var f in Enumerable.Reverse(rec.Food).ToList())
                p.Row($"{f.At}   {f.Name}", Button(L.T("Remove"), Tone.Danger, () => _coach.Uneat(f)), L.F("{0} kcal · {1} g protein", f.Kcal, f.Protein));
        }

        p.Heading(L.T("Weight"));
        var weight = Field(90, "kg");
        if (rec.WeightKg > 0) weight.Box.Text = rec.WeightKg.ToString("0.0");
        var last = History.Range(Clock.Now.Date.AddDays(-28), Clock.Now.Date).Where(d => d.WeightKg > 0).ToList();
        string trend = last.Count >= 2
            ? L.F("{0} kg → {1} kg in {2} days", last[0].WeightKg.ToString("0.0"), last[^1].WeightKg.ToString("0.0"),
                (int)(DateTime.Parse(last[^1].Date) - DateTime.Parse(last[0].Date)).TotalDays)
            : L.T("Weigh in once a week, same day, morning, before breakfast.");
        p.Row(L.T("Today's weight"), Group(weight, Button(L.T("Save"), Tone.Primary, () =>
        {
            if (double.TryParse(weight.Box.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double kg))
                _coach.Weigh(kg);
        })), trend);
        if (e.Goal == "Lose") p.Note(L.T("Aim for about 0.5 kg a week. Faster usually costs muscle and comes back."));
        return p;
    }

    // ---------- About me ----------

    SettingsPage Me()
    {
        var e = _s.Evening;
        var p = new SettingsPage(L.T("About me"), L.T("For your calorie target and the shape of your week. Kept on this PC, never exported."), L.T("AFTER WORK"));
        Action save = Changed;

        p.Heading(L.T("You"));
        SettingsUi.Choice(p, L.T("Goal"), new[] { "Lose", "Maintain", "Gain" },
            v => v == "Lose" ? L.T("Lose fat") : v == "Gain" ? L.T("Build muscle") : L.T("Stay the same weight"), () => e.Goal, v => e.Goal = v, save);
        SettingsUi.Choice(p, L.T("Sex"), new[] { "Male", "Female" }, v => v == "Male" ? L.T("Male") : L.T("Female"), () => e.Sex, v => e.Sex = v, save);
        Number(p, L.T("Age"), () => e.Age, v => e.Age = (int)v, 14, 100, save);
        Number(p, L.T("Height (cm)"), () => e.HeightCm, v => e.HeightCm = (int)v, 120, 230, save);
        Number(p, L.T("Weight (kg)"), () => e.WeightKg, v => e.WeightKg = v, 30, 300, save);

        static IEnumerable<int> Times(int from, int to) { for (int t = from; t <= to; t += 30) yield return t; }
        string Day(int d) => d < 0 ? L.T("Off") : L.Day((DayOfWeek)d);

        p.Heading(L.T("Football"));
        SettingsUi.Choice(p, L.T("Day"), new[] { -1 }.Concat(Enumerable.Range(0, 7)), Day,
            () => e.FootballDays == 0 ? -1 : Enumerable.Range(0, 7).First(d => (e.FootballDays & (1 << d)) != 0),
            v => e.FootballDays = v < 0 ? 0 : 1 << v, save);
        SettingsUi.Choice(p, L.T("Starts at"), Times(17 * 60, 23 * 60), MenuHelpers.Clock, () => e.FootballMinutes, v => e.FootballMinutes = v, save);
        SettingsUi.Choice(p, L.T("Length"), new[] { 60, 90, 120, 150 }, SettingsUi.Minutes, () => e.FootballLength, v => e.FootballLength = v, save);

        p.Heading(L.T("Gym days"));
        for (int d = 0; d < 7; d++)
        {
            int bit = 1 << d;
            SettingsUi.Check(p, L.Day((DayOfWeek)d), () => (e.GymDays & bit) != 0, v => e.GymDays = v ? e.GymDays | bit : e.GymDays & ~bit, save);
        }
        SettingsUi.Choice(p, L.T("Time in the gym"), new[] { 45, 60, 75, 90 }, SettingsUi.Minutes, () => e.GymLength, v => e.GymLength = v, save);
        p.Note(L.T("Starting out: three full-body sessions (A and B in turn) are plenty. The plan adds 30 minutes for the way there and back."));

        p.Heading(L.T("Study"));
        SettingsUi.Input(p, L.T("What I'm studying"), () => e.StudyTopic, v => e.StudyTopic = v, save, L.T("e.g. AZ-204"));
        SettingsUi.Choice(p, L.T("On a work evening"), new[] { 60, 75, 90, 120 }, SettingsUi.Minutes,
            () => Math.Max(EveningPlan.MinStudy, e.StudyWorkday), v => e.StudyWorkday = v, save);
        SettingsUi.Choice(p, L.T("On a day off"), new[] { 60, 90, 120, 180 }, SettingsUi.Minutes,
            () => Math.Max(EveningPlan.MinStudy, e.StudyDayOff), v => e.StudyDayOff = v, save);
        p.Note(L.T("At least an hour every day, football night included: consistency is what makes it stick."));

        p.Heading(L.T("Evenings"));
        SettingsUi.Choice(p, L.T("Dinner at"), Times(18 * 60, 22 * 60), MenuHelpers.Clock, () => e.DinnerMinutes, v => e.DinnerMinutes = v, save);
        SettingsUi.Choice(p, L.T("Family time"), new[] { 0, 30, 45, 60, 90, 120 }, v => v == 0 ? L.T("Off") : SettingsUi.Minutes(v),
            () => e.FamilyMinutes, v => e.FamilyMinutes = v, save);
        SettingsUi.Choice(p, L.T("Weekly shop"), new[] { -1 }.Concat(Enumerable.Range(0, 7)), d => d < 0 ? L.T("When the list is long") : L.Day((DayOfWeek)d),
            () => e.ShopDay, v => e.ShopDay = v, save);
        SettingsUi.Choice(p, L.T("League on a work night"), new[] { 0, 30, 60, 90 }, v => v == 0 ? L.T("None") : SettingsUi.Minutes(v),
            () => e.GamesWorkday, v => e.GamesWorkday = v, save);
        SettingsUi.Choice(p, L.T("League on a day off"), new[] { 0, 60, 90, 120, 180, 240 }, v => v == 0 ? L.T("None") : SettingsUi.Minutes(v),
            () => e.GamesDayOff, v => e.GamesDayOff = v, save);
        p.Note(L.T("A day off counts from the evening before (Thursday night, before Friday). Bedtime comes from Prayer → Wind-down."));
        return p;
    }

    static void Number(SettingsPage p, string label, Func<double> get, Action<double> set, double min, double max, Action changed) =>
        SettingsUi.Input(p, label, () => get() > 0 ? get().ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) : "",
            v =>
            {
                if (double.TryParse(v.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x)
                    && x >= min && x <= max) set(x);
            }, changed);

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.DarkTitleBar(this, Ui.Sidebar); }

    /// <summary>
    /// Haraka.exe --planner-preview &lt;folder&gt;: a PNG of every page, on a Monday (football) and a Thursday evening,
    /// with a sample profile, list and meals. Reads your settings for the location; saves nothing.
    /// </summary>
    internal static void RenderPreview(string dir)
    {
        Directory.CreateDirectory(dir);
        Settings.DisableSaving = true;
        History.UseForTests(new List<DayRecord>());
        var s = Settings.Load();
        s.Evening = new EveningSettings { Age = 30, HeightCm = 178, WeightKg = 90, StudyTopic = "AZ-204" };
        foreach (var (text, list) in new[] { ("Tomatoes, 2 kg", "Shop"), ("Rice, 5 kg", "Shop"), ("Cooking oil", "Shop"), ("Fix the bathroom tap", "Home"), ("Renew car licence", "Me") })
            s.Evening.Tasks.Add(new TaskItem { Text = text, List = list, Added = "2026-12-20" });
        Func<DateTime, PrayerDay?> times = day => s.Location.Place.Length == 0 ? null
            : PrayerTimes.Compute(day, s.Location.Lat, s.Location.Lon, TimeZoneInfo.Local.GetUtcOffset(day), PrayerTimes.Resolve(s.Prayers.Method, s.Location.Place));
        foreach (var (name, at) in new[] { ("monday", new DateTime(2026, 12, 21, 18, 10, 0)), ("thursday", new DateTime(2026, 12, 24, 17, 40, 0)) })
        {
            using var clock = Clock.Use(new FakeClock(at));
            var coach = new EveningCoach(s, new Attention { Headless = true }, times);
            var rec = History.Today();
            rec.Food.Clear();
            rec.ExerciseSeconds = 14 * 60;
            coach.Eat(L.T("Foul sandwich"), 300, 12);
            coach.Eat(L.T("Grilled chicken breast, 200 g"), 330, 62);
            coach.Eat(L.T("Rice, 1 cup"), 200, 4);
            using var form = new PlannerForm(s, coach) { StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) };
            form.Show();
            for (int i = 0; i < Pages.Length; i++)
            {
                form.ShowPage(i);
                SettingsForm.Snapshot(form, Path.Combine(dir, $"planner-{name}-{i + 1}-{Pages[i]}.png"));
            }
        }
    }
}
