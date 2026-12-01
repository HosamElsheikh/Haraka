using System.Globalization;
using System.Text.Json;

namespace Haraka;

/// <summary>Conditions where you are, used to size the day's water target.</summary>
public sealed record WeatherNow(
    string Place,
    double TempC,
    double FeelsLikeC,
    double HumidityPct,
    double TodayMaxFeelsLikeC,
    DateTime FetchedAt,
    int Code = -1,          // WMO weather code from Open-Meteo (-1 = unknown)
    bool IsDay = true)
{
    /// <summary>What the sky is doing, from the WMO code.</summary>
    public Sky Sky => Code switch
    {
        0 or 1 => Sky.Clear,
        2 => Sky.PartlyCloudy,
        3 => Sky.Cloudy,
        45 or 48 => Sky.Fog,
        >= 51 and <= 67 or >= 80 and <= 82 => Sky.Rain,
        >= 71 and <= 77 or 85 or 86 => Sky.Snow,
        >= 95 => Sky.Storm,
        _ => Sky.Unknown,
    };

    /// <summary>"Sunny", "Partly cloudy", "Rain"... (translated); empty if unknown.</summary>
    public string Condition => Sky switch
    {
        Sky.Clear => IsDay ? L.T("Sunny") : L.T("Clear"),
        Sky.PartlyCloudy => L.T("Partly cloudy"),
        Sky.Cloudy => L.T("Cloudy"),
        Sky.Fog => L.T("Foggy"),
        Sky.Rain => Code is >= 51 and <= 57 ? L.T("Drizzle") : L.T("Rain"),
        Sky.Snow => L.T("Snow"),
        Sky.Storm => L.T("Thunderstorm"),
        _ => "",
    };
}

public enum Sky { Unknown, Clear, PartlyCloudy, Cloudy, Fog, Rain, Snow, Storm }

/// <summary>
/// Looks up your approximate location (from the internet connection, or a city you typed) and the current weather.
/// Location: ipwho.is, falling back to freeipapi.com and GeoJS (no keys, no sign-up). Weather and city search:
/// Open-Meteo.com (CC BY 4.0). Nothing about you is sent except what any web request reveals (your IP address) and,
/// if you typed one, the city name.
/// </summary>
public static class WeatherService
{
    public const string Credits = "Weather data by Open-Meteo.com (CC BY 4.0) · location by ipwho.is / freeipapi.com / GeoJS";

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Haraka/1.0");   // generic; some services block default library agents
        return h;
    }

    public sealed record Place(double Lat, double Lon, string Name, bool MaybeWrong = false);

    /// <summary>Approximate location from the PC's public IP. Tries a few free, key-less services in turn.</summary>
    public static async Task<Place?> LocateByIpAsync()
    {
        // ipwho.is (1,000/day per IP): { success, message?, city, country, latitude, longitude }
        var p = await TryAsync("https://ipwho.is/?fields=success,message,city,region,country,country_code,latitude,longitude&lang=en",
            root => root.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.False ? null
                  : Make(root, "latitude", "longitude", Str(root, "city"), Str(root, "country")));
        if (p is not null) return p;

        // freeipapi.com v1 (60/min): { cityName, countryName, latitude, longitude, isProxy }
        p = await TryAsync("https://free.freeipapi.com/api/v1/json", root =>
        {
            var place = Make(root, "latitude", "longitude", Str(root, "cityName"), Str(root, "countryName"));
            bool proxy = root.TryGetProperty("isProxy", out var px) && px.ValueKind == JsonValueKind.True;
            return place is null ? null : place with { MaybeWrong = proxy };
        });
        if (p is not null) return p;

        // GeoJS: { city, country, latitude: "..", longitude: ".." } (coordinates come as strings)
        return await TryAsync("https://get.geojs.io/v1/ip/geo.json", root =>
            Make(root, "latitude", "longitude", Str(root, "city"), Str(root, "country")));
    }

    /// <summary>Turns a typed city ("Kuwait City" or "Paris, France") into coordinates (Open-Meteo geocoding).</summary>
    public static Task<Place?> GeocodeAsync(string city) =>
        TryAsync($"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city.Trim())}&count=1&language=en&format=json",
            root =>
            {
                // No match = the "results" key is simply missing.
                if (!root.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) return null;
                var r = results[0];
                return Make(r, "latitude", "longitude", Str(r, "name"), Str(r, "country"));
            });

    /// <summary>Current temperature, feels-like temperature, humidity and today's maximum feels-like temperature.</summary>
    public static Task<WeatherNow?> CurrentAsync(Place place)
    {
        string lat = place.Lat.ToString("0.##", CultureInfo.InvariantCulture);
        string lon = place.Lon.ToString("0.##", CultureInfo.InvariantCulture);
        string url = $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}" +
                     "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day" +
                     "&daily=apparent_temperature_max&timezone=auto&forecast_days=1";
        return TryAsync(url, root =>
        {
            if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.True) return null;
            var cur = root.GetProperty("current");
            double feels = cur.GetProperty("apparent_temperature").GetDouble();
            double max = feels;
            if (root.TryGetProperty("daily", out var daily) &&
                daily.TryGetProperty("apparent_temperature_max", out var arr) && arr.GetArrayLength() > 0 &&
                arr[0].ValueKind == JsonValueKind.Number)
                max = arr[0].GetDouble();
            return new WeatherNow(place.Name,
                cur.GetProperty("temperature_2m").GetDouble(),
                feels,
                cur.GetProperty("relative_humidity_2m").GetDouble(),
                max,
                DateTime.Now,
                cur.TryGetProperty("weather_code", out var code) && code.ValueKind == JsonValueKind.Number ? code.GetInt32() : -1,
                !cur.TryGetProperty("is_day", out var day) || day.ValueKind != JsonValueKind.Number || day.GetInt32() == 1);
        });
    }

    // ---------- helpers ----------

    static async Task<T?> TryAsync<T>(string url, Func<JsonElement, T?> read) where T : class
    {
        try
        {
            using var resp = await Http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return null;   // includes 429 rate limits: just fall through to the next source
            await using var stream = await resp.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            return read(doc.RootElement);
        }
        catch
        {
            return null;   // offline, blocked or an unexpected format: water reminders fall back to defaults
        }
    }

    static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static double? Num(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        if (v.ValueKind == JsonValueKind.String &&
            double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
        return null;
    }

    static Place? Make(JsonElement e, string latName, string lonName, string city, string country)
    {
        if (Num(e, latName) is not double lat || Num(e, lonName) is not double lon) return null;
        if (lat is < -90 or > 90 || lon is < -180 or > 180) return null;
        string name = string.Join(", ", new[] { city, country }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return new Place(lat, lon, name.Length > 0 ? name : "your area");
    }
}
