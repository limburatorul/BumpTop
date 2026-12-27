using System.Globalization;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Align = Vortice.DirectWrite.TextAlignment;
using RectF = System.Drawing.RectangleF;

namespace DeskLabs;

/// <summary>A kind of widget: what it is called, its size beside an icon's, its sheet of paper, and what drawing it shows.</summary>
/// <param name="Size">How long 512 of its sheet are, an icon being 1.</param>
/// <param name="Sheet">The drawing's own measures, the longer side 512; Now playing is longer, to hold a video's picture.</param>
/// <param name="Shows">What is on it now, in a word: it is drawn again when this changes.</param>
/// <param name="Opens">What a double click does, as the menu says it.</param>
/// <param name="Group">Where the menu has it.</param>
sealed record Widget(string Group, string Name, string Glyph, string Opens, float Size, Func<Item, Vector2> Sheet, Func<Item, string> Shows, Action<Item> Draw);

/// <summary>
/// The widgets' drawings. Each is a thing with an outline of its own, as the room cuts everything out along its picture's
/// edge: what is left see-through is not there, for the eye and for the shadow.
/// </summary>
sealed class WidgetArt
{
    public readonly Widget[] All;
    readonly Renderer _gpu;
    public readonly Vitals Pc = new();
    public readonly Player Player = new();
    public (float Level, bool Muted)? Sound;
    public Func<(float Left, float Right)?>? Loud;
    /// <summary>From a widget to the pointer, in the widget's width; the window knows where they are.</summary>
    public Func<Item, Vector2> ToPointer = _ => default;

    public static readonly (string Name, string Glyph)[] Groups = [("Time", "\uE823"), ("This PC", "\uE977"), ("Online", "\uE774"), ("Desk", "\uE70F"), ("Play", "\uE7FC")];
    ID2D1DeviceContext _pen = null!;

    public WidgetArt(Renderer gpu)
    {
        _gpu = gpu;
        static Func<Item, Vector2> Of(float w, float h) => _ => new(w, h);
        static string Asked(Item i) => $"{i.Text}{i.Answers}{Old(i)}";
        string Today(Item i) => $"{DateTime.Today:d}{i.Page}{i.Text}";
        All =
        [
            new("Time", "Clock", "\uE823", "Set", 2.1f, Of(512, 512), _ => $"{DateTime.Now:HHmmss}", Clock),
            new("Time", "World clock", "\uE909", "Place", 2.6f, Of(512, 268), i => $"{i.Text}{Weather.Clock(i.Text).Now:ddHHmm}", WorldClock),
            new("Time", "Calendar", "\uE787", "Today", 2.7f, Of(448, 512), Today, Calendar),
            new("Time", "Stopwatch", "\uE916", "Start or stop", 1.9f, Of(440, 512), i => $"{(i.Since is null ? i.Ran.TotalSeconds : (int)i.Ran.TotalSeconds)}{i.Since is null}", Stopwatch),
            new("Time", "Timer", "\uEA8F", "Minutes", 2.1f, Of(464, 512), i => $"{i.Text}{i.Left.TotalSeconds:0}{i.Until is null}", Timer),
            new("Time", "Countdown", "\uE7C1", "Date", 2.6f, Of(512, 230), Today, Countdown),
            new("Time", "Moon", "\uE708", "Look", 1.7f, Of(512, 512), _ => $"{DateTime.Now:ddHH}", Moon),
            new("Time", "Sun", "\uE706", "Place", 2.7f, Of(512, 366), i => $"{Asked(i)}{DateTime.Now:HHmm}", Sun),
            new("Time", "Year", "\uE8C0", "Look", 2.9f, Of(512, 330), Today, Year),
            new("Time", "Hourglass", "\uE917", "Minutes", 2.1f, Of(320, 512), i => $"{i.Page}{i.Text}{i.Until}", Hourglass),
            new("This PC", "PC", "\uE950", "Tasks", 2.9f, Of(512, 204), _ => $"{Pc.Taken}", Dials),
            new("This PC", "Disks", "\uEDA2", "Open", 2.8f, _ => new(512, 62 + 74 * Math.Clamp(Pc.Drives.Count, 1, MostDrives)), _ => $"{Pc.DrivesRead}", Disks),
            new("This PC", "Network", "\uE839", "Settings", 2.8f, Of(512, 290), _ => $"{Pc.Taken}", Network),
            new("This PC", "Programs", "\uE9F5", "Tasks", 2.7f, Of(512, 462), _ => $"{Pc.ProgramsRead}", Programs),
            new("This PC", "Volume", "\uE767", "Settings", 1.8f, Of(512, 512), _ => $"{Sound}", VolumeKnob),
            new("This PC", "Now playing", "\uE8D6", "Play or pause", 2.9f, Of(PlayerWide, PlayerHigh), _ => $"{Player.Now}{Player.Covers}", NowPlaying),
            new("This PC", "Sound meter", "\uE9D9", "Settings", 2.9f, Of(512, 236), _ => $"{Loud is null}", SoundMeter),
            new("This PC", "Lava lamp", "\uEA80", "Tasks", 2.6f, Of(236, 512), _ => "", LavaLamp),
            new("Online", "Weather", "\uE753", "Place", 2.9f, Of(512, 430), Asked, Weathers),
            new("Online", "Umbrella", "\uEB42", "Place", 2.4f, Of(512, 512), i => $"{Asked(i)}{DateTime.Now:HH}", Umbrella),
            new("Online", "Air", "\uE8BE", "Place", 2.2f, Of(512, 512), Asked, Leaf),
            new("Online", "Wind", "\uEBE7", "Place", 3f, Of(400, 512), Asked, Windmill),
            new("Online", "Earthquakes", "\uE95E", "Place", 2.9f, Of(512, 400), i => $"{Asked(i)}{DateTime.Now:HHmm}", Seismograph),
            new("Online", "On this day", "\uE736", "Read", 3f, Of(512, 350), i => $"{Asked(i)}{Today(i)}", Book),
            new("Online", "Website", "\uE9D9", "Address", 2.6f, Of(512, 190), Asked, Lamp),
            new("Online", "News", "\uE8A5", "Site", 3.1f, Of(400, 512), Asked, News),
            new("Online", "Currency", "\uE8AB", "Pair", 1.8f, Of(512, 512), Asked, Currency),
            new("Online", "GitHub", "\uE896", "Project", 2.4f, Of(512, 420), Asked, Parcel),
            new("Online", "Paddle", "\uE8C7", "Key", 3f, Of(384, 512), i => $"{Asked(i)}{DateTime.Now:HHmm}", Receipt),
            new("Desk", "To-do", "\uE9D5", "Write", 2.7f, Of(400, 512), i => i.Text, Todo),
            new("Desk", "Calculator", "\uE8EF", "Copy", 2.2f, Of(360, 512), i => i.Text, Calculator),
            new("Desk", "Counter", "\uE710", "Set", 1.6f, Of(400, 440), i => i.Text, Counter),
            new("Desk", "Plant", "\uEC0A", "Water", 2.3f, Of(400, 512), Today, Plant),
            new("Play", "Aquarium", "\uED64", "Feed", 3.2f, Of(512, 372), _ => "", Aquarium),
            new("Play", "Cat", "\uED54", "Stroke", 2.4f, Of(400, 512), _ => "", Cat),
            new("Desk", "Candle", "\uECAD", "Light or put out", 1.9f, Of(300, 512), i => i.Text, Candle),
            new("Play", "Cradle", "\uE7C9", "Swing", 2.4f, Of(512, 400), i => $"{i.Since}", Cradle),
            new("Desk", "Breathe", "\uE95E", "Start or stop", 2f, Of(512, 512), i => $"{i.Since}", Breathe),
            new("Play", "Eight ball", "\uE9CE", "Ask", 1.5f, Of(512, 512), i => $"{i.Answers}", EightBall),
            new("Play", "Dice", "\uF158", "Throw", 1.2f, Of(512, 512), i => $"{i.Answers}", Dice),
            new("Time", "Holidays", "\uE734", "Country", 2.9f, Of(512, 400), i => $"{Asked(i)}{DateTime.Today:d}", HolidayBoard),
            new("This PC", "Coffee", "\uEC32", "Minutes", 2.1f, Of(440, 460), i => $"{i.Text}{(Sat is { } s ? (int)(DateTime.UtcNow - s).TotalMinutes : -1)}", Mug),
            new("This PC", "Ping", "\uE968", "Settings", 2.7f, Of(512, 330), _ => $"{EchoesRead}", PingPong),
            new("This PC", "Key lamps", "\uE765", "Look", 2f, Of(512, 176), _ => string.Concat(Locks.Select(k => Control.IsKeyLocked(k))), KeyLamps),
            new("Online", "Space station", "\uE909", "Look", 2.7f, Of(512, 488), i => $"{Asked(i)}{DateTime.Now:mmss}", SpaceStation),
            new("Online", "Aurora", "\uE793", "Look", 2.7f, Of(512, 440), i => $"{Asked(i)}{DateTime.Now:HH}", NorthernLights),
            new("Desk", "Habit", "\uE73E", "Name", 2.4f, Of(400, 512), Today, Habit),
            new("Play", "Snow globe", "\uE9CA", "Shake", 2.3f, Of(420, 512), i => $"{i.Since}", SnowGlobe),
            new("Play", "Piano", "\uEC4F", "Look", 3f, Of(512, 304), _ => "", Piano),
            new("Play", "Tic-tac-toe", "\uE80A", "New game", 2.3f, Of(440, 512), i => i.Text, TicTacToe),
        ];
    }

    public Widget? Of(string name) => All.FirstOrDefault(w => w.Name == name);

    /// <summary>The item's drawing as it should look now.</summary>
    /// <param name="sharp">Pixels for each unit of the drawing.</param>
    public Tex Paint(Item i, Widget w, float sharp)
    {
        var sheet = w.Sheet(i);
        (_on, _dt, i.DrawnAt, i.NextAt) = (i, (float)Math.Min(Now - i.DrawnAt, 0.05), Now, double.PositiveInfinity);
        return _gpu.Paint((int)(sheet.X * sharp), (int)(sheet.Y * sharp), pen =>
        {
            _pen = pen;
            pen.Transform = _by = Matrix3x2.CreateScale(sharp);
            w.Draw(i);
            pen.Transform = Matrix3x2.Identity;
        });
    }

    // ---------- motion: a drawing that isn't at rest says when it wants to be drawn again ----------

    public static double Now => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
    /// <summary>"Animation effects" are off in Windows: everything is at once as it will be, and nothing moves by itself.</summary>
    public bool Calm;
    Item _on = null!;
    float _dt;
    Matrix3x2 _by;

    void Again(double seconds = 0) { if (!Calm) _on.NextAt = Math.Min(_on.NextAt, Now + seconds); }

    /// <summary>Seconds that go on, for what never stops.</summary>
    float Going() { if (Calm) return 0; Again(); return (float)(Now % 3600); }

    /// <summary>A share of a turn that grows by <paramref name="speed"/> a second.</summary>
    float Spin(string part, float speed)
    {
        float at = _on.Moves.GetValueOrDefault(part);
        if (Calm || speed == 0) return at;
        Again();
        return _on.Moves[part] = (at + speed * _dt) % 1;
    }

    /// <summary>A number on its way to another. The first time it starts there, or at <paramref name="from"/>.</summary>
    float Glide(string part, float goal, float near = 0.002f, float from = float.NaN, float quick = 9)
    {
        float at = _on.Moves.TryGetValue(part, out float was) ? was : float.IsNaN(from) ? goal : from;
        at += (goal - at) * (1 - MathF.Exp(-quick * _dt));
        if (Calm || MathF.Abs(goal - at) <= near) at = goal; else Again();
        return _on.Moves[part] = at;
    }

    /// <summary>How far, 0 to 1, a part has come from what it showed before to what it shows now, and what that was.</summary>
    (float Done, string Was) Turned(string part, string now, float seconds, bool first = false)
    {
        if (!_on.Turns.TryGetValue(part, out var t)) t = (now, now, first ? Now : double.NegativeInfinity);
        else if (t.Is != now) t = (now, t.Is, Now);
        _on.Turns[part] = t;
        float done = Calm ? 1 : (float)Math.Min((Now - t.At) / seconds, 1);
        if (done < 1) Again();
        return (done, t.Was);
    }

    /// <summary>Something short that comes back every so many seconds: how far it is, 0 to 1, and 0 in between. All the widgets feel it at once, like a breeze.</summary>
    float Gust(float every, float lasts)
    {
        double at = Now % every;
        if (Calm) return 0;
        if (at < lasts) { Again(); return (float)(at / lasts); }
        Again(every - at);
        return 0;
    }

    static float Smooth(float t) => t * t * (3 - 2 * t);
    static float Hump(float t) => MathF.Sin(Math.Clamp(t, 0, 1) * MathF.PI);

    void With(Matrix3x2 how, Action draw)
    {
        var was = _by;
        _pen.Transform = _by = how * was;
        draw();
        _pen.Transform = _by = was;
    }

    void Within(float x, float y, float w, float h, Action draw)
    {
        _pen.PushAxisAlignedClip(new Vortice.RawRectF(x, y, x + w, y + h), AntialiasMode.PerPrimitive);
        draw();
        _pen.PopAxisAlignedClip();
    }

    /// <summary>A gleam that crosses a round thing.</summary>
    void Gleam(float x, float y, float r, float t)
    {
        if (t is <= 0 or >= 1) return;
        float from = -r + (2 * r + 90) * t - 90;
        List<Vector2> band = [];
        for (int side = 1; side >= -1; side -= 2)
            for (int n = 0; n <= 8; n++)
            {
                float d = Math.Clamp(from + (side > 0 ? n : 8 - n) * 90 / 8f, -r, r);
                band.Add(new(x + d, y + side * MathF.Sqrt(r * r - d * d)));
            }
        With(Matrix3x2.CreateRotation(0.5f, new(x, y)), () => Shape(band, C(0xFFFFFF, 0.38f)));
    }

    // ---------- the pens ----------

    static Color4 C(uint rgb, float a = 1) => new((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, a);
    ID2D1SolidColorBrush Ink(Color4 c) { _gpu.Ink.Color = c; return _gpu.Ink; }

    void Box(float x, float y, float w, float h, float r, Color4 c) => _pen.FillRoundedRectangle(new RoundedRectangle(new RectF(x, y, w, h), r, r), Ink(c));
    void Disc(float x, float y, float r, Color4 c) => _pen.FillEllipse(new Ellipse(new(x, y), r, r), Ink(c));
    void Ring(float x, float y, float r, float wide, Color4 c) => _pen.DrawEllipse(new Ellipse(new(x, y), r, r), Ink(c), wide);
    void Line(Vector2 a, Vector2 b, float wide, Color4 c) => _pen.DrawLine(a, b, Ink(c), wide);

    /// <summary>A plate shaded from top to bottom.</summary>
    void Plate(float x, float y, float w, float h, float r, Color4 top, Color4 foot)
    {
        using var stops = _pen.CreateGradientStopCollection([new GradientStop(0, top), new GradientStop(1, foot)]);
        using var brush = _pen.CreateLinearGradientBrush(new LinearGradientBrushProperties(new(0, y), new(0, y + h)), stops);
        _pen.FillRoundedRectangle(new RoundedRectangle(new RectF(x, y, w, h), r, r), brush);
    }

    void Shape(IReadOnlyList<Vector2> points, Color4 c, float line = 0)
    {
        using var path = _gpu.Shapes.CreatePathGeometry();
        using (var sink = path.Open())
        {
            sink.BeginFigure(points[0], line > 0 ? FigureBegin.Hollow : FigureBegin.Filled);
            for (int n = 1; n < points.Count; n++) sink.AddLine(points[n]);
            sink.EndFigure(line > 0 ? FigureEnd.Open : FigureEnd.Closed);
            sink.Close();
        }
        if (line > 0) _pen.DrawGeometry(path, Ink(c), line); else _pen.FillGeometry(path, Ink(c));
    }

    /// <summary>On a dial: 0 is straight up, 1 a whole turn clockwise.</summary>
    static Vector2 Turn(float x, float y, float r, float at) => new(x + MathF.Sin(at * MathF.Tau) * r, y - MathF.Cos(at * MathF.Tau) * r);
    static List<Vector2> Arc(float x, float y, float r, float from, float to)
    {
        int steps = Math.Max(2, (int)(MathF.Abs(to - from) * 90));
        return [.. Enumerable.Range(0, steps + 1).Select(n => Turn(x, y, r, from + (to - from) * n / steps))];
    }

    const string Text = "Segoe UI Variable Text", Display = "Segoe UI Variable Display";

    /// <summary>One line, cut with dots where it is too long; <paramref name="y"/> is its middle.</summary>
    void Say(string text, float size, float x, float y, float wide, Color4 c, int weight = 400, Align align = Align.Leading, string family = Text)
    {
        var font = _gpu.Font(size, family, weight, align);
        using var layout = _gpu.Layout(text, font, wide, size * 2);
        layout.WordWrapping = WordWrapping.NoWrap;
        layout.ParagraphAlignment = ParagraphAlignment.Center;
        using var dots = _gpu.Dots(font);
        layout.SetTrimming(new Trimming { Granularity = TrimmingGranularity.Character }, dots);
        _pen.DrawTextLayout(new Vector2(x, y - size), layout, Ink(c), DrawTextOptions.None);
    }

    /// <summary>As many lines as fit, the last one cut with dots.</summary>
    void Para(string text, float size, float x, float y, float wide, float high, Color4 c, string family = Text, int weight = 400, Align align = Align.Leading)
    {
        var font = _gpu.Font(size, family, weight, align);
        using var layout = _gpu.Layout(text, font, wide, high);
        using var dots = _gpu.Dots(font);
        layout.SetTrimming(new Trimming { Granularity = TrimmingGranularity.Word }, dots);
        _pen.DrawTextLayout(new Vector2(x, y), layout, Ink(c), DrawTextOptions.Clip);
    }

    static readonly CultureInfo English = CultureInfo.InvariantCulture;     // the app speaks English; only the order of days and dates is Windows'

    // ---------- time ----------

    void Clock(Item i)
    {
        var now = DateTime.Now;
        Disc(256, 256, 252, C(0x23272E));
        Ring(256, 256, 243, 5, C(0x555D69));
        Disc(256, 256, 226, C(0xF3F6FA));
        for (int n = 0; n < 60; n++) Line(Turn(256, 256, 214, n / 60f), Turn(256, 256, n % 5 == 0 ? 194 : 204, n / 60f), n % 5 == 0 ? 7 : 3, C(0x23272E));
        for (int n = 1; n <= 12; n++) { var at = Turn(256, 256, 160, n / 12f); Say($"{n}", 46, at.X - 50, at.Y - 1, 100, C(0x23272E), 600, Align.Center, Display); }
        // the hand jumps, and shakes a little before it stands
        float since = now.Millisecond / 1000f, shake = Calm || since > 0.35f ? 0 : MathF.Exp(-since * 16) * MathF.Cos(since * 48) / 60;
        if (since < 0.35f) Again();
        float second = now.Second / 60f, minute = (now.Minute + second) / 60, hour = (now.Hour % 12 + minute) / 12;
        Line(Turn(256, 256, -28, hour), Turn(256, 256, 118, hour), 17, C(0x23272E));
        Line(Turn(256, 256, -34, minute), Turn(256, 256, 186, minute), 11, C(0x23272E));
        Line(Turn(256, 256, -48, second - shake), Turn(256, 256, 196, second - shake), 4, C(0xE4572E));
        Disc(256, 256, 13, C(0xE4572E));
        Disc(256, 256, 5, C(0xF3F6FA));
    }

    /// <summary>The arrows beside the month's name, for the hand too.</summary>
    public const float CalendarHead = 0.2f;

    void Calendar(Item i)
    {
        var today = DateTime.Today;
        var month = new DateTime(today.Year, today.Month, 1).AddMonths(i.Page);
        Box(0, 0, 448, 512, 16, C(0xFBFCFD));
        Box(0, 0, 448, 100, 16, C(0xC6372F));
        Box(0, 60, 448, 40, 0, C(0xC6372F));
        Say(month.ToString("MMMM", English), 40, 70, 40, 308, C(0xFFFFFF), 700, Align.Center, Display);
        Say($"{month.Year}", 22, 70, 77, 308, C(0xFFFFFF, 0.85f), 400, Align.Center);
        Say("\uE76B", 26, 14, 52, 44, C(0xFFFFFF), 400, Align.Center, RoomWindow.IconFont);
        Say("\uE76C", 26, 390, 52, 44, C(0xFFFFFF), 400, Align.Center, RoomWindow.IconFont);
        int first = (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek, before = ((int)month.DayOfWeek - first + 7) % 7;
        var (slid, was) = Turned("month", month.ToString("yyyyMM", English), 0.35f);
        float aside = (1 - Smooth(slid)) * (string.CompareOrdinal(was, month.ToString("yyyyMM", English)) < 0 ? 440 : -440);
        float X(int column) => 16 + column * 59.5f;
        for (int n = 0; n < 7; n++) Say(((DayOfWeek)((first + n) % 7)).ToString()[..2], 21, X(n), 126, 59.5f, C(0x7A828E), 600, Align.Center);
        Within(4, 146, 440, 362, () => With(Matrix3x2.CreateTranslation(aside, 0), () =>
        {
            for (int day = 1; day <= DateTime.DaysInMonth(month.Year, month.Month); day++)
            {
                int at = before + day - 1;
                float y = 176 + at / 7 * 60;
                bool now = month.AddDays(day - 1) == today, weekend = month.AddDays(day - 1).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                if (now) Disc(X(at % 7) + 29.75f, y, 27, C(0xC6372F));
                Say($"{day}", 28, X(at % 7), y - 1, 59.5f, now ? C(0xFFFFFF) : weekend ? C(0xB23A33) : C(0x23272E), now ? 700 : 500, Align.Center);
            }
        }));
    }

    /// <summary>The button in the middle of the timer, as a share of its width.</summary>
    public const float TimerButton = 0.2f;

    void Timer(Item i)
    {
        float minutes = i.Minutes, whole = MathF.Max(60, minutes), left = Glide("left", (float)i.Left.TotalMinutes / whole);
        Box(204, 0, 56, 60, 12, C(0x9AA3AF));
        Disc(232, 280, 230, C(0x3B4350));
        Disc(232, 280, 206, C(0xFFFFFF));
        // the hour is laid out once round, as on a kitchen timer: what is left is the red part
        if (left > 0.999f) Disc(232, 280, 160, C(0xE23D3D));
        else if (left > 0.0005f) Shape([new(232, 280), .. Arc(232, 280, 160, 0, left)], C(0xE23D3D));
        for (int n = 0; n < 60; n++) Line(Turn(232, 280, 174, n / 60f), Turn(232, 280, n % 5 == 0 ? 196 : 184, n / 60f), n % 5 == 0 ? 6 : 2.5f, C(0x3B4350));
        bool done = i.Left <= TimeSpan.Zero;
        float rings = Turned("done", $"{done}", 8).Done;        // it goes on calling for a while
        if (done && rings < 1) Ring(232, 280, 126 + 20 * MathF.Abs(MathF.Sin(rings * 8 * MathF.PI)), 14, C(0xE23D3D));
        Disc(232, 280, 92, done && rings < 1 && rings * 16 % 2 < 1 ? C(0xE23D3D) : C(0x3B4350));
        var shown = TimeSpan.FromSeconds(Math.Ceiling(i.Left.TotalSeconds));
        Say(done ? "Done" : $"{(int)shown.TotalMinutes}:{shown.Seconds:00}", shown.TotalMinutes >= 100 ? 40 : 50, 140, 262, 184, C(0xFFFFFF), 600, Align.Center, Display);
        Say(done ? "\uE72C" : i.Until is null ? "\uE768" : "\uE769", 28, 182, 317, 100, C(0xFFFFFF, 0.85f), 400, Align.Center, RoomWindow.IconFont);
    }

    void Countdown(Item i)
    {
        var (day, name) = Almanac.Date(i.Text) ?? (DateTime.Today, "");
        int days = (day - DateTime.Today).Days;
        Plate(0, 0, 512, 230, 18, C(0x1F7A6D), C(0x17665B));
        Say($"{MathF.Abs(MathF.Round(Glide("days", days, 0.5f, 0, 5)))}", Math.Abs(days) > 999 ? 74 : 104, 6, 94, 206, C(0xFFFFFF), 700, Align.Center, Display);
        Say(days == 0 ? "today" : (Math.Abs(days) == 1 ? "day" : "days") + (days < 0 ? " ago" : ""), 28, 6, 180, 206, C(0xBFE8DF), 500, Align.Center);
        for (int y = 32; y < 210; y += 19) Line(new(220, y), new(220, y + 9), 4, C(0xBFE8DF, 0.7f));
        Say(days < 0 ? "SINCE" : "UNTIL", 20, 246, 50, 240, C(0xBFE8DF), 600);
        Say(name.Length > 0 ? name : "the day", 40, 246, 101, 250, C(0xFFFFFF), 600, Align.Leading, Display);
        Say(day.ToString("d MMM yyyy", English), 28, 246, 166, 250, C(0xBFE8DF));
        float gleam = Gust(11, 1.3f);
        if (gleam > 0) Within(16, 0, 480, 230, () => Shape([new(-120 + 700 * gleam, 0), new(-50 + 700 * gleam, 0), new(-120 + 700 * gleam, 230), new(-190 + 700 * gleam, 230)], C(0xFFFFFF, 0.16f)));
        // a ticket: bites out of both edges where the stub tears off
        _pen.PrimitiveBlend = PrimitiveBlend.Copy;
        Disc(220, 0, 20, new(0, 0, 0, 0));
        Disc(220, 230, 20, new(0, 0, 0, 0));
        _pen.PrimitiveBlend = PrimitiveBlend.SourceOver;
    }

    void Moon(Item i)
    {
        const float r = 252;
        float phase = Glide("phase", (float)Almanac.Moon(DateTime.UtcNow), 0.0005f, 0, 2.5f);
        Disc(256, 256, r, C(0xDCDDDA));
        // the seas, about where they are, and a few of the bright craters
        foreach (var (x, y, wide) in new[] { (170f, 150f, 62f), (150f, 215f, 74f), (128f, 282f, 58f), (262f, 158f, 50f), (318f, 190f, 54f), (372f, 236f, 48f), (352f, 288f, 36f), (424f, 176f, 30f), (196f, 336f, 40f), (214f, 262f, 30f) })
            Disc(x, y, wide, C(0xA9ABAE));
        foreach (var (x, y, wide) in new[] { (240f, 432f, 20f), (196f, 232f, 12f), (120f, 196f, 9f), (300f, 392f, 14f), (330f, 440f, 10f), (270f, 340f, 11f) }) { Disc(x, y, wide, C(0xF2F2EF)); Ring(x, y, wide, 2.5f, C(0xB9BABA)); }
        // the night covers the rest: from the limb to the line where the sun sets, an ellipse seen edge on
        float k = MathF.Cos(phase * MathF.Tau), side = phase < 0.5 ? -1 : 1;
        var night = new List<Vector2>();
        for (int n = 0; n <= 90; n++) night.Add(new(256 + side * MathF.Sin(n * MathF.PI / 90) * r, 256 - MathF.Cos(n * MathF.PI / 90) * r));
        for (int n = 90; n >= 0; n--) night.Add(new(256 - side * k * MathF.Sin(n * MathF.PI / 90) * r, 256 - MathF.Cos(n * MathF.PI / 90) * r));
        Shape(night, C(0x1A1E27, 0.9f));
    }

    void WorldClock(Item i)
    {
        var (name, now) = Weather.Clock(i.Text);
        Box(0, 0, 512, 268, 26, C(0x15181D));
        bool half = !CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H');
        string time = now.ToString(half ? "hhmm" : "HHmm", English);
        for (int n = 0; n < 4; n++)
        {
            float x = 24 + n * 112 + (n > 1 ? 24 : 0);
            void Flap(string digit) { Plate(x, 22, 104, 160, 12, C(0x3A414C), C(0x272C34)); Say(digit, 132, x - 20, 98, 144, C(0xF6F3EA), 600, Align.Center, "Bahnschrift"); }
            void Half(string digit, bool top) => Within(x - 1, top ? 22 : 102, 106, 80, () => Flap(digit));
            string shown = time[n..(n + 1)];
            var (fallen, old) = Turned($"flap{n}", shown, 0.45f);
            if (fallen >= 1) Flap(shown);
            else
            {
                // the old one's upper half falls over and is the new one's lower half
                Half(shown, true); Half(old, false);
                With(Matrix3x2.CreateScale(1, MathF.Max(0.02f, MathF.Abs(1 - 2 * fallen)), new(x, 102)), () => Half(fallen < 0.5f ? old : shown, fallen < 0.5f));
            }
            Box(x, 100, 104, 4, 0, C(0x15181D));        // where the flap folds
            Box(x - 3, 92, 6, 20, 2, C(0x6B7583)); Box(x + 101, 92, 6, 20, 2, C(0x6B7583));
        }
        if (name.Length == 0) { Say("Double-click to choose a city", 27, 24, 224, 464, C(0xB6C0CE)); return; }
        Say(name, 34, 26, 222, 270, C(0xF6F3EA), 600);
        var apart = TimeSpan.FromMinutes(Math.Round((now - DateTime.Now).TotalMinutes));
        string day = now.Date > DateTime.Today ? "tomorrow" : now.Date < DateTime.Today ? "yesterday" : half ? now.ToString("tt", English) : "";
        Say($"{day}  {(apart < TimeSpan.Zero ? "−" : "+")}{(int)apart.Duration().TotalHours}{(apart.Minutes != 0 ? $":{Math.Abs(apart.Minutes):00}" : "")} h", 27, 296, 223, 190, C(0xB6C0CE), 400, Align.Trailing);
    }

    public const float StopwatchPads = 350;

    void Stopwatch(Item i)
    {
        Box(180, 0, 80, 60, 14, C(0x5A6370));
        Plate(10, 34, 420, 478, 90, C(0xFFCB3D), C(0xF0A21A));
        Box(38, 96, 364, 226, 34, C(0x23272E));
        Box(56, 114, 328, 190, 18, C(0xC7D6B4));
        var (ran, on) = (i.Ran, i.Since is not null);
        var lcd = C(0x1E2A1C);
        Say(ran.TotalHours >= 1 ? $"{(int)ran.TotalHours}:{ran.Minutes:00}:{ran.Seconds:00}" : $"{ran.Minutes:00}:{ran.Seconds:00}", ran.TotalHours >= 1 ? 76 : 108, 56, 196, 328, lcd, 600, Align.Center, "Bahnschrift");
        if (on) Again(0.05);
        Say(on && Calm ? "running" : on || ran > TimeSpan.Zero ? $".{ran.Milliseconds / 100} s" : "ready", 30, 56, 274, 328, lcd, 500, Align.Center, "Bahnschrift");
        Box(38, 360, 172, 106, 30, C(0x23272E));
        Box(230, 360, 172, 106, 30, on ? C(0xC6372F) : C(0x2F8F5B));
        Say("\uE72C", 42, 38, 413, 172, C(0xFFFFFF, ran > TimeSpan.Zero ? 1 : 0.4f), 400, Align.Center, RoomWindow.IconFont);
        Say(on ? "\uE769" : "\uE768", 42, 230, 413, 172, C(0xFFFFFF), 400, Align.Center, RoomWindow.IconFont);
    }

    static string Span(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{Math.Max(0, (int)t.TotalMinutes)} min";

    /// <summary>The sky's vault on its stand: the sun goes over it from rise to set.</summary>
    void Sun(Item i)
    {
        var light = i.Answer as Daylight;
        var now = light?.Now ?? DateTime.Now;
        var day = light?.On(now);
        bool never = day is { Long.TotalSeconds: < 1 }, always = day is { Long.TotalHours: >= 23.99 };
        bool up = day is { } d ? always || !never && now >= d.Rise && now < d.Set : light is null;
        bool low = day is { } e && !never && !always && (Math.Abs((now - e.Rise).TotalMinutes) < 45 || Math.Abs((now - e.Set).TotalMinutes) < 45);
        _pen.PushAxisAlignedClip(new Vortice.RawRectF(0, 0, 512, 262), AntialiasMode.PerPrimitive);
        Disc(256, 256, 254, low ? C(0xE9835A) : up ? C(0x3D97E0) : C(0x16203F));
        Disc(256, 330, 236, low ? C(0xF7B267) : up ? C(0x7CC0F2) : C(0x24335F));
        if (!up && !low) foreach (var (x, y, r) in new[] { (150f, 90f, 3f), (210f, 50f, 2f), (300f, 70f, 3f), (360f, 110f, 2f), (120f, 160f, 2f), (256f, 110f, 2f), (400f, 170f, 3f) }) Disc(x, y, r, C(0xFFFFFF, 0.8f - 0.65f * Hump(Gust(7, 2.4f) * 1.6f - x / 700)));
        for (int n = 1; n < 24; n++) Disc(Turn(256, 262, 196, n / 48f - 0.25f).X, Turn(256, 262, 196, n / 48f - 0.25f).Y, 3, C(0xFFFFFF, 0.55f));
        if (up && day is { } s)
        {
            float at = Glide("sun", always ? 0.5f : (float)((now - s.Rise) / (s.Set - s.Rise)), 0.001f, 0, 3), glow = Hump(Gust(7, 2.4f));
            var sun = Turn(256, 262, 196, at / 2 - 0.25f);
            Disc(sun.X, sun.Y, 46 + 26 * glow, C(0xFFD84D, 0.35f - 0.12f * glow)); Disc(sun.X, sun.Y, 31, C(0xFFD43B));
        }
        _pen.PopAxisAlignedClip();
        Box(0, 252, 512, 114, 18, C(0x2B3240));
        var white = C(0xFFFFFF);
        if (day is not { } t)
        {
            var place = Weather.Place(i.Text);
            Say(place?.Name ?? "Sunrise and sunset", 34, 26, 288, 460, white, 600);
            Say(place is null ? "Double-click to choose a place" : i.Trouble ?? "Asking Open-Meteo…", 25, 26, 332, 460, C(0xB6C0CE));
            return;
        }
        var next = now < t.Rise ? t.Rise : now < t.Set ? t.Set : light!.On(now.AddDays(1))?.Rise;
        Say(never ? "No sun today" : always ? "The sun stays up" : next is { } n2 ? Span(n2 - now) : "", 50, 106, 172, 300, white, 700, Align.Center, Display);
        Say(never || always ? "" : up ? "to sunset" : "to sunrise", 26, 106, 218, 300, C(0xFFFFFF, 0.9f), 500, Align.Center);
        if (!never && !always) { Say($"{t.Rise:t}", 34, 26, 290, 150, white, 600); Say($"{t.Set:t}", 34, 336, 290, 150, white, 600, Align.Trailing); }
        Say(Weather.Place(i.Text)!.Value.Name, 25, 146, 290, 220, C(0xB6C0CE), 500, Align.Center);
        Say($"{Span(t.Long)} of daylight", 25, 26, 334, 460, C(0xFFD43B), 500, Align.Center);
    }

    /// <summary>Every day of the year a peg in a board, the ones gone by pushed in.</summary>
    void Year(Item i)
    {
        var today = DateTime.Today;
        int days = DateTime.IsLeapYear(today.Year) ? 366 : 365;
        Box(0, 0, 512, 330, 20, C(0xC9A26C));
        Box(12, 12, 488, 306, 12, C(0xF7F1E5));
        Say($"{today.Year}", 38, 28, 40, 120, C(0x3A2E1E), 700, Align.Leading, Display);
        Say($"{today.DayOfYear * 100 / days}% gone, {days - today.DayOfYear} days left", 24, 150, 41, 334, C(0x7A6A50), 500, Align.Trailing);
        float wave = Glide("wave", 1, 0.002f, 0, 2) * 366, beat = Hump(Gust(7, 1.2f));
        for (int m = 0; m < 12; m++)
        {
            float y = 79 + m * 20;
            Say(English.DateTimeFormat.AbbreviatedMonthNames[m], 16, 26, y, 40, C(0x7A6A50), 600);
            for (int n = 0; n < DateTime.DaysInMonth(today.Year, m + 1); n++)
            {
                var day = new DateTime(today.Year, m + 1, n + 1);
                float x = 74 + n * 13.6f;
                if (day == today) Disc(x, y, 8.5f + 3 * beat, C(0xD8372F)); else if (day < today && day.DayOfYear <= wave) Disc(x, y, 5.2f, C(0x2A7F9E)); else Disc(x, y, 4.2f, C(0xD6C8AC));
            }
        }
    }

    // ---------- what comes from the internet ----------

    void Umbrella(Item i)
    {
        var rain = Old(i) ? null : i.Answer as Rain;
        var hours = rain?.Next(DateTime.UtcNow) ?? [];
        var wet = hours.FirstOrDefault(h => h.Chance >= Rain.Likely);
        bool take = wet.Chance > 0;
        Line(new(256, 20), new(256, 380), 14, C(0x5B4632));
        Disc(256, 8, 8, C(0x5B4632));
        // the cloth, its edge hanging in four bows
        var cloth = Arc(256, 256, 246, -0.25f, 0.25f);
        for (int bow = 0; bow < 4; bow++) for (int n = 1; n <= 12; n++) cloth.Add(new(502 - (bow + n / 12f) * 123, 256 - MathF.Sin(n / 12f * MathF.PI) * 30));
        var (cover, rib) = rain is null ? (C(0x8793A3), C(0x6F7B8B)) : take ? (C(0x2767C4), C(0x1C4F9B)) : (C(0xF4B42C), C(0xD49312));
        Shape(cloth, cover);
        foreach (float x in new[] { 133f, 379f }) Shape([.. Enumerable.Range(0, 13).Select(n => new Vector2(256 + (x - 256) * MathF.Sin(n / 12f * MathF.PI / 2), 256 - 246 * MathF.Cos(n / 12f * MathF.PI / 2)))], rib, 4);
        if (take)
        {
            float falls = Going();
            for (int n = 0; n < 9; n++)
            {
                // drops that run down the cloth, each on its own way from the top
                float t = (falls * 0.45f + n * 0.37f) % 1, way = (n - 4) / 4.6f;
                Disc(256 + way * 246 * MathF.Sin(t * MathF.PI / 2), 262 - 246 * MathF.Cos(t * MathF.PI / 2) * MathF.Sqrt(1 - way * way * 0.4f), 5.5f, C(0xBFDDFF, 0.85f * Hump(t)));
            }
        }
        var ink = take || rain is null ? C(0xFFFFFF) : C(0x4A3005);
        var place = Weather.Place(i.Text);
        Say(rain is null ? "Umbrella" : take ? "Take it" : "Leave it", 58, 76, 126, 360, ink, 700, Align.Center, Display);
        Say(rain is null ? place is null ? "Double-click for a place" : i.Trouble ?? "Asking…" : take ? wet.Hour <= rain.Hours[0].Hour || wet == hours[0] ? "wet now" : $"wet from {wet.Hour:t}" : "dry for 12 hours", 28, 56, 182, 400, ink, 500, Align.Center);
        Box(30, 330, 452, 182, 22, C(0x2B3240));
        Say(place?.Name ?? "", 25, 52, 358, 408, C(0xFFFFFF), 600, Align.Center);
        for (int n = 0; n < hours.Length; n++)
        {
            float x = 54 + n * 34, high = MathF.Max(3, Glide($"hour{n}", hours[n].Chance, 0.3f, 0, 5) * 0.86f);
            Box(x, 470 - high, 26, high, 4, hours[n].Chance >= Rain.Likely ? C(0x5BA7F5) : C(0x5D6B7F));
            if (n % 3 == 0) Say(hours[n].Hour.ToString("HH"), 19, x - 10, 490, 46, C(0xB6C0CE), 500, Align.Center);
        }
    }

    /// <summary>A leaf in the colour of the air.</summary>
    void Leaf(Item i)
    {
        var air = Old(i) ? null : i.Answer as Air;
        var (tip, foot) = (new Vector2(486, 26), new Vector2(76, 436));
        var along = Vector2.Normalize(tip - foot);
        var across = new Vector2(-along.Y, along.X);
        Vector2 Edge(float t, float side) => Vector2.Lerp(foot, tip, t) + across * side * 178 * MathF.Pow(MathF.Max(0, MathF.Sin(MathF.Pow(t, 0.85f) * MathF.PI)), 0.75f);
        var steps = Enumerable.Range(0, 61).Select(n => n / 60f).ToArray();
        uint colour = air?.Index switch { null => 0x9AA3AFu, < 20 => 0x3FAE5Au, < 40 => 0x8DC63Fu, < 60 => 0xF2C230u, < 80 => 0xEE7F31u, < 100 => 0xD2362Fu, _ => 0x7B2C8Bu };
        float gust = Gust(8, 3.6f);
        With(Matrix3x2.CreateRotation(MathF.Sin(gust * 6 * MathF.PI) * Hump(gust) * 0.026f, new(20, 492)), () =>
        {
            Line(new(20, 492), Vector2.Lerp(foot, tip, 0.1f), 20, C(0x6B4F2C));
            Shape([.. steps.Select(t => Edge(t, 1)), .. steps.Reverse().Select(t => Edge(t, -1))], C(colour));
            Line(foot, Vector2.Lerp(foot, tip, 0.93f), 5, C(0xFFFFFF, 0.28f));
            foreach (float t in new[] { 0.2f, 0.36f, 0.52f, 0.68f }) foreach (int side in new[] { 1, -1 }) Line(Vector2.Lerp(foot, tip, t), Vector2.Lerp(Vector2.Lerp(foot, tip, t + 0.12f), Edge(t + 0.12f, side), 0.8f), 3.5f, C(0xFFFFFF, 0.22f));
            var ink = air is { Index: >= 20 and < 60 } ? C(0x2C2A12) : C(0xFFFFFF);
            var place = Weather.Place(i.Text);
            if (air is null) { Say(place?.Name ?? "Air", 46, 116, 208, 330, ink, 700, Align.Center, Display); Para(place is null ? "Double-click for a place" : i.Trouble ?? "Asking…", 27, 146, 244, 260, 80, ink, Text, 500, Align.Center); return; }
            Say($"{Glide("index", air.Index, 0.5f, 0, 5):0}", 118, 126, 182, 310, ink, 700, Align.Center, Display);
            Say(air.Words, 38, 106, 262, 330, ink, 600, Align.Center);
            Say(place?.Name ?? "", 26, 116, 306, 270, ink, 500, Align.Center);
            Say($"PM2.5  {air.Fine:0}   PM10  {air.Coarse:0}", 20, 116, 338, 236, ink, 400, Align.Center);
        });
    }

    void Book(Item i)
    {
        Box(0, 10, 512, 340, 14, C(0x7A2E2A));
        for (int n = 2; n >= 0; n--) { Box(12 - n * 3, 4 + n * 5, 246, 324, 6, n == 0 ? C(0xFAF5E9) : C(0xD9D0BC)); Box(254 + n * 3, 4 + n * 5, 246, 324, 6, n == 0 ? C(0xFAF5E9) : C(0xD9D0BC)); }
        for (int n = 0; n < 10; n++) Box(256 - n * 2.2f, 4, n * 4.4f, 324, 0, C(0x8C7A58, 0.035f));
        var (ink, soft) = (C(0x2B2419), C(0x82745A));
        Say(DateTime.Today.ToString("d MMMM", English), 25, 30, 44, 200, soft, 500, Align.Center, "Georgia");
        if (i.Answer is not Past past) { Para(i.Trouble ?? "Asking Wikipedia…", 24, 34, 130, 190, 120, soft, "Georgia"); return; }
        int at = i.Page % past.Events.Length;
        float turn = Turned("page", $"{at}", 0.6f).Done;
        var (year, text, _) = past.Events[at];
        Say(year < 0 ? $"{-year} BC" : $"{year}", year < 0 ? 56 : 72, 16, 142, 230, C(0x7A2E2A, turn), 700, Align.Center, "Georgia");
        int ago = DateTime.Today.Year - year;
        Say(ago == 1 ? "a year ago" : $"{ago} years ago", 23, 30, 206, 200, C(0x2B2419, turn), 400, Align.Center, "Georgia");
        Say("Wikipedia", 18, 30, 300, 200, soft, 400, Align.Center, "Georgia");
        Para(text, text.Length > 150 ? 19 : 22, 282, 26, 202, 256, ink, "Georgia");
        Say($"{at + 1} / {past.Events.Length}", 17, 282, 306, 120, soft, 400, Align.Leading, "Georgia");
        Say("\uE76C", 24, 440, 304, 44, C(0x7A2E2A), 400, Align.Center, RoomWindow.IconFont);
        if (turn < 1)
        {
            // the leaf on its way over, seen from above: narrow while it stands
            float over = MathF.Cos(Smooth(turn) * MathF.PI) * 244, high = 10 * Hump(turn);
            Shape([new(256, 4), new(256 + over, 4 - high * 0.4f), new(256 + over, 328 + high), new(256, 328)], over > 0 ? C(0xF1EAD9) : C(0xFAF5E9));
            Line(new(256 + over, 4), new(256 + over, 328 + high), 3, C(0xC9BEA4));
        }
    }

    void Lamp(Item i)
    {
        Plate(0, 0, 512, 190, 30, C(0x343B47), C(0x20252D));
        var v = i.Answer as Visit;
        var glow = v is null ? C(0x6B7583) : v.Status is 0 or >= 500 ? C(0xFF4B3E) : v.Status >= 400 ? C(0xFFB52E) : C(0x46E07E);
        Disc(98, 95, 72, C(0x14171C));
        if (v is not null) Disc(98, 95, 58 + 13 * Hump(Gust(v.Status is 0 or >= 400 ? 1.4f : 6, 1.4f)), new(glow.R, glow.G, glow.B, 0.3f));
        Disc(98, 95, 50, glow);
        Disc(82, 76, 13, C(0xFFFFFF, 0.55f));
        string site = Uri.TryCreate(i.Text, UriKind.Absolute, out var u) ? u.Host.StartsWith("www.") ? u.Host[4..] : u.Host : "Website";
        Say(site, site.Length > 24 ? 20 : site.Length > 16 ? 27 : 34, 194, 56, 300, C(0xFFFFFF), 600);
        Say(v is null ? i.Text.Length == 0 ? "Double-click to choose" : "Asking…" : v.Status == 0 ? "No answer" : v.Status >= 400 ? $"Answers with error {v.Status}" : $"Up, {v.Milliseconds} ms", 28, 194, 101, 300, v is null ? C(0xB6C0CE) : glow, 600);
        if (v is not null) Say($"asked at {v.At:t}", 22, 194, 141, 300, C(0x9AA5B4));
    }

    /// <summary>The last answer is from too long ago to be shown as now's.</summary>
    static bool Old(Item i) => (i.Answer switch { Forecast f => f.At, Rain r => r.At, Air a => a.At, Wind w => w.At, Aurora a => a.At, _ => DateTime.Now }) < DateTime.Now.AddHours(-2);

    void News(Item i)
    {
        var ink = C(0x26241F);
        Box(8, 6, 392, 506, 3, C(0xCFCBC0));        // the pages under it
        Box(0, 0, 392, 506, 3, C(0xF4F1E8));
        var paper = i.Answer as Paper;
        Say(paper?.Title is { Length: > 0 } title ? title : "News", 34, 20, 40, 352, ink, 700, Align.Center, "Georgia");
        Line(new(20, 68), new(372, 68), 3, ink);
        Say(DateTime.Today.ToString("dddd, d MMMM yyyy", English), 16, 20, 82, 352, C(0x5C574C), 400, Align.Center, "Georgia");
        Line(new(20, 96), new(372, 96), 1.5f, ink);
        if (paper is null) { Para(i.Text.Length == 0 ? "Double-click and type a site’s address" : i.Trouble ?? "Fetching…", 25, 26, 126, 340, 140, C(0x5C574C), "Georgia"); return; }
        float set = Turned("news", paper.News.FirstOrDefault().Title ?? "", 0.9f, first: true).Done * (NewsLines + 2);      // line by line
        for (int n = 0; n < Math.Min(paper.News.Length, NewsLines); n++)
        {
            float y = NewsFirst + n * NewsStep;
            if (n > 0) Line(new(20, y), new(372, y), 1, C(0xB5AF9F));
            Para(paper.News[n].Title, 21, 22, y + 6, 348, NewsStep - 8, C(0x26241F, Math.Clamp(set - n, 0, 1)), "Georgia", n == 0 ? 700 : 400);
        }
    }
    public const float NewsFirst = 100, NewsStep = 66;
    public const int NewsLines = 6;

    void Currency(Item i)
    {
        // another rate: the coin turns over
        float flip = Turned("rate", $"{(i.Answer as Rate)?.Now}", 0.9f).Done;
        With(Matrix3x2.CreateScale(MathF.Max(0.04f, MathF.Abs(MathF.Cos(Smooth(flip) * MathF.Tau))), 1, new(256, 256)), () => Coin(i));
    }

    void Coin(Item i)
    {
        var dark = C(0x6E4A0C);
        Disc(256, 256, 252, C(0xC58A1C));
        for (int n = 0; n < 90; n++) Line(Turn(256, 256, 240, n / 90f), Turn(256, 256, 252, n / 90f), 4, C(0x9A6710));
        Disc(256, 256, 232, C(0xF2C14E));
        Ring(256, 256, 214, 5, C(0xC58A1C));
        Gleam(256, 256, 232, Gust(9, 1.1f));
        var (from, to) = Rate.Pair(i.Text) ?? ("", "");
        Say(from.Length == 0 ? "Currency" : $"1 {from}", 48, 76, 140, 360, dark, 600, Align.Center, Display);
        if (i.Answer is not Rate r) { Para(from.Length == 0 ? "Double-click to choose two" : i.Trouble ?? "Asking…", 32, 96, 210, 320, 120, dark, Text, 500, Align.Center); return; }
        Say(r.Now.ToString(r.Now >= 100 ? "0.0" : r.Now >= 0.1 ? "0.000" : "0.00000", CultureInfo.CurrentCulture), 100, 50, 240, 412, C(0x4A3005), 700, Align.Center, Display);
        Say(to, 48, 76, 322, 360, dark, 600, Align.Center, Display);
        double change = (r.Now / r.Before - 1) * 100;
        Say($"{(change >= 0 ? "▲" : "▼")} {Math.Abs(change):0.00}%", 34, 106, 382, 300, change >= 0 ? C(0x1F6B34) : C(0xA3271D), 600, Align.Center);
        Say(r.Day.ToString("d MMM", English), 25, 106, 422, 300, dark, 500, Align.Center);
    }

    void Parcel(Item i)
    {
        Plate(0, 0, 512, 420, 10, C(0xD3A36B), C(0xBC8A52));
        Box(0, 0, 512, 92, 10, C(0xC29259));                // the flaps, and the tape over them
        Line(new(0, 92), new(512, 92), 3, C(0x966A39));
        Box(212, 0, 88, 138, 0, C(0xE9D9B8, 0.85f));
        Box(34, 160, 444, 232, 6, C(0xFDFDFB));
        var (ink, soft) = (C(0x23272E), C(0x5D6673));
        if (i.Answer is not Project p) { Say(i.Text.Length == 0 ? "GitHub" : i.Text, 34, 58, 218, 396, ink, 600); Para(i.Text.Length == 0 ? "Double-click and type owner/name" : i.Trouble ?? "Asking GitHub…", 27, 58, 252, 396, 100, soft); return; }
        Say(p.Name, 34, 58, 196, 250, ink, 600);
        Say(p.Latest, 27, 308, 197, 146, soft, 400, Align.Trailing);
        Say((Glide("downloads", 1, 0.002f, 0, 4) * p.Downloads).ToString("N0", CultureInfo.CurrentCulture), 84, 56, 272, 400, ink, 700, Align.Leading, Display);
        Say("downloads", 27, 60, 348, 200, soft);
        Say($"★ {p.Stars:N0}", 32, 308, 346, 146, C(0xB07A00), 600, Align.Trailing);
    }

    static string Money(decimal n, string currency, bool cents = true) => (currency switch { "USD" => "$", "EUR" => "€", "GBP" => "£", _ => currency + " " }) + n.ToString(cents ? "N2" : "N0", CultureInfo.CurrentCulture);

    /// <summary>A till's receipt: today beside yesterday up to the same time, and the last two weeks day by day.</summary>
    void Receipt(Item i)
    {
        var paper = new List<Vector2> { new(0, 0), new(384, 0), new(384, 494) };
        for (int n = 23; n >= 0; n--) paper.Add(new(n * 16, n % 2 == 1 ? 511 : 494));
        Shape(paper, C(0xFBFBF8));
        var (ink, soft) = (C(0x23272E), C(0x6B7380));
        void Dashes(float y) { for (int x = 22; x < 358; x += 14) Line(new(x, y), new(x + 8, y), 2, C(0xA9B0BA)); }
        Say("PADDLE", 30, 22, 34, 200, ink, 700, Align.Leading, "Consolas");
        Say(DateTime.Now.ToString("ddd d MMM", English), 22, 182, 35, 180, soft, 400, Align.Trailing, "Consolas");
        Dashes(62);
        if (i.Answer is not Sales s) { Para(i.Trouble ?? (HasKey() ? "Asking Paddle…" : "Double-click to give it an API key that may read transactions"), 25, 22, 84, 340, 220, soft); return; }
        var now = DateTime.Now;
        var (today, then, yesterday) = (s.On(now), s.On(now.AddDays(-1)), s.On(now.Date.AddTicks(-1)));
        static string Count(int n) => n == 1 ? "1 sale" : $"{n} sales";
        Say("Today", 25, 22, 88, 160, soft, 500);
        Say(Count(today.Count), 25, 182, 88, 180, ink, 500, Align.Trailing);
        Say(Money(Math.Round((decimal)Glide("today", (float)today.Amount, 0.005f, 0, 5), 2), s.Currency), 62, 20, 138, 344, ink, 700, Align.Leading, Display);
        string change = Sales.Change(today.Amount, then.Amount);
        bool up = today.Amount >= then.Amount;
        if (change.Length > 0)
        {
            Box(22, 182, 104, 34, 17, up ? C(0xD8F0DF) : C(0xF9DEDB));
            Say($"{(change == "new" ? "" : up ? "▲ " : "▼ ")}{change.TrimStart('-', '+')}", 22, 22, 198, 104, up ? C(0x1B6B38) : C(0xA82A20), 700, Align.Center);
        }
        Say(change.Length > 0 ? "vs yesterday by now" : "nothing by now yesterday", 20, change.Length > 0 ? 136 : 22, 198, change.Length > 0 ? 226 : 340, soft);
        Dashes(236);
        Say("Yesterday", 23, 22, 260, 130, soft, 500);
        Say($"{Count(yesterday.Count)} · {Money(yesterday.Amount, s.Currency)}", 23, 132, 260, 230, ink, 500, Align.Trailing);
        var days = Enumerable.Range(0, Sales.Days).Select(n => s.On(now.Date.AddDays(n + 2 - Sales.Days).AddTicks(-1)).Amount).ToArray();
        decimal most = days.Max();
        for (int n = 0; n < days.Length; n++)
        {
            float x = 22 + n * 24.4f, high = most <= 0 ? 0 : Glide($"day{n}", (float)(Math.Max(0, days[n]) / most), 0.004f, 0, 4 + n * 0.25f) * 132;
            bool last = n == days.Length - 1;
            Box(x, 442 - MathF.Max(high, 3), 19, MathF.Max(high, 3), 3, last ? C(0x2468C8) : n == days.Length - 2 ? C(0x6E9BDD) : C(0xB4C4DC));
            Say(now.Date.AddDays(n + 1 - Sales.Days).ToString("ddd", English)[..1], 17, x - 4, 458, 27, last ? ink : soft, last ? 700 : 400, Align.Center);
        }
        Say(i.Trouble ?? (most > 0 ? $"best day {Money(most, s.Currency)}" : "no sales in two weeks"), 19, 22, 290, 340, soft);
        Say($"after tax, fees and refunds", 17, 22, 482, 340, soft, 400, Align.Center);
    }
    /// <summary>Whether a key is kept; the window knows where.</summary>
    public Func<bool> HasKey = () => false;

    // ---------- weather ----------

    void Weathers(Item i)
    {
        var sky = i.Answer as Forecast;
        var place = Weather.Place(i.Text);
        bool day = sky?.Day ?? true, dull = sky is { Code: >= 3 };
        var (top, foot) = !day ? (C(0x1B2747), C(0x36476F)) : dull ? (C(0x5C738C), C(0x8199AE)) : (C(0x1F78D1), C(0x57A9EA));
        Plate(0, 56, 512, 374, 34, top, foot);
        Symbol(sky?.Code ?? 1, day, 382, 108, 1, sky is null || !day && sky.Code <= 2 || sky.Code is 45 or 48 && Calm ? 0 : Going());           // it stands out over the plate's edge
        var soft = C(0xFFFFFF, 0.8f);
        if (place is null || sky is null)
        {
            Say(place is null ? "Weather" : place.Value.Name, 44, 30, 218, 452, C(0xFFFFFF), 600, Align.Leading, Display);
            Say(place is null ? "Double-click to choose a place" : i.Trouble ?? "Asking Open-Meteo…", 28, 30, 276, 452, soft);
            return;
        }
        Say($"{Glide("degrees", sky.Degrees, 0.5f, 0, 5):0}°", 112, 28, 134, 260, C(0xFFFFFF), 600, Align.Leading, Display);
        Say(place.Value.Name, 30, 32, 218, 300, C(0xFFFFFF), 600);
        Say(Old(i) ? $"at {sky.At:t}" : Weather.Words(sky.Code), 26, 32, 254, 300, soft);
        Line(new(30, 288), new(482, 288), 2, C(0xFFFFFF, 0.25f));
        var days = sky.Days.Skip(1).Take(4).ToArray();
        for (int n = 0; n < days.Length; n++)
        {
            float x = 18 + n * 119;
            Say(days[n].Day.ToString()[..3], 23, x, 312, 119, soft, 600, Align.Center);
            Symbol(days[n].Code, true, x + 59, 354, 0.3f);
            Say($"{days[n].High}°  {days[n].Low}°", 23, x, 403, 119, C(0xFFFFFF), 600, Align.Center);
        }
    }

    /// <summary>The sky's picture round a point; at size 1 it is about 220 wide.</summary>
    /// <param name="t">Seconds, for what turns and falls in it.</param>
    void Symbol(int code, bool day, float x, float y, float s, float t = 0)
    {
        var (sun, moon) = (C(0xFFC629), C(0xE9EDF6));
        void Light(float cx, float cy, float r)
        {
            if (!day) { Disc(cx, cy, r, moon); Disc(cx - r * 0.3f, cy - r * 0.2f, r * 0.2f, C(0xC3CADB)); Disc(cx + r * 0.3f, cy + r * 0.3f, r * 0.27f, C(0xC3CADB)); return; }
            for (int n = 0; n < 10; n++) Line(Turn(cx, cy, r * 1.2f, n / 10f + t / 40), Turn(cx, cy, r * 1.5f, n / 10f + t / 40), r * 0.2f, sun);
            Disc(cx, cy, r, sun);
        }
        void Cloud(float cx, float cy, Color4 c)
        {
            Disc(cx - 58 * s, cy + 12 * s, 38 * s, c); Disc(cx - 10 * s, cy - 18 * s, 54 * s, c); Disc(cx + 52 * s, cy + 4 * s, 44 * s, c);
            Box(cx - 96 * s, cy + 2 * s, 194 * s, 48 * s, 24 * s, c);
        }
        if (code == 0) { Light(x, y, 62 * s); return; }
        bool wet = code >= 51;
        if (code <= 2) Light(x + 44 * s, y - 22 * s, 46 * s);
        if (code is 45 or 48)
        {
            for (int n = 0; n < 4; n++) Box(x + ((n % 2 == 0 ? -96 : -66) + 14 * MathF.Sin(t * 0.6f + n * 2)) * s, y + (n * 34 - 58) * s, 164 * s, 17 * s, 8 * s, C(0xE4EAF0));
            return;
        }
        float up = wet ? 24 * s : 0;
        Cloud(x + 7 * s * MathF.Sin(t * 0.5f), y - up, code >= 95 ? C(0xAAB6C4) : code <= 2 ? C(0xFFFFFF) : C(0xE6ECF2));
        if (!wet) return;
        float under = y + 38 * s;
        if (code >= 95 && (t % 3.1f is < 0.16f or > 0.26f and < 0.5f || t == 0)) Shape([new(x + 8 * s, under - 14 * s), new(x - 34 * s, under + 34 * s), new(x - 4 * s, under + 34 * s), new(x - 18 * s, under + 76 * s), new(x + 34 * s, under + 18 * s), new(x + 4 * s, under + 18 * s), new(x + 28 * s, under - 14 * s)], sun);
        else if (code is >= 71 and <= 77 or 85 or 86) for (int n = 0; n < 5; n++)
        {
            float down = (t * 0.35f + n * 0.43f) % 1;
            Disc(x + (n * 38 - 76 + 7 * MathF.Sin(t * 1.7f + n)) * s, under + (t == 0 ? n % 2 * 26 + 8 : down * 74 - 12) * s, 11 * s, C(0xFFFFFF, t == 0 ? 1 : MathF.Min(1, 4 * (1 - down))));
        }
        if (code is >= 71 and <= 77 or 85 or 86 || code >= 95 && t == 0) return;
        for (int n = 0; n < 4; n++)
        {
            float down = t == 0 ? 0 : ((t * (code < 60 ? 0.9f : 1.7f) + n * 0.29f) % 1 * 70 - 26), high = code < 60 ? 22 : 44;
            Vector2 drop = new(x + (n * 44 - 56 - down * 0.36f) * s, under + down * s);
            Line(drop, drop + new Vector2(-high * 0.36f, high) * s, 12 * s, C(0x9ED4FF, t == 0 ? 1 : Math.Clamp((48 - down) / 24, 0, 1)));
        }
    }

    // ---------- the list ----------

    /// <summary>Where the list's lines stand on its sheet: the first one's middle, how far apart, and how wide the ticks' column is.</summary>
    public const float TodoFirst = 126, TodoStep = 47, TodoTicks = 92;
    public const int TodoLines = 8;

    void Todo(Item i)
    {
        Box(0, 28, 400, 484, 22, C(0x7B4F32));
        Box(22, 60, 356, 430, 6, C(0xFDFEFF));
        Box(120, 14, 160, 66, 12, C(0xAEB6C1));
        Box(164, 0, 72, 44, 20, C(0x8A939F));
        Disc(200, 22, 9, C(0x5A6370));
        var lines = Almanac.List(i.Text);
        if (lines.Length == 0) { Say("Double-click to write", 27, 22, TodoFirst + TodoStep, 356, C(0x7A828E), 400, Align.Center); return; }
        int shown = lines.Length > TodoLines ? TodoLines - 1 : lines.Length;
        for (int n = 0; n < shown; n++)
        {
            float y = TodoFirst + n * TodoStep;
            var (done, text) = lines[n];
            float ticked = Glide($"line{n}", done ? 1 : 0, 0.02f);
            if (done)
            {
                Box(44, y - 15, 30, 30, 7, C(0x2F8F5B, 0.3f + 0.7f * ticked));
                Vector2 a = new(51, y), b = new(57, y + 7), c = new(68, y - 7);
                Shape(ticked < 0.4f ? [a, Vector2.Lerp(a, b, ticked / 0.4f)] : [a, b, Vector2.Lerp(b, c, (ticked - 0.4f) / 0.6f)], C(0xFFFFFF), 4.5f);
            }
            else _pen.DrawRoundedRectangle(new RoundedRectangle(new RectF(45.5f, y - 13.5f, 27, 27), 6, 6), Ink(C(0x7A828E)), 3);
            Say(text, 27, TodoTicks, y - 1, 276, done ? C(0x8E96A1) : C(0x23272E));
            Line(new(40, y + 23), new(360, y + 23), 1.5f, C(0xD6DBE2));
        }
        if (shown < lines.Length) Say($"and {lines.Length - shown} more", 24, TodoTicks, TodoFirst + shown * TodoStep, 276, C(0x7A828E));
    }

    /// <summary>The calculator's keys, as they lie: b takes a digit back.</summary>
    public static readonly string[] Keys = ["Cb%/", "789*", "456-", "123+", "00.="];
    public const float KeysFrom = 128, KeyWide = 84, KeyHigh = 74.5f;
    public static string CalculatorShows(Item i) => i.Text.Split(' ')[0] is { Length: > 0 } shown ? shown : "0";

    void Calculator(Item i)
    {
        Plate(0, 0, 360, 512, 30, C(0x3E4654), C(0x2A303A));
        Box(18, 18, 324, 98, 14, C(0xCFDcC4));
        string shown = CalculatorShows(i);
        if (i.Text.Split(' ') is [_, _, not "=" and var waits, _]) Say(Face(waits[0]), 26, 30, 38, 40, C(0x1E2A1C, 0.7f), 600);
        Say(shown, shown.Length > 13 ? 34 : shown.Length > 9 ? 44 : 60, 30, 72, 300, C(0x1E2A1C), 600, Align.Trailing, "Bahnschrift");
        for (int row = 0; row < 5; row++)
            for (int n = row == 4 ? 1 : 0; n < 4; n++)
            {
                char key = Keys[row][n];
                bool wide = row == 4 && n == 1;
                float x = 12 + (wide ? 0 : n) * KeyWide + 5, y = KeysFrom + row * KeyHigh + 5, w = (wide ? 2 : 1) * KeyWide - 10;
                Box(x, y + 3, w, KeyHigh - 10, 14, C(0x15181D));
                y += 4 * Glide("key" + key, 0, 0.03f, 0, 12);
                Box(x, y, w, KeyHigh - 11, 14, key == '=' ? C(0xE4572E) : key is 'C' or 'b' or '%' || n == 3 ? C(0x6B7789) : C(0xF1F3F6));
                Say(Face(key), 33, x, y + (KeyHigh - 11) / 2, w, char.IsAsciiDigit(key) || key == '.' ? C(0x23272E) : C(0xFFFFFF), 600, Align.Center, key == 'b' ? RoomWindow.IconFont : Text);
            }
        static string Face(char key) => key switch { '*' => "×", '/' => "÷", '-' => "−", 'b' => "\uE750", _ => $"{key}" };
    }

    public static readonly Vector2 CountButton = new(200, 322), CountReset = new(322, 314);

    void Counter(Item i)
    {
        var (number, name) = Almanac.Count(i.Text);
        Ring(200, 42, 32, 12, C(0x8E98A5));
        Disc(200, 248, 190, C(0x7C8592));
        Plate(18, 66, 364, 364, 182, C(0xEEF1F5), C(0xA9B2BE));
        Box(64, 118, 272, 92, 14, C(0x23272E));
        float value = Glide("count", number, 0.01f, float.NaN, 11);
        for (int n = 0; n < 5; n++)
        {
            Plate(72 + n * 52, 126, 48, 76, 6, C(0xFFFFFF), C(0xD5DAE1));
            // a wheel only turns while the one after it goes from 9 to 0
            float place = MathF.Pow(10, 4 - n), below = value / place, over = n == 4 ? below % 1 : MathF.Max(0, below % 1 * place - (place - 1));
            int digit = (int)below % 10;
            Within(72 + n * 52, 128, 48, 72, () =>
            {
                Say($"{digit}", 58, 62 + n * 52, 163 - 72 * over, 68, C(0x23272E), 600, Align.Center, "Bahnschrift");
                if (over > 0) Say($"{(digit + 1) % 10}", 58, 62 + n * 52, 235 - 72 * over, 68, C(0x23272E), 600, Align.Center, "Bahnschrift");
            });
        }
        Say(name, 24, 60, 233, 280, C(0x3B4350), 600, Align.Center);
        Disc(CountButton.X, CountButton.Y + 5, 68, C(0x7A1F18));
        float down = 5 * Glide("button", 0, 0.03f, 0, 12);
        Disc(CountButton.X, CountButton.Y + down, 66, C(0xD8372F));
        Say("+1", 46, 140, CountButton.Y - 2 + down, 120, C(0xFFFFFF), 700, Align.Center, Display);
        Disc(CountReset.X, CountReset.Y, 26 - 4 * Glide("reset", 0, 0.03f, 0, 12), C(0x4B535E));
        Say("\uE72C", 22, CountReset.X - 26, CountReset.Y, 52, C(0xFFFFFF), 400, Align.Center, RoomWindow.IconFont);
    }

    /// <summary>It grows a little with every day it is watered, and hangs its leaves when it is forgotten. It doesn't die.</summary>
    void Plant(Item i)
    {
        var (grown, dry) = Almanac.Plant(i.Text, DateTime.Today);
        float thirst = Glide("thirst", Math.Clamp((dry - 1) / 5f, 0, 1), quick: 2), high = Glide("high", 70 + Math.Min(grown, 20) * 11, 0.3f, quick: 2);
        static Color4 Mix(uint a, uint b, float t) { var (x, y) = (C(a), C(b)); return new(x.R + (y.R - x.R) * t, x.G + (y.G - x.G) * t, x.B + (y.B - x.B) * t, 1); }
        var (green, stalk) = (Mix(0x3FA34D, 0xA98F4A, thirst), Mix(0x2E7D3A, 0x8A7440, thirst));
        // the stem leans over with thirst, and sways in the breeze
        float gust = Gust(8, 3.6f), sway = MathF.Sin(gust * 6 * MathF.PI) * Hump(gust) * 13;
        Vector2 Stem(float t) => new(200 + MathF.Sin(t * 3) * 10 + t * t * (thirst * 84 + sway), 360 - t * high * (1 - 0.3f * thirst * t));
        void Blade(Vector2 at, float turn, float size)
        {
            var (on, side) = (Turn(0, 0, size, turn), Turn(0, 0, size * 0.3f, turn + 0.25f));
            Shape([.. Enumerable.Range(0, 13).Select(n => at + on * (n / 12f) + side * MathF.Sin(n / 12f * MathF.PI)), .. Enumerable.Range(0, 13).Reverse().Select(n => at + on * (n / 12f) - side * MathF.Sin(n / 12f * MathF.PI))], green);
            Line(at, at + on * 0.8f, 2.5f, stalk);
        }
        Shape([.. Enumerable.Range(0, 25).Select(n => Stem(n / 24f))], stalk, 10);
        int leaves = 2 + Math.Min(grown, 20) / 2;
        for (int n = 0; n < leaves; n++)
        {
            float t = 0.25f + 0.7f * n / Math.Max(1, leaves - 1);
            Blade(Stem(t), (n % 2 == 0 ? -1 : 1) * (0.17f + 0.2f * thirst), 88 - 30 * t);
        }
        var top = Stem(1);
        if (grown < 7) Blade(top, 0.02f + 0.3f * thirst, 50);
        else { for (int n = 0; n < 7; n++) { var petal = Turn(top.X, top.Y, 25, n / 7f); Disc(petal.X, petal.Y, 17, Mix(0xF06A9B, 0xB08A70, thirst)); } Disc(top.X, top.Y, 16, C(0xFFD43B)); }
        Shape([new(108, 372), new(292, 372), new(268, 506), new(132, 506)], C(0xC4623A));
        Box(94, 346, 212, 44, 8, C(0xD97548));
        float rain = Turned("water", i.Text, 1.3f).Done;
        if (rain < 1 && dry == 0) for (int n = 0; n < 8; n++) if (rain * 1.6f - n * 0.08f is > 0 and < 1 and var falls) Disc(122 + n * 47 % 160, 30 + falls * falls * 310, 8, C(0x5BA7F5));
        Say(dry > 0 ? "Water me" : grown == 1 ? "1 day" : $"{grown} days", 29, 110, 440, 180, C(0xFFFFFF), 600, Align.Center);
    }

    public static readonly string[] Answers = ["Yes", "No", "Surely", "Not today", "Ask again", "Looks good", "I doubt it", "Go for it", "Sleep on it", "Sooner than you think", "Better not", "Why not?"];

    void EightBall(Item i)
    {
        Disc(256, 256, 252, C(0x0F1013));
        Disc(236, 232, 214, C(0x1B1D22));
        Disc(170, 118, 40, C(0xFFFFFF, 0.14f));
        if (i.Page == 0) { Disc(256, 256, 118, C(0xF6F7F9)); Say("8", 170, 156, 250, 200, C(0x0F1013), 700, Align.Center, Display); return; }
        Disc(256, 256, 172, C(0x05060A));
        // the answer comes up out of the dark, and rocks until it is still
        float up = Turned("ask", $"{i.Answers}", 1.5f, first: true).Done, clear = Math.Clamp(up * 2.2f - 0.5f, 0, 1);
        With(Matrix3x2.CreateRotation(MathF.Sin(up * 14) * (1 - up) * 0.5f, new(256, 270)) * Matrix3x2.CreateScale(0.6f + 0.4f * Smooth(clear), new Vector2(256, 262)), () => Answer(i, clear));
    }

    void Answer(Item i, float clear)
    {
        var white = C(0xFFFFFF, clear);
        Shape([Turn(256, 270, 164, 0.5f), Turn(256, 270, 164, 0.5f + 1 / 3f), Turn(256, 270, 164, 0.5f - 1 / 3f)], C(0x2446B8, clear));
        string answer = Answers[(i.Page - 1) % Answers.Length];
        if (answer.Length > 11) Para(answer, 30, 176, 192, 160, 130, white, Text, 600, Align.Center); else Say(answer, answer.Length > 6 ? 36 : 54, 146, 226, 220, white, 700, Align.Center);
    }

    void Dice(Item i)
    {
        Plate(0, 0, 512, 512, 96, C(0xD8372F), C(0xB3251F));
        float rolled = Turned("throw", $"{i.Answers}", 0.9f).Done;
        int n = rolled < 1 ? (int)(rolled * 11 + i.Page) * 5 % 6 + 1 : Math.Clamp(i.Page, 1, 6);
        void Pip(int x, int y) => Disc(256 + x * 134, 256 + y * 134, 50, C(0xFFFFFF));
        if (n % 2 == 1) Pip(0, 0);
        if (n > 1) { Pip(-1, -1); Pip(1, 1); }
        if (n > 3) { Pip(1, -1); Pip(-1, 1); }
        if (n == 6) { Pip(-1, 0); Pip(1, 0); }
    }

    /// <summary>Four seconds in, four still, six out, as long as it is on.</summary>
    void Breathe(Item i)
    {
        float t = i.Since is null ? 0 : (float)(i.Ran.TotalSeconds % 14);
        if (i.Since is not null) Again();
        float full = i.Since is null ? 0 : t < 4 ? Smooth(t / 4) : t < 8 ? 1 : 1 - Smooth((t - 8) / 6);
        full = Glide("full", full, 0.004f, quick: 12);
        Disc(256, 256, 252, C(0x123440));
        for (int n = 0; n < 8; n++) { var at = Turn(256, 256, 26 + 92 * full, n / 8f + full * 0.12f); Disc(at.X, at.Y, 62 + 60 * full, C(n % 2 == 0 ? 0x59C9B5u : 0x4AA3D8u, 0.3f)); }
        Disc(256, 256, 58 + 34 * full, C(0xEAF9F5, 0.92f));
        string word = i.Since is null ? "Begin" : t < 4 ? "In" : t < 8 ? "Hold" : "Out";
        Say(word, 40, 156, 246, 200, C(0x123440), 600, Align.Center, Display);
        Say(i.Since is null ? "4 · 4 · 6" : $"{MathF.Ceiling(t < 4 ? 4 - t : t < 8 ? 8 - t : 14 - t)}", 25, 156, 284, 200, C(0x2D5C66), 500, Align.Center);
    }

    void Cradle(Item i)
    {
        // a click lets one ball go; it loses a little with every knock
        float t = i.Since is null ? 99 : (float)i.Ran.TotalSeconds, swing = 0.52f * MathF.Exp(-t / 9) * MathF.Cos(t * 4.6f);
        if (t < 45 && !Calm) Again(); else swing = 0;
        Box(20, 340, 472, 60, 14, C(0x4A2F1E));
        Box(20, 340, 472, 14, 7, C(0x6B4630));
        foreach (int x in new[] { 44, 456 }) Box(x, 20, 12, 330, 5, C(0xB9C1CB));
        Box(38, 14, 436, 14, 7, C(0xDDE2E8));
        for (int n = 0; n < 5; n++)
        {
            float x = 160 + n * 48, lean = n == 0 && swing < 0 ? swing : n == 4 && swing > 0 ? swing : 0;
            Vector2 top = new(x, 26), ball = top + new Vector2(MathF.Sin(lean), MathF.Cos(lean)) * 240;
            Line(top, ball, 3.5f, C(0x9AA3AF));
            Disc(ball.X, ball.Y, 24, C(0x7F8995)); Disc(ball.X - 2, ball.Y - 3, 20, C(0xC3CAD3)); Disc(ball.X - 8, ball.Y - 9, 6, C(0xFFFFFF, 0.9f));
        }
    }

    void Candle(Item i)
    {
        bool lit = i.Text != "out";
        float burns = Glide("lit", lit ? 1 : 0, 0.01f, quick: 7);
        // the saucer with its ear, the wax
        Ring(262, 446, 26, 11, C(0xA9782F));
        Box(24, 440, 228, 50, 25, C(0xC9943F));
        Box(56, 478, 164, 26, 13, C(0xA9782F));
        Plate(94, 214, 88, 240, 14, C(0xFFF6E0), C(0xE3D3B0));
        Box(94, 208, 88, 20, 10, burns > 0.05f ? C(0xFFE9AE) : C(0xF4EAD0));
        Box(104, 222, 13, 62, 6, C(0xFFF6E0)); Box(158, 222, 11, 38, 5, C(0xFFF6E0));
        Line(new(138, 218), new(138, 190), 6, C(0x2B2419));
        if (burns > 0.02f)
        {
            float t = lit ? Going() : 0;
            float lean = MathF.Sin(t * 2.3f) * 7 + MathF.Sin(t * 7.1f) * 3.5f, tall = burns * (1 + 0.06f * MathF.Sin(t * 11) + 0.05f * MathF.Sin(t * 5.3f));
            void Flame(float wide, float high, Color4 c) => Shape([.. Enumerable.Range(0, 41).Select(n =>
            {
                float a = n / 40f * MathF.Tau, up = (1 - MathF.Cos(a)) / 2;        // round below, drawn out to a point above
                return new Vector2(138 + MathF.Sin(a) * wide * burns * MathF.Pow(1 - up, 0.55f) * 1.5f + lean * up * up, 206 - up * high * tall);
            })], c);
            Flame(36, 176, C(0xF9912B)); Flame(26, 128, C(0xFFC93C)); Flame(14, 72, C(0xFFF6CF));
        }
        float gone = Turned("out", i.Text, 2.2f).Done;
        if (!lit && gone < 1) for (int n = 0; n < 7; n++) if (gone * 1.5f - n * 0.07f is > 0 and < 1 and var rise) Disc(138 + MathF.Sin(rise * 7 + n) * 15 * rise, 184 - rise * 160, 5 + 9 * rise, C(0x9AA3AF, 1 - rise));
    }

    /// <summary>It looks at the pointer, blinks, and now and then its tail moves. A click strokes it.</summary>
    void Cat(Item i)
    {
        var (fur, light) = (C(0x2C2B33), C(0x3D3B46));
        float stroked = i.Since is null ? 99 : (float)i.Ran.TotalSeconds;
        bool glad = stroked < 3;
        if (glad) Again();
        float gust = glad ? stroked / 3 : Gust(6, 2.6f), wag = MathF.Sin(gust * (glad ? 8 : 4) * MathF.PI) * Hump(gust) * 24;
        Shape([.. Enumerable.Range(0, 25).Select(n => n / 24f).Select(t => new Vector2(284 + MathF.Sin(t * 2.7f) * 82 + wag * t * t, 478 - t * 190))], fur, 30);
        Disc(284 + MathF.Sin(2.7f) * 82 + wag, 288, 15, light);
        Disc(196, 400, 112, fur); Box(84, 398, 224, 112, 46, fur);
        Disc(196, 432, 56, light);
        foreach (int side in new[] { -1, 1 }) { Box(196 + side * 44 - 32, 470, 64, 38, 19, light); Shape([new(196 + side * 138, 40), new(196 + side * 28, 104), new(196 + side * 134, 178)], fur); Shape([new(196 + side * 122, 72), new(196 + side * 62, 112), new(196 + side * 118, 150)], C(0xE59AA5)); }
        With(Matrix3x2.CreateScale(1.14f, 1, new(196, 196)), () => Disc(196, 196, 126, fur));
        var to = ToPointer(i) + new Vector2(0, 0.12f);
        var look = to / MathF.Max(1, to.Length() * 1.4f) * new Vector2(22, 20);
        var (x, y) = (Glide("x", look.X, 0.4f, quick: 14), Glide("y", look.Y, 0.4f, quick: 14));
        float shut = MathF.Max(0.06f, 1 - Hump(Gust(5, 0.24f)));
        foreach (int side in new[] { -1, 1 })
        {
            Vector2 eye = new(196 + side * 58, 188);
            if (glad) { Shape([.. Enumerable.Range(0, 13).Select(n => eye + new Vector2((n - 6) * 5.4f, 12 - Hump(n / 12f) * 24))], C(0xF3D34A), 8); continue; }
            With(Matrix3x2.CreateScale(1, shut, eye), () => { Disc(eye.X, eye.Y, 40, C(0xF3D34A)); Disc(eye.X + x, eye.Y + y, 19, C(0x14131A)); Disc(eye.X + x + 6, eye.Y + y - 7, 6, C(0xFFFFFF)); });
        }
        Shape([new(182, 240), new(210, 240), new(196, 254)], C(0xE59AA5));
        foreach (int side in new[] { -1, 1 })
        {
            Shape([.. Enumerable.Range(0, 9).Select(n => new Vector2(196 + side * n * 3.4f, 254 + Hump(n / 8f) * 12))], C(0xE8E6EE), 3.5f);
            for (int n = -1; n <= 1; n++) Line(new(196 + side * 62, 252 + n * 11), new(196 + side * 132, 248 + n * 21), 2.5f, C(0xE8E6EE, 0.8f));
        }
    }

    /// <summary>A click feeds them.</summary>
    void Aquarium(Item i)
    {
        float t = Going(), fed = i.Since is null ? 99 : (float)i.Ran.TotalSeconds, come = Glide("come", fed < 7 ? 1 : 0, 0.01f, quick: 1.6f);
        Box(0, 0, 512, 372, 22, C(0x2B3240));
        Plate(12, 30, 488, 322, 12, C(0x3BA7D9), C(0x11557F));
        Within(12, 30, 488, 322, () =>
        {
            for (int n = 0; n < 4; n++) { float x = 40 + n * 130 + 18 * MathF.Sin(t * 0.4f + n); Shape([new(x, 30), new(x + 40, 30), new(x - 40, 352), new(x - 110, 352)], C(0xFFFFFF, 0.06f)); }
            Box(6, 318, 500, 60, 26, C(0xE2C48D));
            for (int n = 0; n < 16; n++) Disc(24 + n * 31, 330 + n * 7 % 13, 6 + n * 5 % 4, C(n % 3 == 0 ? 0xC79F63u : n % 3 == 1 ? 0xF1DBB0u : 0xA8B4BFu));
            foreach (var (x, high, c) in new[] { (56f, 170f, 0x2F9E5Bu), (84f, 120f, 0x46B872u), (430f, 200f, 0x2F9E5Bu), (460f, 140f, 0x46B872u), (404f, 90f, 0x6CC94Fu) })
                Shape([.. Enumerable.Range(0, 17).Select(n => n / 16f).Select(u => new Vector2(x + MathF.Sin(u * 5 + t * 1.1f + x) * 13 * u, 330 - u * high))], C(c), 11);
            for (int n = 0; n < 7; n++) { float up = (t * 0.16f + n * 0.31f) % 1; Ring(338 + n % 3 * 9 + 8 * MathF.Sin(up * 14 + n), 322 - up * 290, 4 + n % 3 * 2, 2, C(0xFFFFFF, 0.65f)); }
            if (fed < 7) for (int n = 0; n < 9; n++) { float deep = 40 + (fed - n * 0.12f) * 30; if (deep > 40 && deep < 96 + n * 9) Disc(210 + n * 41 % 104 + 4 * MathF.Sin(t * 2 + n), deep, 4.5f, C(0xC8652B)); }
            foreach (var (n, size, pace, deep, body, fin) in new[] { (0, 1f, 0.31f, 150f, 0xFF8A2Bu, 0xFFFFFFu), (1, 0.74f, 0.43f, 226f, 0xF7D13Du, 0xF2A516u), (2, 0.86f, 0.25f, 276f, 0xE8506Bu, 0xFFC1CBu), (3, 0.6f, 0.52f, 106f, 0x7C5CE0u, 0xC2B2FFu), (4, 0.56f, 0.38f, 194f, 0x5BE3C2u, 0x1E9A86u) })
            {
                // each to and fro on its own; to the food when there is any
                float swim = t * pace + n * 1.9f, ahead = MathF.Cos(swim);
                Vector2 own = new(256 + 190 * MathF.Sin(swim), deep + 13 * MathF.Sin(swim * 2.3f)), food = new(256 + (n - 2) * 48 + 12 * MathF.Sin(t * 2 + n), 92 + n % 2 * 34);
                float side = Glide($"side{n}", come > 0.4f ? n < 2 ? 1 : -1 : ahead > 0 ? 1 : -1, 0.02f, quick: 6);
                With(Matrix3x2.CreateScale(size * (MathF.Abs(side) < 0.15f ? 0.15f : side), size) * Matrix3x2.CreateTranslation(Vector2.Lerp(own, food, Smooth(come))), () => Fish(C(body), C(fin), MathF.Sin(t * 9 + n)));
            }
        });
        Box(12, 30, 488, 7, 3, C(0xDDF4FF, 0.75f));
        Box(150, 6, 212, 14, 7, C(0x46505F));
    }

    /// <summary>It looks to the right, round 0, 0.</summary>
    void Fish(Color4 body, Color4 fin, float beat)
    {
        Shape([new(-30, 0), new(-66 + 5 * beat, -26 + 6 * beat), new(-56 + 7 * beat, 0), new(-66 + 5 * beat, 26 + 6 * beat)], fin);
        Shape([new(-16, -18), new(4, -38), new(20, -18)], fin);
        _pen.FillEllipse(new Ellipse(new(0, 0), 42, 24), Ink(body));
        Box(-8, -21, 9, 42, 4, fin);
        Shape([new(4, 6), new(-10, 15 + 4 * beat), new(-2, 0)], fin);
        Disc(25, -6, 7, C(0xFFFFFF)); Disc(27, -6, 3.6f, C(0x14171C));
    }

    // ---------- more that moves ----------

    /// <summary>A click turns it over.</summary>
    void Hourglass(Item i)
    {
        float over = Smooth(Turned("turn", $"{i.Page}", 0.7f).Done), left = i.Until is null ? 0 : Math.Clamp((float)(i.Left.TotalMinutes / i.Minutes), 0, 1);
        bool runs = left > 0 && over >= 1;
        float t = runs ? Going() : 0;
        if (Turned("rest", $"{i.Until is null}", 0.6f).Done is < 1 and var ended && i.Until is null) over = 1 + MathF.Sin(ended * 18) * (1 - ended) * 0.02f;
        // turned about its middle it would reach out of its sheet: it draws itself in on the way
        float near = 1 - 0.36f * MathF.Abs(MathF.Sin(over * MathF.PI));
        With(Matrix3x2.CreateRotation((over - 1) * MathF.PI, new(160, 256)) * Matrix3x2.CreateScale(near, new Vector2(160, 256)), () =>
        {
            foreach (int x in new[] { 38, 268 }) Box(x, 30, 14, 452, 6, C(0x8A5A34));
            // the glass: two bulbs, as wide at a height as this says
            static float Wide(float y) { float u = MathF.Abs(y - 256) / 210; return u >= 1 ? 92 : 9 + 83 * MathF.Pow(MathF.Sin(MathF.Min(u * 1.5f, 1) * MathF.PI / 2), 1.6f); }
            List<Vector2> Bulb(float from, float to, float slim) => [.. Enumerable.Range(0, 31).Select(n => from + (to - from) * n / 30).Select(y => new Vector2(160 + Wide(y) - slim, y)), .. Enumerable.Range(0, 31).Select(n => to + (from - to) * n / 30).Select(y => new Vector2(160 - Wide(y) + slim, y))];
            Shape(Bulb(46, 466, 0), C(0xCFE3EA));
            Shape(Bulb(50, 462, 5), C(0xEAF5F8));
            var sand = C(0xE0A33E);
            // the bulbs aren't boxes: what is left goes by the square root, near enough for the eye
            float upper = 236 - 150 * MathF.Sqrt(left), lower = 462 - 150 * (1 - MathF.Sqrt(left));
            if (left > 0.002f) Shape([.. Bulb(upper, 256, 6)], sand);
            if (left < 0.998f) Shape([new(160, MathF.Max(300, lower - 26 * Hump(1 - left))), .. Bulb(MathF.Min(lower, 460), 462, 6)], sand);
            if (runs)
            {
                Line(new(160, 250), new(160, lower - 6), 5, sand);
                for (int n = 0; n < 5; n++) { float f = (t * 1.6f + n * 0.21f) % 1; Disc(160 + (n - 2) * 9 * f, lower - 14 * Hump(f) - 4, 3, sand); }
            }
            Shape([.. Enumerable.Range(0, 13).Select(n => 80 + n * 9f).Select(y => new Vector2(160 - Wide(y) + 18, y))], C(0xFFFFFF, 0.8f), 7);
            foreach (int y in new[] { 0, 468 }) { Box(12, y, 296, 44, 14, C(0x6B4226)); Box(12, y, 296, 15, 7, C(0x9A6A41)); }
        });
        if (over is < 1) return;
        var shown = TimeSpan.FromSeconds(Math.Ceiling(left * i.Minutes * 60));
        Say(i.Until is null ? $"{i.Minutes} min" : $"{(int)shown.TotalMinutes}:{shown.Seconds:00}", 27, 40, 492, 240, C(0xFFE9C4), 600, Align.Center);
    }

    /// <summary>Two needles over what Windows plays, whatever it is that plays.</summary>
    void SoundMeter(Item i)
    {
        var heard = Loud?.Invoke();
        Plate(0, 0, 512, 236, 22, C(0x32363E), C(0x1B1E23));
        bool moves = false;
        foreach (var (n, name, peak) in new[] { (0, "LEFT", heard?.Left ?? 0), (1, "RIGHT", heard?.Right ?? 0) })
        {
            // from 40 decibels below the loudest; quick up, slowly down, as a needle's weight makes it
            float goal = peak <= 0 ? 0 : Math.Clamp(1 + MathF.Log10(peak) / 2, 0, 1), at = Glide(name, goal, 0.004f, 0, goal > i.Moves.GetValueOrDefault(name) ? 22 : 5);
            moves |= at > 0;
            float x = 18 + n * 244;
            Box(x, 18, 232, 176, 12, C(0x0E0F12));
            Plate(x + 5, 23, 222, 166, 9, C(0xFFF0C2), C(0xF6CF7C));
            Vector2 On(float r, float v) => Turn(x + 116, 206, r, (v - 0.5f) * 0.27f);
            Shape([.. Enumerable.Range(0, 21).Select(k => On(140, k / 20f * 0.8f))], C(0x2B2419), 4);
            Shape([.. Enumerable.Range(0, 9).Select(k => On(140, 0.8f + k / 8f * 0.2f))], C(0xC6372F), 9);
            for (int k = 0; k <= 10; k++) Line(On(140, k / 10f), On(k % 2 == 0 ? 156 : 150, k / 10f), 3, k > 8 ? C(0xC6372F) : C(0x2B2419));
            Say(name, 19, x, 128, 232, C(0x6B5A34), 600, Align.Center);
            Within(x + 5, 23, 222, 166, () => { Line(On(0, at), On(150, at), 4, C(0x1D1A14)); Disc(x + 116, 200, 26, C(0x1D1A14)); });
            Disc(x + 206, 46, 8, at > 0.9f ? C(0xFF3B2E) : C(0x9A5A3A));
        }
        Say(heard is null ? "no sound device" : "VU", 20, 0, 214, 512, C(0xB6C0CE), 600, Align.Center);
        Again(moves ? 0 : 0.2);        // in silence it only listens
    }

    /// <summary>The harder the processor works, the hotter the wax and the faster it goes.</summary>
    void LavaLamp(Item i)
    {
        float load = Glide("load", (Pc.Cpu ?? 0) / 100, 0.004f, quick: 1.5f), t = Spin("flow", (0.6f + 3.4f * load) / 60) * MathF.Tau;
        static Color4 Mix(uint a, uint b, float t) { var (x, y) = (C(a), C(b)); return new(x.R + (y.R - x.R) * t, x.G + (y.G - x.G) * t, x.B + (y.B - x.B) * t, 1); }
        float hot = MathF.Min(1, load * 1.4f);
        // cool, violet, hot: straight from one end to the other it would go through grey
        var (wax, glow) = hot < 0.5f ? (Mix(0x36D6C3, 0xB45CF0, hot * 2), Mix(0xB6FFF1, 0xE9C6FF, hot * 2)) : (Mix(0xB45CF0, 0xFF5A2B, hot * 2 - 1), Mix(0xE9C6FF, 0xFFD36B, hot * 2 - 1));
        static float Wide(float y) => 46 + 46 * MathF.Sin(MathF.Pow(Math.Clamp((y - 52) / 330, 0, 1), 1.25f) * MathF.PI * 0.72f);
        List<Vector2> Glass(float slim) => [.. Enumerable.Range(0, 31).Select(n => 52 + n * 11f).Select(y => new Vector2(118 + Wide(y) - slim, y)), .. Enumerable.Range(0, 31).Select(n => 382 - n * 11f).Select(y => new Vector2(118 - Wide(y) + slim, y))];
        Shape(Glass(0), Mix(0x1B4A66, 0x6A1F3C, hot));
        Shape(Glass(7), Mix(0x0F2F48, 0x43112B, hot));
        Disc(118, 382, 66, wax);
        // whole turns of the flow each, so that nothing jumps when it starts over
        foreach (var (k, off, r) in new[] { (3, 0f, 32f), (4, 1.3f, 24f), (5, 2.9f, 19f), (2, 4.1f, 36f), (6, 5.2f, 14f), (7, 0.7f, 11f) })
        {
            float y = 226 - 140 * MathF.Cos(t * k + off), fits = MathF.Min(r, Wide(y) - 14), x = 118 + MathF.Sin(t * (k + 1) + off * 2) * MathF.Max(0, Wide(y) - fits - 12), tall = 1 + 0.22f * MathF.Sin(t * k + off);
            _pen.FillEllipse(new Ellipse(new(x, y), fits / tall, fits * tall), Ink(wax));
            Disc(x - fits * 0.25f, y - fits * 0.3f, fits * 0.4f, new(glow.R, glow.G, glow.B, 0.55f));
        }
        Line(new(118 - Wide(120) + 18, 120), new(118 - Wide(250) + 18, 250), 6, C(0xFFFFFF, 0.25f));
        Shape([new(78, 0), new(158, 0), new(168, 58), new(68, 58)], C(0xC3CAD3)); Shape([new(78, 0), new(104, 0), new(98, 58), new(68, 58)], C(0xE7EBF0));
        Shape([new(26, 376), new(210, 376), new(176, 452), new(214, 512), new(22, 512), new(60, 452)], C(0xAAB3BE)); Shape([new(26, 376), new(80, 376), new(92, 452), new(74, 512), new(22, 512), new(60, 452)], C(0xD5DBE2));
        Say($"{(Pc.Cpu ?? 0):0}%", 27, 58, 420, 120, C(0x23272E), 700, Align.Center);
    }

    /// <summary>Its sails go as fast as the wind there.</summary>
    void Windmill(Item i)
    {
        var wind = Old(i) ? null : i.Answer as Wind;
        var place = Weather.Place(i.Text);
        float turn = Spin("sails", wind is null ? 0 : MathF.Min(wind.Speed / 70f, 1.1f)) * MathF.Tau;
        Shape([new(152, 150), new(248, 150), new(286, 420), new(114, 420)], C(0xF3EBDC)); Shape([new(152, 150), new(184, 150), new(172, 420), new(114, 420)], C(0xD9CDB6));
        Shape([new(140, 156), new(200, 92), new(260, 156)], C(0xB8452F));
        Box(182, 214, 36, 44, 18, C(0x4F6E86)); Box(178, 336, 44, 84, 20, C(0x7A4B2C));
        With(Matrix3x2.CreateRotation(turn, new(200, 160)), () =>
        {
            for (int n = 0; n < 4; n++) With(Matrix3x2.CreateRotation(n * MathF.PI / 2 + 0.6f, new(200, 160)), () =>
            {
                Box(204, 12, 36, 112, 3, C(0xFFFFFF, 0.95f));
                for (int k = 0; k <= 4; k++) Line(new(200, 14 + k * 27), new(240, 14 + k * 27), 3, C(0x7A4B2C));
                Line(new(222, 14), new(222, 122), 3, C(0x7A4B2C));
                Line(new(200, 160), new(200, 10), 8, C(0x5B3A22));
            });
        });
        Disc(200, 160, 14, C(0x3B2616));
        Box(0, 388, 400, 124, 24, C(0x2F6B4A));
        if (wind is null) { Say(place?.Name ?? "Wind", 32, 24, 424, 352, C(0xFFFFFF), 600); Say(place is null ? "Double-click for a place" : i.Trouble ?? "Asking Open-Meteo…", 24, 24, 470, 352, C(0xC4E3D2)); return; }
        Say($"{Glide("speed", wind.Speed, 0.5f, 0, 5):0} {Wind.Unit}", 46, 22, 428, 240, C(0xFFFFFF), 700, Align.Leading, Display);
        Say($"gusts {wind.Gust}", 24, 236, 430, 142, C(0xC4E3D2), 500, Align.Trailing);
        Say($"from the {wind.Side}, {place?.Name}", 24, 24, 480, 300, C(0xC4E3D2), 500);
        // the vane: to where it blows
        With(Matrix3x2.CreateRotation((wind.From + 180) * MathF.PI / 180, new(354, 478)), () => Shape([new(354, 456), new(370, 498), new(354, 488), new(338, 498)], C(0xFFD43B)));
    }

    /// <summary>The pen draws the last earthquake over and over; the paper runs meanwhile.</summary>
    void Seismograph(Item i)
    {
        var all = (i.Answer as Quakes)?.All;
        Plate(0, 0, 512, 400, 24, C(0x3E4A3F), C(0x2A332B));
        Box(20, 20, 472, 176, 8, C(0xF6F1E0));
        float t = Gust(11, 6), shift = t * 66;
        Within(20, 20, 472, 176, () =>
        {
            for (int n = 0; n < 9; n++) Line(new(20 + ((n * 66 - shift) % 594 + 594) % 594, 20), new(20 + ((n * 66 - shift) % 594 + 594) % 594, 196), 1.5f, C(0xD9CFB2));
            for (int n = 1; n < 4; n++) Line(new(20, 20 + n * 44), new(492, 20 + n * 44), 1.5f, C(0xE4DBC2));
            float size = all is [var a, ..] ? Math.Clamp((float)(a.Size - 1.5) / 5, 0.12f, 1) : 0;
            // the record of one shock: a sharp start and a long end, always the same place on the paper when it stands
            float Swing(float x) { float s = (x - 130) / 100; return MathF.Sin(x * 1.9f) * 1.6f + (s < 0 ? 0 : size * 76 * MathF.Min(1, s * 7) * MathF.Exp(-s * 1.15f) * (MathF.Sin(x * 0.61f) * 0.7f + MathF.Sin(x * 0.37f + 1) * 0.3f)); }
            float drawn = t <= 0 ? 452 : t * 452;
            var line = Enumerable.Range(0, (int)(drawn / 2) + 1).Select(n => new Vector2(20 + n * 2, 108 - Swing(n * 2))).ToList();
            if (line.Count > 1) Shape(line, C(0xB3251F), 3);
            var tip = line[^1];
            Line(tip, new(tip.X + 30, 20), 5, C(0x3B4350)); Disc(tip.X, tip.Y, 6, C(0x3B4350));
        });
        var (white, soft) = (C(0xF6F1E0), C(0xB9C6B4));
        if (all is null or []) { var place = Weather.Place(i.Text); Say(place?.Name ?? "Earthquakes", 34, 26, 244, 460, white, 600); Say(place is null ? "Double-click to choose a place" : i.Trouble ?? (all is null ? "Asking the seismologists…" : "None was felt or measured lately"), 25, 26, 296, 460, soft); return; }
        static string Ago(TimeSpan t) => t.TotalMinutes < 60 ? $"{Math.Max(1, (int)t.TotalMinutes)} min ago" : t.TotalHours < 48 ? $"{(int)t.TotalHours} h ago" : $"{(int)t.TotalDays} days ago";
        var last = all[0];
        Say(last.Size.ToString("0.0", CultureInfo.CurrentCulture), 82, 22, 250, 140, last.Size >= 5 ? C(0xFF8A7A) : white, 700, Align.Leading, Display);
        Say(last.Where, 27, 166, 230, 326, white, 600);
        Say($"{Ago(DateTime.UtcNow - last.Utc)}, {last.Deep:0} km deep", 24, 166, 268, 326, soft);
        for (int n = 1; n < all.Length; n++)
        {
            Say(all[n].Size.ToString("0.0", CultureInfo.CurrentCulture), 25, 26, 290 + n * 38, 60, white, 600);
            Say(all[n].Where, 23, 82, 290 + n * 38, 270, soft);
            Say(Ago(DateTime.UtcNow - all[n].Utc), 23, 346, 290 + n * 38, 142, soft, 400, Align.Trailing);
        }
    }

    // ---------- ten more ----------

    /// <summary>A shape shaded from one height to another.</summary>
    void Veil(IReadOnlyList<Vector2> points, float top, float foot, Color4 from, Color4 to)
    {
        using var stops = _pen.CreateGradientStopCollection([new GradientStop(0, from), new GradientStop(1, to)]);
        using var brush = _pen.CreateLinearGradientBrush(new LinearGradientBrushProperties(new(0, top), new(0, foot)), stops);
        using var path = _gpu.Shapes.CreatePathGeometry();
        using (var sink = path.Open())
        {
            sink.BeginFigure(points[0], FigureBegin.Filled);
            for (int n = 1; n < points.Count; n++) sink.AddLine(points[n]);
            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
        }
        _pen.FillGeometry(path, brush);
    }

    void HolidayBoard(Item i)
    {
        Box(0, 44, 512, 356, 22, C(0x23483A)); Box(12, 56, 488, 332, 14, C(0x2E5C4A));
        // the string of lights along its upper edge
        static Vector2 Wire(float u) => new(14 + u * 484, 40 + 34 * MathF.Abs(MathF.Sin(u * MathF.PI * 3)));
        float t = Going();
        Shape([.. Enumerable.Range(0, 61).Select(n => Wire(n / 60f))], C(0x14261F), 9);
        for (int n = 0; n < 12; n++)
        {
            var at = Wire((n + 0.5f) / 12);
            uint c = (n % 4) switch { 0 => 0xFF6B5Eu, 1 => 0xFFD257u, 2 => 0x6FD6FFu, _ => 0x8BE88Bu };
            float on = 0.5f + 0.5f * MathF.Sin(t * 1.7f + n * 2.4f);
            Box(at.X - 6, at.Y - 2, 12, 12, 3, C(0x14261F));
            Disc(at.X, at.Y + 20, 13, C(0x14261F)); Disc(at.X, at.Y + 20, 12, C(c, 0.45f + 0.55f * on));
            Disc(at.X, at.Y + 20, 5, C(0xFFFFFF, on * 0.8f));
        }
        var (white, soft) = (C(0xFFFFFF), C(0xB9D6C8));
        var days = (i.Answer as Holidays)?.Days.Where(d => d.Day >= DateTime.Today).DistinctBy(d => d.Day).Take(4).ToArray();
        if (days is null or [])
        {
            Say($"Holidays {i.Text}", 36, 34, 170, 444, white, 600);
            Say(i.Text.Length == 0 ? "Double-click to choose a country" : i.Trouble ?? (days is null ? "Asking date.nager.at…" : "None is known"), 26, 34, 222, 444, soft);
            return;
        }
        static string When(DateTime day) => (day - DateTime.Today).Days switch { 0 => "today", 1 => "tomorrow", var n => $"in {n} days" };
        Say(days[0].Name, 38, 34, 146, 444, white, 700, Align.Leading, Display);
        Say($"{days[0].Day.ToString("ddd", English)} {days[0].Day:M}, {When(days[0].Day)}", 26, 34, 192, 444, C(0xFFD257), 600);
        for (int n = 1; n < days.Length; n++)
        {
            Line(new(34, 176 + n * 50), new(478, 176 + n * 50), 1.5f, C(0xFFFFFF, 0.16f));
            Say(days[n].Name, 24, 34, 201 + n * 50, 300, white, 500);
            Say(When(days[n].Day), 23, 340, 201 + n * 50, 138, soft, 400, Align.Trailing);
        }
    }

    /// <summary>Since when somebody has been at the PC without a break; null while nobody is.</summary>
    public DateTime? Sat;

    /// <summary>What is left in the mug is what is left until the next break.</summary>
    void Mug(Item i)
    {
        float minutes = Sat is { } since ? (float)(DateTime.UtcNow - since).TotalMinutes : 0, left = Glide("left", Math.Clamp(1 - minutes / i.Minutes, 0, 1), 0.002f, quick: 2);
        bool over = left <= 0;
        float rock = over ? MathF.Sin(Gust(9, 1.6f) * MathF.PI * 6) * Hump(Gust(9, 1.6f)) * 0.05f : 0;
        With(Matrix3x2.CreateRotation(rock, new(180, 350)), () =>
        {
            Ring(306, 206, 62, 24, C(0xD3E3EA)); Ring(306, 206, 62, 12, C(0xEEF6F9));
            Box(56, 90, 248, 262, 34, C(0xD3E3EA)); Box(68, 90, 224, 250, 26, C(0xF3F9FB));
            float top = 326 - 206 * left;
            if (left > 0.01f)
            {
                float t = Going();
                Within(68, 90, 224, 250, () =>
                {
                    Box(76, top, 208, 332 - top, 20, C(0x6B3E22)); Box(76, top, 208, MathF.Min(26, 332 - top), 6, C(0x8D5A34));
                    for (int n = 0; n < 4; n++) Disc(104 + n * 50 + 6 * MathF.Sin(t * 0.6f + n), top + 10, 5, C(0xC99868));
                });
                // the steam is a thing too, so it is as solid as the mug
                for (int n = 0; n < 3; n++)
                {
                    float up = (t * 0.22f + n / 3f) % 1;
                    Shape([.. Enumerable.Range(0, 13).Select(k => new Vector2(124 + n * 56 + 9 * MathF.Sin(k * 0.55f + t * 2 + n), 78 - up * 30 - k * 3.2f))], C(0xE9EEF2, Hump(up) * left > 0.25f ? 0.95f : 0), 9);
                }
            }
            Box(82, 104, 14, 190, 7, C(0xFFFFFF, 0.75f));
        });
        Box(0, 352, 440, 108, 26, C(0x8A5A34)); Box(0, 352, 440, 14, 7, C(0xAD7748));
        Say(over ? "Time for a break" : Sat is null ? "Enjoy your break" : $"{(int)(i.Minutes - minutes) + 1} min to a break", 34, 20, 396, 400, C(0xFFFFFF), 600, Align.Center);
        Say(Sat is null ? "it starts when you are back" : $"{(int)minutes} min at the PC", 23, 20, 434, 400, C(0xF1D9BF), 400, Align.Center);
    }

    /// <summary>The last answers of 1.1.1.1, in milliseconds, the newest last; -1 for none.</summary>
    public readonly List<int> Echoes = [];
    public int EchoesRead;
    public const int MostEchoes = 30;

    /// <summary>The ball is as quick as the connection.</summary>
    void PingPong(Item i)
    {
        int? last = Echoes.Count > 0 ? Echoes[^1] : null;
        bool plays = last >= 0;
        float way = Math.Clamp(0.42f + (last ?? 0) / 160f, 0.42f, 2.4f), at = Spin("ball", plays ? 0.5f / way : 0);
        Box(0, 0, 512, 330, 24, C(0x1B3A5C)); Box(12, 12, 488, 196, 14, C(0x2A6FB0));
        Box(18, 18, 476, 184, 10, C(0xFFFFFF)); Box(23, 23, 466, 174, 7, C(0x2F7CC4));
        Line(new(23, 110), new(489, 110), 3, C(0xFFFFFF, 0.8f));
        bool there = at < 0.5f;
        float go = there ? at * 2 : 2 - at * 2, x = 70 + go * 372;
        // it is struck a little higher and lower each time
        float from = 110 + 44 * MathF.Sin(there ? 1.3f : 2.6f), to = 110 + 44 * MathF.Sin(there ? 2.6f : 1.3f), y = there ? from + (to - from) * go : to + (from - to) * go;
        float up = plays ? MathF.Abs(MathF.Sin(go * MathF.PI * 1.5f)) * 24 : 0;
        if (!plays) (x, y) = (300, 168);
        foreach (int side in new[] { 0, 1 })
        {
            float hit = plays ? MathF.Max(0, 1 - MathF.Abs(go - side) * 6) : 0, px = side == 0 ? 50 - 6 * (1 - hit) : 462 + 6 * (1 - hit), py = 110 + ((side == 0 ? 44 * MathF.Sin(1.3f) : 44 * MathF.Sin(2.6f)) * (plays ? 1 : 0));
            With(Matrix3x2.CreateRotation((side == 0 ? -1 : 1) * (0.25f + hit * 0.3f), new(px, py)), () => { Box(px - 6, py + 20, 12, 42, 5, C(0xC99868)); Disc(px, py, 29, C(0x20242B)); Disc(px, py, 26, side == 0 ? C(0xD9403A) : C(0x3A3F49)); });
        }
        Disc(x + up * 0.3f, y + 6 + up * 0.5f, 8, C(0x0B2740, 0.35f));
        Line(new(256, 14), new(256, 206), 7, C(0xF3F6FA)); Line(new(256, 14), new(256, 206), 2, C(0x8FA3B8));
        Disc(x, y - up, 10 + up * 0.08f, C(0xFFFFFF));
        Say(last is null ? "Ping" : plays ? $"{Glide("ms", last.Value, 0.5f, quick: 6):0} ms" : "No answer", 50, 22, 248, 260, plays || last is null ? C(0xFFFFFF) : C(0xFF9A8F), 700, Align.Leading, Display);
        Say(last is null ? "asking 1.1.1.1…" : "from 1.1.1.1", 23, 24, 294, 240, C(0xA9C6E4));
        for (int n = 0; n < Echoes.Count; n++)
        {
            float high = Echoes[n] < 0 ? 72 : Math.Clamp(Echoes[n] * 0.72f, 5, 72);
            Box(490 - (Echoes.Count - n) * 7, 306 - high, 5, high, 2, Echoes[n] < 0 ? C(0xE4572E) : Echoes[n] > 80 ? C(0xF2C14E) : C(0x5BE38B));
        }
    }

    public static readonly Keys[] Locks = [System.Windows.Forms.Keys.CapsLock, System.Windows.Forms.Keys.NumLock, System.Windows.Forms.Keys.Scroll];

    void KeyLamps(Item i)
    {
        Plate(0, 0, 512, 176, 24, C(0x3A404A), C(0x22262D));
        for (int n = 0; n < Locks.Length; n++)
        {
            bool on = Control.IsKeyLocked(Locks[n]);
            float x = 14 + n * 164, lit = Glide($"lamp{n}", on ? 1 : 0, 0.01f, quick: 12), down = 5 * lit;
            Box(x, 16, 156, 146, 18, C(0x14171C)); Plate(x + 4, 16 + down, 148, 132, 16, C(0x565E6B), C(0x434A55));
            Disc(x + 78, 58 + down, 21, C(0x1B1E23)); Disc(x + 78, 58 + down, 16, C(0x2F4A38));
            Disc(x + 78, 58 + down, 34, C(0x5BE38B, 0.28f * lit)); Disc(x + 78, 58 + down, 16, C(0x7DFFAA, lit)); Disc(x + 73, 53 + down, 5, C(0xFFFFFF, 0.25f + 0.6f * lit));
            Say(n switch { 0 => "Caps", 1 => "Num", _ => "Scroll" }, 27, x, 116 + down, 156, on ? C(0xFFFFFF) : C(0xA9B2BF), 600, Align.Center);
        }
    }

    // The continents, a few points each, by eye: enough for dots four degrees apart.
    static readonly float[][] Lands =
    [
        [-168, 66, -156, 71, -128, 70, -110, 68, -95, 69, -82, 68, -94, 59, -82, 55, -79, 52, -78, 62, -65, 59, -56, 52, -66, 45, -70, 42, -76, 35, -81, 31, -80, 25, -83, 29, -90, 30, -97, 27, -97, 22, -91, 19, -87, 21, -88, 16, -83, 14, -83, 10, -78, 8, -82, 7, -88, 13, -97, 16, -106, 21, -113, 30, -118, 34, -124, 41, -124, 48, -134, 57, -147, 61, -158, 57, -166, 61],
        [-78, 8, -72, 12, -62, 10, -52, 5, -50, 0, -35, -6, -39, -16, -48, -26, -57, -36, -65, -42, -69, -53, -74, -50, -73, -38, -70, -20, -76, -14, -81, -5, -78, 2],
        [-55, 82, -25, 83, -20, 72, -42, 60, -52, 66, -58, 75, -70, 78],
        [-6, 35, 10, 37, 11, 33, 20, 31, 32, 31, 37, 21, 43, 11, 51, 12, 41, -2, 40, -15, 35, -22, 32, -29, 25, -34, 18, -34, 12, -17, 13, -6, 9, 3, 4, 6, -8, 4, -17, 14, -16, 23, -9, 31],
        [49, -12, 50, -16, 47, -25, 44, -24, 44, -16],
        [-9, 37, -9, 43, -1, 44, -4, 48, 3, 51, 8, 54, 9, 57, 11, 54, 20, 55, 24, 59, 29, 60, 22, 61, 25, 65, 17, 62, 16, 56, 11, 59, 5, 60, 12, 66, 25, 71, 40, 67, 44, 67, 60, 69, 72, 72, 100, 77, 113, 74, 140, 72, 170, 70, 180, 68, 179, 63, 163, 60, 162, 56, 156, 52, 156, 60, 142, 59, 135, 54, 141, 49, 130, 42, 127, 35, 125, 39, 118, 39, 122, 36, 122, 30, 110, 21, 106, 19, 109, 12, 105, 9, 100, 13, 103, 2, 98, 9, 94, 17, 88, 22, 80, 15, 77, 8, 73, 18, 67, 25, 57, 26, 51, 28, 48, 30, 52, 24, 57, 24, 59, 21, 52, 16, 44, 12, 39, 21, 34, 29, 36, 36, 27, 37, 29, 41, 41, 41, 37, 46, 31, 46, 28, 43, 23, 40, 22, 37, 19, 41, 13, 45, 18, 40, 16, 38, 12, 42, 8, 44, 3, 42, 0, 39, -5, 36],
        [-6, 50, 2, 51, 1, 53, -2, 58, -6, 58, -4, 54], [-24, 66, -14, 66, -14, 64, -22, 63], [130, 32, 140, 35, 142, 40, 146, 44, 141, 46, 139, 38, 132, 36],
        [109, 1, 117, 7, 118, 1, 115, -4, 110, -3], [95, 5, 104, -2, 106, -6, 101, -3], [131, 0, 141, -2, 150, -10, 141, -9, 137, -5], [120, 18, 124, 12, 126, 7, 122, 8],
        [114, -22, 122, -18, 131, -12, 136, -12, 136, -16, 140, -17, 142, -11, 146, -19, 153, -27, 150, -37, 141, -38, 136, -34, 130, -32, 116, -35], [172, -34, 178, -38, 171, -46, 167, -46, 173, -40],
    ];

    static readonly Lazy<Vector3[]> Land = new(() =>
    {
        static bool In(float[] shape, double lon, double lat)
        {
            bool inside = false;
            for (int n = 0, m = shape.Length - 2; n < shape.Length; m = n, n += 2)
                if (shape[n + 1] > lat != shape[m + 1] > lat && lon < (shape[m] - shape[n]) * (lat - shape[n + 1]) / (shape[m + 1] - shape[n + 1]) + shape[n]) inside = !inside;
            return inside;
        }
        List<Vector3> all = [];
        for (int lat = -86; lat < 86; lat += 4)
        {
            int round = Math.Max(4, (int)(90 * Math.Cos(lat * Math.PI / 180)));
            for (int n = 0; n < round; n++) { double lon = -180 + 360.0 * n / round; if (lat < -70 || Lands.Any(l => In(l, lon, lat))) all.Add(Station.OnEarth(lat, lon)); }
        }
        return [.. all];
    });

    /// <summary>The earth from above the station, lit as it is now, with the way it goes next.</summary>
    void SpaceStation(Item i)
    {
        const float cx = 256, cy = 206, r = 182;
        var station = i.Answer as Station;
        var now = DateTime.UtcNow;
        var at = station?.Now(now);
        var under = at is { } p ? p : Station.OnEarth(25, 15);
        // the station stands a little above the middle, so the earth is turned as it goes
        float east = MathF.Atan2(under.X, under.Z), north = MathF.Asin(Math.Clamp(under.Y, -1, 1)) * 0.7f;
        Vector3 Seen(Vector3 v)
        {
            float x = v.X * MathF.Cos(east) - v.Z * MathF.Sin(east), z = v.X * MathF.Sin(east) + v.Z * MathF.Cos(east);
            return new(x, v.Y * MathF.Cos(north) - z * MathF.Sin(north), v.Y * MathF.Sin(north) + z * MathF.Cos(north));
        }
        Vector2 Put(Vector3 seen, float high = 1) => new(cx + seen.X * r * high, cy - seen.Y * r * high);
        // where the sun is overhead, to a degree or two
        var sun = Station.OnEarth(-23.44 * Math.Cos((now.DayOfYear + 10) * Math.Tau / 365.25), (12 - now.TimeOfDay.TotalHours) * 15);
        Disc(cx, cy, r + 12, C(0x6FB6F2)); Disc(cx, cy, r + 6, C(0x1D5FA8)); Disc(cx, cy, r, C(0x123A6E));
        foreach (var v in Land.Value)
        {
            var seen = Seen(v);
            if (seen.Z < 0.05f) continue;
            float day = Math.Clamp(Vector3.Dot(v, sun) * 5 + 0.5f, 0, 1);
            var to = Put(seen);
            Disc(to.X, to.Y, 2 + 3.6f * seen.Z, new Color4(0.24f + 0.24f * day, 0.34f + 0.5f * day, 0.42f - 0.02f * day, 1));
        }
        var (white, soft) = (C(0xFFFFFF), C(0xA9C6E4));
        if (at is not null)
        {
            // dashes that run along the way of the next forty minutes
            float run = Going() * 0.5f % 1;
            for (float m = 1 - run; m < 40; m += 1)
                if (station!.Now(now.AddMinutes(m)) is { } next && Seen(next) is { Z: > 0 } s) { var d = Put(s, 1.03f); Disc(d.X, d.Y, 3.4f, C(0xFFD43B, 1 - m / 46)); }
            var here = Put(Seen(under), 1.05f);
            With(Matrix3x2.CreateRotation(-0.35f, here), () =>
            {
                foreach (int side in new[] { -1, 1 }) for (int n = 0; n < 2; n++) foreach (int half in new[] { -1, 1 })
                    { float x = here.X + side * (28 + n * 17); Box(x - 6, here.Y + (half < 0 ? -27 : 4), 12, 23, 2, C(0xE0A33E)); Line(new(x, here.Y + half * 5), new(x, here.Y + half * 26), 1.5f, C(0x8A5A1E)); }
                Box(here.X - 52, here.Y - 3, 104, 6, 2, C(0xDDE2E8)); Box(here.X - 9, here.Y - 19, 18, 38, 8, C(0xFFFFFF)); Box(here.X - 16, here.Y - 7, 32, 14, 6, C(0xC3CAD3));
            });
            if (run < 0.2f) Disc(here.X, here.Y - 22, 5, C(0xFF5A4E));
        }
        Box(46, 384, 420, 104, 24, C(0x15243B));
        if (at is null) { Say("Space station", 34, 66, 416, 380, white, 600, Align.Center); Say(i.Trouble ?? "Asking where it is…", 24, 66, 458, 380, soft, 400, Align.Center); return; }
        double lat = Math.Asin(under.Y) * 180 / Math.PI, lon = Math.Atan2(under.X, under.Z) * 180 / Math.PI;
        Say($"{Math.Abs(lat):0.0}° {(lat < 0 ? "S" : "N")}  {Math.Abs(lon):0.0}° {(lon < 0 ? "W" : "E")}", 36, 66, 415, 380, white, 700, Align.Center, Display);
        Say($"{station!.High:0} km up, {(Vector3.Dot(under, sun) > -0.34f ? "in the sun" : "in the earth’s shadow")}", 24, 66, 458, 380, soft, 400, Align.Center);
    }

    void NorthernLights(Item i)
    {
        var lights = i.Answer as Aurora;
        float strong = Glide("strong", lights is null ? 0 : Math.Clamp((float)lights.Kp / 6, 0.16f, 1), 0.01f, 0, 2), t = Going() * 0.5f;
        Box(0, 0, 512, 440, 22, C(0xE9EDF2)); Plate(16, 16, 480, 300, 6, C(0x060B1E), C(0x17324A));
        Within(16, 16, 480, 300, () =>
        {
            for (int n = 0; n < 40; n++) Disc(20 + n * 83 % 472, 20 + n * 47 % 190, 1.2f + n % 3 * 0.6f, C(0xFFFFFF, 0.35f + 0.4f * MathF.Abs(MathF.Sin(t * 1.4f + n))));
            foreach (var (n, foot, high, c) in new[] { (0, 176f, 150f, 0xB05CFFu), (1, 214f, 150f, 0x35E0A1u), (2, 246f, 120f, 0x7CFF9Bu) })
            {
                Vector2 Hem(float u) => new(16 + u * 480, foot + 22 * MathF.Sin(u * 7 + t * 0.7f + n * 2) + 9 * MathF.Sin(u * 17 - t * 1.1f + n));
                float Tall(float u) => high * (0.35f + 0.65f * strong) * (0.72f + 0.28f * MathF.Sin(u * 11 + t * 0.9f + n * 3));
                List<Vector2> hem = [.. Enumerable.Range(0, 41).Select(k => Hem(k / 40f))], edge = [.. Enumerable.Range(0, 41).Select(k => (40 - k) / 40f).Select(u => Hem(u) - new Vector2(0, Tall(u)))];
                Veil([.. hem, .. edge], foot - high, foot + 20, C(c, 0), C(c, 0.12f + 0.5f * strong));
                for (int k = 0; k < 40; k++) { float u = (k + 0.5f) / 40; var a = Hem(u); Line(a, a - new Vector2(0, Tall(u) * 0.8f), 5, C(c, strong * 0.16f * MathF.Abs(MathF.Sin(k * 1.7f + t * 1.6f)))); }
            }
            Shape([new(16, 316), new(16, 270), new(90, 236), new(150, 268), new(236, 226), new(320, 272), new(410, 240), new(496, 276), new(496, 316)], C(0x0A1420));
            Box(330, 276, 44, 26, 2, C(0x1E1410)); Shape([new(322, 278), new(352, 256), new(382, 278)], C(0x2E201A)); Box(346, 284, 13, 11, 1, C(0xFFC85A));
        });
        var (ink, soft) = (C(0x23272E), C(0x66707E));
        if (lights is null) { Say("Aurora", 34, 24, 350, 460, ink, 600); Say(i.Trouble ?? "Asking NOAA…", 24, 24, 396, 460, soft); return; }
        Say($"Kp {lights.Kp.ToString("0.#", CultureInfo.CurrentCulture)}", 46, 24, 352, 160, ink, 700, Align.Leading, Display);
        Say(Aurora.Words(lights.Kp), 29, 186, 354, 304, lights.Kp >= 5 ? C(0x1E8E5A) : ink, 600, Align.Trailing);
        Say(lights.Next is { } next ? $"up to Kp {next.Kp.ToString("0.#", CultureInfo.CurrentCulture)} on {next.Utc.ToLocalTime().ToString("dddd", English)}, {next.Utc.ToLocalTime():t}" : "no forecast after this", 24, 24, 402, 464, soft);
    }

    /// <summary>Where the button under the days begins.</summary>
    public const float HabitButton = 424;

    void Habit(Item i)
    {
        var (days, name) = Almanac.Habit(i.Text);
        var today = DateTime.Today;
        bool done = days.Contains(today);
        Box(0, 0, 400, 512, 26, C(0xF7F1E3)); Box(0, 0, 400, 10, 5, C(0xFFFFFF));
        var ink = C(0x3B3427);
        Say(name.Length > 0 ? name : "A habit", 29, 28, 48, 256, ink, 700, Align.Leading, Display);
        int row = Almanac.Streak(days, today);
        Say(name.Length > 0 ? row == 0 ? "start today" : row == 1 ? "1 day" : $"{row} days in a row" : "Double-click to name it", 23, 28, 88, 260, C(0x8A7D64));
        // the flame grows with the days
        float big = Glide("flame", row == 0 ? 0 : 0.55f + 0.45f * MathF.Min(1, row / 14f), 0.004f, quick: 6);
        if (big > 0.02f)
        {
            float t = Going(), lean = 5 * MathF.Sin(t * 5) + 2 * MathF.Sin(t * 11);
            void Flame(float w, float h, uint c) => Shape([.. Enumerable.Range(0, 25).Select(n => n / 24f * MathF.Tau).Select(a => new Vector2(332 + MathF.Sin(a) * w * big * (1 - 0.5f * MathF.Max(0, MathF.Cos(a))) + lean * MathF.Max(0, MathF.Cos(a)), 78 - MathF.Cos(a) * h * big * (MathF.Cos(a) > 0 ? 1.5f : 0.7f)))], C(c));
            Flame(30, 38, 0xF2782E); Flame(18, 22, 0xFFD257);
        }
        // five weeks, today the last
        int first = (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek, place = ((int)today.DayOfWeek - first + 7) % 7;
        for (int n = 0; n < 35; n++)
        {
            var day = today.AddDays(n - 28 - place);
            float x = 47 + n % 7 * 51, y = 148 + n / 7 * 53;
            if (day > today) { Disc(x, y, 4, C(0xDDD2BA)); continue; }
            float full = Glide($"{day:MMdd}", days.Contains(day) ? 1 : 0, 0.01f, quick: 10);
            Disc(x, y, 20, C(0xE6DCC5));
            if (full > 0) Disc(x, y, 20 * full, C(0x4CB071));
            if (full > 0.5f) Shape([new(x - 8, y), new(x - 2, y + 7), new(x + 9, y - 7)], C(0xFFFFFF), 4);
            if (day == today) Ring(x, y, 23, 3, ink);
        }
        float press = Glide("press", 0, 0.01f, quick: 8) * 4;
        Box(28, HabitButton + press, 344, 62, 31, done ? C(0x4CB071) : ink);
        Say(done ? "Done today" : "Do it today", 28, 28, HabitButton + 30 + press, 344, C(0xFFFFFF), 600, Align.Center);
    }

    /// <summary>For how long the snow whirls after a shake.</summary>
    const float SnowFalls = 15;

    void SnowGlobe(Item i)
    {
        float since = i.Since is null || Calm ? 99 : (float)i.Ran.TotalSeconds, air = Math.Clamp(1 - since / SnowFalls, 0, 1), whirl = MathF.Exp(-since * 0.5f);
        if (air > 0) Again();
        float t = (float)(Now % 3600);
        Disc(210, 206, 204, C(0xD3E3EA)); Disc(210, 206, 194, C(0x16305A));
        using var ball = _gpu.Shapes.CreateEllipseGeometry(new Ellipse(new(210, 206), 194, 194));
        using var layer = _pen.CreateLayer(null);
        _pen.PushLayer(new LayerParameters1 { ContentBounds = new Vortice.RawRectF(0, 0, 420, 420), GeometricMask = ball, MaskAntialiasMode = AntialiasMode.PerPrimitive, MaskTransform = Matrix3x2.Identity, Opacity = 1 }, layer);
        Disc(292, 92, 26, C(0xFFF1C4));
        Shape([new(0, 330), new(96, 210), new(170, 290), new(270, 190), new(420, 330)], C(0x24477C));
        float deep = 322 + 12 * air;        // what whirls doesn't lie
        foreach (var (x, high) in new[] { (92f, 130f), (330f, 158f), (366f, 96f) })
        {
            Box(x - 6, deep - 12, 12, 26, 2, C(0x5B3A22));
            for (int n = 0; n < 3; n++) { float y = deep - 8 - n * high * 0.26f, w = 46 - n * 11; Shape([new(x - w, y), new(x, y - high * 0.42f), new(x + w, y)], C(0x2E7D54)); Shape([new(x - w * 0.42f, y - high * 0.24f), new(x, y - high * 0.42f), new(x + w * 0.42f, y - high * 0.24f)], C(0xF4F9FC)); }
        }
        Box(164, deep - 76, 104, 86, 3, C(0xA9472F)); Box(236, deep - 142, 18, 46, 2, C(0x7A3322));
        Shape([new(146, deep - 72), new(216, deep - 132), new(286, deep - 72)], C(0xF4F9FC)); Shape([new(166, deep - 74), new(216, deep - 114), new(266, deep - 74)], C(0x7A3322));
        Box(180, deep - 56, 26, 26, 2, C(0xFFD257)); Box(226, deep - 58, 26, 60, 2, C(0x5B2A1C)); Line(new(193, deep - 56), new(193, deep - 30), 3, C(0x7A3322));
        Disc(210, deep + 330, 340, C(0xF4F9FC));
        const int flakes = 90;
        for (int n = 0; n < flakes; n++)
        {
            if (n >= flakes * air) break;
            float own = n * 0.618034f % 1, fall = (n * 0.754877f + t * (0.07f + 0.05f * own)) % 1;
            Disc(30 + own * 360 + (10 + 90 * whirl) * MathF.Sin(t * (0.8f + 3 * whirl) + n), 20 + fall * 330 + 60 * whirl * MathF.Cos(t * 3.4f + n * 1.3f), 3 + n % 3 * 1.4f, C(0xFFFFFF, 0.95f));
        }
        _pen.PopLayer();
        Shape(Arc(210, 206, 172, -0.21f, -0.09f), C(0xFFFFFF, 0.75f), 12); Shape(Arc(210, 206, 172, -0.06f, -0.04f), C(0xFFFFFF, 0.75f), 12);
        Shape([new(70, 384), new(350, 384), new(388, 498), new(32, 498)], C(0x7A4B2C)); Box(56, 374, 308, 28, 12, C(0x9A6A41)); Box(24, 482, 372, 30, 12, C(0x5B3A22));
    }

    /// <summary>The key under a point of the piano: 0 is the lower C, 12 the upper; null beside the keys.</summary>
    public static int? PianoKey(Vector2 p)
    {
        if (p.Y is < 84 or > 284 || p.X is < 16 or >= 496) return null;
        int white = (int)((p.X - 16) / 60);
        if (p.Y < 204) for (int n = 0; n < Blacks.Length; n++) if (MathF.Abs(p.X - 16 - Blacks[n].After * 60) < 20) return Blacks[n].Key;
        return Whites[white];
    }

    static readonly int[] Whites = [0, 2, 4, 5, 7, 9, 11, 12];
    static readonly (int After, int Key)[] Blacks = [(1, 1), (2, 3), (4, 6), (5, 8), (6, 10)];

    void Piano(Item i)
    {
        Plate(0, 0, 512, 304, 20, C(0x2B2024), C(0x140E10)); Box(12, 72, 488, 10, 3, C(0x9E2B34));
        Say("Desk Labs", 27, 0, 40, 512, C(0xD9B56A), 600, Align.Center, "Georgia");
        for (int n = 0; n < 8; n++)
        {
            float down = Glide($"key{Whites[n]}", 0, 0.01f, quick: 7);
            Box(17 + n * 60, 76, 58, 208, 7, C(0xB9B2A4)); Box(17 + n * 60, 76, 58, 200 + 7 * down, 7, new Color4(1, 0.985f - 0.16f * down, 0.95f - 0.6f * down, 1));
        }
        foreach (var (after, key) in Blacks)
        {
            float down = Glide($"key{key}", 0, 0.01f, quick: 7), x = 16 + after * 60 - 19;
            Box(x, 76, 38, 128, 5, C(0x0D0B0C)); Box(x + 4, 76, 30, 112 + 8 * down, 5, new Color4(0.23f + 0.75f * down, 0.2f + 0.56f * down, 0.22f + 0.1f * down, 1));
        }
    }

    public static readonly Vector2 GameAt = new(28, 28);
    public const float GameCell = 128;

    /// <summary>The click plays the crosses, Desk Labs the noughts.</summary>
    void TicTacToe(Item i)
    {
        string board = Almanac.Board(i.Text);
        var (won, line) = Almanac.Winner(board);
        bool full = !board.Contains('.');
        Box(0, 0, 440, 512, 20, C(0x8A5A34)); Box(12, 12, 416, 488, 12, C(0x2C3A34));
        var chalk = C(0xF1F4EE, 0.92f);
        for (int n = 1; n < 3; n++) { Line(GameAt + new Vector2(n * GameCell, 6), GameAt + new Vector2(n * GameCell, 378), 6, chalk); Line(GameAt + new Vector2(6, n * GameCell), GameAt + new Vector2(378, n * GameCell), 6, chalk); }
        for (int n = 0; n < 9; n++)
        {
            float t = Turned($"cell{n}", $"{board[n]}", board[n] == 'O' ? 0.9f : 0.35f).Done;
            var c = GameAt + new Vector2(n % 3 + 0.5f, n / 3 + 0.5f) * GameCell;
            if (board[n] == 'X')
                foreach (var (from, a, b) in new[] { (0f, new Vector2(-36, -36), new Vector2(36, 36)), (0.5f, new Vector2(36, -36), new Vector2(-36, 36)) })
                { if (Math.Clamp((t - from) * 2, 0, 1) is > 0 and var u) Line(c + a, c + a + (b - a) * u, 11, C(0xFF9A76)); }
            else if (board[n] == 'O' && t > 0.45f) Shape(Arc(c.X, c.Y, 40, 0, MathF.Max(0.02f, (t - 0.45f) / 0.55f)), C(0x8FD3FF), 11);
        }
        float struck = Turned("won", $"{won}", 1.4f).Done;
        if (line is [var first, _, var last] && struck > 0.6f)
        {
            Vector2 a = GameAt + new Vector2(first % 3 + 0.5f, first / 3 + 0.5f) * GameCell, b = GameAt + new Vector2(last % 3 + 0.5f, last / 3 + 0.5f) * GameCell, along = Vector2.Normalize(b - a) * 52;
            Line(a - along, a - along + (b - a + along * 2) * ((struck - 0.6f) / 0.4f), 9, C(0xFFD257));
        }
        Say(won == 'X' ? "You won. Again?" : won == 'O' ? "I won. Again?" : full ? "A draw. Again?" : board.All(c => c == '.') ? "You begin" : "Your turn", 32, 28, 458, 384, chalk, 600, Align.Center);
    }

    // ---------- sound ----------

    void VolumeKnob(Item i)
    {
        var (level, muted) = Sound ?? (0, true);
        level = Glide("level", level, 0.004f, quick: 14);
        Disc(256, 256, 252, C(0x1D2128));
        const int marks = 31;
        for (int n = 0; n < marks; n++)
        {
            float at = n / (marks - 1f);
            Line(Turn(256, 256, 212, -0.375f + at * 0.75f), Turn(256, 256, 236, -0.375f + at * 0.75f), 9, !muted && level > 0 && at <= level + 0.001f ? C(0x5BE38B) : C(0x454E5B));
        }
        Disc(256, 256, 186, C(0x8E98A5));
        Plate(80, 80, 352, 352, 176, C(0xE3E8EE), C(0xA7B0BC));
        Line(Turn(256, 256, 128, -0.375f + level * 0.75f), Turn(256, 256, 162, -0.375f + level * 0.75f), 15, muted ? C(0x6B7583) : C(0x1D2128));
        Say(Sound is null ? "–" : $"{level * 100:0}", 88, 136, 244, 240, C(0x23272E), 700, Align.Center, Display);
        Say(muted ? "\uE74F" : "\uE767", 38, 206, 322, 100, muted ? C(0xB3251F) : C(0x4B535E), 400, Align.Center, RoomWindow.IconFont);
    }

    /// <summary>The player's buttons: back, play or pause, on.</summary>
    public static readonly Vector2[] PlayerButtons = [new(PlayerWide - 160, 372), new(PlayerWide - 100, 372), new(PlayerWide - 40, 372)];
    /// <summary>A cover is as wide as its picture asks for, a video's nearly twice a record's; between two covers the last one's width stays.</summary>
    float CoverWide => _wide = Player.Cover is { } c ? 330f * c.Width / c.Height : _wide;
    float _wide = 330;
    /// <summary>Always the same: a video's picture fits, and beside a narrower one the record comes further out.</summary>
    public const float PlayerWide = 768, PlayerHigh = 440;

    /// <summary>The cover on the graphics card, for as long as it plays.</summary>
    ID2D1Bitmap1? _cover;
    Pixels? _coverOf;

    void NowPlaying(Item i)
    {
        var now = Player.Now;
        if (_coverOf != Player.Cover)
        {
            _cover?.Dispose();
            (_coverOf, _cover) = (Player.Cover, Player.Cover is { } other ? _gpu.Sheet(other) : null);
        }
        // the record, half out of its sleeve while it plays; it comes up to 33 turns a minute, and runs down
        bool playing = now?.Playing == true;
        float x = Glide("out", playing ? MathF.Min(CoverWide + 158, PlayerWide - 160) : CoverWide - 34, 0.2f, quick: 4);
        float turn = Spin("record", Glide("speed", playing ? 100 / 3f / 60 : 0, 0.004f, quick: 2.5f));
        Disc(x, 162, 158, C(0x15161A));
        for (int r = 82; r < 152; r += 10) Ring(x, 162, r, 1.5f, C(0x34363D));
        // the light lies still on it, the scratches and the label go round
        foreach (float at in new[] { 0.14f, 0.36f, 0.64f, 0.86f }) for (int n = -3; n <= 3; n++) Shape([Turn(x, 162, 60, at + n * 0.008f), Turn(x, 162, 155, at + n * 0.008f - 0.006f), Turn(x, 162, 155, at + n * 0.008f + 0.006f)], C(0xFFFFFF, 0.05f));
        With(Matrix3x2.CreateRotation(turn * MathF.Tau, new(x, 162)), () =>
        {
            foreach (var (r, from, wide) in new[] { (92f, 0.05f, 0.16f), (112f, 0.55f, 0.2f), (132f, 0.3f, 0.12f), (147f, 0.8f, 0.14f) }) Shape(Arc(x, 162, r, from, from + wide), C(0x7C808B), 2.5f);
            Disc(x, 162, 62, C(0xE4572E));
            if (_cover is not null)
            {
                using var label = _pen.CreateBitmapBrush(_cover, new BitmapBrushProperties1(ExtendMode.Clamp, ExtendMode.Clamp, InterpolationMode.HighQualityCubic), new BrushProperties(1, Matrix3x2.CreateTranslation(_cover.Size.Width / -2, _cover.Size.Height / -2) * Matrix3x2.CreateScale(118 / MathF.Min(_cover.Size.Width, _cover.Size.Height)) * Matrix3x2.CreateTranslation(x, 162)));
                _pen.FillEllipse(new Ellipse(new(x, 162), 58, 58), label);
            }
            else Box(x + 20, 156, 32, 12, 3, C(0xFFFFFF, 0.8f));
        });
        Disc(x, 162, 9, C(0x15161A));
        Box(0, 0, CoverWide, 330, 6, C(0x3B4350));
        if (_cover is not null) _pen.DrawBitmap(_cover, new Vortice.RawRectF(0, 0, CoverWide, 330), 1, InterpolationMode.HighQualityCubic, null, null);
        else Say("\uE8D6", 130, CoverWide / 2 - 100, 165, 200, C(0x7C8796), 400, Align.Center, RoomWindow.IconFont);
        Box(0, 318, PlayerWide, 122, 18, C(0x20242B));
        Say(now is null ? "Nothing playing" : now.Title.Length > 0 ? now.Title : "Untitled", 29, 22, 352, PlayerWide - 216, C(0xFFFFFF), 600);
        Say(now?.Artist ?? "", 23, 22, 388, PlayerWide - 216, C(0xB6C0CE));
        foreach (var (at, glyph) in PlayerButtons.Zip(["\uE892", now?.Playing == true ? "\uE769" : "\uE768", "\uE893"])) Say(glyph, 30, at.X - 30, at.Y, 60, C(0xFFFFFF, now is null ? 0.35f : 1), 400, Align.Center, RoomWindow.IconFont);
        if (now is null || now.Long <= TimeSpan.Zero) return;
        float line = PlayerWide - 44;
        Box(22, 416, line, 6, 3, C(0x454E5B));
        Box(22, 416, MathF.Max(6, line * Glide("at", (float)(now.At / now.Long), 0.0005f)), 6, 3, C(0xE4572E));
    }

    // ---------- the computer ----------

    static readonly Color4 High = C(0xFF5D5D);

    void Dials(Item i)
    {
        Box(0, 0, 512, 204, 102, C(0x1B1F26));
        foreach (var (n, name, value, colour) in new[] { (0, "CPU", Pc.Cpu, C(0x54B8FF)), (1, "GPU", Pc.Gpu, C(0x9BDB6B)), (2, "Memory", Pc.Memory, C(0xFFB84D)) })
        {
            float x = 102 + n * 154, v = Glide(name, (value ?? 0) / 100, 0.003f, 0, 6);
            Disc(x, 102, 88, C(0x2A3039));
            Shape(Arc(x, 102, 70, -0.36f, 0.36f), C(0x454E5B), 13);
            if (v > 0.01f) Shape(Arc(x, 102, 70, -0.36f, -0.36f + 0.72f * v), v > 0.9f ? High : colour, 13);
            Say(value is { } p ? $"{p:0}" : "–", 50, x - 60, 96, 120, C(0xFFFFFF), 600, Align.Center, Display);
            Say(name, 23, x - 60, 156, 120, C(0xB6C0CE), 500, Align.Center);
        }
    }

    /// <summary>An old screen on its foot.</summary>
    void Programs(Item i)
    {
        Shape([new(196, 360), new(316, 360), new(336, 440), new(176, 440)], C(0xB4AB94));
        Box(126, 428, 260, 34, 12, C(0xCFC6AF));
        Plate(0, 0, 512, 384, 40, C(0xE6DECB), C(0xC9C0A9));
        Box(28, 26, 456, 326, 40, C(0x6E675A));
        Plate(38, 36, 436, 306, 34, C(0x0D2417), C(0x07130C));
        var (bright, dim) = (C(0x6CF59A), C(0x3C9A60));
        Say("PROGRAM", 20, 62, 66, 200, dim, 600, Align.Leading, "Consolas");
        Say("CPU", 20, 258, 66, 72, dim, 600, Align.Trailing, "Consolas");
        Say("MEMORY", 20, 336, 66, 112, dim, 600, Align.Trailing, "Consolas");
        if (Pc.Programs.Count == 0) { Say("reading…", 25, 62, 108, 300, bright, 400, Align.Leading, "Consolas"); return; }
        for (int n = 0; n < Pc.Programs.Count; n++)
        {
            var p = Pc.Programs[n];
            float y = 104 + n * 40;
            Box(54, y - 17, 404 * Glide($"row{n}", p.Cpu / 100, 0.002f, 0, 5), 34, 5, C(0x6CF59A, 0.22f));
            Say(p.Name, 24, 62, y, 200, bright, 400, Align.Leading, "Consolas");
            Say(p.Cpu < 9.95f ? $"{p.Cpu:0.0}%" : $"{p.Cpu:0}%", 24, 246, y, 84, bright, 400, Align.Trailing, "Consolas");
            Say(Bytes(p.Memory), 24, 336, y, 112, bright, 400, Align.Trailing, "Consolas");
        }
    }

    public const int MostDrives = 8;

    void Disks(Item i)
    {
        int n = Math.Clamp(Pc.Drives.Count, 1, MostDrives);
        float high = 62 + 74 * n;
        Plate(0, 0, 512, high, 22, C(0xDDE2E8), C(0xB9C1CB));
        foreach (var (x, y) in new[] { (20f, 20f), (492f, 20f), (20f, high - 20), (492f, high - 20) }) { Disc(x, y, 8, C(0x7F8995)); Line(new(x - 5, y - 3), new(x + 5, y + 3), 2.5f, C(0x4B535E)); }
        if (Pc.Drives.Count == 0) { Say("Reading the disks…", 28, 40, high / 2, 432, C(0x23272E)); return; }
        for (int k = 0; k < n; k++)
        {
            var d = Pc.Drives[k];
            float y = 34 + k * 74, used = 1 - (float)((double)d.Free / d.Size);
            Say($"{d.Root.TrimEnd('\\')}  {d.Name}", 28, 42, y + 20, 262, C(0x1E232A), 600);
            Say($"{Bytes(d.Free)} free", 26, 300, y + 20, 170, C(0x3D4652), 400, Align.Trailing);
            Box(42, y + 42, 428, 17, 8, C(0x8D97A4));
            float filled = Glide(d.Root, used, 0.002f, 0, 4);
            if (filled > 0.02f) Box(42, y + 42, 428 * filled, 17, 8, used > 0.9f ? C(0xD23B3B) : C(0x2468C8));
        }
    }

    void Network(Item i)
    {
        Box(0, 0, 512, 290, 30, C(0x2C333D));
        Box(18, 18, 476, 176, 14, C(0x0E1A20));
        for (int x = 1; x < 8; x++) Line(new(18 + x * 59.5f, 18), new(18 + x * 59.5f, 194), 1.5f, C(0x21353D));
        for (int y = 1; y < 4; y++) Line(new(18, 18 + y * 44), new(494, 18 + y * 44), 1.5f, C(0x21353D));
        var net = Pc.Net;
        double most = net.Count == 0 ? 1 : Math.Max(100_000, net.Max(s => Math.Max(s.Down, s.Up)));     // so that a quiet line lies low
        most = Math.Exp(Glide("most", (float)Math.Log(most), 0.01f, quick: 5));
        float ahead = (1 - Turned("taken", $"{Pc.Taken}", 1).Done) * 476 / 59f;          // the paper runs, it doesn't jump
        List<Vector2> Curve(Func<(double Down, double Up), double> of) => [.. net.Select((s, n) => new Vector2(494 + ahead - (net.Count - 1 - n) * 476 / 59f, 190 - (float)(of(s) / most) * 158))];
        if (net.Count > 1)
        {
            _pen.PushAxisAlignedClip(new Vortice.RawRectF(18, 18, 494, 194), AntialiasMode.PerPrimitive);
            var down = Curve(s => s.Down);
            Shape([new(down[0].X, 194), .. down, new(494 + ahead, 194)], C(0x2FA8D8, 0.35f));
            Shape(down, C(0x4CC9F5), 4);
            Shape(Curve(s => s.Up), C(0xFFB84D), 4);
            _pen.PopAxisAlignedClip();
        }
        var (d, u) = net.Count > 0 ? net[^1] : (0, 0);
        Say("\uE74B", 24, 24, 242, 34, C(0x4CC9F5), 400, Align.Center, RoomWindow.IconFont);
        Say($"{Bytes(d)}/s", 32, 62, 240, 190, C(0xFFFFFF), 600);
        Say("\uE74A", 24, 262, 242, 34, C(0xFFB84D), 400, Align.Center, RoomWindow.IconFont);
        Say($"{Bytes(u)}/s", 32, 300, 240, 190, C(0xFFFFFF), 600);
    }

    /// <summary>As Explorer counts: 1024 to the next.</summary>
    static string Bytes(double n)
    {
        int unit = 0;
        while (n >= 999.5 && unit < 4) { n /= 1024; unit++; }
        return (unit > 0 && n < 9.95 ? n.ToString("0.0", CultureInfo.CurrentCulture) : $"{n:0}") + " " + new[] { "B", "KB", "MB", "GB", "TB" }[unit];
    }
}
