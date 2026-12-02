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
/// </summary>
public sealed class Updater
{
    const string LatestUrl = "https://api.github.com/repos/HosamElsheikh/Haraka/releases/latest";
    static readonly TimeSpan CheckEvery = TimeSpan.FromHours(4);

    static readonly HttpClient Http = CreateClient();
    static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Haraka-updater", Current.ToString()));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    readonly Action<string, string> _notify;
    readonly Action<string> _restart;   // (new exe) → start it and exit this copy
    DateTime _nextCheck = DateTime.Now.AddMinutes(2);
    bool _busy;
    string? _ready;                     // the downloaded exe, waiting for a quiet moment
    Version? _readyVersion;

    /// <param name="notify">Shows a tray balloon (title, text).</param>
    /// <param name="restart">Starts the given exe (which waits for this copy to exit) and exits.</param>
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

    /// <summary>At startup: removes the old exe left behind by the last update.</summary>
    public static void CleanUp()
    {
        if (InstalledExe is not string exe) return;
        foreach (var name in new[] { "Haraka.old.exe", "Haraka.new.exe" })
            try { File.Delete(Path.Combine(Path.GetDirectoryName(exe)!, name)); } catch { /* still in use: next time */ }
    }

    /// <summary>Every second. quiet = nothing on screen that a restart would interrupt.</summary>
    public void Tick(bool quiet)
    {
        if (_ready is not null) { if (quiet) Install(); return; }
        if (DateTime.Now >= _nextCheck && !_busy) _ = CheckAsync(manual: false);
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
        _nextCheck = DateTime.Now + CheckEvery;
        try
        {
            var json = await Http.GetStringAsync(LatestUrl);
            if (Pick(json) is not Release rel || rel.Version <= Current)
            {
                if (manual) _notify(L.T("Updates"), L.F("You have the latest version ({0}).", Current));
                return;
            }
            if (manual) _notify(L.T("Updates"), L.F("Downloading version {0}…", rel.Version));
            var target = Path.Combine(Path.GetDirectoryName(InstalledExe)!, "Haraka.new.exe");
            var bytes = await Http.GetByteArrayAsync(rel.Url);
            if (rel.Sha256 is string sha && !Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("the download doesn't match GitHub's checksum");
            if (bytes.Length < 100_000 || bytes[0] != 'M' || bytes[1] != 'Z') throw new InvalidDataException("the download isn't a program");
            await File.WriteAllBytesAsync(target, bytes);
            _ready = target;
            _readyVersion = rel.Version;
            Crash.Note($"update {rel.Version} downloaded");
        }
        catch (Exception e)
        {
            _nextCheck = DateTime.Now + TimeSpan.FromMinutes(30);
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
            _nextCheck = DateTime.Now + TimeSpan.FromMinutes(30);
            return;
        }
        Crash.Note($"updating to {_readyVersion}");
        _restart(exe);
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
