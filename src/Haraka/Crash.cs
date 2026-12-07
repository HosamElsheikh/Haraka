using System.Diagnostics;
using System.Globalization;

namespace Haraka;

/// <summary>
/// If Haraka ever hits an error it didn't expect, it writes what happened to %APPDATA%\Haraka\crash.log and starts
/// itself again (a reminder app that silently disappears is the worst way to fail). If it keeps crashing, three times
/// in ten minutes, it stops restarting so it can't loop.
/// </summary>
public static class Crash
{
    public static string LogPath => Path.Combine(Settings.Folder, "crash.log");

    const string Header = "=== ";
    const int MaxBytes = 256 * 1024;
    static int _handling;

    public static string LifePath => Path.Combine(Settings.Folder, "haraka.log");

    /// <summary>
    /// One line in %APPDATA%\Haraka\haraka.log: when Haraka started and why it stopped (Exit, a restart, Windows
    /// signing out), so a missing tray icon can be explained. Kept small; never written by previews or tests.
    /// </summary>
    public static void Note(string what) => Note(what, LifePath, DateTime.Now);

    internal static void Note(string what, string path, DateTime now)
    {
        if (Settings.DisableSaving && path == LifePath) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}  {what}{Environment.NewLine}");
            if (new FileInfo(path).Length > 64 * 1024)
            {
                var lines = File.ReadAllLines(path);
                File.WriteAllLines(path, lines[(lines.Length / 2)..]);
            }
        }
        catch { /* a log must never stop the app */ }
    }

    /// <summary>Hooks the error handlers. Call once, before the tray app starts.</summary>
    public static void Install()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Handle(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Handle(e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()));
        // A background task that failed without anyone waiting for it: worth a note, not a restart.
        TaskScheduler.UnobservedTaskException += (_, e) => { Log(e.Exception, LogPath, DateTime.Now, restarting: false); e.SetObserved(); };
    }

    /// <summary>
    /// Set once Haraka is leaving on purpose (Exit, an update, a restart). An error after that is noted but is not a
    /// crash: there is no restart (another copy may already be taking over) and no rollback of an update.
    /// </summary>
    public static volatile bool Exiting;

    static void Handle(Exception ex)
    {
        if (Interlocked.Exchange(ref _handling, 1) == 1) return;   // already on the way out
        var now = DateTime.Now;
        if (Exiting)
        {
            Log(ex, LogPath, now, restarting: false);
            Note("an error while exiting (ignored: Haraka was leaving anyway; details in crash.log)");
            Environment.Exit(0);
        }
        bool restart = ShouldRestart(LogPath, now);
        Log(ex, LogPath, now, restart);
        Note($"crashed ({Updater.Current}, {ex.GetType().Name}: {ex.Message}): {(restart ? "restarting" : "crashed again, not restarting")} (details in crash.log)");
        // Crashed right after an update: the previous version comes back instead (and this one is never installed again).
        if (Updater.RollBack() is string previous)
            try { Process.Start(previous, $"--after {Environment.ProcessId} --rolledback {Updater.Current}"); }
            catch (Exception e) { Note($"couldn't start {previous}: {e.Message}"); }
        else if (restart && Environment.ProcessPath is string exe)
            try { Process.Start(exe, $"--after {Environment.ProcessId} --restarted"); } catch { /* nothing more we can do */ }
        Environment.Exit(1);
    }

    /// <summary>Appends one entry (time, version, what happened) and keeps the file small.</summary>
    internal static void Log(Exception ex, string path, DateTime now, bool restarting)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var version = typeof(Crash).Assembly.GetName().Version;
            File.AppendAllText(path,
                $"{Header}{now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} ===  Haraka {version}  ·  " +
                $"{(restarting ? "restarted" : "not restarted")}{(Exiting ? "  ·  while exiting" : "")}  ·  {Environment.ProcessPath}" +
                $"{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
            var info = new FileInfo(path);
            if (info.Length > MaxBytes)
            {
                var text = File.ReadAllText(path);
                var keep = text[^(MaxBytes / 2)..];
                int start = keep.IndexOf(Header, StringComparison.Ordinal);
                File.WriteAllText(path, start >= 0 ? keep[start..] : keep);
            }
        }
        catch { /* logging must never cause a second crash */ }
    }

    /// <summary>Restart unless there were already 3 crashes in the last 10 minutes.</summary>
    internal static bool ShouldRestart(string path, DateTime now)
    {
        try
        {
            if (!File.Exists(path)) return true;
            int recent = File.ReadLines(path)
                .Where(l => l.StartsWith(Header, StringComparison.Ordinal) && l.Length >= Header.Length + 19)
                .Select(l => DateTime.TryParseExact(l.Substring(Header.Length, 19), "yyyy-MM-dd HH:mm:ss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : DateTime.MinValue)
                .Count(t => now - t >= TimeSpan.Zero && now - t < TimeSpan.FromMinutes(10));
            return recent < 3;
        }
        catch { return true; }
    }
}
