namespace Haraka;

/// <summary>
/// Haraka.exe --selftest &lt;file&gt;: simulates days of ratings against the progression rules and the water maths,
/// and writes PASS/FAIL lines. Uses its own in-memory settings (never touches yours).
/// </summary>
internal static class SelfTest
{
    static readonly List<string> Out = new();
    static int _fails;

    static void Check(bool ok, string what)
    {
        Out.Add($"{(ok ? "PASS" : "FAIL")}  {what}");
        if (!ok) _fails++;
    }

    public static int Run(string path)
    {
        Settings.DisableSaving = true;
        var day0 = new DateTime(2030, 1, 7, 15, 0, 0);
        DateTime now = day0;
        Ladders.Clock = () => now;
        void NextDay() => now = now.AddDays(1);

        try
        {
            // ---------- squat ladder: slow up, quick down ----------
            var s = new Settings();
            var squat = Ladders.Get("squat");
            string Cur(Settings st, Ladder l) => Ladders.Current(l, st)!.Value.Ex.Name;
            int Dose(Settings st, Ladder l) { Ladders.Current(l, st); return Ladders.State(l, st).Dose; }

            Check(Cur(s, squat) == "Squats", $"new user starts on Squats (got {Cur(s, squat)})");
            Check(Dose(s, squat) == 0, "new user starts at the first dose (5 slow reps)");

            Ladders.Record(squat, s, Feel.Okay); NextDay();
            Check(Dose(s, squat) == 0, "one Okay day: no change yet");
            Ladders.Record(squat, s, Feel.Okay); NextDay();
            Check(Dose(s, squat) == 1, $"two Okay days in a row: next dose (got {Dose(s, squat)})");
            Ladders.Record(squat, s, Feel.ReallyEasy); NextDay();
            Check(Dose(s, squat) == 2, $"Really easy: next dose straight away (got {Dose(s, squat)})");
            Ladders.Record(squat, s, Feel.Okay); NextDay();
            Ladders.Record(squat, s, Feel.Okay); NextDay();
            string afterTop = Cur(s, squat);
            Check(afterTop != "Squats", $"two good days at the top dose: next rung (got {afterTop})");
            Check(Dose(s, squat) == 0, "new rung starts at the first dose");

            Ladders.Record(squat, s, Feel.Hard); NextDay();
            Check(Cur(s, squat) == "Squats" && Dose(s, squat) == 2,
                  $"Hard right after moving up: back to the previous rung's top dose (got {Cur(s, squat)} dose {Dose(s, squat)})");

            Ladders.Record(squat, s, Feel.Hard); NextDay();
            Check(Dose(s, squat) == 2, "one Hard day (not just after a move up): hold");
            Ladders.Record(squat, s, Feel.Hard); NextDay();
            Check(Dose(s, squat) == 1, $"two Hard days in a row: one dose back (got {Dose(s, squat)})");

            // Same-day ratings: the most cautious one counts.
            Ladders.Record(squat, s, Feel.ReallyEasy);
            Ladders.Record(squat, s, Feel.Hard);
            NextDay();
            Check(Dose(s, squat) == 1, "Really easy then Hard on the same day counts as Hard (hold)");

            // Preview doesn't change anything.
            var before = Ladders.State(squat, s).Clone();
            string preview = Ladders.Preview(squat, s, Feel.ReallyEasy);
            var after = Ladders.State(squat, s);
            Check(before.Dose == after.Dose && before.Level == after.Level && before.Day == after.Day,
                  $"Preview leaves progress untouched (said: \"{preview}\")");

            // ---------- equipment ceiling ----------
            var s2 = new Settings();
            var antirot = Ladders.Get("antirot");
            var av = Ladders.Available(antirot, Gear.None).Select(a => a.Ex.Name).ToList();
            Check(!av.Contains("Banded Pallof press"), "no band: Pallof press is skipped");
            if (av.Count > 0)
            {
                Ladders.SetLevel(antirot, s2, Ladders.Available(antirot, Gear.None)[^1].Index);
                Ladders.State(antirot, s2).Dose = 2;
                string hint = Ladders.Preview(antirot, s2, Feel.ReallyEasy);
                Check(hint.Contains("band", StringComparison.OrdinalIgnoreCase),
                      $"at the top without a band, the hint names the band (\"{hint}\")");
                s2.Gear = Gear.Band;
                Check(Ladders.Available(antirot, s2.Gear).Any(a => a.Ex.Name == "Banded Pallof press"),
                      "ticking 'Resistance band' unlocks the Pallof press");
            }

            // ---------- kegels: slower (3 good days, 7-day cooldown) ----------
            var s3 = new Settings();
            var pelvic = Ladders.Get("pelvic");
            string k0 = Cur(s3, pelvic);
            for (int i = 0; i < 2; i++) { Ladders.Record(pelvic, s3, Feel.Okay); NextDay(); }
            Check(Cur(s3, pelvic) == k0, "kegels: two good days are not enough");
            Ladders.Record(pelvic, s3, Feel.Okay); NextDay();
            string k1 = Cur(s3, pelvic);
            Check(k1 != k0, $"kegels: three good days move up ({k0} → {k1})");
            for (int i = 0; i < 3; i++) { Ladders.Record(pelvic, s3, Feel.ReallyEasy); NextDay(); }
            Check(Cur(s3, pelvic) == k1, "kegels: no second move up within 7 days");

            // ---------- heavy rungs (Nordic curls) ----------
            var s4 = new Settings { Gear = Gear.FootAnchor };
            var hinge = Ladders.Get("hinge");
            int nordic = Array.IndexOf(hinge.StepNames, "Nordic curls");
            if (Ladders.Find("Nordic curls") is Exercise)
            {
                Ladders.SetLevel(hinge, s4, nordic);
                var strength = Enumerable.Range(0, 12)
                    .Select(r => Planner.Plan(r, BreakKind.Strength, s4).FirstOrDefault(p => p.Ladder?.Id == "hinge"))
                    .FirstOrDefault(p => p is not null);
                Check(strength is not null && !strength.Ex.Heavy && !strength.Rate,
                      $"strength break swaps Nordics for a lighter, unrated hinge ({strength?.Ex.Name ?? "no hinge planned"})");
                var fin = Planner.Plan(0, BreakKind.Finisher, s4).Where(p => p.Ladder?.Id == "hinge" && p.Rate).ToList();
                Check(fin.Any(p => p.Ex.Heavy), "end-of-day workout includes the Nordic curls");
                NextDay();
                var fin2 = Planner.Plan(0, BreakKind.Finisher, s4).Where(p => p.Ladder?.Id == "hinge").ToList();
                Check(fin2.All(p => !p.Ex.Heavy), "…but not again the next day (72 h rest)");
            }
            else Out.Add("SKIP  heavy-rung checks (Nordic curls not in the catalog yet)");

            // ---------- water ----------
            int baseMl = Hydration.WorkdayTargetMl(null, 8, false);
            Check(baseMl == 900, $"8 h, no weather: 900 ml (got {baseMl})");
            var hot = new WeatherNow("Test", 36, 41, 20, 45, DateTime.Now);
            int hotMl = Hydration.WorkdayTargetMl(hot, 8, true);
            Check(hotMl == 2000, $"8 h, 45° feels-like max, dry, after a workout: capped at 2000 ml (got {hotMl})");
            var mild = new WeatherNow("Test", 22, 22, 50, 24, DateTime.Now);
            Check(Hydration.WorkdayTargetMl(mild, 8, false) == 900, "mild day: no heat extra");
            var warm = new WeatherNow("Test", 28, 30, 50, 31, DateTime.Now);
            Check(Hydration.WorkdayTargetMl(warm, 8, false) == 1150, "31° feels-like: +250 ml");
            Check(Hydration.PerReminderMl(900, 8) == 100, $"hourly sip at baseline ≈ 100 ml (got {Hydration.PerReminderMl(900, 8)})");

            // ---------- every ladder rung is a real exercise (incl. push-ups, sit-ups, leg raises) ----------
            var missing = Ladders.All.SelectMany(l => l.StepNames).Where(n => Ladders.Find(n) is null).ToList();
            Check(missing.Count == 0, "every progression rung exists in the catalog" + (missing.Count > 0 ? ": " + string.Join(", ", missing) : ""));

            // ---------- prayer times: Cairo, Egyptian General Authority, 2026-11-26 (reference: Aladhan, method 5; ±2 min) ----------
            var cairo = PrayerTimes.Compute(new DateTime(2026, 11, 26), 30.0444, 31.2357, TimeSpan.FromHours(2), PrayerTimes.Find("Egyptian"));
            (string Name, DateTime Got, string Want)[] times =
            {
                ("Fajr", cairo.Fajr, "04:58"), ("Sunrise", cairo.Sunrise, "06:29"), ("Dhuhr", cairo.Dhuhr, "11:42"),
                ("Asr", cairo.Asr, "14:37"), ("Maghrib", cairo.Maghrib, "16:55"), ("Isha", cairo.Isha, "18:17"),
            };
            foreach (var (name, got, want) in times)
            {
                var w = DateTime.Parse("2026-11-26 " + want);
                Check(Math.Abs((got - w).TotalMinutes) <= 2, $"Cairo {name} {got:HH:mm} within 2 min of {want}");
            }
            Check(PrayerTimes.Resolve(PrayerTimes.Auto, "Cairo, Egypt").Name == "Egyptian", "automatic method: Egypt → Egyptian");
            Check(PrayerTimes.Resolve(PrayerTimes.Auto, "Kuwait City, Kuwait").Name == "Kuwait", "automatic method: Kuwait → Kuwait");

            // ---------- azkar: exactly the islambook.com text, character for character ----------
            // Exact (not normalized) checksums: the Quran font needs the site's own forms, e.g. alef + separate madda
            // (U+0627 U+0653) in the Quran verses rather than the combined آ (U+0622), and shadda before its vowel.
            static string SetHash(IReadOnlyList<Dhikr> set)
            {
                var sb = new System.Text.StringBuilder();
                foreach (var d in set)
                    sb.Append(string.Join('\u0001', d.Arabic, d.Source, d.Virtue)).Append('\u0001').Append(d.Count).Append('\n');
                return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
            }
            Check(AzkarData.Morning.Count == 31, $"31 morning azkar, as on islambook.com/ar/azkr/1 (got {AzkarData.Morning.Count})");
            Check(AzkarData.Evening.Count == 30, $"30 evening azkar, as on islambook.com/ar/azkr/2 (got {AzkarData.Evening.Count})");
            Check(SetHash(AzkarData.Morning) == "6828f849531eb6d9826bddca537f6700916171c72ade141b015f4feb1f9b1223", "morning azkar text identical to the site, character for character");
            Check(SetHash(AzkarData.Evening) == "21cca8336ac1ff907c2e348fc8250762887fd30b418c780b046c5a3675a4e025", "evening azkar text identical to the site, character for character");
            Check(!AzkarData.Morning[0].Arabic.Contains('آ') && AzkarData.Morning[0].Arabic.Count(ch => ch == 'ٓ') == 4,
                  "Ayat al-Kursi uses alef + madda mark (as the Quran font expects), not the combined آ");
            Check(AzkarData.Morning.Concat(AzkarData.Evening).All(d => !AzkarForm.ForQuranFont(d.Arabic + d.Source + d.Virtue).Contains((char)0x0622)),
                  "the reader draws every آ as alef + madda (so lam + آ joins in the Quran font)");
            Check(QuranFont.Family?.Name == "KFGQPC HAFS Uthmanic Script", $"Quran font loads (got {QuranFont.Family?.Name ?? "nothing"})");

            // ---------- workdays ----------
            var egypt = new Settings { WaterPlace = "Cairo, Egypt" };
            Check(WorkWeek.Mask(egypt) == WorkWeek.SunToThu, "Egypt: Sunday to Thursday are workdays");
            Check(!WorkWeek.IsWorkday(egypt, new DateTime(2026, 11, 27)) && WorkWeek.IsWorkday(egypt, new DateTime(2026, 11, 29)),
                  "Egypt: Friday 27 Nov 2026 is a day off, Sunday 29 Nov a workday");
            Check(WorkWeek.Mask(new Settings { WaterPlace = "Berlin, Germany" }) == WorkWeek.MonToFri, "Germany: Monday to Friday");
            Check(WorkWeek.Mask(new Settings { WaterPlace = "Cairo, Egypt", WorkDays = 0b1000001 }) == 0b1000001, "workdays you pick override the automatic ones");

            // ---------- Ramadan ----------
            Check(Ramadan.IsRamadan(new DateTime(2026, 3, 1), "Auto"), "1 Mar 2026 is in Ramadan 1447 (Umm al-Qura)");
            Check(!Ramadan.IsRamadan(new DateTime(2026, 11, 26), "Auto"), "26 Nov 2026 is not Ramadan");
            Check(Ramadan.IsRamadan(new DateTime(2026, 11, 26), "On") && !Ramadan.IsRamadan(new DateTime(2026, 3, 1), "Off"), "Ramadan On / Off override the calendar");
            var pday = PrayerTimes.Compute(new DateTime(2026, 3, 1), 30.0444, 31.2357, TimeSpan.FromHours(2), PrayerTimes.Find("Egyptian"));
            Check(Ramadan.Fasting(pday.Dhuhr, pday) && !Ramadan.Fasting(pday.Maghrib.AddMinutes(1), pday) && !Ramadan.Fasting(pday.Fajr.AddMinutes(-1), pday),
                  "fasting from Fajr to Maghrib");

            // ---------- calendar (ICS) ----------
            var eg = TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");
            DateTime Eg(int d, int h, int m) => TimeZoneInfo.ConvertTime(new DateTime(2030, 11, d, h, m, 0), eg, TimeZoneInfo.Local);
            DateTime Utc(int d, int h, int m) => new DateTime(2030, 11, d, h, m, 0, DateTimeKind.Utc).ToLocalTime();
            string ics = string.Join("\r\n", new[]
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
            var blocks = CalendarFeed.Parse(ics, new DateTime(2030, 11, 10), new DateTime(2030, 11, 15));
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
            Check(blocks.SequenceEqual(expected),
                  "calendar: one-off (UTC), weekly with a cancelled and a moved instance, every-other-day, 2nd-Tuesday monthly; " +
                  "all-day / free / cancelled / transparent ignored" +
                  (blocks.SequenceEqual(expected) ? "" : $" (got {string.Join(", ", blocks.Select(b => $"{b.Start:dd HH:mm}-{b.End:HH:mm}"))})"));
            var weekly18 = CalendarFeed.Parse(ics, new DateTime(2030, 11, 18), new DateTime(2030, 11, 22)).Count(b => b.Start == Eg(18, 10, 0) || b.Start == Eg(20, 10, 0));
            Check(weekly18 == 2 && !CalendarFeed.Parse(ics, new DateTime(2030, 11, 25), new DateTime(2030, 11, 26)).Any(b => b.Start == Eg(25, 10, 0)),
                  "calendar: COUNT=6 gives the 18th and 20th, and stops before the 25th");
            Check(CalendarFeed.ParseDuration("PT1H30M") == TimeSpan.FromMinutes(90) && CalendarFeed.ParseDuration("P1DT2H") == TimeSpan.FromHours(26),
                  "calendar: durations");
            var run = CalendarFeed.Run(new[]
            {
                new BusyBlock(new DateTime(2030, 1, 1, 14, 0, 0), new DateTime(2030, 1, 1, 15, 0, 0)),
                new BusyBlock(new DateTime(2030, 1, 1, 15, 5, 0), new DateTime(2030, 1, 1, 16, 0, 0)),
                new BusyBlock(new DateTime(2030, 1, 1, 16, 30, 0), new DateTime(2030, 1, 1, 17, 0, 0)),
            }, new BusyBlock(new DateTime(2030, 1, 1, 14, 0, 0), new DateTime(2030, 1, 1, 15, 0, 0)));
            Check(run.End == new DateTime(2030, 1, 1, 16, 0, 0), "calendar: back-to-back meetings (5-minute gap) are one run; a 30-minute gap ends it");

            // ---------- history: the week in numbers ----------
            var hs = new Settings();
            History.UseForTests(new List<DayRecord>
            {
                new() { Date = "2030-01-01", Breaks = 8, Skipped = 1, ExerciseSeconds = 1200, WaterMl = 1500, Workout = true, Walks = 1, LevelsAtStart = new() { ["squat"] = 1 } },
                new() { Date = "2030-01-03", Breaks = 6, ExerciseSeconds = 900, WaterMl = 1000, LevelsAtStart = new() { ["squat"] = 1 } },
                new() { Date = "2030-01-09", Breaks = 2, LevelsAtStart = new() { ["squat"] = 2 } },
            });
            var wk = History.Week(hs, today: new DateTime(2030, 1, 7));
            Check(wk.Days == 2 && wk.Breaks == 14 && wk.Skipped == 1 && wk.ActiveMinutes == 35 && wk.AvgWaterMl == 1250 && wk.Workouts == 1 && wk.Walks == 1,
                  $"week summary adds up (got {History.Describe(wk)})");
            Check(wk.LevelUps == 1, $"week summary counts a squat level-up (got {wk.LevelUps})");

            // ---------- the shared window icon survives windows being disposed ----------
            using (var f1 = new Form { Icon = AppIcon.Shared }) { _ = f1.Handle; }
            using (var f2 = new Form { Icon = AppIcon.Shared }) { _ = f2.Handle; }
            bool iconAlive;
            try { iconAlive = AppIcon.Shared.Handle != IntPtr.Zero && AppIcon.Shared.ToBitmap() is not null; }
            catch { iconAlive = false; }
            Check(iconAlive, "shared window icon still usable after windows using it are disposed");

            // ---------- plans build for every kind of break and equipment set ----------
            foreach (var gear in new[] { Gear.None, Gear.Band, Gear.PullUpBar | Gear.DipBars | Gear.Band | Gear.AbWheel | Gear.Bench | Gear.FootAnchor | Gear.Table })
                foreach (var kind in Enum.GetValues<BreakKind>())
                    for (int r = 0; r < 8; r++)
                    {
                        var plan = Planner.Plan(r, kind, new Settings { Gear = gear });
                        bool ok = plan.Count >= 2 && plan.All(p => (p.Ex.Needs & ~gear) == 0);
                        if (!ok) Check(false, $"plan {kind} round {r} with {GearInfo.Describe(gear)}");
                    }
            Check(true, "every break plan has exercises and only uses equipment you have");
        }
        catch (Exception ex)
        {
            Check(false, "exception: " + ex);
        }
        finally
        {
            Ladders.Clock = () => DateTime.Now;
        }

        Out.Add(_fails == 0 ? "ALL PASSED" : $"{_fails} FAILED");
        File.WriteAllLines(path, Out);
        return _fails;
    }
}
