namespace Haraka;

/// <summary>
/// The rest of a Muslim's day around the five prayers: a daily Quran reading (a few pages, keeping your place in the
/// mushaf and counting each khatma), a Duha reminder mid-morning, and winding down before bed after Isha (witr, the
/// sleep azkar, screens away). The sunnah prayers that go with each prayer are on the athan card (see PrayerCoach).
/// One card at a time, Important (never during a call, a break, a game or the minute before a break), each asked at
/// most three times a day and gone by itself after a minute and a half. Needs the prayer times (your location).
/// </summary>
public sealed class FaithCoach : IFeature
{
    /// <summary>The Madani mushaf.</summary>
    public const int MushafPages = 604;

    readonly IFaithSettings _s;
    readonly Attention _attention;
    const string CardKey = "faith";
    static readonly TimeSpan CardLifetime = TimeSpan.FromSeconds(90);

    string _day = "";
    int _quranAsks, _duhaAsks, _windAsks;
    DateTime _quranNext, _duhaNext, _windNext;

    public event Action? Changed;

    public FaithCoach(IFaithSettings s, Attention attention)
    {
        _s = s; _attention = attention;
    }

    /// <summary>The first page of a juz' (the Madani mushaf: juz' 1 on page 1, then every 20 pages from page 2).</summary>
    public static int JuzStart(int juz) => juz <= 1 ? 1 : Math.Min(MushafPages, 2 + 20 * (juz - 1));

    /// <summary>The juz' a page is in.</summary>
    public static int Juz(int page) => page < 22 ? 1 : Math.Min(30, (page - 2) / 20 + 1);

    /// <summary>When the Quran reminder may come: 20 minutes after the chosen prayer (time to pray first).</summary>
    internal static DateTime QuranFrom(PrayerDay p, string after) =>
        (Enum.TryParse<Prayer>(after, out var pr) ? p[pr] : p.Fajr) + TimeSpan.FromMinutes(20);

    /// <summary>Duha: from halfway between sunrise and Dhuhr (when the day has warmed) until 15 minutes before Dhuhr.</summary>
    internal static (DateTime From, DateTime Until) DuhaWindow(PrayerDay p) =>
        (p.Sunrise + (p.Dhuhr - p.Sunrise) / 2, p.Dhuhr - TimeSpan.FromMinutes(15));

    /// <summary>Wind-down: half an hour before bedtime, never before Isha (plus time to pray), until an hour after bedtime.</summary>
    internal static (DateTime From, DateTime Until)? WindDownWindow(PrayerDay p, DateTime day, int bedtimeMinutes)
    {
        if (bedtimeMinutes < 0) return null;
        var bed = day.Date.AddMinutes(bedtimeMinutes);
        var from = Max(bed - TimeSpan.FromMinutes(30), p.Isha + TimeSpan.FromMinutes(20));
        var until = bed + TimeSpan.FromHours(1);
        return from < until ? (from, until) : null;
    }

    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    void RollDay()
    {
        if (_day == Clock.Today) return;
        _day = Clock.Today;
        _quranAsks = _duhaAsks = _windAsks = 0;
        _quranNext = _duhaNext = _windNext = DateTime.MinValue;
    }

    /// <summary>A card from this coach is on screen (tests).</summary>
    internal bool Offering => _attention.Showing(CardKey);

    public void Tick(Moment m)
    {
        RollDay();
        var f = _s.Faith;
        if (!f.Enabled || _attention.Showing(CardKey) || m.Prayers is not PrayerDay p) return;
        if (m.Idle > TimeSpan.FromMinutes(2)) return;   // you're away; asked when you're back
        var now = m.Now;
        string today = Clock.Today;

        // Wind-down first: it is the one with a deadline (bedtime).
        if (_s.State.WindDownDate != today && _windAsks < 3 && now >= _windNext
            && WindDownWindow(p, now, f.BedtimeMinutes) is var (wFrom, wUntil) && now >= wFrom && now < wUntil)
        {
            var bed = now.Date.AddMinutes(f.BedtimeMinutes);
            Want(Priority.Important, () => new InfoToast(InfoToast.Dawn, L.Rtl ? "قبل النوم" : "Wind down  ·  قبل النوم",
                L.F("Bedtime at {0}. Pray witr, read the sleep azkar, and put the screens away.", bed.ToString("t")), "",
                new[] { L.T("Done"), L.T("Later") }, InfoToast.Crescent),
                shown: () => _windAsks++,
                answered: a =>
                {
                    if (a == 0) { _s.State.WindDownDate = Clock.Today; _s.Save(); History.Today().Witr = true; History.Save(force: true); }
                    else _windNext = Clock.Now.AddMinutes(a == 1 ? 20 : 30);
                });
            return;
        }

        if (f.Duha && _s.State.DuhaDate != today && _duhaAsks < 3 && now >= _duhaNext
            && DuhaWindow(p) is var (dFrom, dUntil) && now >= dFrom && now < dUntil)
        {
            Want(Priority.Important, () => new InfoToast(InfoToast.Gold, L.Rtl ? "صلاة الضحى" : "Duha prayer  ·  الضحى",
                L.F("Until {0}. Two rak'ahs (or more) before Dhuhr: a few minutes away from the screen.", dUntil.ToString("t")), "",
                new[] { L.T("Prayed"), L.T("Later") }, InfoToast.Sun),
                shown: () => _duhaAsks++,
                answered: a =>
                {
                    if (a == 0) { _s.State.DuhaDate = Clock.Today; _s.Save(); History.Today().Duha = true; History.Save(force: true); }
                    else _duhaNext = Clock.Now.AddMinutes(a == 1 ? 30 : 45);
                });
            return;
        }

        if (f.QuranPages > 0 && _s.State.QuranDate != today && _quranAsks < 3 && now >= _quranNext && now >= QuranFrom(p, f.QuranAfter))
        {
            int pages = f.QuranPages, page = _s.State.QuranPage;
            Want(Priority.Important, () => new InfoToast(InfoToast.Dawn, L.Rtl ? "ورد القرآن" : "Today's Quran  ·  ورد القرآن",
                L.F("{0} pages today, from page {1} (juz' {2}).", pages, page, Juz(page)), "",
                new[] { L.T("Read it"), L.T("Later") }, InfoToast.BookArt),
                shown: () => _quranAsks++,
                answered: a =>
                {
                    if (a == 0) ReadToday();
                    else _quranNext = Clock.Now.AddMinutes(a == 1 ? 30 : 45);
                });
        }
    }

    void Want(Priority p, Func<InfoToast> create, Action shown, Action<int> answered) => _attention.Want(new CardRequest
    {
        Key = CardKey,
        Priority = p,
        Lifetime = CardLifetime,
        Create = create,
        Shown = card =>
        {
            shown();
            Sounds.PlayAzkarChime();
            card.FormClosed += (_, _) => { if (!_attention.ClosingForBreak) answered(((InfoToast)card).Answer); };
        },
    });

    /// <summary>Today's pages are read: move your place on (a new khatma after page 604).</summary>
    public void ReadToday()
    {
        int pages = Math.Max(1, _s.Faith.QuranPages);
        int next = _s.State.QuranPage + pages;
        if (next > MushafPages) { _s.State.Khatmas++; next -= MushafPages; }
        _s.State.QuranPage = Math.Clamp(next, 1, MushafPages);
        _s.State.QuranDate = Clock.Today;
        _s.Save();
        History.Today().QuranPages += pages;
        History.Save(force: true);
        Changed?.Invoke();
    }

    public string? Status(Moment m) => null;

    public void Close() { }

    /// <summary>Tray (prayer icon) → "Quran and sunnah".</summary>
    public void AddMenu(MenuBuilder menu)
    {
        var root = menu.Submenu("prayer", L.T("Prayer times and azkar"), MenuBuilder.Prayer);
        var sub = new ToolStripMenuItem(L.T("Quran and sunnah"));
        var where = MenuHelpers.Info();
        var read = new ToolStripMenuItem("", null, (_, _) => ReadToday());
        ToolStripMenuItem Toggle(string text, Func<bool> get, Action<bool> set) =>
            MenuHelpers.Toggle(text, get, v => { set(v); _s.Save(); Changed?.Invoke(); }, sub);

        var pages = MenuHelpers.Choice(L.T("Daily reading"), new[] { 0, 1, 2, 4, 5, 10, 20 },
            v => v == 0 ? L.T("Off") : v == 20 ? L.T("One juz' (20 pages)") : L.F("{0} pages", v),
            () => _s.Faith.QuranPages, v => { _s.Faith.QuranPages = v; _s.Save(); });
        var after = MenuHelpers.Choice(L.T("Remind me after"), Enum.GetNames<Prayer>(), n => L.T(n),
            () => _s.Faith.QuranAfter, v => { _s.Faith.QuranAfter = v; _s.Save(); });
        var place = MenuHelpers.Choice(L.T("I'm at the start of"), Enumerable.Range(1, 30), j => L.F("Juz' {0}", j),
            () => Juz(_s.State.QuranPage), j => { _s.State.QuranPage = JuzStart(j); _s.Save(); });
        var bed = MenuHelpers.Choice(L.T("Wind-down before bed"), new[] { -1, 21 * 60 + 30, 22 * 60, 22 * 60 + 30, 23 * 60, 23 * 60 + 30, 24 * 60 },
            v => v < 0 ? L.T("Off") : L.F("Bedtime {0}", MenuHelpers.Clock(v % (24 * 60))),
            () => _s.Faith.BedtimeMinutes, v => { _s.Faith.BedtimeMinutes = v; _s.Save(); });

        sub.DropDownItems.AddRange(new ToolStripItem[]
        {
            Toggle(L.T("Quran and sunnah reminders"), () => _s.Faith.Enabled, v => _s.Faith.Enabled = v),
            new ToolStripSeparator(), where, read, pages, after, place, new ToolStripSeparator(),
            Toggle(L.T("Duha reminder"), () => _s.Faith.Duha, v => _s.Faith.Duha = v),
            Toggle(L.T("Sunnah prayers on the athan card"), () => _s.Faith.Sunnah, v => _s.Faith.Sunnah = v),
            bed,
        });
        sub.DropDownOpening += (_, _) =>
        {
            int page = _s.State.QuranPage;
            where.Text = L.F("Quran: page {0} of {1} · juz' {2}", page, MushafPages, Juz(page))
                         + (_s.State.Khatmas > 0 ? " · " + L.F("{0} khatmas", _s.State.Khatmas) : "");
            read.Text = _s.State.QuranDate == Clock.Today ? L.T("Today's reading is done") : L.F("I read today's pages ({0})", Math.Max(1, _s.Faith.QuranPages));
            read.Enabled = _s.State.QuranDate != Clock.Today;
        };
        root.DropDownItems.Add(sub);
    }
}
