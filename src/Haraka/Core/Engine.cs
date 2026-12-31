namespace Haraka;

/// <summary>
/// Haraka without its tray icons: the features, the arbiter, and the once-a-second loop that works out the shared
/// picture of "now" (<see cref="Moment"/>) from the clock and the system probe, lets every feature act on it, then lets
/// the arbiter decide what shows. The tray app wraps it in icons and menus; tests and the day simulator drive it
/// directly with a <see cref="FakeClock"/> and a <see cref="FakeProbe"/>.
/// </summary>
public sealed class Engine
{
    public Settings Settings { get; }
    public Attention Attention { get; }
    public CalendarFeed Calendar { get; }
    public BreakCoach Breaks { get; }
    public WaterCoach Water { get; }
    public PrayerCoach Prayer { get; }
    public AzkarCoach Azkar { get; }
    public FaithCoach Faith { get; }
    public DayCoach Day { get; }
    public GameCoach Games { get; }
    public EveningCoach Evening { get; }
    public SyncCoach Sync { get; }

    readonly ISystemProbe _probe;
    readonly IFeature[] _tickOrder;   // the order doesn't decide what shows (the arbiter does): it's who reacts first

    /// <summary>The picture of "now" from the last tick.</summary>
    public Moment? Last { get; private set; }

    /// <summary>
    /// Haraka starts with Windows: a card in the first seconds would come and go while the desktop is still loading,
    /// and then be asked again half an hour later, right when the first exercise break is due.
    /// </summary>
    internal static readonly TimeSpan SettleTime = TimeSpan.FromMinutes(2);
    readonly DateTime _startedUtc = Clock.UtcNow;

    /// <summary>"Pause for 1 hour" (UTC), or null.</summary>
    public DateTime? PausedUntil { get; private set; }

    /// <summary>Something the status line shows changed.</summary>
    public event Action? Changed;

    /// <param name="headless">Tests and the day simulator: windows never appear on screen and nothing goes online.</param>
    public Engine(Settings s, ISystemProbe probe, bool headless = false)
    {
        Settings = s;
        _probe = probe;
        History.Init(s);
        Attention = new Attention { Headless = headless };
        Calendar = new CalendarFeed(() => headless ? "" : s.Routine.CalendarUrl);
        Prayer = new PrayerCoach(s, Attention);
        Breaks = new BreakCoach(s, Attention, Calendar, Prayer.PrayerWithin);
        Water = new WaterCoach(s, Attention) { FetchWeather = !headless };
        Azkar = new AzkarCoach(s, Attention);
        Faith = new FaithCoach(s, Attention);
        Day = new DayCoach(s, Calendar, Attention, Breaks, Water, () => s.Breaks.Enabled);
        Games = new GameCoach(s, Attention, Breaks, Breaks, Azkar);
        Evening = new EveningCoach(s, Attention, day => s.Location.Place.Length == 0 ? null
            : PrayerTimes.Compute(day, s.Location.Lat, s.Location.Lon, TimeZoneInfo.Local.GetUtcOffset(day), Prayer.Method));
        Sync = new SyncCoach(s);
        _tickOrder = new IFeature[] { Water, Prayer, Azkar, Faith, Day, Games, Evening, Breaks };

        // What a finished break means for the others.
        Breaks.Ended += o =>
        {
            if (o.Kind == BreakKind.Finisher && o.Result == BreakResult.Completed) Water.AfterWorkout();
        };
        Breaks.Changed += OnChanged;
        Water.Changed += OnChanged;
        Prayer.Changed += OnChanged;
        Day.Changed += OnChanged;
        Games.Changed += OnChanged;
        Faith.Changed += OnChanged;
        Evening.Changed += OnChanged;
        Sync.Merged += Evening.Replan;   // (raises Changed too)
    }

    void OnChanged() => Changed?.Invoke();

    /// <summary>Once a second: the shared picture of "now", every feature acts on it, then the arbiter shows what it allows.</summary>
    public Moment Tick()
    {
        if (PausedUntil is DateTime until && Clock.UtcNow >= until) Resume();
        var m = Build();
        Last = m;
        Calendar.Tick();
        foreach (var f in _tickOrder) f.Tick(m);
        Sync.Tick(busy: Breaks.IsOpen || Attention.ExclusiveOpen);
        Attention.Tick(m);
        return m;
    }

    Moment Build()
    {
        var s = Settings;
        var now = Clock.Now;
        bool paused = PausedUntil != null;
        bool workday = WorkWeek.IsWorkday(s, now);
        bool closed = s.State.DayClosedDate == Clock.Today;
        bool ramadan = Ramadan.IsRamadan(now, s.Routine.RamadanMode);
        var prayers = Prayer.TodayTimes();
        var call = _probe.Call;
        bool presenting = _probe.Presenting;
        bool inGame = Games.Update(now, _probe.GameRunning, inCall: call.InCall);   // the break / azkar step aside for a game or a call
        bool fasting = Ramadan.IsFastDay(s, now) && Ramadan.Fasting(now, prayers);   // Ramadan or fasting mode, Fajr to Maghrib
        // Cards wait for a break that's about to start (e.g. the 4 PM workout): they come after it.
        bool breakSoon = !paused && workday && !closed && !inGame && !presenting && Breaks.DueSoon(now, ramadan || fasting);
        return new Moment(now, _probe.Idle, workday, closed, paused, call.InCall, call.CameraOn, call.Started, call.JustEnded,
            ramadan, fasting, prayers, Water.Weather, Breaks.OnScreen, breakSoon, inGame, presenting, call.App,
            Starting: Clock.UtcNow >= _startedUtc && Clock.UtcNow - _startedUtc < SettleTime);
    }

    /// <summary>The picture of "now" without running anything (the status line before the first tick).</summary>
    public Moment Peek() => Last ?? new Moment(Clock.Now, TimeSpan.Zero, WorkWeek.IsWorkday(Settings, Clock.Now),
        Settings.State.DayClosedDate == Clock.Today, PausedUntil != null, false, false, DateTime.MinValue, false, false, false,
        Prayer.TodayTimes(), null, Breaks.OnScreen, false);

    /// <summary>A downloaded update installs only when a restart interrupts nothing: no break, azkar, call, game, athan or card.</summary>
    public bool QuietForUpdate => Last is Moment m && !m.BreakOpen && !m.Meeting && !m.Hidden && !AthanPlayer.IsPlaying
                                  && !Attention.ExclusiveOpen && Attention.CardCount == 0;

    public void Pause(TimeSpan duration)
    {
        PausedUntil = Clock.UtcNow + duration;
        Changed?.Invoke();
    }

    public void Resume()
    {
        PausedUntil = null;
        Breaks.ResetSitTimer();
        Changed?.Invoke();
    }

    /// <summary>Exit: windows and cards close, the sit timer and history are kept.</summary>
    public void Close()
    {
        foreach (var f in _tickOrder) f.Close();
        Attention.CloseAll();
        Breaks.SaveTimer();
        History.Save(force: true);
        Sync.Close();
    }
}
