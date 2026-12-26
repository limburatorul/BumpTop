using System.Globalization;

namespace DeskLabs;

/// <summary>What the widgets work out by themselves: the moon, the days until a date, a list's ticks.</summary>
static class Almanac
{
    /// <summary>How far the moon is through its month: 0 new, 0.25 first quarter, 0.5 full, 0.75 last quarter.</summary>
    // ponytail: the mean month, counted from a known new moon: up to about 14 hours off, which a drawing doesn't show. Meeus' terms if a time is ever written down.
    public static double Moon(DateTime utc)
    {
        double p = (utc - new DateTime(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc)).TotalDays / 29.530588853;
        return p - Math.Floor(p);
    }

    public static string MoonName(double phase) => (int)Math.Round(phase * 8) switch
    { 1 => "Waxing crescent", 2 => "First quarter", 3 => "Waxing gibbous", 4 => "Full moon", 5 => "Waning gibbous", 6 => "Last quarter", 7 => "Waning crescent", _ => "New moon" };

    /// <summary>A date and what it is, as typed: "1 June 2027 Holiday", in Windows' own order of day and month. Null when it starts with no date.</summary>
    public static (DateTime Day, string Name)? Date(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int n = Math.Min(words.Length, 4); n > 0; n--)
        {
            string start = string.Join(' ', words[..n]);
            if (start.Length < 4) continue;       // "5" and "5.6" are read as dates too
            foreach (var how in new[] { CultureInfo.CurrentCulture, CultureInfo.InvariantCulture })
                if (DateTime.TryParse(start, how, DateTimeStyles.NoCurrentDateDefault, out var day) && day.Year > 1900) return (day.Date, string.Join(' ', words[n..]));
        }
        return null;
    }

    public static string DateText(DateTime day, string name) => $"{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {name}".Trim();

    /// <summary>A list's lines, a done one kept as "x milk".</summary>
    public static (bool Done, string Text)[] List(string text) =>
        [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.StartsWith("x ", StringComparison.OrdinalIgnoreCase) ? (true, l[2..].Trim()) : (false, l))];

    public static string Tick(string text, int line) =>
        string.Join('\n', List(text).Select((l, n) => (n == line ? !l.Done : l.Done) ? "x " + l.Text : l.Text));

    /// <summary>A tally and what is counted: "12 coffees".</summary>
    public static (int Number, string Name) Count(string text) => text.Split(' ', 2) is [var n, .. var rest] && int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? (number, rest is [var name] ? name.Trim() : "") : (0, text.Trim());
    public static string CountText(int number, string name) => $"{Math.Clamp(number, 0, 99999)} {name}".Trim();

    /// <summary>A plant, kept as "day it was last watered, times it was": how often it was, and for how many days it has been dry.</summary>
    public static (int Grown, int Dry) Plant(string text, DateTime today) =>
        text.Split(' ') is [var day, var times] && DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last) && int.TryParse(times, out int grown)
            ? (Math.Max(0, grown), Math.Max(0, (today - last).Days)) : (0, 1);
    public static string Water(string text, DateTime today) => Plant(text, today) is (var grown, > 0) ? $"{today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {grown + 1}" : text;

    /// <summary>
    /// The calculator after one more key, as a pocket one works: what was pressed first is done first. It is kept as "what it
    /// shows, what it holds, the sign that waits, whether the next digit starts a new number". C clears, b takes a digit back.
    /// </summary>
    public static string Press(string state, char key)
    {
        var (shown, held, sign, fresh) = state.Split(' ') is [var s, var h, [var o], var f] ? (s, h, o, f == "1") : ("0", "0", '=', true);
        static decimal Number(string s) => decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
        static string Short(decimal d) => d.ToString("G12", CultureInfo.InvariantCulture);
        switch (key)
        {
            case >= '0' and <= '9':
                if (!fresh && shown.Count(char.IsAsciiDigit) >= 12) break;
                (shown, fresh) = (fresh || shown == "0" ? $"{key}" : shown + key, false);
                break;
            case '.':
                if (fresh) (shown, fresh) = ("0.", false); else if (!shown.Contains('.')) shown += '.';
                break;
            case 'b': if (!fresh) shown = shown.Length > 1 ? shown[..^1] : "0"; break;
            case 'C': return "0 0 = 1";
            default:
                try
                {
                    decimal now = fresh && sign == '=' ? Number(held) : Number(shown), before = Number(held);
                    // 200 + 10% is 220, as on Windows' own
                    if (key == '%') { (shown, fresh) = (Short(sign is '+' or '-' ? before * now / 100 : now / 100), false); break; }
                    if (!fresh) before = sign switch { '+' => before + now, '-' => before - now, '*' => before * now, '/' => before / now, _ => now };
                    (shown, held, sign, fresh) = (Short(before), before.ToString(CultureInfo.InvariantCulture), key, true);
                }
                catch (Exception ex) when (ex is DivideByZeroException or OverflowException) { return "Error 0 = 1"; }
                break;
        }
        return $"{shown} {held} {sign} {(fresh ? 1 : 0)}";
    }
}
