using System.Numerics;
using System.Text.Json;
using Vortice.Mathematics;

namespace DeskLabs;

enum Kind { File, Folder, Note, Frame, Widget }

/// <summary>An icon, photo, page, note, photo frame or widget in the room.</summary>
sealed class Item : Solid
{
    public required string Id;
    public required string Name;
    public Kind Kind;
    /// <summary>The folder it is listed in; "" for the desktop itself and for things that are no files.</summary>
    public string Source = "";
    public float Scale = 1;

    public Tex? Picture, Label;
    public bool Whole;              // its name is written in full
    public bool Photo;
    /// <summary>Its picture's proportions, the longer side 1.</summary>
    public Vector2 Shape = Vector2.One;
    /// <summary>Big files are thicker, as in the original.</summary>
    public float Thickness = 1;

    public Pile? Pile;
    public bool Pinned;
    public Vector3 PinAt;
    public Quaternion PinQ = Quaternion.Identity;

    /// <summary>A folder shown as a pile: its icon is away while the pile is open.</summary>
    public bool Away;
    /// <summary>Deleted: shrinking out of sight.</summary>
    public bool Leaving;

    public string Text = "";
    public int Colour;
    public string Folder = "";
    public string[] Pictures = [];
    public int PictureAt;

    // a widget: Name says which, Text what was chosen for it (a place, a date, a list, minutes); the rest is gone when the room closes
    // ponytail: a running timer too; keep Until in the layout if one is ever missed over a restart
    public string Shown = "\0";
    /// <summary>A widget's moving parts: where each is now, and what each last showed and since when; and when it is drawn again to go on moving.</summary>
    public readonly Dictionary<string, float> Moves = [];
    public readonly Dictionary<string, (string Is, string Was, double At)> Turns = [];
    public double DrawnAt, NextAt = double.PositiveInfinity;
    /// <summary>The calendar's month, counted from this one.</summary>
    public int Page;
    public const int MostMinutes = 600;
    public int Minutes => int.TryParse(Text, out int m) ? Math.Clamp(m, 1, MostMinutes) : 25;
    /// <summary>When a running timer ends; what a stopped one has left, all of it when null.</summary>
    public DateTime? Until;
    public TimeSpan? Rest;
    /// <summary>A stopwatch: since when it runs, and what it had before that.</summary>
    public DateTime? Since;
    public TimeSpan Ran => (Rest ?? TimeSpan.Zero) + (Since is { } from ? DateTime.UtcNow - from : TimeSpan.Zero);
    public TimeSpan Left => Until is { } end ? end - DateTime.UtcNow : Rest ?? TimeSpan.FromMinutes(Minutes);
    /// <summary>The last answer from the internet (a Forecast, a Rate...), what went wrong since, and when it is asked again.</summary>
    public object? Answer;
    public string? Trouble;
    public long AskNext;
    public int Answers;

    // where it is drawn; flying there on a spring unless its body carries it
    public Vector3 At, Speed;
    public Quaternion Turn = Quaternion.Identity;
    public float Size, SizeSpeed, Fade, LabelAlpha;
    public bool Flying = true;
    /// <summary>It has somewhere to go: the way there is chosen at the next frame, together with all the others'.</summary>
    public bool Hops;
    public Hop? Hop;
    /// <summary>A place in the air to go by first.</summary>
    public Vector3? Via;
    /// <summary>Seconds until it follows the one before it.</summary>
    public float Wait;
    /// <summary>From it to where it will land, and how it will lie there: for what the hand has taken up (<see cref="Lift"/> 1).</summary>
    public Vector3 Cast;
    public Quaternion CastQ = Quaternion.Identity;
    public float Lift, CastFar;

    public bool IsFile => Kind is Kind.File or Kind.Folder;
    public bool Real => IsFile && !Id.StartsWith("::");
    /// <summary>Goes into piles. A photo frame or a widget would only be hidden there.</summary>
    public bool Stacks => Kind is not (Kind.Frame or Kind.Widget);
}

/// <summary>A way over what lies between: straight up, across at a height of its own, and down.</summary>
sealed class Hop
{
    public const float Long = 0.62f;
    public Vector3 From, To;
    public Quaternion FromQ;
    public float FromSize, Cruise, Wide, Thick, Time;
    /// <summary>How high it comes to lie when others, flying lower, come down on the same spot.</summary>
    public float Rest;
}

/// <summary>One card on its way from the bottom of a pile to its top or back: out at the side, along it, and in again.</summary>
sealed class Leafing
{
    public enum Stage { Rise, Out, Along, In }
    public required Item Card;
    public bool Up;
    public Stage At;
    public Vector3 Side;
    /// <summary>How far to the side it is clear of the others; and how high the pile is taken for it to pass over its neighbours.</summary>
    public float Clear, Lift;
}

/// <summary>A stack of items that moves as one body. The last is on top.</summary>
sealed class Pile : Solid
{
    public string Name = "";
    /// <summary>The folder whose files these are, for a folder opened as a pile.</summary>
    public string? Folder;
    public readonly List<Item> Items = [];
    public bool Fanned;
    public Leafing? Leafing;
    /// <summary>Notches of the wheel that came while a card was still on its way.</summary>
    public int Owed;
    public Tex? Label;
    public string LabelText = "";
}

// ---------- what is saved, and what Undo goes back to ----------

sealed record SavedItem(string Id, Kind Kind, string Name, float[] At, float[] Q, float Scale, bool Pinned, string? Text, int Colour, string? Folder);
sealed record SavedPile(string Name, string? Folder, float[] At, bool Fanned, string[] Items);
sealed class Saved
{
    public List<SavedItem> Items { get; set; } = [];
    public List<SavedPile> Piles { get; set; } = [];
    public int Walls { get; set; }
    public bool TopView { get; set; }
    public bool Welcomed { get; set; }
}

/// <summary>The room and everything in it: where things are, where they are going, and how they are seen.</summary>
sealed class Desk(Renderer gpu, Loader loader, float dpi)
{
    public readonly Physics Physics = new();
    public readonly WidgetArt Widgets = new(gpu);
    public readonly Dictionary<string, Item> All = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<Pile> Piles = [];
    readonly List<Item> _leaving = [];

    public IEnumerable<Item> Items => All.Values;
    /// <summary>What lies free in the room, on its own or as a pile.</summary>
    public IEnumerable<Solid> Loose => Items.Where(i => i.Pile is null && !i.Away).Cast<Solid>().Concat(Piles);

    /// <summary>The size of an icon at scale 1, in the room's units; the floor is 20 deep.</summary>
    public float Unit = 1.25f;
    public int Walls;
    public bool TopView;
    public bool Welcomed;
    public float Shade = 1;         // how strong the ambient occlusion is
    public bool Names = true;       // under every icon, or only where the pointer is
    public bool Calm;               // "Animation effects" off in Windows: things go straight to their place

    // ---------- the camera ----------

    const float Fov = 0.60f, Pitch = 1.02f;
    public Vector3 Eye { get; private set; }
    Vector3 _eyeAway;    // how far the wheel has taken the camera from its place
    Vector3 _awayGoal, _awaySpeed;
    float _top, _topSpeed, _foot = -1;
    public Matrix4x4 ViewProj { get; private set; } = Matrix4x4.Identity;
    Matrix4x4 _back = Matrix4x4.Identity;
    float _reach;
    Vector3 _forward, _up;

    /// <summary>Fits the room to the window; <paramref name="foot"/> is what the taskbar covers at the bottom, in pixels.</summary>
    public void Fit(int width, int height, int foot)
    {
        _foot = -1 + 2f * foot / height;
        var room = new Vector2(10f * width / (height - foot), 10);
        if (room == Physics.Room) return;
        Physics.SetRoom(room);
        foreach (var s in Loose.ToList())
            if (s.Body is not null) Physics.Place(s, s.Is, s.IsQ);
        foreach (var i in Items) if (i.Pinned) i.PinAt = OnWall(i.PinAt, i, i.PinQ);
    }

    void Camera(float dt)
    {
        Spring(ref _top, ref _topSpeed, TopView ? 1 : 0, 7, dt);
        Spring(ref _eyeAway, ref _awaySpeed, _awayGoal, 11, dt);
        (_forward, _up, var home, _reach) = Stand(_top);
        Eye = home + _eyeAway;
        var lens = Matrix4x4.CreatePerspectiveFieldOfView(Fov, (float)gpu.Width / gpu.Height, 1, 140);
        ViewProj = Matrix4x4.CreateLookAt(Eye, Eye + _forward, _up) * lens;
        Matrix4x4.Invert(ViewProj, out _back);
    }

    /// <summary>Where the camera stands, from its usual place (0) to above (1), and how far up the back wall it sees.</summary>
    (Vector3 Forward, Vector3 Up, Vector3 Home, float Reach) Stand(float above)
    {
        float pitch = Pitch + (MathF.PI / 2 - 0.0005f - Pitch) * above, aspect = (float)gpu.Width / gpu.Height, tan = MathF.Tan(Fov / 2);
        var forward = new Vector3(0, -MathF.Sin(pitch), -MathF.Cos(pitch));
        var up = new Vector3(0, MathF.Cos(pitch), -MathF.Sin(pitch));
        // The floor's near corners go to the bottom corners of the screen, above the taskbar.
        float far = Physics.Room.X / ((0.985f + 0.01f * above) * tan * aspect);
        var home = new Vector3(0, 0, Physics.Room.Y) - forward * far - up * (_foot * far * tan);
        // Where the top of the screen meets the back wall; from above that is the floor's edge.
        var top = forward + up * tan;
        return (forward, up, home, MathF.Max(0, home.Y - top.Y / top.Z * (home.Z + Physics.Room.Y)));
    }

    /// <summary>How much of the back wall is seen from the camera's usual place.</summary>
    public float SeenUp => Stand(0).Reach;

    public void Zoom(Vector2 at, float notches)
    {
        if (notches > 0)
        {
            var (from, along) = Ray(at);
            if (along.Y >= -0.01f) return;
            var floor = Physics.Inside(from - along * (from.Y / along.Y), Vector3.Zero);
            var goal = Vector3.Lerp(Eye - _eyeAway + _awayGoal, floor, 1 - MathF.Pow(0.82f, notches));
            if (goal.Y > 7) _awayGoal = goal - (Eye - _eyeAway);
        }
        else
        {
            _awayGoal *= MathF.Pow(0.62f, -notches);
            if (_awayGoal.Length() < 0.4f) _awayGoal = default;
        }
    }

    public void ResetCamera() => _awayGoal = default;
    public bool Zoomed => _awayGoal != default;

    public (Vector3 From, Vector3 Along) Ray(Vector2 pixel)
    {
        var p = Vector4.Transform(new Vector4(pixel.X / gpu.Width * 2 - 1, 1 - pixel.Y / gpu.Height * 2, 1, 1), _back);
        return (Eye, Vector3.Normalize(new Vector3(p.X, p.Y, p.Z) / p.W - Eye));
    }

    public Vector2 OnScreen(Vector3 p)
    {
        var c = Vector4.Transform(new Vector4(p, 1), ViewProj);
        return new((c.X / c.W * 0.5f + 0.5f) * gpu.Width, (0.5f - c.Y / c.W * 0.5f) * gpu.Height);
    }

    public Vector3 OnFloor(Vector2 pixel, float height)
    {
        var (from, along) = Ray(pixel);
        return along.Y > -0.02f ? from + along * 60 : from + along * ((height - from.Y) / along.Y);
    }

    /// <summary>The wall under a pixel, when the floor is not: where, and which way the wall faces.</summary>
    public (Vector3 At, Vector3 Facing)? Wall(Vector2 pixel)
    {
        var (from, along) = Ray(pixel);
        (Vector3, Vector3)? best = null;
        float nearest = along.Y < 0 ? -from.Y / along.Y : float.MaxValue;
        foreach (var n in new[] { new Vector3(0, 0, 1), new Vector3(1, 0, 0), new Vector3(-1, 0, 0) })
        {
            float d = n.Z != 0 ? Physics.Room.Y : Physics.Room.X, speed = Vector3.Dot(along, n);
            if (speed >= 0) continue;
            float t = -(Vector3.Dot(from, n) + d) / speed;
            if (t > 0 && t < nearest) (nearest, best) = (t, (from + along * t, n));
        }
        return best is { } b && b.Item1.Y > 0.5f ? best : null;
    }

    public static Quaternion Facing(Vector3 normal, Vector3 up)
    {
        Vector3 z = -up, x = Vector3.Cross(normal, z);
        return Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, normal.X, normal.Y, normal.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
    }

    public Vector3 OnWall(Vector3 p, Item i, Quaternion turn)
    {
        var half = Half(i, i.Scale);
        var n = Vector3.Transform(Vector3.UnitY, turn);
        var room = Physics.Room;
        float y = Math.Clamp(p.Y, half.Z, 14);
        return MathF.Abs(n.Z) > 0.5f ? new(Math.Clamp(p.X, -room.X + half.X, room.X - half.X), y, -room.Y + half.Y)
                                     : new(-MathF.Sign(n.X) * (room.X - half.Y), y, Math.Clamp(p.Z, -room.Y + half.X, room.Y - half.X));
    }

    // ---------- sizes ----------

    public Vector3 Half(Item i, float scale)
    {
        float u = Unit * scale * (i.Kind == Kind.Frame ? 3.2f : i.Kind == Kind.Note ? 1.7f : i.Kind == Kind.Widget ? Widgets.Of(i.Name)!.Size : i.Photo ? 1.35f : 1);
        float thick = i.Kind == Kind.Note ? 0.012f : i.Photo || i.Kind == Kind.Frame ? 0.022f : 0.05f;
        return new(i.Shape.X * u / 2, thick * i.Thickness * Unit * MathF.Sqrt(scale), i.Shape.Y * u / 2);
    }

    (Vector3 Half, float Step) PileShape(Pile p)
    {
        Vector3 max = default; float total = 0;
        foreach (var i in p.Items)
        {
            var h = Half(i, i.Scale);
            max = Vector3.Max(max, h);
            total += h.Y * 2;
        }
        float squeeze = MathF.Min(1, Unit * 2.2f / MathF.Max(total, 0.01f));      // a tall pile's sheets lie closer
        return (new(max.X, MathF.Max(0.04f, total * squeeze / 2), max.Z), squeeze);
    }

    /// <summary>The item's size, picture or place among the others changed: its body is made anew.</summary>
    public void Resize(float unit)
    {
        Unit = unit;
        foreach (var i in Items.ToList()) { Relabel(i, i.Whole); i.Flying = true; if (i.Pile is null) Rebuild(i); }
        foreach (var p in Piles.ToList()) Rebuild(p);
    }

    public void Rebuild(Item i)
    {
        if (i.Pile is { } p) { Rebuild(p); return; }
        if (i.Pinned) { i.PinAt = OnWall(i.PinAt, i, i.PinQ); return; }
        if (i.Body is null) return;
        bool held = i.Held, ghost = Physics.Ghost(i); var (goal, turn) = (i.Goal, i.GoalQ);
        Physics.Add(i, Half(i, i.Scale), i.Is, i.IsQ, Physics.Velocity(i));
        (i.Held, i.Goal, i.GoalQ) = (held, goal, turn);
        if (ghost) Physics.MakeGhost(i);
    }

    void Rebuild(Pile p)
    {
        var (half, _) = PileShape(p);
        bool held = p.Held, ghost = Physics.Ghost(p); var (goal, turn) = (p.Goal, p.GoalQ);
        Physics.Add(p, half, p.Is with { Y = p.Body is null ? p.Is.Y : p.Is.Y - p.BodyHalf.Y + half.Y }, p.IsQ, Physics.Velocity(p));
        (p.Held, p.Goal, p.GoalQ) = (held, goal, turn);
        if (ghost) Physics.MakeGhost(p);
    }

    /// <summary>Lets an item go free in the room, falling from where it is seen.</summary>
    public void Free(Item i, Vector3 at, Quaternion turn, Vector3 velocity = default, bool fly = false)
    {
        i.Pinned = false;
        if (i.Pile is { } p) TakeOut(p, i);
        Physics.Add(i, Half(i, i.Scale), at, turn, velocity);
        i.Flying = i.Hops = fly || Vector3.Distance(i.At, i.Is) > 0.05f;
        if (i.Hops && !Calm) Physics.MakeGhost(i);      // until its way is chosen
        (i.Hop, i.Via) = (null, null);
    }

    public void Pin(Item i, Vector3 at, Vector3 facing)
    {
        Physics.Remove(i);
        i.Pinned = true;
        i.PinQ = Facing(facing, Vector3.UnitY);
        i.PinAt = OnWall(at, i, i.PinQ);
        i.Flying = i.Hops = true;
        (i.Hop, i.Via) = (null, null);
    }

    // ---------- piles ----------

    public Pile? MakePile(IEnumerable<Item> items, string name, Vector3? at = null, string? folder = null)
    {
        var list = items.Where(i => !i.Leaving).ToList();
        if (list.Count == 0) return null;
        var place = at ?? list.Aggregate(Vector3.Zero, (sum, i) => sum + (i.Pinned ? i.PinAt : i.At)) / list.Count;
        var pile = new Pile { Name = name, Folder = folder };
        foreach (var i in list) Take(pile, i);
        Piles.Add(pile);
        pile.Is = place with { Y = PileShape(pile).Half.Y + 0.02f };
        Rebuild(pile);
        if (!Calm) Physics.MakeGhost(pile);
        return pile;
    }

    void Take(Pile pile, Item i)
    {
        if (i.Pile is { } old) TakeOut(old, i);
        Physics.Remove(i);
        (i.Pinned, i.Selected, i.Flying, i.Pile) = (false, false, true, pile);
        (i.Hops, i.Hop, i.Via, pile.Leafing) = (true, null, null, null);
        pile.Items.Add(i);
    }

    public void AddTo(Pile pile, IEnumerable<Item> items)
    {
        foreach (var i in items.ToList()) if (i.Pile != pile) Take(pile, i);
        Rebuild(pile);
    }

    void TakeOut(Pile pile, Item i)
    {
        pile.Items.Remove(i);
        pile.Leafing = null;
        i.Pile = null;
        i.Flying = true;
        if (Front?.Pile == pile) Front.Items.Remove(i);
        if (pile.Items.Count > (pile.Folder is null ? 1 : 0)) { Rebuild(pile); return; }
        // one item is no pile
        Drop(pile);
        foreach (var last in pile.Items.ToList()) { pile.Items.Clear(); last.Pile = null; Free(last, pile.Is, Quaternion.Identity); }
    }

    void Drop(Pile pile)
    {
        Physics.Remove(pile);
        Piles.Remove(pile);
        if (Front?.Pile == pile) CloseFront();
        pile.Label?.Dispose();
        if (pile.Folder is { } f && All.TryGetValue(f, out var icon) && icon.Away)
        {
            icon.Away = false;
            Free(icon, pile.Is, Quaternion.Identity);
        }
    }

    /// <summary>Lays a pile's items out round where it stood.</summary>
    public void Break(Pile pile)
    {
        var items = pile.Items.ToList();
        var at = pile.Is;
        pile.Items.Clear();
        Drop(pile);
        for (int n = 0; n < items.Count; n++)
        {
            items[n].Pile = null;
            Free(items[n], at with { Y = 0.4f } + Seed(n), Quaternion.Identity, fly: true);
        }
    }

    /// <summary>Puts a folder-pile away: its files go, their folder's icon comes back.</summary>
    public void Collapse(Pile pile)
    {
        foreach (var i in pile.Items.ToList()) { i.Pile = null; Forget(i); }
        pile.Items.Clear();
        Drop(pile);
    }

    public void Leaf(Pile pile, int by)
    {
        if (pile.Items.Count < 2) return;
        if (pile.Leafing is not null) { pile.Owed = Math.Clamp(pile.Owed + by, -pile.Items.Count, pile.Items.Count); return; }
        var i = pile.Items[by > 0 ? ^1 : 0];
        pile.Items.Remove(i);
        pile.Items.Insert(by > 0 ? 0 : pile.Items.Count, i);
        foreach (var x in pile.Items) x.Flying = true;
        if (Calm) return;

        // the side with the most room: past the walls it can't go, and over neighbours only with the whole pile taken up
        var (half, _) = PileShape(pile);
        var card = Half(i, i.Scale);
        float room = Unit * 0.12f, foot = pile.Is.Y - pile.BodyHalf.Y;
        var best = new Leafing { Card = i, Up = by < 0, Lift = float.MaxValue };
        foreach (var side in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ })
        {
            float clear = MathF.Abs(Vector3.Dot(side, half + card)) + room;
            var along = Vector3.Transform(side, pile.IsQ);
            var end = pile.Is + along * (clear + room * 2);
            if (Vector3.Distance(Physics.Inside(end, card) with { Y = 0 }, end with { Y = 0 }) > room) continue;
            var middle = (pile.Is + end) / 2;
            var wide = Vector3.Abs(end - pile.Is) / 2 + card;
            float lift = 0;
            foreach (var o in Loose)
                if (o != pile && o.Body is not null && MathF.Abs(o.Is.X - middle.X) < wide.X + o.BodyHalf.X && MathF.Abs(o.Is.Z - middle.Z) < wide.Z + o.BodyHalf.Z) lift = MathF.Max(lift, o.Is.Y + o.BodyHalf.Y - foot + 0.1f);
            if (lift < best.Lift) (best.Side, best.Clear, best.Lift) = (side, clear, lift);
        }
        pile.Leafing = best.Lift < float.MaxValue ? best : null;
    }

    /// <summary>Puts a pile in another order: the cards go up and apart, and come down again one on the other.</summary>
    public void Sort(Pile pile, List<Item> order)
    {
        pile.Items.Clear();
        pile.Items.AddRange(order);
        (pile.Leafing, pile.Owed) = (null, 0);
        float reach = MathF.Sqrt(order.Count) * Unit;
        var middle = Physics.Inside(pile.Is, new(reach, 0, reach));
        for (int n = 0; n < order.Count; n++)
        {
            order[n].Flying = order[n].Hops = true;
            if (!pile.Fanned) order[n].Via = Physics.Inside(middle + Seed(n), Half(order[n], order[n].Scale));
        }
    }

    /// <summary>A sunflower's seeds: the most room for each, whatever their number.</summary>
    Vector3 Seed(int n) => new Vector3(MathF.Cos(n * 2.39996f), 0, MathF.Sin(n * 2.39996f)) * MathF.Sqrt(n + 0.3f) * Unit * 0.95f;

    // ---------- in front: an open pile, or one thing looked at closely ----------

    public sealed class InFront { public Pile? Pile; public List<Item> Items = []; public Item? Big; public float Scroll, ScrollGoal, ScrollSpeed; }
    public InFront? Front { get; private set; }
    readonly HashSet<Item> _wasFront = [];
    public float Dim { get; private set; }
    float _dimSpeed;

    public void Open(Pile pile)
    {
        Front = new() { Pile = pile, Items = [.. Enumerable.Reverse(pile.Items)] };
        _wasFront.Clear();
        foreach (var i in Front.Items) { _wasFront.Add(i); i.Flying = true; }
        Deal(Front.Items);
    }

    /// <summary>Brings one item up to the eye; the others of an open pile stay behind it.</summary>
    public void Look(Item i)
    {
        Front ??= new();
        Front.Big = i;
        i.Flying = true;
        _wasFront.Add(i);
        if (i.Photo && i.Real) loader.Load(i.Id, 2048, (picture, photo) => { if (picture is not null && photo && !i.Leaving) Show(i, picture, photo, false); });
    }

    public void CloseFront()
    {
        if (Front is null) return;
        if (Front.Big is { } big && Front.Pile is not null) { Front.Big = null; big.Flying = true; return; }
        foreach (var i in _wasFront) i.Flying = true;
        if (Front.Pile is { } pile) Deal(pile.Items);       // the lowest is the first back
        Front = null;
    }

    /// <summary>One after the other, as from a hand.</summary>
    void Deal(IReadOnlyList<Item> items)
    {
        if (!Calm) for (int n = 0; n < items.Count; n++) items[n].Wait = n * MathF.Min(0.035f, 0.8f / items.Count);
    }

    public (int Columns, float Cell, float Reach) FrontGrid()
    {
        const float d = 9;
        float h = 2 * d * MathF.Tan(Fov / 2), w = h * gpu.Width / gpu.Height;
        int n = Math.Max(1, Front!.Items.Count);
        float cell = MathF.Min(h * 0.24f, MathF.Max(h * 0.155f, MathF.Sqrt(w * 0.74f * h * 0.6f / n)));
        int columns = Math.Clamp((int)(w * 0.78f / cell), 1, n);
        return (columns, cell, MathF.Max(0, (n + columns - 1) / columns * cell * 1.18f - h * 0.72f));
    }

    (Vector3, Quaternion, float) FrontPlace(Item i)
    {
        const float d = 9;
        var right = Vector3.UnitX;
        var turn = Facing(-_forward, _up);
        float tan = MathF.Tan(Fov / 2), longest = MathF.Max(Half(i, 1).X, Half(i, 1).Z) * 2;
        if (Front!.Big == i)
        {
            const float near = 6;
            float h = 2 * near * tan, w = h * gpu.Width / gpu.Height;
            var half = Half(i, 1);
            float size = MathF.Min(h * 0.78f / (half.Z * 2), w * 0.8f / (half.X * 2));
            if (!i.Photo && i.Kind != Kind.Frame) size *= 0.5f;       // an icon has no more to show than its 256 pixels
            return (Eye + _forward * near + _up * h * 0.03f, turn, size);
        }
        var (columns, cell, reach) = FrontGrid();
        int at = Front.Items.IndexOf(i), rows = (Front.Items.Count + columns - 1) / columns;
        int inRow = at / columns == rows - 1 ? Front.Items.Count - (rows - 1) * columns : columns;
        float x = (at % columns - (inRow - 1) / 2f) * cell;
        float y = reach > 0 ? d * tan * 0.66f - at / columns * cell * 1.18f + Front.Scroll : ((rows - 1) / 2f - at / columns) * cell * 1.18f;
        return (Eye + _forward * d + right * x + _up * (y + cell * 0.08f), turn, cell * 0.62f / longest);
    }

    // ---------- time ----------

    static void Spring(ref Vector3 x, ref Vector3 v, Vector3 goal, float w, float dt)
    {
        // critically damped, solved exactly: the same at 60 and 240 frames a second
        var d = x - goal; var t = (v + w * d) * dt; float e = MathF.Exp(-w * dt);
        (x, v) = (goal + (d + t) * e, (v - w * t) * e);
    }

    static void Spring(ref float x, ref float v, float goal, float w, float dt)
    {
        float d = x - goal, t = (v + w * d) * dt, e = MathF.Exp(-w * dt);
        (x, v) = (goal + (d + t) * e, (v - w * t) * e);
    }

    static bool Ease(ref float x, float goal, float dt, float w = 16)
    {
        x += (goal - x) * (1 - MathF.Exp(-w * dt));
        if (MathF.Abs(goal - x) < 0.004f) x = goal;
        return x != goal;
    }

    public Solid? Hovered;
    /// <summary>What a search is looking for; what doesn't have it fades.</summary>
    public string Search = "";
    public bool Matches(Item i) => i.Name.Contains(Search, StringComparison.CurrentCultureIgnoreCase) || i.Text.Contains(Search, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Moves everything on by the time passed. True while anything still moves.</summary>
    public bool Advance(float dt)
    {
        ChooseWays();
        float between = Physics.Advance(dt), quick = Calm ? 6 : 1;
        bool busy = Physics.Moving;

        Camera(dt * quick);
        busy |= (_eyeAway - _awayGoal).Length() > 0.002f || MathF.Abs(_top - (TopView ? 1 : 0)) > 0.0004f;
        float dim = Dim;
        Spring(ref dim, ref _dimSpeed, Front is null ? 0 : 1, 13 * quick, dt);
        Dim = Front is null && dim < 0.002f ? 0 : dim;
        busy |= Dim > 0 && Front is null || Front is not null && Dim < 0.999f;
        if (Dim == 0) _wasFront.Clear();
        if (Front is { } f)
        {
            Spring(ref f.Scroll, ref f.ScrollSpeed, f.ScrollGoal, 16 * quick, dt);
            if (MathF.Abs(f.Scroll - f.ScrollGoal) > 0.001f) { busy = true; foreach (var i in f.Items) i.Flying = true; }
        }

        foreach (var s in Loose) if (s.Lifted) Land(s);
        foreach (var p in Piles)
        {
            busy |= Ease(ref p.Hover, p == Hovered ? 1 : 0, dt * quick) | Ease(ref p.Glow, p.Selected ? 1 : 0, dt * quick);
            if (Physics.Ghost(p) && (p.Held || !p.Items.Any(i => i.Hops || i.Hop is not null))) Physics.Arrive(p, p.Is.Y);
            bool moves = p.Was != p.Is || p.Held;
            if (p.Fanned || Front?.Pile == p) (p.Leafing, p.Owed) = (null, 0);
            if (p.Leafing is null && p.Owed != 0) { int by = Math.Sign(p.Owed); p.Owed -= by; Leaf(p, by); }
            var (half, squeeze) = PileShape(p);
            var at = Vector3.Lerp(p.Was, p.Is, between);
            var turn = Quaternion.Slerp(p.WasQ, p.IsQ, between);
            float y = -half.Y;
            var leaf = p.Leafing;
            float card = leaf is null ? 0 : Half(leaf.Card, leaf.Card.Scale).Y * 2 * squeeze;
            if (leaf is not null) Follow(p, leaf, at, turn, half, card);
            for (int n = 0; n < p.Items.Count; n++)
            {
                var i = p.Items[n];
                float t = Half(i, i.Scale).Y * 2 * squeeze;
                y += t;
                if (InFrontNow(i)) continue;
                if (moves) i.Flying = true;
                if (!i.Flying) continue;
                int h = StringComparer.OrdinalIgnoreCase.GetHashCode(i.Id);     // never tidy to the pixel
                var local = new Vector3(((h & 255) / 255f - 0.5f) * 0.1f * Unit, y - t / 2, ((h >> 8 & 255) / 255f - 0.5f) * 0.1f * Unit);
                float yaw = ((h >> 16 & 255) / 255f - 0.5f) * 0.22f;
                if (p.Fanned)
                {
                    float gap = MathF.Min(half.X * 1.5f, Physics.Room.X * 1.7f / p.Items.Count), wide = gap * (p.Items.Count - 1);
                    float middle = Math.Clamp(at.X, -Physics.Room.X + wide / 2 + half.X, Physics.Room.X - wide / 2 - half.X) - at.X;
                    float k = n - (p.Items.Count - 1) / 2f;
                    // each as far above the one before as in the pile, or they would go through each other
                    local = new(middle + k * gap, local.Y + 0.35f, -half.Z * 0.9f + k * k * gap * 0.012f);
                    yaw = -k * 0.03f;
                }
                else if (leaf is not null)
                {
                    bool out_ = leaf.At is Leafing.Stage.Out or Leafing.Stage.Along, early = leaf.At < Leafing.Stage.Along;
                    if (i != leaf.Card) local.Y += leaf.Up ? leaf.At < Leafing.Stage.In ? card : 0 : early ? -card : 0.05f;
                    else
                    {
                        local.Y = leaf.Up ? early ? -half.Y + card / 2 : half.Y + card / 2 + 0.06f : early ? half.Y - card / 2 + 0.03f : -half.Y + card / 2;
                        if (out_) local = leaf.Side * (leaf.Clear + Unit * 0.24f) + new Vector3(0, local.Y, 0);
                    }
                    local.Y += leaf.Lift;
                }
                // The higher in the pile, the later it follows: a dragged stack sways.
                float w = (p.Held ? 46 - 26f * n / p.Items.Count : leaf is not null ? 32 + 6 * Math.Min(5, Math.Abs(p.Owed)) : 24) * quick;
                Fly(i, at + Vector3.Transform(local, turn), turn * Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw), i.Scale, w, dt, !moves && leaf is null);
            }
        }

        foreach (var i in Items)
        {
            if (i.Away) continue;
            bool front = InFrontNow(i), match = Search.Length > 0 && Matches(i);
            busy |= Ease(ref i.Hover, i == Hovered ? 1 : 0, dt * quick) | Ease(ref i.Glow, i.Selected || match ? 1 : i.Pile is { Fanned: false } p && !front ? p.Glow : 0, dt * quick)
                  | Ease(ref i.Fade, Search.Length > 0 && !match ? 1 : 0, dt * quick, 9)
                  | Ease(ref i.LabelAlpha, front ? Front!.Big is null || Front.Big == i ? 1 : 0 : i.Pile is null ? Dim > 0.5f || !Names && i != Hovered && !i.Selected ? 0 : 1 : i == Hovered && i.Pile.Fanned ? 1 : 0, dt * quick);
            if (i.Whole != (front || i == Hovered)) Relabel(i, !i.Whole);
            if (i.Held || front) Land(i, true);
            if (i.Picture is null) continue;
            if (front)
            {
                var (at, turn, size) = FrontPlace(i);
                // it comes to its place from behind, under the ones already there
                var aside = i.At - at - _forward * Vector3.Dot(i.At - at, _forward);
                if (i.Flying) Fly(i, Front!.Big == i ? at : at + _forward * MathF.Min(1.2f, aside.Length() * 0.3f), turn, size, 15 * quick, dt, true);
                if (!i.Flying) (i.At, i.Turn, i.Size) = (at, turn, size);
            }
            else if (i.Pile is null && i.Pinned) { if (i.Flying) Fly(i, i.PinAt, i.PinQ, i.Scale, 15 * quick, dt, true); }
            else if (i.Pile is null && i.Body is not null)
            {
                var at = Vector3.Lerp(i.Was, i.Is, between);
                var turn = Quaternion.Slerp(i.WasQ, i.IsQ, between);
                if (i.Flying) Fly(i, at, turn, i.Scale, 13 * quick, dt, true);
                if (!i.Flying)
                {
                    (i.At, i.Turn) = (at, turn);
                    if (i.Size != i.Scale) i.Flying = true;
                }
            }
            busy |= i.Flying | Shadow(i, between, dt * quick);
        }

        for (int n = _leaving.Count - 1; n >= 0; n--)
        {
            var i = _leaving[n];
            busy = true;
            Spring(ref i.Size, ref i.SizeSpeed, 0, 16 * quick, dt);
            i.LabelAlpha *= MathF.Exp(-20 * dt);
            if (i.Size > 0.02f) continue;
            i.Picture?.Dispose(); i.Label?.Dispose();
            _leaving.RemoveAt(n);
        }
        return busy;
    }

    bool InFrontNow(Item i) => Front is { } f && (f.Big == i || f.Pile is not null && i.Pile == f.Pile);

    /// <summary>
    /// Where a thing the hand has taken up will land. Its shadow is thrown there: by its likeness, lying as it will lie and
    /// raised a little along the light, so that when it touches down the shadow is simply its own.
    /// </summary>
    void Land(Solid s)
    {
        if (s.Body is null) { s.Lifted = false; return; }
        if (s.Onto is { } onto) (s.LandAt, s.LandQ) = onto;
        else (s.LandAt, s.LandQ) = (Physics.Falls(s), Quaternion.CreateFromAxisAngle(Vector3.UnitY, Physics.Yaw(s.IsQ)));
        float above = s.Is.Y - s.LandAt.Y;
        s.LandFar = s.Onto is { } wall && MathF.Abs(Vector3.Transform(Vector3.UnitY, wall.Turn).Y) < 0.5f ? 0.25f : MathF.Max(0, above) * 0.2f;
        if (!s.Held && (above < 0.03f || s.Quiet > 10)) s.Lifted = false;
    }

    bool Shadow(Item i, float between, float dt)
    {
        var s = (Solid?)i.Pile ?? i;
        bool up = s.Lifted && !InFrontNow(i);
        Vector3 goal = default;
        if (up)
        {
            var level = s.LandQ * Quaternion.Conjugate(Quaternion.Slerp(s.WasQ, s.IsQ, between));
            goal = s.LandAt + Vector3.Transform(i.At - Vector3.Lerp(s.Was, s.Is, between), level) - i.At;
            i.CastFar = s.LandFar;
            i.CastQ = level * i.Turn;
        }
        i.Cast = Vector3.Lerp(i.Cast, goal, 1 - MathF.Exp(-22 * dt));
        if (!up && i.Cast.LengthSquared() < 1e-5f) i.Cast = default;
        return Ease(ref i.Lift, up ? 1 : 0, dt, 22) | i.Cast != default;
    }

    /// <summary>The next stretch of a card's way round its pile, once it has come far enough on this one.</summary>
    void Follow(Pile p, Leafing l, Vector3 at, Quaternion turn, Vector3 half, float card)
    {
        Vector3 Now(Item i) => Vector3.Transform(i.At - at, Quaternion.Conjugate(turn));
        var now = Now(l.Card);
        float aside = Vector3.Dot(now, l.Side), y = now.Y - l.Lift;
        bool there = l.At switch
        {
            Leafing.Stage.Rise => y > (l.Up ? -half.Y + card / 2 : half.Y - card / 2) - 0.03f,
            Leafing.Stage.Out => aside > l.Clear,
            Leafing.Stage.Along => l.Up ? y > half.Y + card / 2 : y < -half.Y + card / 2 + 0.03f && Now(p.Items[1]).Y - l.Lift - Half(p.Items[1], p.Items[1].Scale).Y > -half.Y + card * 0.9f,
            _ => aside < Unit * 0.12f,
        };
        if (!there) return;
        if (l.At == Leafing.Stage.In) p.Leafing = null; else l.At++;
    }

    /// <summary>
    /// Nothing goes through anything: whatever has to go somewhere is taken up over all that lies on its way, each at a height
    /// that no other has whose way crosses its own. All that set off together rise, cross and come down together.
    /// </summary>
    void ChooseWays()
    {
        var go = Items.Where(i => i.Hops && i.Picture is not null).ToList();
        if (go.Count == 0) return;
        static Vector2 Flat(Vector3 v) => new(v.X, v.Z);
        // the lower one flies lower, so that none has to pass another on the way up or down
        foreach (var i in go.OrderBy(i => i.Via is null && i.Pile is { } p ? p.Items.IndexOf(i) : i.At.Y))
        {
            i.Hops = false;
            var to = i.Via ?? (i.Pinned ? i.PinAt : ((Solid?)i.Pile ?? i).Is);
            var half = Half(i, i.Scale);
            float wide = MathF.Max(half.X, half.Z) * 1.15f, ground = 0;
            foreach (var s in Loose)
                if (s != i && s.Body is not null && !Physics.Ghost(s) && Apart(Flat(i.At), Flat(to), Flat(s.Is), Flat(s.Is)) < wide + MathF.Max(s.BodyHalf.X, s.BodyHalf.Z)) ground = MathF.Max(ground, s.Is.Y + s.BodyHalf.Y);
            // held or looked at, only falling, or coming down from high above it all: it goes straight
            if (Calm || i.Held || InFrontNow(i) || i.Via is null && (Vector2.Distance(Flat(i.At), Flat(to)) < Unit * 0.3f || i.At.Y > ground + 5)) { Land(i, true); continue; }
            float cruise = MathF.Max(ground, i.At.Y) + half.Y + 0.15f;
            foreach (var o in Items)
                if (o.Hop is { } h && o != i && Apart(Flat(i.At), Flat(to), Flat(h.From), Flat(h.To)) < wide + h.Wide) cruise = MathF.Max(cruise, h.Cruise + h.Thick + half.Y + 0.05f);
            float rest = 0;
            if (i.Pile is null && !i.Pinned)
                foreach (var o in Items)
                    if (o.Hop is { } h && o != i && o.Pile is null && !o.Pinned && MathF.Abs(o.Is.X - to.X) < o.BodyHalf.X + half.X && MathF.Abs(o.Is.Z - to.Z) < o.BodyHalf.Z + half.Z) rest = MathF.Max(rest, MathF.Max(h.Rest, h.Thick) + h.Thick + half.Y + 0.01f);
            i.Hop = new() { Rest = rest, From = i.At, To = to, FromQ = i.Turn, FromSize = i.Size, Cruise = cruise, Wide = wide, Thick = half.Y };
            i.Flying = true;
        }
    }

    /// <summary>How near two ways come to each other, seen from above.</summary>
    static float Apart(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        static float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;
        static float To(Vector2 p, Vector2 a, Vector2 b) => Vector2.Distance(p, a + (b - a) * Math.Clamp(Vector2.Dot(p - a, b - a) / MathF.Max(1e-6f, (b - a).LengthSquared()), 0, 1));
        if (Cross(b - a, c - a) * Cross(b - a, d - a) < 0 && Cross(d - c, a - c) * Cross(d - c, b - c) < 0) return 0;
        return MathF.Min(MathF.Min(To(a, c, d), To(b, c, d)), MathF.Min(To(c, a, b), To(d, a, b)));
    }

    /// <summary>The end of its way: from here on its body is as solid as the others.</summary>
    void Land(Item i, bool atOnce)
    {
        (i.Hop, i.Hops) = (null, false);
        if (i.Via is not null && !atOnce) { (i.Via, i.Hops) = (null, true); return; }
        i.Via = null;
        Physics.Arrive(i, atOnce ? i.Is.Y : i.At.Y);
    }

    void Fly(Item i, Vector3 at, Quaternion turn, float size, float w, float dt, bool land)
    {
        if (i.Wait > 0) { i.Wait -= dt; return; }
        if (i.Hop is { } h)
        {
            h.Time += dt;
            float u = h.Time / Hop.Long;
            static float Part(float u, float from, float to) { u = Math.Clamp((u - from) / (to - from), 0, 1); return u * u * (3 - 2 * u); }
            var goal = i.Via is { } via ? via with { Y = h.Cruise } : at;
            if (i.Via is null && i.Body is not null) goal.Y = MathF.Max(h.Rest, MathF.Max(goal.Y, Physics.Under(i, i.Is) + i.BodyHalf.Y));
            float across = Part(u, 0.26f, 0.74f);
            var now = Vector3.Lerp(h.From, goal, across) with { Y = u < 0.5f ? float.Lerp(h.From.Y, h.Cruise, Part(u, 0, 0.3f)) : float.Lerp(h.Cruise, goal.Y, Part(u, 0.7f, 1)) };
            (i.At, i.Speed, i.SizeSpeed) = (now, default, 0);
            i.Turn = Quaternion.Slerp(h.FromQ, turn, across);
            i.Size = float.Lerp(h.FromSize, size, across);
            if (u >= 1) Land(i, false);
            return;
        }
        Spring(ref i.At, ref i.Speed, at, w, dt);
        Spring(ref i.Size, ref i.SizeSpeed, size, w, dt);
        i.Turn = Quaternion.Slerp(i.Turn, turn, 1 - MathF.Exp(-w * 0.8f * dt));
        if (!land || Vector3.DistanceSquared(i.At, at) > 1e-6f || i.Speed.LengthSquared() > 1e-3f || MathF.Abs(i.Size - size) > 1e-3f || MathF.Abs(Quaternion.Dot(i.Turn, turn)) < 0.999999f) return;
        (i.At, i.Turn, i.Size, i.Speed, i.SizeSpeed, i.Flying) = (at, turn, size, default, 0, false);
    }

    /// <summary>For a test: where everything is drawn in this frame.</summary>
    public void Track(TextWriter to, float dt)
    {
        to.WriteLine(FormattableString.Invariant($"frame|{dt}"));
        foreach (var i in Items)
            if (i.Picture is not null && !i.Away && Half(i, i.Size) is var h)
                to.WriteLine(FormattableString.Invariant($"{i.Name}|{i.At.X}|{i.At.Y}|{i.At.Z}|{i.Turn.X}|{i.Turn.Y}|{i.Turn.Z}|{i.Turn.W}|{h.X}|{h.Y}|{h.Z}|{(i.Pile is null ? -1 : Piles.IndexOf(i.Pile))}|{i.Lifted || i.Pile is { Lifted: true }}"));
    }

    // ---------- drawing ----------

    readonly List<Drawn> _room = [], _front = [];

    /// <summary>The part of the screen a thing can change by looking different: itself, its shadow and the shade it gives.</summary>
    Rectangle Around(Item i)
    {
        const float shade = 1.8f;
        float reach = Half(i, i.Size).Length() + shade;
        Vector2 low = new(float.MaxValue), high = new(float.MinValue);
        for (int n = 0; n < 8; n++)
        {
            var at = OnScreen(i.At + new Vector3((n & 1) == 0 ? -reach : reach, (n & 2) == 0 ? -reach : reach, (n & 4) == 0 ? -reach : reach));
            (low, high) = (Vector2.Min(low, at), Vector2.Max(high, at));
        }
        return Rectangle.Intersect(new(0, 0, gpu.Width, gpu.Height), Rectangle.FromLTRB((int)low.X - 2, (int)low.Y - 2, (int)high.X + 2, (int)high.Y + 2));
    }

    /// <param name="only">The widgets that look different, when nothing else in the room has changed; null: all is drawn.</param>
    public void Render(Action<Vortice.Direct2D1.ID2D1DeviceContext> overlay, IEnumerable<Item>? only = null)
    {
        _room.Clear(); _front.Clear();
        foreach (var i in Items.Concat(_leaving))
        {
            if (i.Picture is null || i.Away || i.Size < 0.01f) continue;
            var pile = i.Pile;
            var d = new Drawn
            {
                Tex = i.Picture, Cut = !i.Photo && (i.IsFile || i.Kind == Kind.Widget), Half = Half(i, i.Size),
                World = Matrix4x4.CreateFromQuaternion(i.Turn) * Matrix4x4.CreateTranslation(i.At),
                Cast = Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(i.Turn, i.CastQ, i.Lift)) * Matrix4x4.CreateTranslation(i.At + i.Cast),
                Lift = i.Lift, CastFar = i.CastFar * i.Lift, Lowest = pile is null || pile.Items[0] == i,
                Hover = MathF.Max(i.Hover, pile is { Fanned: false } ? pile.Hover : 0), Glow = Front?.Big == i ? 0 : i.Glow, Fade = i.Fade,
                Edge = i.Kind == Kind.Note ? NoteColours[i.Colour] * 0.5f : i.Kind == Kind.Frame ? new Vector3(0.05f) : new Vector3(0.62f),
                Label = i.Label, LabelAlpha = i.LabelAlpha * (1 - i.Fade * 0.7f),
            };
            if (pile is not null && !InFrontNow(i) && (pile.Fanned ? pile.Items[pile.Items.Count / 2] == i && (Hovered as Item)?.Pile != pile : pile.Items[^1] == i))
            {
                d.Label = PileLabel(pile);
                d.LabelAlpha = 1 - Dim;
            }
            (Dim > 0.02f && _wasFront.Contains(i) ? _front : _room).Add(d);
        }
        gpu.Render(new View
        {
            ViewProj = ViewProj, Reach = _reach, Shade = Shade, Eye = Eye, Dim = Dim, WallTheme = Walls, Room = Physics.Room, Accent = Accent,
        }, _room, _front, only is null ? [] : [.. only.Select(Around).Where(r => r is { Width: > 0, Height: > 0 })], overlay);
    }

    public static readonly Vector3 Accent = new(0.09f, 0.50f, 1f);

    Tex PileLabel(Pile p)
    {
        string text = p.Name.Length > 0 ? $"{p.Name} ({p.Items.Count})" : $"{p.Items.Count} items";
        if (p.Label is not null && p.LabelText == text) return p.Label;
        p.Label?.Dispose();
        p.LabelText = text;
        return p.Label = gpu.Label(text, LabelSize, LabelWidth(true), true);
    }

    float LabelSize => 12.5f * dpi;
    /// <summary>A cut name keeps to its own column, even at the back of the room where columns are closest.</summary>
    float LabelWidth(bool whole) => whole ? MathF.Max(110 * dpi, Unit * 1.55f / 20 * gpu.Height) : MathF.Max(56 * dpi, Unit * 1.18f / 20 * gpu.Height);

    // ---------- pictures ----------

    /// <summary>Gives an item its picture: the first time it pops up in its place.</summary>
    void Show(Item i, Pixels picture, bool photo, bool first)
    {
        if (photo && i.Kind != Kind.Note) picture = Bordered(picture, i.Kind == Kind.Frame ? 0.05f : 0.035f, i.Kind == Kind.Frame ? (byte)24 : (byte)246);
        var old = i.Picture;
        i.Picture = gpu.Upload(picture);
        old?.Dispose();
        i.Photo = photo;
        i.Shape = new Vector2(picture.Width, picture.Height) / Math.Max(picture.Width, picture.Height);
        if (first) Rebuild(i);
        i.Flying = true;
    }

    static Pixels Bordered(Pixels p, float share, byte shade)
    {
        int b = Math.Max(2, (int)(Math.Max(p.Width, p.Height) * share)), w = p.Width + b * 2, h = p.Height + b * 2;
        var bytes = new byte[w * h * 4];
        Array.Fill(bytes, shade);
        for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
        for (int y = 0; y < p.Height; y++) Buffer.BlockCopy(p.Bgra, y * p.Width * 4, bytes, ((y + b) * w + b) * 4, p.Width * 4);
        return new Pixels(bytes, w, h);
    }

    public void Relabel(Item i, bool whole = false)
    {
        i.Label?.Dispose();
        i.Whole = whole;
        i.Label = i.IsFile && i.Name.Length > 0 ? gpu.Label(i.Name, LabelSize, LabelWidth(whole), whole) : null;
    }

    public void LoadPicture(Item i)
    {
        if (i.Kind == Kind.Note) { PaintNote(i); return; }
        if (i.Kind == Kind.Widget) { PaintWidget(i); return; }
        if (i.Kind == Kind.Frame)
        {
            i.Pictures = Directory.Exists(i.Folder) ? [.. Directory.EnumerateFiles(i.Folder).Where(IsPicture).Take(2000)] : [];
            NextPicture(i);
            return;
        }
        loader.Load(i.Id, 512, (picture, photo) => { if (picture is not null && !i.Leaving) Show(i, picture, photo, true); });
    }

    public static bool IsPicture(string file) => Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp" or ".heic" or ".bmp" or ".gif" or ".tif" or ".tiff";

    /// <summary>A photo frame goes on to its next picture (every half minute).</summary>
    public void NextPicture(Item i)
    {
        if (i.Pictures.Length == 0) { Show(i, new Pixels([.. Enumerable.Repeat((byte)70, 64 * 48 * 4)], 64, 48), true, true); return; }
        string file = i.Pictures[i.PictureAt++ % i.Pictures.Length];
        loader.Load(file, 1024, (picture, photo) => { if (picture is not null && photo && !i.Leaving) Show(i, picture, true, true); });
    }

    public static readonly Vector3[] NoteColours = [new(1, 0.80f, 0.22f), new(0.55f, 0.85f, 0.35f), new(0.40f, 0.76f, 1), new(1, 0.55f, 0.62f), new(0.80f, 0.68f, 1)];

    public void PaintNote(Item i)
    {
        var old = i.Picture;
        i.Picture = gpu.Paint(512, 512, pen =>
        {
            var c = NoteColours[i.Colour];
            pen.Clear(new Color4(c.X, c.Y, c.Z, 1));
            gpu.Ink.Color = new Color4(0, 0, 0, 0.05f);
            pen.FillRectangle(new System.Drawing.RectangleF(0, 0, 512, 62), gpu.Ink);
            gpu.Ink.Color = new Color4(0.13f, 0.11f, 0.06f, i.Text.Length == 0 ? 0.4f : 1);
            string text = i.Text.Length == 0 ? "Double-click to write" : i.Text;
            // the biggest letters the text fits in
            foreach (float size in new[] { 58f, 48, 40, 33, 27, 22, 18 })
            {
                using var layout = gpu.Layout(text, gpu.Font(size, "Segoe Print", 400, Vortice.DirectWrite.TextAlignment.Leading), 448, 400);
                if (size > 18 && (layout.Metrics.Height > 410 || layout.Metrics.Width > 448)) continue;
                pen.DrawTextLayout(new Vector2(32, 76), layout, gpu.Ink, Vortice.Direct2D1.DrawTextOptions.Clip);
                break;
            }
        });
        old?.Dispose();
        i.Shape = Vector2.One;
        if (old is null) Rebuild(i);
        i.Flying = true;
    }

    /// <summary>
    /// How finely a widget is drawn: as many pixels as it takes on the screen, wherever it stands and however large it was made,
    /// in steps, so that it isn't drawn again for every small move.
    /// </summary>
    float Sharp(Item i)
    {
        var (at, _, size) = Front?.Big == i ? FrontPlace(i) : (i.Pinned ? i.PinAt : i.Body is null ? i.At : i.Is, default, i.Scale);
        float far = MathF.Max(1, Vector3.Dot(at - Eye, _forward)), half = MathF.Max(Half(i, size).X, Half(i, size).Z);
        float pixels = half * gpu.Height / (far * MathF.Tan(Fov / 2));
        return Math.Clamp(MathF.Ceiling(pixels / 512 * 2) / 2, 1.5f, 6);
    }

    /// <summary>Draws a widget again when what it shows has changed since. True when it did.</summary>
    public bool PaintWidget(Item i)
    {
        var w = Widgets.Of(i.Name)!;
        float sharp = Sharp(i);
        string shows = $"{w.Shows(i)}|{sharp}";
        if (shows == i.Shown && WidgetArt.Now < i.NextAt) return false;
        i.Shown = shows;
        var old = i.Picture;
        Widgets.Calm = Calm;
        i.Picture = Widgets.Paint(i, w, sharp);
        old?.Dispose();
        var shape = w.Sheet(i) / 512;
        if (shape == i.Shape && old is not null) return true;
        i.Shape = shape;            // the first time, or another disk in the list
        Rebuild(i);
        i.Flying = true;
        return true;
    }

    /// <summary>Another place, date, list or time for a widget: what it knew for the old one is gone.</summary>
    public void SetText(Item i, string text)
    {
        i.Text = text;
        (i.Until, i.Rest, i.Answer, i.Trouble, i.AskNext) = (null, null, null, null, 0);
        i.Answers++;
    }

    // ---------- coming and going ----------

    public Item Create(string id, string name, Kind kind, string source = "")
    {
        var i = new Item { Id = id, Name = name, Kind = kind, Source = source };
        if (kind == Kind.File && !id.StartsWith("::") && new FileInfo(id) is { Exists: true, Length: > 1_000_000 } file)
            i.Thickness = 1 + 1.6f * MathF.Min(1, MathF.Log10(file.Length / 1e6f) / 3);
        All[id] = i;
        Relabel(i);
        return i;
    }

    /// <summary>Takes an item out of the room (its file is gone, or its folder's pile was put away).</summary>
    public void Forget(Item i)
    {
        if (i.Pile is { } p) TakeOut(p, i);
        Physics.Remove(i);
        All.Remove(i.Id);
        if (Front?.Big == i) { Front.Big = null; if (Front.Pile is null) CloseFront(); }
        if (Hovered == i) Hovered = null;
        i.Leaving = true;
        i.Selected = false;
        _leaving.Add(i);
    }

    /// <summary>The file has another name now, given here or in Explorer: the same thing in the same place.</summary>
    public void Renamed(string from, string to)
    {
        if (!All.Remove(from, out var i)) return;
        if (All.TryGetValue(to, out var there)) Forget(there);
        i.Id = to;
        i.Name = Shell.NameOf(to);
        All[to] = i;
        Relabel(i);
        foreach (var p in Piles) if (string.Equals(p.Folder, from, StringComparison.OrdinalIgnoreCase)) { p.Folder = to; p.Name = i.Name; }
        LoadPicture(i);
    }

    /// <summary>A free place on the floor for something new, looked for from the right, where Windows puts nothing.</summary>
    public Vector3 Spot()
    {
        var room = Physics.Room;
        float step = Unit * 1.7f, most = -1;
        var best = Vector3.Zero;
        var taken = Loose.Where(s => s is not Item { Pinned: true }).Select(s => s.Is).ToList();
        for (float x = room.X - step; x > -room.X + step; x -= step)
            for (float z = -room.Y + step; z < room.Y - step; z += step)
            {
                float gap = taken.Count == 0 ? step : taken.Min(s => MathF.Max(MathF.Abs(s.X - x) / 0.8f, MathF.Abs(s.Z - z) / 0.9f));
                if (gap >= step) return new(x, 0.3f, z);
                if (gap > most) (most, best) = (gap, new(x, 0.3f, z));
            }
        return best;        // the floor is full: the widest gap there is
    }

    // ---------- saving, undo ----------

    static float[] F(Vector3 v) => [MathF.Round(v.X, 3), MathF.Round(v.Y, 3), MathF.Round(v.Z, 3)];
    static Vector3 V(float[] f) => new(f[0], f[1], f[2]);

    public string Capture()
    {
        var s = new Saved { Walls = Walls, TopView = TopView, Welcomed = Welcomed };
        foreach (var i in Items)
        {
            var (at, q) = i.Pinned ? (i.PinAt, i.PinQ) : (i.Is, i.IsQ);
            s.Items.Add(new(i.Id, i.Kind, i.Name, F(at), [q.X, q.Y, q.Z, q.W], i.Scale, i.Pinned, i.Kind is Kind.Note or Kind.Widget ? i.Text : null, i.Colour, i.Kind == Kind.Frame ? i.Folder : null));
        }
        foreach (var p in Piles) s.Piles.Add(new(p.Name, p.Folder, F(p.Is), p.Fanned, [.. p.Items.Select(i => i.Id)]));
        return JsonSerializer.Serialize(s);
    }

    /// <summary>
    /// Puts everything where it was saved. Files are never touched: one that is gone stays gone, one that is new stays
    /// where it is; only notes and photo frames, which live here alone, come back or go.
    /// </summary>
    public void Restore(string json)
    {
        var s = JsonSerializer.Deserialize<Saved>(json)!;
        (Walls, TopView, Welcomed) = (s.Walls, s.TopView, s.Welcomed);
        CloseFront(); CloseFront();
        var saved = s.Items.ToDictionary(i => i.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var i in Items.Where(i => !i.IsFile && !saved.ContainsKey(i.Id)).ToList()) Forget(i);
        foreach (var x in s.Items)
        {
            if (x.Kind is Kind.File or Kind.Folder || x.Kind == Kind.Widget && Widgets.Of(x.Name) is null) continue;
            if (!All.TryGetValue(x.Id, out var i))
            {
                i = Create(x.Id, x.Name, x.Kind);
                i.At = V(x.At) with { Y = 5 };
                (i.Text, i.Colour, i.Folder) = (x.Text ?? "", Math.Clamp(x.Colour, 0, NoteColours.Length - 1), x.Folder ?? "");
                LoadPicture(i);
            }
            else if (i.Kind == Kind.Note && (i.Text != x.Text || i.Colour != x.Colour)) { (i.Text, i.Colour) = (x.Text ?? "", x.Colour); PaintNote(i); }
            else if (i.Kind == Kind.Widget && i.Text != (x.Text ?? "")) { SetText(i, x.Text ?? ""); PaintWidget(i); }
        }

        foreach (var i in Items) if (saved.TryGetValue(i.Id, out var x)) i.Scale = Math.Clamp(x.Scale, 0.4f, 8);
        var piled = s.Piles.SelectMany(p => p.Items).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Piles.Where(p => p.Folder is null).ToList())
        {
            var items = p.Items.ToList();
            p.Items.Clear();
            Drop(p);
            foreach (var i in items) { i.Pile = null; Free(i, i.At, Quaternion.Identity); }
        }
        foreach (var i in Items.Where(i => i.Pile is null && !i.Away).ToList())
        {
            if (!saved.TryGetValue(i.Id, out var x) || piled.Contains(i.Id)) continue;
            var q = Quaternion.Normalize(new(x.Q[0], x.Q[1], x.Q[2], x.Q[3]));
            if (x.Pinned) { i.PinQ = q; Pin(i, V(x.At), Vector3.Transform(Vector3.UnitY, q)); }
            else Free(i, V(x.At), q, fly: true);
        }
        foreach (var x in s.Piles)
        {
            if (Piles.FirstOrDefault(p => p.Folder is not null && string.Equals(p.Folder, x.Folder, StringComparison.OrdinalIgnoreCase)) is { } open) { Physics.Place(open, V(x.At), Quaternion.Identity); continue; }
            if (x.Folder is not null) continue;             // files of a folder: the window opens it, it reads the disk
            var there = x.Items.Select(id => All.GetValueOrDefault(id)).OfType<Item>().ToList();
            if (there.Count > 1 && MakePile(there, x.Name, V(x.At)) is { } p) p.Fanned = x.Fanned;
            else foreach (var i in there) Free(i, V(x.At), Quaternion.Identity, fly: true);
        }
    }

    // ---------- pointing ----------

    /// <summary>Where on an item's face a pixel falls, from 0, 0 at its picture's top left corner to 1, 1.</summary>
    public Vector2? On(Item i, Vector2 pixel)
    {
        var (from, along) = Ray(pixel);
        var back = Quaternion.Conjugate(i.Turn);
        Vector3 o = Vector3.Transform(from - i.At, back), d = Vector3.Transform(along, back), h = Half(i, i.Size);
        if (d.Y > -1e-4f) return null;      // seen from the side or from behind
        var p = o + d * ((h.Y - o.Y) / d.Y);
        var at = new Vector2(p.X / h.X, p.Z / h.Z) * 0.5f + new Vector2(0.5f);
        return at.X is >= 0 and <= 1 && at.Y is >= 0 and <= 1 ? at : null;
    }

    /// <summary>What is under a pixel: the item itself, whichever pile it is in.</summary>
    public Item? Pick(Vector2 pixel, Func<Item, bool>? but = null)
    {
        var (from, along) = Ray(pixel);
        Item? best = null;
        float nearest = float.MaxValue;
        foreach (var i in Items)
        {
            if (i.Away || i.Picture is null || but?.Invoke(i) == true || Front is not null && !(Front.Big is { } b ? b == i : InFrontNow(i))) continue;
            var back = Quaternion.Conjugate(i.Turn);
            Vector3 o = Vector3.Transform(from - i.At, back), d = Vector3.Transform(along, back), h = Half(i, i.Size) + new Vector3(0.02f, 0.03f, 0.02f);
            float t0 = 0, t1 = nearest;
            for (int a = 0; a < 3 && t0 <= t1; a++)
            {
                if (MathF.Abs(d[a]) < 1e-6f) { if (MathF.Abs(o[a]) > h[a]) t1 = -1; continue; }
                float x = (-h[a] - o[a]) / d[a], y = (h[a] - o[a]) / d[a];
                (t0, t1) = (MathF.Max(t0, MathF.Min(x, y)), MathF.Min(t1, MathF.Max(x, y)));
            }
            if (t0 <= t1 && t0 < nearest) (nearest, best) = (t0, i);
        }
        if (best is not null) return best;
        // its name counts too
        foreach (var i in Items)
        {
            if (i.Away || i.Label is null || i.LabelAlpha < 0.5f || but?.Invoke(i) == true || Front is not null && !InFrontNow(i)) continue;
            var foot = OnScreen(i.At + Vector3.Transform(new Vector3(0, 0, Half(i, i.Size).Z), i.Turn));
            if (MathF.Abs(pixel.X - foot.X) < i.Label.Width / 2f && pixel.Y >= foot.Y && pixel.Y < foot.Y + i.Label.Height) return i;
        }
        return null;
    }
}

/// <summary>Reads pictures from the shell on two threads of its own; the answers come back on the window's thread.</summary>
// ponytail: in this process, so a crashing thumbnail handler takes the room with it (Windows' own desktop is still there
// underneath). Frostpane's IconWorker does it in a process apart; bring it over if one ever does.
sealed class Loader
{
    readonly System.Collections.Concurrent.BlockingCollection<(string Id, int Size, Action<Pixels?, bool> Done)> _asked = [];
    int _open;
    public bool Busy => Volatile.Read(ref _open) > 0;

    public Loader()
    {
        var window = SynchronizationContext.Current!;
        for (int n = 0; n < 2; n++)
        {
            var thread = new Thread(() =>
            {
                foreach (var (id, size, done) in _asked.GetConsumingEnumerable())
                {
                    var (pixels, photo) = Shell.Picture(id, size);
                    window.Post(_ => { done(pixels, photo); Interlocked.Decrement(ref _open); }, null);
                }
            }) { IsBackground = true, Name = "Pictures" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }

    public void Load(string id, int size, Action<Pixels?, bool> done)
    {
        Interlocked.Increment(ref _open);
        _asked.Add((id, size, done));
    }
}
