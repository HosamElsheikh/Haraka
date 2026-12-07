using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Haraka;

public enum WaterAnswer { Drank, Later, Ignored }

/// <summary>
/// The drink-water reminder: a small "water" card in the corner of the screen (deep-blue water with moving waves,
/// a droplet falling into a glass that shows today's progress). Deliberately looks nothing like the exercise window.
/// It never takes keyboard focus, so it can't swallow what you're typing.
/// </summary>
public sealed class WaterToast : Form, IExpiring
{
    static readonly Color Deep = Color.FromArgb(9, 37, 64);
    static readonly Color Sea = Color.FromArgb(14, 78, 122);
    static readonly Color Aqua = Color.FromArgb(94, 204, 245);
    static readonly Color Foam = Color.FromArgb(225, 245, 255);
    static readonly Color Mist = Color.FromArgb(160, 200, 228);

    readonly string _title, _body, _progress, _weather;
    readonly string _drankLabel, _laterLabel;   // "Drank it" / "Remind me later"; the tray-icon card uses its own (empty: no button)
    readonly WeatherNow? _sky;   // draws a small weather icon before the weather lines
    readonly float _fromFill, _toFill;   // glass level before / after this glass (0..1)
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly System.Windows.Forms.Timer _frame = new() { Interval = 30 };
    readonly Font _fTitle, _fBody, _fSmall, _fButton;
    readonly float _k;
    RectangleF _drankBtn, _laterBtn;
    bool _hoverDrank, _hoverLater;
    double _drankAt = -1;    // clock time when "Drank it" was clicked (plays the fill, then closes)
    double _closingAt = -1;  // clock time the fade-out started

    public WaterAnswer Answer { get; private set; } = WaterAnswer.Ignored;

    public WaterToast(string title, string body, string progress, string weather, float fromFill, float toFill, WeatherNow? sky = null,
        string? drankLabel = null, string? laterLabel = null)
    {
        _title = title; _body = body; _progress = progress; _weather = weather; _sky = sky;
        _drankLabel = drankLabel ?? L.T("Drank it");
        _laterLabel = laterLabel ?? L.T("Remind me later");
        _fromFill = Math.Clamp(fromFill, 0, 1); _toFill = Math.Clamp(toFill, 0, 1);
        _k = DeviceDpi / 96f;

        Text = L.T("Haraka — water");
        Icon = AppIcon.Shared;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Deep;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(S(392), S(186));
        Opacity = 0;

        _fTitle = new Font("Segoe UI Semibold", 17 * _k, GraphicsUnit.Pixel);
        _fBody = new Font("Segoe UI", 13 * _k, GraphicsUnit.Pixel);
        _fSmall = new Font("Segoe UI", 11.5f * _k, GraphicsUnit.Pixel);
        _fButton = new Font("Segoe UI Semibold", 12.5f * _k, GraphicsUnit.Pixel);

        Location = ToastStack.Place(this, _k);

        float bx = S(132), by = S(142), bh = S(30);
        // "Drank it" at the end of the row (right in English, left in Arabic), "Remind me later" before it.
        _drankBtn = _drankLabel.Length == 0 ? RectangleF.Empty : new RectangleF(L.Rtl ? bx : bx + S(128), by, S(118), bh);
        _laterBtn = new RectangleF(L.Rtl ? bx + S(126) : bx, by, S(120), bh);

        MouseMove += (_, e) =>
        {
            bool d = _drankBtn.Contains(e.Location), l = _laterBtn.Contains(e.Location);
            if (d != _hoverDrank || l != _hoverLater) { _hoverDrank = d; _hoverLater = l; Invalidate(); }
            Cursor = d || l ? Cursors.Hand : Cursors.Default;
        };
        MouseLeave += (_, _) => { _hoverDrank = _hoverLater = false; Invalidate(); };
        MouseClick += (_, e) =>
        {
            if (_drankAt >= 0 || _closingAt >= 0) return;
            if (_drankBtn.Contains(e.Location)) { Answer = WaterAnswer.Drank; _drankAt = Now; }
            else if (_laterBtn.Contains(e.Location)) { Answer = WaterAnswer.Later; _closingAt = Now; }
        };

        _frame.Tick += (_, _) => OnFrame();
        _frame.Start();
    }

    int S(float v) => (int)MathF.Round(v * _k);
    double Now => _clock.Elapsed.TotalSeconds;

    /// <summary>Time's up (see <see cref="Attention"/>): fade away quietly, unless the glass is filling.</summary>
    public void Expire()
    {
        if (_closingAt >= 0 || _drankAt >= 0 || IsDisposed) return;
        if (!Visible) { Close(); return; }
        _closingAt = Now;
    }

    void OnFrame()
    {
        double t = Now;
        if (_closingAt < 0)
        {
            Opacity = Math.Min(1, t / 0.25);
            if (_drankAt >= 0 && t - _drankAt > 1.4) _closingAt = t;              // let the glass fill, then go
        }
        else
        {
            double f = 1 - (t - _closingAt) / 0.35;
            if (f <= 0) { Close(); return; }
            Opacity = f;
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) => Render(e.Graphics, (float)Now);

    /// <summary>Haraka.exe --water-preview &lt;folder&gt;: renders a few frames of the reminder to a PNG.</summary>
    public static void RenderPreview(string dir)
    {
        Directory.CreateDirectory(dir);
        var sample = new WeatherNow("Cairo, Egypt", 29, 31, 22, 33, DateTime.Now, Code: 2);
        using var toast = new WaterToast(L.T("Water time"), L.T("You just worked out: have a glass of water."),
            L.F("{0} of {1} ml today", 750, 1750), WaterCoach.CardWeather(sample), 3 / 7f, 4 / 7f, sky: sample);
        var frames = new (float t, double drankAt)[] { (0.3f, -1), (0.62f, -1), (0.9f, -1), (2.5f, -1), (3.3f, 2.6), (4.0f, 2.6) };
        int w = toast.ClientSize.Width, h = toast.ClientSize.Height;
        using var sheet = new Bitmap(w * 3, h * 2);
        using (var g = Graphics.FromImage(sheet))
            for (int i = 0; i < frames.Length; i++)
            {
                using var frame = new Bitmap(w, h);
                using (var fg = Graphics.FromImage(frame))
                {
                    toast._drankAt = frames[i].drankAt;
                    toast.Render(fg, frames[i].t);
                }
                g.DrawImage(frame, (i % 3) * w, (i / 3) * h);
            }
        sheet.Save(Path.Combine(dir, "WaterToast.png"));

        // Left-click on the water icon: the same card, with when the next reminder comes.
        using var status = new WaterToast(L.T("Water today"), L.F("Next reminder at {0} (in {1}).", DateTime.Today.AddHours(14).AddMinutes(15).ToString("t"), L.F("{0} min", 25)),
            L.F("{0} of {1} ml today", 750, 1750), WaterCoach.CardWeather(sample), 3 / 7f, 4 / 7f, sky: sample, drankLabel: L.T("Drank a glass"), laterLabel: L.T("OK"));
        using var shot = new Bitmap(w, h);
        using (var sg = Graphics.FromImage(shot)) status.Render(sg, 2.5f);
        shot.Save(Path.Combine(dir, "WaterStatus.png"));
    }

    void Render(Graphics g, float t)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = ClientSize.Width, h = ClientSize.Height;

        using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h), Sea, Deep, LinearGradientMode.Vertical))
            g.FillRectangle(bg, 0, 0, w, h);

        // Two layers of slow waves along the bottom.
        DrawWave(g, w, h, baseY: h - S(20), amp: S(5), len: S(120), speed: 34, t, Color.FromArgb(46, Aqua));
        DrawWave(g, w, h, baseY: h - S(13), amp: S(4), len: S(85), speed: -22, t, Color.FromArgb(58, Aqua));

        // ---- the glass ----
        var glass = new RectangleF(S(26), S(34), S(72), S(104));
        float fill = _fromFill;
        if (_drankAt >= 0) fill = Exercises.Lerp(_fromFill, _toFill, Exercises.Smooth((float)((t - _drankAt) / 1.1)));
        DrawGlass(g, glass, fill, t);

        // A droplet falls into the glass when the card appears (and again when you tap "Drank it").
        double dropStart = _drankAt >= 0 ? _drankAt : 0.15;
        DrawDroplet(g, glass, SurfaceY(glass, fill), (float)(t - dropStart));

        // ---- text ----
        float tx = S(132);
        int textW = w - (int)tx - S(14);
        TextRenderer.DrawText(g, _title, _fTitle, new Rectangle((int)tx, S(14), textW, S(26)), Foam, TextFormatFlags.NoPadding | L.Direction);
        TextRenderer.DrawText(g, _body, _fBody, new Rectangle((int)tx, S(42), textW, S(36)), Mist,
            TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | L.Direction);
        TextRenderer.DrawText(g, _progress, _fSmall, new Rectangle((int)tx, S(82), textW, S(18)),
            Color.FromArgb(225, Foam), TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | L.Direction);
        // Weather: up to two lines (conditions; feels-like and humidity), with a small icon in front when known.
        var lines = _weather.Split('\n');
        int iconW = _sky is { Sky: not Sky.Unknown } ? S(38) : 0;   // the icon spans both weather lines
        if (iconW > 0)
        {
            float ix = L.Rtl ? tx + textW - S(30) : tx;
            DrawSky(g, new RectangleF(ix, S(102), S(30), S(30)), _sky!, Color.FromArgb(225, Foam), t);
        }
        for (int i = 0; i < lines.Length && i < 2; i++)
        {
            int ox = L.Rtl ? 0 : iconW;
            TextRenderer.DrawText(g, lines[i], _fSmall, new Rectangle((int)tx + ox, S(100 + 18 * i), textW - iconW, S(18)),
                Color.FromArgb(i == 0 ? 215 : 175, Mist), TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | L.Direction);
        }

        // ---- buttons ----
        if (_drankLabel.Length > 0) DrawButton(g, _drankBtn, _drankAt >= 0 ? L.T("Cheers!") : _drankLabel, filled: true, _hoverDrank);
        DrawButton(g, _laterBtn, _laterLabel, filled: false, _hoverLater);

        using var border = new Pen(Color.FromArgb(70, Aqua));
        g.DrawRectangle(border, 0, 0, w - 1, h - 1);
    }

    /// <summary>A tiny line icon for the sky: sun or moon, cloud, rain drops, snow dots, a lightning bolt, fog lines.</summary>
    static void DrawSky(Graphics g, RectangleF r, WeatherNow w, Color c, float t)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float u = r.Width / 16f;
        using var pen = new Pen(c, MathF.Max(1.3f, 1.5f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(c);
        PointF P(float x, float y) => new(r.Left + x * u, r.Top + y * u);

        void SunOrMoon(float cx, float cy, float rad, bool rays)
        {
            if (w.IsDay)
            {
                g.FillEllipse(fill, r.Left + (cx - rad) * u, r.Top + (cy - rad) * u, 2 * rad * u, 2 * rad * u);
                if (!rays) return;
                for (int i = 0; i < 8; i++)
                {
                    float a = i * MathF.PI / 4 + t * 0.3f;
                    g.DrawLine(pen, P(cx + (rad + 1.6f) * MathF.Cos(a), cy + (rad + 1.6f) * MathF.Sin(a)),
                                    P(cx + (rad + 3.2f) * MathF.Cos(a), cy + (rad + 3.2f) * MathF.Sin(a)));
                }
            }
            else
            {
                using var moon = new GraphicsPath();
                moon.AddEllipse(r.Left + (cx - rad - 1) * u, r.Top + (cy - rad - 1) * u, 2 * (rad + 1) * u, 2 * (rad + 1) * u);
                using var region = new Region(moon);
                using var bite = new GraphicsPath();
                bite.AddEllipse(r.Left + (cx - rad + 2) * u, r.Top + (cy - rad - 3) * u, 2 * (rad + 1) * u, 2 * (rad + 1) * u);
                region.Exclude(bite);
                g.FillRegion(fill, region);
            }
        }

        void Cloud(float dy)
        {
            using var path = new GraphicsPath();
            path.AddArc(P(2, 7 + dy).X, P(2, 7 + dy).Y, 6 * u, 6 * u, 90, 180);
            path.AddArc(P(4.5f, 3.5f + dy).X, P(4.5f, 3.5f + dy).Y, 7 * u, 7 * u, 200, 140);
            path.AddArc(P(9, 6 + dy).X, P(9, 6 + dy).Y, 6 * u, 6 * u, 270, 180);
            path.CloseFigure();
            g.DrawPath(pen, path);
        }

        switch (w.Sky)
        {
            case Sky.Clear: SunOrMoon(8, 8, 3.6f, rays: true); break;
            case Sky.PartlyCloudy: SunOrMoon(11, 4.5f, 2.6f, rays: false); Cloud(2); break;
            case Sky.Cloudy: Cloud(1); break;
            case Sky.Fog:
                for (int i = 0; i < 3; i++) g.DrawLine(pen, P(2 + i % 2 * 2, 5 + 3.5f * i), P(14 - (i + 1) % 2 * 2, 5 + 3.5f * i));
                break;
            case Sky.Rain:
                Cloud(-2);
                for (int i = 0; i < 3; i++) { float x = 5 + 3.2f * i, d = (t * 1.5f + i * 0.33f) % 1f; g.DrawLine(pen, P(x, 12 + 2 * d), P(x - 0.8f, 13.6f + 2 * d)); }
                break;
            case Sky.Snow:
                Cloud(-2);
                for (int i = 0; i < 3; i++) g.FillEllipse(fill, P(4.4f + 3.2f * i, 12.6f + (i % 2)).X, P(0, 12.6f + (i % 2)).Y, 1.8f * u, 1.8f * u);
                break;
            case Sky.Storm:
                Cloud(-2);
                g.DrawLines(pen, new[] { P(9, 10), P(7, 13), P(9.5f, 13), P(7.5f, 16) });
                break;
        }
    }

    void DrawWave(Graphics g, int w, int h, float baseY, float amp, float len, float speed, float t, Color c)
    {
        var pts = new List<PointF> { new(0, h) };
        for (float x = 0; x <= w; x += 6)
            pts.Add(new PointF(x, baseY + amp * MathF.Sin(2 * MathF.PI * (x + speed * t) / len)));
        pts.Add(new PointF(w, h));
        using var b = new SolidBrush(c);
        g.FillPolygon(b, pts.ToArray());
    }

    void DrawGlass(Graphics g, RectangleF r, float fill, float t)
    {
        // Slightly tapered tumbler.
        float taper = r.Width * 0.12f;
        PointF tl = new(r.Left, r.Top), tr = new(r.Right, r.Top);
        PointF bl = new(r.Left + taper, r.Bottom), br = new(r.Right - taper, r.Bottom);

        using var path = new GraphicsPath();
        path.AddPolygon(new[] { tl, tr, br, bl });

        // Water inside, with a gently moving surface.
        if (fill > 0.001f)
        {
            float surface = SurfaceY(r, fill);
            var water = new List<PointF>();
            for (float x = r.Left; x <= r.Right; x += 3)
                water.Add(new PointF(x, surface + S(2) * MathF.Sin(x / S(9) + t * 3.2f)));
            water.Add(new PointF(r.Right, r.Bottom + 2));
            water.Add(new PointF(r.Left, r.Bottom + 2));
            var state = g.Save();
            g.SetClip(path);
            using (var wb = new LinearGradientBrush(new RectangleF(r.Left, surface - 4, r.Width, r.Bottom - surface + 8),
                       Color.FromArgb(235, Aqua), Color.FromArgb(235, 40, 140, 210), LinearGradientMode.Vertical))
                g.FillPolygon(wb, water.ToArray());
            // Little bubbles rising.
            using var bubble = new SolidBrush(Color.FromArgb(120, Foam));
            for (int i = 0; i < 4; i++)
            {
                float phase = (t * 0.6f + i * 0.27f) % 1f;
                float by = r.Bottom - S(4) - phase * (r.Bottom - surface - S(4));
                float bx = r.Left + taper + (r.Width - 2 * taper) * (0.25f + 0.17f * i) + S(2) * MathF.Sin(t * 4 + i);
                float br2 = S(1.5f + i % 2);
                if (by > surface + S(3)) g.FillEllipse(bubble, bx - br2, by - br2, 2 * br2, 2 * br2);
            }
            g.Restore(state);
        }

        using var rim = new Pen(Foam, MathF.Max(1.5f, 2.2f * _k)) { LineJoin = LineJoin.Round };
        g.DrawPath(rim, path);
        using var shine = new Pen(Color.FromArgb(90, Foam), MathF.Max(1f, 1.6f * _k));
        g.DrawLine(shine, r.Left + S(9), r.Top + S(12), r.Left + taper + S(7), r.Bottom - S(14));
    }

    float SurfaceY(RectangleF r, float fill) => r.Bottom - (r.Height - S(6)) * fill - S(3);

    void DrawDroplet(Graphics g, RectangleF glass, float surface, float dt)
    {
        if (dt < 0 || dt > 1.3f) return;
        float cx = glass.Left + glass.Width / 2;
        float fall = Math.Clamp(dt / 0.55f, 0, 1);
        if (fall < 1)
        {
            float y = glass.Top - S(26) + (surface - glass.Top + S(26)) * fall * fall;
            float r = S(6);
            using var path = new GraphicsPath();
            // Teardrop: circle plus a point on top.
            path.AddArc(cx - r, y - r, 2 * r, 2 * r, -30, 240);
            path.AddLine(cx - r * 0.87f, y - r * 0.5f, cx, y - r * 2.3f);
            path.CloseFigure();
            using var b = new SolidBrush(Color.FromArgb(240, Aqua));
            g.FillPath(b, path);
            using var hl = new SolidBrush(Color.FromArgb(200, Foam));
            g.FillEllipse(hl, cx - r * 0.45f, y - r * 0.2f, r * 0.5f, r * 0.5f);
        }
        else
        {
            // Splash: two expanding ripple rings.
            float k2 = (dt - 0.55f) / 0.75f;
            float y = surface;
            for (int i = 0; i < 2; i++)
            {
                float kk = Math.Clamp(k2 - i * 0.18f, 0, 1);
                if (kk <= 0) continue;
                float rw = S(6) + S(22) * kk, rh = rw * 0.3f;
                using var p = new Pen(Color.FromArgb((int)(200 * (1 - kk)), Foam), MathF.Max(1f, 1.6f * _k));
                g.DrawEllipse(p, cx - rw, y - rh, 2 * rw, 2 * rh);
            }
        }
    }

    void DrawButton(Graphics g, RectangleF r, string text, bool filled, bool hover)
    {
        using var path = Rounded(r, r.Height / 2);
        if (filled)
        {
            using var b = new SolidBrush(hover ? Color.FromArgb(130, 220, 250) : Aqua);
            g.FillPath(b, path);
        }
        else
        {
            using var b = new SolidBrush(hover ? Tones.TouchHover : Tones.TouchBack);   // "later": the third colour
            g.FillPath(b, path);
        }
        TextRenderer.DrawText(g, text, _fButton, Rectangle.Round(r), filled ? Deep : Tones.TouchText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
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
            _fTitle.Dispose(); _fBody.Dispose(); _fSmall.Dispose(); _fButton.Dispose();
        }
        base.Dispose(disposing);
    }
}
