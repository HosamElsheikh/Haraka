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
