using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Haraka;

/// <summary>Registers the app under HKCU\...\Run so it starts when you sign in (no admin needed).</summary>
public static class AutoStart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "Haraka";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool enable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enable) key.SetValue(ValueName, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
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
            if (key?.GetValue("StandUp") is not string) return;
            key.DeleteValue("StandUp", throwOnMissingValue: false);
            Set(true);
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
