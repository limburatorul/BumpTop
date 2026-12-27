using System.Diagnostics;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using RectF = System.Drawing.RectangleF;

namespace DeskLabs;

/// <summary>What the hand does: the mouse, the keyboard, the round menu, and everything drawn flat over the room.</summary>
sealed partial class RoomWindow
{
    enum Drag { None, Pressed, Things, Lasso }

    Drag _drag;
    Vector2 _mouse, _pressAt;
    Item? _pressed;
    readonly List<(Solid Thing, Vector3 Offset)> _held = [];
    readonly List<Vector2> _lasso = [];
    Solid? _target;             // the pile, folder or icon the held things would go onto
    long _targetSince;
    bool _makesPile;
    (Vector3 At, Vector3 Facing)? _wall;
    long _clickAt;
    Item? _clicked;
    bool _draggingOut;

    Keys Mods => _script?.Mods ?? ModifierKeys;
    static Vector2 P(Point p) => new(p.X, p.Y);

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Activate(); Capture = true; Down(P(e.Location), e.Button); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Move(P(e.Location)); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Up(e.Button); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Wheel(e.Delta / 120f); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_drag == Drag.None && _desk.Hovered is not null) { _desk.Hovered = null; Wake(); } }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); Key(e.KeyCode); }
    protected override void OnKeyPress(KeyPressEventArgs e) { base.OnKeyPress(e); Typed(e.KeyChar); }
    protected override bool IsInputKey(Keys k) => true;
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture && _drag != Drag.None && !_draggingOut) Release(false); }

    IEnumerable<Item> Chosen => _desk.Items.Where(i => i.Selected);
    IEnumerable<Pile> ChosenPiles => _desk.Piles.Where(p => p.Selected);

    void Select(Solid? only)
    {
        foreach (var i in _desk.Items) i.Selected = i == only;
        foreach (var p in _desk.Piles) p.Selected = p == only;
        Wake();
    }

    /// <summary>The thing the hand takes at an item: the item, or the pile it lies in.</summary>
    Solid Whole(Item i) => i.Pile is { Fanned: false } p && _desk.Front is null ? p : i;

    void Down(Vector2 at, MouseButtons button)
    {
        Wake();
        _mouse = at;
        if (_help) { _help = false; return; }
        if (_menu is not null) { if (button == MouseButtons.Left) MenuUp(at, true); else NoMenu(); return; }
        if (_drag != Drag.None) return;
        if (button == MouseButtons.Left && FoldHit(at) is { } fan) { Fan(fan, false); return; }
        _pressed = _desk.Pick(at);
        if (button == MouseButtons.Right)
        {
            if (_pressed is not null && !Whole(_pressed).Selected) Select(Whole(_pressed));
            if (_pressed is null) Select(null);
            OpenMenu(at, _pressed is null ? null : Whole(_pressed));
            return;
        }
        if (button != MouseButtons.Left) return;
        (_drag, _pressAt) = (Drag.Pressed, at);
        if (_pressed is null) { if (!Mods.HasFlag(Keys.Control)) Select(null); return; }
        var thing = Whole(_pressed);
        if (Mods.HasFlag(Keys.Control)) thing.Selected = !thing.Selected;
        else if (!thing.Selected) Select(thing);
    }

    new void Move(Vector2 at)
    {
        _mouse = at;
        if (_menu is not null) { MenuMove(at); return; }
        if (_drag == Drag.Pressed && Vector2.Distance(at, _pressAt) > 5 * _dpi)
        {
            if (_pressed is null) { if (_desk.Front is null) { _drag = Drag.Lasso; _lasso.Clear(); _lasso.Add(_pressAt); } }
            else if (_desk.Front?.Big is null) Grab();
        }
        if (_drag == Drag.Lasso) { if (Vector2.Distance(_lasso[^1], at) > 2) _lasso.Add(at); Wake(); return; }
        if (_drag == Drag.Things) { Wake(); if (!DragOut()) return; }
        if (_drag != Drag.None) return;
        if (FoldHit(at) is var fold && fold != _foldOver) { _foldOver = fold; Wake(); }
        var over = fold is null && _desk.Pick(at) is { } i ? Whole(i) : null;
        if (over != _desk.Hovered) { _desk.Hovered = over; Wake(); }
    }

    void Up(MouseButtons button)
    {
        Wake();
        if (_menu is not null) { if (button == MouseButtons.Right) MenuUp(_mouse, false); return; }
        if (button != MouseButtons.Left || _drag == Drag.None) return;
        var was = _drag;
        _drag = Drag.None;
        if (was == Drag.Things) { _drag = was; Release(true); return; }
        if (was == Drag.Lasso) { EndLasso(); return; }
        // a click
        if (_pressed is null) { _desk.CloseFront(); _clicked = null; return; }
        if (!Mods.HasFlag(Keys.Control)) Select(Whole(_pressed));
        if (_pressed.Kind == Kind.Widget && !Mods.HasFlag(Keys.Control) && Tap(_pressed)) { _clicked = null; return; }
        bool twice = _clicked == _pressed && Stopwatch.GetElapsedTime(_clickAt).TotalMilliseconds < SystemInformation.DoubleClickTime;
        (_clicked, _clickAt) = (twice ? null : _pressed, Stopwatch.GetTimestamp());
        if (twice) Open(_pressed);
    }

    void Wheel(float notches)
    {
        Wake();
        if (_menu is not null) return;
        if (_desk.Front is { Big: null } f)
        {
            var (_, cell, reach) = _desk.FrontGrid();
            f.ScrollGoal = Math.Clamp(f.ScrollGoal - notches * cell * 0.9f, 0, reach);
            return;
        }
        if (_desk.Front is { Big: { } big }) { Next(big, notches < 0 ? 1 : -1); return; }
        if (Mods.HasFlag(Keys.Control) && (Chosen.Any() || ChosenPiles.Any() || _desk.Hovered is not null))
        {
            if (!Chosen.Any() && !ChosenPiles.Any()) Select(_desk.Hovered);
            Grow(MathF.Pow(1.12f, notches));
        }
        else if (_desk.Pick(_mouse) is { Kind: Kind.Widget, Name: "Volume" } knob) TurnVolume(knob, notches);
        else if (_desk.Pick(_mouse) is { Pile: { } pile } && !pile.Fanned) _desk.Leaf(pile, notches < 0 ? 1 : -1);
        else _desk.Zoom(_mouse, notches);
    }

    // ---------- holding ----------

    void Grab()
    {
        Remember();
        _held.Clear();
        (_target, _wall) = (null, null);
        var lead = Whole(_pressed!);
        // out of an open pile: only this one comes along, and the pile closes behind it
        if (_pressed!.Pile is not null && lead == _pressed)
        {
            bool front = _desk.Front is not null;
            _desk.CloseFront();
            _desk.Free(_pressed, front ? _desk.OnFloor(_pressAt, 2) : _pressed.At, Quaternion.Identity, fly: true);
            Select(_pressed);
        }
        var things = _desk.Loose.Where(s => s.Selected).ToList();
        if (!things.Contains(lead)) things = [lead];
        var from = lead is Item { Pinned: true } p ? p.PinAt : lead.Is;
        var grip = _desk.OnFloor(_pressAt, from.Y);
        foreach (var s in things)
        {
            var at = s is Item { Pinned: true } pin ? pin.PinAt : s.Is;
            if (s is Item { Pinned: true } i) { _desk.Free(i, at, i.PinQ); }
            _held.Add((s, lead is Item && from.Y > 3 ? at - from : (at - grip) with { Y = 0 }));
            (s.Held, s.Lifted, s.Goal, s.GoalQ) = (true, true, s.Is, Quaternion.Identity);
        }
        _desk.Hovered = null;
        _drag = Drag.Things;
    }

    /// <summary>Each frame of a drag: where the hand is, what it is over, and what the held things would do there.</summary>
    void HoldOn(float dt)
    {
        if (_drag != Drag.Things) return;
        bool shove = Mods.HasFlag(Keys.Shift);
        var held = _held.Select(h => h.Thing).ToHashSet();
        _wall = !shove && _held.All(h => h.Thing is Item) ? _desk.Wall(_mouse) : null;

        var under = _wall is null && !shove ? _desk.Pick(_mouse, i => held.Contains(i) || i.Pile is { } p && held.Contains(p)) : null;
        Solid? target = under is null ? null : under.Pile is { } pile ? pile : under;
        if (target is not Item { Id: Shell.RecycleBin } && _held.All(h => h.Thing is Item { Stacks: false })) target = null;      // a frame or a widget goes into nothing, it lies on it
        bool onto = target is Pile || target is Item { Kind: Kind.Folder } or Item { Id: Shell.RecycleBin };
        if (target != _target) (_target, _targetSince) = (target, Stopwatch.GetTimestamp());
        // held over a plain icon for a moment, the two become a pile
        _makesPile = !onto && target is Item { IsFile: true, Pinned: false } && _held.All(h => h.Thing is Item) && Stopwatch.GetElapsedTime(_targetSince).TotalSeconds > 0.45;
        _desk.Hovered = onto || _makesPile ? target : null;

        foreach (var (s, offset) in _held)
        {
            if (_wall is { } w)
            {
                var i = (Item)s;
                var along = new Vector3(w.Facing.Z != 0 ? offset.X : 0, -offset.Z, w.Facing.X != 0 ? offset.X * -w.Facing.X : 0);
                if (_held.Count == 1) along = default;
                (s.Goal, s.GoalQ) = (w.At + along + w.Facing * (s.BodyHalf.Y + 1), Desk.Facing(w.Facing, Vector3.UnitY));
                s.Onto = (_desk.OnWall(s.Goal, i, s.GoalQ), s.GoalQ);
                s.Goal = Vector3.Clamp(s.Goal, new(-_desk.Physics.Room.X, 0.5f, -_desk.Physics.Room.Y), new(_desk.Physics.Room.X, 14, _desk.Physics.Room.Y));
                continue;
            }
            float lift = shove ? s.BodyHalf.Y + 0.03f : _target is not null ? (_target is Pile t ? t.BodyHalf.Y * 2 : 0.1f) + s.BodyHalf.Y + 1.3f : s.BodyHalf.Y + 1.7f;
            var at = _desk.OnFloor(_mouse, 0.2f) + offset;
            (s.Goal, s.GoalQ) = (_desk.Physics.Inside(at with { Y = lift }, s.BodyHalf), Quaternion.Identity);
            s.Onto = _desk.Hovered is { Body: not null } o ? (o.Is with { Y = o.Is.Y + o.BodyHalf.Y + s.BodyHalf.Y }, Quaternion.Identity) : null;
        }
    }

    void Release(bool drop)
    {
        var things = _held.Select(h => h.Thing).ToList();
        var items = things.SelectMany(t => t is Pile p ? p.Items : [(Item)t]).ToList();
        _drag = Drag.None;
        _held.Clear();
        _desk.Hovered = null;
        foreach (var s in things)
        {
            (s.Held, s.Onto) = (false, null);
            var v = _desk.Physics.Velocity(s);
            if (v.Length() > Physics.Fastest) _desk.Physics.Push(s, v * (Physics.Fastest / v.Length() - 1));
        }
        var (target, wall) = (_target, _wall);
        (_target, _wall) = (null, null);
        if (!drop) return;

        if (wall is { } w)
        {
            foreach (var i in things.OfType<Item>()) _desk.Pin(i, i.Goal, w.Facing);
            return;
        }
        switch (target)
        {
            case Item { Id: Shell.RecycleBin }: Recycle(items, false); break;
            case Pile { Folder: { } folder }: MoveInto(folder, items); break;
            case Item { Kind: Kind.Folder } folder: MoveInto(folder.Id, items); break;
            case Pile pile:
                foreach (var p in things.OfType<Pile>().ToList()) Dissolve(p);
                _desk.AddTo(pile, items.Where(i => i.Stacks));
                break;
            case Item on when _makesPile: _desk.MakePile([on, .. items.Where(i => i.Stacks)], "", on.Is); break;
            default:
                // out of a folder's pile onto the floor: the file moves to the desktop
                var out_ = items.Where(i => i.Source.Length > 0 && i.Pile is null).ToList();
                if (out_.Count == 0) break;
                foreach (var i in out_) Expect([i.Id], i.Is);
                if (!Shell.FileOp(Shell.Move, out_.Select(i => i.Id), _home, Handle)) ScanSoon();
                break;
        }
    }

    /// <summary>A pile's items go into another pile: the pile itself is no more.</summary>
    void Dissolve(Pile p) { foreach (var i in p.Items.ToList()) if (i.Pile == p) _desk.Free(i, i.At, i.Turn); }

    void MoveInto(string folder, List<Item> items)
    {
        // Put down where they are first: the move can be called off, and then they simply lie there.
        var files = items.Where(i => i.Real && i.Id != folder).Select(i => i.Id).ToList();
        if (files.Count > 0) Shell.FileOp(Shell.Move, files, folder, Handle);
        ScanSoon();
    }

    /// <summary>Over another program's window the drag becomes an ordinary one, and the program gets the files.</summary>
    bool DragOut()
    {
        if (_script is not null || _draggingOut) return false;
        var screen = PointToScreen(new Point((int)_mouse.X, (int)_mouse.Y));
        if (Shell.WindowFromPoint(new POINT(screen.X, screen.Y)) == Handle) return false;
        var ids = _held.SelectMany(h => h.Thing is Pile p ? p.Items : [(Item)h.Thing]).Where(i => i.IsFile).Select(i => i.Id).ToList();
        if (ids.Count == 0) return false;
        _draggingOut = true;
        string before = _undo.Count > 0 ? _undo[^1] : _desk.Capture();
        Release(false);
        _desk.Restore(before);          // they fly back to where they were taken from
        Capture = false;
        try { Shell.Drag(ids, Handle); }
        finally { _draggingOut = false; }
        ScanSoon();
        return true;
    }

    // ---------- dropped in from elsewhere ----------

    protected override void OnDragEnter(DragEventArgs e) { base.OnDragEnter(e); OnDragOver(e); }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        _mouse = P(PointToClient(new Point(e.X, e.Y)));
        var over = _desk.Pick(_mouse);
        _desk.Hovered = over is { Kind: Kind.Folder, Pile: null } ? over : over?.Pile;
        bool files = e.Data!.GetDataPresent(DataFormats.FileDrop);
        e.Effect = _draggingOut ? e.AllowedEffect & DragDropEffects.Move
            : files ? (e.KeyState & 8) != 0 || !e.AllowedEffect.HasFlag(DragDropEffects.Move) || !SameDrive(e.Data) ? e.AllowedEffect & DragDropEffects.Copy : DragDropEffects.Move
            : e.Data.GetDataPresent(DataFormats.UnicodeText) ? e.AllowedEffect & DragDropEffects.Copy : DragDropEffects.None;
        Wake();
    }

    bool SameDrive(IDataObject data) => data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } f && string.Equals(Path.GetPathRoot(f[0]), Path.GetPathRoot(_home), StringComparison.OrdinalIgnoreCase);

    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); _desk.Hovered = null; Wake(); }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        var onto = _desk.Hovered;
        _desk.Hovered = null;
        var at = _desk.Physics.Inside(_desk.OnFloor(_mouse, 0.2f), new(_desk.Unit / 2));
        Wake();
        if (e.Data!.GetData(DataFormats.FileDrop) is string[] files)
        {
            if (_draggingOut)
            {
                // our own, come back: only moved in the room. "None" keeps the shell from moving any file.
                e.Effect = DragDropEffects.None;
                foreach (string f in files) if (_desk.All.TryGetValue(f, out var i) && i.Pile is null) _desk.Free(i, at, Quaternion.Identity, fly: true);
                return;
            }
            string to = onto is Item { Kind: Kind.Folder } folder ? folder.Id : onto is Pile { Folder: { } f2 } ? f2 : _home;
            if (to == _home) Expect(files, at);
            uint how = e.Effect == DragDropEffects.Move ? Shell.Move : Shell.Copy;
            e.Effect = DragDropEffects.Copy;        // the files are moved here, not by the program they came from
            BeginInvoke(() => { Shell.FileOp(how, files.Where(x => Path.GetDirectoryName(x) != to), to, Handle); ScanSoon(); });
        }
        else if (e.Data.GetData(DataFormats.UnicodeText) is string text) NewNote(at, text.Trim());
    }

    // ---------- the lasso ----------

    /// <summary>A loop drawn round things, or, when the line encloses next to nothing, the rectangle between its ends.</summary>
    Vector2[] LassoShape()
    {
        float area = 0, l = float.MaxValue, t = l, r = float.MinValue, b = r;
        for (int i = 0; i < _lasso.Count; i++)
        {
            Vector2 p = _lasso[i], q = _lasso[(i + 1) % _lasso.Count];
            area += p.X * q.Y - q.X * p.Y;
            (l, t, r, b) = (MathF.Min(l, p.X), MathF.Min(t, p.Y), MathF.Max(r, p.X), MathF.Max(b, p.Y));
        }
        return MathF.Abs(area) / 2 < (r - l) * (b - t) * 0.22f ? [new(l, t), new(r, t), new(r, b), new(l, b)] : [.. _lasso];
    }

    static bool In(Vector2[] shape, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = shape.Length - 1; i < shape.Length; j = i++)
            if (shape[i].Y > p.Y != shape[j].Y > p.Y && p.X < (shape[j].X - shape[i].X) * (p.Y - shape[i].Y) / (shape[j].Y - shape[i].Y) + shape[i].X) inside = !inside;
        return inside;
    }

    void EndLasso()
    {
        var shape = LassoShape();
        foreach (var s in _desk.Loose) if (In(shape, _desk.OnScreen(s is Item i ? i.At : s.Is))) s.Selected = true;
        _lasso.Clear();
        int n = Chosen.Count(i => i.Pile is null);
        if (n > 1) Say($"{n} selected. Press P to stack them, or right-click for more", 4);
    }

    // ---------- the keyboard ----------

    void Typed(char c)
    {
        if (_help || _menu is not null || char.IsControl(c) || c == ' ' && _desk.Search.Length == 0) return;
        if (_letter) { _letter = false; return; }
        _desk.Search += c;
        Found();
    }

    bool _letter;       // the key just handled is not also the start of a search

    void Found()
    {
        Wake();
        // what matches hops, once per letter
        if (_desk.Search.Length > 0) foreach (var s in _desk.Loose) if (s is Item { Pinned: false } i && _desk.Matches(i) && !_desk.Calm) _desk.Physics.Push(s, new(0, 9, 0));
    }

    void Key(Keys key)
    {
        Wake();
        bool ctrl = Mods.HasFlag(Keys.Control), shift = Mods.HasFlag(Keys.Shift);
        _letter = false;
        if (_help) { _help = false; _letter = true; return; }
        if (key == Keys.Escape)
        {
            if (_menu is not null) NoMenu();
            else if (_drag != Drag.None) { bool put = _drag == Drag.Things; Release(false); _lasso.Clear(); if (put) Undo(); }
            else if (_desk.Search.Length > 0) _desk.Search = "";
            else if (_desk.Front is not null) _desk.CloseFront();
            else if (_desk.Zoomed) _desk.ResetCamera();
            else Select(null);
            return;
        }
        if (_menu is not null) { MenuKey(key); return; }
        bool searching = _desk.Search.Length > 0;
        switch (key)
        {
            case Keys.Back when searching: _desk.Search = _desk.Search[..^1]; Found(); break;
            case Keys.Enter when searching:
                var hits = _desk.Items.Where(i => !i.Away && _desk.Matches(i)).ToList();
                _desk.Search = "";
                if (hits.Count == 1) Open(hits[0]);
                else if (hits.Count > 1) { Select(null); foreach (var i in hits) if (i.Pile is null) i.Selected = true; }
                break;
            case Keys.Enter: foreach (var i in Chosen.ToList()) Open(i); if (ChosenPiles.FirstOrDefault() is { } first) _desk.Open(first); break;
            case Keys.Space when !searching: Do("Look"); break;
            case Keys.Delete: Recycle(ChosenAll(), shift); break;
            case Keys.F1: _help = true; break;
            case Keys.Oemcomma when ctrl: ShowSettings(); break;
            case Keys.F2: Do("Rename"); break;
            case Keys.F5: Scan(false); break;
            case Keys.Apps: OpenMenu(Chosen.FirstOrDefault() is { } c ? _desk.OnScreen(c.At) : _mouse, Chosen.FirstOrDefault() is { } x ? Whole(x) : ChosenPiles.FirstOrDefault()); break;
            case Keys.Left or Keys.Right or Keys.Up or Keys.Down:
                if (_desk.Front?.Big is { } big) Next(big, key is Keys.Right or Keys.Down ? 1 : -1);
                else Step(key);
                break;
            case Keys.P when !ctrl && !searching && Chosen.Count(i => i.Pile is null) > 1: _letter = true; Do("Make pile"); break;
            case Keys.A when ctrl: foreach (var s in _desk.Loose) s.Selected = true; break;
            case Keys.F when ctrl: Say("Just type: what matches lights up", 3); break;
            case Keys.Z when ctrl: if (shift) Redo(); else Undo(); break;
            case Keys.Y when ctrl: Redo(); break;
            case Keys.G when ctrl: Grow(1.25f); break;
            case Keys.S when ctrl: Grow(0.8f); break;
            case Keys.R when ctrl: Grow(0); break;
            case Keys.T when ctrl: Do("By type"); break;
            case Keys.N when ctrl && shift: Do("Folder"); break;
            case Keys.N when ctrl: Do("Note"); break;
            case Keys.W when ctrl: foreach (var p in ChosenPiles.ToList()) if (p.Folder is null) { Remember(); _desk.Break(p); } else Collapse(p); break;
            case Keys.D5 or Keys.D6 when ctrl: _desk.TopView = key == Keys.D5; break;
            case Keys.C or Keys.X when ctrl: CopyFiles(key == Keys.X); break;
            case Keys.V when ctrl: Paste(); break;
        }
    }

    /// <summary>The arrow keys go to the nearest thing that way.</summary>
    void Step(Keys key)
    {
        var way = key switch { Keys.Left => new Vector2(-1, 0), Keys.Right => new(1, 0), Keys.Up => new(0, -1), _ => new(0, 1) };
        var among = _desk.Front is { } f ? f.Items.Cast<Solid>() : _desk.Loose;
        Vector2 At(Solid s) => _desk.OnScreen(s is Item i ? i.At : s.Is);
        var now = among.FirstOrDefault(s => s.Selected);
        if (now is null) { Select(among.OrderBy(s => At(s).X + At(s).Y).FirstOrDefault()); return; }
        var from = At(now);
        var next = among.Where(s => s != now && Vector2.Dot(At(s) - from, way) > 4)
            .MinBy(s => { var d = At(s) - from; float ahead = Vector2.Dot(d, way); return ahead + 2.2f * (d - way * ahead).Length(); });
        if (next is not null) Select(next);
    }

    /// <summary>Looking closely at one thing, on to the next of its pile, or the next picture lying about.</summary>
    void Next(Item now, int by)
    {
        var all = _desk.Front!.Pile is not null ? _desk.Front.Items : [.. _desk.Items.Where(i => i.Photo && i.Pile is null && i.Kind != Kind.Frame).OrderBy(i => i.Name)];
        int at = all.IndexOf(now);
        if (all.Count < 2) return;
        var next = all[((at < 0 ? 0 : at + by) + all.Count) % all.Count];
        Select(next);
        _desk.Look(next);
        now.Flying = true;
    }

    // ---------- what can be done ----------

    readonly List<string> _undo = [], _redo = [];

    void Remember()
    {
        _sized = null;
        _undo.Add(_desk.Capture());
        if (_undo.Count > 40) _undo.RemoveAt(0);
        _redo.Clear();
    }

    void Undo() => Back(_undo, _redo, "Nothing to undo");
    void Redo() => Back(_redo, _undo, "Nothing to redo");

    void Back(List<string> from, List<string> to, string nothing)
    {
        if (from.Count == 0) { Say(nothing); return; }
        to.Add(_desk.Capture());
        _desk.Restore(from[^1]);
        from.RemoveAt(from.Count - 1);
        Wake();
    }

    void Open(Item i)
    {
        if (i.Pile is { Fanned: false } pile && _desk.Front is null) { _desk.Open(pile); return; }
        if (i.Kind == Kind.Note) { EditNote(i); return; }
        if (i.Kind == Kind.Frame) { _desk.Look(i); return; }
        if (i.Kind == Kind.Widget) { OpenWidget(i); return; }
        if (i.Body is not null && !_desk.Calm) _desk.Physics.Push(i, new(0, 13, 0), new(0, 0.6f, 0));
        if (_script is null) Shell.Open(i.Id);
    }

    List<Item> ChosenAll() => [.. Chosen.Concat(ChosenPiles.SelectMany(p => p.Items)).Distinct()];

    void Recycle(List<Item> items, bool forGood)
    {
        var mine = items.Where(i => !i.IsFile).ToList();
        if (mine.Count > 0) { Remember(); foreach (var i in mine) _desk.Forget(i); Say("Deleted. Ctrl+Z brings it back"); }
        var files = items.Where(i => i.Real).Select(i => i.Id).ToList();
        if (files.Count == 0) return;
        Shell.FileOp(Shell.Delete, files, null, Handle, forGood, ask: _script is null);
        ScanSoon();
        if (_desk.All.TryGetValue(Shell.RecycleBin, out var bin)) _desk.LoadPicture(bin);      // it may no longer be empty
    }

    void Grow(float by)
    {
        Remember();
        foreach (var i in ChosenAll())
        {
            i.Scale = by == 0 ? 1 : Math.Clamp(i.Scale * by, 0.5f, 7);
            i.Flying = true;
        }
        foreach (var i in Chosen.Where(i => i.Pile is null)) _desk.Rebuild(i);
        foreach (var p in ChosenPiles.ToList()) if (p.Items.Count > 0) _desk.Rebuild(p.Items[0]);
    }

    /// <summary>Lays things out in rows, left to right and top to bottom, by name.</summary>
    void Tidy(List<Item> items, bool here)
    {
        items = [.. items.Where(i => i.Pile is null && !i.Away && !i.Pinned && i.Kind != Kind.Widget).OrderBy(i => i.Kind != Kind.Folder).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)];
        if (items.Count == 0) return;
        var room = _desk.Physics.Room;
        float size = items.Max(i => MathF.Max(_desk.Half(i, i.Scale).X, _desk.Half(i, i.Scale).Z)) * 2;
        float cell = MathF.Max(size * 1.18f, _desk.Unit * 1.6f);
        int across = here ? (int)MathF.Ceiling(MathF.Sqrt(items.Count * 1.4f)) : Math.Max(1, (int)((room.X * 2 - 1) / cell));
        int rows = (items.Count + across - 1) / across;
        // the widgets stay where they are, and the rows go round them
        var widgets = here ? [] : _desk.Items.Where(i => i.Kind == Kind.Widget && !i.Pinned && i.Body is not null).ToList();
        var spots = Spots(rows);
        for (int more = rows; spots.Count < items.Count && more < rows * 4; more++) spots = Spots(more);
        if (spots.Count < items.Count) { widgets = []; spots = Spots(rows); }
        for (int n = 0; n < items.Count; n++) _desk.Free(items[n], spots[n], Quaternion.Identity, fly: true);

        List<Vector3> Spots(int rows)
        {
            float deep = MathF.Min(cell * 1.12f, (room.Y * 2 - 1) / rows);
            var start = here ? items.Aggregate(Vector3.Zero, (s, i) => s + i.At) / items.Count - new Vector3((across - 1) / 2f * cell, 0, (rows - 1) / 2f * deep) : new Vector3(-room.X + 0.5f + cell / 2, 0, -room.Y + 0.4f + deep / 2);
            start.X = Math.Clamp(start.X, -room.X + cell / 2, MathF.Max(-room.X + cell / 2, room.X - cell * (across - 0.5f)));
            start.Z = Math.Clamp(start.Z, -room.Y + deep / 2, MathF.Max(-room.Y + deep / 2, room.Y - deep * (rows - 0.5f)));
            return [.. Enumerable.Range(0, across * rows).Select(n => start + new Vector3(n % across * cell, 0.1f, n / across * deep))
                .Where(p => !widgets.Any(w => MathF.Abs(w.Is.X - p.X) < w.BodyHalf.X + size / 2 && MathF.Abs(w.Is.Z - p.Z) < w.BodyHalf.Z + size / 2))];
        }
    }

    static string TypeOf(Item i) => i.Kind == Kind.Folder ? "Folders" : Path.GetExtension(i.Id).ToLowerInvariant() switch
    {
        ".lnk" or ".exe" or ".appref-ms" or ".msi" => "Apps",
        ".url" => "Links",
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".heic" or ".svg" or ".tif" or ".tiff" or ".psd" or ".ico" => "Pictures",
        ".mp4" or ".mkv" or ".mov" or ".avi" or ".webm" or ".wmv" => "Videos",
        ".mp3" or ".flac" or ".wav" or ".m4a" or ".ogg" or ".opus" => "Music",
        ".zip" or ".7z" or ".rar" or ".gz" or ".tar" or ".iso" => "Archives",
        ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" or ".md" or ".csv" or ".rtf" or ".odt" or ".log" or ".json" or ".html" => "Documents",
        _ => "Other",
    };

    static string AgeOf(Item i) => (DateTime.Now.Date - (i.Kind == Kind.Folder ? Directory.GetLastWriteTime(i.Id) : File.GetLastWriteTime(i.Id)).Date).Days switch
    { <= 0 => "Today", < 7 => "This week", < 31 => "This month", < 365 => "This year", _ => "Older" };

    void PileBy(Func<Item, string> key)
    {
        Remember();
        var from = Chosen.Any(i => i.Pile is null) ? Chosen : _desk.Items;
        var groups = from.Where(i => i.Real && !i.Away && i.Source == "" && (i.Pile is null || i.Pile.Folder is null)).GroupBy(key).Where(g => g.Count() > 1).OrderByDescending(g => g.Count()).ToList();
        if (groups.Count == 0) { Say("Nothing to stack: every item is one of a kind"); return; }
        var room = _desk.Physics.Room;
        float gap = MathF.Min(_desk.Unit * 2.6f, (room.X * 2 - 2) / groups.Count);
        for (int n = 0; n < groups.Count; n++)
            _desk.MakePile([.. groups[n]], groups[n].Key, new((n - (groups.Count - 1) / 2f) * gap, 0.5f, 0));
        Say("Ctrl+Z puts everything back");
    }

    void SortPile(Pile pile, string by)
    {
        Remember();
        IEnumerable<Item> sorted = by switch
        {
            "Size" => pile.Items.OrderBy(i => i is { Real: true, Kind: Kind.File } ? new FileInfo(i.Id) is { Exists: true } f ? f.Length : 0 : 0),
            "Date" => pile.Items.OrderBy(i => i.Real ? File.GetLastWriteTime(i.Id) : default),
            _ => pile.Items.OrderByDescending(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        var list = sorted.ToList();
        _desk.Sort(pile, list);
    }

    void NewNote(Vector3 at, string text = "")
    {
        Remember();
        var i = _desk.Create("note:" + Guid.NewGuid().ToString("N"), "", Kind.Note);
        i.Text = text;
        i.Colour = _desk.Items.Count(x => x.Kind == Kind.Note) % Desk.NoteColours.Length;
        i.At = at with { Y = 4 };
        _desk.LoadPicture(i);
        _desk.Free(i, at with { Y = 0.2f }, Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.05f), fly: true);
        Select(i);
        if (text.Length == 0 && _script is null) EditNote(i);
    }

    void EditNote(Item i)
    {
        var at = _desk.OnScreen(i.Body is not null ? i.Is : i.Pinned ? i.PinAt : i.At);
        int w = (int)(300 * _dpi), h = (int)(190 * _dpi);
        Ask(new Rectangle((int)at.X - w / 2, (int)at.Y - h / 2, w, h), i.Text, true, Desk.NoteColours[i.Colour], text =>
        {
            Remember();
            i.Text = text;
            _desk.PaintNote(i);
        });
    }

    void CopyFiles(bool cut)
    {
        var files = new System.Collections.Specialized.StringCollection();
        foreach (var i in ChosenAll()) if (i.Real) files.Add(i.Id);
        if (files.Count == 0) return;
        var data = new DataObject();
        data.SetFileDropList(files);
        data.SetData("Preferred DropEffect", new MemoryStream([(byte)(cut ? 2 : 5), 0, 0, 0]));
        Clipboard.SetDataObject(data, true);
        Say(cut ? $"{files.Count} cut" : $"{files.Count} copied");
    }

    void Paste()
    {
        var at = _desk.Physics.Inside(_desk.OnFloor(_mouse, 0.2f), new(_desk.Unit / 2));
        if (Clipboard.ContainsFileDropList())
        {
            var files = Clipboard.GetFileDropList().Cast<string>().ToList();
            bool cut = Clipboard.TryGetData("Preferred DropEffect", out MemoryStream? s) && (s.ReadByte() & 2) != 0;
            Expect(files, at);
            // a copy into its own folder gets a new name ("- Copy"), as in Explorer
            Shell.FileOp(cut ? Shell.Move : Shell.Copy, files, _home, Handle);
            ScanSoon();
        }
        else if (Clipboard.ContainsText()) NewNote(at, Clipboard.GetText().Trim());
    }

    /// <summary>Does what a menu entry says, to what is selected.</summary>
    void Do(string what)
    {
        Wake();
        _sayLeft = 0;
        var item = Chosen.FirstOrDefault();
        var pile = ChosenPiles.FirstOrDefault() ?? item?.Pile;
        var floor = _desk.Physics.Inside(_desk.OnFloor(_menuAt ?? _mouse, 0.2f), new(_desk.Unit / 2));
        if (pile is null && what is ("Spread" or "Fan out" or "Fan in" or "Break" or "Close pile" or "To folder" or "Name" or "Size" or "Date")) return;
        switch (what)
        {
            case "Open": foreach (var i in Chosen.Take(12).ToList()) Open(i); break;
            case "Look": case "Preview":
                if (_desk.Front is { Big: not null }) _desk.CloseFront();
                else if (item is not null) _desk.Look(item);
                else if (ChosenPiles.Any()) _desk.Open(pile!);
                break;
            case "Rename":
                if (ChosenPiles.Any()) NamePile(pile!);
                else if (item is { Real: true }) RenameFile(item);
                break;
            case "Delete": Recycle(ChosenAll(), false); break;
            case "Bigger": Grow(1.25f); break;
            case "Smaller": Grow(0.8f); break;
            case "Normal size":
                foreach (var s in _desk.Loose) s.Selected = s is Pile or Item { IsFile: true };
                Grow(0);
                Select(null);
                break;
            case "Make pile": Remember(); foreach (var p in ChosenPiles.ToList()) if (p.Folder is null) { foreach (var i in p.Items) i.Selected = true; } _desk.MakePile(Chosen.Where(i => i.Stacks && i.Source == "").ToList(), ""); break;
            case "Tidy": Remember(); Tidy([.. Chosen], true); break;
            case "Tidy up": Remember(); Tidy([.. _desk.Items], false); break;
            case "Spread": _desk.Open(pile!); break;
            case "Fan out": case "Fan in": Fan(pile!, !pile!.Fanned); break;
            case "Break": Remember(); _desk.Break(pile!); break;
            case "Close pile": Collapse(pile!); break;
            case "To folder": ToFolder(pile!); break;
            case "As a pile": if (item is not null) Expand(item); break;
            case "Name": case "Size": case "Date": SortPile(pile!, what); break;
            case "By type": PileBy(TypeOf); break;
            case "By date": PileBy(AgeOf); break;
            case "Folder": NewFolder(floor); break;
            case "Note": NewNote(floor); break;
            case "Photo frame": NewFrame(floor); break;
            case "Undo": Undo(); break;
            case "From above": case "At an angle": _desk.TopView = !_desk.TopView; break;
            case "Wallpaper": _desk.Walls = _settings.WallPicture is null ? 0 : 3; break;
            case "Dark": _desk.Walls = 1; break;
            case "Light": _desk.Walls = 2; break;
            case "Help": _help = true; break;
            case "Settings": ShowSettings(); break;
            case "Pin colour": if (item is { Kind: Kind.Note }) { Remember(); item.Colour = (item.Colour + 1) % Desk.NoteColours.Length; _desk.PaintNote(item); } break;
            case "More": WindowsMenu(); break;
            default:
                if (_desk.Widgets.Of(what) is null) throw new InvalidOperationException("no such command: " + what);
                NewWidget(what, floor);
                break;
        }
    }

    void WindowsMenu()
    {
        var at = PointToScreen(new Point((int)(_menuAt ?? _mouse).X, (int)(_menuAt ?? _mouse).Y));
        var chosen = ChosenAll().Where(i => i.IsFile).ToList();
        if (chosen.Count == 0)
        {
            // New > Text Document and the like: the file appears where the menu was opened
            (_expectAny, _expectUntil) = (_desk.OnFloor(_menuAt ?? _mouse, 0.2f), Environment.TickCount64 + 20_000);
            Shell.Menu([], _home, Handle, new(at.X, at.Y));
        }
        else if (Shell.Menu([.. chosen.Select(i => i.Id)], null, Handle, new(at.X, at.Y)) == "rename") Do("Rename");
        ScanSoon();
    }

    void NamePile(Pile pile)
    {
        if (pile.Folder is not null) { Say("Close the pile to rename its folder"); return; }
        Ask(Under(pile.Is, pile.BodyHalf.Z), pile.Name, false, null, name => { Remember(); pile.Name = name.Trim(); });
    }

    Rectangle Under(Vector3 at, float half)
    {
        var p = _desk.OnScreen(at + new Vector3(0, 0, half));
        int w = (int)(210 * _dpi), h = (int)(30 * _dpi);
        return new((int)p.X - w / 2, (int)p.Y + 2, w, h);
    }

    void RenameFile(Item i)
    {
        string file = Path.GetFileName(i.Id), extension = i.Kind == Kind.Folder || i.Name == file ? "" : Path.GetExtension(file);
        Ask(Under(i.At, _desk.Half(i, i.Size).Z), i.Name, false, null, name =>
        {
            name = name.Trim();
            if (name.Length == 0 || name == i.Name) return;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { Say("A name can't contain \\ / : * ? \" < > |"); return; }
            string to = Path.Combine(Path.GetDirectoryName(i.Id)!, name + extension), from = i.Id;
            if (Shell.FileOp(Shell.Rename, [from], to, Handle)) _desk.Renamed(from, to);
            Wake();
        });
    }

    string FreeName(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        for (int n = 2; Directory.Exists(path) || File.Exists(path); n++) path = Path.Combine(folder, $"{name} ({n})");
        return path;
    }

    void NewFolder(Vector3 at)
    {
        string path = FreeName(_home, "New folder");
        Expect([path], at);
        try { Directory.CreateDirectory(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say(ex.Message); }
    }

    void ToFolder(Pile pile) => Ask(Under(pile.Is, pile.BodyHalf.Z), pile.Name.Length > 0 ? pile.Name : "New folder", false, null, name =>
    {
        name = name.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { Say("A folder can't have that name"); return; }
        string path = FreeName(_home, name);
        var files = pile.Items.Where(i => i.Real).Select(i => i.Id).ToList();
        Expect([path], pile.Is);
        try { Directory.CreateDirectory(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say(ex.Message); return; }
        Shell.FileOp(Shell.Move, files, path, Handle);
        ScanSoon();
    });

    void NewFrame(Vector3 at, string? folder = null)
    {
        if (folder is null)
        {
            using var pick = new FolderBrowserDialog { InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Description = "Whose pictures should the frame show?", UseDescriptionForTitle = true };
            if (pick.ShowDialog(this) != DialogResult.OK) return;
            folder = pick.SelectedPath;
        }
        Remember();
        var i = _desk.Create("frame:" + Guid.NewGuid().ToString("N"), Path.GetFileName(folder), Kind.Frame);
        i.Folder = folder;
        i.Shape = new(1, 0.7f);
        i.At = new(at.X, 6, -_desk.Physics.Room.Y + 2);
        _desk.Pin(i, new(at.X, 4.2f, -_desk.Physics.Room.Y), Vector3.UnitZ);
        _desk.LoadPicture(i);
    }

    /// <summary>A small text box over the room; Enter or a click elsewhere takes what is written, Esc leaves things as they were.</summary>
    void Ask(Rectangle where, string text, bool lines, Vector3? paper, Action<string> done, bool secret = false)
    {
        var box = new TextBox
        {
            Text = text, Multiline = lines, Dock = DockStyle.Fill, BorderStyle = System.Windows.Forms.BorderStyle.None,
            Font = new Font(lines ? "Segoe Print" : "Segoe UI", lines ? 13 : 10.5f), AccessibleName = lines ? "Note" : secret ? "Key" : "Name", UseSystemPasswordChar = secret,
            BackColor = paper is { } c ? System.Drawing.Color.FromArgb((int)(c.X * 255), (int)(c.Y * 255), (int)(c.Z * 255)) : System.Drawing.Color.White,
            ForeColor = System.Drawing.Color.FromArgb(28, 26, 20),
        };
        var form = new Form
        {
            FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Padding = new Padding((int)(7 * _dpi)),
            BackColor = box.BackColor, AutoScaleMode = AutoScaleMode.None, MinimumSize = new System.Drawing.Size(40, 20),
        };
        form.Controls.Add(box);
        var area = Screen.FromControl(this).WorkingArea;
        var r = RectangleToScreen(where);
        form.Bounds = new(Math.Clamp(r.X, area.Left, area.Right - r.Width), Math.Clamp(r.Y, area.Top, area.Bottom - r.Height), r.Width, r.Height);
        bool over = false;
        void End(bool take) { if (over) return; over = true; string text = box.Text; form.Close(); if (take) done(text); Wake(); }     // closed, the box has only the text it came with
        box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; End(false); }
            if (e.KeyCode == Keys.Enter && (!lines || e.Control)) { e.SuppressKeyPress = true; End(true); }
        };
        form.Deactivate += (_, _) => End(true);
        form.Show(this);
        if (_script is not null) { box.Text = _answer ?? text; End(true); return; }
        box.SelectAll();
        form.Activate();
    }

    string? _answer = null;

    // ---------- the round menu ----------

    sealed record Entry(string Label, string Glyph, string Does, Entry[]? More = null);

    sealed class RoundMenu { public required Entry[] Entries; public Vector2 At; public int Over = -1; public float Shown; public Vector2 Opened; public bool Moved; public required Entry[] Root; }
    RoundMenu? _menu;
    Vector2? _menuAt;

    static readonly Entry
        OpenIt = new("Open", "\uE8E5", "Open"), LookAt = new("Preview", "\uE890", "Look"), RenameIt = new("Rename", "\uE8AC", "Rename"), DeleteIt = new("Delete", "\uE74D", "Delete"),
        BiggerIt = new("Bigger", "\uE8A3", "Bigger"), SmallerIt = new("Smaller", "\uE71F", "Smaller"), More = new("More", "\uE712", "More"), PileIt = new("Pile", "\uE8B9", "Make pile");

    Entry[] EntriesFor(Solid? thing)
    {
        if (thing is Pile p)
            return p.Folder is not null
                ? [new("Spread", "\uF0E2", "Spread"), new(p.Fanned ? "Fan in" : "Fan out", "\uE8C6", "Fan out"), Sort, new("Put away", "\uE8BB", "Close pile"), BiggerIt, SmallerIt]
                : [new("Spread", "\uF0E2", "Spread"), new(p.Fanned ? "Fan in" : "Fan out", "\uE8C6", "Fan out"), Sort, new("Break", "\uE8E6", "Break"), new("To folder", "\uE8F4", "To folder"), RenameIt, DeleteIt, More];
        if (Chosen.Count() + ChosenPiles.Count() > 1) return [PileIt, new("Tidy", "\uF0E2", "Tidy"), BiggerIt, DeleteIt, SmallerIt, OpenIt, More];
        return thing switch
        {
            Item { Pile.Fanned: true } when _desk.Front is null => [OpenIt, LookAt, new("Fan in", "\uE8C6", "Fan in"), DeleteIt, More, RenameIt],
            Item { Kind: Kind.Note } => [new("Write", "\uE70F", "Open"), new("Colour", "\uE790", "Pin colour"), BiggerIt, DeleteIt, SmallerIt],
            Item { Kind: Kind.Frame } => [LookAt, BiggerIt, DeleteIt, SmallerIt],
            Item { Kind: Kind.Widget } w => [new(_desk.Widgets.Of(w.Name)!.Opens, "\uE70F", "Open"), LookAt, BiggerIt, DeleteIt, SmallerIt],
            Item { Kind: Kind.Folder } => [OpenIt, new("As a pile", "\uE8B9", "As a pile"), BiggerIt, DeleteIt, More, RenameIt, SmallerIt],
            Item => [OpenIt, LookAt, BiggerIt, DeleteIt, More, RenameIt, SmallerIt],
            _ => [new("New", "\uE710", "", [new("Folder", "\uE8F4", "Folder"), new("Note", "\uE70B", "Note"), new("Photo frame", "\uE8B9", "Photo frame")]),
                  new("Widgets", "\uF246", "", [.. WidgetArt.Groups.Select(g => new Entry(g.Name, g.Glyph, "", [.. _desk.Widgets.All.Where(w => w.Group == g.Name).Select(w => new Entry(w.Name, w.Glyph, w.Name))]))]),
                  new("Stack", "\uE81E", "", [new("By type", "\uE8FD", "By type"), new("By date", "\uE787", "By date"), new("Tidy up", "\uF0E2", "Tidy up"), new("Normal size", "\uE9A6", "Normal size")]),
                  new("Room", "\uE790", "", [new("Wallpaper", "\uE91B", "Wallpaper"), new("Dark", "\uE708", "Dark"), new("Light", "\uE706", "Light"), new(_desk.TopView ? "At an angle" : "From above", "\uE8B0", "From above")]),
                  More, new("Settings", "\uE713", "Settings"), new("Help", "\uE897", "Help"), new("Undo", "\uE7A7", "Undo")],
        };
    }

    static readonly Entry Sort = new("Sort", "\uE8CB", "", [new("Name", "\uE8D2", "Name"), new("Size", "\uE9D9", "Size"), new("Date", "\uE787", "Date")]);

    void Fan(Pile pile, bool on) { pile.Fanned = on; foreach (var i in pile.Items) i.Flying = true; _foldOver = null; Wake(); }

    Pile? _foldOver;            // the fan whose cross is under the pointer
    float FoldSize => 15 * _dpi;

    /// <summary>The cross at the end of a fanned-out pile, as the original had it: a click, and the pile is as it was.</summary>
    Vector2 FoldAt(Pile p)
    {
        var last = p.Items[^1];
        var at = _desk.OnScreen(last.At + new Vector3(_desk.Half(last, last.Size).X, 0, 0)) + new Vector2(FoldSize * 1.7f, 0);
        return Vector2.Clamp(at, new(FoldSize * 1.3f), new Vector2(_gpu.Width, _gpu.Height) - new Vector2(FoldSize * 1.3f));
    }
    IEnumerable<Pile> Fans => _desk.Front is null ? _desk.Piles.Where(p => p.Fanned && p.Items.Count > 0) : [];
    Pile? FoldHit(Vector2 at) => Fans.FirstOrDefault(p => Vector2.Distance(FoldAt(p), at) < FoldSize * 1.25f);

    /// <summary>The ring grows with what is on it, so that the names still have room.</summary>
    float Ring(int entries) => MathF.Max(1, entries / 8f) * _dpi;
    float Outer => 128 * Ring(_menu?.Entries.Length ?? 0);
    float Inner => 42 * Ring(_menu?.Entries.Length ?? 0);

    void OpenMenu(Vector2 at, Solid? thing)
    {
        _menuAt = at;
        var entries = EntriesFor(thing);
        _menu = new() { Entries = entries, Root = entries, Opened = at, At = at };
        OnTheScreen();
        _desk.Hovered = null;
    }

    /// <summary>Closed with nothing chosen: what comes next is about where the mouse is, not where the menu was.</summary>
    void NoMenu() => (_menu, _menuAt) = (null, null);

    void OnTheScreen()
    {
        float edge = Outer + 8 * _dpi;
        _menu!.At = new(Math.Clamp(_menu.At.X, edge, MathF.Max(edge, _gpu.Width - edge)), Math.Clamp(_menu.At.Y, edge, MathF.Max(edge, _gpu.Height - edge)));
    }

    int MenuHit(Vector2 p)
    {
        var d = p - _menu!.At;
        if (d.Length() < Inner) return -1;
        // the first entry is straight up, the others follow clockwise; a flick past the ring counts
        float turn = MathF.Atan2(d.X, -d.Y) / MathF.Tau * _menu.Entries.Length;
        return ((int)MathF.Round(turn) + _menu.Entries.Length) % _menu.Entries.Length;
    }

    void MenuMove(Vector2 p)
    {
        if (Vector2.Distance(p, _menu!.Opened) > 6 * _dpi) _menu.Moved = true;
        int over = _menu.Moved ? MenuHit(p) : -1;
        if (over != _menu.Over) { _menu.Over = over; Wake(); }
    }

    /// <summary>A click on the ring, or the right button let go over it: press, flick towards the entry, release.</summary>
    void MenuUp(Vector2 p, bool click)
    {
        if (!click && !_menu!.Moved) return;
        int hit = MenuHit(p);
        if (click && Vector2.Distance(p, _menu!.At) > Outer * 1.05f) { NoMenu(); return; }
        if (hit < 0) { if (_menu!.Entries != _menu.Root) SubMenu(_menu.Root); else if (click) NoMenu(); return; }
        Pick(_menu!.Entries[hit]);
    }

    void SubMenu(Entry[] entries) { _menu!.Entries = entries; (_menu.Over, _menu.Shown, _menu.Moved, _menu.Opened) = (-1, 0.75f, false, _mouse); OnTheScreen(); }

    void Pick(Entry e)
    {
        if (e.More is not null) { SubMenu(e.More); return; }
        _menu = null;
        Do(e.Does);
        _menuAt = null;
    }

    void MenuKey(Keys key)
    {
        int n = _menu!.Entries.Length;
        _letter = true;
        if (key is Keys.Right or Keys.Down or Keys.Tab) _menu.Over = (_menu.Over + 1) % n;
        if (key is Keys.Left or Keys.Up) _menu.Over = (_menu.Over + n * 2 - 1) % n;
        if (key is Keys.Enter or Keys.Space && _menu.Over >= 0) Pick(_menu.Entries[_menu.Over]);
        if (key == Keys.Back) SubMenu(_menu.Root);
    }

    // ---------- drawn flat, over the room ----------

    string _say = "";
    float _sayLeft, _sayShown;
    bool _help;
    float _helpShown;

    void Say(string text, float seconds = 2.6f) { (_say, _sayLeft) = (text, seconds); Wake(); }

    bool OverlayMoves(float dt)
    {
        _sayLeft = MathF.Max(0, _sayLeft - dt);
        float k = 1 - MathF.Exp(-14 * dt), say = _sayLeft > 0 ? 1 : 0, help = _help ? 1 : 0;
        _sayShown += (say - _sayShown) * k;
        _helpShown += (help - _helpShown) * k;
        if (_menu is { } m) m.Shown += (1 - m.Shown) * (1 - MathF.Exp(-26 * dt));
        return _sayLeft > 0 || _sayShown > 0.01f || MathF.Abs(help - _helpShown) > 0.005f || _menu is { Shown: < 0.998f };
    }

    static readonly Color4 Panel = new(0.075f, 0.082f, 0.098f, 0.94f), Line = new(1, 1, 1, 0.10f), White = new(1, 1, 1, 1), Soft = new(1, 1, 1, 0.66f);
    static readonly Color4 Blue = new(0.18f, 0.55f, 0.98f, 1);
    public static readonly string IconFont = FontFamily.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    ID2D1SolidColorBrush Ink(Color4 c, float alpha = 1) { _gpu.Ink.Color = new Color4(c.R, c.G, c.B, c.A * alpha); return _gpu.Ink; }

    void Write(ID2D1DeviceContext pen, string text, float size, float x, float y, float w, float h, Color4 colour, float alpha = 1, string family = "Segoe UI Variable Text", int weight = 400, Vortice.DirectWrite.TextAlignment align = Vortice.DirectWrite.TextAlignment.Center)
    {
        using var layout = _gpu.Layout(text, _gpu.Font(size, family, weight, align), w, h);
        layout.ParagraphAlignment = ParagraphAlignment.Center;
        pen.DrawTextLayout(new Vector2(x, y), layout, Ink(colour, alpha), DrawTextOptions.None);
    }

    void Pill(ID2D1DeviceContext pen, string text, float y, float alpha, string? glyph = null)
    {
        float size = 15 * _dpi, h = 42 * _dpi;
        using var measure = _gpu.Layout(text, _gpu.Font(size, "Segoe UI Variable Text"), 2000, h);
        float w = measure.Metrics.Width + 40 * _dpi + (glyph is null ? 0 : 26 * _dpi), x = (_gpu.Width - w) / 2;
        var shape = new RoundedRectangle(new RectF(x, y, w, h), h / 2, h / 2);
        pen.FillRoundedRectangle(shape, Ink(Panel, alpha));
        pen.DrawRoundedRectangle(shape, Ink(Line, alpha), 1);
        float left = x;
        if (glyph is not null) { Write(pen, glyph, size, x + 14 * _dpi, y, 24 * _dpi, h, Soft, alpha, IconFont); left += 26 * _dpi; }
        Write(pen, text, size, left, y, w - (left - x), h, White, alpha);
    }

    void DrawOverlay(ID2D1DeviceContext pen)
    {
        if (_lasso.Count > 2)
        {
            var shape = LassoShape();
            using var path = _gpu.Shapes.CreatePathGeometry();
            using (var sink = path.Open())
            {
                sink.BeginFigure(shape[0], FigureBegin.Filled);
                sink.AddLines(shape[1..]);
                sink.EndFigure(FigureEnd.Closed);
                sink.Close();
            }
            pen.FillGeometry(path, Ink(Blue, 0.14f));
            pen.DrawGeometry(path, Ink(new(0.62f, 0.82f, 1, 0.95f)), 2 * _dpi);
        }

        foreach (var p in Fans)
        {
            var at = FoldAt(p);
            pen.FillEllipse(new Ellipse(at, FoldSize, FoldSize), Ink(p == _foldOver ? Blue : Panel));
            pen.DrawEllipse(new Ellipse(at, FoldSize, FoldSize), Ink(new(1, 1, 1, 0.45f)), 1.2f * _dpi);
            Write(pen, "\uE711", 12 * _dpi, at.X - FoldSize, at.Y - FoldSize, FoldSize * 2, FoldSize * 2, White, family: IconFont);
        }

        if (_desk.Search.Length > 0)
        {
            int n = _desk.Items.Count(i => !i.Away && _desk.Matches(i));
            Pill(pen, $"{_desk.Search}    {(n == 0 ? "no match" : n == 1 ? "1 match, Enter opens it" : $"{n} matches")}", 28 * _dpi, 1, "\uE721");
        }
        if (_desk.Front is { Pile: { } open, Big: null }) Write(pen, open.Name.Length > 0 ? open.Name : $"{open.Items.Count} items", 26 * _dpi, 0, 26 * _dpi, _gpu.Width, 44 * _dpi, White, _desk.Dim, "Segoe UI Variable Display", 600);
        if (_drag == Drag.Things)
        {
            string? hint = _wall is not null ? "Let go to pin it to the wall" : _makesPile ? "Let go to make a pile"
                : _target switch { Pile { Folder: not null } p => $"Move into {p.Name}", Pile p => p.Name.Length > 0 ? $"Add to {p.Name}" : "Add to the pile", Item { Id: Shell.RecycleBin } => "Move to the Recycle Bin", Item { Kind: Kind.Folder } f => $"Move into {f.Name}", _ => null };
            if (hint is not null) Pill(pen, hint, _gpu.Height - 130 * _dpi, 1);
        }
        else if (_sayShown > 0.01f) Pill(pen, _say, _gpu.Height - 130 * _dpi, _sayShown);

        if (_menu is { } menu) DrawMenu(pen, menu);
        if (_helpShown > 0.01f) DrawHelp(pen, _helpShown);
    }

    void DrawMenu(ID2D1DeviceContext pen, RoundMenu m)
    {
        float s = 0.82f + 0.18f * m.Shown, r = Outer * s, inner = Inner * s, middle = (r + inner) / 2, band = r - inner;
        int n = m.Entries.Length;
        for (int g = 6; g > 0; g--) pen.DrawEllipse(new Ellipse(m.At + new Vector2(0, 4 * _dpi), middle, middle), Ink(new(0, 0, 0, 0.045f), m.Shown), band + g * 5 * _dpi);
        pen.DrawEllipse(new Ellipse(m.At, middle, middle), Ink(Panel, m.Shown), band);
        if (m.Over >= 0)
        {
            using var arc = _gpu.Shapes.CreatePathGeometry();
            using (var sink = arc.Open())
            {
                float gap = 0.035f, a = MathF.Tau * (m.Over - 0.5f) / n + gap, b = MathF.Tau * (m.Over + 0.5f) / n - gap;
                sink.BeginFigure(m.At + new Vector2(MathF.Sin(a), -MathF.Cos(a)) * middle, FigureBegin.Hollow);
                for (int k = 1; k <= 24; k++) { float t = a + (b - a) * k / 24; sink.AddLine(m.At + new Vector2(MathF.Sin(t), -MathF.Cos(t)) * middle); }
                sink.EndFigure(FigureEnd.Open);
                sink.Close();
            }
            pen.DrawGeometry(arc, Ink(m.Entries[m.Over].Does == "Delete" ? new(0.86f, 0.25f, 0.27f, 1) : Blue, m.Shown), band - 8 * _dpi);
        }
        pen.DrawEllipse(new Ellipse(m.At, r, r), Ink(Line, m.Shown), 1);
        pen.DrawEllipse(new Ellipse(m.At, inner, inner), Ink(Line, m.Shown), 1);
        for (int i = 0; i < n; i++)
        {
            float a = MathF.Tau * i / n;
            var c = m.At + new Vector2(MathF.Sin(a), -MathF.Cos(a)) * (middle + 1 * _dpi);
            float w = 84 * _dpi;
            var colour = i == m.Over ? White : new Color4(1, 1, 1, 0.88f);
            Write(pen, m.Entries[i].Glyph, 20 * _dpi, c.X - w / 2, c.Y - 25 * _dpi, w, 28 * _dpi, colour, m.Shown, IconFont);
            Write(pen, m.Entries[i].Label, 11.5f * _dpi, c.X - w / 2, c.Y + 3 * _dpi, w, 20 * _dpi, colour, m.Shown);
        }
        Write(pen, m.Entries == m.Root ? "\uE711" : "\uE72B", 14 * _dpi, m.At.X - inner, m.At.Y - inner, inner * 2, inner * 2, new(1, 1, 1, 0.85f), m.Shown, IconFont);
    }

    static readonly (string, string)[] HelpLines =
    [
        ("Drag", "Pick things up, put them down, throw them"),
        ("Shift + drag", "Push things along the floor, into the others"),
        ("Drag to a wall", "Pin it there"),
        ("Draw round things", "Select them; P stacks them"),
        ("Double-click a pile", "Spread it out"),
        ("Wheel over a pile", "Leaf through it"),
        ("Wheel elsewhere", "Move closer, or back"),
        ("Right button", "The menu, widgets too: hold, flick towards an entry, let go"),
        ("Just type", "Find things by name"),
        ("Space", "Look closely at what is selected"),
        ("Ctrl + wheel", "Make it bigger or smaller"),
        ("Ctrl + Z", "Undo"),
    ];

    void DrawHelp(ID2D1DeviceContext pen, float shown)
    {
        pen.FillRectangle(new RectF(0, 0, _gpu.Width, _gpu.Height), Ink(new(0, 0, 0, 0.45f), shown));
        float w = 620 * _dpi, row = 33 * _dpi, h = HelpLines.Length * row + 126 * _dpi, x = (_gpu.Width - w) / 2, y = (_gpu.Height - h) / 2 + (1 - shown) * 18 * _dpi;
        var card = new RoundedRectangle(new RectF(x, y, w, h), 16 * _dpi, 16 * _dpi);
        pen.FillRoundedRectangle(card, Ink(Panel, shown));
        pen.DrawRoundedRectangle(card, Ink(Line, shown), 1);
        Write(pen, "Your desktop is a room now", 23 * _dpi, x + 34 * _dpi, y + 24 * _dpi, w - 68 * _dpi, 34 * _dpi, White, shown, "Segoe UI Variable Display", 600, Vortice.DirectWrite.TextAlignment.Leading);
        for (int i = 0; i < HelpLines.Length; i++)
        {
            float top = y + 70 * _dpi + i * row;
            Write(pen, HelpLines[i].Item1, 14 * _dpi, x + 34 * _dpi, top, 170 * _dpi, row, White, shown, weight: 600, align: Vortice.DirectWrite.TextAlignment.Leading);
            Write(pen, HelpLines[i].Item2, 14 * _dpi, x + 210 * _dpi, top, w - 240 * _dpi, row, Soft, shown, align: Vortice.DirectWrite.TextAlignment.Leading);
        }
        Write(pen, "Click to start. F1 shows this again.", 13 * _dpi, x + 34 * _dpi, y + h - 46 * _dpi, w - 68 * _dpi, 26 * _dpi, Soft, shown, align: Vortice.DirectWrite.TextAlignment.Leading);
    }
}
