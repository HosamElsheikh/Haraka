namespace Haraka;

/// <summary>
/// One part of the app (exercise breaks, water, prayer, azkar, the daily routine). Each brings its own once-a-second
/// logic, its own tray menu entries and its own piece of the status line; the tray app just runs them in order.
/// To add a feature: implement this, create it in TrayApp, done.
/// </summary>
public interface IFeature
{
    /// <summary>Called every second with the shared picture of "now".</summary>
    void Tick(Moment m);

    /// <summary>Adds this feature's tray menu entries (see <see cref="MenuBuilder"/> for the order slots).</summary>
    void AddMenu(MenuBuilder menu);

    /// <summary>This feature's part of the tray status line, or null.</summary>
    string? Status(Moment m);

    /// <summary>Closes this feature's cards and windows (app exit).</summary>
    void Close();
}

/// <summary>What happened in an exercise break (features react to it: history, water after the workout, azkar...).</summary>
public sealed record BreakOutcome(BreakResult Result, BreakKind Kind, int ExerciseSeconds);

/// <summary>What other features may ask of the exercise breaks.</summary>
/// <summary>A window that can step aside for a game and come back exactly where you were.</summary>
public interface IPausable
{
    /// <summary>Hides the window and stops its clocks. False if there was nothing open.</summary>
    bool Suspend();
    /// <summary>Shows it again and carries on where it stopped.</summary>
    void Resume();
}

public interface IBreaks
{
    /// <summary>Time left until the next break is due.</summary>
    TimeSpan Remaining { get; }
    /// <summary>Since the last break window closed.</summary>
    TimeSpan SinceLastBreak { get; }
    /// <summary>Opens the exercise window now (unless one is open).</summary>
    void Start(BreakKind? kind);
    /// <summary>You stood up (a walk, standing on a call): the sit timer starts over.</summary>
    void StoodUp();
    /// <summary>When a "stand up" card last showed in a call, whichever feature showed it (the two share one reminder).</summary>
    DateTime LastCallCard { get; }
    /// <summary>Another feature just showed a "stand up" card in a call: the breaks' own one waits.</summary>
    void CallCardShown();
    /// <summary>No break window for a while (lunch, a walk).</summary>
    void Hold(TimeSpan span);
    void ResetSitTimer();
    /// <summary>"Rest today" is on: nothing should offer a workout or a break today (you can still start one by hand).</summary>
    bool Resting { get; }
    event Action<BreakOutcome>? Ended;
}

/// <summary>
/// Collects tray menu entries from all features, in a fixed order. Shared submenus (e.g. "Prayer times and azkar") can be
/// filled by more than one feature.
/// </summary>
public sealed class MenuBuilder
{
    // Order slots (lower = higher in the menu).
    public const int Status = 0, Actions = 10, Pause = 20, Week = 40, Routine = 41, Water = 42, Prayer = 43,
                     Levels = 44, Gear = 45, Games = 46, Timing = 60, Schedule = 62, App = 64, Exit = 99;

    readonly List<(int Order, int Seq, ToolStripItem Item)> _items = new();
    readonly Dictionary<string, ToolStripMenuItem> _submenus = new();
    int _seq;

    public void Add(int order, ToolStripItem item) => _items.Add((order, _seq++, item));

    public void Separator(int order) => Add(order, new ToolStripSeparator());

    /// <summary>A submenu shared by features (created by the first one to ask, at that order slot).</summary>
    public ToolStripMenuItem Submenu(string key, string title, int order)
    {
        if (_submenus.TryGetValue(key, out var m)) return m;
        m = new SubmenuItem(title);
        _submenus[key] = m;
        Add(order, m);
        return m;
    }

    public IEnumerable<ToolStripItem> Build() => _items.OrderBy(i => i.Order).ThenBy(i => i.Seq).Select(i => i.Item);

    /// <summary>
    /// For a tray icon of its own: the items of submenu `key` straight in the menu (no extra level), then the rest.
    /// `opening` does what opening that submenu used to do (refreshing its status lines and check marks); call it
    /// when the tray menu opens.
    /// </summary>
    public List<ToolStripItem> BuildFlat(string key, out Action opening)
    {
        var sub = (SubmenuItem)_submenus[key];
        opening = sub.RaiseOpening;
        var items = sub.DropDownItems.Cast<ToolStripItem>().ToList();
        foreach (var rest in Build())
            if (!ReferenceEquals(rest, sub)) items.Add(rest);
        return items;
    }

    sealed class SubmenuItem : ToolStripMenuItem
    {
        public SubmenuItem(string title) : base(title) { }
        /// <summary>WinForms raises DropDownOpening from OnDropDownShow.</summary>
        public void RaiseOpening() => OnDropDownShow(EventArgs.Empty);
    }
}
