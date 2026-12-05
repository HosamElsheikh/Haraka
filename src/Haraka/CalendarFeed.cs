using System.Globalization;

namespace Haraka;

/// <summary>A busy stretch in your calendar, in local time.</summary>
public sealed record BusyBlock(DateTime Start, DateTime End);

/// <summary>
/// Your calendar's busy times, from a published ICS link. In Outlook on the web: Settings → Calendar → Shared calendars →
/// Publish a calendar → "Can view when I'm busy" → copy the ICS link. That link only contains busy/free blocks (no titles,
/// no attendees). It is fetched every 15 minutes, kept only in memory, and the link itself stays in your settings file.
/// Used to move a break into the gap before a run of meetings, never to block breaks.
/// </summary>
public sealed class CalendarFeed
{
    static readonly HttpClient Http = CreateClient();
    static HttpClient CreateClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Haraka/1.0");
        return h;
    }

    readonly Func<string> _url;
    List<BusyBlock> _blocks = new();
    DateTime _lastTry = DateTime.MinValue;
    bool _fetching;

    /// <param name="url">The published ICS link (from the routine settings; "" = none).</param>
    public CalendarFeed(Func<string> url) => _url = url;

    public bool Configured => _url().Trim().Length > 0;
    public string Status { get; private set; } = L.T("No calendar link set");
    bool _failed;   // the last refresh failed: try again sooner
    public IReadOnlyList<BusyBlock> Blocks => _blocks;
    public event Action? Changed;

    /// <summary>Called every second: refreshes every 15 minutes (every 2 after a failure).</summary>
    public void Tick()
    {
        if (!Configured || _fetching) return;
        var wait = _failed ? TimeSpan.FromMinutes(2) : TimeSpan.FromMinutes(15);
        if (Clock.Now - _lastTry >= wait) _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (!Configured) { _blocks = new(); _failed = false; Status = L.T("No calendar link set"); Changed?.Invoke(); return; }
        _fetching = true;
        _lastTry = Clock.Now;
        try
        {
            string url = _url().Trim();
            if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url["webcal://".Length..];
            string ics = await Http.GetStringAsync(url);
            if (!ics.Contains("BEGIN:VCALENDAR", StringComparison.Ordinal)) { _failed = true; Status = L.T("Couldn't read the calendar (not an ICS link?)"); return; }
            var today = Clock.Now.Date;
            _blocks = await Task.Run(() => Parse(ics, today.AddDays(-1), today.AddDays(3)));
            int n = _blocks.Count(b => b.Start.Date == today);
            _failed = false;
            Status = (n == 1 ? L.T("Calendar: 1 busy block today") : L.F("Calendar: {0} busy blocks today", n)) + " · " + L.F("updated {0}", Clock.Now.ToString("t"));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _failed = true;
            Status = L.T("Couldn't reach the calendar (offline?)");
        }
        catch
        {
            _failed = true;
            Status = L.T("Couldn't read the calendar");
        }
        finally
        {
            _fetching = false;
            Changed?.Invoke();
        }
    }

    /// <summary>The next busy block that starts after `now`.</summary>
    public BusyBlock? Next(DateTime now) => _blocks.Where(b => b.Start > now).OrderBy(b => b.Start).FirstOrDefault();

    public bool BusyAt(DateTime t) => _blocks.Any(b => b.Start <= t && t < b.End);

    /// <summary>A run of back-to-back blocks starting with `first` (gaps of 10 minutes or less count as back-to-back).</summary>
    public BusyBlock RunFrom(BusyBlock first) => Run(_blocks, first);

    internal static BusyBlock Run(IEnumerable<BusyBlock> blocks, BusyBlock first)
    {
        var end = first.End;
        foreach (var b in blocks.Where(b => b.Start >= first.Start).OrderBy(b => b.Start))
        {
            if (b.Start > end + TimeSpan.FromMinutes(10)) break;
            if (b.End > end) end = b.End;
        }
        return new BusyBlock(first.Start, end);
    }

    // =====================================================================================================
    // ICS parsing (RFC 5545): VEVENTs with DTSTART/DTEND/DURATION, TZID or UTC times, RRULE (DAILY / WEEKLY / MONTHLY /
    // YEARLY with INTERVAL, COUNT, UNTIL, BYDAY, BYMONTHDAY, BYMONTH, BYSETPOS), EXDATE, and moved / cancelled instances
    // (RECURRENCE-ID). All-day events, free / tentative-free time and cancelled meetings are not "busy".
    // =====================================================================================================

    sealed class Prop
    {
        public required string Name;
        public required Dictionary<string, string> Params;
        public required string Value;
    }

    /// <summary>Busy blocks overlapping [from, to), in local time, sorted by start.</summary>
    public static List<BusyBlock> Parse(string ics, DateTime from, DateTime to)
    {
        var events = ReadEvents(ics);
        var result = new List<BusyBlock>();

        // Instances that were moved or cancelled individually: (UID, original start) → replaced.
        var overridden = new HashSet<(string, DateTime)>();
        foreach (var e in events)
            if (Get(e, "RECURRENCE-ID") is Prop rid && ParseTime(rid) is (DateTime t, var tz))
                overridden.Add((Value(e, "UID"), ToLocal(t, tz)));

        foreach (var e in events)
        {
            if (Get(e, "DTSTART") is not Prop startProp || ParseTime(startProp) is not (DateTime start, var zone)) continue;
            bool allDay = startProp.Params.TryGetValue("VALUE", out var vt) && vt.Equals("DATE", StringComparison.OrdinalIgnoreCase);
            if (allDay || Value(e, "X-MICROSOFT-CDO-ALLDAYEVENT").Equals("TRUE", StringComparison.OrdinalIgnoreCase)) continue;
            if (Value(e, "STATUS").Equals("CANCELLED", StringComparison.OrdinalIgnoreCase)) continue;
            if (Value(e, "TRANSP").Equals("TRANSPARENT", StringComparison.OrdinalIgnoreCase)) continue;
            if (Value(e, "X-MICROSOFT-CDO-BUSYSTATUS").Equals("FREE", StringComparison.OrdinalIgnoreCase)) continue;

            TimeSpan length;
            if (Get(e, "DTEND") is Prop endProp && ParseTime(endProp) is (DateTime end, _)) length = ToLocal(end, ParseTime(endProp)!.Value.Zone) - ToLocal(start, zone);
            else if (Value(e, "DURATION") is { Length: > 0 } dur) length = ParseDuration(dur);
            else length = TimeSpan.Zero;
            if (length <= TimeSpan.Zero) continue;

            string uid = Value(e, "UID");
            bool isOverride = Get(e, "RECURRENCE-ID") is not null;
            string rrule = Value(e, "RRULE");
            IEnumerable<DateTime> starts = rrule.Length > 0 && !isOverride
                ? Expand(start, rrule, ToZone(from.AddDays(-1), zone), ToZone(to, zone))
                : new[] { start };

            var exdates = new HashSet<DateTime>();
            foreach (var ex in e.Where(p => p.Name == "EXDATE"))
                foreach (var v in ex.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (ParseTime(new Prop { Name = "EXDATE", Params = ex.Params, Value = v }) is (DateTime xt, var xz))
                        exdates.Add(ToLocal(xt, xz));

            foreach (var s in starts)
            {
                var ls = ToLocal(s, zone);
                if (exdates.Contains(ls)) continue;
                if (!isOverride && rrule.Length > 0 && overridden.Contains((uid, ls))) continue;
                var le = ls + length;
                if (le > from && ls < to) result.Add(new BusyBlock(ls, le));
            }
        }
        return result.OrderBy(b => b.Start).ToList();
    }

    static List<List<Prop>> ReadEvents(string ics)
    {
        // Unfold continuation lines (a line starting with a space or tab continues the previous one).
        var text = ics.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n ", "").Replace("\n\t", "");
        var events = new List<List<Prop>>();
        List<Prop>? cur = null;
        int nested = 0;   // VALARM etc. inside an event
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0) continue;
            if (line == "BEGIN:VEVENT") { cur = new List<Prop>(); nested = 0; continue; }
            if (line == "END:VEVENT") { if (cur is not null) events.Add(cur); cur = null; continue; }
            if (cur is null) continue;
            if (line.StartsWith("BEGIN:", StringComparison.Ordinal)) { nested++; continue; }
            if (line.StartsWith("END:", StringComparison.Ordinal)) { nested = Math.Max(0, nested - 1); continue; }
            if (nested > 0) continue;
            int colon = IndexOfUnquoted(line, ':');
            if (colon <= 0) continue;
            var head = line[..colon].Split(';');
            var pars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in head.Skip(1))
            {
                int eq = p.IndexOf('=');
                if (eq > 0) pars[p[..eq]] = p[(eq + 1)..].Trim('"');
            }
            cur.Add(new Prop { Name = head[0].ToUpperInvariant(), Params = pars, Value = line[(colon + 1)..] });
        }
        return events;
    }

    static int IndexOfUnquoted(string s, char c)
    {
        bool quoted = false;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '"') quoted = !quoted;
            else if (s[i] == c && !quoted) return i;
        }
        return -1;
    }

    static Prop? Get(List<Prop> e, string name) => e.FirstOrDefault(p => p.Name == name);
    static string Value(List<Prop> e, string name) => Get(e, name)?.Value.Trim() ?? "";

    /// <summary>A date-time in its own zone (wall clock), plus that zone (null = local time; UTC times come back as UTC zone).</summary>
    static (DateTime Time, TimeZoneInfo? Zone)? ParseTime(Prop p)
    {
        string v = p.Value.Trim();
        bool utc = v.EndsWith('Z');
        if (utc) v = v[..^1];
        string[] formats = { "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm", "yyyyMMdd" };
        if (!DateTime.TryParseExact(v, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return null;
        if (utc) return (t, TimeZoneInfo.Utc);
        if (p.Params.TryGetValue("TZID", out var tzid)) return (t, FindZone(tzid));
        return (t, null);
    }

    static TimeZoneInfo? FindZone(string id)
    {
        id = id.Trim();
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { }
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var win))
            try { return TimeZoneInfo.FindSystemTimeZoneById(win); } catch { }
        return null;   // unknown (e.g. "Customized Time Zone"): treat as local time
    }

    static DateTime ToLocal(DateTime wall, TimeZoneInfo? zone) =>
        zone is null ? DateTime.SpecifyKind(wall, DateTimeKind.Local)
                     : TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(wall, DateTimeKind.Unspecified), zone, TimeZoneInfo.Local);

    static DateTime ToZone(DateTime local, TimeZoneInfo? zone) =>
        zone is null ? DateTime.SpecifyKind(local, DateTimeKind.Unspecified)
                     : DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(local, DateTimeKind.Local), TimeZoneInfo.Local, zone), DateTimeKind.Unspecified);

    internal static TimeSpan ParseDuration(string d)
    {
        // P[nW][nD][T[nH][nM][nS]], optionally with a sign.
        var m = System.Text.RegularExpressions.Regex.Match(d.Trim(),
            @"^([+-])?P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$");
        if (!m.Success) return TimeSpan.Zero;
        int N(int g) => m.Groups[g].Success ? int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture) : 0;
        var span = new TimeSpan(N(2) * 7 + N(3), N(4), N(5), N(6));
        return m.Groups[1].Value == "-" ? -span : span;
    }

    static readonly Dictionary<string, DayOfWeek> Days = new()
    {
        ["SU"] = DayOfWeek.Sunday, ["MO"] = DayOfWeek.Monday, ["TU"] = DayOfWeek.Tuesday, ["WE"] = DayOfWeek.Wednesday,
        ["TH"] = DayOfWeek.Thursday, ["FR"] = DayOfWeek.Friday, ["SA"] = DayOfWeek.Saturday,
    };

    /// <summary>
    /// Occurrence starts (wall clock in the event's zone) of a recurring event, from DTSTART up to `until`, ignoring ones
    /// before `from` in the output (COUNT still counts them, as the standard says).
    /// </summary>
    internal static IEnumerable<DateTime> Expand(DateTime start, string rrule, DateTime from, DateTime until)
    {
        var r = rrule.Split(';', StringSplitOptions.RemoveEmptyEntries)
                     .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                     .ToDictionary(p => p[0].Trim().ToUpperInvariant(), p => p[1].Trim().ToUpperInvariant());
        string freq = r.GetValueOrDefault("FREQ", "");
        int interval = Math.Max(1, int.TryParse(r.GetValueOrDefault("INTERVAL", "1"), out var iv) ? iv : 1);
        int? count = int.TryParse(r.GetValueOrDefault("COUNT", ""), out var c) ? c : null;
        DateTime? untilRule = null;
        if (r.TryGetValue("UNTIL", out var u))
        {
            bool utc = u.EndsWith('Z');
            var raw = utc ? u[..^1] : u;
            if (DateTime.TryParseExact(raw, new[] { "yyyyMMdd'T'HHmmss", "yyyyMMdd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var ut))
                untilRule = raw.Length == 8 ? ut.Date.AddDays(1).AddTicks(-1) : ut;   // UTC/zone difference is at most a day: harmless here
        }
        var byDay = r.TryGetValue("BYDAY", out var bd)
            ? bd.Split(',').Select(x => x.Trim()).Where(x => x.Length >= 2 && Days.ContainsKey(x[^2..]))
                .Select(x => (Ord: x.Length > 2 && int.TryParse(x[..^2], out var o) ? o : 0, Day: Days[x[^2..]])).ToList()
            : new List<(int Ord, DayOfWeek Day)>();
        var byMonthDay = r.TryGetValue("BYMONTHDAY", out var bmd) ? bmd.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToList() : new List<int>();
        var byMonth = r.TryGetValue("BYMONTH", out var bm) ? bm.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToList() : new List<int>();
        int? setPos = int.TryParse(r.GetValueOrDefault("BYSETPOS", ""), out var sp) ? sp : null;
        var weekStart = Days.GetValueOrDefault(r.GetValueOrDefault("WKST", "MO"), DayOfWeek.Monday);
        var time = start.TimeOfDay;

        int produced = 0;
        bool Done(DateTime t) => t > until || (untilRule is DateTime ur && t > ur) || (count is int n && produced >= n);

        IEnumerable<DateTime> Candidates()
        {
            switch (freq)
            {
                case "DAILY":
                    for (var d = start.Date; d <= until; d = d.AddDays(interval))
                        if (byDay.Count == 0 || byDay.Any(b => b.Day == d.DayOfWeek)) yield return d + time;
                    yield break;
                case "WEEKLY":
                {
                    var days = byDay.Count > 0 ? byDay.Select(b => b.Day).Distinct().ToList() : new List<DayOfWeek> { start.DayOfWeek };
                    var week0 = start.Date.AddDays(-(((int)start.DayOfWeek - (int)weekStart + 7) % 7));
                    for (var w = week0; w <= until; w = w.AddDays(7 * interval))
                        foreach (var d in Enumerable.Range(0, 7).Select(i => w.AddDays(i)).Where(d => days.Contains(d.DayOfWeek)))
                            yield return d + time;
                    yield break;
                }
                case "MONTHLY":
                    for (var m = new DateTime(start.Year, start.Month, 1); m <= until; m = m.AddMonths(interval))
                        foreach (var d in InMonth(m, byDay, byMonthDay, setPos, start.Day)) yield return d + time;
                    yield break;
                case "YEARLY":
                    for (int y = start.Year; y <= until.Year; y += interval)
                        foreach (int month in byMonth.Count > 0 ? byMonth : new List<int> { start.Month })
                            foreach (var d in InMonth(new DateTime(y, month, 1), byDay, byMonthDay, setPos, start.Day)) yield return d + time;
                    yield break;
                default:
                    yield return start;
                    yield break;
            }
        }

        int guard = 0;
        foreach (var t in Candidates())
        {
            if (++guard > 50_000) yield break;
            if (t < start) continue;                         // the rule's first period can include days before DTSTART
            if (Done(t)) yield break;
            produced++;
            if (t >= from.AddDays(-1)) yield return t;
        }
    }

    /// <summary>The days in a month matching BYDAY (with ordinals like 2TU / -1FR), BYMONTHDAY and BYSETPOS.</summary>
    static IEnumerable<DateTime> InMonth(DateTime first, List<(int Ord, DayOfWeek Day)> byDay, List<int> byMonthDay, int? setPos, int defaultDay)
    {
        int len = DateTime.DaysInMonth(first.Year, first.Month);
        var all = Enumerable.Range(0, len).Select(i => first.AddDays(i)).ToList();
        List<DateTime> days;
        if (byMonthDay.Count > 0)
            days = byMonthDay.Select(n => n > 0 ? n : len + n + 1).Where(n => n >= 1 && n <= len).Select(n => first.AddDays(n - 1)).ToList();
        else if (byDay.Count > 0)
        {
            days = new List<DateTime>();
            foreach (var (ord, day) in byDay)
            {
                var matches = all.Where(d => d.DayOfWeek == day).ToList();
                if (ord == 0) days.AddRange(matches);
                else if (ord > 0 && ord <= matches.Count) days.Add(matches[ord - 1]);
                else if (ord < 0 && -ord <= matches.Count) days.Add(matches[matches.Count + ord]);
            }
        }
        else days = defaultDay <= len ? new List<DateTime> { first.AddDays(defaultDay - 1) } : new List<DateTime>();

        days = days.Distinct().OrderBy(d => d).ToList();
        if (setPos is int pos && days.Count > 0)
        {
            int i = pos > 0 ? pos - 1 : days.Count + pos;
            days = i >= 0 && i < days.Count ? new List<DateTime> { days[i] } : new List<DateTime>();
        }
        return days;
    }
}

/// <summary>Paste the published calendar (ICS) link. It stays in your settings file on this PC.</summary>
public sealed class LinkPrompt : Form
{
    readonly TextBox _box;
    public string Link => _box.Text.Trim();

    public LinkPrompt(string current)
    {
        Text = L.T("Calendar: free/busy link");
        RightToLeft = L.Rtl ? RightToLeft.Yes : RightToLeft.No;
        Icon = AppIcon.Shared;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(460, 176);
        var label = new Label
        {
            Text = L.T("In Outlook on the web: Settings → Calendar → Shared calendars → Publish a calendar. Pick your calendar and \"Can view when I'm busy\", then copy the ICS link and paste it here. Only busy times are read; the link stays on this PC. Leave empty to remove it."),
            AutoSize = false, Bounds = new Rectangle(12, 10, 436, 74),
        };
        _box = new TextBox { Text = current, Bounds = new Rectangle(12, 92, 436, 24) };
        var ok = new Button { Text = L.T("Save"), DialogResult = DialogResult.OK };
        var cancel = new Button { Text = L.T("Cancel"), DialogResult = DialogResult.Cancel };
        Controls.AddRange(new Control[] { label, _box, ok, cancel });
        Tones.Dialog(this, ok, cancel, y: 136);
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (_, e) =>
        {
            string v = Link;
            if (v.Length > 0 && !v.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !v.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, L.T("That doesn't look like a calendar link (it should start with https:// or webcal://)."), L.T("Calendar"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
            }
        };
    }
}
