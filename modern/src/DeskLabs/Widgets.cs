using System.Numerics;

namespace DeskLabs;

/// <summary>The widgets in the room: put down from the menu, kept up to date while they are seen, and what a click on them does.</summary>
sealed partial class RoomWindow
{
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };

    bool _reading;
    string PaddleKey => Path.Combine(_data, "paddle.key");

    void WatchWidgets()
    {
        _desk.Widgets.HasKey = () => File.Exists(PaddleKey);
        _desk.Widgets.ToPointer = ToPointer;
        _tick.Tick += (_, _) =>
        {
            _tick.Interval = 1010 - DateTime.Now.Millisecond;       // right after the second turns, so a clock's hand doesn't skip
            Widgets();
        };
        _tick.Start();
    }

    /// <summary>Once a second. Nothing is read, asked or drawn while other windows cover the desktop; only the timers go on.</summary>
    async void Widgets()
    {
        var there = _desk.Items.Where(i => i.Kind == Kind.Widget).ToList();
        if (there.Count == 0) return;
        foreach (var i in there) if (i.Until is not null && i.Left <= TimeSpan.Zero) TimeIsUp(i);
        if (there.Any(i => i.Name == "Coffee")) Sitting();
        _seen = _script is not null || Visible && Shell.Seen(Handle, RectangleToScreen(ClientRectangle));
        if (!_seen) return;
        foreach (var i in there) if (Environment.TickCount64 >= i.AskNext) AskFor(i);
        if (there.Any(i => i.Name == "Ping")) Knock();
        if (!_reading)
        {
            _reading = true;
            var w = _desk.Widgets;
            if (there.Any(i => i.Name is "PC" or "Disks" or "Network" or "Lava lamp")) await w.Pc.Read();
            if (there.Any(i => i.Name == "Programs")) await w.Pc.ReadPrograms();
            if (there.Any(i => i.Name == "Volume")) w.Sound = await Task.Run(Volume.Read);
            if (there.Any(i => i.Name == "Sound meter")) w.Loud = await Task.Run(Volume.Meter);
            if (there.Any(i => i.Name == "Now playing")) await w.Player.Read();
            _reading = false;
        }
        if (IsDisposed) return;
        foreach (var i in there) if (!i.Leaving) Refresh(i);
    }

    /// <summary>Who hasn't touched the keyboard or the mouse for so long has had a break.</summary>
    static readonly TimeSpan Away = TimeSpan.FromMinutes(5);
    DateTime _lookedAt;

    void Sitting()
    {
        var now = DateTime.UtcNow;
        // the PC may have slept meanwhile
        bool away = Shell.Idle() >= Away || _lookedAt != default && now - _lookedAt >= Away;
        _desk.Widgets.Sat = away ? null : _desk.Widgets.Sat ?? now;
        _lookedAt = now;
    }

    long _knockNext;

    /// <summary>Every five seconds while it is seen: how long 1.1.1.1 takes to answer.</summary>
    async void Knock()
    {
        if (Environment.TickCount64 < _knockNext) return;
        _knockNext = Environment.TickCount64 + 5000;
        int took = -1;
        try
        {
            using var ping = new System.Net.NetworkInformation.Ping();
            if (await ping.SendPingAsync("1.1.1.1", 2000) is { Status: System.Net.NetworkInformation.IPStatus.Success } echo) took = (int)echo.RoundtripTime;
        }
        catch (System.Net.NetworkInformation.PingException) { }      // no network at all: no answer either
        var all = _desk.Widgets.Echoes;
        all.Add(took);
        if (all.Count > WidgetArt.MostEchoes) all.RemoveAt(0);
        _desk.Widgets.EchoesRead++;
    }

    bool _seen;
    double _movedAt;
    Point _pointer;

    /// <summary>What moves on the widgets, thirty times a second at most, and only what asked for it.</summary>
    void WidgetsMove()
    {
        double now = WidgetArt.Now;
        if (!_seen || now - _movedAt < 0.03) return;
        _movedAt = now;
        foreach (var i in _desk.Items)
        {
            if (i.Kind != Kind.Widget || i.Leaving) continue;
            if (i.Name == "Cat" && _pointer != Cursor.Position) i.NextAt = 0;
            if (i.Name == "Snow globe" && i.Held && _desk.Physics.Velocity(i).Length() > 9) (i.Since, i.NextAt) = (DateTime.UtcNow, 0);     // shaken by the hand
            if (i.NextAt <= now) Refresh(i);
        }
        _pointer = Cursor.Position;
    }

    /// <summary>From a widget to the pointer, in its own width.</summary>
    Vector2 ToPointer(Item i)
    {
        var (at, side) = (_desk.OnScreen(i.At), _desk.OnScreen(i.At + Vector3.Transform(new(_desk.Half(i, i.Size).X, 0, 0), i.Turn)));
        var p = PointToClient(Cursor.Position);
        return (new Vector2(p.X, p.Y) - at) / MathF.Max(1, Vector2.Distance(at, side) * 2);
    }

    /// <summary>For a test: what a server would have said.</summary>
    static object Told(Item i, string json)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        return i.Name switch { "Weather" => Weather.Read(i.Text, json), "Wind" => Weather.Blows(doc.RootElement), "Earthquakes" => Quakes.Read(doc.RootElement), "Holidays" => Holidays.Read(doc.RootElement), "Aurora" => Aurora.Read(doc.RootElement, DateTime.UtcNow), _ => throw new InvalidOperationException("no answers for " + i.Name) };
    }

    void Refresh(Item i)
    {
        if (!_desk.PaintWidget(i)) return;
        _touched.Add(i);
        if (i.Flying) Wake(); else Rouse();
    }

    /// <summary>Asks the internet for what a widget shows, if it shows such a thing and knows about what.</summary>
    async void AskFor(Item i)
    {
        string about = i.Text;
        var (ask, minutes) = i.Name switch
        {
            "Weather" when Weather.Place(about) is not null => ((Func<Task<object>>)(async () => await Weather.Ask(about)), 30),
            "News" when about.Length > 0 => (async () => await Paper.Ask(about), 30),
            "Currency" when Rate.Pair(about) is not null => (async () => await Rate.Ask(about), 180),
            "GitHub" when about.Length > 0 => (async () => await Project.Ask(about), 60),
            "Paddle" when Sales.Kept(PaddleKey) is { } key => (async () => await Sales.Ask(key), 10),
            "Sun" when Weather.Place(about) is not null => (async () => await Weather.Sun(about), 180),
            "Air" when Weather.Place(about) is not null => (async () => await Weather.Quality(about), 60),
            "Umbrella" when Weather.Place(about) is not null => (async () => await Weather.Showers(about), 30),
            "Wind" when Weather.Place(about) is not null => (async () => await Weather.Wind(about), 15),
            "Earthquakes" when Weather.Place(about) is not null => (async () => await Quakes.Ask(about), 10),
            "Holidays" when Holidays.Country(about) is { } country => (async () => await Holidays.Ask(country), 720),
            "Aurora" => (async () => await Aurora.Ask(), 60),
            "Space station" => (async () => await Station.Ask(), 35),
            "Website" when about.Length > 0 => (async () => await Visit.Ask(about), 5),
            "On this day" => (async () => await Past.Ask(DateTime.Today), (int)(DateTime.Today.AddDays(1) - DateTime.Now).TotalMinutes + 1),
            _ => (null, 0),
        };
        if (ask is null) return;
        i.AskNext = Environment.TickCount64 + minutes * 60_000;
        object? answer = null;
        string? trouble = null;
        try { answer = await ask(); }
        catch (Exception ex) when (Online.Failed(ex)) { trouble = Online.Trouble(ex); i.AskNext = Environment.TickCount64 + 5 * 60_000; }
        if (IsDisposed || i.Leaving || i.Text != about) return;
        (i.Answer, i.Trouble) = (answer ?? i.Answer, trouble);      // yesterday's news is better than none
        i.Answers++;
        Refresh(i);
    }

    static Sales SalesFrom(string file)
    {
        var (all, currency) = (new List<(DateTime, decimal)>(), "USD");
        using var page = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        Sales.Page(page.RootElement, all, ref currency);
        return new(currency, [.. all]);
    }

    async void TurnVolume(Item knob, float notches)
    {
        if (_desk.Widgets.Sound is not { } now) return;
        float level = Math.Clamp(MathF.Round(now.Level * 50 + notches) / 50, 0, 1);
        _desk.Widgets.Sound = (level, now.Muted && level <= 0);
        Refresh(knob);
        await Task.Run(() => Volume.Set(level));
    }

    async void Press(int button)
    {
        var player = _desk.Widgets.Player;
        await player.Press(s => button switch { 0 => s.TrySkipPreviousAsync(), 1 => s.TryTogglePlayPauseAsync(), _ => s.TrySkipNextAsync() });
        if (!IsDisposed) Widgets();
    }

    void Roll(Item i, int sides)
    {
        i.Page = Random.Shared.Next(1, sides + 1);
        i.Answers++;        // the same number again is a throw too
        if (i.Body is not null && !_desk.Calm) _desk.Physics.Push(i, new(Random.Shared.NextSingle() * 4 - 2, 15, Random.Shared.NextSingle() * 4 - 2), new(0, Random.Shared.NextSingle() * 16 - 8, 0));
        Refresh(i);
        Wake();
    }

    void TimeIsUp(Item i)
    {
        (i.Until, i.Rest) = (null, TimeSpan.Zero);
        if (_script is null) System.Media.SystemSounds.Exclamation.Play();
        if (i.Body is not null && !_desk.Calm) _desk.Physics.Push(i, new(0, 16, 0), new(0, 0.6f, 0));
        _newsIsUpdate = false;
        _tray?.ShowBalloonTip(10_000, "Desk Labs", $"{i.Minutes} {(i.Minutes == 1 ? "minute is" : "minutes are")} up", ToolTipIcon.None);
        Refresh(i);
        Wake();
    }

    void NewWidget(string name, Vector3 at)
    {
        Remember();
        var i = _desk.Create("widget:" + Guid.NewGuid().ToString("N"), name, Kind.Widget);
        if (name == "Currency") i.Text = System.Globalization.RegionInfo.CurrentRegion.ISOCurrencySymbol is var mine && mine != "USD" ? "USD " + mine : "EUR USD";
        // the place that was already typed for another one
        if (Placed(name)) i.Text = _desk.Items.FirstOrDefault(x => x.Kind == Kind.Widget && Weather.Place(x.Text) is not null)?.Text ?? "";
        if (name == "Hourglass") i.Text = "3";
        if (name == "Coffee") i.Text = "50";
        if (name == "Holidays") i.Text = Holidays.Country(System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName) ?? "";
        if (name == "Countdown") i.Text = Almanac.DateText(new(DateTime.Today.Year + 1, 1, 1), "New Year");
        i.At = at with { Y = 4 };
        _desk.LoadPicture(i);
        _desk.Free(i, Gap(at, _desk.Half(i, 1)), Quaternion.Identity, fly: true);
        Select(i);
        Widgets();
        if (_script is null && (name is "To-do" or "World clock" or "News" or "GitHub" or "Website" or "Habit" || Placed(name) && i.Text.Length == 0 || name == "Paddle" && !File.Exists(PaddleKey))) Open(i);
    }

    /// <summary>It is about a place, that has to be typed.</summary>
    static bool Placed(string widget) => widget is "Weather" or "Sun" or "Air" or "Umbrella" or "Wind" or "Earthquakes";

    /// <summary>The nearest place to one on the floor where a thing lies on nothing else. The place itself when the floor is full.</summary>
    Vector3 Gap(Vector3 at, Vector3 half)
    {
        at = _desk.Physics.Inside(at with { Y = 0.2f }, half);
        var room = _desk.Physics.Room;
        var others = _desk.Loose.Where(s => s.Body is not null && s is not Item { Pinned: true }).ToList();
        var spots = new List<Vector3> { at };
        for (float x = -room.X + half.X; x <= room.X - half.X; x += 0.4f)
            for (float z = -room.Y + half.Z; z <= room.Y - half.Z; z += 0.4f) spots.Add(new(x, 0.2f, z));
        // a little more below the others, for their names
        bool Clear(Vector3 p) => !others.Any(o => MathF.Abs(o.Is.X - p.X) < o.BodyHalf.X + half.X + 0.15f && p.Z - o.Is.Z < o.BodyHalf.Z + half.Z + 0.6f && o.Is.Z - p.Z < o.BodyHalf.Z + half.Z + 0.15f);
        return spots.OrderBy(p => Vector3.DistanceSquared(p, at)).Where(Clear).DefaultIfEmpty(at).First();
    }

    /// <summary>A click on one of a widget's own buttons. False when it hit none, and is a click on a thing like any other.</summary>
    bool Tap(Item i)
    {
        if (_desk.On(i, _mouse) is not { } at) return false;
        var p = at * _desk.Widgets.Of(i.Name)!.Sheet(i);        // in the drawing's own measures
        switch (i.Name)
        {
            case "Calendar" when at.Y < WidgetArt.CalendarHead && at.X is < 0.2f or > 0.8f:
                i.Page += at.X < 0.5f ? -1 : 1;
                break;
            case "Timer" when Vector2.Distance(at, new(0.5f, 280 / 512f)) < WidgetArt.TimerButton:
                if (i.Left <= TimeSpan.Zero) i.Rest = null;
                else if (i.Until is null) i.Until = DateTime.UtcNow + i.Left;
                else (i.Rest, i.Until) = (i.Left, null);
                break;
            case "Now playing" when Array.FindIndex(WidgetArt.PlayerButtons, b => Vector2.Distance(b, p) < 31) is >= 0 and var button:
                Press(button);
                return true;
            case "Volume" when _desk.Widgets.Sound is { } now && Vector2.Distance(at, new(0.5f)) < 0.35f:
                _desk.Widgets.Sound = (now.Level, !now.Muted);
                Task.Run(() => Volume.Mute(!now.Muted));
                break;
            case "Dice": Roll(i, 6); return true;
            case "Eight ball": Roll(i, WidgetArt.Answers.Length); return true;
            case "Stopwatch" when p.Y > WidgetArt.StopwatchPads:
                if (p.X < 220) (i.Rest, i.Since) = (null, null); else StartStop(i);
                break;
            case "Calculator" when p.Y > WidgetArt.KeysFrom:
                char key = WidgetArt.Keys[Math.Clamp((int)((p.Y - WidgetArt.KeysFrom) / WidgetArt.KeyHigh), 0, 4)][Math.Clamp((int)((p.X - 12) / WidgetArt.KeyWide), 0, 3)];
                i.Text = Almanac.Press(i.Text, key);
                i.Moves["key" + key] = 1;
                break;
            case "Counter" when Vector2.Distance(p, WidgetArt.CountButton) < 72 || Vector2.Distance(p, WidgetArt.CountReset) < 34:
                Remember();
                var (number, what) = Almanac.Count(i.Text);
                bool zero = Vector2.Distance(p, WidgetArt.CountReset) < 34;
                i.Text = Almanac.CountText(zero ? 0 : number + 1, what);
                i.Moves[zero ? "reset" : "button"] = 1;
                break;
            case "Plant": Water(i); break;
            case "Piano" when WidgetArt.PianoKey(p) is { } struck:
                (i.Moves["key" + struck], i.NextAt) = (1, 0);
                if (_script is null) Volume.Strike(struck);
                break;
            case "Tic-tac-toe":
                var cell = (p - WidgetArt.GameAt) / WidgetArt.GameCell;
                if (cell.X is < 0 or >= 3 || cell.Y is < 0 or >= 3) return false;
                i.Text = Almanac.Play(Almanac.Board(i.Text), (int)cell.Y * 3 + (int)cell.X);
                break;
            case "Habit" when p.Y > WidgetArt.HabitButton:
                Remember();
                var (days, habit) = Almanac.Habit(i.Text);
                if (!days.Remove(DateTime.Today)) days.Add(DateTime.Today);
                i.Text = Almanac.HabitText(days, habit);
                i.Moves["press"] = 1;
                break;
            case "Hourglass": TurnGlass(i); break;
            case "Breathe": i.Since = i.Since is null ? DateTime.UtcNow : null; break;
            case "Aquarium" or "Cradle" or "Cat" or "Snow globe": i.Since = DateTime.UtcNow; break;
            case "Candle":
                Remember();
                i.Text = i.Text == "out" ? "" : "out";
                break;
            case "On this day" when i.Answer is Past && p.X > 420 && p.Y > 270: i.Page++; break;
            case "To-do" when at.X * 400 < WidgetArt.TodoTicks:
                int line = (int)MathF.Round((at.Y * 512 - WidgetArt.TodoFirst) / WidgetArt.TodoStep), all = Almanac.List(i.Text).Length;
                if (line < 0 || line >= (all > WidgetArt.TodoLines ? WidgetArt.TodoLines - 1 : all)) return false;
                Remember();
                i.Text = Almanac.Tick(i.Text, line);
                break;
            default: return false;
        }
        Refresh(i);
        return true;
    }

    static void StartStop(Item i) { if (i.Since is null) i.Since = DateTime.UtcNow; else (i.Rest, i.Since) = (i.Ran, null); }

    /// <summary>What has run through runs back: after one minute of three, one is left.</summary>
    static void TurnGlass(Item i)
    {
        var runs = TimeSpan.FromMinutes(i.Minutes) - (i.Until is null ? TimeSpan.Zero : i.Left);
        i.Until = runs.TotalSeconds < 1 ? null : DateTime.UtcNow + runs;
        i.Page++;
    }

    void Water(Item i)
    {
        string text = Almanac.Water(i.Text, DateTime.Today);
        if (text == i.Text) { Say("It has had enough for today", 3); return; }
        Remember();
        i.Text = text;
    }

    void OpenWidget(Item i)
    {
        void Run(string what) { if (_script is null) Shell.Open(what); }
        // from the menu it is always what the widget is about; a double click may open what lies under it
        var under = _menuAt is null ? _desk.On(i, _mouse) : null;
        void Write(string now, bool lines, string hint, Action<string> done, bool secret = false)
        {
            Say(hint, 12);
            var at = _desk.OnScreen(i.At);
            int w = (int)((lines ? 300 : 260) * _dpi), h = (int)((lines ? 230 : 34) * _dpi);
            Ask(new((int)at.X - w / 2, (int)at.Y - h / 2, w, h), now, lines, null, text => { _sayLeft = 0; if (!i.Leaving && text.Trim() != now) done(text.Trim()); }, secret);
        }
        void Keep(string text) { Remember(); _desk.SetText(i, text); Refresh(i); AskFor(i); }
        // a name that has to be looked up first
        async void Look(string what, Func<Task<string?>> find)
        {
            try
            {
                string? found = await find();
                if (IsDisposed || i.Leaving) return;
                if (found is null) Say($"{what} was not found", 4); else Keep(found);
            }
            catch (Exception ex) when (Online.Failed(ex)) { if (!IsDisposed) Say($"{what}: {Online.Trouble(ex).ToLowerInvariant()}", 4); }
        }

        switch (i.Name)
        {
            case "Clock": Run("ms-settings:dateandtime"); break;
            case "PC": Run("taskmgr.exe"); break;
            case "Network" or "Ping": Run("ms-settings:network-status"); break;
            case "Disks":
                int row = _desk.On(i, _menuAt ?? _mouse) is { } p ? (int)MathF.Floor((p.Y * (62 + 74 * Math.Clamp(_desk.Widgets.Pc.Drives.Count, 1, WidgetArt.MostDrives)) - 34) / 74) : -1;
                Run(row >= 0 && row < Math.Min(_desk.Widgets.Pc.Drives.Count, WidgetArt.MostDrives) ? _desk.Widgets.Pc.Drives[row].Root : "shell:MyComputerFolder");
                break;
            case "Calendar": i.Page = 0; Refresh(i); break;
            case "To-do": Write(i.Text.Replace("\n", "\r\n"), true, "One thing on each line. Ctrl+Enter or a click elsewhere keeps it", text => Keep(text.Replace("\r", ""))); break;
            case "Timer" or "Hourglass" or "Coffee":
                Write($"{i.Minutes}", false, "How many minutes?", text =>
                {
                    if (!int.TryParse(text, out int m) || m is < 1 or > Item.MostMinutes) { Say($"Whole minutes, from 1 to {Item.MostMinutes}"); return; }
                    Keep($"{m}");
                });
                break;
            case "Countdown":
                Write(Almanac.Date(i.Text) is { } d ? $"{d.Day:d} {d.Name}" : "", false, $"A date and what it is, like {DateTime.Today.AddDays(30):d} Holiday", text =>
                {
                    if (Almanac.Date(text) is { } day) Keep(Almanac.DateText(day.Day, day.Name)); else Say("It has to start with a date", 4);
                });
                break;
            case "Holidays":
                Write(i.Text, false, "Which country? Two letters, like RO, DE or US; they go to date.nager.at", text => { if (Holidays.Country(text) is { } two) Keep(two); else Say("Two letters, like RO, DE or US", 4); });
                break;
            case "Habit":
                var (done, called) = Almanac.Habit(i.Text);
                Write(called, false, "What do you want to do every day?", text => Keep(Almanac.HabitText(done, text)));
                break;
            case "Tic-tac-toe": Remember(); i.Text = ""; Refresh(i); break;
            case "Earthquakes" when under is not null && i.Answer is Quakes { All: [var last, ..] }: Run("https://www.seismicportal.eu/eventdetails.html?unid=" + Uri.EscapeDataString(last.Id)); break;
            case var name when Placed(name):
                Write(Weather.Place(i.Text)?.Name ?? "", false, i.Name == "Earthquakes" ? "Near which town? Its name goes to open-meteo.com, where it lies to seismicportal.eu" : "Which town? Its name goes to open-meteo.com, nothing else does", text => { if (text.Length > 0) Look(text, () => Weather.Find(text)); });
                break;
            case "World clock":
                Write(Weather.Clock(i.Text).Name, false, "Which city? Its name goes to open-meteo.com, once, for its time zone", text => { if (text.Length > 0) Look(text, () => Weather.Find(text, zone: true)); });
                break;
            case "News" when under is { } u && i.Answer is Paper paper && u.Y * 512 >= WidgetArt.NewsFirst:
                int line = (int)((u.Y * 512 - WidgetArt.NewsFirst) / WidgetArt.NewsStep);
                if (line < Math.Min(paper.News.Length, WidgetArt.NewsLines) && Paper.Page(paper.News[line].Link) is { } page) Run(page);
                break;
            case "News":
                Write(i.Text, false, "A site's address, or its feed's", text =>
                {
                    if (Paper.Site(text) is { } site) Look(site.Host, async () => (await Paper.Find(site)).Address); else if (text.Length > 0) Say("That is no address", 4);
                });
                break;
            case "Currency":
                Write(i.Text, false, "Two currencies, like EUR USD", text => { if (Rate.Pair(text) is { } two) Keep($"{two.From} {two.To}"); else Say("Two different codes of three letters, like EUR USD", 4); });
                break;
            case "GitHub" when under is not null && i.Answer is Project: Run("https://github.com/" + i.Text); break;
            case "GitHub":
                Write(i.Text, false, "A project on GitHub: owner/name, or its address", text => { if (Project.Repo(text) is { } repo) Keep(repo); else if (text.Length > 0) Say("It has to look like owner/name", 4); });
                break;
            case "Paddle" when under is not null && i.Answer is Sales: Run("https://vendors.paddle.com/"); break;
            case "Paddle":
                Write("", false, File.Exists(PaddleKey) ? "Another API key, or the word forget to erase the one that is kept" : "An API key with only the transaction.read permission. Windows encrypts it here; it goes to Paddle alone", text =>
                {
                    if (text == "forget") File.Delete(PaddleKey);
                    else if (Sales.Key(text)) Sales.Keep(PaddleKey, text);
                    else { Say("That is not what an API key looks like", 4); return; }
                    foreach (var one in _desk.Items.Where(x => x.Name == "Paddle" && x.Kind == Kind.Widget)) { _desk.SetText(one, ""); Refresh(one); AskFor(one); }
                }, secret: true);
                break;
            case "Volume" or "Sound meter": Run("ms-settings:sound"); break;
            case "Now playing": Press(1); break;
            case "Dice": Roll(i, 6); break;
            case "Eight ball": Roll(i, WidgetArt.Answers.Length); break;
            case "Programs" or "Lava lamp": Run("taskmgr.exe"); break;
            case "Breathe" or "Aquarium" or "Cradle" or "Cat" or "Candle" or "Snow globe": Tap(i); break;
            case "Stopwatch": StartStop(i); Refresh(i); break;
            case "Plant": Water(i); Refresh(i); break;
            case "Calculator":
                if (_script is null) Clipboard.SetDataObject(WidgetArt.CalculatorShows(i), true);
                Say($"{WidgetArt.CalculatorShows(i)} is copied", 3);
                break;
            case "Counter":
                Write(i.Text, false, "A number and what is counted, like 12 coffees", text => { var (n, name) = Almanac.Count(text); Keep(Almanac.CountText(n, name)); });
                break;
            case "On this day": if (i.Answer is Past past && Paper.Page(past.Events[i.Page % past.Events.Length].Link) is { } article) Run(article); break;
            case "Website" when under is not null && Paper.Page(i.Text) is { } visited: Run(visited); break;
            case "Website":
                Write(i.Text, false, "Which site should be watched? Its address is asked for every five minutes", text => { if (Paper.Site(text) is { } site) Keep(site.AbsoluteUri); else if (text.Length > 0) Say("That is no address", 4); });
                break;
            default: _desk.Look(i); break;
        }
    }
}
