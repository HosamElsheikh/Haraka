namespace Haraka;

/// <summary>
/// How much to drink during the workday, from the weather. Conservative on purpose (an indoor desk job):
///  • Baseline: EFSA's adequate intake is 2.0 L (women) / 2.5 L (men) of total water a day, about 80% from drinks
///    → ~1.8 L of drinks; the workday gets its share of ~16 waking hours → 900 ml for 8 hours.
///  • Heat, by the day's highest feels-like temperature (US National Weather Service heat-index bands):
///    ≥ 26.7 °C +250 ml · ≥ 32.2 °C +500 ml · ≥ 39.4 °C +750 ml (mostly for the commute; offices are cooled).
///  • Cold (&lt; 5 °C feels-like) or dry air (&lt; 30% humidity): +125 ml, and warm drinks count.
///  • The end-of-day workout: +250 ml afterwards (NHS: drink extra after sweating).
///  • Never more than 250 ml per work hour in total, nor 500 ml in any hour (CDC/NIOSH's limit for hot outdoor work
///    is 1.4 L/hour; drinking far beyond need risks low blood sodium).
/// </summary>
public static class Hydration
{
    public const int GlassMl = 250;
    public const int MaxPerHourMl = 500;

    public enum HeatBand { None, Caution, ExtremeCaution, Danger }

    public static HeatBand Band(double feelsLikeC) =>
        feelsLikeC >= 39.4 ? HeatBand.Danger :
        feelsLikeC >= 32.2 ? HeatBand.ExtremeCaution :
        feelsLikeC >= 26.7 ? HeatBand.Caution : HeatBand.None;

    public static double HottestToday(WeatherNow w) => Math.Max(w.FeelsLikeC, w.TodayMaxFeelsLikeC);

    public static bool ColdOrDry(WeatherNow w) => w.FeelsLikeC < 5 || w.HumidityPct < 30;

    static double Round50(double ml) => Math.Round(ml / 50) * 50;

    /// <summary>Drinks to have during the workday (ml), before any manual override.</summary>
    /// <summary>Water to drink over `hours` at the PC (the daily reminder window), on top of what meals bring.</summary>
    public static int WorkdayTargetMl(WeatherNow? w, double workHours, bool workoutToday)
    {
        workHours = Math.Clamp(workHours, 4, 16);
        double ml = Round50(1800 * workHours / 16);
        if (workoutToday) ml += 250;
        if (w is not null)
        {
            ml += Band(HottestToday(w)) switch
            {
                HeatBand.Caution => 250,
                HeatBand.ExtremeCaution => 500,
                HeatBand.Danger => 750,
                _ => 0,
            };
            if (ColdOrDry(w)) ml += 125;
        }
        return (int)Math.Min(Round50(ml), Round50(250 * workHours));
    }

    /// <summary>How much to suggest at a regular (about hourly) reminder: small, regular amounts.</summary>
    public static int PerReminderMl(int targetMl, double workHours) =>
        (int)Math.Clamp(Round50(targetMl / Math.Clamp(workHours, 4, 16)), 100, 300);

    public static string Describe(int ml) =>
        ml <= 150 ? L.F("half a glass (about {0} ml)", ml) :
        ml <= 300 ? L.F("a glass (about {0} ml)", ml) : L.F("a big glass ({0} ml)", ml);
}

/// <summary>
/// Schedules the drink-water reminders through the day, every day (workdays, weekends, evenings while you game): a
/// small amount about every hour while you're at the PC, a glass after the end-of-day workout and, on hot workdays, one
/// before you head out. Waits while a break window is open or you're
/// away, never piles up missed amounts, and refreshes the weather about once an hour.
/// </summary>
public sealed class WaterCoach : IFeature
{
    readonly IWaterSettings _s;
    readonly Attention _attention;
    bool _quiet;   // in a meeting: the card appears without its sound
    readonly List<(DateTime At, int Ml)> _log = new();   // today's drinks (for the 500 ml-per-hour cap)
    const string CardKey = "water";
    DateTime? _next;                     // next regular reminder (null = not planned yet today)
    DateTime? _special;                  // a one-off reminder (after the workout / before the commute)
    string _specialReason = "";
    int _specialMl;
    bool _commuteDone, _tipShown;
    DateTime _lastFetchAttempt = DateTime.MinValue;
    bool _fetching;

    public WeatherNow? Weather { get; private set; }
    public string LocationNote { get; private set; } = L.T("locating…");
    public event Action? Changed;

    /// <summary>Look up the weather (tests turn it off so they never go online).</summary>
    internal bool FetchWeather = true;

    /// <summary>A water card is on screen (tests).</summary>
    internal bool CardOpen => _attention.Showing(CardKey);

    internal void CloseCard() => _attention.Close(CardKey);

    public WaterCoach(IWaterSettings s, Attention attention)
    {
        _s = s; _attention = attention;
    }

    static string Today => Clock.Now.ToString("yyyy-MM-dd");
    /// <summary>Length of the daily reminder window (8:00–23:00 by default).</summary>
    double WindowHours => Math.Max(1, (_s.Water.UntilMinutes - _s.Water.FromMinutes) / 60.0);

    public int TargetMl => _s.Water.GoalMlOverride > 0
        ? _s.Water.GoalMlOverride
        : Hydration.WorkdayTargetMl(Weather, WindowHours, _s.State.FinisherDate == Today);

    public int MlToday { get { RollDay(); return _s.State.WaterMl; } }

    int PerReminder => Hydration.PerReminderMl(TargetMl, WindowHours);

    bool InWindow(int minutes) => minutes >= _s.Water.FromMinutes && minutes < _s.Water.UntilMinutes;

    void RollDay()
    {
        if (_s.State.WaterDate == Today) return;
        _s.State.WaterDate = Today;
        _s.State.WaterMl = 0;
        _log.Clear();
        _next = _special = null;
        _commuteDone = _tipShown = false;
        _s.Save();
    }

    int DrunkLastHour(DateTime now) => _log.Where(d => now - d.At < TimeSpan.FromHours(1)).Sum(d => d.Ml);

    /// <summary>
    /// Called every second. Every day of the week inside the reminder window, also after "Done for today" (that only
    /// stops the work reminders). No cards while fasting in Ramadan, during a game, while a break window is open or
    /// reminders are paused; in a meeting the card still comes, without its sound.
    /// </summary>
    public void Tick(Moment m)
    {
        var now = m.Now;
        var idle = m.Idle;
        _quiet = m.Meeting;
        RollDay();

        if (FetchWeather && (Weather is null || now - Weather.FetchedAt > TimeSpan.FromMinutes(60)) &&
            now - _lastFetchAttempt > TimeSpan.FromMinutes(Weather is null ? 5 : 30) && !_fetching)
            _ = RefreshWeatherAsync();

        bool active = !m.Fasting;
        // The clock runs even while a card may not show (a game, a meeting break): a reminder that falls due during a
        // game comes right after it, not 15 minutes later.
        if (_next is null && _s.Water.Enabled && active && InWindow(now.Hour * 60 + now.Minute)) _next = now.AddMinutes(15);
        if (!_s.Water.Enabled || _attention.Showing(CardKey) || !active || !_attention.May(Priority.Nudge, m, meetingCard: true)) return;
        if (idle > TimeSpan.FromMinutes(2)) return;            // you're away; remind when you're back
        int nowMin = now.Hour * 60 + now.Minute;

        // One-off reminders first (e.g. after the workout).
        if (_special is DateTime sp && now >= sp && nowMin < _s.Water.UntilMinutes)
        {
            Show(_specialReason, _specialMl, special: true);
            return;
        }

        if (!InWindow(nowMin)) return;

        // On hot workdays: a glass about 15 minutes before you head out.
        if (!_commuteDone && m.Workday && !m.DayClosed && Weather is not null && Hydration.Band(Hydration.HottestToday(Weather)) >= Hydration.HeatBand.Caution &&
            nowMin >= _s.Workday.EndMinutes - 15 && nowMin < _s.Workday.EndMinutes)
        {
            _commuteDone = true;
            // Skip it if you've just had a drink (e.g. the after-workout glass) or another one-off is still pending.
            if (_special is not null || _log.Any(d => now - d.At < TimeSpan.FromMinutes(30))) return;
            _special = now;
            _specialReason = L.F("It's {0}° feels-like out there: have a glass before you head out.", Math.Round(Hydration.HottestToday(Weather)));
            _specialMl = Hydration.GlassMl;
            return;
        }

        if (_next is null)
        {
            // First reminder ~15 minutes after the window opens (or after you sit down, if later).
            _next = now.AddMinutes(15);
            return;
        }
        if (now < _next) return;
        if (MlToday >= TargetMl) { _next = now.AddMinutes(60); return; }    // goal met: no more nagging today
        Show("", PerReminder, special: false);
    }

    /// <summary>After the end-of-day workout: a glass a couple of minutes later.</summary>
    public void AfterWorkout()
    {
        _special = Clock.Now.AddMinutes(2);
        _specialReason = L.T("You just worked out: have a glass of water.");
        _specialMl = Hydration.GlassMl;
    }

    public void Log(int ml)
    {
        RollDay();
        _s.State.WaterMl += ml;
        _log.Add((Clock.Now, ml));
        _s.Save();
        Changed?.Invoke();
    }

    /// <summary>The card stays 10 seconds, longer than the others, then fades (asked again 20 minutes later, without adding the missed amount).</summary>
    internal static readonly TimeSpan CardLifetime = TimeSpan.FromSeconds(10);

    public void ShowNow() => Show("", PerReminder, special: false, now: true);

    void Show(string reason, int ml, bool special, bool now = false)
    {
        if (_attention.Showing(CardKey)) return;
        var t0 = Clock.Now;

        // Never more than 500 ml in any hour: trim (or skip) rather than catch up.
        ml = Math.Min(ml, Hydration.MaxPerHourMl - DrunkLastHour(t0));
        if (ml < 50)
        {
            if (special) _special = null; else _next = t0.AddMinutes(30);
            return;
        }
        ml = (int)(Math.Round(ml / 50.0) * 50);

        int target = TargetMl, had = MlToday;
        string body = reason.Length > 0 ? reason : L.F("Time for {0} of water.", Hydration.Describe(ml));
        if (Weather is not null && Hydration.ColdOrDry(Weather) && reason.Length == 0)
            body += " " + L.T("A warm drink like tea counts too.");
        if (Weather is not null && Hydration.Band(Hydration.HottestToday(Weather)) == Hydration.HeatBand.Danger && !_tipShown)
        {
            body += " " + L.T("Sweating a lot today? An electrolyte drink helps.");
            _tipShown = true;
        }
        string progress = L.F("{0} of {1} ml today", had, target);
        string weather = Weather is null ? L.T("Weather unavailable: using the standard goal") : CardWeather(Weather);

        var sky = Weather;
        var request = new CardRequest
        {
            Key = CardKey,
            Priority = Priority.Nudge,
            MeetingCard = true,
            Lifetime = CardLifetime,
            Cap = CardLifetime,
            Create = () => new WaterToast(L.T("Water time"), body, progress, weather,
                Math.Min(1f, had / (float)target), Math.Min(1f, (had + ml) / (float)target), sky: sky),
            Shown = card =>
            {
                if (_s.Water.Sound && !_quiet) Sounds.PlayWater();
                card.FormClosed += (_, _) =>
                {
                    var t = Clock.Now;
                    switch (((WaterToast)card).Answer)
                    {
                        case WaterAnswer.Drank:
                            Log(ml);
                            if (special) _special = null; else _next = t.AddMinutes(60);
                            break;
                        case WaterAnswer.Later:
                            if (special) _special = t.AddMinutes(10); else _next = t.AddMinutes(10);
                            break;
                        default:   // ignored: ask once more a bit later, without adding the missed amount
                            if (special) _special = null; else _next = t.AddMinutes(20);
                            break;
                    }
                    Changed?.Invoke();
                };
            },
        };
        if (now) _attention.Show(request); else _attention.Want(request);
    }

    /// <summary>
    /// Left-click on the water icon: the reminder's card (glass, today's progress, weather and its icon), with when the
    /// next reminder comes, "Drank a glass" to log one, and OK. While fasting there's nothing to log, so just OK.
    /// </summary>
    public CardRequest StatusCard(Moment m)
    {
        var now = Clock.Now;
        int target = TargetMl, had = MlToday, ml = Hydration.GlassMl;
        InfoToast.Lines lines;
        if (m.Fasting)
        {
            var iftar = m.Prayers?.Maghrib;
            lines = new InfoToast.Lines(L.T("Fasting · water after iftar"), iftar?.ToString("t") ?? L.T("After iftar"),
                (iftar is DateTime i ? L.F("in {0}", MenuHelpers.Until(i)) + " · " : "") + L.T("then a glass about every hour until suhoor"),
                BigSuffix: iftar is null ? "" : L.T("iftar"));
        }
        else
        {
            bool reached = had >= target;
            string detail = reached ? L.T("No more reminders today. Nice work.")
                : !_s.Water.Enabled ? L.T("Water reminders are off.")
                : _next is DateTime n && n > now && InWindow(n.Hour * 60 + n.Minute) ? L.F("Next glass {0} · in {1}", n.ToString("t"), MenuHelpers.Until(n))
                : L.F("{0} ml to go today.", target - had);
            bool hot = !reached && Weather is not null && Hydration.Band(Hydration.HottestToday(Weather)) >= Hydration.HeatBand.Caution;
            lines = new InfoToast.Lines(reached ? L.T("Water today · goal reached") : L.T("Water today"), had.ToString("N0"), detail,
                BigSuffix: L.F("of {0} ml", target.ToString("N0")), Extra: hot ? L.T("Hot day: today's goal is higher") : "", ExtraAccent: true);
        }
        var sky = Weather;
        lines = sky is null
            ? lines with { Strip = L.F("Weather: {0}", LocationNote) }
            : lines with
            {
                Strip = L.F("{0}° · feels {1}° · {2}% humidity", Math.Round(sky.TempC), Math.Round(sky.FeelsLikeC), Math.Round(sky.HumidityPct)),
                Icon = sky.Sky == Sky.Unknown ? null : (g, r, c, t) => WaterToast.DrawSky(g, r, sky, c, t),
            };
        float fill = m.Fasting ? 0 : Math.Min(1f, had / (float)target);
        var buttons = m.Fasting ? new[] { L.T("OK") } : new[] { L.T("Drank a glass"), L.T("OK") };
        return new CardRequest
        {
            Key = "status",
            Priority = Priority.Nudge,
            Create = () => new InfoToast(InfoToast.Water, lines, buttons, InfoToast.Glass(fill)),
            Shown = card => card.FormClosed += (_, _) =>
            {
                if (m.Fasting || ((InfoToast)card).Answer != 0) return;
                Log(ml);
                // You just drank: the next regular reminder waits an hour, as after "Drank it" on a reminder.
                if (_next is DateTime due && due < Clock.Now.AddMinutes(60)) _next = Clock.Now.AddMinutes(60);
            },
        };
    }

    /// <summary>
    /// The water card's two weather lines: "Partly cloudy, 29° · Cairo" and "Feels like 31° · 22% humidity". The first
    /// line is just the place when the conditions are unknown.
    /// </summary>
    internal static string CardWeather(WeatherNow w)
    {
        string place = w.Place.Split(',')[0];
        string first = w.Condition.Length > 0 ? L.F("{0}, {1}°", w.Condition, Math.Round(w.TempC)) + " · " + place : place;
        return first + "\n" + L.F("Feels like {0}° · {1}% humidity", Math.Round(w.FeelsLikeC), Math.Round(w.HumidityPct));
    }

    public async Task RefreshWeatherAsync()
    {
        _fetching = true;
        _lastFetchAttempt = Clock.Now;
        try
        {
            string key = _s.Location.City.Trim();
            WeatherService.Place? place;
            if (_s.Location.PlaceDate == Today && _s.Location.PlaceKey == key && _s.Location.Place.Length > 0)
                place = new WeatherService.Place(_s.Location.Lat, _s.Location.Lon, _s.Location.Place);   // cached: once a day is plenty
            else
            {
                place = key.Length == 0 ? await WeatherService.LocateByIpAsync() : await WeatherService.GeocodeAsync(key);
                if (place is not null)
                {
                    _s.Location.Lat = place.Lat; _s.Location.Lon = place.Lon; _s.Location.Place = place.Name;
                    _s.Location.PlaceDate = Today; _s.Location.PlaceKey = key;
                    _s.Save();
                }
                else if (_s.Location.Place.Length > 0 && _s.Location.PlaceKey == key)
                    place = new WeatherService.Place(_s.Location.Lat, _s.Location.Lon, _s.Location.Place);   // offline: last known place
            }
            if (place is null)
            {
                LocationNote = key.Length == 0 ? L.T("location unavailable (offline?)") : L.F("couldn't find \"{0}\"", key);
                return;
            }
            var w = await WeatherService.CurrentAsync(place);
            if (w is not null) Weather = w;
            LocationNote = (key.Length == 0 ? L.T("auto:") + " " : "") + place.Name +
                           (place.MaybeWrong ? " " + L.T("(may be off: VPN/proxy; set your city)") : "");
        }
        finally
        {
            _fetching = false;
            Changed?.Invoke();
        }
    }

    public void Close() { }

    public string? Status(Moment m) => _s.Water.Enabled && !m.Fasting ? L.F("water {0}/{1} ml", MlToday, TargetMl) : null;

    public void AddMenu(MenuBuilder menu)
    {
        var root = menu.Submenu("water", L.T("Water reminders"), MenuBuilder.Water);
        var info = MenuHelpers.Info();
        var weather = MenuHelpers.Info();
        var drank = new ToolStripMenuItem(L.F("I drank a glass ({0} ml)", Hydration.GlassMl), null, (_, _) => Log(Hydration.GlassMl));
        var drankHalf = new ToolStripMenuItem(L.T("I drank half a glass (125 ml)"), null, (_, _) => Log(125));
        var now = new ToolStripMenuItem(L.T("Show a water reminder now"), null, (_, _) => ShowNow());
        var goal = MenuHelpers.Choice(L.T("Daily goal"), new[] { 0, 1000, 1500, 2000, 2500 },
            ml => ml == 0 ? L.T("Automatic (from the weather)") : L.F("{0} L", (ml / 1000.0).ToString("0.0")),
            () => _s.Water.GoalMlOverride, ml => { _s.Water.GoalMlOverride = ml; _s.Save(); Changed?.Invoke(); });
        var on = new ToolStripMenuItem(L.T("Reminders on"), null, (_, _) => { _s.Water.Enabled = !_s.Water.Enabled; _s.Save(); Changed?.Invoke(); });
        var sound = new ToolStripMenuItem(L.T("Water sound"), null, (_, _) =>
        {
            _s.Water.Sound = !_s.Water.Sound;
            _s.Save();
            if (_s.Water.Sound) Sounds.PlayWater();   // preview
        });
        var city = new ToolStripMenuItem(L.T("Set my city…"), null, async (_, _) =>
        {
            using var dlg = new CityPrompt(_s.Location.City);
            if (dlg.ShowDialog() != DialogResult.OK) return;
            _s.Location.City = dlg.City;
            _s.Save();
            await RefreshWeatherAsync();
            _attention.Notice(L.T("Water reminders"), L.F("Weather location: {0}", LocationNote));
        });
        root.DropDownItems.AddRange(new ToolStripItem[]
        {
            info, weather, new ToolStripSeparator(), drank, drankHalf, now, new ToolStripSeparator(), on, sound, goal, city,
            new ToolStripSeparator(), FastingMenu(),
            new ToolStripSeparator(), MenuHelpers.Info(WeatherService.Credits),
        });
        int[] fromTimes = { 6 * 60, 7 * 60, 8 * 60, 9 * 60, 10 * 60, 11 * 60, 12 * 60 };
        int[] untilTimes = { 20 * 60, 21 * 60, 22 * 60, 23 * 60, 24 * 60 };
        root.DropDownItems.Insert(root.DropDownItems.IndexOf(goal) + 1, MenuHelpers.Choice(L.T("Remind me from"), fromTimes, MenuHelpers.Clock,
            () => _s.Water.FromMinutes, v => { _s.Water.FromMinutes = v; _s.Save(); Changed?.Invoke(); }));
        root.DropDownItems.Insert(root.DropDownItems.IndexOf(goal) + 2, MenuHelpers.Choice(L.T("Until"), untilTimes, MenuHelpers.Clock,
            () => _s.Water.UntilMinutes, v => { _s.Water.UntilMinutes = v; _s.Save(); Changed?.Invoke(); }));
        root.DropDownOpening += (_, _) =>
        {
            info.Text = L.F("Today: {0} of {1} ml", MlToday, TargetMl) + " " + (_s.Water.GoalMlOverride > 0 ? L.T("(your goal)") : L.T("(from the weather)"));
            weather.Text = Weather is WeatherNow w
                ? (w.Condition.Length > 0 ? L.F("{0}, {1}°", w.Condition, Math.Round(w.TempC)) + " · " : "")
                  + L.F("{0}° feels-like (high {1}°), {2}% humidity", Math.Round(w.FeelsLikeC), Math.Round(w.TodayMaxFeelsLikeC), Math.Round(w.HumidityPct)) + " · " + LocationNote
                : L.F("Weather: {0}", LocationNote);
            on.Checked = _s.Water.Enabled;
            sound.Checked = _s.Water.Sound;
        };
    }

    /// <summary>
    /// Fasting mode (outside Ramadan too: Monday / Thursday, the white days, making up a day...). In the water menu
    /// because it's mostly about water; it also makes the breaks fewer and lighter (see Ramadan.IsFastDay).
    /// </summary>
    ToolStripMenuItem FastingMenu()
    {
        var fasting = new ToolStripMenuItem(L.T("Fasting mode"));
        var fastToday = new ToolStripMenuItem(L.T("I'm fasting today"), null, (_, _) =>
        {
            Ramadan.ToggleToday(_s, Clock.Now);
            _s.Save();
            Changed?.Invoke();
        });
        var fastMonThu = new ToolStripMenuItem(L.T("Every Monday and Thursday"), null, (_, _) =>
        {
            _s.Routine.FastMonThu = !_s.Routine.FastMonThu;
            _s.Save();
            Changed?.Invoke();
        });
        fasting.DropDownItems.AddRange(new ToolStripItem[]
        {
            fastToday, fastMonThu, new ToolStripSeparator(),
            MenuHelpers.Info(L.T("From Fajr to Maghrib: no water reminders, breaks half as often")),
            MenuHelpers.Info(L.T("and light ones only, no end-of-day workout, no lunch reminder")),
        });
        fasting.DropDownOpening += (_, _) =>
        {
            fastToday.Checked = Ramadan.IsFastDay(_s, Clock.Now);
            fastToday.Enabled = !Ramadan.IsRamadan(Clock.Now, _s.Routine.RamadanMode);   // in Ramadan it's on anyway
            fastMonThu.Checked = _s.Routine.FastMonThu;
        };
        return fasting;
    }
}

/// <summary>A minimal "type a city" dialog (WinForms has no built-in input box).</summary>
public sealed class CityPrompt : Form
{
    readonly TextBox _box;
    public string City => _box.Text.Trim();

    public CityPrompt(string current)
    {
        Text = L.T("Water reminders: your city");
        RightToLeft = L.Rtl ? RightToLeft.Yes : RightToLeft.No;
        Icon = AppIcon.Shared;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(380, 130);
        var label = new Label
        {
            Text = L.T("City for the weather, e.g. \"Kuwait City\" or \"Paris, France\" (leave empty to detect it from your connection):"),
            AutoSize = false, Bounds = new Rectangle(12, 10, 356, 40),
        };
        _box = new TextBox { Text = current, Bounds = new Rectangle(12, 54, 356, 24) };
        var ok = new Button { Text = L.T("Save"), DialogResult = DialogResult.OK };
        var cancel = new Button { Text = L.T("Cancel"), DialogResult = DialogResult.Cancel };
        Controls.AddRange(new Control[] { label, _box, ok, cancel });
        Tones.Dialog(this, ok, cancel, y: 92);
        AcceptButton = ok;
        CancelButton = cancel;
    }
}
