using System.Diagnostics;
using Microsoft.Win32;

namespace Haraka;

/// <summary>
/// Are you in a call right now? Windows records which apps are using the microphone and camera (the same data behind
/// the privacy indicator and Settings → Privacy → Microphone). A calling app holds the microphone for as long as you are
/// in a call, even while muted, so "an app is using the mic or camera" is a good, permission-free sign of a call.
/// By default any app counts (Teams, Zoom, Meet in a browser, Slack, Discord...); the settings can narrow it to
/// Microsoft Teams. Nothing is sent anywhere and nothing is read except those usage timestamps and the process list.
/// </summary>
public static class Meetings
{
    const string ConsentStore = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    static readonly string[] TeamsProcesses = { "ms-teams", "Teams", "msteams" };

    // Short gaps (mic re-opened after switching headset, camera toggled) must not look like "call over".
    static readonly TimeSpan HoldAfterUse = TimeSpan.FromSeconds(45);
    static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(3);

    static DateTime _polledAt = DateTime.MinValue;
    static DateTime _lastLive = DateTime.MinValue;
    static bool _inMeeting, _cameraOn;
    static string _app = "";

    /// <summary>When the last call ended (so a break doesn't pop up the second you hang up).</summary>
    public static DateTime LastEnded { get; private set; } = DateTime.MinValue;

    /// <summary>When the current call started (meaningful only while in a call).</summary>
    public static DateTime Started { get; private set; } = DateTime.MinValue;

    /// <summary>
    /// The call state now, checked at most every few seconds. anyApp: any app using the mic or camera counts, not only
    /// Teams.
    /// </summary>
    public static CallInfo Poll(bool anyApp)
    {
        var now = Clock.Now;
        if (now - _polledAt >= PollEvery || now < _polledAt)
        {
            _polledAt = now;
            (string App, bool Cam)? use = null;
            try { use = anyApp ? AnyApp() : TeamsRunning() ? Teams() : null; }
            catch { /* registry / process access denied: assume no call rather than block your breaks */ }

            if (use is not null) { _lastLive = now; _app = use.Value.App; }
            bool meeting = use is not null || now - _lastLive < HoldAfterUse;
            if (_inMeeting && !meeting) LastEnded = now;
            if (!_inMeeting && meeting) Started = now;
            _inMeeting = meeting;
            _cameraOn = use?.Cam ?? false;
        }
        return new CallInfo(_inMeeting, _inMeeting && _cameraOn, Started, now - LastEnded < TimeSpan.FromSeconds(60), _inMeeting ? _app : "");
    }

    /// <summary>Haraka.exe --meeting-check: what the detection sees right now.</summary>
    public static string Check(bool anyApp)
    {
        _polledAt = DateTime.MinValue;
        var c = Poll(anyApp);
        return c.InCall ? $"IN A CALL: {c.App}{(c.CameraOn ? " (camera on)" : "")}" : $"no call detected ({(anyApp ? "any app" : "Teams only")})";
    }

    static (string, bool)? Teams()
    {
        bool mic = InUse("microphone", IsTeams).Any(), cam = InUse("webcam", IsTeams).Any();
        return mic || cam ? ("Microsoft Teams", cam) : null;
    }

    static (string, bool)? AnyApp()
    {
        var mic = InUse("microphone", _ => true).Where(Running).ToList();
        var cam = InUse("webcam", _ => true).Where(Running).ToList();
        var first = mic.Concat(cam).FirstOrDefault();
        return first is null ? null : (Friendly(first), cam.Count > 0);
    }

    static bool TeamsRunning()
    {
        foreach (var name in TeamsProcesses)
        {
            var procs = Process.GetProcessesByName(name);
            bool any = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            if (any) return true;
        }
        return false;
    }

    /// <summary>The app keys (package names, or exe paths with '#' for '\') that hold this device right now.</summary>
    static List<string> InUse(string capability, Func<string, bool> which)
    {
        var found = new List<string>();
        using var root = Registry.CurrentUser.OpenSubKey($@"{ConsentStore}\{capability}");
        if (root is null) return found;
        foreach (var name in root.GetSubKeyNames())
        {
            if (name.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase))
            {
                using var np = root.OpenSubKey(name);
                if (np is null) continue;
                foreach (var app in np.GetSubKeyNames().Where(which))
                {
                    using var k = np.OpenSubKey(app);
                    if (k is not null && Open(k) && !IsSelf(app)) found.Add(app);
                }
            }
            else if (which(name))
            {
                using var k = root.OpenSubKey(name);
                if (k is not null && Open(k)) found.Add(name);
            }
        }
        return found;
    }

    static bool IsSelf(string key) => key.EndsWith("#Haraka.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A desktop app whose process is gone (it crashed while using the mic) leaves its key "in use" forever: only count
    /// it while it runs. Store apps are tracked by Windows itself.
    /// </summary>
    static bool Running(string key)
    {
        if (!key.Contains('#')) return true;
        var exe = Path.GetFileNameWithoutExtension(key.Replace('#', '\\'));
        var procs = Process.GetProcessesByName(exe);
        bool any = procs.Length > 0;
        foreach (var p in procs) p.Dispose();
        return any;
    }

    /// <summary>"C:#Program Files#Zoom#bin#Zoom.exe" → "Zoom"; "MSTeams_8wekyb3d8bbwe" → "Microsoft Teams".</summary>
    internal static string Friendly(string key)
    {
        if (IsTeams(key)) return "Microsoft Teams";
        string name = key.Contains('#') ? Path.GetFileNameWithoutExtension(key.Replace('#', '\\')) : key.Split('_')[0];
        return name.ToLowerInvariant() switch
        {
            "zoom" => "Zoom",
            "chrome" => "Chrome",
            "msedge" => "Edge",
            "firefox" => "Firefox",
            "slack" => "Slack",
            "discord" => "Discord",
            "webex" or "ciscocollabhost" or "webexmta" => "Webex",
            "skype" => "Skype",
            _ => name.Contains('.') ? name[(name.LastIndexOf('.') + 1)..] : name,
        };
    }

    static bool IsTeams(string key) =>
        key.Contains("MSTeams", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("ms-teams", StringComparison.OrdinalIgnoreCase) ||
        key.EndsWith("#Teams.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Windows writes LastUsedTimeStop = 0 while the device is open, and the end time once it is released.</summary>
    static bool Open(RegistryKey k)
    {
        long start = k.GetValue("LastUsedTimeStart") is long a ? a : 0;
        long stop = k.GetValue("LastUsedTimeStop") is long b ? b : 0;
        return start > 0 && (stop == 0 || start > stop);
    }
}

/// <summary>A call, as the probe sees it.</summary>
public sealed record CallInfo(bool InCall, bool CameraOn, DateTime Started, bool JustEnded, string App)
{
    public static readonly CallInfo None = new(false, false, DateTime.MinValue, false, "");
}
