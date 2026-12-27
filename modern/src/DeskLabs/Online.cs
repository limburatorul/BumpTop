using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace DeskLabs;

/// <summary>What the widgets ask other computers for, and how an answer that didn't come is told.</summary>
static class Online
{
    // A page, a feed or a list of releases may be long; none is worth more than this.
    public static readonly HttpClient Http = Client();

    static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 8 << 20 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DeskLabs");        // GitHub answers nobody without a name
        return http;
    }

    /// <summary>True for what an answer that didn't come, or an odd one, throws.</summary>
    public static bool Failed(Exception ex) => ex is HttpRequestException or TaskCanceledException or JsonException or XmlException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException;

    public static string Trouble(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "Not found",
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } => "Refused by the server",
        HttpRequestException { StatusCode: null } or TaskCanceledException => "No answer from the internet",
        _ => "An odd answer came",
    };

    public static async Task<JsonDocument> Json(string address) => JsonDocument.Parse(await Http.GetStringAsync(address));
}

/// <summary>A country's next public holidays, from date.nager.at: only the country's two letters are sent.</summary>
sealed record Holidays((DateTime Day, string Name)[] Days)
{
    public static string? Country(string text) => text.Trim().ToUpperInvariant() is [>= 'A' and <= 'Z', >= 'A' and <= 'Z'] two ? two : null;

    public static async Task<Holidays> Ask(string country)
    {
        string answer = await Online.Http.GetStringAsync("https://date.nager.at/api/v3/NextPublicHolidays/" + country);
        if (answer.Length == 0) return new([]);
        using var doc = JsonDocument.Parse(answer);
        return Read(doc.RootElement);
    }

    /// <summary>Those the whole country has.</summary>
    public static Holidays Read(JsonElement answer) => new([.. answer.EnumerateArray().Where(h => h.GetProperty("global").GetBoolean())
        .Select(h => (h.GetProperty("date").GetDateTime().Date, h.GetProperty("localName").GetString() ?? ""))]);
}

/// <summary>How restless the earth's magnetic field is, from 0 to 9: from about 5 on the northern lights come south. NOAA's figures.</summary>
sealed record Aurora(DateTime At, double Kp, (DateTime Utc, double Kp)? Next)
{
    public static string Words(double kp) => kp switch { < 3 => "Quiet", < 4 => "Unsettled", < 5 => "Active", < 6 => "Small storm", < 7 => "Storm", < 8 => "Strong storm", _ => "Severe storm" };

    public static async Task<Aurora> Ask()
    {
        using var doc = await Online.Json("https://services.swpc.noaa.gov/products/noaa-planetary-k-index-forecast.json");
        return Read(doc.RootElement, DateTime.UtcNow);
    }

    /// <summary>Each figure is for three hours: the one of now, and the highest of those to come.</summary>
    public static Aurora Read(JsonElement answer, DateTime utc)
    {
        var all = answer.EnumerateArray().Select(k => (Utc: DateTime.SpecifyKind(k.GetProperty("time_tag").GetDateTime(), DateTimeKind.Utc), Kp: k.GetProperty("kp").GetDouble())).OrderBy(k => k.Utc).ToArray();
        var next = all.Where(k => k.Utc > utc).OrderByDescending(k => k.Kp).ThenBy(k => k.Utc).Select(k => ((DateTime, double)?)k).FirstOrDefault();
        return new(DateTime.Now, all.Last(k => k.Utc <= utc).Kp, next);
    }
}

/// <summary>Where the International Space Station is, every five minutes from <paramref name="From"/> on, as directions from the earth's middle.</summary>
sealed record Station(DateTime From, System.Numerics.Vector3[] Ways, double High)
{
    const int Step = 300, Points = 10;

    public static async Task<Station> Ask()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var doc = await Online.Json("https://api.wheretheiss.at/v1/satellites/25544/positions?timestamps=" + string.Join(',', Enumerable.Range(0, Points).Select(n => now + n * Step)));
        return Read(doc.RootElement);
    }

    public static Station Read(JsonElement answer)
    {
        var all = answer.EnumerateArray().OrderBy(p => p.GetProperty("timestamp").GetInt64()).ToArray();
        return new(DateTimeOffset.FromUnixTimeSeconds(all[0].GetProperty("timestamp").GetInt64()).UtcDateTime,
            [.. all.Select(p => OnEarth(p.GetProperty("latitude").GetDouble(), p.GetProperty("longitude").GetDouble()))], all[0].GetProperty("altitude").GetDouble());
    }

    /// <summary>On the ball of the earth: x to 90 east, y to the north pole, z to where 0, 0 is.</summary>
    public static System.Numerics.Vector3 OnEarth(double lat, double lon) { var (a, b) = ((float)(lat * Math.PI / 180), (float)(lon * Math.PI / 180)); return new(MathF.Cos(a) * MathF.Sin(b), MathF.Sin(a), MathF.Cos(a) * MathF.Cos(b)); }

    /// <summary>Between two of them along the shortest way, which is a few kilometres off at most. Null after the last.</summary>
    public System.Numerics.Vector3? Now(DateTime utc)
    {
        double at = Math.Max(0, (utc - From).TotalSeconds / Step);
        int n = (int)at;
        if (n >= Ways.Length - 1) return null;
        float u = (float)(at - n), angle = MathF.Acos(Math.Clamp(System.Numerics.Vector3.Dot(Ways[n], Ways[n + 1]), -1, 1));
        return angle < 1e-4f ? Ways[n] : (Ways[n] * MathF.Sin((1 - u) * angle) + Ways[n + 1] * MathF.Sin(u * angle)) / MathF.Sin(angle);
    }
}

/// <summary>The latest earthquakes around a place, newest first: the European-Mediterranean Seismological Centre's list.</summary>
sealed record Quakes(Quakes.One[] All)
{
    public sealed record One(string Id, DateTime Utc, double Size, string Where, double Deep);

    /// <summary>From magnitude 2.5, within 8 degrees: some 900 km.</summary>
    public static async Task<Quakes> Ask(string place)
    {
        var (_, lat, lon) = Weather.Place(place)!.Value;
        string answer = await Online.Http.GetStringAsync(string.Create(CultureInfo.InvariantCulture, $"https://www.seismicportal.eu/fdsnws/event/1/query?format=json&limit=3&minmag=2.5&maxradius=8&lat={lat:0.0}&lon={lon:0.0}"));
        if (answer.Length == 0) return new([]);     // "no content": there were none
        using var doc = JsonDocument.Parse(answer);
        return Read(doc.RootElement);
    }

    public static Quakes Read(JsonElement answer) => new([.. answer.GetProperty("features").EnumerateArray().Select(f => f.GetProperty("properties")).Select(p => new One(
        p.GetProperty("unid").GetString() ?? "", p.GetProperty("time").GetDateTime().ToUniversalTime(), p.GetProperty("mag").GetDouble(),
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase((p.GetProperty("flynn_region").GetString() ?? "").ToLowerInvariant()), Math.Abs(p.GetProperty("depth").GetDouble())))]);
}

/// <summary>What one currency costs in another: the European Central Bank's rates, one a working day, through frankfurter.dev.</summary>
sealed record Rate(string From, string To, double Now, double Before, DateTime Day)
{
    public static (string From, string To)? Pair(string text) =>
        text.ToUpperInvariant().Split([' ', '/', '-', '>'], StringSplitOptions.RemoveEmptyEntries) is [var a, var b] && Code(a) && Code(b) && a != b ? (a, b) : null;
    static bool Code(string s) => s.Length == 3 && s.All(char.IsAsciiLetterUpper);

    public static async Task<Rate> Ask(string pair)
    {
        var (from, to) = Pair(pair)!.Value;
        using var doc = await Online.Json($"https://api.frankfurter.dev/v1/{DateTime.UtcNow.AddDays(-10).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}..?base={from}&symbols={to}");
        return Read(from, to, doc.RootElement);
    }

    public static Rate Read(string from, string to, JsonElement answer)
    {
        var days = answer.GetProperty("rates").EnumerateObject().Select(d => (Day: DateTime.ParseExact(d.Name, "yyyy-MM-dd", CultureInfo.InvariantCulture), Rate: d.Value.GetProperty(to).GetDouble())).OrderBy(d => d.Day).ToArray();
        if (days.Length == 0) throw new FormatException("no rates");
        return new(from, to, days[^1].Rate, days[^Math.Min(2, days.Length)].Rate, days[^1].Day);
    }
}

/// <summary>A project on GitHub. Its downloads are those of the files of its last hundred releases.</summary>
sealed partial record Project(string Name, int Stars, long Downloads, string Latest)
{
    /// <summary>"owner/name", from that or from the page's address.</summary>
    public static string? Repo(string text) => Address().Match(text.Trim()) is { Success: true } m ? m.Groups[1].Value : null;
    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?(?:github\.com/)?([A-Za-z0-9-]+/[A-Za-z0-9._-]+?)(?:\.git)?(?:/.*)?$")] private static partial Regex Address();

    public static async Task<Project> Ask(string repo)
    {
        using var about = await Online.Json("https://api.github.com/repos/" + repo);
        using var releases = await Online.Json($"https://api.github.com/repos/{repo}/releases?per_page=100");
        return Read(about.RootElement, releases.RootElement);
    }

    public static Project Read(JsonElement about, JsonElement releases) => new(about.GetProperty("name").GetString() ?? "", about.GetProperty("stargazers_count").GetInt32(),
        releases.EnumerateArray().Sum(r => r.GetProperty("assets").EnumerateArray().Sum(a => a.GetProperty("download_count").GetInt64())),
        releases.EnumerateArray().Where(r => !r.GetProperty("prerelease").GetBoolean() && !r.GetProperty("draft").GetBoolean()).Select(r => r.GetProperty("tag_name").GetString()).FirstOrDefault() ?? "");
}

/// <summary>A site's news: its RSS or Atom feed. The titles and addresses are whatever the site wrote.</summary>
sealed partial record Paper(string Title, (string Title, string Link)[] News)
{
    public static Uri? Site(string text) =>
        Uri.TryCreate(text.Contains("://") ? text : "https://" + text, UriKind.Absolute, out var u) && Web(u) && u.Host.Contains('.') ? u : null;
    static bool Web(Uri u) => u.Scheme is "https" or "http";

    /// <summary>The feed at an address, or the one its page names.</summary>
    public static async Task<(string Address, Paper Paper)> Find(Uri site)
    {
        string text = await Online.Http.GetStringAsync(site);
        if (Named(text) is { } named && Uri.TryCreate(site, WebUtility.HtmlDecode(named), out var feed) && Web(feed)) return (feed.AbsoluteUri, await Ask(feed.AbsoluteUri));
        return (site.AbsoluteUri, Read(text));
    }

    public static async Task<Paper> Ask(string address) => Read(await Online.Http.GetStringAsync(address));

    /// <summary>What a page says in its head: link rel="alternate" type="application/rss+xml" href="...".</summary>
    public static string? Named(string page) => Links().Matches(page).Select(m => m.Value).Where(l => l.Contains("application/rss+xml") || l.Contains("application/atom+xml"))
        .Select(l => Href().Match(l)).FirstOrDefault(m => m.Success)?.Groups[1].Value;
    [GeneratedRegex(@"<link\s[^>]{1,1000}>", RegexOptions.IgnoreCase)] private static partial Regex Links();
    [GeneratedRegex(@"\shref\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase)] private static partial Regex Href();
    [GeneratedRegex("<[^>]*>")] private static partial Regex Tags();

    public static Paper Read(string xml)
    {
        // nothing outside the text is read, and its own entities are not unfolded
        using var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF', ' ', '\r', '\n')), new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        var root = XDocument.Load(reader).Root!;
        static string Plain(XElement? e) => string.Join(' ', WebUtility.HtmlDecode(Tags().Replace(e?.Value ?? "", "")).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        static XElement? Child(XElement e, string name) => e.Elements().FirstOrDefault(c => c.Name.LocalName == name);
        static string Link(XElement e) => e.Elements().Where(c => c.Name.LocalName == "link" && ((string?)c.Attribute("rel") ?? "alternate") == "alternate").Select(c => (string?)c.Attribute("href") ?? c.Value.Trim()).FirstOrDefault() ?? "";
        var news = root.Descendants().Where(e => e.Name.LocalName is "item" or "entry").Select(e => (Plain(Child(e, "title")), Link(e))).Where(n => n.Item1.Length > 0).Take(12).ToArray();
        if (news.Length == 0) throw new FormatException("no news");
        return new(Plain(Child(Child(root, "channel") ?? root, "title")), news);
    }

    /// <summary>A link that may be opened: a page, never a file or a program.</summary>
    public static string? Page(string link) => Uri.TryCreate(link, UriKind.Absolute, out var u) && Web(u) ? u.AbsoluteUri : null;
}

/// <summary>Whether a site answers: its status, 0 for no answer at all, and how long it took.</summary>
sealed record Visit(int Status, int Milliseconds, DateTime At)
{
    public static async Task<Visit> Ask(string address)
    {
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        int status = 0;
        try { using var answer = await Online.Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead); status = (int)answer.StatusCode; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }      // no answer is the answer
        return new(status, (int)System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds, DateTime.Now);
    }
}

/// <summary>What happened on a day of other years, as the English Wikipedia picks it.</summary>
sealed record Past((int Year, string Text, string Link)[] Events)
{
    public static async Task<Past> Ask(DateTime day) { using var doc = await Online.Json($"https://en.wikipedia.org/api/rest_v1/feed/onthisday/selected/{day.Month:00}/{day.Day:00}"); return Read(doc.RootElement); }

    public static Past Read(JsonElement answer)
    {
        static string Link(JsonElement e) => e.GetProperty("pages") is { ValueKind: JsonValueKind.Array } pages && pages.GetArrayLength() > 0 ? pages[0].GetProperty("content_urls").GetProperty("desktop").GetProperty("page").GetString() ?? "" : "";
        var events = answer.GetProperty("selected").EnumerateArray().Where(e => e.TryGetProperty("year", out _)).Select(e => (e.GetProperty("year").GetInt32(), e.GetProperty("text").GetString() ?? "", Link(e))).ToArray();
        return events.Length > 0 ? new(events) : throw new FormatException("nothing happened");
    }
}

/// <summary>
/// What Paddle recorded as sold in the last two weeks: per sale, when, and what of it reaches the seller after taxes, Paddle's
/// fee and refunds. Read with an API key of the user's that needs one permission, transaction.read. The key is kept
/// beside the layout, encrypted by Windows for this user, and goes to Paddle's address only.
/// </summary>
sealed partial record Sales(string Currency, (DateTime At, decimal Amount)[] All)
{
    public const int Days = 14;

    public static bool Key(string text) => KeyLike().IsMatch(text);
    [GeneratedRegex("^[A-Za-z0-9_]{20,200}$")] private static partial Regex KeyLike();

    public static void Keep(string file, string key) => File.WriteAllBytes(file, ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
    public static string? Kept(string file)
    {
        try { return File.Exists(file) ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser)) : null; }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException) { return null; }     // another user's, or damaged: it is asked for again
    }

    public static async Task<Sales> Ask(string key)
    {
        string server = key.StartsWith("pdl_sdbx_") ? "https://sandbox-api.paddle.com/" : "https://api.paddle.com/";
        string? next = $"{server}transactions?status=completed&per_page=30&billed_at[GTE]={DateTime.Today.AddDays(1 - Days).ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ}";
        var all = new List<(DateTime, decimal)>();
        string currency = "USD";
        while (next is not null)
        {
            if (!next.StartsWith(server, StringComparison.Ordinal)) throw new FormatException("the next page is somewhere else");     // the key goes nowhere else
            using var ask = new HttpRequestMessage(HttpMethod.Get, next);
            ask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var answer = await Online.Http.SendAsync(ask);
            answer.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
            next = Page(doc.RootElement, all, ref currency);
        }
        return new(currency, [.. all]);
    }

    /// <summary>Takes one page's sales; returns the address of the next one.</summary>
    public static string? Page(JsonElement page, List<(DateTime, decimal)> all, ref string currency)
    {
        foreach (var t in page.GetProperty("data").EnumerateArray())
        {
            var details = t.GetProperty("details");
            if (!details.TryGetProperty("adjusted_payout_totals", out var totals) || totals.ValueKind != JsonValueKind.Object) totals = details.GetProperty("payout_totals");
            if (totals.ValueKind != JsonValueKind.Object) continue;     // nothing was paid out for it
            var billed = t.GetProperty("billed_at");
            currency = totals.GetProperty("currency_code").GetString() ?? currency;     // the account's balance has one
            all.Add(((billed.ValueKind == JsonValueKind.Null ? t.GetProperty("created_at") : billed).GetDateTimeOffset().LocalDateTime, decimal.Parse(totals.GetProperty("earnings").GetString()!, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) / 100));
        }
        var more = page.GetProperty("meta").GetProperty("pagination");
        return more.GetProperty("has_more").GetBoolean() ? more.GetProperty("next").GetString() : null;
    }

    /// <summary>One day's sales, up to a moment of it.</summary>
    public (int Count, decimal Amount) On(DateTime upTo)
    {
        var day = All.Where(s => s.At.Date == upTo.Date && s.At <= upTo).ToArray();
        return (day.Length, day.Sum(s => s.Amount));
    }

    /// <summary>A day beside the one before: "+25%"; "new" when there was nothing to compare with.</summary>
    public static string Change(decimal now, decimal before) => before <= 0 ? now > 0 ? "new" : "" : $"{Math.Round((now - before) / before * 100):+0;-0;0}%";
}
