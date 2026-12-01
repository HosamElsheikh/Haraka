using System.Text.Json;

namespace Haraka.Tests;

public sealed class SettingsTests
{
    /// <summary>A StandUp (version 2) settings file with every value changed from its default.</summary>
    const string FlatV2 = """
    {
      "SitMinutes": 45, "BreakMinutes": 2, "WorkEndMinutes": 1050, "FinisherDate": "2026-11-26", "Version": 2, "Gear": 3,
      "Progress": { "squat": { "Level": 3, "Dose": 1, "Day": "2026-11-25", "DayFeel": 1, "Settled": true, "Good": 1, "Hard": 0, "LevelUpDay": "2026-11-20", "SinceLevelUp": 4, "LastHeavy": "" } },
      "WorkStartMinutes": 480, "WaterEnabled": false, "WaterSound": false, "WaterCity": "Cairo", "WaterDate": "2026-11-26", "WaterMl": 750,
      "WaterGoalMlOverride": 1500, "WaterLat": 30.06, "WaterLon": 31.25, "WaterPlace": "Cairo, Egypt", "WaterPlaceDate": "2026-11-26", "WaterPlaceKey": "Cairo",
      "AthanEnabled": false, "AthanMethod": "Egyptian", "AthanPrayers": 6, "AthanMeetingSeconds": 15, "AthanMeetingVolume": 35,
      "AthanFile": "D:\\athan.mp3", "AthanDay": "2026-11-26", "AthanDone": "Fajr,Dhuhr", "AzkarEnabled": false, "AzkarEveningMinutes": 990,
      "AzkarMorningDate": "2026-11-26", "AzkarEveningDate": "2026-11-25", "WorkDays": 31, "PrayerHeadsUpMinutes": 15, "JumuahHeadsUpMinutes": 45,
      "LunchMinutes": 810, "EyeRest": false, "StandOnCalls": false, "DeskCheck": false, "DeskCheckWeek": "2026-W48", "WrapUp": false,
      "DayClosedDate": "2026-11-26", "RamadanMode": "Off", "CalendarUrl": "https://example.test/cal.ics", "SnoozeMinutes": 10, "MaxSnoozes": 3,
      "AwayResetMinutes": 7, "FirstRunDone": true, "NextExerciseIndex": 42, "SoundTheme": "Bells", "StatsDate": "2026-11-26", "BreaksToday": 6
    }
    """;

    [Theory]
    [InlineData(5, 30)]    // the old default: away now means half an hour
    [InlineData(45, 45)]
    public void The_old_5_minute_away_time_becomes_30(int saved, int expected)
    {
        var s = Settings.Parse($$"""{ "Version": 3, "Breaks": { "AwayResetMinutes": {{saved}} } }""", out _);
        Assert.Equal(expected, s.Breaks.AwayResetMinutes);
    }

    [Fact]
    public void A_StandUp_settings_file_upgrades_with_every_value_kept()
    {
        var s = Settings.Parse(FlatV2, out bool upgraded);
        Assert.True(upgraded);
        Assert.Equal(Settings.CurrentVersion, s.Version);

        Assert.Equal((45, 2, 10, 3, 7), (s.Breaks.SitMinutes, s.Breaks.BreakMinutes, s.Breaks.SnoozeMinutes, s.Breaks.MaxSnoozes, s.Breaks.AwayResetMinutes));
        Assert.Equal((480, 1050, 31, 810), (s.Workday.StartMinutes, s.Workday.EndMinutes, s.Workday.Days, s.Workday.LunchMinutes));
        Assert.Equal(Gear.Band | Gear.PullUpBar, s.Training.Gear);
        Assert.Equal(3, s.Training.Progress["squat"].Level);
        Assert.Equal("2026-11-20", s.Training.Progress["squat"].LevelUpDay);
        Assert.Equal((false, false, 1500), (s.Water.Enabled, s.Water.Sound, s.Water.GoalMlOverride));
        Assert.Equal(("Cairo", 30.06, 31.25, "Cairo, Egypt", "2026-11-26", "Cairo"),
            (s.Location.City, s.Location.Lat, s.Location.Lon, s.Location.Place, s.Location.PlaceDate, s.Location.PlaceKey));
        Assert.Equal((false, "Egyptian", 6, 15, 35, @"D:\athan.mp3", 15, 45),
            (s.Prayers.Athan, s.Prayers.Method, s.Prayers.AthanPrayers, s.Prayers.MeetingSeconds, s.Prayers.MeetingVolume, s.Prayers.AthanFile,
             s.Prayers.HeadsUpMinutes, s.Prayers.JumuahHeadsUpMinutes));
        Assert.Equal((false, 990), (s.Azkar.Enabled, s.Azkar.EveningMinutes));
        Assert.Equal((false, false, false, false, "Off", "https://example.test/cal.ics"),
            (s.Routine.EyeRest, s.Routine.StandOnCalls, s.Routine.DeskCheck, s.Routine.WrapUp, s.Routine.RamadanMode, s.Routine.CalendarUrl));
        Assert.Equal(("Bells", true), (s.App.SoundTheme, s.App.FirstRunDone));
        Assert.Equal(("2026-11-26", 42, "2026-11-26", 6, "2026-11-26", 750, "2026-11-26", "Fajr,Dhuhr"),
            (s.State.FinisherDate, s.State.NextExerciseIndex, s.State.StatsDate, s.State.BreaksToday, s.State.WaterDate, s.State.WaterMl, s.State.AthanDay, s.State.AthanDone));
        Assert.Equal(("2026-11-26", "2026-11-25", "2026-W48", "2026-11-26"),
            (s.State.AzkarMorningDate, s.State.AzkarEveningDate, s.State.DeskCheckWeek, s.State.DayClosedDate));
    }

    [Theory]
    [InlineData(10, 3)]   // version 2 made the long breaks short: anything over 5 minutes became 5, and 5 became 3
    [InlineData(5, 3)]
    [InlineData(2, 2)]
    public void A_version_1_file_also_gets_the_short_breaks_of_version_2(int before, int after)
    {
        var s = Settings.Parse($$"""{ "Version": 1, "BreakMinutes": {{before}} }""", out _);
        Assert.Equal(after, s.Breaks.BreakMinutes);
    }

    [Fact]
    public void A_current_file_round_trips_unchanged()
    {
        var s = Settings.Parse(FlatV2, out _);
        var again = Settings.Parse(JsonSerializer.Serialize(s), out bool upgraded);
        Assert.False(upgraded);
        Assert.Equal(JsonSerializer.Serialize(s), JsonSerializer.Serialize(again));
    }

    [Fact]
    public void Export_never_contains_private_or_recorded_data()
    {
        var json = Settings.Parse(FlatV2, out _).Export();
        foreach (var secret in new[] { "example.test", "athan.mp3", "Cairo", "30.06", "squat", "Fajr,Dhuhr", "2026-" })
            Assert.DoesNotContain(secret, json);
        Assert.Contains("\"SitMinutes\": 45", json);
    }

    [Fact]
    public void Import_takes_a_friends_preferences_but_keeps_your_own_private_data()
    {
        var friend = new Settings { Breaks = { SitMinutes = 25 }, Water = { Enabled = false }, App = { SoundTheme = "Marimba" } };
        var mine = Settings.Parse(FlatV2, out _);

        Assert.True(mine.Import(friend.Export()));

        Assert.Equal(25, mine.Breaks.SitMinutes);
        Assert.False(mine.Water.Enabled);
        Assert.Equal("Marimba", mine.App.SoundTheme);
        Assert.Equal("https://example.test/cal.ics", mine.Routine.CalendarUrl);   // kept
        Assert.Equal(@"D:\athan.mp3", mine.Prayers.AthanFile);                   // kept
        Assert.Equal("Cairo, Egypt", mine.Location.Place);                       // kept
        Assert.Equal(3, mine.Training.Progress["squat"].Level);                  // kept
    }

    [Fact]
    public void Import_refuses_a_file_that_isnt_a_Haraka_export()
    {
        var s = new Settings();
        Assert.False(s.Import("""{ "SitMinutes": 10 }"""));
        Assert.False(s.Import("not json"));
        Assert.Equal(30, s.Breaks.SitMinutes);
    }
}
