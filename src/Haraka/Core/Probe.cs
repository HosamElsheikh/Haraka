using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Haraka;

/// <summary>
/// What the app learns from Windows: how long since you last typed, whether you're in a call, in a game, or presenting.
/// The tray app reads the real one (<see cref="WindowsProbe"/>); tests and the day simulator use <see cref="FakeProbe"/>.
/// </summary>
public interface ISystemProbe
{
    /// <summary>Since your last keyboard / mouse input.</summary>
    TimeSpan Idle { get; }
    CallInfo Call { get; }
    /// <summary>A game from your list is running, or (if allowed) any game in full screen.</summary>
    bool GameRunning { get; }
    /// <summary>Something full screen, presentation mode, or sharing your screen: nothing may pop up.</summary>
    bool Presenting { get; }
}

public sealed class FakeProbe : ISystemProbe
{
    public TimeSpan Idle { get; set; }
    public CallInfo Call { get; set; } = CallInfo.None;
    public bool GameRunning { get; set; }
    public bool Presenting { get; set; }
}

/// <summary>The real thing: Windows' idle time, microphone / camera use, the process list and the notification state.</summary>
public sealed class WindowsProbe(Settings s) : ISystemProbe
{
    public TimeSpan Idle => Haraka.Idle.Get();
    public CallInfo Call => Meetings.Poll(anyApp: s.Detect.CallApps != "Teams");
    public bool GameRunning => Games.Running(s.Games.Processes, s.Games.FullScreen);
    public bool Presenting => s.Detect.QuietWhenPresenting && Presence.Presenting;
}

/// <summary>
/// Is a game on? Games run their matches in their own process (League of Legends: "League of Legends.exe", from the
/// loading screen to the end of the game, while the launcher stays open between games), so the process is the signal.
/// Any game in exclusive full screen counts too, if allowed. Checked every few seconds, not every tick.
/// </summary>
public static class Games
{
    /// <summary>Replaceable for tests.</summary>
    internal static Func<IReadOnlyList<string>, bool> Probe = names => names.Any(name =>
    {
        var found = Process.GetProcessesByName(name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    });

    static DateTime _checked = DateTime.MinValue;
    static bool _running;

    public static bool Running(IReadOnlyList<string> processes, bool fullScreen)
    {
        if (Clock.UtcNow - _checked >= TimeSpan.FromSeconds(3) || Clock.UtcNow < _checked)
        {
            _checked = Clock.UtcNow;
            try { _running = Probe(processes) || (fullScreen && Presence.State == Presence.FullScreenGame); }
            catch { _running = false; }
        }
        return _running;
    }
}

/// <summary>
/// Presenting or sharing your screen: a card popping up then would show to everyone. Windows says when something runs
/// full screen or in presentation mode (the same signal it uses to hold its own notifications back). Screen sharing has
/// no such signal, so it is recognised by the small windows calling apps show while you share ("meet.google.com is
/// sharing your screen", Teams' and Zoom's sharing bars).
/// </summary>
public static class Presence
{
    [DllImport("shell32.dll")]
    static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);

    // QUERY_USER_NOTIFICATION_STATE
    public const int Busy = 2, FullScreenGame = 3, PresentationMode = 4, ImmersiveApp = 7;

    /// <summary>Titles of the windows calling apps show while you share your screen (case doesn't matter).</summary>
    internal static readonly string[] SharingTitles =
    {
        "is sharing your screen", "is sharing a window", "is sharing this tab", "is sharing a tab",   // Chrome / Edge (Meet, Teams on the web...)
        "sharing control bar", "sharing toolbar",                                                    // Microsoft Teams
        "you are screen sharing", "zoom sharing",                                                    // Zoom
        "you're sharing your screen", "you are sharing your screen",                                 // Slack, Webex and others
    };

    static DateTime _checked = DateTime.MinValue;
    static bool _presenting;

    /// <summary>Windows' notification state (see QUERY_USER_NOTIFICATION_STATE), 0 if unknown.</summary>
    public static int State
    {
        get
        {
            try { return SHQueryUserNotificationState(out int s) == 0 ? s : 0; }
            catch { return 0; }
        }
    }

    public static bool Presenting
    {
        get
        {
            if (Clock.UtcNow - _checked < TimeSpan.FromSeconds(3) && Clock.UtcNow >= _checked) return _presenting;
            _checked = Clock.UtcNow;
            _presenting = State is Busy or PresentationMode or ImmersiveApp || SharingWindow() is not null;
            return _presenting;
        }
    }

    /// <summary>The title of a "you're sharing your screen" window, if one is open.</summary>
    internal static string? SharingWindow()
    {
        string? found = null;
        try
        {
            var sb = new StringBuilder(256);
            EnumWindows((h, _) =>
            {
                if (!IsWindowVisible(h)) return true;
                sb.Clear();
                if (GetWindowText(h, sb, sb.Capacity) == 0) return true;
                string title = sb.ToString();
                if (IsSharing(title)) { found = title; return false; }
                return true;
            }, IntPtr.Zero);
        }
        catch { /* not worth failing over */ }
        return found;
    }

    internal static bool IsSharing(string title) => SharingTitles.Any(t => title.Contains(t, StringComparison.OrdinalIgnoreCase));

    /// <summary>Haraka.exe --share-check: what the detection sees right now, and the visible window titles to compare.</summary>
    public static string Check()
    {
        var lines = new List<string>
        {
            $"Notification state: {State} ({State switch { Busy => "full screen app", FullScreenGame => "full screen game", PresentationMode => "presentation mode", ImmersiveApp => "full screen store app", 5 => "normal", _ => "other" }})",
            $"Sharing window: {SharingWindow() ?? "none"}",
            "", "Visible windows:",
        };
        var sb = new StringBuilder(256);
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h) && GetWindowText(h, sb.Clear(), sb.Capacity) > 0) lines.Add("  " + sb);
            return true;
        }, IntPtr.Zero);
        return string.Join(Environment.NewLine, lines);
    }
}
