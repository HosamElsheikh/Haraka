namespace Haraka;

internal static class Program
{
    /// <summary>This copy was started by the crash handler.</summary>
    internal static bool Restarted;
    /// <summary>This copy was just installed by the updater.</summary>
    internal static bool Updated;
    /// <summary>This copy came back because the version after it kept crashing (that version), or null.</summary>
    internal static string? RolledBack;

    [STAThread]
    static void Main(string[] args)
    {
        // Haraka.exe --lang ar <any switch below>  → runs that switch with the interface in Arabic (or "en").
        if (args.Length >= 2 && args[0] == "--lang")
        {
            L.Forced = args[1];
            L.Init(args[1]);
            args = args[2..];
        }

        // Haraka.exe --preview <folder> [name filter]  → renders exercises to PNG contact sheets (handy when adding exercises).
        if (args.Length >= 2 && args[0] == "--preview")
        {
            Preview.Render(args[1], args.Length >= 3 ? args[2] : null);
            return;
        }
        // Haraka.exe --plan out.txt  → lists what each kind of break contains for the next few rounds.
        if (args.Length >= 2 && args[0] == "--plan")
        {
            // Optional 3rd arg: equipment flags as an int (Gear), e.g. 1 = band, 3 = band + pull-up bar.
            var probe = new Settings { Training = { Gear = args.Length >= 3 && int.TryParse(args[2], out var gearBits) ? (Gear)gearBits : Gear.None } };
            var lines = new List<string> { $"Equipment: {GearInfo.Describe(probe.Training.Gear)}" };
            var missing = Ladders.All.SelectMany(l => l.StepNames).Where(n => Ladders.Find(n) is null).ToList();
            if (missing.Count > 0) lines.Add("MISSING exercises: " + string.Join(", ", missing));
            foreach (var kind in Enum.GetValues<BreakKind>())
                for (int r = 0; r < 4; r++)
                {
                    var plan = Planner.Plan(r, kind, probe);
                    int secs = plan.Sum(p => p.Duration + p.Prep + (p.Ex.TwoSided ? BreakForm.SwitchSeconds : 0));
                    lines.Add($"{kind,-9} round {r}: {secs / 60}:{secs % 60:00}  " + string.Join(" → ", plan.Select(p =>
                        $"{p.Ex.Name} {p.Duration}s" + (p.Ladder is null ? "" : $" [{p.Ladder.Id} {p.Level + 1}/{p.LevelCount}{(p.Rate ? "" : " warm-up")}]"))));
                }
            File.WriteAllLines(args[1], lines);
            return;
        }
        // Haraka.exe --water-preview <folder>  → renders the water reminder card; --water-sound <file.wav> saves its sound.
        if (args.Length >= 2 && args[0] == "--water-preview")
        {
            WaterToast.RenderPreview(args[1]);
            return;
        }
        if (args.Length >= 2 && args[0] == "--water-sound")
        {
            File.WriteAllBytes(args[1], Sounds.WaterWav());
            return;
        }
        // Haraka.exe --toast-preview <folder>  → renders the prayer / azkar / stand-up cards; --azkar-preview <folder> the azkar reader.
        // Haraka.exe --settings-preview <folder>  → a PNG of every settings page and setup step (nothing is saved).
        if (args.Length >= 2 && args[0] == "--settings-preview")
        {
            ApplicationConfiguration.Initialize();
            SettingsForm.RenderPreview(args[1]);
            return;
        }
        // Haraka.exe --planner-preview <folder>  → a PNG of every page of the after-work planner (nothing is saved).
        if (args.Length >= 2 && args[0] == "--planner-preview")
        {
            ApplicationConfiguration.Initialize();
            PlannerForm.RenderPreview(args[1]);
            return;
        }
        if (args.Length >= 2 && args[0] == "--toast-preview")
        {
            InfoToast.RenderPreview(args[1]);
            return;
        }
        if (args.Length >= 2 && args[0] == "--azkar-preview")
        {
            AzkarForm.RenderPreview(args[1]);
            return;
        }
        // Haraka.exe --prayer-times <file> [lat lon [method]]  → prints today's prayer times (default: Cairo, Egyptian method).
        if (args.Length >= 2 && args[0] == "--prayer-times")
        {
            double lat = args.Length >= 4 ? double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 30.0444;
            double lon = args.Length >= 4 ? double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture) : 31.2357;
            var method = PrayerTimes.Find(args.Length >= 5 ? args[4] : "Egyptian");
            var now = DateTime.Now;
            var d = PrayerTimes.Compute(now, lat, lon, TimeZoneInfo.Local.GetUtcOffset(now), method);
            File.WriteAllLines(args[1], new[]
            {
                $"{now:yyyy-MM-dd} lat {lat} lon {lon} method {method.Name} utc{TimeZoneInfo.Local.GetUtcOffset(now)}",
                $"Fajr {d.Fajr:HH:mm}  Sunrise {d.Sunrise:HH:mm}  Dhuhr {d.Dhuhr:HH:mm}  Asr {d.Asr:HH:mm}  Maghrib {d.Maghrib:HH:mm}  Isha {d.Isha:HH:mm}",
            });
            return;
        }
        // Haraka.exe --smoke <file>  → builds the tray app off to the side (never saving), runs it briefly and lists every menu.
        if (args.Length >= 2 && args[0] == "--smoke")
        {
            Settings.DisableSaving = true;
            ApplicationConfiguration.Initialize();
            var app = new TrayApp();
            try { File.WriteAllLines(args[1], app.Smoke()); }
            finally { app.ExitThread(); }
            return;
        }
        // Haraka.exe --settings-upgrade <in.json> <out.json>  → reads a settings file of any version, writes it upgraded (input untouched).
        if (args.Length >= 3 && args[0] == "--settings-upgrade")
        {
            var upgraded = Settings.Parse(File.ReadAllText(args[1]), out _);
            File.WriteAllText(args[2], System.Text.Json.JsonSerializer.Serialize(upgraded, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            return;
        }
        // Haraka.exe --athan-check <file>  → opens your athan recording (without playing it) and reports its length and volume control.
        if (args.Length >= 2 && args[0] == "--athan-check")
        {
            Settings.DisableSaving = true;
            File.WriteAllText(args[1], AthanPlayer.Check(Settings.Load()));
            return;
        }
        // Haraka.exe --meeting-check <file>  → writes whether a Teams meeting is detected right now (run it while you're in one to check).
        if (args.Length >= 2 && args[0] == "--meeting-check")
        {
            Settings.DisableSaving = true;
            File.WriteAllText(args[1], Meetings.Check(anyApp: Settings.Load().Detect.CallApps != "Teams"));
            return;
        }
        // Haraka.exe --share-check <file>  → writes whether presenting / screen sharing is detected, and the visible window titles.
        if (args.Length >= 2 && args[0] == "--share-check")
        {
            File.WriteAllText(args[1], Presence.Check());
            return;
        }
        if (args.Length >= 2 && args[0] == "--break-preview")
        {
            var kind = args.Length >= 3 && Enum.TryParse<BreakKind>(args[2], true, out var k) ? k : BreakKind.Finisher;
            BreakForm.RenderPreview(args[1], kind);
            return;
        }
        // Haraka.exe --make-icon app.ico  → regenerates the exe/taskbar icon from the tray icon drawing.
        if (args.Length >= 2 && args[0] == "--make-icon")
        {
            AppIcon.SaveIco(args[1]);
            return;
        }
        // Haraka.exe --tray-icons <folder>  → saves the three tray icons as PNGs at 16, 24, 32 and 64 px.
        if (args.Length >= 2 && args[0] == "--tray-icons")
        {
            Directory.CreateDirectory(args[1]);
            foreach (var kind in Enum.GetValues<AppIcon.Kind>())
                foreach (int size in new[] { 16, 24, 32, 64 })
                {
                    using var bmp = AppIcon.Render(size, kind);
                    bmp.Save(Path.Combine(args[1], $"icon-{kind}-{size}.png"));
                }
            return;
        }

        // Only one instance (it starts with Windows, so a second manual launch should do nothing).
        // Haraka.exe --after <pid>: started by a restart (e.g. a language change); wait for the old copy to exit first.
        if (args.Length >= 2 && args[0] == "--after" && int.TryParse(args[1], out int oldPid))
        {
            // First thing: tell the copy that started us (an update) that this one runs, so it doesn't roll back.
            if (EventWaitHandle.TryOpenExisting(Updater.AliveEvent(oldPid), out var alive)) using (alive) alive.Set();
            try { using var old = System.Diagnostics.Process.GetProcessById(oldPid); old.WaitForExit(10_000); }
            catch (ArgumentException) { /* already gone */ }
        }

        // "--restarted": started again after a crash (see Crash.cs); the tray app says so once it's up.
        Restarted = args.Contains("--restarted");
        Updated = args.Contains("--updated");   // started by the updater (see Updater.cs)
        RolledBack = Arg(args, "--rolledback");
        bool crashTest = args.Contains("--crash-test");
        TestUpdate = Arg(args, "--test-update");
        TestUpdateCrash = TestUpdate is not null && Arg(args, TestUpdate) == "crash";

        // Started as Haraka.new.exe (an update) or Haraka.old.exe (a rollback): become Haraka.exe, start that and leave.
        if (Environment.ProcessPath is string me
            && Updater.Promote(me, Updater.InstallDir, Updater.Current, Arg(args, "--from"), RolledBack, DateTime.UtcNow) is string installed)
        {
            var pass = RolledBack is string bad ? $"--rolledback {bad}" : "--updated";
            try
            {
                System.Diagnostics.Process.Start(installed, $"--after {Environment.ProcessId} {pass}{(crashTest ? " --crash-test" : "")}");
                return;
            }
            catch (Exception e) { Crash.Note($"couldn't start {installed}: {e.Message} (carrying on from {me})"); }
        }

        // Only one copy runs. A copy started by another one (update, rollback, restart) waits for it to let go.
        using var mutex = new Mutex(false, @"Local\Haraka-Reminder-SingleInstance");
        bool owned;
        try { owned = mutex.WaitOne(args.Contains("--after") ? TimeSpan.FromSeconds(30) : TimeSpan.Zero); }
        catch (AbandonedMutexException) { owned = true; }   // the copy before ended without letting go: it's ours now
        if (!owned)
        {
            Crash.Note($"not started: already running ({Environment.ProcessPath})");
            if (!args.Contains("--after")) ShowSignal.Ring();   // opened from Search / Start: show the running copy's settings
            return;
        }
        Crash.Note($"started {Updater.Current}{(Restarted ? " after a crash" : Updated ? " (updated)" : RolledBack is not null ? " (rolled back)" : args.Contains("--after") ? " (restart)" : "")}: {Environment.ProcessPath}");

        Crash.Install();
        ApplicationConfiguration.Initialize();
        var tray = new TrayApp();
        // Haraka.exe --crash-test  → starts normally, then crashes on purpose after 5 s (checks the log and the restart).
        if (args.Contains("--crash-test"))
        {
            var t = new System.Windows.Forms.Timer { Interval = 5000 };
            t.Tick += (_, _) => { t.Stop(); throw new InvalidOperationException("Crash test (--crash-test): not a real problem"); };
            t.Start();
        }
        try { Application.Run(tray); }
        finally { try { mutex.ReleaseMutex(); } catch { } }
    }

    /// <summary>Haraka.exe --test-update &lt;exe&gt; [crash]: see <see cref="Updater.Stage"/>.</summary>
    internal static string? TestUpdate;
    internal static bool TestUpdateCrash;

    static string? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

internal static class Preview
{
    public static void Render(string dir, string? filter = null)
    {
        Directory.CreateDirectory(dir);
        const int cw = 260, ch = 180, cols = 6, labelH = 22;
        var bg = Color.FromArgb(24, 27, 38);
        var accent = Color.FromArgb(79, 209, 165);
        using var font = new Font("Segoe UI", 12, GraphicsUnit.Pixel);
        foreach (var ex in Exercises.Catalog.Where(e => filter is null || e.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            // Sample frames across the exercise (for two-sided ones, both sides).
            var times = Enumerable.Range(0, cols).Select(i => ex.Seconds * (i + 0.5f) / cols * (ex.TwoSided ? 1f : 0.35f)).ToArray();
            using var bmp = new Bitmap(cw * cols, ch + labelH);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(bg);
                TextRenderer.DrawText(g, $"{ex.Name}  ({ex.Category}, {ex.Seconds}s{(ex.TwoSided ? ", two-sided" : "")})",
                    font, new Point(6, 3), Color.White);
                for (int i = 0; i < cols; i++)
                {
                    var area = new RectangleF(i * cw, labelH, cw, ch);
                    ex.Draw(g, area, times[i], accent);
                    TextRenderer.DrawText(g, $"t={times[i]:0.0}", font, new Point(i * cw + 4, labelH + 2), Color.Gray);
                    using var sep = new Pen(Color.FromArgb(60, 60, 70));
                    g.DrawLine(sep, i * cw, labelH, i * cw, ch + labelH);
                }
            }
            var name = new string(ex.Name.Where(char.IsLetterOrDigit).ToArray());
            bmp.Save(Path.Combine(dir, $"{name}.png"));
        }
    }
}
