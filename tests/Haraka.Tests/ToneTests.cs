namespace Haraka.Tests;

/// <summary>Button colours and order: the way forward at the end of the row, in both reading directions.</summary>
public sealed class ToneTests
{
    static (Button A, Button B, Button C) Row()
    {
        var a = new Button(); var b = new Button(); var c = new Button();
        Tones.Row(0, 300, 0, 40, 10, a, b, c);
        return (a, b, c);
    }

    [Fact]
    public void In_English_the_main_button_is_on_the_right()
    {
        L.Init("en");
        var (skip, snooze, next) = Row();
        Assert.True(skip.Left < snooze.Left && snooze.Left < next.Left);
        Assert.InRange(next.Right, 297, 300);   // the last one ends at the right edge (give or take rounding)
    }

    [Fact]
    public void In_Arabic_it_is_on_the_left()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            L.Init("ar");
            var (skip, snooze, next) = Row();
            Assert.True(next.Left < snooze.Left && snooze.Left < skip.Left);
            Assert.Equal(0, next.Left);
        }
        finally { L.Init("en"); System.Globalization.CultureInfo.CurrentCulture = culture; }
    }

    [Fact]
    public void Each_tone_has_its_own_colour()
    {
        var mint = Color.FromArgb(79, 209, 165);
        var p = new Button(); var t = new Button(); var d = new Button();
        Tones.Apply(p, Tone.Primary, mint, Color.Black);
        Tones.Apply(t, Tone.Touch, mint, Color.Black);
        Tones.Apply(d, Tone.Danger, mint, Color.Black);
        Assert.Equal(mint, p.BackColor);
        Assert.Equal(3, new[] { p.BackColor, t.BackColor, d.BackColor }.Distinct().Count());
        Assert.True(d.BackColor.R > d.BackColor.B);   // the closing one is reddish
    }

    [Fact]
    public void Each_tray_icon_is_drawn()
    {
        foreach (var kind in Enum.GetValues<AppIcon.Kind>())
        {
            using var bmp = AppIcon.Render(16, kind);
            Assert.NotEqual(0, bmp.GetPixel(8, 8).A);   // something solid in the middle
        }
    }
}
