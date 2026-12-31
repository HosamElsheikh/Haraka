namespace Haraka;

/// <summary>
/// The exercise breaks: counts seated time, opens the break window when it's time (or a small stand-up card during a
/// Teams meeting), the end-of-day workout, snoozes, and moving a break into the gap
/// before a meeting from your calendar. Also its tray menus: take a break now, my levels, my equipment, timing.
/// </summary>
public sealed class BreakCoach : IFeature, IBreaks, IPausable
{
    readonly IBreakSettings _s;
    readonly Attention _attention;
    readonly CalendarFeed _calendar;
    readonly Func<TimeSpan, bool> _prayerWithin;

    TimeSpan _remaining;
    DateTime _finisherHoldUntil;   // a snoozed end-of-day workout waits until this time
    DateTime _lastBreakEnd = DateTime.MinValue;
    DateTime _lastTick = Clock.UtcNow;
    DateTime _holdUntil = DateTime.MinValue;   // lunch / after-lunch walk: no break window until then
    DateTime _nextMini = DateTime.MinValue;
    bool _away, _warned, _wasResting;
    int _snoozes;
    BreakForm? _break;
    bool _aside;   // the window is hidden for a call or a game
    const string StandUpKey = "standup";    // "stand up for a minute": shown instead of the exercise window during a call
    const string SoonKey = "break-soon";    // "break in 1 minute": a corner card with a countdown
    /// <summary>The stand-up cards in a call (this one and the audio-only one) only come once you've been in it this long.</summary>
    internal static readonly TimeSpan StandUpAfterInCall = TimeSpan.FromMinutes(45);

    public event Action<BreakOutcome>? Ended;
    /// <summary>You stood up (stand-up card, a walk, standing on a call).</summary>
    public event Action? Stood;
    public event Action? Changed;

    /// <param name="prayerWithin">True if a prayer (with the athan on) is that close: a break would just be cut short.</param>
    public BreakCoach(IBreakSettings s, Attention attention, CalendarFeed calendar, Func<TimeSpan, bool> prayerWithin)
    {
        _s = s; _attention = attention; _calendar = calendar; _prayerWithin = prayerWithin;
        ResetSitTimer();
        RestoreTimer(Clock.UtcNow);
        _wasResting = Resting;
    }

    /// <summary>
    /// "Rest today" (in the settings window): you're sick, sore or just back from a match. Until tomorrow there's no
    /// exercise window and no end-of-day workout; each break is a short "stand up and walk around" card instead, and
    /// the stand-up cards in calls stay. Water, prayer and the rest carry on.
    /// </summary>
    public bool Resting => _s.State.RestDate == Clock.Today;

    /// <summary>On exit (an update, a language change, Windows restarting): remember the sit timer.</summary>
    public void SaveTimer()
    {
        _s.State.SitLeftSeconds = Math.Max(0, _remaining.TotalSeconds);
        _s.State.SitSavedUtc = Clock.UtcNow;
        _s.Save();
    }

    /// <summary>
    /// A restart carries on with the sit timer (the time Haraka wasn't running counts too), unless it was off for longer
    /// than the away time: then you were away and it starts over.
    /// </summary>
    internal void RestoreTimer(DateTime nowUtc)
    {
        if (_s.State.SitLeftSeconds < 0) return;
        var gap = nowUtc - _s.State.SitSavedUtc;
        if (gap >= TimeSpan.Zero && gap < TimeSpan.FromMinutes(_s.Breaks.AwayResetMinutes))
            _remaining = TimeSpan.FromSeconds(_s.State.SitLeftSeconds) - gap;
        _s.State.SitLeftSeconds = -1;   // used once
    }

    /// <summary>A break is going on (its window may be hidden until a call or a game ends).</summary>
    public bool IsOpen => _break != null;
    /// <summary>The exercise window is on screen.</summary>
    public bool OnScreen => _break != null && !_aside;
    public TimeSpan Remaining => _remaining;
    public TimeSpan SinceLastBreak => Clock.Now - _lastBreakEnd;
    public int BreaksToday { get { RollStatsDay(); return _s.State.BreaksToday; } }

    static string TodayString => Clock.Now.ToString("yyyy-MM-dd");

    /// <summary>
    /// A break is about to open: due within a minute, or the end-of-day workout is due (other cards wait until after it).
    /// Not while something holds it back for longer (lunch, a prayer coming up): the other cards don't wait for that.
    /// </summary>
    public bool DueSoon(DateTime now, bool ramadan) => _s.Breaks.Enabled && !Resting && !HeldBeyond(now, TimeSpan.FromMinutes(1))
        && (FinisherDue(now, ramadan) || _remaining <= TimeSpan.FromMinutes(1));

    /// <summary>No break before a prayer that is this close: you'll be up for it anyway.</summary>
    static readonly TimeSpan PrayerHold = TimeSpan.FromMinutes(10);

    /// <summary>Lunch, a walk or a prayer coming up keeps the break window closed for longer than `span` from now.</summary>
    bool HeldBeyond(DateTime now, TimeSpan span) => _holdUntil - now > span || (_prayerWithin(PrayerHold) && !_prayerWithin(span));

    public void ResetSitTimer()
    {
        _remaining = TimeSpan.FromMinutes(_s.Breaks.SitMinutes * (_fastingNow ? 2 : 1));   // fasting: half as many breaks
        _warned = false;
        _lastTick = Clock.UtcNow;
    }

    public void Hold(TimeSpan span) => _holdUntil = Clock.Now + span;

    public bool Suspend()
    {
        if (_break is null) return false;
        _break.Pause();
        _aside = true;
        _attention.SetAside(_break, true);
        return true;
    }

    public void Resume()
    {
        if (_break is null) return;
        _attention.ClearForBreak();   // a card that came up meanwhile steps aside, as when a break starts
        _aside = false;
        _attention.SetAside(_break, false);
        Sounds.Play(SoundCue.BreakStart);
        _break.Continue();
    }

    public void Tick(Moment m)
    {
        var nowUtc = Clock.UtcNow;
        // Wall-clock based: timer drift doesn't matter, and a short sleep, lock or trip away from the keyboard still
        // counts as sitting. Only a long absence (30 min by default) counts as a break and starts the timer over.
        var elapsed = nowUtc - _lastTick;
        _lastTick = nowUtc;
        _ramadanNow = m.Ramadan;
        if (m.Fasting != _fastingNow)
        {
            // Fasting (Fajr to Maghrib): breaks come half as often. Started → the current wait grows by one interval;
            // iftar → it's back to a normal interval at most.
            _fastingNow = m.Fasting;
            var normal = TimeSpan.FromMinutes(_s.Breaks.SitMinutes);
            _remaining = _fastingNow ? _remaining + normal : (_remaining > normal ? normal : _remaining);
        }
        var awayThreshold = TimeSpan.FromMinutes(_s.Breaks.AwayResetMinutes);
        if (elapsed >= awayThreshold) _away = true;   // the PC slept that long (waking it may already count as input)

        bool resting = Resting;
        if (resting != _wasResting)
        {
            _wasResting = resting;
            if (resting) _attention.Close(SoonKey);   // rest started: no "break in 1 minute" for an exercise break
            else ResetSitTimer();   // rest ended (by hand, or a new day): a full sit interval before the first break
        }

        if (_break != null || m.Paused || !_s.Breaks.Enabled) return;
        if (m.Hidden) return;   // never during a game or a presentation; the game coach offers its own break when a game ends
        // Day off, or "Done for today": no exercise reminders (the tray menu's "Take a break now" still works).
        if (!m.Workday || m.DayClosed) return;

        // Windows' idle time includes time asleep, so this also catches a long sleep.
        if (m.Idle >= awayThreshold && !m.Meeting)   // listening in a meeting without typing isn't being away
        {
            _away = true;
            return;
        }
        if (_away)
        {
            // You were up and away from the desk long enough; that counts as a break.
            _away = false;
            ResetSitTimer();
            return;
        }

        // The end-of-day workout has a fixed time (30 min before you finish), whatever the sit timer says.
        if (!resting && FinisherDue(m.Now, m.Ramadan || m.Fasting) && m.AtDesk)   // fasting: no end-of-day workout
        {
            Due(BreakKind.Finisher, m);
            if (_break != null) return;
        }

        _remaining -= elapsed;

        // Calendar: if a meeting starts before this break would be over, but there's still room for it now, take it now.
        if (!resting && !m.Meeting && m.AtDesk && _remaining > TimeSpan.Zero && _remaining <= TimeSpan.FromMinutes(10) && _calendar.Next(m.Now) is BusyBlock nb)
        {
            var untilMeeting = nb.Start - m.Now;
            var breakLength = TimeSpan.FromMinutes(_s.Breaks.BreakMinutes);
            if (untilMeeting > breakLength + TimeSpan.FromMinutes(1) && untilMeeting < _remaining + breakLength)
            {
                Due(null, m);
                if (_break != null) return;
            }
        }

        if (!resting && !_warned && _remaining > TimeSpan.Zero && _remaining <= TimeSpan.FromMinutes(1) && !m.Meeting && !_attention.Showing(SoonKey))
            _attention.Want(HeadsUp((float)_remaining.TotalSeconds));

        if (_remaining <= TimeSpan.Zero && m.AtDesk) Due(null, m);
    }

    /// <summary>
    /// A break is due. In a meeting the real break waits until the meeting is over, plus a minute to hang up; once you've
    /// been in the call 45 minutes you get a small stand-up card meanwhile (no window, no sound).
    /// </summary>
    void Due(BreakKind? kind, Moment m)
    {
        if (_attention.ExclusiveOpen) return;          // reading the azkar: the break waits until you close the reader
        if (Clock.Now < _holdUntil) return;          // at lunch / on the after-lunch walk
        if (_prayerWithin(PrayerHold)) return;   // you'll be up for the prayer anyway
        if (_attention.Showing(PrayerCoach.CardKey)) return;   // the athan card is up: not on top of it
        if (m.Meeting) ShowMiniStandUp(m);
        else if (Resting) ShowRestWalk();
        else if (!m.MeetingJustEnded) Start(kind);
    }

    /// <summary>A rest day's break: no exercises, just get up and walk around gently for a couple of minutes.</summary>
    internal const int RestWalkMinutes = 2;
    const string RestWalkKey = "rest-walk";

    void ShowRestWalk()
    {
        if (_attention.Showing(RestWalkKey) || Clock.Now < _nextMini) return;
        _attention.Want(new CardRequest
        {
            Key = RestWalkKey,
            Priority = Priority.Important,
            Create = () => new InfoToast(InfoToast.Mint, L.T("Stand up and walk around"),
                L.F("Resting today, so no exercises. Just get up and walk around gently for {0} minutes: fill a glass of water, look out of a window.", RestWalkMinutes),
                "", new[] { L.T("Done"), L.T("Later") }, InfoToast.WalkArt),
            Shown = card => card.FormClosed += (_, _) =>
            {
                int answer = ((InfoToast)card).Answer;
                if (answer == 0) StoodUp();   // the sit timer starts over
                else _nextMini = Clock.Now.AddMinutes(answer == 1 ? 10 : 15);   // Later: 10 min. Ignored: 15 min.
            },
        });
    }

    /// <summary>The minute before a break: a corner card counting down, with "Start now" to begin straight away.</summary>
    CardRequest HeadsUp(float seconds) => new()
    {
        Key = SoonKey,
        Priority = Priority.Nudge,
        Lifetime = TimeSpan.FromSeconds(Math.Ceiling(seconds)),   // gone when the break starts
        Create = () => new InfoToast(InfoToast.Mint, L.T("Break in 1 minute"), L.T("Finish your thought, then stand up."),
            "", new[] { L.T("Start now"), L.T("OK") }, InfoToast.Countdown(seconds)),
        Shown = card =>
        {
            _warned = true;
            card.FormClosed += (_, _) =>
            {
                if (((InfoToast)card).Answer == 0 && !_attention.ExclusiveOpen) Start(null);
            };
        },
    };

    public DateTime LastCallCard { get; private set; } = DateTime.MinValue;

    public void CallCardShown()
    {
        LastCallCard = Clock.Now;
        _nextMini = Clock.Now.AddMinutes(15);   // as if this feature's own card had been shown and ignored
    }

    void ShowMiniStandUp(Moment m)
    {
        if (_attention.Showing(StandUpKey) || Clock.Now < _nextMini) return;
        if (m.Now - m.MeetingStarted < StandUpAfterInCall) return;   // not until you've been in the call 45 minutes
        bool camera = m.CameraOn;
        _attention.Want(new CardRequest
        {
            Key = StandUpKey,
            Priority = Priority.Nudge,
            MeetingCard = true,
            Create = () => new InfoToast(InfoToast.Mint, L.T("Stand up for a minute"), camera
                    ? L.T("You're in a meeting, so no exercise window. If you can, stand, roll your shoulders and take a few slow breaths.")
                    : L.T("You're in a meeting with your camera off: stand up and stay standing for the rest of the call."),
                "", new[] { L.T("Done"), L.T("Later") }, InfoToast.StandUpArt),
            Shown = card =>
            {
                CallCardShown();
                card.FormClosed += (_, _) =>
                {
                    int answer = ((InfoToast)card).Answer;
                    if (answer == 0) StoodUp();   // the sit timer starts over; no stand-up card for a full sit interval
                    else _nextMini = Clock.Now.AddMinutes(answer == 1 ? 10 : 15);   // Later: 10 min. Ignored: 15 min.
                };
            },
        });
    }

    public void Start(BreakKind? kind)
    {
        if (_break != null) return;
        _attention.ClearForBreak();   // cards on screen step aside (each asks again later)
        var k = kind ?? KindForNow();
        Sounds.Play(SoundCue.BreakStart);
        _break = new BreakForm(_s, canSnooze: _snoozes < _s.Breaks.MaxSnoozes, k);
        _aside = false;
        _attention.Exclusive(_break);
        _break.FormClosed += (_, _) =>
        {
            var result = _break!.Result;
            int seconds = _break.ExerciseSeconds;
            _break = null;
            OnEnded(new BreakOutcome(result, k, seconds));
        };
        if (_attention.Headless) _ = _break.Handle; else _break.Show();
        Changed?.Invoke();
    }

    bool _ramadanNow, _fastingNow;

    /// <summary>
    /// Strength peaks in the late afternoon, so the last ~90 minutes of the workday get strength breaks; the rest of the
    /// day gets short, light ones. In Ramadan: light ones only (strength moves to after iftar).
    /// </summary>
    BreakKind KindForNow()
    {
        if (_ramadanNow || _fastingNow) return BreakKind.Day;   // fasting: light breaks only
        int now = Clock.Now.Hour * 60 + Clock.Now.Minute, end = _s.Workday.EndMinutes;
        // The first break of the morning gets the heart rate up, to shake off the sleep.
        if (BreaksToday == 0 && Clock.Now.Hour < 12) return BreakKind.WakeUp;
        return now >= end - 90 && now < end + 60 ? BreakKind.Strength : BreakKind.Day;
    }

    bool FinisherDue(DateTime now, bool ramadan)
    {
        int min = now.Hour * 60 + now.Minute, end = _s.Workday.EndMinutes;
        return !ramadan                                   // in Ramadan the workout is offered after iftar instead
            && _s.State.FinisherDate != now.ToString("yyyy-MM-dd")
            && min >= end - 30 && min < end + 60          // don't fire at 9 pm if the PC was left on
            && Clock.Now >= _finisherHoldUntil
            && Clock.Now - _lastBreakEnd >= TimeSpan.FromMinutes(10);   // not right on top of another break
    }

    void OnEnded(BreakOutcome o)
    {
        _lastBreakEnd = Clock.Now;
        var rec = History.Today(_s);
        if (o.Kind == BreakKind.Finisher)
        {
            if (o.Result == BreakResult.Snoozed) _finisherHoldUntil = Clock.Now.AddMinutes(_s.Breaks.SnoozeMinutes);
            else { _s.State.FinisherDate = TodayString; _s.Save(); }   // done or skipped: don't ask again today
            if (o.Result == BreakResult.Completed) rec.Workout = true;
        }
        switch (o.Result)
        {
            case BreakResult.Completed:
                _snoozes = 0;
                RollStatsDay();
                _s.State.BreaksToday++;
                _s.Save();
                ResetSitTimer();
                rec.Breaks++;
                rec.ExerciseSeconds += o.ExerciseSeconds;
                break;
            case BreakResult.Skipped:
                rec.Skipped++;
                _snoozes = 0;
                ResetSitTimer();
                break;
            case BreakResult.Snoozed when o.Kind == BreakKind.Game:
                break;   // the game coach asks again; the sit timer is left alone
            case BreakResult.Snoozed:
                _snoozes++;
                _remaining = TimeSpan.FromMinutes(_s.Breaks.SnoozeMinutes);
                _warned = true;
                _lastTick = Clock.UtcNow;
                break;
        }
        History.Save(force: true);
        Ended?.Invoke(o);
        Changed?.Invoke();
    }

    /// <summary>You stood up (stand-up card, standing on a call, a walk): the sit timer starts over, no stand-up card for a while.</summary>
    public void StoodUp()
    {
        _snoozes = 0;
        ResetSitTimer();
        _nextMini = Clock.Now.AddMinutes(_s.Breaks.SitMinutes);
        History.Today(_s).StandUps++;
        History.Save(force: true);
        Stood?.Invoke();
        Changed?.Invoke();
    }

    void RollStatsDay()
    {
        if (_s.State.StatsDate == TodayString) return;
        _s.State.StatsDate = TodayString;
        _s.State.BreaksToday = 0;
        _s.Save();
    }

    /// <summary>The main status line (the tray app adds "Paused until..." itself).</summary>
    public string Line(Moment m) =>
        _break != null ? L.T("On a break") :
        !_s.Breaks.Enabled ? L.T("Exercise breaks are off") :
        !m.Workday ? L.T("Day off: no break reminders") :
        m.DayClosed ? L.T("Done for today") :
        Resting && _remaining <= TimeSpan.Zero ? L.T("Resting today: time for a short walk") :
        Resting ? L.F("Resting today: short walk in {0} min", Math.Max(1, (int)Math.Ceiling(_remaining.TotalMinutes))) :
        m.Meeting ? L.T("In a call: stand-up cards only") :
        m.Presenting ? L.T("Presenting: everything waits") :
        Clock.Now < _holdUntil ? L.F("Lunch / walk: breaks resume at {0}", _holdUntil.ToString("t")) :
        _away ? L.T("Away — timer resets when you're back") :
        L.F("Next break in {0} min", Math.Max(1, (int)Math.Ceiling(_remaining.TotalMinutes)));

    public string? Status(Moment m) => _s.Breaks.Enabled ? L.F("{0} breaks today", BreaksToday) : null;

    /// <summary>
    /// Left-click on the workouts icon: when the next break comes and what kind it is (in a call: how long you've been
    /// in it and when the stand-up card comes), with a strip of today's numbers. "Break now" starts one.
    /// </summary>
    public CardRequest StatusCard(Moment m, int waterMl, Action openWeek)
    {
        var now = Clock.Now;
        var day = History.Today(_s);
        string stats = string.Join("   ", L.F("{0} breaks", BreaksToday), L.F("{0} active min", day.ExerciseSeconds / 60),
            L.F("water {0} L", Math.Round(waterMl / 1000.0, 1)));
        InfoToast.Lines lines;
        var buttons = new[] { L.T("OK") };
        bool working = _break == null && _s.Breaks.Enabled && m.Workday && !m.DayClosed && !m.Meeting && !m.Presenting && now >= _holdUntil && !_away;
        if (m.Meeting && _break == null)
        {
            var inCall = now - m.MeetingStarted;
            var left = StandUpAfterInCall - inCall;
            lines = new InfoToast.Lines(m.CallApp.Length > 0 ? L.F("In a call · {0}", m.CallApp) : L.T("In a call"), MenuHelpers.Span(inCall),
                L.T("in the call · your break waits until it ends"),
                Extra: left > TimeSpan.Zero ? L.F("Stand-up card in {0}", MenuHelpers.Span(left)) : "", ExtraAccent: true);
        }
        else if (working && Resting)
        {
            var at = now + (_remaining > TimeSpan.Zero ? _remaining : TimeSpan.Zero);
            lines = new InfoToast.Lines(L.T("Resting today · next short walk"), at.ToString("t"), L.F("in {0}", MenuHelpers.Span(at - now)),
                Extra: L.T("No exercises or workout today"), Strip: stats);
        }
        else if (working)
        {
            var kind = KindForNow();
            var at = now + (_remaining > TimeSpan.Zero ? _remaining : TimeSpan.Zero);
            string finisher = kind == BreakKind.Strength && _s.State.FinisherDate != now.ToString("yyyy-MM-dd")
                ? L.F("End-of-day workout from {0}", MenuHelpers.Clock(_s.Workday.EndMinutes - 30)) : "";
            lines = new InfoToast.Lines(L.F("Next break · {0}", KindName(kind)), at.ToString("t"), L.F("in {0}", MenuHelpers.Span(at - now)),
                Extra: finisher, Strip: stats);
            buttons = new[] { L.T("Break now"), L.T("OK") };
        }
        else
        {
            lines = new InfoToast.Lines(Line(m), BreaksToday.ToString(), day.Workout ? L.T("workout done") : "",
                BigSuffix: L.T("breaks today"), Strip: stats);
            if (m.DayClosed) buttons = new[] { L.T("My week"), L.T("OK") };
        }
        var shown = buttons;
        return new CardRequest
        {
            Key = "status",
            Priority = Priority.Nudge,
            Create = () => new InfoToast(InfoToast.Mint, lines, shown, InfoToast.Logo(AppIcon.Kind.Workouts)),
            Shown = card => card.FormClosed += (_, _) =>
            {
                if (((InfoToast)card).Answer != 0 || shown.Length < 2) return;
                if (shown[0] == L.T("My week")) openWeek();
                else if (!_attention.ExclusiveOpen) Start(null);
            },
        };
    }

    /// <summary>"light", "strength", "wake-up"… for "Next break · light".</summary>
    static string KindName(BreakKind k) => k switch
    {
        BreakKind.Strength => L.T("strength"),
        BreakKind.WakeUp => L.T("wake-up"),
        BreakKind.Finisher => L.T("end-of-day workout"),
        _ => L.T("light"),
    };

    /// <summary>The exercise window is open (tests, the day simulator).</summary>
    internal BreakForm? Window => _break;

    // ---------- tray menu ----------

    public void AddMenu(MenuBuilder menu)
    {
        menu.Add(MenuBuilder.Actions, new ToolStripMenuItem(L.T("Take a break now"), null, (_, _) => Start(null)));
        menu.Add(MenuBuilder.Actions, new ToolStripMenuItem(L.T("Start the end-of-day workout now"), null, (_, _) => Start(BreakKind.Finisher)));
        menu.Add(MenuBuilder.Levels, LevelsMenu());
        menu.Add(MenuBuilder.Gear, GearMenu());
        // Office mode: standing and desk exercises only (jumping is fine), nothing lying, kneeling or hands on the floor.
        var office = new ToolStripMenuItem(L.T("Office mode (nothing on the floor)")) { Checked = _s.Training.Office,
            ToolTipText = L.T("Standing and desk exercises only: no lying, kneeling or hands on the floor. Your levels stay as they are.") };
        office.Click += (_, _) =>
        {
            _s.Training.Office = !_s.Training.Office;
            office.Checked = _s.Training.Office;
            _s.Save();
            Changed?.Invoke();
        };
        menu.Add(MenuBuilder.Gear, office);
        string Minutes(int v, int recommended) => v == recommended ? L.F("{0} min (recommended)", v) : L.F("{0} min", v);
        menu.Add(MenuBuilder.Timing, MenuHelpers.Choice(L.T("Sit interval"), new[] { 25, 30, 45, 60 }, v => Minutes(v, 30),
            () => _s.Breaks.SitMinutes, v => { _s.Breaks.SitMinutes = v; _s.Save(); ResetSitTimer(); Changed?.Invoke(); }));
        menu.Add(MenuBuilder.Timing, MenuHelpers.Choice(L.T("Break length"), new[] { 2, 3, 5 }, v => Minutes(v, 3),
            () => _s.Breaks.BreakMinutes, v => { _s.Breaks.BreakMinutes = v; _s.Save(); Changed?.Invoke(); }));
    }

    /// <summary>
    /// Where you are on each progression (set by your "how did it feel?" answers); pick a rung to move there by hand.
    /// Rebuilt every time it opens, so it reflects new equipment and today's ratings.
    /// </summary>
    ToolStripMenuItem LevelsMenu()
    {
        var levels = new ToolStripMenuItem(L.T("My levels"));
        levels.DropDownItems.Add(new ToolStripMenuItem("(loading)"));   // so the arrow shows
        levels.DropDownOpening += (_, _) =>
        {
            levels.DropDownItems.Clear();
            foreach (var l in Ladders.All)
            {
                var cur = Ladders.Current(l, _s, full: true);   // your real level (office mode doesn't change it)
                if (cur is null) continue;   // needs equipment you haven't ticked
                var st = Ladders.State(l, _s);
                string target = Ladders.Target(l, cur.Value.Ex, st.Dose, Ladders.AtCeiling(l, _s, cur.Value.Index, full: true));
                var item = new ToolStripMenuItem($"{L.T(l.Family)}: {L.T(cur.Value.Ex.Name)}" + (target.Length > 0 ? $" · {target}" : ""));
                foreach (var (index, ex) in Ladders.Available(l, _s.Training.Full))
                {
                    var rung = new ToolStripMenuItem($"{index + 1}. {L.T(ex.Name)}") { Checked = index == cur.Value.Index };
                    rung.Click += (_, _) => { Ladders.SetLevel(l, _s, index); _s.Save(); };
                    item.DropDownItems.Add(rung);
                }
                var locked = l.StepNames.Select((n, i) => (n, i)).Where(x => Ladders.Find(x.n) is Exercise e && (e.Needs & ~_s.Training.Full) != 0).ToList();
                if (locked.Count > 0)
                {
                    item.DropDownItems.Add(new ToolStripSeparator());
                    foreach (var (n, i) in locked)
                        item.DropDownItems.Add(MenuHelpers.Info($"{i + 1}. {L.T(n)} " + L.F("(needs {0})", GearInfo.Describe(Ladders.Find(n)!.Needs & ~_s.Training.Gear))));
                }
                levels.DropDownItems.Add(item);
            }
            levels.DropDownItems.Add(new ToolStripSeparator());
            levels.DropDownItems.Add(MenuHelpers.Info(L.T("Levels change from your answers after each break")));
        };
        return levels;
    }

    /// <summary>Tick what you own; exercises needing anything unticked are skipped (ladders step around them).</summary>
    ToolStripMenuItem GearMenu()
    {
        var gearMenu = new ToolStripMenuItem(L.T("My equipment"));
        foreach (var (gear, name, unlocks) in GearInfo.Items)
        {
            var item = new ToolStripMenuItem(L.T(name)) { Tag = gear, ToolTipText = L.F("Unlocks: {0}", L.T(unlocks)), CheckOnClick = false };
            item.Click += (_, _) =>
            {
                _s.Training.Gear ^= gear;
                _s.Save();
                if (_s.Training.Gear.HasFlag(gear)) _attention.Notice(L.F("{0}: unlocked", L.T(name)), L.F("Now in your workouts: {0}.", L.T(unlocks)));
            };
            gearMenu.DropDownItems.Add(item);
        }
        gearMenu.DropDownItems.Add(new ToolStripSeparator());
        gearMenu.DropDownItems.Add(MenuHelpers.Info(L.T("A door frame is assumed (door-frame rows)")));
        gearMenu.DropDownOpening += (_, _) =>
        {
            foreach (var i in gearMenu.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is Gear g) i.Checked = _s.Training.Gear.HasFlag(g);
        };
        gearMenu.DropDown.ShowItemToolTips = true;
        return gearMenu;
    }

    public void Close() => _break?.Close();
}
