using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Haraka;

/// <summary>
/// Keeps Haraka up to date from the GitHub releases (CI publishes one for every push to main, versioned 1.0.&lt;commit
/// count&gt;). A few times a day it asks GitHub for the latest release; if that's newer, it downloads the exe next to
/// this one, checks its SHA-256 against the one GitHub reports, and waits for a quiet moment (no break, azkar, call,
/// game, athan or card on screen). Only the installed copy in %LOCALAPPDATA%\Haraka updates itself, never a build you're
/// running from the source folder.
///
/// No file is ever renamed or overwritten under a running copy: a single-file .NET exe reads its bundled libraries from
/// its own path as it needs them, so swapping the file under it makes it fail in strange ways. Instead:
/// 1. The old copy starts Haraka.new.exe where it was downloaded, waits for it to say it's alive, then exits.
/// 2. Haraka.new.exe waits for the old copy to be gone, keeps a backup (Haraka.old.exe), copies itself over Haraka.exe,
///    starts that and exits (<see cref="Promote"/>). From then on Haraka.exe is the new version.
/// Safety nets: if Haraka.new.exe doesn't say it's alive within 30 seconds, it's stopped and the old copy carries on. If
/// the new version crashes in its first 10 minutes, the crash handler starts Haraka.old.exe, which copies itself back
/// the same way. Either way that version is never installed again. Only a crash of the new version itself counts, never
/// one of the old copy on its way out. A signed copy only installs updates signed with the same certificate.
/// Every step is written to %APPDATA%\Haraka\haraka.log.
/// </summary>
public sealed class Updater
{
    const string LatestUrl = "https://api.github.com/repos/HosamElsheikh/Haraka/releases/latest";
    static readonly TimeSpan CheckEvery = TimeSpan.FromHours(4);

    static readonly HttpClient Http = CreateClient();
    static HttpClient CreateClient()
    {
        // No overall limit: the exe carries its own .NET (~55 MB), which takes a while on a slow line. Download() gives up
        // only when the connection stalls instead.
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Haraka-updater", Current.ToString()));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    readonly Action<string, string> _notify;
    readonly Action<string> _restart;   // (new exe) -> start it and exit this copy (only called once it said it's alive)
    DateTime _nextCheck = Clock.Now.AddMinutes(2);
    DateTime _healthyAt = Clock.Now + RollBackWindow;   // after this, an update that's running fine is kept for good
    bool _busy;
    string? _ready;                     // the downloaded exe, waiting for a quiet moment
    Version? _readyVersion;

    /// <param name="notify">Shows a tray balloon (title, text).</param>
    /// <param name="restart">Exits this copy (the new one is already running and waiting for it).</param>
    public Updater(Action<string, string> notify, Action<string> restart)
    {
        _notify = notify; _restart = restart;
    }

    public static Version Current => typeof(Updater).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);

    const string ExeName = "Haraka.exe", NewName = "Haraka.new.exe", OldName = "Haraka.old.exe", BadName = "Haraka.bad.exe";

    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Haraka");

    /// <summary>This exe, when it's the installed copy, %LOCALAPPDATA%\Haraka\Haraka.exe (the only one that updates itself).</summary>
    public static string? InstalledExe
    {
        get
        {
            if (Settings.DisableSaving || Environment.ProcessPath is not string exe) return null;
            return IsIn(exe, InstallDir, ExeName) ? exe : null;
        }
    }

    static bool IsIn(string exe, string dir, string name) =>
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(exe)), Path.GetFullPath(dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
        && string.Equals(Path.GetFileName(exe), name, StringComparison.OrdinalIgnoreCase);

    public string MenuText => _readyVersion is { } r ? L.F("Update {0} downloaded: installs at a quiet moment", r)
        : L.F("Check for updates (version {0})", Current);

    /// <summary>How long a new version must run without crashing before the old one is thrown away.</summary>
    internal static readonly TimeSpan RollBackWindow = TimeSpan.FromMinutes(10);

    static string Dir(string exe) => Path.GetDirectoryName(exe)!;
    static string MarkerPath(string dir) => Path.Combine(dir, "update.txt");      // "<from> <to> <utc ticks>"
    static string SkipPath(string dir) => Path.Combine(dir, "skip-version.txt");  // a version that was rolled back

    /// <summary>At startup: removes the leftovers of the last update (the old exe stays until the new one has proven itself).</summary>
    public static void CleanUp()
    {
        if (InstalledExe is not string exe) return;
        var dir = Dir(exe);
        foreach (var name in new[] { NewName, BadName, "Haraka.swap.tmp" })
            try { File.Delete(Path.Combine(dir, name)); } catch { /* still in use: next time */ }
        if (Marker(dir) is not { } m) KeepNewVersion(dir);
        else if (Clock.UtcNow - m.At > RollBackWindow) { Crash.Note($"update {m.From} -> {m.To}: ran fine, kept"); KeepNewVersion(dir); }
        else Crash.Note($"update {m.From} -> {m.To}: on trial until {m.At.Add(RollBackWindow).ToLocalTime():HH:mm:ss} (a crash before then goes back to {m.From})");
    }

    /// <summary>The update has run long enough: the old exe and the marker go.</summary>
    static void KeepNewVersion(string dir)
    {
        try { File.Delete(Path.Combine(dir, OldName)); } catch { }
        try { File.Delete(MarkerPath(dir)); } catch { }
    }

    internal sealed record UpdateMarker(string From, string To, DateTime At);

    internal static UpdateMarker? Marker(string dir)
    {
        try
        {
            var parts = File.ReadAllText(MarkerPath(dir)).Split(' ');
            return parts.Length == 3 && long.TryParse(parts[2], out long t) ? new UpdateMarker(parts[0], parts[1], new DateTime(t, DateTimeKind.Utc)) : null;
        }
        catch { return null; }
    }

    /// <summary>A version rolled back on this PC (never installed again).</summary>
    internal static Version? Skipped(string exe)
    {
        try { return Version.TryParse(File.ReadAllText(SkipPath(Dir(exe))).Trim(), out var v) ? v : null; }
        catch { return null; }
    }

    /// <summary>
    /// The crash handler: did this copy crash within 10 minutes of being installed by an update? Then the previous version
    /// (Haraka.old.exe) is the one to start: it puts itself back (see <see cref="Promote"/>) and this version is skipped
    /// from now on. Returns the exe to start, or null. Nothing is moved here: this copy is still running.
    /// </summary>
    public static string? RollBack()
    {
        if (InstalledExe is not string exe) return null;
        var target = RollBackTarget(Dir(exe), Current, Clock.UtcNow, out var why);
        Crash.Note(target is null ? $"no rollback: {why}" : $"rolling back: {why}");
        return target;
    }

    internal static string? RollBackTarget(string dir, Version current, DateTime utcNow, out string why)
    {
        if (Marker(dir) is not { } m) { why = "no update in progress"; return null; }
        if (utcNow - m.At > RollBackWindow) { why = $"update {m.To} already ran {RollBackWindow.TotalMinutes:0} minutes"; return null; }
        // The marker names the version being tried. A crash of any other copy (the old one on its way out) says nothing about it.
        if (!Version.TryParse(m.To, out var to) || to != current) { why = $"this copy is {current}, not the update {m.To}"; return null; }
        var old = Path.Combine(dir, OldName);
        if (!File.Exists(old)) { why = $"{OldName} is missing"; return null; }
        why = $"update {m.To} crashed within {RollBackWindow.TotalMinutes:0} minutes, going back to {m.From}";
        return old;
    }

    /// <summary>
    /// Run at the very start (before the single-instance check) by a copy started as Haraka.new.exe (an update) or
    /// Haraka.old.exe (a rollback) in the install folder, once the copy before it has exited. Copies this exe over
    /// Haraka.exe (keeping a backup of an update's predecessor) and returns Haraka.exe for the caller to start; this copy
    /// then exits. Null: not such a copy, or it couldn't (then this copy just runs as it is).
    /// </summary>
    public static string? Promote(string me, string dir, Version current, string? from, string? rolledBack, DateTime utcNow)
    {
        bool update = IsIn(me, dir, NewName), restore = IsIn(me, dir, OldName);
        if (!update && !restore) return null;
        var exe = Path.Combine(dir, ExeName);
        var tmp = Path.Combine(dir, "Haraka.swap.tmp");
        try
        {
            Crash.Note(update ? $"update {from ?? "?"} -> {current}: installing as {ExeName}" : $"rollback to {current}: putting it back as {ExeName}");
            if (update && File.Exists(exe)) Retry(() => File.Copy(exe, Path.Combine(dir, OldName), overwrite: true));
            File.Copy(me, tmp, overwrite: true);
            Retry(() => File.Move(tmp, exe, overwrite: true));   // the rename is all-or-nothing: Haraka.exe is never half written
            if (update) File.WriteAllText(MarkerPath(dir), $"{from ?? "?"} {current} {utcNow.Ticks}");
            else
            {
                if (rolledBack is not null) File.WriteAllText(SkipPath(dir), rolledBack);
                File.Delete(MarkerPath(dir));
            }
            Crash.Note($"{ExeName} is now {current}");
            return exe;
        }
        catch (Exception e)
        {
            Crash.Note($"couldn't install {current} as {ExeName}: {e.GetType().Name}: {e.Message} (running from {Path.GetFileName(me)} instead)");
            try { File.Delete(tmp); } catch { }
            return null;
        }
    }

    /// <summary>The copy before may still hold its exe for a moment after it exits: try again for up to 10 seconds.</summary>
    static void Retry(Action a)
    {
        for (int i = 1; ; i++)
        {
            try { a(); return; }
            catch (Exception e) when (i < 40 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(250); }
        }
    }

    /// <summary>The event a new copy sets as soon as it runs (see Program), named after the copy that started it.</summary>
    public static string AliveEvent(int starterPid) => $@"Local\Haraka-Alive-{starterPid}";

    /// <summary>Every second. quiet = nothing on screen that a restart would interrupt.</summary>
    public void Tick(bool quiet)
    {
        if (Clock.Now >= _healthyAt)
        {
            _healthyAt = DateTime.MaxValue;
            if (InstalledExe is string me && Marker(Dir(me)) is { } m)   // ran 10 minutes without a crash: keep this version
            {
                Crash.Note($"update {m.From} -> {m.To}: ran {RollBackWindow.TotalMinutes:0} minutes without a crash, kept");
                KeepNewVersion(Dir(me));
            }
        }
        if (_ready is not null) { if (quiet || _testUpdate) Install(); return; }
        if (Clock.Now >= _nextCheck && !_busy) _ = CheckAsync(manual: false);
    }

    /// <summary>Tray menu -> Check for updates.</summary>
    public async Task CheckAsync(bool manual)
    {
        if (_busy) return;
        if (InstalledExe is null)
        {
            if (manual) _notify(L.T("Updates"), L.T("Only the installed copy (in %LOCALAPPDATA%\\Haraka) updates itself."));
            return;
        }
        if (_ready is not null)
        {
            if (manual) _notify(L.T("Updates"), L.F("Version {0} is downloaded and installs at a quiet moment.", _readyVersion!));
            return;
        }
        _busy = true;
        _nextCheck = Clock.Now + CheckEvery;
        try
        {
            string json;
            using (var cts = new CancellationTokenSource(TimeSpan.FromMinutes(1))) json = await Http.GetStringAsync(LatestUrl, cts.Token);
            if (Pick(json) is not Release rel || rel.Version <= Current || rel.Version == Skipped(InstalledExe))
            {
                if (manual) _notify(L.T("Updates"), L.F("You have the latest version ({0}).", Current));
                return;
            }
            if (manual) _notify(L.T("Updates"), L.F("Downloading version {0}…", rel.Version));
            var target = Path.Combine(Path.GetDirectoryName(InstalledExe)!, NewName);
            var bytes = await Download(rel.Url);
            if (rel.Sha256 is string sha && !Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("the download doesn't match GitHub's checksum");
            if (bytes.Length < 100_000 || bytes[0] != 'M' || bytes[1] != 'Z') throw new InvalidDataException("the download isn't a program");
            await File.WriteAllBytesAsync(target, bytes);
            if (!Signature.SameSigner(InstalledExe, target))
            {
                File.Delete(target);
                throw new InvalidDataException("the download isn't signed like this copy");
            }
            _ready = target;
            _readyVersion = rel.Version;
            Crash.Note($"update {rel.Version} downloaded");
        }
        catch (Exception e)
        {
            _nextCheck = Clock.Now + TimeSpan.FromMinutes(30);
            Crash.Note($"update check failed: {e.Message}");
            if (manual) _notify(L.T("Updates"), L.F("Couldn't check for updates: {0}", e.Message));
        }
        finally { _busy = false; }
    }

    /// <summary>
    /// Starts the downloaded copy where it is (Haraka.new.exe) and, once it says it's alive, exits so it can take over.
    /// Nothing is moved here: this copy's exe stays exactly as it is while it runs.
    /// </summary>
    void Install()
    {
        var ready = _ready!;
        var version = _readyVersion!;
        _ready = null;
        _readyVersion = null;
        Crash.Note($"update {Current} -> {version}: starting {Path.GetFileName(ready)}");
        var extra = _testCrash ? " --crash-test" : "";
        if (Handoff(ready, $"--after {Environment.ProcessId} --updated --from {Current}{extra}", out var why))
        {
            Crash.Note($"update {Current} -> {version}: the new copy is running, this one exits");
            _restart(ready);
            return;
        }

        // The new copy never said it's alive (a broken file, blocked by antivirus…): this one carries on.
        Crash.Note($"update {version} didn't start ({why}): staying on {Current}, and {version} won't be tried again");
        try { File.WriteAllText(SkipPath(Dir(ready)), version.ToString()); } catch { }
        try { File.Delete(ready); } catch { }
        _notify(L.T("Update undone"), L.F("Version {0} didn't start, so Haraka stays on this one.", version));
    }

    /// <summary>Starts the new copy and waits (up to 30 s) for it to say it's alive. False: it never did and was stopped.</summary>
    static bool Handoff(string exe, string args, out string why)
    {
        using var alive = new EventWaitHandle(false, EventResetMode.ManualReset, AliveEvent(Environment.ProcessId));
        Process? p = null;
        try
        {
            p = Process.Start(exe, args);
            if (p is null) { why = "Windows didn't start it"; return false; }
            Crash.Note($"started {Path.GetFileName(exe)} (pid {p.Id}), waiting for it to say it's alive");
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < TimeSpan.FromSeconds(30))
            {
                if (alive.WaitOne(TimeSpan.FromMilliseconds(250))) return Done(true, $"alive after {sw.Elapsed.TotalSeconds:0.0} s", out why);
                if (p.HasExited) return Done(false, $"it exited with code {p.ExitCode} after {sw.Elapsed.TotalSeconds:0.0} s", out why);
            }
            try { p.Kill(); p.WaitForExit(5000); } catch { }
            return Done(false, "no answer in 30 s, stopped it", out why);
        }
        catch (Exception e) { why = $"{e.GetType().Name}: {e.Message}"; return false; }
        finally { p?.Dispose(); }

        static bool Done(bool ok, string text, out string why) { why = text; if (ok) Crash.Note($"new copy {text}"); return ok; }
    }

    bool _testCrash, _testUpdate;

    /// <summary>
    /// Haraka.exe --test-update &lt;exe&gt; [crash]: treats that exe as a downloaded update and installs it right away (quiet
    /// moment or not), so the whole update (and with "crash", the rollback) can be tried without a GitHub release.
    /// </summary>
    public void Stage(string exe, bool crash)
    {
        if (InstalledExe is not string me) { Crash.Note("--test-update: only the installed copy updates"); return; }
        var target = Path.Combine(Dir(me), NewName);
        File.Copy(exe, target, overwrite: true);
        var v = FileVersionInfo.GetVersionInfo(target).FileVersion;
        _readyVersion = Version.TryParse(v, out var parsed) ? new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build)) : new Version(0, 0, 0);
        _ready = target;
        _testCrash = crash;
        _testUpdate = true;
        Crash.Note($"--test-update: {_readyVersion} staged{(crash ? ", it will crash on purpose" : "")}");
    }

    static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(60);

    /// <summary>Downloads the whole file however long it takes, but gives up if no data arrives for a minute.</summary>
    static async Task<byte[]> Download(string url)
    {
        using var cts = new CancellationTokenSource(StallLimit);
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cts.Token);
        var buffer = new MemoryStream(response.Content.Headers.ContentLength is long n and > 0 and < int.MaxValue ? (int)n : 0);
        var chunk = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(chunk, cts.Token)) > 0)
        {
            buffer.Write(chunk, 0, read);
            cts.CancelAfter(StallLimit);   // data arrived: the stall clock starts again
        }
        return buffer.ToArray();
    }

    internal sealed record Release(Version Version, string Url, string? Sha256);

    /// <summary>Reads GitHub's "latest release" answer: its version (tag v1.0.21) and the Haraka.exe download.</summary>
    internal static Release? Pick(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("draft", out var d) && d.GetBoolean()) return null;
        if (root.TryGetProperty("prerelease", out var p) && p.GetBoolean()) return null;
        if (!root.TryGetProperty("tag_name", out var tag) || ParseTag(tag.GetString()) is not Version version) return null;
        if (!root.TryGetProperty("assets", out var assets)) return null;
        foreach (var a in assets.EnumerateArray())
        {
            if (a.GetProperty("name").GetString() != "Haraka.exe") continue;
            var url = a.GetProperty("browser_download_url").GetString();
            if (url is null || !url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) return null;
            string? sha = a.TryGetProperty("digest", out var dg) && dg.GetString() is string s && s.StartsWith("sha256:") ? s["sha256:".Length..] : null;
            return new Release(version, url, sha);
        }
        return null;
    }

    /// <summary>"v1.0.21" -> 1.0.21.</summary>
    internal static Version? ParseTag(string? tag) =>
        tag is not null && Version.TryParse(tag.TrimStart('v', 'V'), out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
}
