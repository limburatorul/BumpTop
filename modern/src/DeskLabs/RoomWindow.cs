using System.Diagnostics;
using System.Numerics;
using System.Text;
using Microsoft.Win32;

namespace DeskLabs;

/// <summary>The window: on the desktop, under every other, with the room in it. Frames are drawn only while something moves.</summary>
sealed partial class RoomWindow : Form
{
    readonly string _data, _home;
    readonly bool _onDesktop;
    readonly string? _wallpaper;
    readonly Script? _script;
    readonly NotifyIcon? _tray;
    readonly System.Windows.Forms.Timer _slow = new() { Interval = 700 }, _fast = new() { Interval = 15 };
    readonly List<FileSystemWatcher> _watchers = [];
    static readonly int TaskbarCreated = Shell.RegisterWindowMessage("TaskbarCreated");

    Renderer _gpu = null!;
    Desk _desk = null!;
    float _dpi = 1;
    bool _placing, _awake = true, _ready;
    long _last;
    string _saved = "";
    long _nextPicture = Environment.TickCount64 + 30_000;

    public RoomWindow(string data, string? folder, string? wallpaper, Size? window, Script? script)
    {
        (_data, _wallpaper, _script) = (data, wallpaper, script);
        _settings = Settings.Load(SettingsFile);
        _onDesktop = folder is null;
        _home = folder is null ? Shell.UserDesktop : Path.GetFullPath(folder);
        Text = "Desk Labs";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AllowDrop = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
        Bounds = window is { } size ? new Rectangle(new Point(40, 40), size) : Desktop;
        if (script is null) _tray = Tray();
        _windowed = window is not null;
    }

    readonly bool _windowed;

    /// <summary>
    /// The whole main screen but its lowest row of pixels. A window in front that covers a screen is taken for a game or a
    /// film: Dock Labs and Windows' own taskbar then go away, and here a click on the desktop would send them away.
    /// </summary>
    static Rectangle Desktop { get { var b = Screen.PrimaryScreen!.Bounds; return b with { Height = b.Height - 1 }; } }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            // WS_EX_TOOLWINDOW, not WS_EX_APPWINDOW: neither in Alt+Tab nor on the taskbar, as the desktop is not. By hand, as
            // ShowInTaskbar = false gives the window a hidden owner, and then Setup's request to close never arrives.
            p.ExStyle = p.ExStyle & ~0x40000 | 0x80;
            return p;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _dpi = DeviceDpi / 96f;
        _gpu = new Renderer(Handle, ClientSize.Width, ClientSize.Height);
        _desk = new Desk(_gpu, new Loader(), _dpi) { Calm = !Shell.AnimationsOn, Shade = _settings.Shade, Names = _settings.Names };
        if (_windowed) _desk.Widgets.Player.Glaze = _data;
        FitRoom();
        LoadWallpaper();
        if (!_windowed) ToDesktop();
        else if (_script is not null) Shell.SetWindowPos(Handle, 1, 0, 0, 0, 0, 0x13);     // a test stays under what the user is doing

        Watch(_home, "");
        if (_onDesktop) Watch(Shell.PublicDesktop, "");
        // Windows writes its own copy of every new wallpaper here, also when a slideshow turns or a theme sets it
        var wallpaper = new FileSystemWatcher(Shell.Themes, "TranscodedWallpaper*") { SynchronizingObject = this };
        wallpaper.Changed += (_, _) => WallpaperSoon();
        wallpaper.Created += (_, _) => WallpaperSoon();
        wallpaper.Renamed += (_, _) => WallpaperSoon();
        wallpaper.EnableRaisingEvents = true;
        _watchers.Add(wallpaper);
        WatchAsked();
        Scan(first: true);
        WatchUpdates();
        WatchWidgets();

        Application.Idle += (_, _) => { while (_awake && !Shell.PeekMessage(out Message _, IntPtr.Zero, 0, 0, 0)) Frame(); };
        // a menu's or a drag's own loop never goes idle: this keeps the room moving meanwhile
        _fast.Tick += (_, _) => { if (!_awake) { WidgetsMove(); if (VideosMove()) Wake(); } if (_awake && Stopwatch.GetElapsedTime(_last).TotalMilliseconds > 13 || _script is not null) Frame(); };
        _fast.Start();
        _slow.Tick += (_, _) => Slow();
        _slow.Start();
        SystemEvents.UserPreferenceChanged += PreferenceChanged;
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
    }

    void PreferenceChanged(object? s, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (UserPreferenceCategory.Desktop or UserPreferenceCategory.General or UserPreferenceCategory.Window)) return;
        _desk.Calm = !Shell.AnimationsOn;
        if (e.Category == UserPreferenceCategory.Desktop) LoadWallpaper();
        if (!_windowed) FitRoom();
        Wake();
    }

    void DisplayChanged(object? s, EventArgs e)
    {
        if (_windowed) return;
        Bounds = Desktop;
        LoadWallpaper();
        Wake();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_gpu is null || ClientSize.Width < 1 || ClientSize.Height < 1 || WindowState == FormWindowState.Minimized) return;
        if (ClientSize.Width == _gpu.Width && ClientSize.Height == _gpu.Height) return;
        _gpu.Resize(ClientSize.Width, ClientSize.Height);
        FitRoom();
        LoadWallpaper();        // it is cut to the window's shape
        Wake();
    }

    void FitRoom()
    {
        // what the taskbar or a dock keeps for itself is left free: the floor ends above it
        _desk.Fit(_gpu.Width, _gpu.Height, _windowed ? 0 : Math.Max(0, Desktop.Bottom - Screen.PrimaryScreen!.WorkingArea.Bottom));
        WriteCard();
    }

    int _wallpaperAsked;
    bool _wallpaperSoon;

    async void WallpaperSoon()
    {
        if (_wallpaperSoon) return;
        _wallpaperSoon = true;
        await Task.Delay(800);      // the copy is written before Windows says which picture it is
        _wallpaperSoon = false;
        if (!IsDisposed) LoadWallpaper();
    }

    void LoadWallpaper()
    {
        int w = Math.Min(_gpu.Width, 3840), h = Math.Min(_gpu.Height, 3840);
        int asked = ++_wallpaperAsked;
        string? floor = _wallpaper ?? _settings.Picture, walls = _settings.WallPicture;
        Live(ref _gpu.FloorVideo, floor);
        Live(ref _gpu.WallVideo, walls);
        // Windows' wallpaper is read under a video too: it is there until the first frame, or if the video cannot be played
        Task.Run(() => (Shell.Wallpaper(w, h, Video.Is(floor) ? null : floor), Video.Is(walls) ? null : Shell.WallPicture(walls))).ContinueWith(t =>
        {
            if (asked != _wallpaperAsked) return;       // a later one is on its way, or already here
            var ((picture, blurred), strip) = t.Result;
            _gpu.Floor?.Dispose(); _gpu.FloorBlurred?.Dispose(); _gpu.Walls?.Dispose();
            (_gpu.Floor, _gpu.FloorBlurred, _gpu.Walls) = (_gpu.Upload(picture), _gpu.Upload(blurred), strip is null ? null : _gpu.Upload(strip));
            Wake();
        }, TaskScheduler.FromCurrentSynchronizationContext());

        void Live(ref Video? now, string? file)
        {
            if (!Video.Is(file) || !File.Exists(file)) file = null;
            if (now?.File == file) return;
            now?.Dispose();
            now = file is null ? null : _gpu.Play(file);
        }
    }

    /// <summary>The videos' next frames. They stand still while other windows cover the whole desktop.</summary>
    bool VideosMove()
    {
        bool moved = false;
        foreach (var v in new[] { _gpu.FloorVideo, _gpu.WallVideo })
        {
            if (v is null) continue;
            moved |= v.Next();
            if (v.Failed && _cannotPlay != v.File) { _cannotPlay = v.File; Say($"Windows can't play {Path.GetFileName(v.File)}", 6); }
        }
        return moved;
    }
    string? _cannotPlay;

    // ---------- on the desktop ----------

    /// <summary>
    /// Right above the desktop's own windows and under all others. Windows' icons stay as they are underneath; when the
    /// room closes, for whatever reason, they are simply there. Not owned by the desktop's window, tempting as it is:
    /// that one covers the screen, and Dock Labs looks at the owners too (see <see cref="Desktop"/>).
    /// </summary>
    void ToDesktop()
    {
        _placing = true;
        Shell.SetWindowPos(Handle, Shell.DesktopSpot(Handle), 0, 0, 0, 0, 0x13 /* NOSIZE | NOMOVE | NOACTIVATE */);
        _placing = false;
    }

    protected override unsafe void WndProc(ref Message m)
    {
        if (Shell.MenuMessages is { } menu && m.Msg is 0x117 or 0x2B or 0x2C or 0x120 && Shell.MenuMessages(m.Msg, m.WParam, m.LParam) is { } result) { m.Result = result; return; }
        if (!_windowed && _gpu is not null)
        {
            if (m.Msg == 0x46 /* WM_WINDOWPOSCHANGING */ && !_placing)
            {
                // Never above another window, however it came to be moved: a click must not raise it.
                var pos = (WINDOWPOS*)m.LParam;
                if (Shell.OnDesktop(Handle)) pos->flags |= 4 /* SWP_NOZORDER */;
                else { pos->after = Shell.DesktopSpot(Handle); pos->flags &= ~4u; }
            }
            if (m.Msg == 5 /* WM_SIZE */ && m.WParam == 1 /* minimized, by Show desktop */) BeginInvoke(() => Shell.ShowWindow(Handle, 4 /* SW_SHOWNOACTIVATE */));
            if (m.Msg == TaskbarCreated) ToDesktop();        // Explorer started again
        }
        base.WndProc(ref m);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct WINDOWPOS { public IntPtr window, after; public int x, y, w, h; public uint flags; }

    void Slow()
    {
        if (_gpu.FloorVideo is not null || _gpu.WallVideo is not null)
        {
            bool hidden = _script is null && (!Visible || !Shell.Seen(Handle, RectangleToScreen(ClientRectangle)));       // a test runs under other windows
            _gpu.FloorVideo?.Pause(hidden);
            _gpu.WallVideo?.Pause(hidden);
        }
        if (!_windowed && Visible && !Shell.OnDesktop(Handle)) ToDesktop();
        if (Environment.TickCount64 > _nextPicture)
        {
            _nextPicture = Environment.TickCount64 + 30_000;
            foreach (var i in _desk.Items.Where(i => i.Kind == Kind.Frame && i.Pictures.Length > 1)) _desk.NextPicture(i);
        }
        if (_ready && !_awake) Save();
    }

    static bool StartsWithWindows
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(Run); return key?.GetValue("Desk Labs") is not null; }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Run);
            if (value) key.SetValue("Desk Labs", $"\"{Environment.ProcessPath}\""); else key.DeleteValue("Desk Labs", false);
        }
    }
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";

    NotifyIcon Tray()
    {
        var menu = new ContextMenuStrip();
        var shown = new ToolStripMenuItem("Show the room", null, (_, _) => { Visible = !Visible; if (Visible && !_windowed) ToDesktop(); Wake(); });
        var start = new ToolStripMenuItem("Start with Windows", null, (_, _) => StartsWithWindows = !StartsWithWindows);
        var update = new ToolStripMenuItem("", null, (_, _) => UpdateNow(Tell));
        menu.Items.AddRange([shown, start, new ToolStripMenuItem("Settings…", null, (_, _) => ShowSettings()), update, new ToolStripMenuItem("How it works", null, (_, _) => { _help = true; Wake(); }), new ToolStripSeparator(), new ToolStripMenuItem("Exit", null, (_, _) => Close())]);
        menu.Opening += (_, _) =>
        {
            shown.Checked = Visible;
            start.Checked = StartsWithWindows;
            update.Text = UpdateLabel;
        };
        return new NotifyIcon { Icon = Icon.ExtractIcon(Environment.ProcessPath!, 0, SystemInformation.SmallIconSize.Width), Text = "Desk Labs", Visible = true, ContextMenuStrip = menu };
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _settingsWindow?.Close();
        _gpu.FloorVideo?.Dispose(); _gpu.WallVideo?.Dispose();
        (_gpu.FloorVideo, _gpu.WallVideo) = (null, null);
        if (_ready) Save();
        _slow.Stop(); _fast.Stop(); _hourly.Stop(); _tick.Stop();
        _awake = false;
        SystemEvents.UserPreferenceChanged -= PreferenceChanged;
        SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        if (_tray is not null) _tray.Visible = false;
        base.OnFormClosing(e);
    }

    // ---------- frames ----------

    void Wake()
    {
        Rouse();
        _all = true;
    }

    /// <summary>For a frame in which only the <see cref="_touched"/> widgets are drawn again, if nothing else moves.</summary>
    void Rouse()
    {
        if (!_awake && _script is null) _last = Stopwatch.GetTimestamp();        // a script's waits go by the frames
        _awake = true;
    }

    bool _all = true;
    readonly HashSet<Item> _touched = [];

    int _frames;
    double _worst, _spent;

    void Frame()
    {
        float dt = (float)Math.Min(Stopwatch.GetElapsedTime(_last).TotalSeconds, 0.1);
        _last = Stopwatch.GetTimestamp();
        if (_script is not null) Play(dt);
        if (IsDisposed) return;
        HoldOn(dt);
        WidgetsMove();
        bool film = VideosMove(), busy = _desk.Advance(dt) | OverlayMoves(dt) | _drag != Drag.None;
        bool rest = !film && !busy && !_all, part = rest && _touched.Count > 0 && _desk.Dim == 0;
        if (_track is not null) _desk.Track(_track, dt);
        _awake = busy;
        if (rest && _touched.Count == 0 && _shot is null) return;      // a test's hand waits
        _desk.Render(DrawOverlay, part ? _touched : null);
        double took = Stopwatch.GetElapsedTime(_last).TotalMilliseconds;
        (_frames, _spent, _worst) = (_frames + 1, _spent + took, Math.Max(_worst, took));
        if (_shot is not null) { _gpu.Save(_shot); _shot = null; }
        if (_patch is not null && part)
        {
            _gpu.Save(_patch + "-part.png");
            _desk.Render(DrawOverlay);
            _gpu.Save(_patch + "-all.png");
            _patch = null;
        }
        _touched.Clear();
        _all = busy;        // where things came to rest is still to be drawn
        if (!_gpu.Present())
        {
            // ponytail: the graphics driver was reset or updated: starting again is the whole recovery
            if (_ready) Save();
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Environment.GetCommandLineArgs().Skip(1)));
            Environment.Exit(1);
        }
    }

    string? _shot, _patch;
    StreamWriter? _track;

    void Play(float dt)
    {
        if (_script!.Next(dt) is not { } line) return;
        var p = line.Split(' ');
        Vector2 At() => new(float.Parse(p[1]), float.Parse(p[2]));
        switch (p[0])
        {
            case "down": Down(At(), p.Length > 3 && p[3] == "right" ? MouseButtons.Right : MouseButtons.Left); break;
            case "move": Move(At()); break;
            case "up": Up(_script.Mods == Keys.None && p.Length > 1 && p[1] == "right" ? MouseButtons.Right : MouseButtons.Left); break;
            case "double": Down(At(), MouseButtons.Left); Up(MouseButtons.Left); Down(At(), MouseButtons.Left); Up(MouseButtons.Left); break;
            case "wheel": Move(At()); Wheel(float.Parse(p[3])); break;
            case "key": Key(Enum.Parse<Keys>(p[1])); break;
            case "type": foreach (char c in line[5..]) Typed(c); break;
            case "mods": _script.Mods = Enum.Parse<Keys>(p[1]); break;
            case "do": Do(line[3..]); break;
            case "answer": _answer = line[7..].Replace("\\n", "\n"); break;
            case "shot": _shot = p[1]; break;
            case "patch": _patch = p[1]; break;
            case "dump": File.WriteAllText(p[1], Dump()); break;
            case "sales": var till = _desk.Items.Last(i => i.Name == "Paddle"); (till.Answer, till.Answers) = (SalesFrom(p[1]), till.Answers + 1); Refresh(till); break;
            case "answers":     // a widget's name with _ for spaces, and what it is told, as its server would
                var told = _desk.Items.Last(i => i.Name == p[1].Replace('_', ' '));
                (told.Answer, told.Answers, told.AskNext) = (Told(told, line[(p[0].Length + p[1].Length + 2)..]), told.Answers + 1, long.MaxValue);
                Refresh(told);
                break;
            case "track": _track = new(p[1]); break;
            case "quit": _track?.Dispose(); Close(); break;
            default: throw new InvalidOperationException("script: " + line);
        }
    }

    /// <summary>What a test looks at: where every item is, on the screen and in the room.</summary>
    string Dump()
    {
        var s = new StringBuilder($"frames {_frames} average {_spent / Math.Max(1, _frames):0.00} ms worst {_worst:0.0} ms wallpaper read {_wallpaperAsked} times unit {_desk.Unit:0.00} room {_desk.Physics.Room} moving {_desk.Physics.Moving}\n");
        foreach (var p in _desk.Piles) s.AppendLine($"pile \"{p.Name}\" {p.Items.Count} at {_desk.OnScreen(p.Is):0} {p.Is:0.00} folder {p.Folder}{(p.Fanned ? $" fanned, cross at {FoldAt(p):0}" : "")}");
        foreach (var o in _desk.Loose) if (o.Lifted) s.AppendLine($"lifted {(o as Item)?.Name ?? "pile"} at {o.Is:0.00} lands at {o.LandAt:0.00}");
        foreach (var i in _desk.Items) s.AppendLine($"{i.Name} | {_desk.OnScreen(i.At):0} | {i.At:0.00} | scale {i.Scale:0.00}{(i.Pile is null ? "" : " piled")}{(i.Pinned ? " pinned" : "")}{(i.Selected ? " selected" : "")}{(i.Away ? " away" : "")}{(i.Picture is null ? " no picture" : "")}");
        (_frames, _spent, _worst) = (0, 0, 0);
        return s.ToString();
    }

    // ---------- the files ----------

    string LayoutFile => Path.Combine(_data, "layout.json");

    void Save()
    {
        string now = _desk.Capture();
        if (now == _saved) return;
        File.WriteAllText(LayoutFile + ".part", now);
        File.Move(LayoutFile + ".part", LayoutFile, true);      // whole or not there
        _saved = now;
    }

    void Watch(string folder, string source)
    {
        var w = new FileSystemWatcher(folder) { SynchronizingObject = this, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
        w.Created += (_, _) => ScanSoon();
        w.Deleted += (_, _) => ScanSoon();
        w.Renamed += (_, e) => { _desk.Renamed(e.OldFullPath, e.FullPath); Wake(); ScanSoon(); };
        w.Error += (_, _) => ScanSoon();
        w.EnableRaisingEvents = true;
        if (source.Length > 0) _folderWatch[source] = w; else _watchers.Add(w);
    }

    readonly Dictionary<string, FileSystemWatcher> _folderWatch = new(StringComparer.OrdinalIgnoreCase);
    bool _scanAsked;

    async void ScanSoon()
    {
        if (_scanAsked) return;
        _scanAsked = true;
        await Task.Delay(250);      // files come in bunches
        _scanAsked = false;
        if (!IsDisposed) Scan(first: false);
    }

    /// <summary>Reads the desktop and the folders open as piles, off the window's thread: Explorer takes 50 ms to answer.</summary>
    void Scan(bool first)
    {
        var folders = _desk.Piles.Select(p => p.Folder).OfType<string>().ToList();
        var window = SynchronizationContext.Current!;
        var thread = new Thread(() =>
        {
            List<Listed> home; int icon = 0;
            if (_onDesktop)
            {
                try { (home, icon) = Shell.Desktop(); }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException) { (home, icon) = Shell.DesktopSeen(); }
                if (!Shell.IconsShown) (home, icon) = ([.. home.Select(f => f with { At = null })], 0);
            }
            else home = Shell.List(_home);
            var open = new Dictionary<string, List<Listed>>();
            foreach (string f in folders)
                try { open[f] = Shell.List(f); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { open[f] = []; }
            window.Post(_ =>
            {
                if (IsDisposed) return;
                if (first && icon > 0) _unit = Math.Clamp(icon * 1.3f / _gpu.Height * 20, 0.5f, 2.2f);
                if (first) _desk.Unit = _unit * _settings.IconSize;
                Sync("", home, first);
                foreach (var (f, files) in open) if (_desk.Piles.Any(p => p.Folder == f)) Sync(f, files, false);
                if (first) FirstLayout(home.Any(f => f.At is not null));
                Wake();
            }, null);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    void FirstLayout(bool placed)
    {
        if (File.Exists(LayoutFile))
        {
            try
            {
                string json = File.ReadAllText(LayoutFile);
                _desk.Restore(json);
                foreach (var p in System.Text.Json.JsonSerializer.Deserialize<Saved>(json)!.Piles)
                    if (p.Folder is { } f && _desk.All.TryGetValue(f, out var icon)) Expand(icon, new(p.At[0], 1, p.At[2]));
            }
            catch (System.Text.Json.JsonException) { File.Copy(LayoutFile, LayoutFile + ".unreadable", true); }
        }
        else if (!placed) Tidy([.. _desk.Items], false);
        _ready = true;
        TakeWallpaper();
        if (!_desk.Welcomed && _script is null) { _help = true; _desk.Welcomed = true; }
    }

    /// <summary>Where files about to arrive should be put: dropped there, or made there from the menu.</summary>
    readonly Dictionary<string, Vector3> _expected = new(StringComparer.OrdinalIgnoreCase);
    Vector3? _expectAny;
    long _expectUntil;

    void Expect(IEnumerable<string> names, Vector3 at) { foreach (string n in names) _expected[Path.GetFileName(n)] = at; }

    void Sync(string source, List<Listed> found, bool first)
    {
        var there = found.Select(f => f.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pile = source.Length > 0 ? _desk.Piles.FirstOrDefault(p => p.Folder == source) : null;
        // Explorer's list can be short for a moment (it is being rebuilt): what is still on the disk is still here.
        foreach (var gone in _desk.Items.Where(i => i.IsFile && i.Source == source && !there.Contains(i.Id) && !(source == "" && _onDesktop && (File.Exists(i.Id) || Directory.Exists(i.Id)))).ToList()) _desk.Forget(gone);

        var arrived = new List<Item>();
        foreach (var f in pile is null ? found : found.Take(MostFiles))
        {
            if (_desk.All.ContainsKey(f.Id)) continue;
            if (_onDesktop && source == "" && f.At is { } p && !RectangleToScreen(ClientRectangle).Contains(p.X, p.Y)) continue;     // on another screen, where Windows still shows it
            var i = _desk.Create(f.Id, f.Name, f.Folder ? Kind.Folder : Kind.File, source);
            arrived.Add(i);
            if (pile is null)
            {
                Vector3 at;
                if (_expected.Remove(Path.GetFileName(f.Id), out var asked)) at = asked;
                else if (_expectAny is { } any && Environment.TickCount64 < _expectUntil) (at, _expectAny) = (any, null);
                else if (first && f.At is { } icon) at = FromWindows(icon);
                else at = _desk.Spot();
                i.At = at with { Y = first ? 4 + arrived.Count % 7 * 0.6f : 3 };
                _desk.Free(i, at with { Y = 0.2f }, Quaternion.Identity, fly: true);
            }
            else i.At = pile.Is + new Vector3(0, 3 + arrived.Count * 0.2f, 0);
            _desk.LoadPicture(i);
        }
        if (pile is not null) _desk.AddTo(pile, _desk.Items.Where(i => i.Source == source && i.Pile is null && !i.Held).ToList());
    }

    /// <summary>An icon's place on Windows' desktop, as a place on the floor.</summary>
    Vector3 FromWindows(POINT icon)
    {
        var p = PointToClient(new Point(icon.X, icon.Y));
        var room = _desk.Physics.Room;
        return new((float)p.X / _gpu.Width * room.X * 2 - room.X, 0.2f, (float)p.Y / _gpu.Height * room.Y * 2 - room.Y);
    }

    const int MostFiles = 200;

    void Expand(Item folder, Vector3? where = null)
    {
        if (!folder.Real || folder.Kind != Kind.Folder) return;
        List<Listed> files;
        try { files = Shell.List(folder.Id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say("Windows doesn't let this folder be read"); return; }
        if (files.Count == 0) { Say("This folder is empty"); return; }
        if (files.Count > MostFiles) Say($"Showing the first {MostFiles} of {files.Count} files");
        var at = where ?? folder.At;
        if (folder.Pile is not null || folder.Pinned) _desk.Free(folder, at, Quaternion.Identity);
        _desk.Physics.Remove(folder);
        folder.Away = true;
        folder.Selected = false;
        var items = new List<Item>();
        foreach (var f in files.Take(MostFiles))
        {
            if (_desk.All.ContainsKey(f.Id)) continue;
            var i = _desk.Create(f.Id, f.Name, f.Folder ? Kind.Folder : Kind.File, folder.Id);
            i.At = at;
            items.Add(i);
        }
        _desk.MakePile(items, folder.Name, at, folder.Id);
        foreach (var i in items) _desk.LoadPicture(i);
        if (_folderWatch.Remove(folder.Id, out var old)) old.Dispose();
        Watch(folder.Id, folder.Id);
        Wake();
    }

    void Collapse(Pile pile)
    {
        if (pile.Folder is { } f && _folderWatch.Remove(f, out var w)) w.Dispose();
        _desk.Collapse(pile);
    }
}
