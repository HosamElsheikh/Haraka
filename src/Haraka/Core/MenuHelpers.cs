namespace Haraka;

/// <summary>Small helpers for building tray menus the same way everywhere.</summary>
public static class MenuHelpers
{
    /// <summary>A submenu of choices with a check mark on the current one.</summary>
    public static ToolStripMenuItem Choice<T>(string title, IEnumerable<T> values, Func<T, string> label, Func<T> get, Action<T> set)
        where T : notnull
    {
        var root = new ToolStripMenuItem(title);
        foreach (var v in values)
        {
            var item = new ToolStripMenuItem(label(v)) { Tag = v };
            item.Click += (_, _) => set(v);
            root.DropDownItems.Add(item);
        }
        root.DropDownOpening += (_, _) =>
        {
            foreach (var i in root.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is T t) i.Checked = EqualityComparer<T>.Default.Equals(t, get());
        };
        return root;
    }

    /// <summary>A checkable on/off item; its check mark is refreshed whenever `refreshOn` opens.</summary>
    public static ToolStripMenuItem Toggle(string text, Func<bool> get, Action<bool> set, ToolStripDropDownItem refreshOn)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => set(!get());
        refreshOn.DropDownOpening += (_, _) => item.Checked = get();
        return item;
    }

    public static ToolStripMenuItem Info(string text = "") => new(text) { Enabled = false };

    /// <summary>"2 h 13 min" / "25 min" until a time.</summary>
    public static string Until(DateTime t)
    {
        var d = t - Haraka.Clock.Now;
        if (d < TimeSpan.Zero) d = TimeSpan.Zero;
        return d.TotalHours >= 1 ? L.F("{0} h {1} min", (int)d.TotalHours, d.Minutes) : L.F("{0} min", Math.Max(1, (int)Math.Ceiling(d.TotalMinutes)));
    }

    /// <summary>"8:30 AM" for 510 minutes after midnight.</summary>
    public static string Clock(int minutes) => DateTime.Today.AddMinutes(minutes).ToString("t");
}
