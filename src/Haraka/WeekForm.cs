using System.Drawing.Drawing2D;

namespace Haraka;

/// <summary>
/// "My week": the last 14 days as four small charts, one measure each (active minutes, breaks, water, Quran pages),
/// a line of totals, and the same numbers as a table. Hover a bar for that day's value.
/// </summary>
public sealed class WeekForm : Form
{
    const int Days = 14;
    static readonly Color Surface = SettingsUi.Back, Bar = SettingsUi.Mint, Grid = Color.FromArgb(52, 58, 76),
                          Ink = SettingsUi.Text, Muted = SettingsUi.Muted;

    sealed record Series(string Title, Func<DayRecord, double> Value, Func<double, string> Format);

    readonly List<DayRecord> _days;
    readonly Series[] _series;
    readonly ToolTip _tip = new() { InitialDelay = 0, ReshowDelay = 0 };
    readonly List<(Rectangle Hit, string Text)> _bars = new();
    readonly Panel _charts;
    string _shownTip = "";

    public WeekForm(Settings s)
    {
        var today = Clock.Now.Date;
        _days = History.Range(today.AddDays(-(Days - 1)), today);
        _series = new Series[]
        {
            new(L.T("Active minutes"), d => Math.Round(d.ExerciseSeconds / 60.0), v => L.F("{0} min", v)),
            new(L.T("Exercise breaks"), d => d.Breaks, v => v.ToString("0")),
            new(L.T("Water"), d => d.WaterMl / 1000.0, v => L.F("{0} L", v.ToString("0.0"))),
            new(L.T("Quran pages"), d => d.QuranPages, v => v.ToString("0")),
        };
        SettingsUi.Style(this, L.T("My week"), new Size(760, 640));

        var tabs = new TabControl { Dock = DockStyle.Fill, RightToLeftLayout = L.Rtl, Padding = new Point(12, 6) };
        var chartsPage = new TabPage(L.T("Charts")) { BackColor = Surface };
        _charts = new DoubleBufferedPanel { Dock = DockStyle.Fill, BackColor = Surface };
        _charts.Paint += (_, e) => Draw(e.Graphics, _charts.ClientSize);
        _charts.Resize += (_, _) => _charts.Invalidate();
        _charts.MouseMove += (_, e) => Hover(e.Location);
        _charts.MouseLeave += (_, _) => { _tip.Hide(_charts); _shownTip = ""; };
        chartsPage.Controls.Add(_charts);
        tabs.TabPages.Add(chartsPage);

        var tablePage = new TabPage(L.T("Table")) { BackColor = Surface };
        tablePage.Controls.Add(Table());
        tabs.TabPages.Add(tablePage);

        var summary = new Label
        {
            Dock = DockStyle.Top, Height = 54, Padding = new Padding(16, 10, 16, 0), ForeColor = Ink, BackColor = Surface,
            Text = Summary(s),
        };
        Controls.Add(tabs);
        Controls.Add(summary);
    }

    string Summary(Settings s)
    {
        var week = _days.Skip(Days - 7).ToList();
        int workouts = week.Count(d => d.Workout), walks = week.Sum(d => d.Walks), duha = week.Count(d => d.Duha), witr = week.Count(d => d.Witr);
        string line1 = L.T("This week") + ": " + History.Describe(History.Week(s));
        string line2 = L.F("Last 7 days: {0} workouts · {1} walks · {2} Quran pages", workouts, walks, week.Sum(d => d.QuranPages));
        if (s.Faith.Enabled) line2 += " · " + L.F("Duha {0}/7 · wind-down {1}/7", duha, witr);
        return line1 + Environment.NewLine + line2;
    }

    Control Table()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Surface,
            BorderStyle = BorderStyle.None, EnableHeadersVisualStyles = false, GridColor = Grid, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            RightToLeft = L.Rtl ? RightToLeft.Yes : RightToLeft.No,
        };
        grid.DefaultCellStyle.BackColor = Surface;
        grid.DefaultCellStyle.ForeColor = Ink;
        grid.DefaultCellStyle.SelectionBackColor = SettingsUi.Field;
        grid.DefaultCellStyle.SelectionForeColor = Ink;
        grid.ColumnHeadersDefaultCellStyle.BackColor = SettingsUi.Field;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Ink;
        grid.Columns.Add("day", L.T("Day"));
        foreach (var x in _series) grid.Columns.Add(x.Title, x.Title);
        grid.Columns.Add("workout", L.T("Workout"));
        grid.Columns.Add("walks", L.T("Walks"));
        foreach (var d in Enumerable.Reverse(_days))
        {
            var row = new List<object> { DayName(d) };
            row.AddRange(_series.Select(x => (object)x.Format(x.Value(d))));
            row.Add(d.Workout ? L.T("Yes") : "");
            row.Add(d.Walks > 0 ? d.Walks.ToString() : "");
            grid.Rows.Add(row.ToArray());
        }
        return grid;
    }

    static string DayName(DayRecord d) =>
        DateTime.TryParse(d.Date, out var t) ? $"{L.Day(t.DayOfWeek)} {t.Day}" : d.Date;

    static string ShortDay(DayRecord d) =>
        DateTime.TryParse(d.Date, out var t) ? t.Day.ToString() : "";

    // ---- the charts: a 2×2 grid of small multiples, each with its own scale, one hue, no legend (the title names it) ----

    void Draw(Graphics g, Size size)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        _bars.Clear();
        const int pad = 16;
        int cw = (size.Width - 3 * pad) / 2, ch = (size.Height - 3 * pad) / 2;
        for (int i = 0; i < _series.Length; i++)
        {
            int col = L.Rtl ? 1 - i % 2 : i % 2, row = i / 2;
            Chart(g, _series[i], new Rectangle(pad + col * (cw + pad), pad + row * (ch + pad), cw, ch));
        }
    }

    void Chart(Graphics g, Series x, Rectangle r)
    {
        using var titleFont = new Font("Segoe UI Semibold", 10f);
        using var small = new Font("Segoe UI", 8f);
        using var muted = new SolidBrush(Muted);
        using var ink = new SolidBrush(Ink);
        var values = _days.Select(x.Value).ToArray();
        double max = Nice(values.DefaultIfEmpty(0).Max());
        double avg = values.Skip(Days - 7).Average();

        // Arabic: titles from the right, the value axis on the right, time running right to left.
        using var align = new StringFormat();   // Near: the right edge once the direction is right to left
        if (L.Rtl) align.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
        g.DrawString(x.Title, titleFont, ink, new RectangleF(r.X, r.Y, r.Width, 20), align);
        string sub = L.F("7-day average: {0}", x.Format(Math.Round(avg, 1)));
        g.DrawString(sub, small, muted, new RectangleF(r.X, r.Y + 20, r.Width, 18), align);

        const int axis = 44;   // room for the value labels
        var plot = L.Rtl ? Rectangle.FromLTRB(r.X + 4, r.Y + 44, r.Right - axis, r.Bottom - 18)
                         : Rectangle.FromLTRB(r.X + axis, r.Y + 44, r.Right - 4, r.Bottom - 18);
        if (plot.Width < 40 || plot.Height < 30) return;

        // Recessive grid: baseline plus the top and middle of the scale.
        using var gridPen = new Pen(Grid, 1);
        foreach (double t in new[] { 0, max / 2, max })
        {
            int y = plot.Bottom - (int)(plot.Height * (t / max));
            g.DrawLine(gridPen, plot.Left, y, plot.Right, y);
            var label = x.Format(t);
            var w = g.MeasureString(label, small).Width;
            g.DrawString(label, small, muted, L.Rtl ? plot.Right + 2 : plot.Left - w - 2, y - 7);
        }

        float slot = plot.Width / (float)Days, bw = Math.Max(4, slot * 0.55f);
        using var fill = new SolidBrush(Bar);
        for (int i = 0; i < Days; i++)
        {
            int at = L.Rtl ? Days - 1 - i : i;   // time runs the reading direction
            float cx = plot.Left + slot * at + slot / 2;
            float h = (float)(plot.Height * (values[i] / max));
            if (values[i] > 0)
            {
                h = Math.Max(h, 3);
                using var path = TopRounded(new RectangleF(cx - bw / 2, plot.Bottom - h, bw, h), Math.Min(4, bw / 2));
                g.FillPath(fill, path);
            }
            if (i % 2 == (Days - 1) % 2)   // every other day, ending on today
            {
                var d = ShortDay(_days[i]);
                var w = g.MeasureString(d, small).Width;
                g.DrawString(d, small, muted, cx - w / 2, plot.Bottom + 2);
            }
            // Hit target: the whole column, taller and wider than the bar.
            _bars.Add((new Rectangle((int)(plot.Left + slot * at), plot.Top, (int)Math.Ceiling(slot), plot.Height + 16),
                $"{DayName(_days[i])}: {x.Format(values[i])}"));
        }
    }

    static GraphicsPath TopRounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        if (r.Height <= radius) { p.AddRectangle(r); return p; }
        float d = radius * 2;
        p.AddLine(r.Left, r.Bottom, r.Left, r.Top + radius);
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddLine(r.Right, r.Top + radius, r.Right, r.Bottom);
        p.CloseFigure();
        return p;
    }

    /// <summary>A round top for the scale (2, 4, 6, 8 or 10 × 10ⁿ, at least 2), so its middle line is round too.</summary>
    internal static double Nice(double max)
    {
        if (max <= 2) return 2;
        double step = Math.Pow(10, Math.Floor(Math.Log10(max)));
        foreach (double m in new[] { 2, 4, 6, 8, 10 })
            if (max <= m * step) return m * step;
        return 10 * step;
    }

    void Hover(Point p)
    {
        var hit = _bars.FirstOrDefault(b => b.Hit.Contains(p));
        if (hit.Text is null) { if (_shownTip != "") { _tip.Hide(_charts); _shownTip = ""; } return; }
        if (hit.Text == _shownTip) return;
        _shownTip = hit.Text;
        _tip.Show(hit.Text, _charts, p.X + 12, p.Y - 24);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }

    sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; }
    }
}
