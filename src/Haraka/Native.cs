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

/// <summary>
/// A Start menu shortcut (%APPDATA%\Microsoft\Windows\Start Menu\Programs\Haraka.lnk), so Haraka shows up in Windows
/// Search and the Start menu's All apps list. No admin needed.
/// </summary>
public static class StartMenu
{
    public static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Haraka.lnk");

    /// <summary>
    /// The installed copy (<paramref name="installed"/> true) always points the shortcut at itself; any other copy adds
    /// one only if there is none yet, so a build run from Downloads doesn't take it over from the installed copy.
    /// </summary>
    public static void Ensure(string exe, bool installed, string? path = null)
    {
        try
        {
            path ??= ShortcutPath;
            if (File.Exists(path) && (!installed || string.Equals(Target(path), exe, StringComparison.OrdinalIgnoreCase))) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(exe);
                link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
                link.SetIconLocation(exe, 0);
                link.SetDescription("Movement breaks, water, prayer times and azkar");
                ((IPersistFile)link).Save(path, true);
            }
            finally { Marshal.FinalReleaseComObject(link); }
            Crash.Note($"Start menu shortcut → {exe}");
        }
        catch (Exception e) { Crash.Note($"couldn't add the Start menu shortcut: {e.Message}"); }
    }

    internal static string? Target(string lnk)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(lnk, 0);
            var sb = new System.Text.StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            return sb.ToString();
        }
        catch { return null; }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cch, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010b-0000-0000-C000-000000000046")]
    interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}

/// <summary>
/// Opening Haraka again (from Search or the Start menu) while it runs: the new copy rings this, and the running one
/// opens its settings window instead of the click seeming to do nothing.
/// </summary>
public static class ShowSignal
{
    const string Name = @"Local\Haraka-Show";

    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int dwProcessId);

    /// <summary>For the running copy: polled from its 1-second tick.</summary>
    public static EventWaitHandle Listen() => new(false, EventResetMode.AutoReset, Name);

    /// <summary>For a second copy that isn't going to run: asks the running one to show itself.</summary>
    public static void Ring()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(Name, out var ev)) return;
            using (ev)
            {
                AllowSetForegroundWindow(-1);   // ASFW_ANY: this copy was just started by the user, so it may hand focus on
                ev.Set();
            }
        }
        catch { /* the running copy is on its way out */ }
    }
}
