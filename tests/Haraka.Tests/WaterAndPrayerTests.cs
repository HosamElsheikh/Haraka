namespace Haraka.Tests;

public sealed class WaterTests
{
    [Fact] public void Eight_hours_without_weather_is_900_ml() => Assert.Equal(900, Hydration.WorkdayTargetMl(null, 8, false));

    [Fact]
    public void Very_hot_dry_day_after_a_workout_is_capped_at_2_litres() =>
        Assert.Equal(2000, Hydration.WorkdayTargetMl(new WeatherNow("Test", 36, 41, 20, 45, DateTime.Now), 8, true));

    [Fact]
    public void Mild_day_adds_nothing() =>
        Assert.Equal(900, Hydration.WorkdayTargetMl(new WeatherNow("Test", 22, 22, 50, 24, DateTime.Now), 8, false));

    [Fact]
    public void Feels_like_31_degrees_adds_250_ml() =>
        Assert.Equal(1150, Hydration.WorkdayTargetMl(new WeatherNow("Test", 28, 30, 50, 31, DateTime.Now), 8, false));

    [Fact] public void Hourly_sip_at_baseline_is_about_100_ml() => Assert.Equal(100, Hydration.PerReminderMl(900, 8));
}

public sealed class PrayerTests
{
    // Reference: Aladhan, Cairo, Egyptian General Authority (method 5), 26 Nov 2026. Allowed difference: 2 minutes.
    [Theory]
    [InlineData("Fajr", "04:58")]
    [InlineData("Sunrise", "06:29")]
    [InlineData("Dhuhr", "11:42")]
    [InlineData("Asr", "14:37")]
    [InlineData("Maghrib", "16:55")]
    [InlineData("Isha", "18:17")]
    public void Cairo_times_match_the_reference(string name, string want)
    {
        var day = PrayerTimes.Compute(new DateTime(2026, 11, 26), 30.0444, 31.2357, TimeSpan.FromHours(2), PrayerTimes.Find("Egyptian"));
        var got = name switch
        {
            "Fajr" => day.Fajr, "Sunrise" => day.Sunrise, "Dhuhr" => day.Dhuhr,
            "Asr" => day.Asr, "Maghrib" => day.Maghrib, _ => day.Isha,
        };
        var expected = DateTime.Parse("2026-11-26 " + want);
        Assert.InRange((got - expected).TotalMinutes, -2, 2);
    }

    [Theory]
    [InlineData("Cairo, Egypt", "Egyptian")]
    [InlineData("Kuwait City, Kuwait", "Kuwait")]
    [InlineData("Riyadh, Saudi Arabia", "Umm al-Qura (Makkah)")]
    [InlineData("Berlin, Germany", "Muslim World League")]
    public void Automatic_method_follows_the_country(string place, string method) =>
        Assert.Equal(method, PrayerTimes.Resolve(PrayerTimes.Auto, place).Name);

    [Fact]
    public void On_Fridays_Dhuhr_is_Jumuah()
    {
        Assert.Equal("Jumu'ah", PrayerCoach.Name(Prayer.Dhuhr, new DateTime(2026, 11, 27)));
        Assert.Equal("Dhuhr", PrayerCoach.Name(Prayer.Dhuhr, new DateTime(2026, 11, 26)));
        Assert.Equal("Asr", PrayerCoach.Name(Prayer.Asr, new DateTime(2026, 11, 27)));
    }

    [Fact]
    public void The_built_in_athan_unpacks_whole_and_never_into_your_settings()
    {
        var repoCopy = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Haraka", "Athan", "athan.mp3");
        if (!File.Exists(repoCopy)) return;   // a build without the recording: nothing to check
        Assert.True(AthanPlayer.Bundled);
        var path = AthanPlayer.Unpack();
        Assert.NotNull(path);
        Assert.StartsWith(Path.GetTempPath(), path);   // tests don't save settings, so it goes to temp
        Assert.Equal(File.ReadAllBytes(repoCopy), File.ReadAllBytes(path!));
    }
}
