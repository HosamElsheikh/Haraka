using System.Diagnostics;
using Microsoft.Win32;

namespace Haraka;

/// <summary>
/// Are you in a Microsoft Teams call or meeting right now? Windows records which apps are using the microphone and
/// camera (the same data behind the privacy indicator and Settings → Privacy → Microphone). Teams holds the microphone
/// for as long as you are in a call, even while muted, so "Teams is running and is using the mic or camera" is a good,
/// permission-free sign of a meeting. Works for new Teams (ms-teams.exe, package MSTeams_8wekyb3d8bbwe) and classic
/// Teams. Nothing is sent anywhere and nothing is read except those usage timestamps and the process list.
/// </summary>
public static class Meetings
{
    const string ConsentStore = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    static readonly string[] TeamsProcesses = { "ms-teams", "Teams", "msteams" };

    // Short gaps (mic re-opened after switching headset, camera toggled) must not look like "meeting over".
    static readonly TimeSpan HoldAfterUse = TimeSpan.FromSeconds(45);
    static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(3);

    static DateTime _polledAt = DateTime.MinValue;
    static DateTime _lastLive = DateTime.MinValue;
    static bool _inMeeting;

    /// <summary>When the last meeting ended (so a break doesn't pop up the second you hang up).</summary>
    public static DateTime LastEnded { get; private set; } = DateTime.MinValue;

    /// <summary>Test hook: pretend you are (or aren't) in a meeting. null = detect for real.</summary>
    public static bool? Override;

    static bool _cameraOn;

    /// <summary>When the current meeting started (meaningful only while <see cref="InMeeting"/>).</summary>
    public static DateTime Started { get; private set; } = DateTime.MinValue;

    /// <summary>In a meeting with your camera on (so no "stand up while you listen" suggestions).</summary>
    public static bool CameraOn { get { _ = InMeeting; return _inMeeting && _cameraOn; } }

    public static bool InMeeting
    {
        get
        {
            if (Override is bool o) return o;
            var now = DateTime.Now;
            if (now - _polledAt < PollEvery) return _inMeeting;
            _polledAt = now;

            bool mic = false, cam = false;
            try
            {
                if (TeamsRunning())
                {
                    mic = UsedByTeams("microphone");
                    cam = UsedByTeams("webcam");
                }
            }
            catch { /* registry / process access denied: assume no meeting rather than block your breaks */ }

            bool live = mic || cam;
            if (live) _lastLive = now;
            bool meeting = live || now - _lastLive < HoldAfterUse;
            if (_inMeeting && !meeting) LastEnded = now;
            if (!_inMeeting && meeting) Started = now;
            _inMeeting = meeting;
            _cameraOn = cam;
            return meeting;
        }
    }

    /// <summary>True for a minute after a meeting ends: time to hang up, grab a coffee, then the break can come.</summary>
    public static bool JustEnded => DateTime.Now - LastEnded < TimeSpan.FromSeconds(60);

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

    static bool UsedByTeams(string capability)
    {
        using var root = Registry.CurrentUser.OpenSubKey($@"{ConsentStore}\{capability}");
        if (root is null) return false;
        foreach (var name in root.GetSubKeyNames())
        {
            if (name.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase))
            {
                // Classic desktop apps, keyed by their exe path with '#' for '\'.
                using var np = root.OpenSubKey(name);
                if (np is null) continue;
                foreach (var app in np.GetSubKeyNames().Where(IsTeams))
                {
                    using var k = np.OpenSubKey(app);
                    if (k is not null && InUse(k)) return true;
                }
            }
            else if (IsTeams(name))
            {
                using var k = root.OpenSubKey(name);   // packaged apps: new Teams is MSTeams_8wekyb3d8bbwe
                if (k is not null && InUse(k)) return true;
            }
        }
        return false;
    }

    static bool IsTeams(string key) =>
        key.Contains("MSTeams", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("ms-teams", StringComparison.OrdinalIgnoreCase) ||
        key.EndsWith("#Teams.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Windows writes LastUsedTimeStop = 0 while the device is open, and the end time once it is released.</summary>
    static bool InUse(RegistryKey k)
    {
        long start = k.GetValue("LastUsedTimeStart") is long a ? a : 0;
        long stop = k.GetValue("LastUsedTimeStop") is long b ? b : 0;
        return start > 0 && (stop == 0 || start > stop);
    }
}
