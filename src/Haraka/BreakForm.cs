using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Haraka;

public enum BreakResult { Completed, Snoozed, Skipped }

/// <summary>The "time to move" window: a few guided exercises, then a walk.</summary>
public sealed class BreakForm : Form
{
    static readonly Color Bg = Color.FromArgb(24, 27, 38);
    static readonly Color Card = Color.FromArgb(44, 49, 66);
    static readonly Color Accent = Color.FromArgb(79, 209, 165);
    static readonly Color TextMain = Color.FromArgb(240, 242, 247);
    static readonly Color TextMuted = Color.FromArgb(150, 158, 178);

    /// <summary>How long the pause between the two sides of a one-side-at-a-time exercise lasts.</summary>
    internal const int SwitchSeconds = 6;

    /// <summary>
    /// Prep: the "get ready" pause shown before each exercise (previewing it). A two-sided exercise becomes three steps:
    /// side 1, a short switch pause, side 2. Side/Offset tell the animation where it is (it draws one long exercise).
    /// </summary>
    sealed record Step(string Title, string Text, int Seconds, Animation Draw, bool Prep = false, Planned? Plan = null,
                       int Side = 0, bool Switch = false, float Offset = 0)
    {
        /// <summary>Second half of an exercise: shares the number of the step it continues.</summary>
        public bool Continuation => Switch || Side == 2;
    }

    /// <summary>One "How did it feel?" row on the finish screen.</summary>
    sealed class RatingRow
    {
        public required Planned Plan;
        public Feel? Answer;
        public string Next = "";
        public readonly Button[] Buttons = new Button[3];
    }

    readonly ITrainingSettings _settings;
    readonly List<RatingRow> _ratings = new();
    bool _committed;

    readonly List<Step> _steps = new();
    readonly Stopwatch _stepClock = Stopwatch.StartNew();
    readonly Stopwatch _animClock = Stopwatch.StartNew();
    readonly System.Windows.Forms.Timer _frame = new() { Interval = 33 };
    readonly Button _next, _snooze, _skip, _done;
    Font _fSmall, _fTitle, _fBody, _fButton;
    float _k;
    readonly int _sitMinutes;
    int _index;
    bool _finished;

    public BreakResult Result { get; private set; } = BreakResult.Skipped;

    readonly BreakKind _kind;

    public BreakForm(ITrainingSettings settings, bool canSnooze, BreakKind kind)
    {
        _k = DeviceDpi / 96f * ScaleOf(settings) / 100f;
        _sitMinutes = settings.Breaks.SitMinutes;
        _settings = settings;
        _kind = kind;
        Icon = AppIcon.Shared;
        BuildSteps(settings);

        Text = L.T("Haraka — time to move");
        RightToLeft = L.Rtl ? RightToLeft.Yes : RightToLeft.No;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        BackColor = Bg;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(S(640), S(600));
        Opacity = OpacityOf(settings) / 100.0;

        (_fSmall, _fTitle, _fBody, _fButton) = MakeFonts();

        _next = MakeButton("", primary: false);
        Tones.Label(_next, L.T("Next"), Tones.Mark.Next);
        _snooze = MakeButton(L.F("Snooze {0} min", settings.Breaks.SnoozeMinutes), primary: false);
        _skip = MakeButton(L.T("Skip break"), primary: false);
        _done = MakeButton(L.T("Back to work"), primary: true);
        Tones.Apply(_next, Tone.Primary, Accent, Bg);
        Tones.Apply(_snooze, Tone.Touch, Accent, Bg);
        Tones.Apply(_skip, Tone.Danger, Accent, Bg);
        Tones.Apply(_done, Tone.Primary, Accent, Bg);
        _snooze.Enabled = canSnooze;
        _done.Visible = false;

        _next.Click += (_, _) => NextStep();
        _snooze.Click += (_, _) => { Result = BreakResult.Snoozed; Close(); };
        _skip.Click += (_, _) => { Result = BreakResult.Skipped; Close(); };
        _done.Click += (_, _) => { Result = BreakResult.Completed; CommitRatings(); Close(); };
        LayoutButtons();

        MouseDown += DragWindow;
        ContextMenuStrip = WindowMenu();
        _frame.Tick += OnFrame;
        _frame.Start();
    }

    int S(float v) => (int)MathF.Round(v * _k);

    (Font, Font, Font, Font) MakeFonts() => (
        new Font("Segoe UI Semibold", 12.5f * _k, GraphicsUnit.Pixel),
        new Font("Segoe UI Semibold", 32 * _k, GraphicsUnit.Pixel),
        new Font("Segoe UI", 15 * _k, GraphicsUnit.Pixel),
        new Font("Segoe UI Semibold", 14 * _k, GraphicsUnit.Pixel));

    // ---------- window options (right-click anywhere on the window) ----------

    internal static readonly int[] Opacities = { 100, 90, 80, 70, 60, 50, 40 };
    internal static readonly int[] Scales = { 70, 80, 90, 100, 115, 130, 150 };

    static int OpacityOf(ITrainingSettings s) => Math.Clamp(s.Breaks.WindowOpacity, 20, 100);
    static int ScaleOf(ITrainingSettings s) => Math.Clamp(s.Breaks.WindowScale, 50, 200);

    ContextMenuStrip WindowMenu()
    {
        var menu = new ContextMenuStrip { RightToLeft = RightToLeft };
        menu.Items.Add(MenuHelpers.Choice(L.T("Opacity"), Opacities, v => $"{v}%", () => OpacityOf(_settings), SetOpacity));
        menu.Items.Add(MenuHelpers.Choice(L.T("Window size"), Scales, v => $"{v}%", () => ScaleOf(_settings), SetScale));
        return menu;
    }

    void SetOpacity(int percent)
    {
        _settings.Breaks.WindowOpacity = percent;
        _settings.Save();
        Opacity = percent / 100.0;
    }

    /// <summary>Resizes the whole window evenly: every position, font and button grows or shrinks together, so the
    /// layout stays exactly the same. The window keeps its centre where it is.</summary>
    void SetScale(int percent)
    {
        _settings.Breaks.WindowScale = percent;
        _settings.Save();
        var centre = new Point(Left + Width / 2, Top + Height / 2);
        _k = DeviceDpi / 96f * percent / 100f;

        var old = new[] { _fSmall, _fTitle, _fBody, _fButton };
        (_fSmall, _fTitle, _fBody, _fButton) = MakeFonts();
        _fFit?.Dispose(); _fFit = null; _fitFor = null;
        foreach (var b in new[] { _next, _snooze, _skip, _done }) b.Font = _fButton;

        ClientSize = new Size(S(640), S(600));
        LayoutButtons();
        LayoutRatings();
        foreach (var f in old) f.Dispose();

        var area = Screen.FromPoint(centre).WorkingArea;
        Location = new Point(Math.Clamp(centre.X - Width / 2, area.Left, Math.Max(area.Left, area.Right - Width)),
                             Math.Clamp(centre.Y - Height / 2, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        Invalidate(true);
    }

    /// <summary>
    /// Haraka.exe --break-preview &lt;folder&gt; [day|strength|finisher]: renders the break window at a few moments (a prep
    /// pause, an exercise, the "how did it feel?" screen with one answer picked) using throwaway settings.
    /// </summary>
    internal static void RenderPreview(string dir, BreakKind kind)
    {
        Settings.DisableSaving = true;
        Directory.CreateDirectory(dir);
        var s = new Settings { State = { NextExerciseIndex = 1 } };
        using var f = new BreakForm(s, canSnooze: true, kind);
        f.Opacity = 0;  // shown, but fully see-through: the buttons render too, and nothing appears on screen
        f.Show();
        void Shot(string name)
        {
            using var bmp = new Bitmap(f.Width, f.Height);
            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
            bmp.Save(Path.Combine(dir, $"{kind}-{name}.png"));
        }
        Shot("1-prep");
        f.NextStep();
        Shot("2-exercise");
        // Jump to a later exercise that's on a ladder, if any.
        while (!f._finished && f._index + 1 < f._steps.Count && (f._steps[f._index].Plan?.Ladder is null || f._steps[f._index].Prep))
            f.NextStep();
        Shot("3-ladder-exercise");
        // A two-sided exercise's pause between the sides, if the break has one.
        while (!f._finished && f._index + 1 < f._steps.Count && !f._steps[f._index].Switch) f.NextStep();
        if (f._steps[f._index].Switch) Shot("3b-switch-sides");
        while (!f._finished) f.NextStep();
        if (f._ratings.Count > 0) f.Choose(f._ratings[0], Feel.ReallyEasy);
        if (f._ratings.Count > 1) f.Choose(f._ratings[1], Feel.Hard);
        if (f._ratings.Count > 2) f.Choose(f._ratings[2], Feel.Okay);
        Shot("4-finish");
    }

    void BuildSteps(ITrainingSettings s)
    {
        int total = Math.Max(60, s.Breaks.BreakMinutes * 60);
        int used = 0;
        // Every picked exercise is done, even if that runs a little past the break length; the walk takes what's left.
        foreach (var p in Planner.Plan(s.State.NextExerciseIndex, _kind, s))
        {
            var ex = p.Ex;
            string name = L.T(ex.Name), text = L.T(ex.Instructions);
            string title = p.Ladder is not null && !p.Rate ? L.F("{0} (warm-up)", name) : name;
            _steps.Add(new Step(title, text, p.Prep, ex.Draw, Prep: true, Plan: p));
            if (ex.TwoSided)
            {
                // Side 1, a short pause to change sides (counted down on screen), then side 2.
                // The animation always swaps sides halfway through its own length, so side 2 draws from there even when
                // the set is shorter (a 15 s side plank hold on a 60 s animation).
                int half = p.Duration / 2;
                float swap = ex.Seconds / 2f;
                _steps.Add(new Step(title, text, half, ex.Draw, Plan: p, Side: 1));
                _steps.Add(new Step(L.T("Switch sides"), L.F("Other side next: {0}. Get into position; it starts when the timer ends.", name),
                                    SwitchSeconds, ex.Draw, Plan: p, Switch: true, Offset: swap));
                _steps.Add(new Step(title, text, p.Duration - half, ex.Draw, Plan: p, Side: 2, Offset: swap));
                used += p.Prep + p.Duration + SwitchSeconds;
            }
            else
            {
                _steps.Add(new Step(title, text, p.Duration, ex.Draw, Plan: p));
                used += p.Prep + p.Duration;
            }
        }
        // Every break gets the next mix.
        s.State.NextExerciseIndex = (s.State.NextExerciseIndex + 1) % 100_000;
        s.Save();

        // The end-of-day workout finishes with its cool-down stretches, and after a game the next one may be in the
        // queue already: no walk tacked on to either.
        if (_kind is not (BreakKind.Finisher or BreakKind.Game) && total - used >= 15)
            _steps.Add(new Step(L.T("Now go walk"),
                L.T("Walk around: refill your water, take the stairs, step outside. While you're up, look at something far away (20+ feet) to rest your eyes. Come back when the timer ends."),
                total - used,
                (g, a, t, c) => StickFigure.Draw(g, a, Exercises.March(t, 1.1f, 0.55f), c)));
    }

    // ---------- behaviour ----------

    void OnFrame(object? sender, EventArgs e)
    {
        if (!_finished)
        {
            if (_stepClock.Elapsed.TotalSeconds >= _steps[_index].Seconds) NextStep();
        }
        // If you never come back to click the button, close on our own and count it as done.
        if (_finished && _stepClock.Elapsed > TimeSpan.FromMinutes(3)) { CommitRatings(); Close(); return; }
        Invalidate();
    }

    /// <summary>Seconds actually spent on exercises (not the "get ready" or switch-sides pauses, nor the walk).</summary>
    public int ExerciseSeconds => (int)_exerciseSeconds;

    /// <summary>The day simulator plays you: ends the break as if you had pressed a button after this much exercise.</summary>
    internal void Finish(BreakResult result, int exerciseSeconds)
    {
        Result = result;
        _exerciseSeconds = exerciseSeconds;
        Close();
    }
    double _exerciseSeconds;

    void CountCurrentStep()
    {
        var st = _steps[_index];
        if (!st.Prep && !st.Switch && st.Plan is not null)
            _exerciseSeconds += Math.Min(st.Seconds, _stepClock.Elapsed.TotalSeconds);
    }

    /// <summary>Which step is showing, and how far into it (tests).</summary>
    internal (int Step, double Seconds) Position => (_index, _stepClock.Elapsed.TotalSeconds);

    /// <summary>A game started: hide, and stop the clocks so the current step keeps its seconds.</summary>
    public void Pause()
    {
        _frame.Stop();
        _stepClock.Stop();
        _animClock.Stop();
        Hide();
    }

    /// <summary>The game is over: back on screen, same step, same seconds left.</summary>
    public void Continue()
    {
        Show();
        _stepClock.Start();
        _animClock.Start();
        _frame.Start();
        Invalidate();
    }

    void NextStep()
    {
        if (_finished) return;
        CountCurrentStep();
        if (_index + 1 >= _steps.Count) { Finish(); return; }
        _index++;
        _stepClock.Restart();
        Sounds.Play(_steps[_index].Continuation ? SoundCue.SwitchSides : SoundCue.NextExercise);
    }

    void Finish()
    {
        _finished = true;
        Result = BreakResult.Completed;
        _stepClock.Restart();
        _next.Visible = _snooze.Visible = _skip.Visible = false;
        _done.Visible = true;
        BuildRatings();
        Sounds.Play(SoundCue.BreakEnd);
    }

    // ---------- "How did it feel?" ----------

    static readonly (Feel Feel, string Label)[] Feels =
        { (Feel.ReallyEasy, "Really easy"), (Feel.Okay, "Okay"), (Feel.Hard, "Hard") };

    void BuildRatings()
    {
        var plans = _steps.Where(st => !st.Prep && st.Plan is { Rate: true, Ladder: not null })
                          .Select(st => st.Plan!)
                          .DistinctBy(p => p.Ladder!.Id)
                          .Take(6)
                          .ToList();
        for (int i = 0; i < plans.Count; i++)
        {
            var row = new RatingRow { Plan = plans[i] };
            for (int j = 0; j < 3; j++)
            {
                var (feel, label) = Feels[j];
                var b = MakeButton(L.T(label), primary: false);
                b.Click += (_, _) => Choose(row, feel);
                row.Buttons[j] = b;
            }
            _ratings.Add(row);
        }
        LayoutRatings();
    }

    void LayoutRatings()
    {
        int pad = S(32), bw = S(104), bh = S(32), gap = S(8);
        for (int i = 0; i < _ratings.Count; i++)
        {
            int y = RowTop(i);
            for (int j = 0; j < 3; j++)
            {
                var b = _ratings[i].Buttons[j];
                b.Font = _fSmall;
                // The three answers sit on the far side of the row (the right in English, the left in Arabic).
                int x = ClientSize.Width - pad - (3 - j) * bw - (2 - j) * gap;
                b.SetBounds(L.Rtl ? ClientSize.Width - x - bw : x, y, bw, bh);
            }
        }
    }

    void Choose(RatingRow row, Feel feel)
    {
        row.Answer = feel;
        row.Next = Ladders.Preview(row.Plan.Ladder!, _settings, feel);
        for (int k = 0; k < 3; k++)
        {
            bool on = Feels[k].Feel == feel;
            row.Buttons[k].BackColor = on ? Accent : Card;
            row.Buttons[k].ForeColor = on ? Bg : TextMain;
        }
        Invalidate();
    }

    int RowTop(int i) => S(160) + i * S(60);

    /// <summary>Saves the answers given (unanswered rows change nothing). Runs once.</summary>
    void CommitRatings()
    {
        if (_committed) return;
        _committed = true;
        bool any = false;
        foreach (var r in _ratings)
            if (r.Answer is Feel f) { Ladders.Record(r.Plan.Ladder!, _settings, f); any = true; }
        if (any) _settings.Save();
    }

    int SecondsLeftTotal()
    {
        double left = _steps[_index].Seconds - _stepClock.Elapsed.TotalSeconds;
        for (int i = _index + 1; i < _steps.Count; i++) left += _steps[i].Seconds;
        return (int)Math.Ceiling(Math.Max(0, left));
    }

    string KindLabel => _kind switch
    {
        BreakKind.Finisher => L.T("END-OF-DAY WORKOUT"),
        BreakKind.Strength => L.T("STRENGTH BREAK"),
        BreakKind.Game => L.T("AFTER-GAME BREAK"),
        BreakKind.WakeUp => L.T("WAKE-UP BREAK"),
        _ => L.T("MOVE BREAK"),
    };

    static string Mmss(int sec) => $"{sec / 60}:{sec % 60:00}";

    // ---------- drawing ----------

    /// <summary>Text in the interface direction: left-aligned in English, right-aligned (right to left) in Arabic.</summary>
    Font? _fFit;
    (string, int, int)? _fitFor;

    /// <summary>The body font, made smaller step by step until the whole text fits the box (cached per text and box).</summary>
    Font FitBody(Graphics g, string text, Rectangle box)
    {
        if (_fitFor == (text, box.Width, box.Height) && _fFit is not null) return _fFit;
        _fFit?.Dispose();
        _fFit = null;
        _fitFor = (text, box.Width, box.Height);
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | L.Direction;
        for (float px = _fBody.Size - 1; px >= 9 * _k; px -= 0.5f * _k)
        {
            if (TextRenderer.MeasureText(g, text, _fFit ?? _fBody, new Size(box.Width, int.MaxValue), flags).Height <= box.Height)
                return _fFit ?? _fBody;
            _fFit?.Dispose();
            _fFit = new Font(_fBody.FontFamily, px, GraphicsUnit.Pixel);
        }
        return _fFit ?? _fBody;
    }

    static void Say(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags extra = TextFormatFlags.Default) =>
        TextRenderer.DrawText(g, s, f, r, c, extra | L.Direction);

    /// <summary>The far side: right in English, left in Arabic.</summary>
    static TextFormatFlags FarSide => L.Rtl ? TextFormatFlags.Left : TextFormatFlags.Right;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = ClientSize.Width, pad = S(32);

        using (var accent = new SolidBrush(Accent)) g.FillRectangle(accent, 0, 0, w, S(5));
        using (var border = new Pen(Card)) g.DrawRectangle(border, 0, 0, w - 1, ClientSize.Height - 1);

        // Prep pauses don't count as steps: they share the number of the exercise they lead into.
        int stepNo = _steps.Take(_index + 1).Count(x => !x.Prep && !x.Continuation) + (_steps[_index].Prep ? 1 : 0);
        int stepCount = _steps.Count(x => !x.Prep && !x.Continuation);
        string header = _finished ? L.T("BREAK COMPLETE")
            : $"{KindLabel}  ·  {L.F("STEP {0} OF {1}", stepNo, stepCount)}{(_steps[_index].Prep ? "  ·  " + L.T("GET READY") : "")}";
        Say(g, header, _fSmall, new Rectangle(pad, S(26), w - 2 * pad, S(22)), TextMuted);
        if (!_finished)
            TextRenderer.DrawText(g, L.F("{0} left", Mmss(SecondsLeftTotal())), _fSmall,
                new Rectangle(pad, S(26), w - 2 * pad, S(22)), Accent, FarSide);

        var step = _steps[_index];
        string title = _finished ? (_kind == BreakKind.Game ? L.T("Good game!") : L.T("Nice work!")) : step.Prep ? L.F("Up next: {0}", step.Title) : step.Title;
        string body = _finished && _ratings.Count > 0
            ? L.T("How did these feel? Your answers pick next time's version (Really easy = harder next time, Hard = easier).")
            : _finished && _kind == BreakKind.Finisher
            ? L.T("That's today's workout done. Drink some water; the stretches you just did are your cool-down.")
            : _finished && _kind == BreakKind.Game
            ? L.T("Good game. Drink some water, and sit back down tall before the next one.")
            : _finished
            ? L.F("Break done. Next reminder in {0} minutes. Sit back down tall: feet flat, shoulders relaxed, screen at eye level.", _sitMinutes)
            : step.Text;
        Say(g, title, _fTitle, new Rectangle(pad - S(2), S(50), w - 2 * pad, S(44)), TextMain,
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

        // Progression line under the title: level on the ladder and what to aim for in this set (reps, or the hold time,
        // which is exactly what the timer runs).
        bool ladder = !_finished && step.Plan is { Ladder: not null, Level: >= 0 };
        string aim = _finished || step.Plan is null || step.Switch ? "" : step.Plan.Aim;
        bool chip = ladder || aim.Length > 0;
        if (chip)
        {
            var lp = step.Plan!;
            string line = !ladder ? L.F("AIM: {0}", aim.ToUpperInvariant())
                : lp.Rate || aim.Length == 0
                ? $"{L.T(lp.Ladder!.Family).ToUpperInvariant()} · {L.F("LEVEL {0} OF {1}", lp.Level + 1, lp.LevelCount)}" +
                  (aim.Length > 0 ? "  ·  " + L.F("AIM: {0}", aim.ToUpperInvariant()) : "")
                : L.F("WARM-UP SET  ·  {0}", aim.ToUpperInvariant());
            Say(g, line, _fSmall, new Rectangle(pad, S(94), w - 2 * pad, S(18)), Accent,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
        // Long instructions shrink to fit instead of being cut off.
        var bodyBox = new Rectangle(pad, chip ? S(114) : S(98), w - 2 * pad, chip ? S(58) : S(72));
        Say(g, body, FitBody(g, body, bodyBox), bodyBox, TextMuted, TextFormatFlags.WordBreak);

        var figureArea = new RectangleF(0, S(168), w, S(290));
        if (_finished && _ratings.Count > 0)
        {
            for (int i = 0; i < _ratings.Count; i++)
            {
                var r = _ratings[i];
                int y = RowTop(i);
                int labelW = w - 2 * pad - 3 * S(104) - 2 * S(8) - S(12);
                Say(g, L.T(r.Plan.Ex.Name), _fBody, new Rectangle(L.Rtl ? w - pad - labelW : pad, y + S(6), labelW, S(22)), TextMain,
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                string sub = r.Answer is not null ? r.Next
                    : r.Plan.Ladder!.Slot == LadderSlot.Pelvic ? L.T("Could you hold every squeeze and fully let go?")
                    : L.F("Level {0} of {1}", r.Plan.Level + 1, r.Plan.LevelCount) + (r.Plan.Target.Length > 0 ? " · " + L.F("aim was {0}", r.Plan.Target) : "");
                Say(g, sub, _fSmall, new Rectangle(pad, y + S(36), w - 2 * pad, S(18)),
                    r.Answer is null ? TextMuted : Accent, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }
        }
        else if (_finished)
        {
            float t = (float)_animClock.Elapsed.TotalSeconds;
            StickFigure.Draw(g, figureArea, Pose.Standing with
                { LShoulder = 145, RShoulder = 145, LElbow = 10, RElbow = 10, Heel = 8 * Exercises.Wave(t, 1.2f) }, Accent);
        }
        else step.Draw(g, figureArea, step.Offset + (step.Switch ? 0f : (float)_stepClock.Elapsed.TotalSeconds), Accent);  // switch pause: figure waits in the side-2 start position

        if (!_finished)
        {
            float frac = (float)Math.Clamp(_stepClock.Elapsed.TotalSeconds / step.Seconds, 0, 1);
            var bar = new Rectangle(pad, S(474), w - 2 * pad, S(8));
            using var track = new SolidBrush(Card);
            using var fill = new SolidBrush(Accent);
            g.FillRectangle(track, bar);
            g.FillRectangle(fill, bar.X, bar.Y, bar.Width * frac, bar.Height);
            var under = new Rectangle(pad, S(488), w - 2 * pad, S(22));
            if (step.Prep)
                Say(g, L.T("GET INTO POSITION  ·  STARTS IN"), _fSmall, under, Accent);
            else if (step.Switch)
                Say(g, L.T("SWITCH SIDES  ·  SIDE 2 STARTS IN"), _fSmall, under, Accent);
            else if (step.Side > 0)
                Say(g, L.F("SIDE {0} OF 2", step.Side), _fSmall, under, step.Side == 1 ? TextMuted : Accent);
            TextRenderer.DrawText(g, Mmss((int)Math.Ceiling(step.Seconds * (1 - frac))), _fSmall, under, TextMuted, FarSide);
        }
    }

    Button MakeButton(string text, bool primary)
    {
        var b = new Button
        {
            Text = text,
            Font = _fButton,
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Accent : Card,
            ForeColor = primary ? Bg : TextMain,
            Cursor = Cursors.Hand,
            TabStop = false, // so Enter/Space while you're typing elsewhere can't press anything
        };
        b.FlatAppearance.BorderSize = 0;
        Controls.Add(b);
        return b;
    }

    void LayoutButtons()
    {
        int pad = S(32), gap = S(12), y = S(528), h = S(44);
        // Skip (red) · Snooze · Next (the way forward) at the end of the row: right in English, left in Arabic.
        Tones.Row(pad, ClientSize.Width - pad, y, h, gap, _skip, _snooze, _next);
        _done.SetBounds(pad, y, ClientSize.Width - 2 * pad, h);
    }

    // ---------- window plumbing ----------

    // Appear on top without stealing focus from whatever you're typing in.
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x00000008; // WS_EX_TOPMOST
            return cp;
        }
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; // DWMWCP_ROUND on Windows 11; harmless no-op on Windows 10
        DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
    }

    void DragWindow(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, 0xA1 /* WM_NCLBUTTONDOWN */, (IntPtr)2 /* HTCAPTION */, IntPtr.Zero);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _frame.Stop();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _frame.Dispose();
            ContextMenuStrip?.Dispose();
            _fSmall.Dispose(); _fTitle.Dispose(); _fBody.Dispose(); _fButton.Dispose(); _fFit?.Dispose();
        }
        base.Dispose(disposing);
    }
}
