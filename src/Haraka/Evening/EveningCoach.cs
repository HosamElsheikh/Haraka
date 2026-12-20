namespace Haraka;

/// <summary>
/// After work: plans the evening (<see cref="EveningPlan"/>), keeps your lists, counts what you eat against what you
/// burn, and times your study. Its cards are few and short: "Tonight" once work ends, then one as each part of the
/// evening starts (the gym, study, the shop, family time), a heads-up an hour before football, and "League time's up"
/// when the games block ends (after the game you're in, never during it). All of them through the arbiter, so they
/// never land on a call, a game or a presentation, and all go away by themselves.
/// </summary>
public sealed class EveningCoach : IFeature
{
    const string CardKey = "evening";
    static readonly TimeSpan StudySession = TimeSpan.FromMinutes(50);

    readonly IEveningSettings _s;
    readonly Attention _attention;
    readonly Func<DateTime, PrayerDay?> _times;
    readonly HashSet<string> _announced = new();
    string _announcedDay = "", _cleanedDay = "";
    DateTime _studyAskAt = DateTime.MaxValue;
    (string Key, DayPlan Plan)? _cache;
    int _version;

    /// <param name="times">Prayer times for any day (null while your location is unknown).</param>
    public EveningCoach(IEveningSettings s, Attention attention, Func<DateTime, PrayerDay?> times)
    {
        _s = s;
        _attention = attention;
        _times = times;
    }

    public bool Enabled => _s.Evening.Enabled;

    /// <summary>A page of the planner should open ("tonight", "week", "lists", "food", "me").</summary>
    public event Action<string>? OpenRequested;

    /// <summary>The plan, lists, study or food changed (the planner window and the status line follow).</summary>
    public event Action? Changed;

    /// <summary>Something the plan depends on changed (your week, your lists): plan again.</summary>
    public void Replan() { _version++; Changed?.Invoke(); }

    public int ShopItems => _s.Evening.Tasks.Count(t => t.List == "Shop" && t.Done.Length == 0);

    public DayPlan Plan(DateTime day)
    {
        day = day.Date;
        string key = $"{day:yyyy-MM-dd}|{_version}|{ShopItems}";
        if (_cache is { } c && c.Key == key) return c.Plan;
        var plan = EveningPlan.Build(new PlanInput(day, WorkWeek.IsWorkday(_s, day), WorkWeek.IsWorkday(_s, day.AddDays(1)),
            _s.Workday.EndMinutes, _s.Faith.BedtimeMinutes, _times(day), _s.Evening, ShopItems));
        if (day == Clock.Now.Date) _cache = (key, plan);
        return plan;
    }

    public DayPlan Today => Plan(Clock.Now);

    public EnergyDay Energy() => Nutrition.Day(_s.Evening, History.Today(), Today);

    // ---------- study timer ----------

    public DateTime? StudyingSince { get; private set; }

    public TimeSpan Studied => StudyingSince is DateTime t ? Clock.Now - t : TimeSpan.Zero;

    public void StartStudy()
    {
        if (StudyingSince is not null) return;
        StudyingSince = Clock.Now;
        _studyAskAt = Clock.Now + StudySession;
        Changed?.Invoke();
    }

    /// <summary>Stops the timer and adds the minutes to today.</summary>
    public void StopStudy()
    {
        if (StudyingSince is not DateTime since) return;
        int minutes = (int)Math.Round((Clock.Now - since).TotalMinutes);
        StudyingSince = null;
        _studyAskAt = DateTime.MaxValue;
        if (minutes > 0)
        {
            History.Today().StudyMinutes += minutes;
            History.Save(force: true);
        }
        Changed?.Invoke();
    }

    // ---------- lists and food ----------

    public void AddTask(string text, string list)
    {
        text = text.Trim();
        if (text.Length == 0) return;
        _s.Evening.Tasks.Add(new TaskItem { Text = text, List = list, Added = Clock.Today });
        _s.Save();
        Replan();
    }

    public void Toggle(TaskItem t)
    {
        t.Done = t.Done.Length == 0 ? Clock.Today : "";
        _s.Save();
        Replan();
    }

    public void Remove(TaskItem t)
    {
        _s.Evening.Tasks.Remove(t);
        _s.Save();
        Replan();
    }

    public void Eat(string name, int kcal, int protein)
    {
        if (kcal <= 0 && protein <= 0) return;
        History.Today().Food.Add(new FoodEntry { Name = name.Trim(), Kcal = Math.Max(0, kcal), Protein = Math.Max(0, protein), At = Clock.Now.ToString("HH:mm") });
        History.Save(force: true);
        Changed?.Invoke();
    }

    public void Uneat(FoodEntry f)
    {
        History.Today().Food.Remove(f);
        History.Save(force: true);
        Changed?.Invoke();
    }

    public void Weigh(double kg)
    {
        if (kg < 30 || kg > 300) return;
        History.Today().WeightKg = kg;
        History.Save(force: true);
        _s.Evening.WeightKg = kg;
        _s.Save();
        Changed?.Invoke();
    }

    /// <summary>"done" or "skipped" for today's gym or football.</summary>
    public void Mark(BlockKind kind, string answer)
    {
        var rec = History.Today();
        if (kind == BlockKind.Gym) rec.Gym = answer;
        else if (kind == BlockKind.Football) rec.Football = answer;
        History.Save(force: true);
        Changed?.Invoke();
    }

    // ---------- once a second ----------

    /// <summary>
    /// After work has begun: on a workday only once you've pressed "Done for today" (until then the planner's icon and
    /// cards stay out of your way); on a day off, all day.
    /// </summary>
    public bool AfterWork(Moment m) => Enabled && (!m.Workday || m.DayClosed);

    public void Tick(Moment m)
    {
        if (!Enabled) return;
        var now = m.Now;
        string today = Clock.Today;
        if (_cleanedDay != today) CleanUp(today);
        if (_announcedDay != today) { _announced.Clear(); _announcedDay = today; }
        if (_attention.Showing(CardKey)) return;

        // A long study session: suggest a break (you can keep going).
        if (StudyingSince is not null && now >= _studyAskAt)
        {
            Want(Priority.Nudge, $"study-break@{_studyAskAt:HHmm}", () => new InfoToast(InfoToast.Dawn, L.F("{0} of study", MenuHelpers.Span(Studied)),
                L.T("Good session. Stand up, drink water, rest your eyes for 10 minutes."), "",
                new[] { L.T("Stop for now"), L.T("Keep going") }, InfoToast.BookArt),
                a => { if (a == 0) StopStudy(); else _studyAskAt = Clock.Now.AddMinutes(25); });
            return;
        }

        if (!AfterWork(m)) return;
        var plan = Today;
        if (plan.Blocks.Count == 0) return;
        var windDown = plan.Blocks.FirstOrDefault(b => b.Kind == BlockKind.WindDown)?.From ?? now.Date.AddHours(22);

        // "Tonight": as soon as you say work is done (late morning on a day off).
        var start = plan.DayOff ? now.Date.AddHours(11) : now.Date;
        if (now >= start && now < windDown && !_announced.Contains("tonight"))
        {
            Want(Priority.Important, "tonight", () => TonightCard(plan), a => { if (a == 0) OpenRequested?.Invoke("tonight"); });
            return;
        }

        foreach (var b in plan.Blocks)
        {
            var (at, window) = b.Kind switch
            {
                BlockKind.Football => (b.From.AddHours(-1), TimeSpan.FromMinutes(45)),
                BlockKind.Games => (b.To, TimeSpan.FromHours(1)),                // after the game you're in
                BlockKind.Gym or BlockKind.Errands or BlockKind.Family => (b.From, TimeSpan.FromMinutes(20)),
                BlockKind.Study when StudyingSince is null => (b.From, TimeSpan.FromMinutes(20)),
                _ => (DateTime.MaxValue, TimeSpan.Zero),
            };
            if (now >= at && now - at < window && !_announced.Contains(b.Key))
            {
                BlockCard(b);
                return;
            }
            // After football: did you play? (it counts for today's calories)
            if (b.Kind == BlockKind.Football && now >= b.To.AddMinutes(10) && now < b.To.AddHours(2)
                && History.Today().Football == "" && !_announced.Contains("played"))
            {
                Want(Priority.Nudge, "played", () => new InfoToast(InfoToast.Dawn, L.T("Did you play football?"),
                    L.T("It counts for today's calories. Protein and water now, then rest."), "",
                    new[] { L.T("Played"), L.T("Didn't play") }, InfoToast.StandUpArt),
                    a => { if (a >= 0) Mark(BlockKind.Football, a == 0 ? "done" : "skipped"); });
                return;
            }
        }
    }

    InfoToast TonightCard(DayPlan plan)
    {
        var main = plan.Blocks.Where(b => b.Kind is BlockKind.Gym or BlockKind.Football or BlockKind.Errands or BlockKind.Study
                                          or BlockKind.Games or BlockKind.Family)
                              .GroupBy(b => b.Kind).Select(g => g.First()).Take(4)
                              .Select(b => $"{b.From:t} {b.Title}");
        string body = string.Join("  ·  ", main);
        var energy = Energy();
        if (energy.Target > 0) body += "\n" + L.F("Food: {0} of {1} kcal so far.", energy.Eaten.ToString("N0"), energy.Target.ToString("N0"));
        else body += "\n" + L.T("Add your age, height and weight for a calorie target.");
        return new InfoToast(InfoToast.Dawn, plan.DayOff ? L.F("Your day  ·  {0}", L.Day(plan.Day.DayOfWeek)) : L.F("Tonight  ·  {0}", L.Day(plan.Day.DayOfWeek)),
            body, "", new[] { L.T("Open plan"), L.T("OK") }, InfoToast.SunsetArt, height: 196);
    }

    void BlockCard(Block b)
    {
        switch (b.Kind)
        {
            case BlockKind.Football:
                Want(Priority.Important, b.Key, () => new InfoToast(InfoToast.Dawn, L.F("Football at {0}", b.From.ToString("t")),
                    L.T("Eat light now if you haven't, fill a bottle, pack your shoes and a towel."), "",
                    new[] { L.T("OK") }, InfoToast.StandUpArt), _ => { });
                break;
            case BlockKind.Gym:
                Want(Priority.Important, b.Key, () => new InfoToast(InfoToast.Dawn, L.T("Gym time"), b.Detail, "",
                    new[] { L.T("Going"), L.T("Skip today") }, InfoToast.StandUpArt, height: 214),
                    a => { if (a >= 0) Mark(BlockKind.Gym, a == 0 ? "done" : "skipped"); });
                break;
            case BlockKind.Study:
                Want(Priority.Important, b.Key, () => new InfoToast(InfoToast.Dawn, L.F("Study  ·  {0} min", (int)b.Length.TotalMinutes), b.Detail, "",
                    new[] { L.T("Start"), L.T("Later") }, InfoToast.BookArt),
                    a => { if (a == 0) StartStudy(); });
                break;
            case BlockKind.Errands:
                Want(Priority.Nudge, b.Key, () => new InfoToast(InfoToast.Dawn, L.T("Groceries"), b.Detail, "",
                    new[] { L.T("Open list"), L.T("Later") }, InfoToast.PlateArt),
                    a => { if (a == 0) OpenRequested?.Invoke("lists"); });
                break;
            case BlockKind.Family:
                Want(Priority.Nudge, b.Key, () => new InfoToast(InfoToast.Dawn, L.T("Family time"), b.Detail, "",
                    new[] { L.T("OK") }, InfoToast.Crescent), _ => { });
                break;
            case BlockKind.Games:
                Want(Priority.Nudge, b.Key, () => new InfoToast(InfoToast.Dawn, L.T("League time's up"),
                    L.T("Finish this game and stop there. Stretch, water, then wind down."), "",
                    new[] { L.T("Stopping") }, InfoToast.SunsetArt), _ => { });
                break;
        }
    }

    void Want(Priority p, string key, Func<InfoToast> create, Action<int> answered) => _attention.Want(new CardRequest
    {
        Key = CardKey,
        Priority = p,
        Create = create,
        Shown = card =>
        {
            _announced.Add(key);
            card.FormClosed += (_, _) => { if (!_attention.ClosingForBreak) answered(((InfoToast)card).Answer); };
        },
    });

    /// <summary>Ticked-off tasks go the day after (so you can still untick a mistake today).</summary>
    void CleanUp(string today)
    {
        _cleanedDay = today;
        if (_s.Evening.Tasks.RemoveAll(t => t.Done.Length > 0 && string.CompareOrdinal(t.Done, today) < 0) > 0) _s.Save();
    }

    // ---------- tray ----------

    /// <summary>"Next: Gym 5:00 PM" (or what's on now), for the icon's tooltip.</summary>
    public string? Status(Moment m)
    {
        if (!Enabled) return null;
        if (StudyingSince is not null) return L.F("Studying · {0}", MenuHelpers.Span(Studied));
        var plan = Today;
        var now = m.Now;
        var current = plan.At(now);
        var next = plan.Blocks.FirstOrDefault(b => b.From > now && b.Kind is not (BlockKind.Prayer or BlockKind.Free));
        if (current is not null && current.Kind != BlockKind.Free) return L.F("Now: {0} until {1}", current.Title, current.To.ToString("t"));
        return next is null ? null : L.F("Next: {0} {1}", next.Title, next.From.ToString("t"));
    }

    public void AddMenu(MenuBuilder menu)
    {
        var root = menu.Submenu("evening", L.T("After work"), MenuBuilder.Routine);
        var status = new ToolStripMenuItem { Enabled = false };
        var study = new ToolStripMenuItem("", null, (_, _) => { if (StudyingSince is null) StartStudy(); else StopStudy(); });
        root.DropDownItems.AddRange(new ToolStripItem[]
        {
            status,
            new ToolStripSeparator(),
            new ToolStripMenuItem(L.T("Tonight's plan…"), null, (_, _) => OpenRequested?.Invoke("tonight")),
            new ToolStripMenuItem(L.T("My week plan…"), null, (_, _) => OpenRequested?.Invoke("week")),
            new ToolStripMenuItem(L.T("Lists and shopping…"), null, (_, _) => OpenRequested?.Invoke("lists")),
            new ToolStripMenuItem(L.T("Food and calories…"), null, (_, _) => OpenRequested?.Invoke("food")),
            study,
            new ToolStripSeparator(),
            new ToolStripMenuItem(L.T("About me and my week…"), null, (_, _) => OpenRequested?.Invoke("me")),
        });
        root.DropDownOpening += (_, _) =>
        {
            status.Text = Status(new Moment(Clock.Now, TimeSpan.Zero, false, false, false, false, false, DateTime.MinValue, false, false, false,
                null, null, false, false)) ?? L.T("Nothing planned right now");
            study.Text = StudyingSince is null ? L.T("Start studying") : L.F("Stop studying ({0})", MenuHelpers.Span(Studied));
        };
    }

    public void Close() => StopStudy();
}
