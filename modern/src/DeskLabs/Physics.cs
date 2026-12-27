using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuUtilities;
using BepuUtilities.Memory;

namespace DeskLabs;

/// <summary>Something with a body: an icon, a paper, a note, or a whole pile.</summary>
class Solid
{
    public BodyHandle? Body;
    public Vector3 BodyHalf;
    /// <summary>The body's place at the last two steps: what is drawn lies between them, so motion is smooth at any refresh rate.</summary>
    public Vector3 Was, Is;
    public Quaternion WasQ = Quaternion.Identity, IsQ = Quaternion.Identity;
    /// <summary>Held by the hand: pulled to <see cref="Goal"/> and still bumping what is in the way.</summary>
    public bool Held;
    public Vector3 Goal;
    public Quaternion GoalQ = Quaternion.Identity;

    /// <summary>Taken up by the hand and not down again yet: its shadow lies where it is going to land.</summary>
    public bool Lifted;
    /// <summary>Where the hand would put it if it let go now; null when it would simply fall.</summary>
    public (Vector3 At, Quaternion Turn)? Onto;
    /// <summary>Where it is going to land, and how far along the light its shadow is thrown from: the farther, the softer.</summary>
    public Vector3 LandAt;
    public Quaternion LandQ = Quaternion.Identity;
    public float LandFar;

    /// <summary>Where it last came to a stand, and for how many steps it has stayed about there.</summary>
    public Vector3 StoodAt;
    public Quaternion StoodQ;
    public int Quiet;

    public bool Selected;
    /// <summary>0 to 1, following the pointer and the selection.</summary>
    public float Hover, Glow;
}

/// <summary>The room's physics (BepuPhysics): four walls, a floor, a lid out of sight, and boxes for everything that can be bumped.</summary>
sealed class Physics : IDisposable
{
    public const float Step = 1 / 120f;
    /// <summary>The fastest a thing leaves the hand: thrown, but not through a wall.</summary>
    public const float Fastest = 55;
    const float Lid = 16, Gravity = 70, Air = 0.55f;      // Air: what is left of a speed after a second
    const int Settled = 90;     // steps: three quarters of a second

    readonly BufferPool _pool = new();
    readonly Simulation _sim;
    readonly List<StaticHandle> _room = [];
    readonly List<Solid> _solids = [];
    float _owed;

    public Vector2 Room { get; private set; }

    /// <summary>Bodies whose things are still in the air on their way to them: they lie on the floor, but touch nothing yet.</summary>
    readonly HashSet<int> _ghosts = [];

    public Physics() => _sim = Simulation.Create(_pool, new Contacts(_ghosts), new Fall(), new SolveDescription(8, 1));

    public void SetRoom(Vector2 room)
    {
        Room = room;
        foreach (var wall in _room) _sim.Statics.Remove(wall);
        _room.Clear();
        const float t = 5;
        void Wall(float x, float y, float z, float hx, float hy, float hz) =>
            _room.Add(_sim.Statics.Add(new StaticDescription(new Vector3(x, y, z), _sim.Shapes.Add(new Box(hx * 2, hy * 2, hz * 2)))));
        Wall(0, -t, 0, room.X + t * 2, t, room.Y + t * 2);
        Wall(0, Lid + t, 0, room.X + t * 2, t, room.Y + t * 2);
        foreach (int s in new[] { -1, 1 })
        {
            Wall(s * (room.X + t), Lid / 2, 0, t, Lid, room.Y + t * 2);
            Wall(0, Lid / 2, s * (room.Y + t), room.X + t * 2, Lid, t);
        }
        foreach (var s in _solids) Wake(s);
    }

    /// <summary>Gives a solid a body where it is, replacing the one it had. <paramref name="half"/>: half its width, thickness and depth.</summary>
    public void Add(Solid s, Vector3 half, Vector3 at, Quaternion turned, Vector3 velocity = default)
    {
        Remove(s);
        s.BodyHalf = half;
        at = Inside(at, half);
        var box = new Box(half.X * 2, half.Y * 2, half.Z * 2);
        var inertia = box.ComputeInertia(MathF.Max(0.05f, half.X * half.Z * MathF.Max(half.Y, 0.05f) * 40));
        s.Body = _sim.Bodies.Add(BodyDescription.CreateDynamic(new RigidPose(at, turned), new BodyVelocity(velocity), inertia,
            new CollidableDescription(_sim.Shapes.Add(box), 0.1f, 1, ContinuousDetection.Continuous(1e-3f, 1e-2f)), new BodyActivityDescription(0.004f)));
        (s.Was, s.Is, s.WasQ, s.IsQ) = (at, at, turned, turned);
        _solids.Add(s);
    }

    public void Remove(Solid s)
    {
        if (s.Body is not { } body) return;
        WakeNear(s.Is, s.BodyHalf.Length() + 1);        // what lay on it falls
        var shape = _sim.Bodies[body].Collidable.Shape;
        _sim.Bodies.Remove(body);
        _ghosts.Remove(body.Value);
        _sim.Shapes.Remove(shape);
        s.Body = null;
        s.Held = false;
        _solids.Remove(s);
    }

    public bool Ghost(Solid s) => s.Body is { } b && _ghosts.Contains(b.Value);
    public void MakeGhost(Solid s) { if (s.Body is { } b) _ghosts.Add(b.Value); }

    /// <summary>The thing has arrived, at the height it is drawn: its body is solid from now on, there or on top of what lies there.</summary>
    public void Arrive(Solid s, float drawn)
    {
        if (s.Body is not { } b || !_ghosts.Remove(b.Value)) return;
        float y = MathF.Max(drawn, Under(s, s.Is, drawn) + s.BodyHalf.Y);
        if (y > s.Is.Y + 0.005f) Place(s, s.Is with { Y = y }, s.IsQ);
        Wake(s);
        WakeNear(s.Is, s.BodyHalf.Length());
    }

    /// <summary>The height of the highest thing that lies where this one would, or the floor's.</summary>
    public float Under(Solid s, Vector3 at, float below = float.MaxValue)
    {
        float under = 0;
        foreach (var o in _solids)
        {
            float top = o.Is.Y + o.BodyHalf.Y;
            if (o == s || o.Lifted || Ghost(o) || top > below || MathF.Abs(o.Is.X - at.X) > o.BodyHalf.X + s.BodyHalf.X || MathF.Abs(o.Is.Z - at.Z) > o.BodyHalf.Z + s.BodyHalf.Z) continue;
            under = MathF.Max(under, top);
        }
        return under;
    }

    public void Wake(Solid s) { s.Quiet = 0; if (s.Body is { } b) _sim.Awakener.AwakenBody(b); }

    void WakeNear(Vector3 at, float reach)
    {
        foreach (var s in _solids) if (Vector3.DistanceSquared(s.Is, at) < (reach + s.BodyHalf.Length()) * (reach + s.BodyHalf.Length())) Wake(s);
    }

    public void Push(Solid s, Vector3 velocity, Vector3 spin = default)
    {
        if (s.Body is not { } b) return;
        Wake(s);
        var body = _sim.Bodies[b];
        body.Velocity.Linear += velocity;
        body.Velocity.Angular += spin;
    }

    public void Place(Solid s, Vector3 at, Quaternion turned)
    {
        if (s.Body is not { } b) return;
        Wake(s);
        var body = _sim.Bodies[b];
        at = Inside(at, s.BodyHalf);
        body.Pose = new RigidPose(at, turned);
        body.Velocity = default;
        body.UpdateBounds();
        (s.Was, s.Is, s.WasQ, s.IsQ) = (at, at, turned, turned);
    }

    public Vector3 Velocity(Solid s) => s.Body is { } b ? _sim.Bodies[b].Velocity.Linear : default;

    /// <summary>Where it would come down if it were let go now, thrown as fast as it is moving: the fall itself, run ahead.</summary>
    public Vector3 Falls(Solid s)
    {
        var (at, v) = (s.Is, Velocity(s));
        if (v.Length() > Fastest) v *= Fastest / v.Length();
        float air = MathF.Pow(Air, Step);
        for (int n = 0; n < 240; n++)
        {
            v = (v - new Vector3(0, Gravity * Step, 0)) * air;
            var next = Inside(at + v * Step, s.BodyHalf);
            // the floor, or the highest thing under it that it is still above
            float ground = Under(s, next, at.Y - s.BodyHalf.Y + 0.05f) + s.BodyHalf.Y;
            if (next.Y <= ground) return next with { Y = ground };
            at = next;
        }
        return at;
    }

    public bool Moving => _solids.Any(s => s.Held || _sim.Bodies[s.Body!.Value].Awake);

    public Vector3 Inside(Vector3 p, Vector3 half) => new(
        Math.Clamp(p.X, MathF.Min(0, -Room.X + half.X), MathF.Max(0, Room.X - half.X)), Math.Clamp(p.Y, half.Y, Lid - half.Y),
        Math.Clamp(p.Z, MathF.Min(0, -Room.Y + half.Z), MathF.Max(0, Room.Y - half.Z)));

    /// <summary>Runs the time that has passed, in fixed steps; returns how far the drawing is between the last two.</summary>
    public float Advance(float seconds)
    {
        _owed += MathF.Min(seconds, 0.05f);
        while (_owed >= Step)
        {
            foreach (var s in _solids) Steer(s);
            _sim.Timestep(Step);
            _owed -= Step;
            bool still = true;
            foreach (var s in _solids)
            {
                var pose = _sim.Bodies[s.Body!.Value].Pose;
                (s.Was, s.WasQ, s.Is, s.IsQ) = (s.Is, s.IsQ, pose.Position, pose.Orientation);
                // Thrown hard into a corner under others, a box can still be squeezed out; and a body gone NaN would take the rest with it.
                bool lost = !float.IsFinite(pose.Position.LengthSquared()) || MathF.Abs(pose.Position.X) > Room.X + 1 || MathF.Abs(pose.Position.Z) > Room.Y + 1 || pose.Position.Y is < -1 or > Lid + 1;
                if (lost) Place(s, float.IsFinite(pose.Position.LengthSquared()) ? Inside(pose.Position with { Y = 1 }, s.BodyHalf) : new Vector3(0, 1, 0), Quaternion.Identity);
                if (s.Held || Vector3.DistanceSquared(s.Is, s.StoodAt) > 0.02f * 0.02f || MathF.Abs(Quaternion.Dot(s.IsQ, s.StoodQ)) < 0.9998f) (s.StoodAt, s.StoodQ, s.Quiet) = (s.Is, s.IsQ, 0);
                else s.Quiet++;
                still &= s.Quiet > Settled;
            }
            // Things wedged against each other tremble without going anywhere, and would keep the screen drawing for ever.
            if (still) foreach (var s in _solids) { var body = _sim.Bodies[s.Body!.Value]; if (body.Awake) body.Awake = false; }
        }
        return _owed / Step;
    }

    /// <summary>The hand's pull on what it holds; and for the rest, the wish of an icon to be read: face up, and about straight.</summary>
    void Steer(Solid s)
    {
        var body = _sim.Bodies[s.Body!.Value];
        if (s.Held)
        {
            Wake(s);
            var pull = (s.Goal - body.Pose.Position) * 22;
            if (pull.Length() > 160) pull *= 160 / pull.Length();
            body.Velocity.Linear = pull;
            // it leans into the way it is going, like a card held at its edge
            var lean = Vector3.Cross(Vector3.UnitY, pull) * 0.011f;
            if (lean.Length() > 0.6f) lean *= 0.6f / lean.Length();
            var wanted = s.GoalQ;
            if (lean.Length() > 1e-4f) wanted = Quaternion.CreateFromAxisAngle(Vector3.Normalize(lean), lean.Length()) * wanted;
            body.Velocity.Angular = Turn(body.Pose.Orientation, wanted) * 16;
            return;
        }
        if (!body.Awake || s.Quiet > Settled) return;
        var up = Vector3.Transform(Vector3.UnitY, body.Pose.Orientation);
        if (up.Y < 0.75f && body.Velocity.Linear.Length() < 9)
            body.Velocity.Angular += (up.Y < -0.95f ? Vector3.UnitZ : Vector3.Cross(up, Vector3.UnitY)) * 0.9f;
        else if (up.Y > 0.9f)
        {
            float yaw = Yaw(body.Pose.Orientation), over = yaw - Math.Clamp(yaw, -0.14f, 0.14f);
            if (MathF.Abs(over) > 0.004f) body.Velocity.Angular.Y += (-over * 7 - body.Velocity.Angular.Y) * 0.08f;
        }
    }

    public static float Yaw(Quaternion q)
    {
        var x = Vector3.Transform(Vector3.UnitX, q);
        return MathF.Atan2(-x.Z, x.X);
    }

    static Vector3 Turn(Quaternion from, Quaternion to)
    {
        var d = to * Quaternion.Conjugate(from);
        if (d.W < 0) d = Quaternion.Negate(d);
        var axis = new Vector3(d.X, d.Y, d.Z);
        float sin = axis.Length();
        return sin < 1e-5f ? default : axis / sin * (2 * MathF.Atan2(sin, d.W));
    }

    public void Dispose() { _sim.Dispose(); _pool.Clear(); }

    readonly struct Contacts(HashSet<int> ghosts) : INarrowPhaseCallbacks
    {
        public void Initialize(Simulation simulation) { }
        public bool AllowContactGeneration(int worker, CollidableReference a, CollidableReference b, ref float margin) => a.Mobility == CollidableMobility.Dynamic && b.Mobility == CollidableMobility.Dynamic
            ? !ghosts.Contains(a.BodyHandle.Value) && !ghosts.Contains(b.BodyHandle.Value) : a.Mobility == CollidableMobility.Dynamic || b.Mobility == CollidableMobility.Dynamic;
        public bool AllowContactGeneration(int worker, CollidablePair pair, int a, int b) => true;
        public bool ConfigureContactManifold<T>(int worker, CollidablePair pair, ref T manifold, out PairMaterialProperties material) where T : unmanaged, IContactManifold<T>
        {
            material = new PairMaterialProperties(0.42f, 3, new SpringSettings(30, 1));
            return true;
        }
        public bool ConfigureContactManifold(int worker, CollidablePair pair, int a, int b, ref ConvexContactManifold manifold) => true;
        public void Dispose() { }
    }

    struct Fall : IPoseIntegratorCallbacks
    {
        Vector3Wide _gravity;
        Vector<float> _linear, _angular;
        public readonly AngularIntegrationMode AngularIntegrationMode => AngularIntegrationMode.Nonconserving;
        public readonly bool AllowSubstepsForUnconstrainedBodies => false;
        public readonly bool IntegrateVelocityForKinematics => false;
        public void Initialize(Simulation simulation) { }
        public void PrepareForIntegration(float dt)
        {
            _gravity = Vector3Wide.Broadcast(new Vector3(0, -Gravity, 0) * dt);
            _linear = new Vector<float>(MathF.Pow(Air, dt));
            _angular = new Vector<float>(MathF.Pow(0.06f, dt));
        }
        public void IntegrateVelocity(Vector<int> bodies, Vector3Wide position, QuaternionWide orientation, BodyInertiaWide inertia, Vector<int> mask, int worker, Vector<float> dt, ref BodyVelocityWide velocity)
        {
            velocity.Linear = (velocity.Linear + _gravity) * _linear;
            velocity.Angular *= _angular;
        }
    }
}
