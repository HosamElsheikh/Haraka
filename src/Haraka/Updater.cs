using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Haraka;

/// <summary>
/// Keeps Haraka up to date from the GitHub releases (CI publishes one for every push to main, versioned 1.0.&lt;commit
/// count&gt;). A few times a day it asks GitHub for the latest release; if that's newer, it downloads the exe next to
/// this one, checks its SHA-256 against the one GitHub reports, and waits for a quiet moment (no break, azkar, call,
/// game, athan or card on screen). Then it swaps the files (a running exe can be renamed, not overwritten), starts the
/// new copy and exits. Only the installed copy in %LOCALAPPDATA%\Haraka updates itself, never a build you're running
/// from the source folder.
/// Safety nets: the new copy must say it's alive within 30 seconds (it can't, if the .NET runtime it needs is missing or the
/// file is broken), or the old one puts itself back and carries on. If the new copy crashes in its first 10 minutes, the
/// crash handler puts the old one back (<see cref="RollBack"/>). Either way that version is never installed again. A
/// signed copy only installs updates signed with the same certificate.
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
    readonly Action<string> _restart;   // (new exe) → start it and exit this copy (only called once it said it's alive)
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

    /// <summary>This exe, when it's the installed copy in %LOCALAPPDATA%\Haraka (the only one that updates itself).</summary>
    public static string? InstalledExe
    {
        get
        {
            if (Settings.DisableSaving || Environment.ProcessPath is not string exe) return null;
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Haraka");
            return string.Equals(Path.GetDirectoryName(exe), dir, StringComparison.OrdinalIgnoreCase) ? exe : null;
        }
    }

    public string MenuText => _readyVersion is { } r ? L.F("Update {0} downloaded: installs at a quiet moment", r)
        : L.F("Check for updates (version {0})", Current);

    /// <summary>How long a new version must run without crashing before the old one is thrown away.</summary>
    internal static readonly TimeSpan RollBackWindow = TimeSpan.FromMinutes(10);

    static string Dir(string exe) => Path.GetDirectoryName(exe)!;
    static string MarkerPath(string exe) => Path.Combine(Dir(exe), "update.txt");      // "<from> <to> <utc ticks>"
    static string SkipPath(string exe) => Path.Combine(Dir(exe), "skip-version.txt");  // a version that was rolled back

    /// <summary>At startup: removes the leftovers of the last update (the old exe stays until the new one has proven itself).</summary>
    public static void CleanUp()
    {
        if (InstalledExe is not string exe) return;
        foreach (var name in new[] { "Haraka.new.exe", "Haraka.bad.exe" })
            try { File.Delete(Path.Combine(Dir(exe), name)); } catch { /* still in use: next time */ }
        if (Marker(exe) is not { } m || Clock.UtcNow - m.At > RollBackWindow) KeepNewVersion(exe);
    }

    /// <summary>The update has run long enough: the old exe and the marker go.</summary>
    static void KeepNewVersion(string exe)
    {
        try { File.Delete(Path.Combine(Dir(exe), "Haraka.old.exe")); } catch { }
        try { File.Delete(MarkerPath(exe)); } catch { }
    }

    internal sealed record UpdateMarker(string From, string To, DateTime At);

    static UpdateMarker? Marker(string exe)
    {
        try
        {
            var parts = File.ReadAllText(MarkerPath(exe)).Split(' ');
            return parts.Length == 3 && long.TryParse(parts[2], out long t) ? new UpdateMarker(parts[0], parts[1], new DateTime(t, DateTimeKind.Utc)) : null;
        }
        catch { return null; }
    }

    /// <summary>A version rolled back on this PC (never installed again).</summary>
    internal static Version? Skipped(string exe)
    {
        try { return Version.TryParse(File.ReadAllText(SkipPath(exe)).Trim(), out var v) ? v : null; }
        catch { return null; }
    }

    /// <summary>
    /// The crash handler: did this copy crash within 10 minutes of being installed by an update? Then the previous exe
    /// comes back, this version is skipped from now on, and the old copy is started. Returns the exe to start, or null.
    /// </summary>
    public static string? RollBack()
    {
        if (InstalledExe is not string exe || Marker(exe) is not { } m || Clock.UtcNow - m.At > RollBackWindow) return null;
        var old = Path.Combine(Dir(exe), "Haraka.old.exe");
        if (!File.Exists(old)) return null;
        try
        {
            var bad = Path.Combine(Dir(exe), "Haraka.bad.exe");
            if (File.Exists(bad)) File.Delete(bad);
            File.Move(exe, bad);      // a running exe can be renamed
            File.Move(old, exe);
            File.WriteAllText(SkipPath(exe), m.To);
            File.Delete(MarkerPath(exe));
            Crash.Note($"rolled back from {m.To} to {m.From}");
            return exe;
        }
        catch (Exception e) { Crash.Note($"rollback failed: {e.Message}"); return null; }
    }

    /// <summary>The event a new copy sets as soon as it runs (see Program), named after the copy that started it.</summary>
    public static string AliveEvent(int starterPid) => $@"Local\Haraka-Alive-{starterPid}";

    /// <summary>Every second. quiet = nothing on screen that a restart would interrupt.</summary>
    public void Tick(bool quiet)
    {
        if (Clock.Now >= _healthyAt)
        {
            _healthyAt = DateTime.MaxValue;
            if (InstalledExe is string me) KeepNewVersion(me);   // ran 10 minutes without a crash: keep this version
        }
        if (_ready is not null) { if (quiet) Install(); return; }
        if (Clock.Now >= _nextCheck && !_busy) _ = CheckAsync(manual: false);
    }

    /// <summary>Tray menu → Check for updates.</summary>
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
            var target = Path.Combine(Path.GetDirectoryName(InstalledExe)!, "Haraka.new.exe");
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

    /// <summary>Swaps the exe for the downloaded one and restarts. If anything goes wrong, the current exe stays.</summary>
    void Install()
    {
        var exe = InstalledExe!;
        var ready = _ready!;
        var old = Path.Combine(Path.GetDirectoryName(exe)!, "Haraka.old.exe");
        _ready = null;
        try
        {
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            try { File.Move(ready, exe); }
            catch { File.Move(old, exe); throw; }
        }
        catch (Exception e)
        {
            Crash.Note($"update {_readyVersion} not installed: {e.Message}");
            _readyVersion = null;
            _nextCheck = Clock.Now + TimeSpan.FromMinutes(30);
            return;
        }
        try { File.WriteAllText(MarkerPath(exe), $"{Current} {_readyVersion} {Clock.UtcNow.Ticks}"); } catch { }
        Crash.Note($"updating to {_readyVersion}");
        if (Handoff(exe)) { _restart(exe); return; }

        // The new copy never said it's alive (a missing runtime, a broken file): put this one back and carry on.
        try
        {
            File.Move(exe, Path.Combine(Dir(exe), "Haraka.bad.exe"), overwrite: true);
            File.Move(old, exe);
            File.WriteAllText(SkipPath(exe), _readyVersion!.ToString());
            File.Delete(MarkerPath(exe));
        }
        catch (Exception e) { Crash.Note($"couldn't put the old version back: {e.Message}"); }
        Crash.Note($"update {_readyVersion} didn't start: kept {Current}");
        _notify(L.T("Update undone"), L.F("Version {0} didn't start, so Haraka stays on this one.", _readyVersion!));
        _readyVersion = null;
    }

    /// <summary>Starts the new copy and waits (up to 30 s) for it to say it's alive. False: it never did and was stopped.</summary>
    static bool Handoff(string exe)
    {
        using var alive = new EventWaitHandle(false, EventResetMode.ManualReset, AliveEvent(Environment.ProcessId));
        Process? p = null;
        try
        {
            p = Process.Start(exe, $"--after {Environment.ProcessId} --updated");
            if (alive.WaitOne(TimeSpan.FromSeconds(30))) return true;
            try { p?.Kill(); p?.WaitForExit(5000); } catch { }
            return false;
        }
        catch { return false; }
        finally { p?.Dispose(); }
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

    /// <summary>"v1.0.21" → 1.0.21.</summary>
    internal static Version? ParseTag(string? tag) =>
        tag is not null && Version.TryParse(tag.TrimStart('v', 'V'), out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
}
