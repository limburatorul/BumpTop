// What decides whether a downloaded file is run, and what the widgets work out: dotnet run --project tests\DeskLabs.Check
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DeskLabs;

int wrong = 0;
void Check(bool good, string what) { Console.WriteLine($"{(good ? "ok  " : "BAD ")} {what}"); if (!good) wrong++; }
bool Refused(string json) { try { Updater.Parse(json); return false; } catch (Exception ex) when (Updater.Failed(ex)) { return true; } }

byte[] setup = [.. Enumerable.Range(0, 5000).Select(n => (byte)n)];
string sha = Convert.ToHexString(SHA256.HashData(setup)).ToLowerInvariant();
string Json(string tag = "v9.1.0", string name = "DeskLabs-v9.1.0-setup.exe", string repo = "limburatorul/desk-labs", string? digest = null, long size = 5000) =>
    JsonSerializer.Serialize(new { tag_name = tag, assets = new[] { new { name, browser_download_url = $"https://github.com/{repo}/releases/download/{tag}/{name}", digest = digest ?? "sha256:" + sha, size } } });

var release = Updater.Parse(Json());
Check(release.Version == new Version(9, 1, 0) && release.Sha256 == sha && release.Size == 5000, "a good release is read");
Check(Refused(Json(tag: "latest")), "a tag that is no version: refused");
Check(Refused(Json(name: "Other-setup.exe")), "no installer: refused");
Check(Refused(Json(repo: "someone/desk-labs")), "an installer from another repository: refused");
Check(Refused(Json(digest: "")) && Refused(Json(digest: "sha256:" + new string('z', 64))), "no SHA-256: refused");
Check(Refused(Json(size: 0)), "no size: refused");
Check(Refused("{}") && Refused("no json"), "an odd answer: refused");

string file = Path.GetTempFileName();
File.WriteAllBytes(file, setup);
using (var open = await Updater.Open(file, release)) Check(open is not null, "the published file is taken");
setup[100] ^= 1;
File.WriteAllBytes(file, setup);
Check(await Updater.Open(file, release) is null && !File.Exists(file), "one byte changed: refused and deleted");

// ---------- the widgets ----------

bool NoForecast(string json) { try { Weather.Read("a|1|2", json); return false; } catch (Exception ex) when (Online.Failed(ex)) { return true; } }
const string sky = """{"current":{"temperature_2m":7.8,"weather_code":3,"is_day":0},"daily":{"time":["2026-12-26","2026-12-27"],"weather_code":[63,61],"temperature_2m_max":[8.1,7.6],"temperature_2m_min":[4.5,-2.9]}}""";
var f = Weather.Read("Oslo|59.9|10.7", sky);
Check(f is { Degrees: 8, Code: 3, Day: false, Days.Length: 2 } && f.Days[1] == (DayOfWeek.Sunday, 61, 8, -3), "a forecast is read");
Check(NoForecast("{}") && NoForecast("no json") && NoForecast("[]") && NoForecast(sky.Replace("7.8", "null")) && NoForecast(sky.Replace("2026-12-26", "soon")) && NoForecast(sky.Replace("[63,61]", "63")), "an odd forecast: refused");
Check(Weather.Place("Oslo|59.9|10.7") is { Name: "Oslo", Lat: 59.9 } && Weather.Place("") is null && Weather.Place("Oslo") is null && Weather.Place("a|99|1") is null && Weather.Place("a|NaN|1") is null, "a place kept");

// new and full moons from the almanacs, in UTC
static double Off(int y, int m, int d, int h, double phase) { double a = Math.Abs(Almanac.Moon(new(y, m, d, h, 0, 0, DateTimeKind.Utc)) - phase); return Math.Min(a, 1 - a) * 29.53; }
Check(Off(2024, 4, 8, 18, 0) < 0.8 && Off(2025, 3, 14, 7, 0.5) < 0.8 && Off(2026, 8, 12, 18, 0) < 0.8 && Off(2026, 3, 3, 12, 0.5) < 0.8, "the moon at four eclipses");

CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ro-RO");
Check(Almanac.Date("05.06.2027 Marea") == (new DateTime(2027, 6, 5), "Marea") && Almanac.Date("2027-06-05") == (new DateTime(2027, 6, 5), ""), "a date in Windows' order");
Check(Almanac.Date("1 June 2027 Trip to Rome") == (new DateTime(2027, 6, 1), "Trip to Rome"), "a date in words");
Check(Almanac.Date("Holiday") is null && Almanac.Date("") is null && Almanac.Date("5") is null && Almanac.Date("99.99.2027 x") is null, "no date: refused");
Check(Almanac.Date(Almanac.DateText(new(2027, 6, 5), "Marea")) == (new DateTime(2027, 6, 5), "Marea"), "a date kept and read again");

Check(Almanac.Tick("milk\nbread", 1) == "milk\nx bread" && Almanac.Tick("milk\nx bread", 1) == "milk\nbread" && Almanac.List("x  milk\n\n xylophone ") is [(true, "milk"), (false, "xylophone")], "a line ticked and unticked");

static JsonElement J(string json) => JsonDocument.Parse(json).RootElement;
bool Odd(Action read) { try { read(); return false; } catch (Exception ex) when (Online.Failed(ex)) { return true; } }

var rate = Rate.Read("USD", "RON", J("""{"rates":{"2026-12-24":{"RON":5.0013},"2026-12-23":{"RON":5.0093}}}"""));
Check(rate is { Now: 5.0013, Before: 5.0093, Day.Day: 24 } && Rate.Pair("eur/usd") == ("EUR", "USD") && Rate.Pair("EUR EUR") is null && Rate.Pair("EUR US&") is null && Rate.Pair("euro usd") is null, "a rate, and what is no pair");
Check(Odd(() => Rate.Read("USD", "RON", J("""{"rates":{}}"""))) && Odd(() => Rate.Read("USD", "RON", J("{}"))), "an odd rate: refused");

Check(Project.Repo("https://github.com/limburatorul/lume/releases") == "limburatorul/lume" && Project.Repo("limburatorul/desk-labs") == "limburatorul/desk-labs" && Project.Repo("lume") is null && Project.Repo("../../user") is null && Project.Repo("a/b?x=1") is null, "a project's address");
var project = Project.Read(J("""{"name":"lume","stargazers_count":3}"""), J("""[{"tag_name":"v2-beta","prerelease":true,"draft":false,"assets":[{"download_count":1}]},{"tag_name":"v1","prerelease":false,"draft":false,"assets":[{"download_count":10},{"download_count":5}]}]"""));
Check(project == new Project("lume", 3, 16, "v1"), "a project's downloads");

const string rss = """<?xml version="1.0"?><!DOCTYPE rss [<!ENTITY x SYSTEM "file:///C:/Windows/win.ini">]><rss><channel><title>A &amp; B</title><item><title>One &lt;b&gt;bold&lt;/b&gt; &amp;amp; two</title><link>https://a.example/1</link></item><item><title>Three</title><link>file:///C:/Windows/notepad.exe</link></item></channel></rss>""";
var paper = Paper.Read(rss);
Check(paper.Title == "A & B" && paper.News is [("One bold & two", "https://a.example/1"), ("Three", _)], "an RSS feed is read");
Check(Paper.Page(paper.News[0].Link) is not null && Paper.Page(paper.News[1].Link) is null && Paper.Page("calc.exe") is null && Paper.Page("ms-settings:sound") is null, "only pages are opened from it");
Check(Paper.Read("""<feed xmlns="http://www.w3.org/2005/Atom"><title>F</title><entry><title>E</title><link rel="self" href="https://a.example/x"/><link href="https://a.example/e"/></entry></feed>""").News is [("E", "https://a.example/e")], "an Atom feed is read");
Check(Odd(() => Paper.Read("<html><p>no")) && Odd(() => Paper.Read("<rss><channel/></rss>")) && Odd(() => Paper.Read(rss.Replace("Three", "&x;"))), "what is no feed: refused, and no file is read for one");
Check(Paper.Named("""<head><link rel="stylesheet" href="a.css"><link rel="alternate" type="application/rss+xml" title="F" href="/feed/"></head>""") == "/feed/" && Paper.Named("<p>") is null && Paper.Site("example.com")?.AbsoluteUri == "https://example.com/" && Paper.Site("file:///c:/x") is null, "a page's feed is found");

var sold = new List<(DateTime, decimal)>();
string currency = "";
string Sold(string when, string earned, string more = "false") => """{"data":[{"billed_at":"WHEN","created_at":"2026-12-01T00:00:00Z","details":{"payout_totals":{"earnings":"9900","currency_code":"USD"},"adjusted_payout_totals":{"earnings":"EARNED","currency_code":"USD"}}}],"meta":{"pagination":{"has_more":MORE,"next":"https://api.paddle.com/transactions?after=1"}}}""".Replace("WHEN", when).Replace("EARNED", earned).Replace("MORE", more);
var noon = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Local);
string At(double hours) => noon.AddHours(hours).ToUniversalTime().ToString("O");
Check(Sales.Page(J(Sold(At(-1), "1250", "true")), sold, ref currency) == "https://api.paddle.com/transactions?after=1" && currency == "USD", "a page of sales, and the next one");
foreach (var (hours, earned) in new[] { (-2.0, "750"), (-25.0, "1000"), (-20.0, "500"), (-13.0, "-30") }) Sales.Page(J(Sold(At(hours), earned)), sold, ref currency);
var sales = new Sales(currency, [.. sold]);
Check(sales.On(noon) == (2, 20.00m) && sales.On(noon.AddDays(-1)) == (1, 10.00m) && sales.On(noon.Date.AddTicks(-1)) == (3, 14.70m), "today, yesterday by now, all of yesterday; a refund taken off");
Check(Sales.Change(20, 10) == "+100%" && Sales.Change(5, 10) == "-50%" && Sales.Change(10, 0) == "new" && Sales.Change(0, 0) == "" && Sales.Change(10, 10) == "0%", "a day beside the one before");
Check(Odd(() => Sales.Page(J("""{"error":{}}"""), [], ref currency)) && Odd(() => Sales.Page(J(Sold(At(0), "x")), [], ref currency)), "an odd page of sales: refused");
Check(Sales.Key("pdl_live_apikey_" + new string('a', 26) + "_" + new string('B', 22) + "_abc") && !Sales.Key("short") && !Sales.Key("pdl_live_apikey_aaaaaaaaaaaa\r\nX: y"), "what looks like a key");
string kept = Path.GetTempFileName();
Sales.Keep(kept, "pdl_sdbx_apikey_test");
Check(Sales.Kept(kept) == "pdl_sdbx_apikey_test" && !File.ReadAllText(kept).Contains("sdbx"), "a key is kept encrypted and read again");
File.WriteAllText(kept, "damaged");
Check(Sales.Kept(kept) is null && Sales.Kept(kept + ".none") is null, "a damaged key, or none: asked for again");
File.Delete(kept);
bool refused = false;
try { await Sales.Ask("pdl_sdbx_apikey_" + new string('a', 26) + "_" + new string('b', 22) + "_abc"); } catch (Exception ex) when (Online.Failed(ex)) { refused = Online.Trouble(ex) is "Refused by the server" or "No answer from the internet"; }
Check(refused, "Paddle itself refuses a made-up key, and it is said so");

string Keys(string keys) => keys.Aggregate("", Almanac.Press).Split(' ')[0];
Check(Keys("12+7=") == "19" && Keys("2+3*4=") == "20" && Keys("1/3=*3=") == "1" && Keys("0.1+0.2=") == "0.3" && Keys("5-8=") == "-3" && Keys("007") == "7", "the calculator adds, in the order pressed");
Check(Keys("200+10%=") == "220" && Keys("50%") == "0.5" && Keys("5+-3=") == "2" && Keys("12b") == "1" && Keys("1b") == "0" && Keys("1..5") == "1.5" && Keys("9+1C") == "0" && Keys("5=6") == "6", "percent, another sign, a digit back, clear");
Check(Keys("5/0=") == "Error" && Keys("5/0=2+2=") == "4" && Keys("999999999999*999999999999=*999999999999=") == "Error" && Keys("1234567890123") == "123456789012" && Almanac.Press("a b", '1') == "1 0 = 0" && Almanac.Press("x y + 0", '=').StartsWith("0 "), "what can't be worked out, and a damaged state");

Check(Almanac.Count("12 cups of coffee") == (12, "cups of coffee") && Almanac.Count("") == (0, "") && Almanac.Count("coffee") == (0, "coffee") && Almanac.Count("-4 x").Number == 0 && Almanac.CountText(13, "") == "13" && Almanac.CountText(100000, "a") == "99999 a", "a tally");
var may = new DateTime(2026, 5, 1);
string plant = Almanac.Water("", may);
Check(plant == "2026-05-01 1" && Almanac.Water(plant, may) == plant && Almanac.Plant(plant, may) == (1, 0) && Almanac.Plant(plant, may.AddDays(3)) == (1, 3) && Almanac.Water(plant, may.AddDays(1)) == "2026-05-02 2" && Almanac.Plant("junk here", may) == (0, 1) && Almanac.Plant(plant, may.AddDays(-5)) == (1, 0), "a plant is watered once a day");

var light = Weather.Sun(J("""{"utc_offset_seconds":7200,"daily":{"sunrise":["2026-12-26T07:50","2026-12-27T07:51"],"sunset":["2026-12-26T16:41","2026-12-27T16:42"],"daylight_duration":[31851.74,31874.65]}}"""));
Check(light.Offset.TotalHours == 2 && light.On(new(2026, 12, 27, 13, 0, 0)) is { Rise.Minute: 51, Set.Hour: 16, Long.Hours: 8 } && light.On(new(2026, 12, 29)) is null, "sunrise and sunset");
var rain = Weather.Showers(J("""{"utc_offset_seconds":7200,"hourly":{"time":["2026-12-26T23:00","2026-12-27T00:00","2026-12-27T01:00"],"precipitation_probability":[100,30,0]}}"""));
Check(rain.Next(new(2026, 12, 26, 21, 30, 0)).Length == 3 && rain.Next(new(2026, 12, 26, 22, 5, 0)) is [{ Chance: 30 }, _], "the hours of rain that are still to come");
Check(Weather.Quality(J("""{"current":{"european_aqi":51,"pm2_5":34.1,"pm10":45.6}}""")) is { Index: 51, Words: "Moderate" } && Odd(() => Weather.Quality(J("""{"current":{"european_aqi":null,"pm2_5":1,"pm10":1}}"""))) && Odd(() => Weather.Sun(J("{}"))) && Odd(() => Weather.Showers(J("""{"utc_offset_seconds":0,"hourly":{"time":["x"],"precipitation_probability":[1]}}"""))), "the air; odd answers refused");
Check(Past.Read(J("""{"selected":[{"text":"A","year":-44,"pages":[]},{"text":"B","year":1900,"pages":[{"content_urls":{"desktop":{"page":"https://en.wikipedia.org/wiki/B"}}}]}]}""")).Events is [(-44, "A", ""), (1900, "B", "https://en.wikipedia.org/wiki/B")] && Odd(() => Past.Read(J("""{"selected":[]}"""))) && Odd(() => Past.Read(J("{}"))), "a day of other years");
var wind = Weather.Blows(J("""{"current":{"wind_speed_10m":24.6,"wind_gusts_10m":41,"wind_direction_10m":350}}"""));
Check(wind is { Speed: 25, Gust: 41, Side: "north" } && (wind with { From = 225 }).Side == "south-west" && (wind with { From = 360 }).Side == "north" && Odd(() => Weather.Blows(J("""{"current":{}}"""))), "the wind and where it comes from");
var shocks = Quakes.Read(J("""{"features":[{"properties":{"unid":"x1","time":"2026-12-25T19:14:27.01Z","mag":3.7,"flynn_region":"BLACK SEA","depth":-16.6}}]}"""));
Check(shocks.All is [{ Id: "x1", Size: 3.7, Where: "Black Sea", Deep: 16.6, Utc: { Hour: 19, Kind: DateTimeKind.Utc } }] && Quakes.Read(J("""{"features":[]}""")).All.Length == 0 && Odd(() => Quakes.Read(J("""{"error":1}"""))), "earthquakes, none, and an odd answer");
Check((await Quakes.Ask("Bucharest|44.43|26.1")).All.Length <= 3 && (await Quakes.Ask("Nowhere|-55|-120")).All is not null && (await Weather.Wind("Bucharest|44.43|26.1")).Speed >= 0, "the seismologists and Open-Meteo themselves answer");
var free = Holidays.Read(J("""[{"date":"2027-01-01","localName":"Anul Nou","name":"New Year","global":true},{"date":"2027-01-05","localName":"Ici","name":"Here","global":false}]"""));
Check(free.Days is [{ Name: "Anul Nou", Day: { Day: 1, Month: 1 } }] && Holidays.Country(" ro ") == "RO" && Holidays.Country("R/") is null && Holidays.Country("ROU") is null && Odd(() => Holidays.Read(J("""{"status":400}"""))), "holidays, those of the whole country, and the country's letters");
var kp = J("""[{"time_tag":"2026-12-27T06:00:00","kp":1.67},{"time_tag":"2026-12-27T09:00:00","kp":2.33},{"time_tag":"2026-12-27T12:00:00","kp":5},{"time_tag":"2026-12-28T00:00:00","kp":3.67}]""");
Check(Aurora.Read(kp, new(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc)) is { Kp: 2.33, Next: { Kp: 5, Utc.Hour: 12 } } && Aurora.Read(kp, new(2026, 12, 29, 0, 0, 0, DateTimeKind.Utc)) is { Kp: 3.67, Next: null } && Odd(() => Aurora.Read(J("[]"), DateTime.UtcNow)), "the northern lights now and at their best");
var iss = Station.Read(J("""[{"timestamp":1000,"latitude":0,"longitude":170,"altitude":418.2},{"timestamp":1300,"latitude":0,"longitude":-170,"altitude":417}]"""));
Check(iss.Now(iss.From.AddSeconds(150)) is { } half && System.Numerics.Vector3.Distance(half, Station.OnEarth(0, 180)) < 0.001f && iss.Now(iss.From.AddSeconds(301)) is null, "the space station between two places, over the date line");
var (ticked, habit) = Almanac.Habit(Almanac.HabitText([new(2026, 12, 25), new(2026, 12, 26), new(2026, 12, 23)], "Read"));
Check(habit == "Read" && ticked.Count == 3 && Almanac.Streak(ticked, new(2026, 12, 27)) == 2 && Almanac.Streak(ticked, new(2026, 12, 26)) == 2 && Almanac.Streak(ticked, new(2026, 12, 28)) == 0 && Almanac.Habit("") is { Days.Count: 0, Name: "" }, "a habit's days in a row");
Check(Almanac.Play("XX.OO....", 2) == "XXXOO...." && Almanac.Play("X..OO...X", 1) == "XX.OOO..X" && Almanac.Play("X........", 1)[2] == 'O' && Almanac.Play("XXXOO....", 5) == "........." && Almanac.Play("XO.......", 1) == "XO......." && Almanac.Board("nonsense!") == ".........", "tic-tac-toe wins, stops and starts anew");
var note = Almanac.Note(0);
Check(note.Length == 44 + 33075 * 2 && BitConverter.ToInt32(note, 40) == note.Length - 44 && Enumerable.Range(0, 33075).Max(n => Math.Abs((int)BitConverter.ToInt16(note, 44 + n * 2))) is > 8000 and < 32000, "a piano's note is a whole WAV file and isn't cut");
Check((await Holidays.Ask("RO")).Days.Length > 3 && (await Aurora.Ask()).Kp is >= 0 and <= 9 && (await Station.Ask()) is { High: > 300 and < 500, Ways.Length: 10 }, "date.nager.at, NOAA and wheretheiss.at themselves answer");
Check((await Visit.Ask("https://nowhere.invalid/")).Status == 0, "a site that isn't there gives no answer");

Console.WriteLine(wrong == 0 ? "All good." : $"{wrong} wrong.");
return wrong;
