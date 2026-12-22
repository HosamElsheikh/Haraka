namespace Haraka.Tests;

/// <summary>Two simulated PCs sharing one folder: their own settings, history and sync.json, the real encrypted files between them.</summary>
public sealed class SyncTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"haraka-sync-{Guid.NewGuid():N}");
    readonly FakeClock _clock = new(new DateTime(2030, 3, 4, 12, 0, 0));
    readonly IDisposable _use;
    const string Today = "2030-03-04", Password = "correct horse";

    public SyncTests() { Directory.CreateDirectory(_dir); _use = Clock.Use(_clock); }

    public void Dispose()
    {
        _use.Dispose();
        History.UseForTests(new());
        Directory.Delete(_dir, recursive: true);
    }

    sealed class Pc
    {
        public Settings S = new();
        public List<DayRecord> Days = new();
        public SyncCoach Sync = null!;
        public required string Name, File;
        public void Start() { History.UseForTests(Days); Sync = new SyncCoach(S, File, Name, on: true); }
        public void Round() { History.UseForTests(Days); Sync.Now(); }
        public DayRecord Day(string date = Today) { History.UseForTests(Days); return History.Record(date); }
        public void Drink(int ml)
        {
            if (S.State.WaterDate != Today) { S.State.WaterDate = Today; S.State.WaterMl = 0; }
            S.State.WaterMl += ml;
        }
        public string Task(int i) => S.Evening.Tasks[i].Text;
    }

    string Shared => Path.Combine(_dir, "Haraka");

    Pc New(string name, string password = Password, Action<Pc>? before = null)
    {
        var pc = new Pc { Name = name, File = Path.Combine(_dir, name + ".json") };
        pc.S.App.SyncFolder = Shared;
        Assert.True(SyncCoach.SetPassword(pc.S, password));
        before?.Invoke(pc);
        pc.Start();
        return pc;
    }

    void Rounds(params Pc[] pcs)
    {
        for (int i = 0; i < 2; i++) foreach (var pc in pcs) { _clock.Advance(TimeSpan.FromMinutes(1)); pc.Round(); }
    }

    [Fact]
    public void Counts_from_both_PCs_add_up_and_stay_put()
    {
        Pc a = New("WORK", before: p => p.Drink(500)), b = New("HOME", before: p => { p.Drink(250); p.Day("2030-03-01").Breaks = 3; });
        Rounds(a, b);
        a.Drink(250); a.Day().Breaks++; b.Day().Breaks += 2; b.Day().Workout = true;
        Rounds(a, b);
        Rounds(a, b);   // nothing new: nothing is counted twice

        foreach (var pc in new[] { a, b })
        {
            Assert.Equal(1000, pc.S.State.WaterMl);
            Assert.Equal(1000, pc.Day().WaterMl);
            Assert.Equal(3, pc.Day().Breaks);
            Assert.Equal(3, pc.S.State.BreaksToday);
            Assert.True(pc.Day().Workout);
            Assert.Equal(3, pc.Day("2030-03-01").Breaks);
            Assert.Equal(SyncStatus.Ok, pc.Sync.Status);
        }
        Assert.Equal(new[] { "HOME" }, a.Sync.Others);
    }

    [Fact]
    public void A_new_PC_gets_everything_and_takes_nothing_away()
    {
        var a = New("WORK", before: p =>
        {
            p.S.Training.Progress["push"] = new LadderState { Level = 4, Dose = 1 };
            p.S.State.QuranPage = 120;
            p.S.State.AzkarMorningDate = Today;
            p.S.Evening.Age = 30;
            p.S.Evening.Enabled = true;
        });
        a.Round();
        _clock.Advance(TimeSpan.FromMinutes(5));
        var b = New("HOME", before: p => { p.S.Evening.Enabled = false; p.S.Training.Office = true; });
        Rounds(b, a);
        Assert.Equal(4, b.S.Training.Progress["push"].Level);
        Assert.Equal(120, b.S.State.QuranPage);
        Assert.Equal(Today, b.S.State.AzkarMorningDate);
        Assert.Equal(30, b.S.Evening.Age);
        Assert.False(b.S.Evening.Enabled);   // belongs to the PC
        Assert.Equal(4, a.S.Training.Progress["push"].Level);
        Assert.Equal(120, a.S.State.QuranPage);
        Assert.False(a.S.Training.Office);
    }

    [Fact]
    public void Joining_keeps_the_level_further_along_even_if_the_other_was_used_later()
    {
        var a = New("WORK", before: p => p.S.Training.Progress["push"] = new LadderState { Level = 1 });
        a.Round();
        a.S.Training.Progress["push"] = new LadderState { Level = 2 };
        a.Round();
        var b = New("HOME", before: p => p.S.Training.Progress["push"] = new LadderState { Level = 5 });
        Rounds(b, a);
        Assert.Equal(5, a.S.Training.Progress["push"].Level);
        Assert.Equal(5, b.S.Training.Progress["push"].Level);
    }

    [Fact]
    public void The_latest_change_wins_also_downwards_and_back_to_the_default()
    {
        Pc a = New("WORK", before: p => p.S.Training.Progress["push"] = new LadderState { Level = 5 }), b = New("HOME");
        Rounds(a, b);
        b.S.Training.Progress["push"].Level = 3;
        b.S.State.RestDate = Today;
        Rounds(b, a);
        Assert.Equal(3, a.S.Training.Progress["push"].Level);
        Assert.Equal(Today, a.S.State.RestDate);
        a.S.State.RestDate = "";
        Rounds(a, b);
        Assert.Equal("", b.S.State.RestDate);
    }

    [Fact]
    public void Tasks_and_food_can_be_added_ticked_and_removed_from_either_PC()
    {
        Pc a = New("WORK"), b = New("HOME");
        a.S.Evening.Tasks.Add(new TaskItem { Text = "Milk", Added = Today });
        b.S.Evening.Tasks.Add(new TaskItem { Text = "Milk", Added = Today });   // the same thing on both: once
        b.S.Evening.Tasks.Add(new TaskItem { Text = "Eggs", Added = Today });
        a.Day().Food.Add(new FoodEntry { Name = "Rice", Kcal = 300, At = "13:00" });
        b.Day().Food.Add(new FoodEntry { Name = "Tea", Kcal = 40, At = "09:00" });
        Rounds(a, b);
        Rounds(a, b);
        Assert.Equal(new[] { "Eggs", "Milk" }, a.S.Evening.Tasks.Select(t => t.Text).Order());
        Assert.Equal(new[] { "Eggs", "Milk" }, b.S.Evening.Tasks.Select(t => t.Text).Order());
        Assert.Equal(new[] { "Tea", "Rice" }, a.Day().Food.Select(f => f.Name));
        Assert.Equal(new[] { "Tea", "Rice" }, b.Day().Food.Select(f => f.Name));

        a.S.Evening.Tasks.RemoveAll(t => t.Text == "Milk");
        b.S.Evening.Tasks.Find(t => t.Text == "Eggs")!.Done = Today;
        b.Day().Food.RemoveAll(f => f.Name == "Rice");   // eaten on the other PC's list
        Rounds(a, b);
        Rounds(a, b);
        foreach (var pc in new[] { a, b })
        {
            Assert.Equal("Eggs", Assert.Single(pc.S.Evening.Tasks).Text);
            Assert.Equal(Today, pc.S.Evening.Tasks[0].Done);
            Assert.Equal("Tea", Assert.Single(pc.Day().Food).Name);
        }
    }

    [Fact]
    public void Files_copied_by_hand_before_the_first_sync_count_once()
    {
        void Same(Pc p) { var d = p.Day("2030-03-01"); d.Breaks = 6; d.WaterMl = 1800; d.Workout = true; }
        Pc a = New("WORK", before: Same), b = New("HOME", before: Same);
        Rounds(a, b);
        Assert.Equal(6, a.Day("2030-03-01").Breaks);
        Assert.Equal(1800, b.Day("2030-03-01").WaterMl);
    }

    [Fact]
    public void Settings_older_than_the_last_sync_are_brought_up_to_date_not_counted_as_changes()
    {
        Pc a = New("WORK"), b = New("HOME");
        a.S.Training.Progress["push"] = new LadderState { Level = 2 };
        Rounds(a, b);
        // HOME's settings and history from before a crash: an older stamp, older numbers.
        b.S.Training.Progress["push"].Level = 1;
        b.S.State.SyncStamp = "older";
        b.Day().Breaks = 0;
        a.Day().Breaks = 4;
        b.Start();
        Rounds(b, a);
        Rounds(b, a);
        foreach (var pc in new[] { a, b })
        {
            Assert.Equal(2, pc.S.Training.Progress["push"].Level);
            Assert.Equal(4, pc.Day().Breaks);
        }
    }

    [Fact]
    public void A_restart_and_a_missing_cloud_file_change_nothing()
    {
        Pc a = New("WORK", before: p => p.Drink(500)), b = New("HOME", before: p => p.Drink(250));
        Rounds(a, b);
        foreach (var f in Directory.GetFiles(Shared)) File.Delete(f);
        a.Start();
        Rounds(a, b);
        Rounds(a, b);
        Assert.Equal(750, a.S.State.WaterMl);
        Assert.Equal(750, b.S.State.WaterMl);
        Assert.Equal(2, Directory.GetFiles(Shared).Length);   // written again
    }

    [Fact]
    public void Another_password_joins_nothing_and_writes_nothing_until_it_is_fixed()
    {
        var a = New("WORK", before: p => p.Drink(500));
        a.Round();
        var b = New("HOME", "wrong password", p => p.Drink(250));
        b.Round();
        Assert.Equal(SyncStatus.WrongPassword, b.Sync.Status);
        Assert.Equal(250, b.S.State.WaterMl);
        Assert.Single(Directory.GetFiles(Shared));

        SyncCoach.SetPassword(b.S, Password);
        Rounds(b, a);
        Assert.Equal(SyncStatus.Ok, b.Sync.Status);
        Assert.Equal(750, a.S.State.WaterMl);
    }

    [Fact]
    public void The_files_give_nothing_away_without_the_password()
    {
        var a = New("WORK", before: p => p.S.Evening.Tasks.Add(new TaskItem { Text = "Milk", Added = Today }));
        a.Round();
        var file = Assert.Single(Directory.GetFiles(Shared));
        Assert.DoesNotContain("WORK", Path.GetFileName(file));
        var bytes = File.ReadAllBytes(file);
        Assert.DoesNotContain("Milk", System.Text.Encoding.UTF8.GetString(bytes));
        Assert.Throws<System.Security.Cryptography.AuthenticationTagMismatchException>(() => SyncCrypto.Open(bytes, "something else"));
        Assert.Equal("WORK", SyncCrypto.Open(bytes, Password)!.Machine);
        Assert.Null(SyncCrypto.Open(bytes[..20], Password));   // half arrived

        Assert.DoesNotContain(Password, a.S.App.SyncSecret);
        Assert.Equal(Password, SyncCrypto.Unprotect(a.S.App.SyncSecret));
        Assert.DoesNotContain("Sync", a.S.Export());
        Assert.False(SyncCoach.SetPassword(a.S, "short"));
    }

    [Fact]
    public void The_once_a_second_tick_syncs_in_the_background_but_never_under_an_open_break()
    {
        var a = New("WORK", before: p => p.Drink(500));
        a.Round();
        var b = New("HOME");
        History.UseForTests(b.Days);
        void Ticks(bool busy, Func<bool> until)
        {
            for (int i = 0; i < 300 && !until(); i++) { b.Sync.Tick(busy); Thread.Sleep(10); }
        }
        Ticks(busy: true, () => false);
        Assert.Equal(0, b.Day().WaterMl);
        Ticks(busy: false, () => b.Sync.Status == SyncStatus.Ok);
        Assert.Equal(500, b.Day().WaterMl);

        b.Day().Breaks = 1;
        b.Sync.Close();   // exit: it still goes out
        a.Round();
        Assert.Equal(1, a.Day().Breaks);
    }

    [Fact]
    public void Off_without_a_folder_and_waiting_without_a_password()
    {
        var a = New("WORK");
        a.S.App.SyncFolder = "";
        a.Round();
        Assert.Equal(SyncStatus.Off, a.Sync.Status);
        a.S.App.SyncFolder = Shared;
        a.S.App.SyncSecret = "";
        a.Round();
        Assert.Equal(SyncStatus.NeedsPassword, a.Sync.Status);
        Assert.False(Directory.Exists(Shared));
        SyncCoach.SetPassword(a.S, Password);
        a.S.App.SyncFolder = Path.Combine(_dir, "gone", "Haraka");
        a.Round();
        Assert.Equal(SyncStatus.NoFolder, a.Sync.Status);
    }
}
