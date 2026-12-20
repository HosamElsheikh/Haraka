using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Haraka;

/// <summary>
/// Keeps the corner cards (water, prayer, azkar, stand-up) from sitting on top of each other, and closes the gap when
/// one goes away (the cards above slide down).
/// </summary>
public static class ToastStack
{
    static readonly List<(Form Card, float K)> Open = new();

    /// <summary>How many corner cards are on screen (new nudges wait until the corner is clear).</summary>
    public static int Count => Open.Count(f => !f.Card.IsDisposed);

    /// <summary>Bottom-right position for a new card, above any cards already showing.</summary>
    public static Point Place(Form card, float k)
    {
        Open.RemoveAll(o => o.Card.IsDisposed);   // previews that were never shown
        Open.Add((card, k));
        card.FormClosed += (_, _) => { Open.RemoveAll(o => ReferenceEquals(o.Card, card)); Restack(); };
        return Spot(Open.Count - 1);
    }

    static Point Spot(int index)
    {
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        var (card, k) = Open[index];
        int bottom = wa.Bottom - (int)(16 * k);
        for (int i = 0; i < index; i++)
            if (!Open[i].Card.IsDisposed) bottom -= Open[i].Card.Height + (int)(10 * Open[i].K);
        return new Point(wa.Right - card.Width - (int)(16 * k), bottom - card.Height);
    }

    static void Restack()
    {
        for (int i = 0; i < Open.Count; i++)
            if (!Open[i].Card.IsDisposed) Open[i].Card.Location = Spot(i);
    }
}

/// <summary>
/// A small card in the corner of the screen, in the same family as the water reminder: a title, a line or two of text,
/// an illustration on the left and one or two buttons. Never takes keyboard focus, so it can't swallow what you're typing.
/// </summary>
public sealed class InfoToast : Form, IExpiring
{
    public sealed record Palette(Color Top, Color Bottom, Color Accent, Color Title, Color Body);

    public static readonly Palette Gold = new(Color.FromArgb(17, 58, 50), Color.FromArgb(7, 31, 28), Color.FromArgb(233, 192, 96), Color.FromArgb(252, 246, 228), Color.FromArgb(184, 210, 200));
    public static readonly Palette Dawn = new(Color.FromArgb(48, 41, 92), Color.FromArgb(22, 20, 52), Color.FromArgb(255, 196, 120), Color.FromArgb(255, 247, 235), Color.FromArgb(196, 192, 228));
    public static readonly Palette Mint = new(Color.FromArgb(36, 44, 62), Color.FromArgb(24, 27, 38), Color.FromArgb(79, 209, 165), Color.FromArgb(240, 242, 247), Color.FromArgb(160, 170, 192));
    /// <summary>The water reminder's colours (sea to deep blue, aqua).</summary>
    public static readonly Palette Water = new(Color.FromArgb(14, 78, 122), Color.FromArgb(9, 37, 64), Color.FromArgb(94, 204, 245), Color.FromArgb(225, 245, 255), Color.FromArgb(160, 200, 228));

    /// <summary>
    /// The tray icons' status layout, in place of title and body: a small label, one big headline (with a smaller word
    /// after it, "750 of 1,750 ml"), a detail line, an optional extra line, and an optional strip along the bottom with a
    /// small icon (the weather, today's numbers). The card is as tall as its content.
    /// </summary>
    public sealed record Lines(string Label, string Big, string Detail, string BigSuffix = "", string Extra = "",
        bool BigAccent = false, bool ExtraAccent = false, string Strip = "", StripIcon? Icon = null);

    /// <summary>Draws the small icon at the start of a status strip. (graphics, area, colour, seconds since shown)</summary>
    public delegate void StripIcon(Graphics g, RectangleF area, Color color, float t);

    /// <summary>Draws the illustration. (graphics, area, seconds since the card appeared, accent colour)</summary>
    public delegate void ArtDrawer(Graphics g, RectangleF area, float t, Color accent);

    readonly Palette _p;
    readonly string _title, _body, _note;
    readonly string[] _labels;
    readonly Tone[] _tones;

    /// <summary>Answers that turn down what the card suggests: shown in red.</summary>
    static bool NotRecommended(string label) =>
        label == L.T("Skip") || label == L.T("Not today") || label == L.T("Working late");
    readonly RectangleF[] _buttons;
    readonly ArtDrawer? _art;
    readonly Lines? _lines;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly System.Windows.Forms.Timer _frame = new() { Interval = 33 };
    readonly Font _fTitle, _fBody, _fSmall, _fButton, _fBig;
    readonly float _k;
    readonly int _h;   // card height in design pixels (158 = standard)
    int _hover = -1;
    double _closingAt = -1;

    /// <summary>
    /// Instead of the body text: label / value pairs in two aligned columns, row by row (today's prayer times).
    /// Strong pairs are drawn in the accent colour.
    /// </summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public (string Label, string Value, bool Strong)[]? Table { get; init; }

    /// <summary>What a status card shows, and its buttons (for tests).</summary>
    internal Lines? StatusLines => _lines;
    internal string[] Buttons => _labels;

    /// <summary>Index of the button that was clicked; -1 if the card faded away on its own.</summary>
    public int Answer { get; private set; } = -1;

    /// <summary>
    /// A corner card. How long it stays is up to whoever shows it (see <see cref="Attention"/>): it fades out when told
    /// to (<see cref="Expire"/>), unanswered.
    /// </summary>
    public InfoToast(Palette palette, string title, string body, string note, string[] buttons, ArtDrawer? art, int height = 158)
        : this(palette, title, body, note, buttons, art, height, null) { }

    /// <summary>A status card (left-click on a tray icon): see <see cref="Lines"/>. Its height follows its content.</summary>
    public InfoToast(Palette palette, Lines lines, string[] buttons, ArtDrawer? art)
        : this(palette, "", "", "", buttons, art, 0, lines) { }

    InfoToast(Palette palette, string title, string body, string note, string[] buttons, ArtDrawer? art, int height, Lines? lines)
    {
        _p = palette; _title = title; _body = body; _note = note; _labels = buttons; _art = art; _lines = lines;
        _k = DeviceDpi / 96f;
        _fTitle = new Font("Segoe UI Semibold", 17 * _k, GraphicsUnit.Pixel);
        _fBody = new Font("Segoe UI", 13 * _k, GraphicsUnit.Pixel);
        _fSmall = new Font("Segoe UI", 11.5f * _k, GraphicsUnit.Pixel);
        _fButton = new Font("Segoe UI Semibold", 12.5f * _k, GraphicsUnit.Pixel);
        _fBig = new Font("Segoe UI Semibold", 32 * _k, GraphicsUnit.Pixel);
        // A status card: the content, then the buttons' row (40 px from the bottom), never shorter than a standard card.
        if (lines is not null) height = Math.Max(158, (int)MathF.Ceiling(DrawLines(null, lines, S(132), S(392) - S(146), 0) / _k) + 52);

        Text = "Haraka";
        Icon = AppIcon.Shared;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = palette.Bottom;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        _h = height;
        ClientSize = new Size(S(392), S(height));
        Opacity = 0;

        // The first label is the recommended answer: it goes at the end of the row (right in English, left in Arabic).
        _buttons = new RectangleF[buttons.Length];
        _tones = buttons.Select((label, i) => i == 0 ? Tone.Primary : NotRecommended(label) ? Tone.Danger : Tone.Touch).ToArray();
        var order = L.Rtl ? Enumerable.Range(0, buttons.Length) : Enumerable.Range(1, buttons.Length - 1).Append(0);
        float x = S(132), y = S(height - 40), h = S(30);
        foreach (int i in order)
        {
            float w = Math.Max(S(96), TextRenderer.MeasureText(buttons[i], _fButton).Width + S(30));
            _buttons[i] = new RectangleF(x, y, w, h);
            x += w + S(8);
        }

        Location = ToastStack.Place(this, _k);

        MouseMove += (_, e) =>
        {
            int hit = Array.FindIndex(_buttons, b => b.Contains(e.Location));
            if (hit != _hover) { _hover = hit; Invalidate(); }
            Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
        };
        MouseLeave += (_, _) => { _hover = -1; Invalidate(); };
        MouseClick += (_, e) =>
        {
            if (_closingAt >= 0) return;
            int hit = Array.FindIndex(_buttons, b => b.Contains(e.Location));
            if (hit >= 0) { Answer = hit; _closingAt = Now; }
        };

        _frame.Tick += (_, _) => OnFrame();
        _frame.Start();
    }

    int S(float v) => (int)MathF.Round(v * _k);
    double Now => _clock.Elapsed.TotalSeconds;

    /// <summary>Time's up: fade away without an answer.</summary>
    public void Expire()
    {
        if (_closingAt >= 0 || IsDisposed) return;
        if (!Visible) { Close(); return; }
        _closingAt = Now;
    }

    double _deadline = -1;   // seconds after it appeared: the card's own last resort (see IExpiring.ExpireAfter)

    public void ExpireAfter(TimeSpan limit) => _deadline = limit.TotalSeconds;

    void OnFrame()
    {
        double t = Now;
        if (_closingAt < 0 && _deadline > 0 && t >= _deadline) _closingAt = t;
        if (_closingAt < 0) Opacity = Math.Min(1, t / 0.25);
        else
        {
            double f = 1 - (t - _closingAt) / 0.3;
            if (f <= 0) { Close(); return; }
            Opacity = f;
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) => Render(e.Graphics, (float)Now);

    /// <summary>Haraka.exe --toast-preview &lt;folder&gt;: renders the cards to PNG.</summary>
    public static void RenderPreview(string dir)
    {
        Directory.CreateDirectory(dir);
        static string At(int h, int m) => DateTime.Today.AddHours(h).AddMinutes(m).ToString("t");
        var cards = new (string File, InfoToast Card)[]
        {
            ("prayer", new(Gold, L.Rtl ? "الظهر" : "Dhuhr  ·  الظهر", L.F("It's time for {0} prayer ({1}).", L.T("Dhuhr"), At(12, 3)), L.T("A bell chime plays until you pick an athan recording (tray menu)."), new[] { L.T("Stop athan") }, Crescent)),
            ("azkar-morning", new(Dawn, L.Rtl ? "أذكار الصباح" : "أذكار الصباح  ·  Morning azkar", L.T("A few minutes of morning remembrance. Read them now?"), "", new[] { L.T("Read now"), L.T("Later") }, Sun)),
            ("azkar-evening", new(Dawn, L.Rtl ? "أذكار المساء" : "أذكار المساء  ·  Evening azkar", L.T("A few minutes of evening remembrance. Read them now?"), "", new[] { L.T("Read now"), L.T("Later") }, Crescent)),
            ("break-soon", new(Mint, L.T("Break in 1 minute"), L.T("Finish your thought, then stand up."), "", new[] { L.T("Start now"), L.T("OK") }, Countdown(60))),
            ("standup", new(Mint, L.T("Stand up for a minute"), L.T("You're in a meeting, so no exercise window. If you can, stand, roll your shoulders and take a few slow breaths."), "", new[] { L.T("Done"), L.T("Later") }, StandUpArt)),
            ("heads-up", new(Gold, L.Rtl ? L.F("{0} in {1} minutes", "الجمعة", 30) : L.F("{0} in {1} minutes", "Jumu'ah", 30) + "  ·  الجمعة", L.F("Dhuhr is at {0}. Time to get ready for Jumu'ah.", At(11, 42)), "", new[] { L.T("OK") }, Crescent)),
            ("audio-call", new(Mint, L.T("Audio-only call: stand up"), L.T("Your camera's off, so nobody sees you: stand or pace while you listen. It's the easiest movement of the day."), "", new[] { L.T("Standing"), L.T("Not now") }, WalkArt)),
            ("lunch", new(Dawn, L.T("Lunch time"), L.T("Step away from the screen for 20 minutes and eat away from your desk. Reminders pause while you're gone."), "", new[] { L.T("Going now"), L.T("In 15 min") }, PlateArt)),
            ("walk", new(Mint, L.T("A walk after lunch"), L.T("10 to 15 minutes of walking now blunts the blood-sugar rise after eating. Around the house, the stairs or outside.") + " " + L.F("It's {0}° out: nice for a few minutes outside.", 24), "", new[] { L.T("Walking"), L.T("Not today") }, WalkArt, height: 176)),
            ("eye-rest", new(Dawn, L.T("Eye rest  ·  20-20-20"), L.T("Look at something about 6 m (20 ft) away for 20 seconds, and blink a few times."), "", new[] { L.T("Done") }, EyeArt)),
            ("desk-check", new(Mint, L.T("Weekly desk check"), L.T("Top of the screen at eye level, about an arm's length away. Elbows near 90°, wrists straight. Feet flat, lower back supported. Window to the side, not behind the screen."), "", new[] { L.T("All good"), L.T("Later") }, MonitorArt, height: 196)),
            ("meetings-ahead", new(Mint, L.T("Meetings ahead: move now"), L.F("You're busy from {0} to {1}. Take your break now, while you have the gap?", At(14, 0), At(16, 30)), "", new[] { L.T("Break now"), L.T("Skip") }, StandUpArt)),
            ("wrap-up", new(Dawn, L.F("Workday done  ·  {0}", L.Day(DayOfWeek.Thursday)), L.F("{0} breaks", 11) + " · " + L.F("{0} active min", 24) + " · " + L.F("water {0} of {1} L", 1.7, 1.9) + " · " + L.T("workout done") + "\n" + L.F("This week: {0}, {1}, {2}.", L.F("{0} active min", 118), L.F("{0} breaks", 52), L.F("{0} workouts", 4)) + "\n" + L.F("{0}° out: a good time for a 20-minute walk outside.", 24), "", new[] { L.T("Done for today"), L.T("Working late") }, SunsetArt, height: 214)),
            ("still-working", new(Dawn, L.T("Still working?"), L.F("You're {0} past your end time. Wrap up while you still have energy for the evening; tomorrow's you will thank you.", L.F("{0} min", 45)), "", new[] { L.T("Wrapping up"), L.T("15 more min") }, SunsetArt)),
            // Left-click on the tray icons.
            ("status-prayer", new(Gold, new Lines(L.T("Dhuhr") + (L.Rtl ? "" : "  ·  الظهر"), At(11, 46), L.F("in {0} · {1}", L.F("{0} h", 1), "Cairo"),
                Extra: L.F("Iftar {0} · in {1}", At(16, 55), L.F("{0} h {1} min", 6, 9)), ExtraAccent: true), new[] { L.T("OK"), L.T("Today's times") }, Crescent)),
            ("status-prayer-soon", new(Gold, new Lines(L.T("Asr") + (L.Rtl ? "" : "  ·  العصر"), L.F("{0} min", 12), L.F("at {0} · {1}", At(14, 36), "Cairo"),
                Extra: L.T("A good moment to wrap up what you're doing."), BigAccent: true), new[] { L.T("OK"), L.T("Today's times") }, Crescent)),
            ("status-water", new(Water, new Lines(L.T("Water today"), 750.ToString("N0"), L.F("Next glass {0} · in {1}", At(14, 15), L.F("{0} min", 25)),
                BigSuffix: L.F("of {0} ml", 1750.ToString("N0")), Strip: L.F("{0}° · feels {1}° · {2}% humidity", 29, 31, 22)), new[] { L.T("Drank a glass"), L.T("OK") }, Glass(3 / 7f))),
            ("status-water-fasting", new(Water, new Lines(L.T("Fasting · water after iftar"), At(16, 55), L.F("in {0}", L.F("{0} h {1} min", 6, 9)) + " · " + L.T("then a glass about every hour until suhoor"),
                BigSuffix: L.T("iftar"), Strip: L.F("{0}° · feels {1}° · {2}% humidity", 29, 31, 22)), new[] { L.T("OK") }, Glass(0))),
            ("status-workouts", new(Mint, new Lines(L.F("Next break · {0}", L.T("light")), At(14, 40), L.F("in {0}", L.F("{0} min", 23)),
                Strip: string.Join("   ", L.F("{0} breaks", 3), L.F("{0} active min", 14), L.F("water {0} L", 0.8))), new[] { L.T("Break now"), L.T("OK") }, Logo(AppIcon.Kind.Workouts))),
            ("status-workouts-call", new(Mint, new Lines(L.F("In a call · {0}", "Microsoft Teams"), L.F("{0} min", 32), L.T("in the call · your break waits until it ends"),
                Extra: L.F("Stand-up card in {0}", L.F("{0} min", 13)), ExtraAccent: true), new[] { L.T("OK") }, Logo(AppIcon.Kind.Workouts))),
            ("prayer-times", new(Gold, L.T("Today's prayer times"), "", "Cairo", new[] { L.T("OK") }, Crescent, height: 184)
            {
                Table = new[] { (L.T("Fajr"), At(5, 2), false), (L.T("Sunrise"), At(6, 31), false), (L.T("Dhuhr"), At(11, 46), true),
                    (L.T("Asr"), At(14, 36), false), (L.T("Maghrib"), At(16, 55), false), (L.T("Isha"), At(18, 18), false) },
            }),
            ("iftar", new(Gold, L.Rtl ? "بعد الإفطار" : "After iftar  ·  الإفطار", L.T("Rehydrate gradually: a glass or two now, then a glass every hour or so until suhoor, rather than a lot at once."), "", new[] { L.T("OK") }, Crescent)),
        };
        foreach (var (file, card) in cards)
        {
            using var c = card;
            using var bmp = new Bitmap(c.ClientSize.Width, c.ClientSize.Height);
            using (var g = Graphics.FromImage(bmp)) c.Render(g, 1.2f);
            bmp.Save(Path.Combine(dir, $"toast-{file}.png"));
        }
    }

    /// <summary>Two columns; in each, the label at the start and the value lined up at the end.</summary>
    void DrawTable(Graphics g, (string Label, string Value, bool Strong)[] cells, float tx, int textW)
    {
        int gap = S(22), colW = (textW - gap) / 2, rowH = S(20);
        for (int i = 0; i < cells.Length; i++)
        {
            int col = L.Rtl ? 1 - i % 2 : i % 2;
            var r = new Rectangle((int)tx + col * (colW + gap), S(46) + i / 2 * rowH, colW, rowH);
            var c = cells[i].Strong ? _p.Accent : _p.Body;
            TextRenderer.DrawText(g, cells[i].Label, _fBody, r, c, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | L.Direction);
            TextRenderer.DrawText(g, cells[i].Value, _fBody, r, c,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | (L.Rtl ? TextFormatFlags.RightToLeft | TextFormatFlags.Left : TextFormatFlags.Right));
        }
    }

    /// <summary>
    /// Lays out (and, given a Graphics, draws) a status card's lines from the top; returns where they end. Measuring
    /// with no Graphics is how the card works out its height.
    /// </summary>
    float DrawLines(Graphics? g, Lines l, float tx, int textW, float t)
    {
        const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding;
        int H(string text, Font f) => TextRenderer.MeasureText(text, f, new Size(textW, int.MaxValue), Wrap).Height;
        void Text(string text, Font f, Color c, float y, int h)
        {
            if (g is not null) TextRenderer.DrawText(g, text, f, new Rectangle((int)tx, (int)y, textW, h), c, Wrap | L.Direction);
        }

        float y = S(13);
        Text(l.Label, _fBody, _p.Body, y, S(18));
        y += S(19);

        // The headline, with its smaller word after it (before it in Arabic, which reads right to left).
        int bigH = S(40);
        if (g is not null)
        {
            int bigW = TextRenderer.MeasureText(l.Big, _fBig, Size.Empty, TextFormatFlags.NoPadding).Width;
            var big = new Rectangle(L.Rtl ? (int)tx + textW - bigW : (int)tx, (int)y, bigW + S(2), bigH);
            TextRenderer.DrawText(g, l.Big, _fBig, big, l.BigAccent ? _p.Accent : _p.Title,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | (L.Rtl ? TextFormatFlags.RightToLeft : TextFormatFlags.Left));
            if (l.BigSuffix.Length > 0)
            {
                int sw = TextRenderer.MeasureText(l.BigSuffix, _fBody, Size.Empty, TextFormatFlags.NoPadding).Width + S(2);
                int sx = L.Rtl ? big.Left - S(7) - sw : big.Right + S(5);
                TextRenderer.DrawText(g, l.BigSuffix, _fBody, new Rectangle(sx, (int)y + S(17), sw, S(18)), _p.Body,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | (L.Rtl ? TextFormatFlags.RightToLeft : TextFormatFlags.Left));
            }
        }
        y += bigH;

        if (l.Detail.Length > 0) { int h = H(l.Detail, _fBody); Text(l.Detail, _fBody, _p.Body, y, h); y += h; }
        if (l.Extra.Length > 0) { y += S(4); int h = H(l.Extra, _fBody); Text(l.Extra, _fBody, l.ExtraAccent ? _p.Accent : _p.Body, y, h); y += h; }
        if (l.Strip.Length > 0)
        {
            y += S(8);
            if (g is not null) using (var pen = new Pen(Color.FromArgb(55, _p.Body))) g.DrawLine(pen, tx, y, tx + textW, y);
            y += S(8);
            int icon = l.Icon is null ? 0 : S(26);
            if (g is not null)
            {
                if (l.Icon is not null) l.Icon(g, new RectangleF(L.Rtl ? tx + textW - S(20) : tx, y - S(1), S(20), S(20)), _p.Title, t);
                TextRenderer.DrawText(g, l.Strip, _fSmall, new Rectangle((int)tx + (L.Rtl ? 0 : icon), (int)y + S(1), textW - icon, S(18)),
                    Color.FromArgb(225, _p.Title), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | L.Direction);
            }
            y += S(20);
        }
        return y;
    }

    /// <summary>A glass filled to this level (0..1): the card on the water icon.</summary>
    public static ArtDrawer Glass(float fill) => (g, a, t, accent) =>
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float w = a.Width * 0.6f, h = a.Height * 0.84f, x = a.X + (a.Width - w) / 2, y = a.Y + (a.Height - h) / 2, inset = w * 0.12f;
        float level = y + h - (h - 6) * Math.Clamp(fill, 0, 1);
        float In(float yy) => inset * (yy - y) / h;   // how far the side has come in at this height
        if (fill > 0)
            using (var water = new SolidBrush(Color.FromArgb(215, accent)))
                g.FillPolygon(water, new[] { new PointF(x + In(level) + 2, level), new PointF(x + w - In(level) - 2, level),
                    new PointF(x + w - inset - 2, y + h - 2), new PointF(x + inset + 2, y + h - 2) });
        using var pen = new Pen(Color.FromArgb(235, 240, 250, 255), 3) { LineJoin = LineJoin.Round };
        g.DrawPolygon(pen, new[] { new PointF(x, y), new PointF(x + w, y), new PointF(x + w - inset, y + h), new PointF(x + inset, y + h) });
    };

    void Render(Graphics g, float t)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = ClientSize.Width, h = ClientSize.Height;
        using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h), _p.Top, _p.Bottom, LinearGradientMode.Vertical))
            g.FillRectangle(bg, 0, 0, w, h);
        using (var strip = new SolidBrush(_p.Accent)) g.FillRectangle(strip, 0, 0, w, S(3));

        _art?.Invoke(g, new RectangleF(S(14), S(22), S(104), S(112)), t, _p.Accent);

        float tx = S(132);
        int textW = w - (int)tx - S(14);
        if (_lines is not null) DrawLines(g, _lines, tx, textW, t);
        else TextRenderer.DrawText(g, _title, _fTitle, new Rectangle((int)tx, S(14), textW, S(26)), _p.Title,
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | L.Direction);
        if (Table is { } cells) DrawTable(g, cells, tx, textW);
        else if (_lines is null) TextRenderer.DrawText(g, _body, _fBody, new Rectangle((int)tx, S(44), textW, S(_note.Length > 0 ? _h - 108 : _h - 90)), _p.Body,
            TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | L.Direction);
        if (_note.Length > 0)
            TextRenderer.DrawText(g, _note, _fSmall, new Rectangle((int)tx, S(_h - 64), textW, S(18)), Color.FromArgb(170, _p.Body),
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | L.Direction);

        for (int i = 0; i < _buttons.Length; i++)
        {
            bool hover = i == _hover;
            using var path = Rounded(_buttons[i], _buttons[i].Height / 2);
            var (fill, text) = _tones[i] switch
            {
                Tone.Primary => (hover ? ControlPaint.Light(_p.Accent, 0.3f) : _p.Accent, _p.Bottom),
                Tone.Danger => (hover ? Tones.DangerHover : Tones.DangerBack, Tones.DangerText),
                _ => (hover ? Tones.TouchHover : Tones.TouchBack, Tones.TouchText),
            };
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            TextRenderer.DrawText(g, _labels[i], _fButton, Rectangle.Round(_buttons[i]), text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        using var border = new Pen(Color.FromArgb(70, _p.Accent));
        g.DrawRectangle(border, 0, 0, w - 1, h - 1);
    }

    // ---------- illustrations ----------

    /// <summary>Crescent and star (prayer, evening).</summary>
    public static void Crescent(Graphics g, RectangleF a, float t, Color accent)
    {
        float r = Math.Min(a.Width, a.Height) * 0.36f;
        var c = new PointF(a.Left + a.Width * 0.44f, a.Top + a.Height * 0.5f);
        float sway = 1.5f * MathF.Sin(t * 1.4f);
        using var moon = new GraphicsPath();
        moon.AddEllipse(c.X - r, c.Y - r + sway, 2 * r, 2 * r);
        using var bite = new GraphicsPath();
        bite.AddEllipse(c.X - r * 0.35f, c.Y - r * 1.05f + sway, 2 * r * 0.92f, 2 * r * 0.92f);
        using var region = new Region(moon);
        region.Exclude(bite);
        using var fill = new SolidBrush(accent);
        g.FillRegion(fill, region);

        // Twinkling star.
        float tw = 0.75f + 0.25f * MathF.Sin(t * 3f);
        var sc = new PointF(a.Left + a.Width * 0.78f, a.Top + a.Height * 0.3f);
        var pts = new PointF[10];
        for (int i = 0; i < 10; i++)
        {
            float ang = -MathF.PI / 2 + i * MathF.PI / 5, rad = (i % 2 == 0 ? 11f : 4.6f) * tw * (a.Height / 112f);
            pts[i] = new PointF(sc.X + rad * MathF.Cos(ang), sc.Y + rad * MathF.Sin(ang));
        }
        using var star = new SolidBrush(Color.FromArgb(235, accent));
        g.FillPolygon(star, pts);
    }

    /// <summary>A sun with slowly turning rays (morning azkar).</summary>
    public static void Sun(Graphics g, RectangleF a, float t, Color accent)
    {
        var c = new PointF(a.Left + a.Width / 2, a.Top + a.Height / 2);
        float r = Math.Min(a.Width, a.Height) * 0.2f;
        using var fill = new SolidBrush(accent);
        g.FillEllipse(fill, c.X - r, c.Y - r, 2 * r, 2 * r);
        using var ray = new Pen(Color.FromArgb(220, accent), Math.Max(2f, r * 0.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int i = 0; i < 10; i++)
        {
            float ang = t * 0.25f + i * MathF.PI / 5;
            float r0 = r * 1.45f, r1 = r * (i % 2 == 0 ? 2.1f : 1.8f);
            g.DrawLine(ray, c.X + r0 * MathF.Cos(ang), c.Y + r0 * MathF.Sin(ang), c.X + r1 * MathF.Cos(ang), c.Y + r1 * MathF.Sin(ang));
        }
    }

    /// <summary>The app's own icon (messages from Haraka itself, the status card).</summary>
    public static ArtDrawer Logo(AppIcon.Kind kind) => (g, a, t, accent) =>
    {
        float d = Math.Min(a.Width, a.Height) * 0.62f;
        using var bmp = AppIcon.Render(Math.Max(16, (int)d), kind);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(bmp, a.Left + (a.Width - d) / 2, a.Top + (a.Height - d) / 2 + 2 * MathF.Sin(t * 1.2f), d, d);
    };

    /// <summary>An open book whose pages turn slowly (the daily Quran reading).</summary>
    public static void BookArt(Graphics g, RectangleF a, float t, Color accent)
    {
        var c = new PointF(a.Left + a.Width / 2, a.Top + a.Height * 0.55f);
        float w = a.Width * 0.38f, h = a.Height * 0.36f, lift = h * 0.12f;
        using var pen = new Pen(accent, Math.Max(2f, w * 0.06f)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        foreach (int side in new[] { -1, 1 })
        {
            using var page = new GraphicsPath();
            page.AddBezier(c.X, c.Y - h / 2, c.X + side * w * 0.4f, c.Y - h / 2 - lift, c.X + side * w * 0.8f, c.Y - h / 2 - lift, c.X + side * w, c.Y - h / 2);
            page.AddLine(c.X + side * w, c.Y - h / 2, c.X + side * w, c.Y + h / 2);
            page.AddBezier(c.X + side * w, c.Y + h / 2, c.X + side * w * 0.8f, c.Y + h / 2 - lift, c.X + side * w * 0.4f, c.Y + h / 2 - lift, c.X, c.Y + h / 2);
            page.CloseFigure();
            g.DrawPath(pen, page);
            using var line = new Pen(Color.FromArgb(150, accent), pen.Width * 0.5f);
            for (int i = 1; i <= 3; i++)
            {
                float y = c.Y - h / 2 + h * i / 4.2f;
                g.DrawLine(line, c.X + side * w * 0.18f, y, c.X + side * w * 0.82f, y);
            }
        }
        // A page turning, back and forth.
        float turn = MathF.Sin(t * 0.9f);
        using var turning = new Pen(Color.FromArgb(200, accent), pen.Width * 0.8f);
        g.DrawBezier(turning, c.X, c.Y + h / 2, c.X + turn * w * 0.3f, c.Y, c.X + turn * w * 0.6f, c.Y - h / 2 - lift * 2, c.X + turn * w * 0.9f, c.Y - h / 2);
    }

    /// <summary>The overhead-reach figure from the exercise list (stand-up reminder during meetings).</summary>
    public static void StandUpArt(Graphics g, RectangleF a, float t, Color accent)
    {
        var reach = Exercises.Catalog.First(e => e.Name == "Overhead reach");
        reach.Draw(g, a, t, accent);
    }

    /// <summary>A ring that empties as the seconds run out, with the seconds left in the middle (the minute before a break).</summary>
    public static ArtDrawer Countdown(float seconds) => (g, a, t, accent) =>
    {
        float left = MathF.Max(0, seconds - t);
        float d = Math.Min(a.Width, a.Height) * 0.78f;
        var r = new RectangleF(a.Left + (a.Width - d) / 2, a.Top + (a.Height - d) / 2, d, d);
        float width = MathF.Max(3, d * 0.075f);
        using (var track = new Pen(Color.FromArgb(55, accent), width)) g.DrawEllipse(track, r);
        float sweep = 360f * left / MathF.Max(1, seconds);
        if (sweep > 0.5f)
            using (var arc = new Pen(accent, width) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(arc, r, -90, -sweep);
        // A dot riding the end of the arc, like a second hand.
        float ang = (-90 - sweep) * MathF.PI / 180, rr = d / 2;
        var c = new PointF(r.Left + rr, r.Top + rr);
        using (var dot = new SolidBrush(accent))
            g.FillEllipse(dot, c.X + rr * MathF.Cos(ang) - width, c.Y + rr * MathF.Sin(ang) - width, 2 * width, 2 * width);
        using var font = new Font("Segoe UI Semibold", d * 0.34f, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", d * 0.12f, GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, ((int)MathF.Ceiling(left)).ToString(), font,
            new Rectangle((int)r.Left, (int)(r.Top + d * 0.16f), (int)d, (int)(d * 0.46f)), accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, L.T("sec"), small,
            new Rectangle((int)r.Left, (int)(r.Top + d * 0.62f), (int)d, (int)(d * 0.16f)), Color.FromArgb(190, accent),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    };

    /// <summary>An eye that blinks now and then (20-20-20 eye rest).</summary>
    public static void EyeArt(Graphics g, RectangleF a, float t, Color accent)
    {
        var c = new PointF(a.Left + a.Width / 2, a.Top + a.Height / 2);
        float w = a.Width * 0.42f;
        float open = (t % 3.2f) < 0.18f ? 0.15f : 1f;   // a quick blink every few seconds
        float h = w * 0.55f * open;
        using var pen = new Pen(accent, Math.Max(2f, w * 0.07f)) { LineJoin = LineJoin.Round };
        using var lid = new GraphicsPath();
        lid.AddBezier(c.X - w, c.Y, c.X - w * 0.4f, c.Y - h, c.X + w * 0.4f, c.Y - h, c.X + w, c.Y);
        lid.AddBezier(c.X + w, c.Y, c.X + w * 0.4f, c.Y + h, c.X - w * 0.4f, c.Y + h, c.X - w, c.Y);
        g.DrawPath(pen, lid);
        if (open > 0.5f)
        {
            float r = w * 0.32f, drift = w * 0.12f * MathF.Sin(t * 0.8f);   // looking into the distance
            using var iris = new SolidBrush(accent);
            g.FillEllipse(iris, c.X - r + drift, c.Y - r, 2 * r, 2 * r);
        }
    }

    /// <summary>A plate with a fork and knife (lunch).</summary>
    public static void PlateArt(Graphics g, RectangleF a, float t, Color accent)
    {
        var c = new PointF(a.Left + a.Width / 2, a.Top + a.Height / 2);
        float r = Math.Min(a.Width, a.Height) * 0.3f;
        using var pen = new Pen(accent, Math.Max(2f, r * 0.09f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawEllipse(pen, c.X - r, c.Y - r, 2 * r, 2 * r);
        using var thin = new Pen(Color.FromArgb(140, accent), pen.Width * 0.7f);
        g.DrawEllipse(thin, c.X - r * 0.65f, c.Y - r * 0.65f, 1.3f * r, 1.3f * r);
        float fx = c.X - r * 1.45f, kx = c.X + r * 1.45f;
        g.DrawLine(pen, fx, c.Y - r, fx, c.Y + r);
        for (int i = -1; i <= 1; i++) g.DrawLine(pen, fx + i * r * 0.12f, c.Y - r, fx + i * r * 0.12f, c.Y - r * 0.6f);
        g.DrawLine(pen, kx, c.Y - r, kx, c.Y + r);
    }

    /// <summary>The marching figure from the break window (walks).</summary>
    public static void WalkArt(Graphics g, RectangleF a, float t, Color accent) =>
        StickFigure.Draw(g, a, Exercises.March(t, 1.1f, 0.7f), accent);

    /// <summary>A monitor with an eye-level line (desk check).</summary>
    public static void MonitorArt(Graphics g, RectangleF a, float t, Color accent)
    {
        float w = a.Width * 0.7f, h = w * 0.6f;
        var screen = new RectangleF(a.Left + (a.Width - w) / 2, a.Top + a.Height * 0.2f, w, h);
        using var pen = new Pen(accent, Math.Max(2f, w * 0.04f)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawRectangle(pen, screen.X, screen.Y, screen.Width, screen.Height);
        float cx = screen.X + w / 2;
        g.DrawLine(pen, cx, screen.Bottom, cx, screen.Bottom + h * 0.35f);
        g.DrawLine(pen, cx - w * 0.22f, screen.Bottom + h * 0.35f, cx + w * 0.22f, screen.Bottom + h * 0.35f);
        using var dash = new Pen(Color.FromArgb(170, accent), Math.Max(1.5f, w * 0.025f)) { DashStyle = DashStyle.Dash };
        float eye = screen.Y + h * 0.12f + 2 * MathF.Sin(t * 1.5f);
        g.DrawLine(dash, a.Left, eye, screen.Right + w * 0.08f, eye);
    }

    /// <summary>The sun setting on the horizon (end of the workday).</summary>
    public static void SunsetArt(Graphics g, RectangleF a, float t, Color accent)
    {
        float horizon = a.Top + a.Height * 0.62f, r = Math.Min(a.Width, a.Height) * 0.26f;
        var c = new PointF(a.Left + a.Width / 2, horizon + r * 0.15f + 3 * MathF.Sin(t * 0.6f));
        var state = g.Save();
        g.SetClip(new RectangleF(a.Left, a.Top, a.Width, horizon - a.Top));
        using (var sun = new SolidBrush(accent)) g.FillEllipse(sun, c.X - r, c.Y - r, 2 * r, 2 * r);
        g.Restore(state);
        using var pen = new Pen(accent, Math.Max(2f, r * 0.12f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, a.Left + a.Width * 0.08f, horizon, a.Right - a.Width * 0.08f, horizon);
        using var faint = new Pen(Color.FromArgb(120, accent), pen.Width * 0.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(faint, a.Left + a.Width * 0.25f, horizon + r * 0.45f, a.Right - a.Width * 0.25f, horizon + r * 0.45f);
        g.DrawLine(faint, a.Left + a.Width * 0.38f, horizon + r * 0.85f, a.Right - a.Width * 0.38f, horizon + r * 0.85f);
    }

    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ---------- window plumbing ----------

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x00000008 /* WS_EX_TOPMOST */ | 0x00000080 /* WS_EX_TOOLWINDOW: no taskbar/alt-tab entry */;
            return cp;
        }
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; // DWMWCP_ROUND (Windows 11)
        DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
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
            _fTitle.Dispose(); _fBody.Dispose(); _fSmall.Dispose(); _fButton.Dispose(); _fBig.Dispose();
        }
        base.Dispose(disposing);
    }
}
