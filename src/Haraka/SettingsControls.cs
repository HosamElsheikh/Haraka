using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Haraka;

/// <summary>
/// The settings window's own controls, drawn by hand so they match the app's dark look (the stock check boxes, combo
/// boxes and tabs stay light grey on Windows): a sidebar, rounded cards of rows, switches, drop-downs and text fields.
/// Sizes are in 96-dpi pixels and scaled to the screen with <see cref="Control.LogicalToDeviceUnits(int)"/>.
/// </summary>
internal static class Ui
{
    public static readonly Color Window = Color.FromArgb(24, 27, 38), Sidebar = Color.FromArgb(18, 20, 29),
        Card = Color.FromArgb(32, 36, 50), CardHover = Color.FromArgb(37, 42, 58), Line = Color.FromArgb(45, 50, 68),
        Field = Color.FromArgb(44, 49, 66), FieldHover = Color.FromArgb(52, 58, 78), FieldLine = Color.FromArgb(64, 71, 94),
        Text = Color.FromArgb(240, 242, 247), Soft = Color.FromArgb(200, 206, 222), Muted = Color.FromArgb(150, 160, 184),
        Mint = Color.FromArgb(79, 209, 165), MintDeep = Color.FromArgb(18, 46, 42);

    static string Pick(params string[] families)
    {
        using var installed = new InstalledFontCollection();
        var names = installed.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return families.FirstOrDefault(names.Contains) ?? "Segoe UI";
    }

    // Segoe UI Variable (Windows 11) has no Arabic: Arabic stays in Segoe UI.
    static readonly Lazy<string> TextFamily = new(() => L.Rtl ? "Segoe UI" : Pick("Segoe UI Variable Text", "Segoe UI"));
    static readonly Lazy<string> StrongFamily = new(() => L.Rtl ? "Segoe UI Semibold" : Pick("Segoe UI Variable Text Semibold", "Segoe UI Semibold"));
    static readonly Lazy<string> DisplayFamily = new(() => L.Rtl ? "Segoe UI Semibold" : Pick("Segoe UI Variable Display Semibold", "Segoe UI Semibold"));
    static readonly Lazy<string> IconFamily = new(() => Pick("Segoe Fluent Icons", "Segoe MDL2 Assets"));

    public static Font Body(float size = 9.75f) => new(TextFamily.Value, size);
    public static Font Strong(float size = 9.75f) => new(StrongFamily.Value, size);
    public static Font Display(float size) => new(DisplayFamily.Value, size);
    public static Font Icons(float size) => new(IconFamily.Value, size);

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    public static TextFormatFlags Flags(bool wrap = false) =>
        (wrap ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter)
        | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | (L.Rtl ? TextFormatFlags.RightToLeft | TextFormatFlags.Right : TextFormatFlags.Left);

    /// <summary>A rectangle at logical x within the given width, mirrored in right-to-left languages.</summary>
    public static Rectangle Mirror(Rectangle r, int width) => L.Rtl ? new Rectangle(width - r.Right, r.Y, r.Width, r.Height) : r;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);

    /// <summary>A dark title bar in the sidebar's colour (Windows 11; Windows 10 just gets the dark one).</summary>
    public static void DarkTitleBar(Form f, Color caption)
    {
        try
        {
            int on = 1;
            DwmSetWindowAttribute(f.Handle, 20, ref on, sizeof(int));
            int color = caption.R | caption.G << 8 | caption.B << 16;
            DwmSetWindowAttribute(f.Handle, 35, ref color, sizeof(int));
        }
        catch { /* older Windows: the normal title bar */ }
    }

    public static void RoundCorners(IntPtr handle)
    {
        try { int round = 2; DwmSetWindowAttribute(handle, 33, ref round, sizeof(int)); } catch { }
    }

    [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme.dll", EntryPoint = "#133")] static extern bool AllowDarkModeForWindow(IntPtr hwnd, bool allow);
    static bool _darkApp;

    /// <summary>Lets this app's windows use Windows' dark controls. Call before the first window is created.</summary>
    public static void AllowDarkApp()
    {
        if (_darkApp) return;
        _darkApp = true;
        try { SetPreferredAppMode(1); } catch { }   // 1 = allow dark
    }

    /// <summary>Dark scroll bars (Windows 10 1903 and later; undocumented, so any failure just leaves them light).</summary>
    public static void DarkScrollBars(Control c)
    {
        try
        {
            AllowDarkApp();
            AllowDarkModeForWindow(c.Handle, true);
            SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
        }
        catch { }
    }

    /// <summary>
    /// These windows mirror themselves for Arabic (see <see cref="Mirror"/>): Windows' own mirroring would also flip the
    /// double-buffered drawing, text included.
    /// </summary>
    public static void HandMirrored(Form f) => f.RightToLeftLayout = false;

    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }
}

/// <summary>A control painted entirely by hand, without flicker.</summary>
internal abstract class Painted : Control
{
    protected Painted()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
    }

    protected int Px(int logical) => LogicalToDeviceUnits(logical);
    protected bool Hover { get; private set; }

    protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { Hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected void FocusRing(Graphics g, RectangleF r, float radius)
    {
        if (!Focused || !ShowFocusCues) return;
        using var pen = new Pen(Ui.Mint, Px(2));
        using var path = Ui.Round(RectangleF.Inflate(r, -1, -1), radius);
        g.DrawPath(pen, path);
    }
}

/// <summary>An on/off switch that slides.</summary>
internal sealed class Toggle : Painted
{
    bool _on;
    float _pos;
    readonly System.Windows.Forms.Timer _anim = new() { Interval = 12 };

    public event EventHandler? CheckedChanged;

    public Toggle()
    {
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        Size = new Size(Px(44), Px(24));
        _anim.Tick += (_, _) =>
        {
            float target = _on ? 1 : 0;
            _pos += Math.Sign(target - _pos) * 0.2f;
            if (Math.Abs(target - _pos) < 0.2f) { _pos = target; _anim.Stop(); }
            Invalidate();
        };
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            if (IsHandleCreated && Visible) _anim.Start(); else _pos = value ? 1 : 0;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Sets the state without the slide or the event (the starting value).</summary>
    public void Set(bool on) { _on = on; _pos = on ? 1 : 0; Invalidate(); }

    protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) { Checked = !Checked; e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ui.Smooth(g);
        var track = new RectangleF(1, 1, Width - 2, Height - 2);
        float r = track.Height / 2;
        var fill = Ui.Mix(Hover ? Ui.FieldHover : Ui.Field, Ui.Mint, _pos);
        using (var path = Ui.Round(track, r))
        {
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            if (_pos < 1)
                using (var pen = new Pen(Color.FromArgb((int)(255 * (1 - _pos)), Ui.FieldLine), Px(1))) g.DrawPath(pen, path);
        }
        float knob = track.Height - Px(8) + Px(2) * _pos;
        float travel = track.Width - track.Height;
        float t = L.Rtl ? 1 - _pos : _pos;
        float cx = track.X + r + travel * t, cy = track.Y + r;
        using (var b = new SolidBrush(Ui.Mix(Ui.Soft, Ui.Window, _pos)))
            g.FillEllipse(b, cx - knob / 2, cy - knob / 2, knob, knob);
        FocusRing(g, new RectangleF(0, 0, Width, Height), Height / 2f);
    }

    protected override void Dispose(bool disposing) { if (disposing) _anim.Dispose(); base.Dispose(disposing); }
}

/// <summary>A drop-down: shows the chosen value; a click opens a dark menu of the choices.</summary>
internal sealed class Picker : Painted
{
    readonly List<string> _items = new();
    int _index = -1;
    bool _open;

    public event EventHandler? SelectedIndexChanged;

    public Picker()
    {
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        Font = Ui.Body();
        Size = new Size(Px(240), Px(34));
    }

    public IList<string> Items => _items;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _index;
        set
        {
            value = Math.Clamp(value, -1, _items.Count - 1);
            if (value == _index) return;
            _index = value;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Set(int index) { _index = index; Invalidate(); }

    protected override bool IsInputKey(Keys key) => key is Keys.Up or Keys.Down || base.IsInputKey(key);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Up) SelectedIndex = Math.Max(0, _index - 1);
        else if (e.KeyCode == Keys.Down) SelectedIndex = Math.Min(_items.Count - 1, _index + 1);
        else if (e.KeyCode is Keys.Space or Keys.Enter or Keys.F4) Open();
        base.OnKeyDown(e);
    }

    protected override void OnClick(EventArgs e) { Focus(); Open(); base.OnClick(e); }

    ContextMenuStrip? _menu;   // one per picker, refilled on each open

    internal void Open()
    {
        if (_menu is null)
        {
            _menu = new ContextMenuStrip
            {
                Renderer = new DarkMenuRenderer(), Font = Font, ShowImageMargin = false, ShowCheckMargin = true,
                RightToLeft = L.Rtl ? RightToLeft.Yes : RightToLeft.No, Padding = new Padding(0, Px(4), 0, Px(4)),
            };
            _menu.HandleCreated += (_, _) => Ui.RoundCorners(_menu.Handle);
            _menu.Closed += (_, _) => { _open = false; Invalidate(); };
        }
        _menu.MinimumSize = new Size(Width, 0);
        foreach (var old in _menu.Items.Cast<ToolStripItem>().ToList()) old.Dispose();
        for (int i = 0; i < _items.Count; i++)
        {
            int at = i;
            var item = new ToolStripMenuItem(_items[i]) { Checked = i == _index, Padding = new Padding(0, Px(5), 0, Px(5)) };
            item.Click += (_, _) => SelectedIndex = at;
            _menu.Items.Add(item);
        }
        _open = true;
        Invalidate();
        _menu.Show(this, new Point(L.Rtl ? Width : 0, Height + Px(4)), L.Rtl ? ToolStripDropDownDirection.BelowLeft : ToolStripDropDownDirection.BelowRight);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _menu is not null) { _menu.Close(); _menu.Dispose(); _menu = null; }
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ui.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using (var path = Ui.Round(r, Px(6)))
        {
            using (var b = new SolidBrush(Hover || _open ? Ui.FieldHover : Ui.Field)) g.FillPath(b, path);
            using var pen = new Pen(_open ? Ui.Mint : Ui.FieldLine, Px(1));
            g.DrawPath(pen, path);
        }
        int pad = Px(12), chevron = Px(16);
        var text = Ui.Mirror(new Rectangle(pad, 0, Width - pad * 2 - chevron - Px(4), Height), Width);
        if (_index >= 0) TextRenderer.DrawText(g, _items[_index], Font, text, Ui.Text, Ui.Flags());
        using var icons = Ui.Icons(7.5f);
        var arrow = Ui.Mirror(new Rectangle(Width - pad - chevron, 0, chevron, Height), Width);
        TextRenderer.DrawText(g, "", icons, arrow, Ui.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (!_open) FocusRing(g, r, Px(6));
    }
}

/// <summary>Dark menus for the drop-downs, with a mint tick on the current choice.</summary>
internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    public DarkMenuRenderer() : base(new Colors()) { RoundedEdges = false; }

    sealed class Colors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Ui.Card;
        public override Color MenuBorder => Ui.FieldLine;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Ui.FieldHover;
        public override Color MenuItemSelectedGradientBegin => Ui.FieldHover;
        public override Color MenuItemSelectedGradientEnd => Ui.FieldHover;
        public override Color ImageMarginGradientBegin => Ui.Card;
        public override Color ImageMarginGradientMiddle => Ui.Card;
        public override Color ImageMarginGradientEnd => Ui.Card;
        public override Color CheckBackground => Color.Transparent;
        public override Color CheckSelectedBackground => Color.Transparent;
        public override Color CheckPressedBackground => Color.Transparent;
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item is ToolStripMenuItem { Checked: true } ? Ui.Mint : Ui.Text;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        using var icons = Ui.Icons(8f);
        TextRenderer.DrawText(e.Graphics, "", icons, e.ImageRectangle, Ui.Mint,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        var g = e.Graphics;
        Ui.Smooth(g);
        var r = new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2);
        using var path = Ui.Round(r, 4);
        using var b = new SolidBrush(Ui.FieldHover);
        g.FillPath(b, path);
    }
}

/// <summary>A text box in a rounded field; its border turns mint while you type.</summary>
internal sealed class TextField : Painted
{
    public readonly TextBox Box;

    public TextField()
    {
        BackColor = Ui.Card;
        Box = new TextBox
        {
            BorderStyle = BorderStyle.None, BackColor = Ui.Field, ForeColor = Ui.Text, Font = Ui.Body(),
            RightToLeft = L.Rtl ? RightToLeft.Yes : RightToLeft.No,
        };
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
        Controls.Add(Box);
        Cursor = Cursors.IBeam;
        Size = new Size(Px(240), Px(34));
    }

    protected override void OnClick(EventArgs e) { Box.Focus(); base.OnClick(e); }

    protected override void OnLayout(LayoutEventArgs e)
    {
        int pad = Px(10);
        Box.SetBounds(pad, (Height - Box.PreferredHeight) / 2, Width - pad * 2, Box.PreferredHeight);
        base.OnLayout(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ui.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using var path = Ui.Round(r, Px(6));
        using (var b = new SolidBrush(Ui.Field)) g.FillPath(b, path);
        using var pen = new Pen(Box.Focused ? Ui.Mint : Ui.FieldLine, Px(1));
        g.DrawPath(pen, path);
        if (Box.Focused)
        {
            // Windows 11 style: a thicker accent line along the bottom while focused.
            using var line = new Pen(Ui.Mint, Px(2));
            g.DrawLine(line, Px(6), Height - Px(1), Width - Px(6), Height - Px(1));
        }
    }
}

/// <summary>A rounded button in one of the app's tones.</summary>
internal sealed class PillButton : Painted
{
    readonly Tone _tone;

    public PillButton(string text, Tone tone)
    {
        _tone = tone;
        Text = text;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        Font = Ui.Strong();
        int width = TextRenderer.MeasureText(text, Font).Width + Px(36);
        Size = new Size(Math.Max(Px(96), width), Px(34));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ui.Smooth(g);
        var (back, text, hover) = _tone switch
        {
            Tone.Primary => (Ui.Mint, Ui.Window, ControlPaint.Light(Ui.Mint, 0.25f)),
            Tone.Touch => (Tones.TouchBack, Tones.TouchText, Tones.TouchHover),
            _ => (Tones.DangerBack, Tones.DangerText, Tones.DangerHover),
        };
        if (!Enabled) { back = Ui.Field; text = Ui.Muted; }
        var r = new RectangleF(0, 0, Width, Height);
        using (var path = Ui.Round(r, Px(8)))
        using (var b = new SolidBrush(Enabled && Hover ? hover : back)) g.FillPath(b, path);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        FocusRing(g, r, Px(8));
    }
}

/// <summary>Wrapped text: a page title, a section label or a note.</summary>
internal sealed class TextBlock : Painted
{
    public TextBlock(string text, Font font, Color color)
    {
        Text = text;
        Font = font;
        ForeColor = color;
        BackColor = Ui.Window;
    }

    public int Measure(int width) =>
        TextRenderer.MeasureText(Text, Font, new Size(Math.Max(1, width), int.MaxValue), Ui.Flags(wrap: true)).Height;

    protected override void OnPaint(PaintEventArgs e) =>
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, Ui.Flags(wrap: true));
}

/// <summary>One setting: a title, an optional line of explanation under it, and its control on the far side.</summary>
internal sealed class SettingRow : Painted
{
    public readonly Control? Editor;
    string? _detail;
    readonly Font _detailFont = Ui.Body(8.75f);

    public SettingRow(string title, Control? editor)
    {
        Text = title;
        Editor = editor;
        Font = Ui.Body();
        BackColor = Ui.Card;
        if (editor is not null) Controls.Add(editor);
        if (editor is Toggle t) { Cursor = Cursors.Hand; Click += (_, _) => t.Checked = !t.Checked; }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? Detail { get => _detail; set { _detail = value; Invalidate(); } }

    /// <summary>A hairline above this row (every row but a card's first).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Divider { get; set; }

    int Pad => Px(16);
    int TextWidth(int width) => Math.Max(Px(80), width - Pad * 2 - (Editor is null ? 0 : Editor.Width + Px(20)));

    public int Measure(int width)
    {
        int w = TextWidth(width);
        int h = TextRenderer.MeasureText(Text, Font, new Size(w, int.MaxValue), Ui.Flags(wrap: true)).Height;
        if (_detail is not null) h += Px(2) + TextRenderer.MeasureText(_detail, _detailFont, new Size(w, int.MaxValue), Ui.Flags(wrap: true)).Height;
        return Math.Max(Px(58), h + Px(26));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        if (Editor is not null)
        {
            var r = new Rectangle(Width - Pad - Editor.Width, (Height - Editor.Height) / 2, Editor.Width, Editor.Height);
            Editor.Bounds = Ui.Mirror(r, Width);
        }
        base.OnLayout(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (Hover && Editor is Toggle)
        {
            Ui.Smooth(g);
            using var path = Ui.Round(new RectangleF(0, 0, Width, Height), Px(6));
            using var b = new SolidBrush(Ui.CardHover);
            g.FillPath(b, path);
        }
        if (Divider)
            using (var line = new Pen(Ui.Line, 1)) g.DrawLine(line, Pad, 0, Width - Pad, 0);
        int w = TextWidth(Width);
        int titleH = TextRenderer.MeasureText(Text, Font, new Size(w, int.MaxValue), Ui.Flags(wrap: true)).Height;
        int detailH = _detail is null ? 0 : Px(2) + TextRenderer.MeasureText(_detail, _detailFont, new Size(w, int.MaxValue), Ui.Flags(wrap: true)).Height;
        int y = (Height - titleH - detailH) / 2;
        TextRenderer.DrawText(g, Text, Font, Ui.Mirror(new Rectangle(Pad, y, w, titleH), Width), Ui.Text, Ui.Flags(wrap: true));
        if (_detail is not null)
            TextRenderer.DrawText(g, _detail, _detailFont, Ui.Mirror(new Rectangle(Pad, y + titleH + Px(2), w, detailH), Width), Ui.Muted, Ui.Flags(wrap: true));
    }

    protected override void Dispose(bool disposing) { if (disposing) _detailFont.Dispose(); base.Dispose(disposing); }
}

/// <summary>A rounded card holding rows, with hairlines between them (drawn by the rows).</summary>
internal sealed class Card : Painted
{
    public Card() { BackColor = Ui.Window; }

    int Inset => Px(4);

    public IEnumerable<SettingRow> Rows => Controls.OfType<SettingRow>();

    public int Measure(int width) => Rows.Sum(r => r.Measure(width - Inset * 2)) + Inset * 2;

    protected override void OnLayout(LayoutEventArgs e)
    {
        int y = Inset;
        bool first = true;
        foreach (var row in Rows)
        {
            row.Divider = !first;
            first = false;
            int h = row.Measure(Width - Inset * 2);
            row.SetBounds(Inset, y, Width - Inset * 2, h);
            y += h;
        }
        base.OnLayout(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ui.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using (var path = Ui.Round(r, Px(10)))
        {
            using (var b = new SolidBrush(Ui.Card)) g.FillPath(b, path);
            using var pen = new Pen(Ui.Line, 1);
            g.DrawPath(pen, path);
        }
    }
}

/// <summary>
/// A page of settings: a big title, a line saying what it's for, then sections (a small label over a card of rows).
/// Rows go into the current card; <see cref="Heading"/> starts a new one. Scrolls when it doesn't fit.
/// </summary>
internal sealed class SettingsPage : Panel
{
    const int MaxContent = 680;
    Card? _card;
    SettingRow? _last;
    bool _laying;

    public SettingsPage(string title, string? subtitle = null, string? eyebrow = null)
    {
        Dock = DockStyle.Fill;
        AutoScroll = true;
        BackColor = Ui.Window;
        DoubleBuffered = true;
        if (eyebrow is not null) Controls.Add(new TextBlock(eyebrow, Ui.Strong(8.75f), Ui.Mint) { Tag = Gap.Eyebrow });
        Controls.Add(new TextBlock(title, Ui.Display(19f), Ui.Text) { Tag = Gap.Title });
        if (subtitle is not null) Controls.Add(new TextBlock(subtitle, Ui.Body(), Ui.Muted) { Tag = Gap.Subtitle });
    }

    enum Gap { Eyebrow, Title, Subtitle, Section, Note }

    int Px(int v) => LogicalToDeviceUnits(v);

    /// <summary>Starts a new section with a small label.</summary>
    public void Heading(string text)
    {
        _card = null;
        _last = null;
        Controls.Add(new TextBlock(text, Ui.Strong(9.5f), Ui.Soft) { Tag = Gap.Section });
    }

    /// <summary>Explains the row just added (under its title), or the page when no row came yet.</summary>
    public void Note(string text)
    {
        if (_last is { Detail: null }) { _last.Detail = text; return; }
        Controls.Add(new TextBlock(text, Ui.Body(), Ui.Muted) { Tag = Gap.Note });
        _card = null;
    }

    public SettingRow Row(string title, Control? editor, string? detail = null)
    {
        if (_card is null) { _card = new Card(); Controls.Add(_card); }
        var row = new SettingRow(title, editor) { Detail = detail };
        _card.Controls.Add(row);
        _last = row;
        PerformLayout();
        return row;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.DarkScrollBars(this); }

    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_laying) return;
        _laying = true;
        try
        {
            int side = Px(36), top = Px(30);
            int width = Math.Min(Px(MaxContent), ClientSize.Width - side * 2);
            int y = top;
            Control? previous = null;
            foreach (Control c in Controls)
            {
                y += previous is null ? 0 : SpaceBefore(c, previous);
                int h = c switch { TextBlock t => t.Measure(width), Card card => card.Measure(width), _ => c.Height };
                var r = new Rectangle(side, y + AutoScrollPosition.Y, width, h);
                c.Bounds = L.Rtl ? new Rectangle(ClientSize.Width - side - width, r.Y, width, h) : r;
                if (c is Card) c.PerformLayout();
                y += h;
                previous = c;
            }
            AutoScrollMinSize = new Size(0, y + Px(32));
        }
        finally { _laying = false; }
        base.OnLayout(e);
    }

    int SpaceBefore(Control c, Control previous) => (c.Tag, previous.Tag) switch
    {
        (Gap.Title, Gap.Eyebrow) => Px(2),
        (Gap.Subtitle, _) => Px(4),
        (Gap.Section, _) => Px(26),
        (_, Gap.Section) => Px(8),
        (Gap.Note, _) => Px(10),
        (_, Gap.Note) => Px(12),
        (_, Gap.Subtitle or Gap.Title) => Px(22),
        _ => Px(12),
    };
}

/// <summary>The settings window's sidebar: the app's name, one entry per page, the version at the bottom.</summary>
internal sealed class NavList : Painted
{
    public sealed record Item(string Text, Action<Graphics, RectangleF, Color> Icon);

    readonly List<Item> _items = new();
    readonly Bitmap _logo;
    readonly Font _font = Ui.Body(), _strong = Ui.Strong(), _title = Ui.Display(13f), _small = Ui.Body(8.25f);
    int _index, _hover = -1;

    public event EventHandler? SelectedIndexChanged;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Footer { get; set; } = "";

    /// <summary>The line under the app's name (null = "Settings").</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? Subtitle { get; set; }

    public NavList()
    {
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Ui.Sidebar;
        _logo = AppIcon.Render(Px(64));
    }

    public void Add(Item item) { _items.Add(item); Invalidate(); }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _index;
        set
        {
            value = Math.Clamp(value, 0, Math.Max(0, _items.Count - 1));
            if (value == _index) return;
            _index = value;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    int Top0 => Px(96);
    int ItemH => Px(40);

    Rectangle ItemRect(int i) => new(Px(10), Top0 + i * (ItemH + Px(2)), Width - Px(20), ItemH);

    int HitTest(Point p)
    {
        for (int i = 0; i < _items.Count; i++) if (ItemRect(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = HitTest(e.Location);
        if (h != _hover) { _hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = -1; base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { int h = HitTest(e.Location); if (h >= 0) { Focus(); SelectedIndex = h; } base.OnMouseDown(e); }
    protected override bool IsInputKey(Keys key) => key is Keys.Up or Keys.Down || base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Up) SelectedIndex = _index - 1;
        if (e.KeyCode == Keys.Down) SelectedIndex = _index + 1;
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ui.Smooth(g);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        // The app: logo, name, "Settings".
        int logo = Px(34);
        var logoRect = Ui.Mirror(new Rectangle(Px(20), Px(28), logo, logo), Width);
        g.DrawImage(_logo, logoRect);
        var nameRect = Ui.Mirror(new Rectangle(Px(20) + logo + Px(12), Px(26), Width - logo - Px(44), Px(22)), Width);
        TextRenderer.DrawText(g, "Haraka", _title, nameRect, Ui.Text, Ui.Flags());
        var subRect = new Rectangle(nameRect.X, Px(47), nameRect.Width, Px(18));
        TextRenderer.DrawText(g, Subtitle ?? L.T("Settings"), _small, subRect, Ui.Muted, Ui.Flags());

        for (int i = 0; i < _items.Count; i++)
        {
            var r = ItemRect(i);
            bool selected = i == _index;
            if (selected || i == _hover)
            {
                using var path = Ui.Round(r, Px(8));
                using var b = new SolidBrush(selected ? Color.FromArgb(34, 39, 55) : Color.FromArgb(27, 30, 42));
                g.FillPath(b, path);
            }
            if (selected)
            {
                var bar = Ui.Mirror(new Rectangle(r.X, r.Y + Px(11), Px(3), r.Height - Px(22)), Width);
                using var path = Ui.Round(bar, Px(2));
                using var b = new SolidBrush(Ui.Mint);
                g.FillPath(b, path);
            }
            var icon = Ui.Mirror(new Rectangle(r.X + Px(14), r.Y + (r.Height - Px(18)) / 2, Px(18), Px(18)), Width);
            _items[i].Icon(g, icon, selected ? Ui.Mint : Ui.Muted);
            var text = Ui.Mirror(new Rectangle(r.X + Px(44), r.Y, r.Width - Px(52), r.Height), Width);
            TextRenderer.DrawText(g, _items[i].Text, selected ? _strong : _font, text, selected ? Ui.Text : Ui.Soft, Ui.Flags());
            if (selected && Focused && ShowFocusCues)
            {
                using var pen = new Pen(Ui.Mint, 1);
                using var path = Ui.Round(r, Px(8));
                g.DrawPath(pen, path);
            }
        }

        if (Footer.Length > 0)
            TextRenderer.DrawText(g, Footer, _small, Ui.Mirror(new Rectangle(Px(22), Height - Px(40), Width - Px(44), Px(20)), Width), Ui.Muted, Ui.Flags());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _logo.Dispose(); _font.Dispose(); _strong.Dispose(); _title.Dispose(); _small.Dispose(); }
        base.Dispose(disposing);
    }

    // ---- the page icons ----

    public static Action<Graphics, RectangleF, Color> Glyph(string glyph) => (g, r, c) =>
    {
        using var font = Ui.Icons(11.5f);
        TextRenderer.DrawText(g, glyph, font, Rectangle.Round(r), c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    };

    public static void Drop(Graphics g, RectangleF r, Color c)
    {
        float w = r.Width * 0.62f, h = r.Height * 0.9f, cx = r.X + r.Width / 2, x = cx - w / 2, y = r.Y + (r.Height - h) / 2;
        using var p = new GraphicsPath();
        p.AddBezier(cx, y, cx + w * 0.12f, y + h * 0.22f, x + w, y + h * 0.42f, x + w, y + h - w / 2);
        p.AddArc(x, y + h - w, w, w, 0, 180);
        p.AddBezier(x, y + h - w / 2, x, y + h * 0.42f, cx - w * 0.12f, y + h * 0.22f, cx, y);
        using var pen = new Pen(c, r.Width / 12f) { LineJoin = LineJoin.Round };
        g.DrawPath(pen, p);
    }

    public static void Crescent(Graphics g, RectangleF r, Color c)
    {
        var outer = RectangleF.Inflate(r, -r.Width * 0.08f, -r.Height * 0.08f);
        using var moon = new GraphicsPath();
        moon.AddEllipse(outer);
        using var bite = new GraphicsPath();
        bite.AddEllipse(outer.X + outer.Width * (L.Rtl ? -0.32f : 0.32f), outer.Y - outer.Height * 0.12f, outer.Width, outer.Height);
        using var region = new Region(moon);
        region.Exclude(bite);
        using var b = new SolidBrush(c);
        g.FillRegion(b, region);
    }
}
