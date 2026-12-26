using System.Globalization;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Align = Vortice.DirectWrite.TextAlignment;
using RectF = System.Drawing.RectangleF;

namespace DeskLabs;

/// <summary>A kind of widget: what it is called, its size beside an icon's, its sheet of paper, and what drawing it shows.</summary>
/// <param name="Size">Its longer side, an icon's being 1.</param>
/// <param name="Sheet">The drawing's own measures, the longer side 512.</param>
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

    public static readonly (string Name, string Glyph)[] Groups = [("Time", "\uE823"), ("This PC", "\uE977"), ("Online", "\uE774"), ("Desk", "\uE70F")];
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
            new("This PC", "PC", "\uE950", "Tasks", 2.9f, Of(512, 204), _ => $"{Pc.Taken}", Dials),
            new("This PC", "Disks", "\uEDA2", "Open", 2.8f, _ => new(512, 62 + 74 * Math.Clamp(Pc.Drives.Count, 1, MostDrives)), _ => $"{Pc.DrivesRead}", Disks),
            new("This PC", "Network", "\uE839", "Settings", 2.8f, Of(512, 290), _ => $"{Pc.Taken}", Network),
            new("This PC", "Programs", "\uE9F5", "Tasks", 2.7f, Of(512, 462), _ => $"{Pc.ProgramsRead}", Programs),
            new("This PC", "Volume", "\uE767", "Settings", 1.8f, Of(512, 512), _ => $"{Sound}", VolumeKnob),
            new("This PC", "Now playing", "\uE8D6", "Play or pause", 2.9f, Of(512, PlayerHigh), _ => $"{Player.Now}{Player.Covers}", NowPlaying),
            new("Online", "Weather", "\uE753", "Place", 2.9f, Of(512, 430), Asked, Weathers),
            new("Online", "Umbrella", "\uEB42", "Place", 2.4f, Of(512, 512), i => $"{Asked(i)}{DateTime.Now:HH}", Umbrella),
            new("Online", "Air", "\uE8BE", "Place", 2.2f, Of(512, 512), Asked, Leaf),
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
            new("Desk", "Eight ball", "\uE9CE", "Ask", 1.5f, Of(512, 512), i => $"{i.Page}", EightBall),
            new("Desk", "Dice", "\uF158", "Throw", 1.2f, Of(512, 512), i => $"{i.Page}", Dice),
        ];
    }

    public Widget? Of(string name) => All.FirstOrDefault(w => w.Name == name);

    /// <summary>The item's drawing as it should look now.</summary>
    /// <param name="sharp">Pixels for each unit of the drawing.</param>
    public Tex Paint(Item i, Widget w, float sharp)
    {
        var sheet = w.Sheet(i);
        return _gpu.Paint((int)(sheet.X * sharp), (int)(sheet.Y * sharp), pen =>
        {
            _pen = pen;
            pen.Transform = Matrix3x2.CreateScale(sharp);
            w.Draw(i);
            pen.Transform = Matrix3x2.Identity;
        });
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
        float second = now.Second / 60f, minute = (now.Minute + second) / 60, hour = (now.Hour % 12 + minute) / 12;
        Line(Turn(256, 256, -28, hour), Turn(256, 256, 118, hour), 17, C(0x23272E));
        Line(Turn(256, 256, -34, minute), Turn(256, 256, 186, minute), 11, C(0x23272E));
        Line(Turn(256, 256, -48, second), Turn(256, 256, 196, second), 4, C(0xE4572E));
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
        float X(int column) => 16 + column * 59.5f;
        for (int n = 0; n < 7; n++) Say(((DayOfWeek)((first + n) % 7)).ToString()[..2], 21, X(n), 126, 59.5f, C(0x7A828E), 600, Align.Center);
        for (int day = 1; day <= DateTime.DaysInMonth(month.Year, month.Month); day++)
        {
            int at = before + day - 1;
            float y = 176 + at / 7 * 60;
            bool now = month.AddDays(day - 1) == today, weekend = month.AddDays(day - 1).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            if (now) Disc(X(at % 7) + 29.75f, y, 27, C(0xC6372F));
            Say($"{day}", 28, X(at % 7), y - 1, 59.5f, now ? C(0xFFFFFF) : weekend ? C(0xB23A33) : C(0x23272E), now ? 700 : 500, Align.Center);
        }
    }

    /// <summary>The button in the middle of the timer, as a share of its width.</summary>
    public const float TimerButton = 0.2f;

    void Timer(Item i)
    {
        float minutes = i.Minutes, whole = MathF.Max(60, minutes), left = (float)i.Left.TotalMinutes / whole;
        Box(204, 0, 56, 60, 12, C(0x9AA3AF));
        Disc(232, 280, 230, C(0x3B4350));
        Disc(232, 280, 206, C(0xFFFFFF));
        // the hour is laid out once round, as on a kitchen timer: what is left is the red part
        if (left > 0.999f) Disc(232, 280, 160, C(0xE23D3D));
        else if (left > 0.0005f) Shape([new(232, 280), .. Arc(232, 280, 160, 0, left)], C(0xE23D3D));
        for (int n = 0; n < 60; n++) Line(Turn(232, 280, 174, n / 60f), Turn(232, 280, n % 5 == 0 ? 196 : 184, n / 60f), n % 5 == 0 ? 6 : 2.5f, C(0x3B4350));
        Disc(232, 280, 92, C(0x3B4350));
        bool done = i.Left <= TimeSpan.Zero;
        var shown = TimeSpan.FromSeconds(Math.Ceiling(i.Left.TotalSeconds));
        Say(done ? "Done" : $"{(int)shown.TotalMinutes}:{shown.Seconds:00}", shown.TotalMinutes >= 100 ? 40 : 50, 140, 262, 184, C(0xFFFFFF), 600, Align.Center, Display);
        Say(done ? "\uE72C" : i.Until is null ? "\uE768" : "\uE769", 28, 182, 317, 100, C(0xFFFFFF, 0.85f), 400, Align.Center, RoomWindow.IconFont);
    }

    void Countdown(Item i)
    {
        var (day, name) = Almanac.Date(i.Text) ?? (DateTime.Today, "");
        int days = (day - DateTime.Today).Days;
        Plate(0, 0, 512, 230, 18, C(0x1F7A6D), C(0x17665B));
        Say($"{Math.Abs(days)}", Math.Abs(days) > 999 ? 74 : 104, 6, 94, 206, C(0xFFFFFF), 700, Align.Center, Display);
        Say(days == 0 ? "today" : (Math.Abs(days) == 1 ? "day" : "days") + (days < 0 ? " ago" : ""), 28, 6, 180, 206, C(0xBFE8DF), 500, Align.Center);
        for (int y = 32; y < 210; y += 19) Line(new(220, y), new(220, y + 9), 4, C(0xBFE8DF, 0.7f));
        Say(days < 0 ? "SINCE" : "UNTIL", 20, 246, 50, 240, C(0xBFE8DF), 600);
        Say(name.Length > 0 ? name : "the day", 40, 246, 101, 250, C(0xFFFFFF), 600, Align.Leading, Display);
        Say(day.ToString("d MMM yyyy", English), 28, 246, 166, 250, C(0xBFE8DF));
        // a ticket: bites out of both edges where the stub tears off
        _pen.PrimitiveBlend = PrimitiveBlend.Copy;
        Disc(220, 0, 20, new(0, 0, 0, 0));
        Disc(220, 230, 20, new(0, 0, 0, 0));
        _pen.PrimitiveBlend = PrimitiveBlend.SourceOver;
    }

    void Moon(Item i)
    {
        const float r = 252;
        double phase = Almanac.Moon(DateTime.UtcNow);
        Disc(256, 256, r, C(0xDCDDDA));
        // the seas, about where they are, and a few of the bright craters
        foreach (var (x, y, wide) in new[] { (170f, 150f, 62f), (150f, 215f, 74f), (128f, 282f, 58f), (262f, 158f, 50f), (318f, 190f, 54f), (372f, 236f, 48f), (352f, 288f, 36f), (424f, 176f, 30f), (196f, 336f, 40f), (214f, 262f, 30f) })
            Disc(x, y, wide, C(0xA9ABAE));
        foreach (var (x, y, wide) in new[] { (240f, 432f, 20f), (196f, 232f, 12f), (120f, 196f, 9f), (300f, 392f, 14f), (330f, 440f, 10f), (270f, 340f, 11f) }) { Disc(x, y, wide, C(0xF2F2EF)); Ring(x, y, wide, 2.5f, C(0xB9BABA)); }
        // the night covers the rest: from the limb to the line where the sun sets, an ellipse seen edge on
        float k = MathF.Cos((float)phase * MathF.Tau), side = phase < 0.5 ? -1 : 1;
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
            Plate(x, 22, 104, 160, 12, C(0x3A414C), C(0x272C34));
            Say(time[n..(n + 1)], 132, x - 20, 98, 144, C(0xF6F3EA), 600, Align.Center, "Bahnschrift");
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
        // the tenths are read when it stands: it is drawn once a second
        Say(on ? "running" : ran > TimeSpan.Zero ? $".{ran.Milliseconds / 100} s" : "ready", 30, 56, 274, 328, lcd, 500, Align.Center, "Bahnschrift");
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
        if (!up && !low) foreach (var (x, y, r) in new[] { (150f, 90f, 3f), (210f, 50f, 2f), (300f, 70f, 3f), (360f, 110f, 2f), (120f, 160f, 2f), (256f, 110f, 2f), (400f, 170f, 3f) }) Disc(x, y, r, C(0xFFFFFF, 0.8f));
        for (int n = 1; n < 24; n++) Disc(Turn(256, 262, 196, n / 48f - 0.25f).X, Turn(256, 262, 196, n / 48f - 0.25f).Y, 3, C(0xFFFFFF, 0.55f));
        if (up && day is { } s)
        {
            float at = always ? 0.5f : (float)((now - s.Rise) / (s.Set - s.Rise));
            var sun = Turn(256, 262, 196, at / 2 - 0.25f);
            Disc(sun.X, sun.Y, 46, C(0xFFD84D, 0.35f)); Disc(sun.X, sun.Y, 31, C(0xFFD43B));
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
        for (int m = 0; m < 12; m++)
        {
            float y = 79 + m * 20;
            Say(English.DateTimeFormat.AbbreviatedMonthNames[m], 16, 26, y, 40, C(0x7A6A50), 600);
            for (int n = 0; n < DateTime.DaysInMonth(today.Year, m + 1); n++)
            {
                var day = new DateTime(today.Year, m + 1, n + 1);
                float x = 74 + n * 13.6f;
                if (day == today) Disc(x, y, 8.5f, C(0xD8372F)); else if (day < today) Disc(x, y, 5.2f, C(0x2A7F9E)); else Disc(x, y, 4.2f, C(0xD6C8AC));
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
        var ink = take || rain is null ? C(0xFFFFFF) : C(0x4A3005);
        var place = Weather.Place(i.Text);
        Say(rain is null ? "Umbrella" : take ? "Take it" : "Leave it", 58, 76, 126, 360, ink, 700, Align.Center, Display);
        Say(rain is null ? place is null ? "Double-click for a place" : i.Trouble ?? "Asking…" : take ? wet.Hour <= rain.Hours[0].Hour || wet == hours[0] ? "wet now" : $"wet from {wet.Hour:t}" : "dry for 12 hours", 28, 56, 182, 400, ink, 500, Align.Center);
        Box(30, 330, 452, 182, 22, C(0x2B3240));
        Say(place?.Name ?? "", 25, 52, 358, 408, C(0xFFFFFF), 600, Align.Center);
        for (int n = 0; n < hours.Length; n++)
        {
            float x = 54 + n * 34, high = MathF.Max(3, hours[n].Chance * 0.86f);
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
        Line(new(20, 492), Vector2.Lerp(foot, tip, 0.1f), 20, C(0x6B4F2C));
        Shape([.. steps.Select(t => Edge(t, 1)), .. steps.Reverse().Select(t => Edge(t, -1))], C(colour));
        Line(foot, Vector2.Lerp(foot, tip, 0.93f), 5, C(0xFFFFFF, 0.28f));
        foreach (float t in new[] { 0.2f, 0.36f, 0.52f, 0.68f }) foreach (int side in new[] { 1, -1 }) Line(Vector2.Lerp(foot, tip, t), Vector2.Lerp(Vector2.Lerp(foot, tip, t + 0.12f), Edge(t + 0.12f, side), 0.8f), 3.5f, C(0xFFFFFF, 0.22f));
        var ink = air is { Index: >= 20 and < 60 } ? C(0x2C2A12) : C(0xFFFFFF);
        var place = Weather.Place(i.Text);
        if (air is null) { Say(place?.Name ?? "Air", 46, 116, 208, 330, ink, 700, Align.Center, Display); Para(place is null ? "Double-click for a place" : i.Trouble ?? "Asking…", 27, 146, 244, 260, 80, ink, Text, 500, Align.Center); return; }
        Say($"{air.Index}", 118, 126, 182, 310, ink, 700, Align.Center, Display);
        Say(air.Words, 38, 106, 262, 330, ink, 600, Align.Center);
        Say(place?.Name ?? "", 26, 116, 306, 270, ink, 500, Align.Center);
        Say($"PM2.5  {air.Fine:0}   PM10  {air.Coarse:0}", 20, 116, 338, 236, ink, 400, Align.Center);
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
        var (year, text, _) = past.Events[at];
        Say(year < 0 ? $"{-year} BC" : $"{year}", year < 0 ? 56 : 72, 16, 142, 230, C(0x7A2E2A), 700, Align.Center, "Georgia");
        int ago = DateTime.Today.Year - year;
        Say(ago == 1 ? "a year ago" : $"{ago} years ago", 23, 30, 206, 200, ink, 400, Align.Center, "Georgia");
        Say("Wikipedia", 18, 30, 300, 200, soft, 400, Align.Center, "Georgia");
        Para(text, text.Length > 150 ? 19 : 22, 282, 26, 202, 256, ink, "Georgia");
        Say($"{at + 1} / {past.Events.Length}", 17, 282, 306, 120, soft, 400, Align.Leading, "Georgia");
        Say("\uE76C", 24, 440, 304, 44, C(0x7A2E2A), 400, Align.Center, RoomWindow.IconFont);
    }

    void Lamp(Item i)
    {
        Plate(0, 0, 512, 190, 30, C(0x343B47), C(0x20252D));
        var v = i.Answer as Visit;
        var glow = v is null ? C(0x6B7583) : v.Status is 0 or >= 500 ? C(0xFF4B3E) : v.Status >= 400 ? C(0xFFB52E) : C(0x46E07E);
        Disc(98, 95, 72, C(0x14171C));
        if (v is not null) Disc(98, 95, 66, new(glow.R, glow.G, glow.B, 0.3f));
        Disc(98, 95, 50, glow);
        Disc(82, 76, 13, C(0xFFFFFF, 0.55f));
        string site = Uri.TryCreate(i.Text, UriKind.Absolute, out var u) ? u.Host.StartsWith("www.") ? u.Host[4..] : u.Host : "Website";
        Say(site, site.Length > 24 ? 20 : site.Length > 16 ? 27 : 34, 194, 56, 300, C(0xFFFFFF), 600);
        Say(v is null ? i.Text.Length == 0 ? "Double-click to choose" : "Asking…" : v.Status == 0 ? "No answer" : v.Status >= 400 ? $"Answers with error {v.Status}" : $"Up, {v.Milliseconds} ms", 28, 194, 101, 300, v is null ? C(0xB6C0CE) : glow, 600);
        if (v is not null) Say($"asked at {v.At:t}", 22, 194, 141, 300, C(0x9AA5B4));
    }

    /// <summary>The last answer is from too long ago to be shown as now's.</summary>
    static bool Old(Item i) => (i.Answer switch { Forecast f => f.At, Rain r => r.At, Air a => a.At, _ => DateTime.Now }) < DateTime.Now.AddHours(-2);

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
        for (int n = 0; n < Math.Min(paper.News.Length, NewsLines); n++)
        {
            float y = NewsFirst + n * NewsStep;
            if (n > 0) Line(new(20, y), new(372, y), 1, C(0xB5AF9F));
            Para(paper.News[n].Title, 21, 22, y + 6, 348, NewsStep - 8, ink, "Georgia", n == 0 ? 700 : 400);
        }
    }
    public const float NewsFirst = 100, NewsStep = 66;
    public const int NewsLines = 6;

    void Currency(Item i)
    {
        var dark = C(0x6E4A0C);
        Disc(256, 256, 252, C(0xC58A1C));
        for (int n = 0; n < 90; n++) Line(Turn(256, 256, 240, n / 90f), Turn(256, 256, 252, n / 90f), 4, C(0x9A6710));
        Disc(256, 256, 232, C(0xF2C14E));
        Ring(256, 256, 214, 5, C(0xC58A1C));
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
        Say(p.Downloads.ToString("N0", CultureInfo.CurrentCulture), 84, 56, 272, 400, ink, 700, Align.Leading, Display);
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
        Say(Money(today.Amount, s.Currency), 62, 20, 138, 344, ink, 700, Align.Leading, Display);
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
            float x = 22 + n * 24.4f, high = most <= 0 ? 0 : (float)(Math.Max(0, days[n]) / most) * 132;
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
        Symbol(sky?.Code ?? 1, day, 382, 108, 1);           // it stands out over the plate's edge
        var soft = C(0xFFFFFF, 0.8f);
        if (place is null || sky is null)
        {
            Say(place is null ? "Weather" : place.Value.Name, 44, 30, 218, 452, C(0xFFFFFF), 600, Align.Leading, Display);
            Say(place is null ? "Double-click to choose a place" : i.Trouble ?? "Asking Open-Meteo…", 28, 30, 276, 452, soft);
            return;
        }
        Say($"{sky.Degrees}°", 112, 28, 134, 260, C(0xFFFFFF), 600, Align.Leading, Display);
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
    void Symbol(int code, bool day, float x, float y, float s)
    {
        var (sun, moon) = (C(0xFFC629), C(0xE9EDF6));
        void Light(float cx, float cy, float r)
        {
            if (!day) { Disc(cx, cy, r, moon); Disc(cx - r * 0.3f, cy - r * 0.2f, r * 0.2f, C(0xC3CADB)); Disc(cx + r * 0.3f, cy + r * 0.3f, r * 0.27f, C(0xC3CADB)); return; }
            for (int n = 0; n < 10; n++) Line(Turn(cx, cy, r * 1.2f, n / 10f), Turn(cx, cy, r * 1.5f, n / 10f), r * 0.2f, sun);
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
            for (int n = 0; n < 4; n++) Box(x + (n % 2 == 0 ? -96 : -66) * s, y + (n * 34 - 58) * s, 164 * s, 17 * s, 8 * s, C(0xE4EAF0));
            return;
        }
        float up = wet ? 24 * s : 0;
        Cloud(x, y - up, code >= 95 ? C(0xAAB6C4) : code <= 2 ? C(0xFFFFFF) : C(0xE6ECF2));
        if (!wet) return;
        float under = y + 38 * s;
        if (code >= 95) Shape([new(x + 8 * s, under - 14 * s), new(x - 34 * s, under + 34 * s), new(x - 4 * s, under + 34 * s), new(x - 18 * s, under + 76 * s), new(x + 34 * s, under + 18 * s), new(x + 4 * s, under + 18 * s), new(x + 28 * s, under - 14 * s)], sun);
        else if (code is >= 71 and <= 77 or 85 or 86) for (int n = 0; n < 5; n++) Disc(x + (n * 38 - 76) * s, under + (n % 2 * 26 + 8) * s, 11 * s, C(0xFFFFFF));
        else for (int n = 0; n < 4; n++) Line(new(x + (n * 44 - 56) * s, under), new(x + (n * 44 - 72) * s, under + (code < 60 ? 22 : 44) * s), 12 * s, C(0x9ED4FF));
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
            if (done) { Box(44, y - 15, 30, 30, 7, C(0x2F8F5B)); Shape([new(51, y), new(57, y + 7), new(68, y - 7)], C(0xFFFFFF), 4.5f); }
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
        string digits = $"{number:00000}";
        for (int n = 0; n < 5; n++)
        {
            Plate(72 + n * 52, 126, 48, 76, 6, C(0xFFFFFF), C(0xD5DAE1));
            Say(digits[n..(n + 1)], 58, 62 + n * 52, 163, 68, C(0x23272E), 600, Align.Center, "Bahnschrift");
        }
        Say(name, 24, 60, 233, 280, C(0x3B4350), 600, Align.Center);
        Disc(CountButton.X, CountButton.Y + 5, 68, C(0x7A1F18));
        Disc(CountButton.X, CountButton.Y, 66, C(0xD8372F));
        Say("+1", 46, 140, CountButton.Y - 2, 120, C(0xFFFFFF), 700, Align.Center, Display);
        Disc(CountReset.X, CountReset.Y, 26, C(0x4B535E));
        Say("\uE72C", 22, CountReset.X - 26, CountReset.Y, 52, C(0xFFFFFF), 400, Align.Center, RoomWindow.IconFont);
    }

    /// <summary>It grows a little with every day it is watered, and hangs its leaves when it is forgotten. It doesn't die.</summary>
    void Plant(Item i)
    {
        var (grown, dry) = Almanac.Plant(i.Text, DateTime.Today);
        float thirst = Math.Clamp((dry - 1) / 5f, 0, 1), high = 70 + Math.Min(grown, 20) * 11;
        static Color4 Mix(uint a, uint b, float t) { var (x, y) = (C(a), C(b)); return new(x.R + (y.R - x.R) * t, x.G + (y.G - x.G) * t, x.B + (y.B - x.B) * t, 1); }
        var (green, stalk) = (Mix(0x3FA34D, 0xA98F4A, thirst), Mix(0x2E7D3A, 0x8A7440, thirst));
        // the stem leans over with thirst
        Vector2 Stem(float t) => new(200 + MathF.Sin(t * 3) * 10 + t * t * thirst * 84, 360 - t * high * (1 - 0.3f * thirst * t));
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
        Shape([Turn(256, 270, 164, 0.5f), Turn(256, 270, 164, 0.5f + 1 / 3f), Turn(256, 270, 164, 0.5f - 1 / 3f)], C(0x2446B8));
        string answer = Answers[(i.Page - 1) % Answers.Length];
        if (answer.Length > 11) Para(answer, 30, 176, 192, 160, 130, C(0xFFFFFF), Text, 600, Align.Center); else Say(answer, answer.Length > 6 ? 36 : 54, 146, 226, 220, C(0xFFFFFF), 700, Align.Center);
    }

    void Dice(Item i)
    {
        Plate(0, 0, 512, 512, 96, C(0xD8372F), C(0xB3251F));
        int n = Math.Clamp(i.Page, 1, 6);
        void Pip(int x, int y) => Disc(256 + x * 134, 256 + y * 134, 50, C(0xFFFFFF));
        if (n % 2 == 1) Pip(0, 0);
        if (n > 1) { Pip(-1, -1); Pip(1, 1); }
        if (n > 3) { Pip(1, -1); Pip(-1, 1); }
        if (n == 6) { Pip(-1, 0); Pip(1, 0); }
    }

    // ---------- sound ----------

    void VolumeKnob(Item i)
    {
        var (level, muted) = Sound ?? (0, true);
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
    public static readonly Vector2[] PlayerButtons = [new(352, 372), new(412, 372), new(472, 372)];
    public const float PlayerHigh = 440;

    void NowPlaying(Item i)
    {
        var now = Player.Now;
        // the record, half out of its sleeve
        Disc(338, 162, 158, C(0x15161A));
        for (int r = 78; r < 152; r += 12) Ring(338, 162, r, 1.5f, C(0x34363D));
        Disc(338, 162, 56, C(0xE4572E));
        Disc(338, 162, 9, C(0x15161A));
        Box(0, 0, 330, 330, 6, C(0x3B4350));
        if (Player.Cover is { } cover && _gpu.Sheet(cover) is { } sheet) using (sheet) _pen.DrawBitmap(sheet, new Vortice.RawRectF(0, 0, 330, 330), 1, InterpolationMode.HighQualityCubic, null, null);
        else Say("\uE8D6", 130, 65, 165, 200, C(0x7C8796), 400, Align.Center, RoomWindow.IconFont);
        Box(0, 318, 512, 122, 18, C(0x20242B));
        Say(now is null ? "Nothing playing" : now.Title.Length > 0 ? now.Title : "Untitled", 29, 22, 352, 296, C(0xFFFFFF), 600);
        Say(now?.Artist ?? "", 23, 22, 388, 296, C(0xB6C0CE));
        foreach (var (at, glyph) in PlayerButtons.Zip(["\uE892", now?.Playing == true ? "\uE769" : "\uE768", "\uE893"])) Say(glyph, 30, at.X - 30, at.Y, 60, C(0xFFFFFF, now is null ? 0.35f : 1), 400, Align.Center, RoomWindow.IconFont);
        if (now is null || now.Long <= TimeSpan.Zero) return;
        Box(22, 416, 468, 6, 3, C(0x454E5B));
        Box(22, 416, MathF.Max(6, 468 * (float)(now.At / now.Long)), 6, 3, C(0xE4572E));
    }

    // ---------- the computer ----------

    static readonly Color4 High = C(0xFF5D5D);

    void Dials(Item i)
    {
        Box(0, 0, 512, 204, 102, C(0x1B1F26));
        foreach (var (n, name, value, colour) in new[] { (0, "CPU", Pc.Cpu, C(0x54B8FF)), (1, "GPU", Pc.Gpu, C(0x9BDB6B)), (2, "Memory", Pc.Memory, C(0xFFB84D)) })
        {
            float x = 102 + n * 154, v = (value ?? 0) / 100;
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
            Box(54, y - 17, 404 * p.Cpu / 100, 34, 5, C(0x6CF59A, 0.22f));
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
            if (used > 0.02f) Box(42, y + 42, 428 * used, 17, 8, used > 0.9f ? C(0xD23B3B) : C(0x2468C8));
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
        List<Vector2> Curve(Func<(double Down, double Up), double> of) => [.. net.Select((s, n) => new Vector2(494 - (net.Count - 1 - n) * 476 / 59f, 190 - (float)(of(s) / most) * 158))];
        if (net.Count > 1)
        {
            _pen.PushAxisAlignedClip(new Vortice.RawRectF(18, 18, 494, 194), AntialiasMode.PerPrimitive);
            var down = Curve(s => s.Down);
            Shape([new(down[0].X, 194), .. down, new(494, 194)], C(0x2FA8D8, 0.35f));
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
