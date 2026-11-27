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

    /// <summary>Hooks the error handlers. Call once, before the tray app starts.</summary>
    public static void Install()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Handle(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Handle(e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()));
        // A background task that failed without anyone waiting for it: worth a note, not a restart.
        TaskScheduler.UnobservedTaskException += (_, e) => { Log(e.Exception, LogPath, DateTime.Now, restarting: false); e.SetObserved(); };
    }

    static void Handle(Exception ex)
    {
        if (Interlocked.Exchange(ref _handling, 1) == 1) return;   // already on the way out
        var now = DateTime.Now;
        bool restart = ShouldRestart(LogPath, now);
        Log(ex, LogPath, now, restart);
        if (restart && Environment.ProcessPath is string exe)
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
                $"{(restarting ? "restarted" : "not restarted")}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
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
