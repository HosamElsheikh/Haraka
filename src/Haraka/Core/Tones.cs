namespace Haraka;

/// <summary>What a button does, which decides its colour (the same in every window).</summary>
public enum Tone
{
    /// <summary>The way forward (Next, Done, Back to work): the window's accent colour, at the end of the row.</summary>
    Primary,
    /// <summary>"Not now" choices (Snooze, Back): a soft periwinkle, the app's third colour.</summary>
    Touch,
    /// <summary>Leaves without finishing (Skip break, Close): a muted red, so it reads as "not recommended".</summary>
    Danger,
}

public static class Tones
{
    public static readonly Color TouchBack = Color.FromArgb(46, 52, 104), TouchText = Color.FromArgb(184, 194, 255), TouchHover = Color.FromArgb(60, 68, 132);
    public static readonly Color DangerBack = Color.FromArgb(88, 36, 46), DangerText = Color.FromArgb(255, 184, 190), DangerHover = Color.FromArgb(116, 46, 58);

    /// <summary>Colours a flat button. accent / onAccent: the window's own accent and the text colour on it.</summary>
    public static void Apply(Button b, Tone tone, Color accent, Color onAccent)
    {
        var (back, text, hover) = tone switch
        {
            Tone.Primary => (accent, onAccent, ControlPaint.Light(accent, 0.25f)),
            Tone.Touch => (TouchBack, TouchText, TouchHover),
            _ => (DangerBack, DangerText, DangerHover),
        };
        b.BackColor = back;
        b.ForeColor = text;
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = hover;
        b.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(back, 0.05f);
    }

    /// <summary>The drawn mark next to a button's label.</summary>
    public enum Mark { None, Back, Next, Check }

    /// <summary>
    /// Gives a flat button a label with a drawn mark: a rounded chevron before "Back", after "Next", or a tick after "Done".
    /// The chevrons follow the reading direction (they point the other way in Arabic). Call again to change the label.
    /// </summary>
    public static void Label(Button b, string label, Mark mark)
    {
        b.AccessibleName = label;
        b.Text = "";
        if (b.Tag is not Mark) b.Paint += PaintLabel;
        b.Tag = mark;
        b.Invalidate();
    }

    static void PaintLabel(object? sender, PaintEventArgs e)
    {
        if (sender is not Button b || b.Tag is not Mark mark) return;
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        string label = b.AccessibleName ?? "";
        var color = b.Enabled ? b.ForeColor : Color.FromArgb(110, b.ForeColor);
        float k = b.DeviceDpi / 96f, size = 8.5f * k, gap = mark == Mark.None ? 0 : 10f * k;
        int tw = TextRenderer.MeasureText(g, label, b.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        float total = tw + gap + (mark == Mark.None ? 0 : size);
        float x0 = (b.Width - total) / 2, cy = b.Height / 2f;

        // Reading order: the mark goes before the label for Back, after it otherwise (mirrored in Arabic).
        bool markFirst = (mark == Mark.Back) != L.Rtl;
        float textX = markFirst ? x0 + size + gap : x0;
        float markX = markFirst ? x0 : x0 + tw + gap;
        TextRenderer.DrawText(g, label, b.Font, new Rectangle((int)textX, 0, tw + 2, b.Height), color,
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (mark == Mark.None) return;

        using var pen = new Pen(color, MathF.Max(2f, 2.5f * k))
        {
            StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round,
            LineJoin = System.Drawing.Drawing2D.LineJoin.Round,
        };
        float h = size * 0.95f;
        if (mark == Mark.Check)
        {
            g.DrawLines(pen, new[] { new PointF(markX, cy), new PointF(markX + size * 0.38f, cy + h * 0.45f), new PointF(markX + size * 1.05f, cy - h * 0.55f) });
            return;
        }
        bool pointsRight = (mark == Mark.Next) != L.Rtl;
        float tip = pointsRight ? markX + size * 0.8f : markX + size * 0.2f, tail = pointsRight ? markX + size * 0.2f : markX + size * 0.8f;
        g.DrawLines(pen, new[] { new PointF(tail, cy - h * 0.6f), new PointF(tip, cy), new PointF(tail, cy + h * 0.6f) });
    }

    /// <summary>
    /// The small dialogs (your city, the calendar link) in the app's dark look: Cancel in red, then Save in mint at the
    /// end of the row (bottom right in English, bottom left in Arabic).
    /// </summary>
    public static void Dialog(Form f, Button ok, Button cancel, int y)
    {
        Color bg = Color.FromArgb(24, 27, 38), field = Color.FromArgb(44, 49, 66), text = Color.FromArgb(240, 242, 247), mint = Color.FromArgb(79, 209, 165);
        f.BackColor = bg;
        f.ForeColor = text;
        foreach (Control c in f.Controls)
            if (c is TextBox t) { t.BackColor = field; t.ForeColor = text; t.BorderStyle = BorderStyle.FixedSingle; }
        foreach (var b in new[] { ok, cancel })
        {
            b.FlatStyle = FlatStyle.Flat;
            b.Font = new Font("Segoe UI Semibold", 9f);
            b.Cursor = Cursors.Hand;
        }
        Apply(ok, Tone.Primary, mint, bg);
        Apply(cancel, Tone.Danger, mint, bg);
        const int bw = 84, gap = 6;
        int left = L.Rtl ? 12 : f.ClientSize.Width - 12 - (2 * bw + gap);
        Row(left, left + 2 * bw + gap, y, 28, gap, cancel, ok);
    }

    /// <summary>
    /// Lays buttons out in one row, in reading order: the first at the start (left in English, right in Arabic) and the
    /// last, the primary one, at the end.
    /// </summary>
    public static void Row(int left, int right, int y, int height, int gap, params Button[] inOrder)
    {
        int n = inOrder.Length, w = (right - left - (n - 1) * gap) / n;
        for (int i = 0; i < n; i++)
        {
            int slot = L.Rtl ? n - 1 - i : i;
            inOrder[i].SetBounds(left + slot * (w + gap), y, w, height);
        }
    }
}
