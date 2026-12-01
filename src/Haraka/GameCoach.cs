using System.Diagnostics;

namespace Haraka;

/// <summary>
/// Is a game running? League of Legends runs its matches in their own process ("League of Legends.exe", from the
/// loading screen to the end of the game) while the Riot client stays open between games, so that process is the
/// signal: running = in a game. Checked every few seconds, not every tick.
/// </summary>
public static class Games
{
    /// <summary>Process names (without .exe) that mean "a game is on".</summary>
    public static readonly string[] Processes = { "League of Legends" };

    /// <summary>Replaceable for tests.</summary>
    internal static Func<bool> Probe = () => Processes.Any(name =>
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    });

    static DateTime _checked = DateTime.MinValue;
    static bool _running;

    public static bool Running
    {
        get
        {
            if (DateTime.UtcNow - _checked >= TimeSpan.FromSeconds(3))
            {
                _checked = DateTime.UtcNow;
                try { _running = Probe(); } catch { _running = false; }
            }
            return _running;
        }
    }
}

/// <summary>
/// Turns "is the game process running" samples into games: when one started, and when one really ended. The game
/// process has to stay gone for <see cref="Grace"/> before the game counts as over, so a crash and reconnect is still
/// the same game (and nothing pops up in between).
/// </summary>
public sealed class GameWatch
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(20);

    DateTime? _started, _goneSince;

    /// <summary>A game is on, or it only just disappeared (it may come back after a reconnect).</summary>
    public bool InGame => _started is not null;

    /// <summary>Feed one sample. Returns the game's length when a game has just ended, otherwise null.</summary>
    public TimeSpan? Update(bool running, DateTime now)
    {
        if (running)
        {
            _started ??= now;
            _goneSince = null;
            return null;
        }
        if (_started is not DateTime started) return null;
        _goneSince ??= now;
        if (now - _goneSince.Value < Grace) return null;
        var length = _goneSince.Value - started;
        _started = _goneSince = null;
        return length;
    }
}

/// <summary>
/// After every game of League of Legends: a stretch break (back, neck, wrists, hips and a short set) in the break
/// window, but never during a game. While a game runs nothing pops up at all; the athan plays short and quiet.
/// </summary>
public sealed class GameCoach : IFeature
{
    readonly Settings _s;
    readonly Attention _attention;
    readonly IBreaks _breaks;
    readonly GameWatch _watch = new();
    readonly IPausable[] _pausable;
    readonly List<IPausable> _suspended = new();
    bool _pending, _wasInGame;
    DateTime _notBefore = DateTime.MinValue;

    public event Action? Changed;

    /// <param name="pausable">Windows that step aside during a game and come back after it (the break, the azkar reader).</param>
    public GameCoach(Settings s, Attention attention, IBreaks breaks, params IPausable[] pausable)
    {
        _s = s; _attention = attention; _breaks = breaks; _pausable = pausable;
        _breaks.Ended += o =>
        {
            if (o.Kind != BreakKind.Game || o.Result != BreakResult.Snoozed) return;
            _pending = true;   // snoozed: ask again in a few minutes (still never during a game)
            _notBefore = DateTime.Now.AddMinutes(_s.Breaks.SnoozeMinutes);
        };
    }

    /// <summary>
    /// Called by the tray app before it builds the Moment: is a game on? inCall = in a Teams call: like a game, the break
    /// and the azkar reader step aside for it and come back where you were right after you hang up.
    /// </summary>
    public bool Update(DateTime now, bool running, bool inCall = false)
    {
        var ended = _watch.Update(running, now);
        if (running && _pending) _pending = false;   // straight into the next game: its end will ask again
        if (ended is TimeSpan length && _s.Games.AfterGameBreak && length >= TimeSpan.FromMinutes(_s.Games.MinMinutes))
        {
            _pending = true;
            _notBefore = DateTime.MinValue;
            Changed?.Invoke();
        }

        bool inGame = _watch.InGame;
        if (inGame && !_wasInGame) _attention.ClearForBreak();   // a game just started: open cards step aside too
        if (inGame) _gameDuringAside = true;

        bool aside = inGame || inCall;
        if (aside && !_wasAside)
        {
            // A game or a call just started: the break / azkar reader hide with their progress.
            _suspended.Clear();
            _suspended.AddRange(_pausable.Where(p => p.Suspend()));
        }
        else if (!aside && _wasAside)
        {
            // It's over (the game and the call): everything comes back where you left it. A break you were in the
            // middle of during a game is the after-game break, so no second one after it.
            foreach (var p in _suspended) p.Resume();
            if (_gameDuringAside && _breaks is IPausable b && _suspended.Contains(b)) _pending = false;
            _suspended.Clear();
            _gameDuringAside = false;
        }
        _wasInGame = inGame;
        _wasAside = aside;
        return inGame;
    }

    bool _wasAside, _gameDuringAside;

    /// <summary>Windows hidden for the current game (tests).</summary>
    internal int SuspendedCount => _suspended.Count;

    /// <summary>An after-game break is waiting to be shown (tests).</summary>
    internal bool Pending => _pending;

    public void Tick(Moment m)
    {
        if (!_pending || m.InGame || m.Paused || m.BreakOpen || _attention.ExclusiveOpen || m.Now < _notBefore) return;
        _pending = false;
        _breaks.Start(BreakKind.Game);
    }

    public void AddMenu(MenuBuilder menu)
    {
        var root = menu.Submenu("games", L.T("After games"), MenuBuilder.Games);
        var state = MenuHelpers.Info();
        root.DropDownOpening += (_, _) => state.Text = _watch.InGame
            ? L.T("League of Legends: in a game, everything waits")
            : L.T("League of Legends: not in a game");
        root.DropDownItems.Add(state);
        root.DropDownItems.Add(new ToolStripSeparator());
        root.DropDownItems.Add(MenuHelpers.Toggle(L.T("Stretch break after each game"),
            () => _s.Games.AfterGameBreak, v => { _s.Games.AfterGameBreak = v; _s.Save(); }, root));
        root.DropDownItems.Add(MenuHelpers.Choice(L.T("Only after games of at least"), new[] { 0, 5, 10, 15, 20 },
            v => v == 0 ? L.T("Any length") : L.F("{0} min", v),
            () => _s.Games.MinMinutes, v => { _s.Games.MinMinutes = v; _s.Save(); }));
        root.DropDownItems.Add(new ToolStripMenuItem(L.T("Start an after-game break now"), null, (_, _) => _breaks.Start(BreakKind.Game)));
        root.DropDownItems.Add(new ToolStripSeparator());
        root.DropDownItems.Add(MenuHelpers.Info(L.T("During a game nothing pops up: no cards, no breaks,")));
        root.DropDownItems.Add(MenuHelpers.Info(L.T("and the athan plays short and quiet")));
    }

    public string? Status(Moment m) => m.InGame ? L.T("in a game") : null;

    public void Close() { }
}
