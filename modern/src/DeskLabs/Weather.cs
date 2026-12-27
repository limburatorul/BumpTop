using System.Globalization;
using System.Text.Json;

namespace DeskLabs;

/// <summary>What the weather widget shows: now, and the days after. The codes are the WMO's, as Open-Meteo gives them.</summary>
sealed record Forecast(string Place, int Degrees, int Code, bool Day, DateTime At, (DayOfWeek Day, int Code, int High, int Low)[] Days);

/// <summary>When the sun rises and sets in a place, by its own clocks, which are <paramref name="Offset"/> from UTC. A day of no light or of nothing else has neither.</summary>
sealed record Daylight(TimeSpan Offset, (DateTime Rise, DateTime Set, TimeSpan Long)[] Days)
{
    public DateTime Now => DateTime.UtcNow + Offset;
    public (DateTime Rise, DateTime Set, TimeSpan Long)? On(DateTime day) => Days.Where(d => d.Rise.Date == day.Date).Select(d => ((DateTime, DateTime, TimeSpan)?)d).FirstOrDefault();
}

/// <summary>How likely rain or snow is, hour by hour, in percent.</summary>
sealed record Rain(DateTime At, TimeSpan Offset, (DateTime Hour, int Chance)[] Hours)
{
    /// <summary>From how much on an umbrella is worth carrying.</summary>
    public const int Likely = 40;
    public (DateTime Hour, int Chance)[] Next(DateTime utc) => [.. Hours.Where(h => h.Hour.AddHours(1) > utc + Offset).Take(12)];
}

/// <summary>The air, by the European index: the lower the better.</summary>
sealed record Air(DateTime At, int Index, double Fine, double Coarse)
{
    public string Words => Index switch { < 20 => "Good", < 40 => "Fair", < 60 => "Moderate", < 80 => "Poor", < 100 => "Very poor", _ => "Extremely poor" };
}

/// <summary>The wind, in the units used here; <paramref name="From"/> in degrees clockwise from the north.</summary>
sealed record Wind(DateTime At, int Speed, int Gust, int From)
{
    public string Side => new[] { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" }[(int)MathF.Round((From % 360 + 360) % 360 / 45f) % 8];
    public static string Unit => RegionInfo.CurrentRegion.IsMetric ? "km/h" : "mph";
}

/// <summary>
/// Open-Meteo, as Frostpane asks it: no key, no account. It is asked only once the user has typed a place, and only that
/// place is sent. A place is kept as "name|latitude|longitude".
/// </summary>
static class Weather
{
    public static (string Name, double Lat, double Lon)? Place(string text) =>
        text.Split('|') is [var name, var a, var b] && double.TryParse(a, CultureInfo.InvariantCulture, out double lat) && double.TryParse(b, CultureInfo.InvariantCulture, out double lon)
        && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180 ? (name, lat, lon) : null;

    /// <summary>The place a name means, or null when there is none; with <paramref name="zone"/> as "name|time zone", for a clock.</summary>
    public static async Task<string?> Find(string name, bool zone = false)
    {
        using var doc = await Online.Json("https://geocoding-api.open-meteo.com/v1/search?count=1&format=json&language=en&name=" + Uri.EscapeDataString(name));
        if (!doc.RootElement.TryGetProperty("results", out var found) || found.GetArrayLength() == 0) return null;
        string there = found[0].GetProperty("name").GetString()!.Replace('|', ' ');
        return zone ? $"{there}|{found[0].GetProperty("timezone").GetString()}"
            : string.Create(CultureInfo.InvariantCulture, $"{there}|{found[0].GetProperty("latitude").GetDouble()}|{found[0].GetProperty("longitude").GetDouble()}");
    }

    /// <summary>What time it is in a clock's place, kept as "name|time zone"; here, when none was chosen.</summary>
    public static (string Name, DateTime Now) Clock(string text) =>
        text.Split('|') is [var name, var id] && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? (name, TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone)) : ("", DateTime.Now);

    /// <summary>One of Open-Meteo's answers about a place, in the place's own time.</summary>
    static Task<JsonDocument> About(string place, string what, string server = "api.open-meteo.com/v1/forecast")
    {
        var (_, lat, lon) = Place(place)!.Value;
        return Online.Json(string.Create(CultureInfo.InvariantCulture, $"https://{server}?latitude={lat}&longitude={lon}&timezone=auto&") + what);
    }
    static TimeSpan Offset(JsonElement answer) => TimeSpan.FromSeconds(answer.GetProperty("utc_offset_seconds").GetInt32());
    static DateTime[] Times(JsonElement list) => [.. list.EnumerateArray().Select(t => DateTime.ParseExact(t.GetString()!, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture))];

    public static async Task<Daylight> Sun(string place) { using var doc = await About(place, "daily=sunrise,sunset,daylight_duration&forecast_days=3"); return Sun(doc.RootElement); }
    public static Daylight Sun(JsonElement answer)
    {
        var daily = answer.GetProperty("daily");
        return new(Offset(answer), [.. Times(daily.GetProperty("sunrise")).Zip(Times(daily.GetProperty("sunset")), daily.GetProperty("daylight_duration").EnumerateArray().Select(s => TimeSpan.FromSeconds(s.GetDouble())))]);
    }

    public static async Task<Rain> Showers(string place) { using var doc = await About(place, "hourly=precipitation_probability&forecast_hours=14"); return Showers(doc.RootElement); }
    public static Rain Showers(JsonElement answer)
    {
        var hourly = answer.GetProperty("hourly");
        return new(DateTime.Now, Offset(answer), [.. Times(hourly.GetProperty("time")).Zip(hourly.GetProperty("precipitation_probability").EnumerateArray().Select(p => p.GetInt32()))]);
    }

    public static async Task<Air> Quality(string place) { using var doc = await About(place, "current=european_aqi,pm2_5,pm10", "air-quality-api.open-meteo.com/v1/air-quality"); return Quality(doc.RootElement); }
    public static Air Quality(JsonElement answer)
    {
        var now = answer.GetProperty("current");
        return new(DateTime.Now, (int)Math.Round(now.GetProperty("european_aqi").GetDouble()), now.GetProperty("pm2_5").GetDouble(), now.GetProperty("pm10").GetDouble());
    }

    public static async Task<Wind> Wind(string place) { using var doc = await About(place, "current=wind_speed_10m,wind_gusts_10m,wind_direction_10m&wind_speed_unit=" + (RegionInfo.CurrentRegion.IsMetric ? "kmh" : "mph")); return Blows(doc.RootElement); }
    public static Wind Blows(JsonElement answer)
    {
        var now = answer.GetProperty("current");
        int Whole(string what) => (int)Math.Round(now.GetProperty(what).GetDouble());
        return new(DateTime.Now, Whole("wind_speed_10m"), Whole("wind_gusts_10m"), Whole("wind_direction_10m"));
    }

    public static async Task<Forecast> Ask(string place)
    {
        var (_, lat, lon) = Place(place)!.Value;
        return Read(place, await Online.Http.GetStringAsync(string.Create(CultureInfo.InvariantCulture, $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}")
            + "&current=temperature_2m,weather_code,is_day&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=5"
            + (RegionInfo.CurrentRegion.IsMetric ? "" : "&temperature_unit=fahrenheit")));
    }

    public static Forecast Read(string place, string json)
    {
        using var doc = JsonDocument.Parse(json);
        JsonElement now = doc.RootElement.GetProperty("current"), daily = doc.RootElement.GetProperty("daily");
        static int Whole(JsonElement e) => (int)Math.Round(e.GetDouble());
        JsonElement time = daily.GetProperty("time"), code = daily.GetProperty("weather_code"), high = daily.GetProperty("temperature_2m_max"), low = daily.GetProperty("temperature_2m_min");
        int days = new[] { time, code, high, low }.Min(e => e.GetArrayLength());
        return new(place, Whole(now.GetProperty("temperature_2m")), now.GetProperty("weather_code").GetInt32(), now.GetProperty("is_day").GetInt32() == 1, DateTime.Now,
            [.. Enumerable.Range(0, days).Select(n => (DateTime.Parse(time[n].GetString()!, CultureInfo.InvariantCulture).DayOfWeek, code[n].GetInt32(), Whole(high[n]), Whole(low[n])))]);
    }

    public static string Words(int code) => code switch
    {
        0 => "Clear sky", 1 or 2 => "Partly cloudy", 3 => "Overcast", 45 or 48 => "Fog", >= 51 and <= 57 => "Drizzle",
        >= 61 and <= 67 or >= 80 and <= 82 => "Rain", >= 71 and <= 77 or 85 or 86 => "Snow", >= 95 => "Thunderstorm", _ => "Cloudy",
    };
}
