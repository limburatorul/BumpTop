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

    /// <summary>A habit's days and its name, kept as "name, a new line, the days".</summary>
    public static (HashSet<DateTime> Days, string Name) Habit(string text)
    {
        var parts = text.Split('\n', 2);
        return ([.. (parts is [_, var days] ? days : "").Split(' ').Select(d => DateTime.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : default).Where(d => d != default)], parts[0].Trim());
    }
    /// <summary>The last year of them is kept.</summary>
    public static string HabitText(IEnumerable<DateTime> days, string name) => $"{name.Replace('\n', ' ')}\n{string.Join(' ', days.Order().TakeLast(366).Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))}";
    /// <summary>How many days in a row, up to today, or to yesterday while today isn't over.</summary>
    public static int Streak(HashSet<DateTime> days, DateTime today)
    {
        var from = days.Contains(today) ? today : today.AddDays(-1);
        int n = 0;
        while (days.Contains(from.AddDays(-n))) n++;
        return n;
    }

    static readonly int[][] Rows = [[0, 1, 2], [3, 4, 5], [6, 7, 8], [0, 3, 6], [1, 4, 7], [2, 5, 8], [0, 4, 8], [2, 4, 6]];
    /// <summary>Tic-tac-toe, line by line: X, O, and a dot for an empty place.</summary>
    public static string Board(string text) => text.Length == 9 && text.All("XO.".Contains) ? text : ".........";
    public static (char? Who, int[]? Row) Winner(string board) => Rows.FirstOrDefault(r => board[r[0]] != '.' && board[r[0]] == board[r[1]] && board[r[1]] == board[r[2]]) is { } row ? (board[row[0]], row) : (null, null);
    /// <summary>A cross, and the nought that answers it: it wins where it can, stops a row of two, and else plays anywhere, so it can be beaten. A finished game starts anew.</summary>
    public static string Play(string board, int at)
    {
        if (Winner(board).Who is not null || !board.Contains('.')) return Board("");
        if (board[at] != '.') return board;
        string Put(int n, char c) => board[..n] + c + board[(n + 1)..];
        board = Put(at, 'X');
        if (Winner(board).Who is not null || !board.Contains('.')) return board;
        int[] free = [.. Enumerable.Range(0, 9).Where(n => board[n] == '.')];
        int best = free.Where(n => Winner(Put(n, 'O')).Who == 'O').Concat(free.Where(n => Winner(Put(n, 'X')).Who == 'X')).Append(free[Random.Shared.Next(free.Length)]).First();
        return Put(best, 'O');
    }

    /// <summary>A struck string as a WAV file: the tone and four above it, the higher the sooner gone.</summary>
    public static byte[] Note(int key)
    {
        const int rate = 22050, length = rate * 3 / 2;
        double tone = 261.63 * Math.Pow(2, key / 12.0) * Math.Tau / rate;
        using var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write("RIFF"u8); w.Write(36 + length * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(length * 2);
        for (int n = 0; n < length; n++)
        {
            double t = n / (double)rate, sum = 0;
            for (int over = 1; over <= 5; over++) sum += Math.Sin(n * tone * over) * Math.Exp(-t * (2 + over * 1.4)) / (over * over);
            w.Write((short)(sum * 15000 * Math.Min(1, t * 300) * Math.Min(1, (length - n) / 800.0)));
        }
        return file.ToArray();
    }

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
