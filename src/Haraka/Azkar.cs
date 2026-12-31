using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Haraka;

/// <summary>One dhikr: the Arabic text, how many times to say it, its source (for Quran verses) and its virtue.</summary>
public sealed record Dhikr(string Arabic, int Count, string Source = "", string Virtue = "");

/// <summary>
/// Morning and evening azkar (أذكار الصباح والمساء), exactly as on islambook.com/ar/azkr/1 and /2: the Quran verses in
/// Uthmani script with their verse numbers, the duas with full tashkeel, the counts and the virtue notes. The text lives
/// in AzkarText/morning.json and evening.json (built into the exe); the self-test checks them against checksums taken
/// from the site.
/// </summary>
public static class AzkarData
{
    sealed record Entry(string Text, int Count, string Source, string Virtue);

    public static IReadOnlyList<Dhikr> Morning { get; } = Load("morning.json");
    public static IReadOnlyList<Dhikr> Evening { get; } = Load("evening.json");

    static IReadOnlyList<Dhikr> Load(string name)
    {
        using var stream = typeof(AzkarData).Assembly.GetManifestResourceStream("Haraka.AzkarText." + name)
                           ?? throw new InvalidOperationException($"Missing built-in azkar file {name}");
        var entries = System.Text.Json.JsonSerializer.Deserialize<List<Entry>>(stream,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
        return entries.Select(e => new Dhikr(e.Text, Math.Max(1, e.Count), e.Source ?? "", e.Virtue ?? "")).ToList();
    }

    /// <summary>"Once", "3 times"... for the reader.</summary>
    /// <remarks>In Arabic the counted word changes after ten: ٣–١٠ مرات, ١١ and up مرة.</remarks>
    public static string Times(int n) =>
        n == 1 ? L.T("Once") : n == 2 ? L.T("Twice") : L.Rtl && n > 10 ? $"{n} مرة" : L.F("{0} times", n);
}

/// <summary>
/// The font islambook.com uses for both the Quran verses and the duas: KFGQPC HAFS Uthmanic Script v3.0 (King Fahd Glorious
/// Quran Printing Complex), built into the exe. It is registered privately for this app only (nothing is installed in
/// Windows). Falls back to Segoe UI if it can't be loaded.
/// </summary>
public static class QuranFont
{
    [DllImport("gdi32.dll")]
    static extern IntPtr AddFontMemResourceEx(IntPtr font, uint length, IntPtr reserved, out uint fonts);

    static bool _tried;
    static System.Drawing.Text.PrivateFontCollection? _collection;
    static FontFamily? _family;

    /// <summary>The font family, or null if it couldn't be loaded.</summary>
    public static FontFamily? Family
    {
        get
        {
            if (_tried) return _family;
            _tried = true;
            try
            {
                using var stream = typeof(QuranFont).Assembly.GetManifestResourceStream("Haraka.AzkarText.KFGQPC-HAFS-Uthmanic-v3.ttf");
                if (stream is null) return null;
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                // The memory stays allocated for the life of the app: both GDI (TextRenderer) and GDI+ read from it.
                IntPtr mem = Marshal.AllocCoTaskMem(bytes.Length);
                Marshal.Copy(bytes, 0, mem, bytes.Length);
                AddFontMemResourceEx(mem, (uint)bytes.Length, IntPtr.Zero, out _);   // so TextRenderer (GDI) can find it by name
                _collection = new System.Drawing.Text.PrivateFontCollection();
                _collection.AddMemoryFont(mem, bytes.Length);
                _family = _collection.Families.FirstOrDefault();
            }
            catch { _family = null; }
            return _family;
        }
    }

    public static Font Create(float pixels) =>
        Family is FontFamily f ? new Font(f, pixels, GraphicsUnit.Pixel) : new Font("Segoe UI", pixels, GraphicsUnit.Pixel);
}

/// <summary>
/// The azkar reader: one dhikr at a time in large Arabic text, with how many times to say it. Like the other windows it
/// appears on top without taking keyboard focus.
/// </summary>
public sealed class AzkarForm : Form
{
    static readonly Color Bg = Color.FromArgb(22, 20, 52);
    static readonly Color Card = Color.FromArgb(48, 41, 92);
    static readonly Color Accent = Color.FromArgb(255, 196, 120);
    static readonly Color TextMain = Color.FromArgb(255, 247, 235);
    static readonly Color TextMuted = Color.FromArgb(176, 172, 214);

    readonly IReadOnlyList<Dhikr> _items;
    readonly bool _morning;
    readonly Button _back, _next, _later;
    readonly Font _fSmall, _fButton, _fCount;
    readonly float _k;
    readonly int[] _left;                 // how many repetitions are left for each dhikr (counts down as you tap)
    readonly Rectangle _box;              // the text panel: tap it to count
    readonly System.Windows.Forms.Timer _anim = new() { Interval = 30 };   // runs only while the tap pulse / auto-advance plays
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    double _tapAt = -10, _advanceAt = -1;
    int _index;

    /// <summary>True once you've reached the last dhikr and pressed Done.</summary>
    public bool Finished { get; private set; }

    public AzkarForm(bool morning)
    {
        _morning = morning;
        _items = morning ? AzkarData.Morning : AzkarData.Evening;
        _k = DeviceDpi / 96f;
        Text = morning ? L.T("Haraka — morning azkar") : L.T("Haraka — evening azkar");
        Icon = AppIcon.Shared;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        BackColor = Bg;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(S(680), S(650));

        _fSmall = new Font("Segoe UI Semibold", 12.5f * _k, GraphicsUnit.Pixel);
        _fButton = new Font("Segoe UI Semibold", 14 * _k, GraphicsUnit.Pixel);
        _fCount = new Font("Segoe UI Semibold", 22 * _k, GraphicsUnit.Pixel);
        _left = _items.Select(i => i.Count).ToArray();
        _box = new Rectangle(S(32), S(112), ClientSize.Width - S(64), S(430));

        _back = MakeButton("", primary: false);
        _next = MakeButton("", primary: true);
        Tones.Label(_back, L.T("Back"), Tones.Mark.Back);
        _later = MakeButton(L.T("Close"), primary: false);
        _back.Click += (_, _) => { if (_index > 0) Go(_index - 1); };
        _next.Click += (_, _) =>
        {
            if (_index + 1 < _items.Count) Go(_index + 1);
            else { Finished = true; Close(); }
        };
        _later.Click += (_, _) => Close();
        Tones.Apply(_later, Tone.Danger, Accent, Bg);
        Tones.Apply(_back, Tone.Touch, Accent, Bg);
        Tones.Apply(_next, Tone.Primary, Accent, Bg);
        // Close (red) · Back · Next at the end of the row (right in English, left in Arabic).
        int pad = S(32), gap = S(12), y = S(582), h = S(44);
        Tones.Row(pad, ClientSize.Width - pad, y, h, gap, _later, _back, _next);
        UpdateButtons();
        MouseDown += OnMouseDown;
        MouseMove += (_, e) => Cursor = _box.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        _anim.Tick += (_, _) => OnAnim();
    }

    int S(float v) => (int)MathF.Round(v * _k);
    double Now => _clock.Elapsed.TotalSeconds;

    void Go(int index)
    {
        _index = index;
        _advanceAt = -1;
        UpdateButtons();
        Invalidate();
    }

    // ---------- the counter ----------

    /// <summary>One repetition said: count down. At zero a soft chime plays and the next dhikr comes up by itself.</summary>
    void Count()
    {
        if (_left[_index] == 0 || _advanceAt >= 0) return;
        _left[_index]--;
        _tapAt = Now;
        if (_left[_index] == 0)
        {
            Sounds.PlayAzkarChime();
            _advanceAt = Now + 0.8;   // a moment to see the tick, then move on (after the last one, the reader closes)
        }
        _anim.Start();
        Invalidate();
    }

    /// <summary>Right-click: start this dhikr's count over.</summary>
    void ResetCount()
    {
        _left[_index] = _items[_index].Count;
        _advanceAt = -1;
        Invalidate();
    }

    void OnAnim()
    {
        if (_advanceAt >= 0 && Now >= _advanceAt)
        {
            if (_index + 1 < _items.Count) Go(_index + 1);
            else { _anim.Stop(); Finished = true; Close(); return; }
        }
        if (_advanceAt < 0 && Now - _tapAt > 0.4) _anim.Stop();
        Invalidate();
    }

    void OnMouseDown(object? sender, MouseEventArgs e)
    {
        if (_box.Contains(e.Location))
        {
            if (e.Button == MouseButtons.Left) Count();
            else if (e.Button == MouseButtons.Right) ResetCount();
            return;
        }
        DragWindow(sender, e);
    }

    /// <summary>Space or Enter counts too (once you've clicked the window), so a count of 100 doesn't need the mouse.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.Space or Keys.Enter) { Count(); return true; }
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void UpdateButtons()
    {
        _back.Enabled = _index > 0;
        bool more = _index + 1 < _items.Count;
        Tones.Label(_next, more ? L.T("Next") : L.T("Done"), more ? Tones.Mark.Next : Tones.Mark.Check);
        _back.Invalidate();   // dims its chevron when disabled
    }

    /// <summary>Haraka.exe --azkar-preview &lt;folder&gt;: renders a few pages of each reading to PNG.</summary>
    internal static void RenderPreview(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (bool morning in new[] { true, false })
            foreach (int page in morning ? new[] { 0, 4, 6, 9, 10, 16, 26, 27 } : new[] { 1, 9, 10 })
            {
                using var f = new AzkarForm(morning);
                f.Opacity = 0;   // shown but see-through, so the buttons render too
                f.Show();
                f._index = page;
                if (page == 27) f._left[page] = Math.Max(1, f._items[page].Count * 3 / 10);   // show a count in progress
                f.UpdateButtons();
                using var bmp = new Bitmap(f.Width, f.Height);
                f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(Path.Combine(dir, $"azkar-{(morning ? "morning" : "evening")}-{page + 1}.png"));
            }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = ClientSize.Width, pad = S(32);

        using (var accent = new SolidBrush(Accent)) g.FillRectangle(accent, 0, 0, w, S(5));
        using (var border = new Pen(Card)) g.DrawRectangle(border, 0, 0, w - 1, ClientSize.Height - 1);

        var d = _items[_index];
        string arabicTitle = _morning ? "أذكار الصباح" : "أذكار المساء";
        string position = L.F("{0} OF {1}", _index + 1, _items.Count);
        if (L.Rtl)
            TextRenderer.DrawText(g, $"{arabicTitle}  ·  {position}", _fSmall, new Rectangle(pad, S(26), w - 2 * pad, S(22)), Accent, L.Direction);
        else
        {
            TextRenderer.DrawText(g, $"{(_morning ? "MORNING AZKAR" : "EVENING AZKAR")}  ·  {position}", _fSmall,
                new Point(pad, S(26)), TextMuted);
            TextRenderer.DrawText(g, arabicTitle, _fSmall,
                new Rectangle(0, S(26), w - pad, S(22)), Accent, TextFormatFlags.Right | TextFormatFlags.RightToLeft);
        }
        int left = _left[_index];
        int ringD = S(56);
        // The counter ring sits on the far side: the right in English, the left in Arabic.
        var ring = new RectangleF(L.Rtl ? pad : w - pad - ringD, S(52), ringD, ringD);
        int labelX = L.Rtl ? pad + ringD + S(16) : pad, labelW = w - 2 * pad - ringD - S(16);
        string heading = AzkarData.Times(d.Count);
        TextRenderer.DrawText(g, heading, _fSmall, new Rectangle(labelX, S(58), labelW, S(22)), TextMain,
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | L.Direction);
        string status = left == 0 ? L.T("Done") : left == d.Count ? L.T("Click the text each time you say it") : L.F("{0} of {1} said", d.Count - left, d.Count);
        TextRenderer.DrawText(g, status, _fSmall, new Rectangle(labelX, S(80), labelW, S(20)),
            left == 0 ? Accent : TextMuted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | L.Direction);

        // The counter: a ring that fills as you count, with what's left in the middle (a tick when done).
        float pulse = (float)Math.Clamp(1 - (Now - _tapAt) / 0.35, 0, 1);
        var r = RectangleF.Inflate(ring, S(3) * pulse, S(3) * pulse);
        float width = MathF.Max(3, 5 * _k);
        using (var track = new Pen(Card, width)) g.DrawEllipse(track, r);
        float sweep = 360f * (d.Count - left) / d.Count;
        if (sweep > 0)
            using (var arc = new Pen(Accent, width) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(arc, r, -90, sweep);
        TextRenderer.DrawText(g, left == 0 ? "✓" : left.ToString(), _fCount, Rectangle.Round(r), left == 0 ? Accent : TextMain,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        // Arabic text: the biggest size that fits the box. Tapping the box counts (it flashes briefly).
        var box = _box;
        using (var panel = new SolidBrush(Card)) g.FillRectangle(panel, box);
        if (pulse > 0)
            using (var flash = new SolidBrush(Color.FromArgb((int)(40 * pulse), Accent))) g.FillRectangle(flash, box);
        using (var bar = new SolidBrush(Accent))
            g.FillRectangle(bar, box.Left, box.Bottom - S(4), box.Width * (d.Count - left) / (float)d.Count, S(4));
        var inner = Rectangle.Inflate(box, -S(20), -S(14));
        inner.Height -= S(4);   // keep clear of the progress bar
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft | TextFormatFlags.Right | TextFormatFlags.NoPadding;

        // Like islambook.com: the text and the virtue below it in the KFGQPC Uthmanic Hafs font, the virtue at 72% of
        // the text size. Use the biggest size (up to the site's 30 px) at which both fit the panel.
        // The verse citation (e.g. [آيَةُ الْكُرْسِيِّ - الْبَقَرَةُ 255].) goes right under the verse, as on the site.
        string arabic = ForQuranFont(d.Arabic), source = ForQuranFont(d.Source), virtue = ForQuranFont(d.Virtue);
        Font? font = null, small = null;
        int textH = 0, sourceH = 0, virtueH = 0, gap = virtue.Length > 0 ? S(14) : 0;
        for (float px = 30; px >= 12; px -= 1)
        {
            font?.Dispose(); small?.Dispose();
            font = QuranFont.Create(px * _k);
            small = QuranFont.Create(MathF.Max(12, px * 0.72f) * _k);
            var measure = new Size(inner.Width, int.MaxValue);
            textH = TextRenderer.MeasureText(g, arabic, font, measure, flags).Height;
            sourceH = source.Length > 0 ? TextRenderer.MeasureText(g, source, small, measure, flags).Height : 0;
            virtueH = virtue.Length > 0 ? TextRenderer.MeasureText(g, virtue, small, measure, flags).Height : 0;
            if (textH + sourceH + gap + virtueH <= inner.Height) break;
        }
        // The whole block is centred vertically in the panel (short dhikr would otherwise hug the top).
        int top = inner.Top + Math.Max(0, (inner.Height - textH - sourceH - gap - virtueH) / 2);
        TextRenderer.DrawText(g, arabic, font!, new Rectangle(inner.Left, top, inner.Width, textH), TextMain, flags);
        if (source.Length > 0)
            TextRenderer.DrawText(g, source, small!, new Rectangle(inner.Left, top + textH, inner.Width, sourceH), TextMuted, flags);
        if (virtue.Length > 0)
        {
            int vy = top + textH + sourceH + gap;
            using (var rule = new Pen(Color.FromArgb(90, Accent))) g.DrawLine(rule, inner.Right - S(80), vy - gap / 2, inner.Right, vy - gap / 2);
            TextRenderer.DrawText(g, virtue, small!, new Rectangle(inner.Left, vy, inner.Width, Math.Max(0, inner.Bottom - vy)), Accent, flags);
        }
        font!.Dispose(); small!.Dispose();

        TextRenderer.DrawText(g, L.T("Click the text (or press Space) to count  ·  right-click to start over"), _fSmall,
            new Rectangle(pad, box.Bottom + S(4), w - 2 * pad, S(20)), TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
    }

    /// <summary>
    /// The KFGQPC Uthmanic font draws آ as an alef plus a separate madda mark (U+0627 U+0653), which is how the Quran
    /// text on islambook.com is written. Some duas there use the combined letter آ (U+0622) instead; browsers cope, but
    /// Windows text drawing then fails to join it with a lam before it ("الْآخِرَةِ" falls apart). So for drawing only, the
    /// combined letter is split into those two; the stored text stays exactly as on the site.
    /// </summary>
    internal static string ForQuranFont(string s) =>
        s.Replace(((char)0x0622).ToString(), new string(new[] { (char)0x0627, (char)0x0653 }));

    Button MakeButton(string text, bool primary)
    {
        var b = new Button
        {
            Text = text, Font = _fButton, FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Accent : Card, ForeColor = primary ? Bg : TextMain,
            Cursor = Cursors.Hand, TabStop = false,   // Enter/Space while you type elsewhere can't press anything
        };
        b.FlatAppearance.BorderSize = 0;
        Controls.Add(b);
        return b;
    }

    // ---------- window plumbing ----------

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
        int round = 2;
        DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
    }

    void DragWindow(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, 0xA1 /* WM_NCLBUTTONDOWN */, (IntPtr)2 /* HTCAPTION */, IntPtr.Zero);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _anim.Dispose(); _fSmall.Dispose(); _fButton.Dispose(); _fCount.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>
/// When the azkar come up: the morning azkar after your first break of the day (from the first completed exercise, until
/// the evening ones are due), the evening azkar once the evening time (default 4 PM) has passed, or right after the
/// exercise if a break is about to start then (the 4 PM workout). Each is offered as a small card with "Read now" /
/// "Later"; never during a meeting, an exercise window, or the minute before a break.
/// </summary>
public sealed class AzkarCoach : IFeature, IPausable
{
    readonly IAzkarSettings _s;
    AzkarForm? _reader;
    const string CardKey = "azkar";
    bool _morningDue, _eveningDue;
    DateTime _morningAt, _eveningAt;
    int _morningIgnored, _eveningIgnored;
    string _day = "";
    readonly Attention _attention;

    public AzkarCoach(IAzkarSettings s, Attention attention)
    {
        _s = s; _attention = attention;
    }

    static string Today => Clock.Now.ToString("yyyy-MM-dd");
    PrayerDay? _prayers;   // today's prayer times, from the last tick (for the menu)

    void RollDay()
    {
        if (_day == Today) return;
        _day = Today;
        _morningDue = _eveningDue = false;
        _morningIgnored = _eveningIgnored = 0;
    }

    /// <summary>Time to pray before the azkar are offered.</summary>
    static readonly TimeSpan AfterPrayer = TimeSpan.FromMinutes(20);

    /// <summary>
    /// When each set is offered. Morning: from Fajr (plus time to pray) until Dhuhr. Evening: from Asr (plus time to
    /// pray) until the end of the day. Without prayer times yet (no location): before / after the evening fallback time.
    /// </summary>
    internal static (DateTime From, DateTime Until) Window(bool morning, PrayerDay? p, DateTime now, int eveningFallbackMinutes)
    {
        var day = now.Date;
        if (p is not null)
            return morning ? (p.Fajr + AfterPrayer, p.Dhuhr) : (p.Asr + AfterPrayer, day.AddDays(1));
        var split = day.AddMinutes(eveningFallbackMinutes);
        return morning ? (day, split) : (split, day.AddDays(1));
    }

    /// <summary>A card is on screen offering the azkar (tests).</summary>
    internal bool Offering => _attention.Showing(CardKey);

    /// <summary>The call the tray app knew about at the last tick (for the menu).</summary>
    string _callApp = "";

    /// <summary>
    /// Called every second. Each set becomes due once its window opens (morning after Fajr, evening after Asr; every
    /// day, workday or not) and is offered the first time you're at the PC. The card is Important: it waits during an
    /// exercise window, a game, a meeting, a pause, and the minute before a break (it comes after it instead).
    /// </summary>
    public void Tick(Moment m)
    {
        RollDay();
        _prayers = m.Prayers;
        _callApp = m.Meeting ? m.CallApp : "";
        if (!_s.Azkar.Enabled || _attention.Showing(CardKey) || _reader is not null) return;
        var now = m.Now;
        var morning = Window(true, m.Prayers, now, _s.Azkar.EveningMinutes);
        var evening = Window(false, m.Prayers, now, _s.Azkar.EveningMinutes);
        // (Ignored three times today = you don't want it today: no more offers.)
        // Read on another PC in the meantime.
        if (_s.State.AzkarMorningDate == Today) _morningDue = false;
        if (_s.State.AzkarEveningDate == Today) _eveningDue = false;
        if (!_morningDue && _morningIgnored < 3 && _s.State.AzkarMorningDate != Today && now >= morning.From && now < morning.Until)
        { _morningDue = true; _morningAt = now; }
        if (!_eveningDue && _eveningIgnored < 3 && _s.State.AzkarEveningDate != Today && now >= evening.From && now < evening.Until)
        { _eveningDue = true; _eveningAt = now; }

        if (m.Idle > TimeSpan.FromMinutes(2)) return;   // you're away; offered again when you're back
        // Important: the arbiter holds it during an exercise window, a game, a call, a pause, and the minute before a break.
        if (_eveningDue && now >= _eveningAt && now >= evening.From) { _attention.Want(Offer(morning: false)); return; }
        if (_morningDue && now >= _morningAt && now < morning.Until) _attention.Want(Offer(morning: true));
    }

    public void ShowNow(bool morning) => OpenReader(morning, manual: true);

    /// <summary>The offer stays a minute, then goes by itself (asked again later, three times at most).</summary>
    internal static readonly TimeSpan CardLifetime = Attention.MaxLifetime;

    CardRequest Offer(bool morning) => new()
    {
        Key = CardKey,
        Priority = Priority.Important,
        Lifetime = CardLifetime,
        Create = () =>
        {
            var title = L.Rtl ? (morning ? "أذكار الصباح" : "أذكار المساء") : morning ? "أذكار الصباح  ·  Morning azkar" : "أذكار المساء  ·  Evening azkar";
            var body = morning ? L.T("A few minutes of morning remembrance. Read them now?") : L.T("A few minutes of evening remembrance. Read them now?");
            return new InfoToast(InfoToast.Dawn, title, body, "", new[] { L.T("Read now"), L.T("Later") }, morning ? InfoToast.Sun : InfoToast.Crescent);
        },
        Shown = card =>
        {
            Sounds.PlayAzkarChime();
            card.FormClosed += (_, _) =>
            {
                int answer = ((InfoToast)card).Answer;
                if (_attention.ClosingForBreak) return;   // a break started: still due, offered again once it's over
                if (answer == 0) { OpenReader(morning, manual: false); return; }
                var again = Clock.Now.AddMinutes(answer == 1 ? 20 : 30);   // Later = 20 min; ignored = 30 min, up to three times
                if (morning) { _morningAt = again; if (answer < 0 && ++_morningIgnored >= 3) _morningDue = false; }
                else { _eveningAt = again; if (answer < 0 && ++_eveningIgnored >= 3) _eveningDue = false; }
            };
        },
    };

    void OpenReader(bool morning, bool manual)
    {
        if (_reader is not null) return;
        if (!manual)
        {
            // Opened from the card: counts as read for today, so it isn't offered again.
            if (morning) { _s.State.AzkarMorningDate = Today; _morningDue = false; }
            else { _s.State.AzkarEveningDate = Today; _eveningDue = false; }
            _s.Save();
        }
        _reader = new AzkarForm(morning);
        _attention.Exclusive(_reader);   // a break waits while you read
        _reader.FormClosed += (_, _) =>
        {
            bool finished = _reader!.Finished;
            _reader = null;
            if (manual && finished)
            {
                if (morning) _s.State.AzkarMorningDate = Today; else _s.State.AzkarEveningDate = Today;
                _s.Save();
            }
        };
        if (_attention.Headless) _ = _reader.Handle; else _reader.Show();
    }

    /// <summary>The reader is open (tests, the day simulator).</summary>
    internal AzkarForm? Reader => _reader;

    public void Close() => _reader?.Close();

    /// <summary>A game started: the reader steps aside, keeping the zikr you were on and its count.</summary>
    public bool Suspend()
    {
        if (_reader is null) return false;
        _reader.Hide();
        _attention.SetAside(_reader, true);
        return true;
    }

    public void Resume()
    {
        if (_reader is null) return;
        _attention.SetAside(_reader, false);
        Sounds.PlayAzkarChime();
        _reader.Show();
    }

    public string? Status(Moment m) => null;

    /// <summary>The azkar half of tray → "Prayer times and azkar".</summary>
    public void AddMenu(MenuBuilder menu)
    {
        var root = menu.Submenu("prayer", L.T("Prayer times and azkar"), MenuBuilder.Prayer);
        var azkarOn = new ToolStripMenuItem(L.T("Morning and evening azkar"), null, (_, _) => { _s.Azkar.Enabled = !_s.Azkar.Enabled; _s.Save(); });
        var morningWhen = MenuHelpers.Info();
        var eveningWhen = MenuHelpers.Info();
        var meeting = MenuHelpers.Info();
        root.DropDownItems.AddRange(new ToolStripItem[]
        {
            azkarOn, morningWhen, eveningWhen,
            new ToolStripMenuItem(L.T("Read the morning azkar now"), null, (_, _) => ShowNow(morning: true)),
            new ToolStripMenuItem(L.T("Read the evening azkar now"), null, (_, _) => ShowNow(morning: false)),
            new ToolStripSeparator(), meeting,
        });
        root.DropDownOpening += (_, _) =>
        {
            azkarOn.Checked = _s.Azkar.Enabled;
            if (_prayers is PrayerDay p)
            {
                morningWhen.Text = L.F("Morning: after Fajr ({0}) until Dhuhr ({1})", p.Fajr.ToString("t"), p.Dhuhr.ToString("t"));
                eveningWhen.Text = L.F("Evening: after Asr ({0})", p.Asr.ToString("t"));
            }
            else
            {
                morningWhen.Text = L.T("Morning: after Fajr · Evening: after Asr");
                eveningWhen.Text = L.T("Waiting for your location…");
            }
            meeting.Text = _callApp.Length > 0 ? L.F("In a call ({0}): athan is quiet and short, azkar wait", _callApp) : L.T("No call detected");
        };
    }
}
