namespace Haraka.Tests;

/// <summary>Reading a published free/busy calendar (ICS) the way Outlook writes it.</summary>
public sealed class CalendarTests
{
    static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");
    static DateTime Eg(int d, int h, int m) => TimeZoneInfo.ConvertTime(new DateTime(2030, 11, d, h, m, 0), Cairo, TimeZoneInfo.Local);
    static DateTime Utc(int d, int h, int m) => new DateTime(2030, 11, d, h, m, 0, DateTimeKind.Utc).ToLocalTime();

    static readonly string Ics = string.Join("\r\n", new[]
    {
        "BEGIN:VCALENDAR", "VERSION:2.0",
        // a one-off meeting in UTC, with a reminder and a folded line
        "BEGIN:VEVENT", "UID:one", "DTSTART:20301111T070000Z", "DTEND:20301111T073000Z", "SUMMARY:Bu", " sy",
        "BEGIN:VALARM", "TRIGGER:-PT15M", "ACTION:DISPLAY", "END:VALARM", "END:VEVENT",
        // weekly Mon + Wed 10:00-10:30 Cairo time, 6 times; the 6th Nov one cancelled, the 11th Nov one moved to 15:00
        "BEGIN:VEVENT", "UID:weekly", "DTSTART;TZID=Egypt Standard Time:20301104T100000", "DTEND;TZID=Egypt Standard Time:20301104T103000",
        "RRULE:FREQ=WEEKLY;BYDAY=MO,WE;COUNT=6", "EXDATE;TZID=Egypt Standard Time:20301106T100000", "END:VEVENT",
        "BEGIN:VEVENT", "UID:weekly", "RECURRENCE-ID;TZID=Egypt Standard Time:20301111T100000",
        "DTSTART;TZID=Egypt Standard Time:20301111T150000", "DTEND;TZID=Egypt Standard Time:20301111T153000", "END:VEVENT",
        // every second day 08:00 Cairo, until the 14th
        "BEGIN:VEVENT", "UID:daily", "DTSTART;TZID=Egypt Standard Time:20301108T080000", "DURATION:PT15M",
        "RRULE:FREQ=DAILY;INTERVAL=2;UNTIL=20301114T235959Z", "END:VEVENT",
        // second Tuesday of every month, 12:00-13:00 Cairo
        "BEGIN:VEVENT", "UID:monthly", "DTSTART;TZID=Egypt Standard Time:20300108T120000", "DTEND;TZID=Egypt Standard Time:20300108T130000",
        "RRULE:FREQ=MONTHLY;BYDAY=TU;BYSETPOS=2", "END:VEVENT",
        // not busy: all-day, free, cancelled, transparent
        "BEGIN:VEVENT", "UID:allday", "DTSTART;VALUE=DATE:20301112", "DTEND;VALUE=DATE:20301113", "END:VEVENT",
        "BEGIN:VEVENT", "UID:free", "DTSTART:20301112T100000Z", "DTEND:20301112T110000Z", "X-MICROSOFT-CDO-BUSYSTATUS:FREE", "END:VEVENT",
        "BEGIN:VEVENT", "UID:cancel", "DTSTART:20301112T120000Z", "DTEND:20301112T130000Z", "STATUS:CANCELLED", "END:VEVENT",
        "BEGIN:VEVENT", "UID:transp", "DTSTART:20301112T140000Z", "DTEND:20301112T150000Z", "TRANSP:TRANSPARENT", "END:VEVENT",
        "END:VCALENDAR",
    });

    [Fact]
    public void Busy_blocks_include_recurring_moved_and_cancelled_meetings_correctly()
    {
        var blocks = CalendarFeed.Parse(Ics, new DateTime(2030, 11, 10), new DateTime(2030, 11, 15));
        var expected = new List<BusyBlock>
        {
            new(Eg(10, 8, 0), Eg(10, 8, 15)),
            new(Utc(11, 7, 0), Utc(11, 7, 30)),
            new(Eg(11, 15, 0), Eg(11, 15, 30)),          // the moved Monday meeting (not at 10:00)
            new(Eg(12, 8, 0), Eg(12, 8, 15)),
            new(Eg(12, 12, 0), Eg(12, 13, 0)),           // 2nd Tuesday of November 2030
            new(Eg(13, 10, 0), Eg(13, 10, 30)),
            new(Eg(14, 8, 0), Eg(14, 8, 15)),
        }.OrderBy(b => b.Start).ToList();
        Assert.Equal(expected, blocks);
    }

    [Fact]
    public void Count_limit_gives_the_18th_and_20th_and_stops_before_the_25th()
    {
        var week = CalendarFeed.Parse(Ics, new DateTime(2030, 11, 18), new DateTime(2030, 11, 22));
        Assert.Contains(week, b => b.Start == Eg(18, 10, 0));
        Assert.Contains(week, b => b.Start == Eg(20, 10, 0));
        Assert.DoesNotContain(CalendarFeed.Parse(Ics, new DateTime(2030, 11, 25), new DateTime(2030, 11, 26)), b => b.Start == Eg(25, 10, 0));
    }

    [Fact]
    public void A_rule_that_never_matches_finishes_instead_of_hanging()
    {
        string never = string.Join("\r\n", "BEGIN:VCALENDAR", "BEGIN:VEVENT", "UID:x",
            "DTSTART:20300101T100000Z", "DTEND:20300101T110000Z", "RRULE:FREQ=YEARLY;BYMONTH=2;BYMONTHDAY=30", "END:VEVENT", "END:VCALENDAR");
        Assert.Empty(CalendarFeed.Parse(never, new DateTime(2030, 11, 1), new DateTime(2030, 11, 30)));
    }

    [Theory]
    [InlineData("PT1H30M", 90)]
    [InlineData("P1DT2H", 26 * 60)]
    [InlineData("PT15M", 15)]
    public void Durations(string iso, int minutes) => Assert.Equal(TimeSpan.FromMinutes(minutes), CalendarFeed.ParseDuration(iso));

    [Fact]
    public void Back_to_back_meetings_form_one_run_until_a_real_gap()
    {
        var first = new BusyBlock(new DateTime(2030, 1, 1, 14, 0, 0), new DateTime(2030, 1, 1, 15, 0, 0));
        var run = CalendarFeed.Run(new[]
        {
            first,
            new BusyBlock(new DateTime(2030, 1, 1, 15, 5, 0), new DateTime(2030, 1, 1, 16, 0, 0)),    // 5-minute gap: same run
            new BusyBlock(new DateTime(2030, 1, 1, 16, 30, 0), new DateTime(2030, 1, 1, 17, 0, 0)),   // 30-minute gap: new run
        }, first);
        Assert.Equal(new DateTime(2030, 1, 1, 16, 0, 0), run.End);
    }
}
