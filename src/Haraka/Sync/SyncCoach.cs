using System.Security.Cryptography;
using System.Text.Json;

namespace Haraka;

public enum SyncStatus { Off, NeedsPassword, Working, Ok, NoFolder, WrongPassword, Failed }

/// <summary>
/// One progress on all your PCs, through a folder your cloud app already syncs (OneDrive, Google Drive, Dropbox).
/// Once a minute: what changed here since last time goes into this PC's own encrypted file, the other PCs' files are
/// read, and all of them together become your progress. Files are read and written off the UI thread; your progress is
/// only touched on it.
///
/// What this PC knows is kept in sync.json, marked with the same stamp as settings.json. If they differ (a crash
/// between the two, settings copied by hand), the settings are older or someone else's: nothing in them counts as a
/// change, and the merged progress is put back.
/// </summary>
public sealed class SyncCoach
{
    public const int MinPassword = 8;
    static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    /// <summary>What this PC remembers between rounds (sync.json).</summary>
    sealed class Memory
    {
        public string Stamp { get; set; } = "";
        public DeviceDoc Mine { get; set; } = new();
        public Dictionary<string, DeviceDoc> Others { get; set; } = new();   // the last seen of each, should its file be missing
        public Snapshot Known { get; set; } = new();                          // your progress after the last round
    }

    sealed record Config(string Folder, string Password);
    sealed record Round(Config Config, bool Folder, List<DeviceDoc> Docs, int Locked, long Wrote, string? Error);

    readonly Settings _s;
    readonly string? _file;      // null: remember nothing (tests, previews)
    readonly bool _on;
    readonly string _machine;
    readonly byte[] _salt = SyncCrypto.NewSalt();
    Dictionary<string, (long Size, DateTime Changed, bool Locked)> _seen = new();   // files already read (each round works on the one it was given)
    Memory? _memory;
    Task<Round>? _round;
    Config? _config;
    string _secret = "";
    DateTime _next = DateTime.MinValue;
    long _written = -1;

    public SyncStatus Status { get; private set; }
    public DateTime? LastSync { get; private set; }
    /// <summary>The names of your other PCs.</summary>
    public IReadOnlyList<string> Others => _memory?.Others.Values.Select(d => d.Machine).Distinct().ToList() ?? new List<string>();

    /// <summary>Progress from another PC was put in place.</summary>
    public event Action? Merged;

    public SyncCoach(Settings s) : this(s, Settings.DisableSaving ? null : Path.Combine(Settings.Folder, "sync.json"), Environment.MachineName, !Settings.DisableSaving) { }

    /// <param name="on">False for previews and tests: they must never touch your real folder.</param>
    internal SyncCoach(Settings s, string? file, string machine, bool on)
    {
        _s = s; _file = file; _machine = machine; _on = on;
        if (on) Remember();
    }

    // ---------- set up from the settings window ----------

    /// <summary>Your OneDrive folders on this PC, by account.</summary>
    public static List<(string Name, string Path)> OneDrives()
    {
        var found = new List<(string, string)>();
        try
        {
            using var accounts = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts");
            foreach (var name in accounts?.GetSubKeyNames() ?? [])
            {
                using var account = accounts!.OpenSubKey(name);
                if (account?.GetValue("UserFolder") is string folder && Directory.Exists(folder)) found.Add((Path.GetFileName(folder), folder));
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return found;
    }

    public static bool SetPassword(Settings s, string password)
    {
        if (password.Length < MinPassword) return false;
        s.App.SyncSecret = SyncCrypto.Protect(password);
        return true;
    }

    /// <summary>Sync at the next tick (a setting changed, "Sync now").</summary>
    public void Soon() => _next = DateTime.MinValue;

    // ---------- once a second ----------

    /// <param name="busy">An exercise window or the azkar reader is open: progress isn't changed under it.</param>
    public void Tick(bool busy)
    {
        if (!Ready()) return;
        if (_round is { IsCompleted: true } && !busy)
        {
            var done = _round.Result;
            _round = null;
            if (done.Config == _config) Finish(done);
        }
        var now = Clock.UtcNow;
        if (_round is null && (now >= _next || _next - now > Every)) Begin();
    }

    bool Ready()
    {
        if (!_on || _s.App.SyncFolder.Length == 0) { Status = SyncStatus.Off; _config = null; return false; }
        if (_config is null || _config.Folder != _s.App.SyncFolder || _secret != _s.App.SyncSecret)
        {
            _secret = _s.App.SyncSecret;
            _config = new Config(_s.App.SyncFolder, SyncCrypto.Unprotect(_secret));
            _seen = new();
            _written = -1;
            _next = DateTime.MinValue;
            Status = SyncStatus.Working;
        }
        if (_config.Password.Length > 0) return true;
        Status = SyncStatus.NeedsPassword;
        return false;
    }

    /// <summary>A whole round at once (tests).</summary>
    internal void Now()
    {
        for (int i = 0; i < 2 && Ready(); i++) { Begin(); _round!.Wait(); var r = _round.Result; _round = null; Finish(r); }
    }

    /// <summary>Exit: what changed here still goes out (without waiting long for a folder that doesn't answer).</summary>
    public void Close()
    {
        if (!Ready() || _memory is null) return;
        try
        {
            _round?.Wait(TimeSpan.FromSeconds(2));
            if (_round is { IsCompleted: false }) { Capture(); return; }   // it goes out at the next start
            Begin();
            _round!.Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception e) { Crash.Note($"sync at exit: {e.Message}"); }
    }

    // ---------- a round ----------

    void Begin()
    {
        _next = Clock.UtcNow + Every;
        if (_memory is not null) Capture();
        // Copied to bytes here: the background work never sees a list that is still changing.
        var mine = _memory is { } m && m.Mine.Revision != _written ? JsonSerializer.SerializeToUtf8Bytes(m.Mine) : null;
        var config = _config!;
        string id = _memory?.Mine.Id ?? "";
        var seen = _seen;
        _round = Task.Run(() => Exchange(config, id, mine, seen));
    }

    static string FileName(string id) => $"haraka-{id}.sync";

    Round Exchange(Config config, string id, byte[]? mine, Dictionary<string, (long Size, DateTime Changed, bool Locked)> known)
    {
        var docs = new List<DeviceDoc>();
        int locked = 0;
        long wrote = -1;
        try
        {
            // The cloud folder itself must be there; only our own folder inside it is made.
            if (!Directory.Exists(config.Folder) && !Directory.Exists(Path.GetDirectoryName(config.Folder)))
                return new Round(config, false, docs, 0, wrote, null);
            Directory.CreateDirectory(config.Folder);
            if (id.Length > 0 && mine is null && !File.Exists(Path.Combine(config.Folder, FileName(id)))) wrote = -2;   // gone: write it again
            if (mine is not null)
            {
                var doc = JsonSerializer.Deserialize<DeviceDoc>(mine)!;
                File.WriteAllBytes(Path.Combine(config.Folder, FileName(id)), SyncCrypto.Seal(doc, config.Password, _salt));
                wrote = doc.Revision;
            }
            foreach (var file in new DirectoryInfo(config.Folder).GetFiles("haraka-*.sync"))
            {
                if (id.Length > 0 && file.Name == FileName(id)) continue;
                if (known.TryGetValue(file.Name, out var seen) && seen.Size == file.Length && seen.Changed == file.LastWriteTimeUtc)
                {
                    if (seen.Locked) locked++;
                    continue;
                }
                bool wrong = false;
                try
                {
                    if (SyncCrypto.Open(File.ReadAllBytes(file.FullName), config.Password) is not DeviceDoc doc) continue;   // still arriving: next time
                    if (doc.Id.Length > 0 && doc.Id != id) docs.Add(doc);
                }
                catch (AuthenticationTagMismatchException) { wrong = true; locked++; }
                known[file.Name] = (file.Length, file.LastWriteTimeUtc, wrong);
            }
            return new Round(config, true, docs, locked, wrote, null);
        }
        catch (Exception e) { return new Round(config, true, docs, locked, wrote, e.Message); }
    }

    void Finish(Round r)
    {
        if (r.Wrote != -1) _written = r.Wrote;
        if (!r.Folder) { Status = SyncStatus.NoFolder; return; }
        if (r.Error is not null)
        {
            if (Status != SyncStatus.Failed) Crash.Note($"sync: {r.Error}");
            Status = SyncStatus.Failed;
            _seen = new();   // read everything again next time
            if (_memory is null) return;   // first connection: not on half the files
        }
        if (_memory is null)
        {
            // First connection. A file with another password means a typo here (or there): nothing is joined or written.
            if (r.Locked > 0) { Status = SyncStatus.WrongPassword; _seen = new(); return; }
            Join(r.Docs);
        }
        else
        {
            Capture();
            foreach (var d in r.Docs)
                if (!_memory.Others.TryGetValue(d.Id, out var had) || d.Revision > had.Revision) _memory.Others[d.Id] = d;
        }

        var (merged, _) = DeviceDoc.Merge(_memory!.Others.Values.Append(_memory.Mine));
        bool changed = Progress.Apply(_s, Progress.Take(_s, merged), merged);
        _memory.Known = Progress.Take(_s, merged);
        if (changed || r.Docs.Count > 0 || _s.State.SyncStamp.Length == 0) Save();
        if (r.Error is null) { Status = r.Locked > 0 ? SyncStatus.WrongPassword : SyncStatus.Ok; LastSync = Clock.Now; }
        if (_memory.Mine.Revision != _written) Soon();
        if (changed) Merged?.Invoke();
    }

    /// <summary>What changed here since the last round becomes this PC's contribution.</summary>
    void Capture()
    {
        var m = _memory!;
        var now = Progress.Take(_s, m.Known);
        bool changed = false;
        foreach (var (key, n) in now.Counts)
        {
            long more = n - m.Known.Counts.GetValueOrDefault(key);
            if (more == 0 || (more < 0 && !Progress.MayDrop(key))) continue;
            Add(m.Mine, key, more);
            changed = true;
        }
        Dictionary<string, long>? times = null;
        foreach (var (key, v) in now.Values)
        {
            if (m.Known.Values.GetValueOrDefault(key) == v) continue;
            times ??= DeviceDoc.Merge(m.Others.Values.Append(m.Mine)).Times;
            // Always after what it replaces, even if the other PC's clock is ahead.
            m.Mine.Values[key] = new Stamped(v, Progress.IsStartLevel(key) ? 0 : Math.Max(Clock.UtcNow.Ticks, times.GetValueOrDefault(key) + 1));
            changed = true;
        }
        if (!changed) return;
        Prune(m.Mine);
        m.Mine.Revision++;
        m.Known = now;
        Save();
    }

    static void Add(DeviceDoc doc, string key, long more)
    {
        long sum = doc.Counts.GetValueOrDefault(key) + more;
        if (sum == 0) doc.Counts.Remove(key); else doc.Counts[key] = sum;
    }

    static void Prune(DeviceDoc doc)
    {
        long old = Clock.UtcNow.AddDays(-Progress.KeepDays).Ticks;
        foreach (var key in doc.Counts.Keys.Where(Progress.TooOld).ToList()) doc.Counts.Remove(key);
        foreach (var key in doc.Values.Where(v => Progress.TooOld(v.Key) || (v.Value.V is null && v.Value.T < old)).Select(v => v.Key).ToList()) doc.Values.Remove(key);
    }

    /// <summary>
    /// This PC's first round: its own progress joins what the others have. History adds up, except what is plainly a
    /// copy (you copied the files by hand before): that counts once. Levels: the one further along.
    /// </summary>
    void Join(List<DeviceDoc> others)
    {
        Backup();
        var latest = others.GroupBy(d => d.Id).Select(g => g.MaxBy(d => d.Revision)!).ToList();
        var m = new Memory { Mine = New(), Others = latest.ToDictionary(d => d.Id) };
        var (merged, times) = DeviceDoc.Merge(latest);
        var here = Progress.Take(_s, new Snapshot());
        bool wasSynced = _s.State.SyncStamp.Length > 0 && latest.Count > 0;   // these settings already hold merged progress

        static Dictionary<string, Dictionary<string, long>> Days(Snapshot p) =>
            p.Counts.Where(c => c.Value != 0).GroupBy(c => c.Key[..10]).ToDictionary(g => g.Key, g => g.ToDictionary(c => c.Key, c => c.Value));
        var theirs = latest.Select(d => Days(DeviceDoc.Merge([d]).Progress)).Append(Days(merged)).ToList();
        foreach (var (date, counts) in Days(here))
        {
            bool copy = theirs.Any(t => t.TryGetValue(date, out var day) && day.Count == counts.Count && counts.All(c => day.GetValueOrDefault(c.Key) == c.Value));
            if (copy) continue;
            foreach (var (key, n) in counts)
            {
                long mine = wasSynced ? n - merged.Counts.GetValueOrDefault(key) : n;
                if (mine > 0) m.Mine.Counts[key] = mine;
            }
        }
        foreach (var (key, v) in here.Values)
            m.Mine.Values[key] = new Stamped(v, key.StartsWith("Evening|") ? 0 : times.GetValueOrDefault(key));
        m.Mine.Revision = 1;
        _memory = m;
        Crash.Note($"sync: connected with {latest.Count} other PC(s)");
    }

    DeviceDoc New() => new() { Id = Guid.NewGuid().ToString("N")[..12], Machine = _machine };

    // ---------- what this PC remembers ----------

    void Remember()
    {
        if (_file is null || !File.Exists(_file)) return;
        try { _memory = JsonSerializer.Deserialize<Memory>(File.ReadAllText(_file)); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { Crash.Note($"sync.json: {e.Message}"); }
        if (_memory is null) return;
        if (_memory.Mine.Machine != _machine)
        {
            // The files were copied from another PC (or this one was renamed): that part stays the other's, this PC starts its own.
            _memory.Others[_memory.Mine.Id] = _memory.Mine;
            _memory.Mine = New();
        }
        if (_memory.Stamp != _s.State.SyncStamp) _memory.Known = Progress.Take(_s, _memory.Known);
    }

    /// <summary>sync.json first, the settings (with the same stamp) last: see the class summary.</summary>
    void Save()
    {
        _memory!.Stamp = Guid.NewGuid().ToString("N");
        if (_file is not null)
            try { Files.Write(_file, JsonSerializer.Serialize(_memory)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Crash.Note($"sync.json: {e.Message}"); return; }
        _s.State.SyncStamp = _memory.Stamp;
        History.Save(force: true);
        _s.Save();
    }

    /// <summary>Your progress as it was before the first merge, next to the real files.</summary>
    static void Backup()
    {
        if (Settings.DisableSaving) return;
        foreach (var name in new[] { "settings.json", "history.json" })
            try
            {
                string from = Path.Combine(Settings.Folder, name);
                if (File.Exists(from)) File.Copy(from, from + ".before-sync.bak", overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Crash.Note($"backup before sync: {e.Message}"); }
    }
}

internal static class Files
{
    /// <summary>All or nothing: a crash halfway leaves the old file.</summary>
    public static void Write(string path, string text)
    {
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
