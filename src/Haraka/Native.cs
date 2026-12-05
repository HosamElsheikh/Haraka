using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Haraka;

/// <summary>Registers the app under HKCU\...\Run so it starts when you sign in (no admin needed).</summary>
public static class AutoStart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // Task Manager's Startup apps on/off switches live here, one value per Run entry (first byte: 2 = on, 3 = off).
    const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const string ValueName = "Haraka";

    /// <summary>Registered, and not switched off in Task Manager → Startup apps.</summary>
    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            if (key?.GetValue(ValueName) is not string) return false;
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            return approved?.GetValue(ValueName) is not byte[] { Length: > 0 } flag || (flag[0] & 1) == 0;
        }
    }

    public static void Set(bool enable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        using var approved = Registry.CurrentUser.CreateSubKey(ApprovedKey);
        if (enable)
        {
            key.SetValue(ValueName, $"\"{Environment.ProcessPath}\"");
            // Turned on from the menu: also on in Task Manager (it may have been switched off there).
            approved.SetValue(ValueName, new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
            approved.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>
    /// The installed copy (the one that updates itself) takes over an existing start-with-Windows entry that points at
    /// another exe, e.g. the copy first run from Downloads: that one never updates and may since have broken. Leaves
    /// the Task Manager on/off switch as it is, and adds no entry if there is none.
    /// </summary>
    public static void PointAt(string exe)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue(ValueName) is not string current) return;
            var wanted = $"\"{exe}\"";
            if (!string.Equals(current, wanted, StringComparison.OrdinalIgnoreCase)) key.SetValue(ValueName, wanted);
        }
        catch { /* registry not writable: leave it */ }
    }

    /// <summary>
    /// The app was called StandUp before. If the old "StandUp" start-with-Windows entry exists, it is removed and the app
    /// registers under its new name (pointing at this exe), so it keeps starting with Windows exactly once.
    /// </summary>
    public static void MigrateFromStandUp()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            bool hadOld = key?.GetValue("StandUp") is string;
            key?.DeleteValue("StandUp", throwOnMissingValue: false);
            // Task Manager keeps listing "StandUp" while its on/off record is left behind: remove that too.
            using (var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true))
                approved?.DeleteValue("StandUp", throwOnMissingValue: false);
            if (hadOld) Set(true);
        }
        catch { /* registry not writable: the menu's "Start with Windows" still works */ }
    }
}

/// <summary>How long since the last keyboard/mouse input, system-wide.</summary>
public static class Idle
{
    [StructLayout(LayoutKind.Sequential)]
    struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")]
    static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    public static TimeSpan Get()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
        uint now = unchecked((uint)Environment.TickCount);
        return TimeSpan.FromMilliseconds(unchecked(now - info.dwTime));
    }
}
