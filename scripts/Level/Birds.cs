using System.Collections.Generic;
using Blackline.Creatures;
using Godot;

namespace Blackline.Level;

/// <summary>
/// Flocks of simple low-poly birds perched on roofs and streets. A drone (the pilot's or an NPC)
/// coming close scares a flock into the air; airborne birds are boids (separation, alignment,
/// cohesion) that flee drones, circle above their home and avoid walls with a staggered feeler ray.
/// Once nothing has bothered them for a while they settle back onto their perches.
/// When the player flies the bird, flocks it passes do not flee: they take off and fly with it.
/// All birds are drawn by one MultiMesh; they have no colliders.
/// </summary>
[GlobalClass]
public partial class Birds : Node3D
{
    [Export] public DroneSelector Selector { get; set; }
    [Export] public NpcDrones Npcs { get; set; }
    [Export] public int Flocks { get; set; } = 10;
    [Export] public int BirdsPerFlock { get; set; } = 12;
    /// <summary>Half extent of the square the flocks live in (m).</summary>
    [Export] public float AreaRadius { get; set; } = 210f;
    [Export] public int Seed { get; set; } = 7;

    private const float ScareRadius = 14f;
    private const float FleeRadius = 22f;
    private const float CalmRadius = 40f;
    private const float CalmSeconds = 14f;
    private const float MinSpeed = 5f, MaxSpeed = 15f;
    private const float MaxAccel = 30f;
    private const float FeelerLength = 7f;
    private const int RayInterval = 6; // physics frames between one bird's feeler rays
    private const float JoinRadius = 18f;  // the player bird recruits a flock this close
    private const float LeaveRadius = 70f; // ...which follows until it falls this far behind

    private sealed class Bird
    {
        public Vector3 Position, Velocity, Accel, Perch, Avoid;
        public float PerchYaw, Phase, TakeoffDelay, Flap;
        public bool Perched = true;
        public int RaySlot;
    }

    private sealed class Flock
    {
        public Vector3 Home;
        public float Calm, OrbitAngle, OrbitRadius, OrbitHeight;
        public bool Airborne, Following;
        public Bird[] Birds;
    }

    private readonly List<Flock> _flocks = new();
    private readonly List<Vector3> _threats = new();
    private BirdBody _leader;
    private int _followers;
    private MultiMesh _multimesh;
    private RandomNumberGenerator _rng;
    private int _frame;
    private bool _initialised;

    public override void _Ready()
    {
        _rng = new RandomNumberGenerator { Seed = (ulong)Seed };
        _multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = BuildMesh(),
        };
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = _multimesh,
            MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/bird.gdshader") },
            // The flocks spread far beyond the mesh bounds: never cull the whole batch.
            CustomAabb = new Aabb(new Vector3(-1000f, -50f, -1000f), new Vector3(2000f, 600f, 2000f)),
        });
    }

    /// <summary>Perches need the level's colliders, which are only in the physics space after the first frame.</summary>
    private void Initialise()
    {
        _initialised = true;
        PhysicsDirectSpaceState3D space = GetWorld3D().DirectSpaceState;
        for (int f = 0; f < Flocks; f++)
        {
            Vector3? home = null;
            for (int attempt = 0; attempt < 20 && home == null; attempt++)
            {
                var p = new Vector3(_rng.RandfRange(-AreaRadius, AreaRadius), 0f, _rng.RandfRange(-AreaRadius, AreaRadius));
                if (p.Length() > 25f) // keep the spawn plaza clear
                    home = DropOnto(space, p, 200f);
            }
            if (home is not { } h)
                continue;

            var flock = new Flock
            {
                Home = h,
                OrbitAngle = _rng.Randf() * Mathf.Tau,
                OrbitRadius = _rng.RandfRange(15f, 30f),
                OrbitHeight = h.Y + _rng.RandfRange(15f, 30f),
                Birds = new Bird[BirdsPerFlock],
            };
            for (int b = 0; b < BirdsPerFlock; b++)
            {
                var offset = new Vector3(_rng.RandfRange(-3.5f, 3.5f), 0f, _rng.RandfRange(-3.5f, 3.5f));
                // Stay on the same roof: only accept surfaces close to the home height.
                Vector3 perch = DropOnto(space, h + offset, 2f) is { } hit && Mathf.Abs(hit.Y - h.Y) < 1.5f ? hit : h;
                flock.Birds[b] = new Bird
                {
                    Perch = perch,
                    Position = perch,
                    PerchYaw = _rng.Randf() * Mathf.Tau,
                    Phase = _rng.Randf() * Mathf.Tau,
                    RaySlot = _rng.RandiRange(0, RayInterval - 1),
                };
            }
            _flocks.Add(flock);
        }
        _multimesh.InstanceCount = _flocks.Count * BirdsPerFlock;
    }

    /// <summary>Highest flat surface below <paramref name="p"/> + <paramref name="above"/>.</summary>
    private static Vector3? DropOnto(PhysicsDirectSpaceState3D space, Vector3 p, float above)
    {
        Vector3 from = p + Vector3.Up * above;
        var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(from, from + Vector3.Down * (above + 5f)));
        if (hit.Count == 0 || ((Vector3)hit["normal"]).Y < 0.8f)
            return null;
        return (Vector3)hit["position"];
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_initialised)
        {
            Initialise();
            return;
        }
        _frame++;
        _threats.Clear();
        _leader = null;
        if (Selector?.Current is { } player && IsInstanceValid(player))
        {
            if (player is BirdBody bird)
                _leader = bird;
            else
                _threats.Add(player.GlobalPosition);
        }
        if (Npcs != null)
            _threats.AddRange(Npcs.Positions);
        if (Net.NetSession.Instance is { } net)
            _threats.AddRange(net.RemotePositions());

        PhysicsDirectSpaceState3D space = GetWorld3D().DirectSpaceState;
        int index = 0;
        _followers = 0;
        foreach (Flock flock in _flocks)
            UpdateFlock(flock, (float)delta, space, ref index);
        if (_leader != null)
            _leader.Followers = _followers;
    }

    private void UpdateFlock(Flock flock, float dt, PhysicsDirectSpaceState3D space, ref int index)
    {
        // Is any drone bothering the flock?
        bool scared = false, near = false;
        foreach (Bird bird in flock.Birds)
        foreach (Vector3 threat in _threats)
        {
            float d2 = bird.Position.DistanceSquaredTo(threat);
            scared |= d2 < ScareRadius * ScareRadius;
            near |= d2 < CalmRadius * CalmRadius;
        }
        if (scared && !flock.Airborne)
        {
            flock.Airborne = true;
            foreach (Bird bird in flock.Birds)
                bird.TakeoffDelay = _rng.RandfRange(0f, 0.5f);
        }
        // The player's bird: a flock it buzzes joins it, and follows until left far behind.
        if (_leader != null && _leader.State != BirdState.Perched)
        {
            Vector3 leader = _leader.GlobalPosition;
            float closest = float.MaxValue;
            foreach (Bird bird in flock.Birds)
                closest = Mathf.Min(closest, bird.Position.DistanceSquaredTo(leader));
            if (closest < JoinRadius * JoinRadius && !flock.Following)
            {
                flock.Following = true;
                if (!flock.Airborne)
                {
                    flock.Airborne = true;
                    foreach (Bird bird in flock.Birds)
                        bird.TakeoffDelay = _rng.RandfRange(0f, 0.4f);
                }
            }
            else if (closest > LeaveRadius * LeaveRadius)
                flock.Following = false;
        }
        else
            flock.Following = false;
        near |= flock.Following;
        if (flock.Following)
            foreach (Bird bird in flock.Birds)
                if (!bird.Perched)
                    _followers++;
        flock.Calm = near ? 0f : flock.Calm + dt;
        bool returning = flock.Airborne && flock.Calm > CalmSeconds;
        flock.OrbitAngle += dt * 0.25f;
        Vector3 orbit = flock.Home with { Y = flock.OrbitHeight }
            + new Vector3(Mathf.Cos(flock.OrbitAngle), 0f, Mathf.Sin(flock.OrbitAngle)) * flock.OrbitRadius;

        int landed = 0;
        foreach (Bird bird in flock.Birds)
        {
            if (bird.Perched && flock.Airborne && !returning)
            {
                bird.TakeoffDelay -= dt;
                if (bird.TakeoffDelay <= 0f)
                {
                    bird.Perched = false;
                    bird.Velocity = AwayFromThreats(bird.Position) * 4f + Vector3.Up * 6f + RandomVector() * 1.5f;
                    bird.Flap = 1f;
                }
            }
            else if (!bird.Perched)
                FlyBird(flock, bird, orbit, returning, dt, space);
            if (bird.Perched)
                landed++;

            _multimesh.SetInstanceTransform(index, BirdTransform(bird));
            _multimesh.SetInstanceCustomData(index, new Color(bird.Flap, bird.Phase, bird.Perched ? 1f : 0f, 0f));
            index++;
        }
        if (returning && landed == flock.Birds.Length)
            flock.Airborne = false;
    }

    private void FlyBird(Flock flock, Bird bird, Vector3 orbit, bool returning, float dt, PhysicsDirectSpaceState3D space)
    {
        Vector3 steer = Vector3.Zero;

        if (returning)
        {
            // Glide down to the perch, slowing as it gets close.
            Vector3 to = bird.Perch - bird.Position;
            float distance = to.Length();
            if (distance < 0.4f)
            {
                bird.Perched = true;
                bird.Position = bird.Perch;
                bird.Velocity = Vector3.Zero;
                bird.Flap = 0f;
                return;
            }
            Vector3 desired = to / distance * Mathf.Min(MaxSpeed, distance * 1.2f + 0.5f);
            steer += (desired - bird.Velocity) * 3f;
        }
        else
        {
            // Boids within the flock.
            Vector3 separation = Vector3.Zero, alignment = Vector3.Zero, center = Vector3.Zero;
            int neighbours = 0;
            foreach (Bird other in flock.Birds)
            {
                if (other == bird || other.Perched)
                    continue;
                Vector3 offset = bird.Position - other.Position;
                float d2 = offset.LengthSquared();
                if (d2 < 1.5f * 1.5f && d2 > 0.0001f)
                    separation += offset / d2;
                if (d2 < 10f * 10f)
                {
                    alignment += other.Velocity;
                    center += other.Position;
                    neighbours++;
                }
            }
            steer += separation * 6f;
            if (neighbours > 0)
            {
                steer += (alignment / neighbours - bird.Velocity) * 0.8f;
                steer += (center / neighbours - bird.Position) * 0.6f;
            }
            if (flock.Following && _leader != null)
            {
                // Fly in formation with the player: aim a little behind and beside them, match their velocity,
                // but never sit on the camera.
                Vector3 leaderVelocity = _leader.Velocity;
                Vector3 slot = _leader.GlobalPosition - leaderVelocity * 0.25f + new Vector3(Mathf.Sin(bird.Phase), Mathf.Cos(bird.Phase * 1.7f) * 0.5f, Mathf.Cos(bird.Phase)) * 4f;
                steer += (slot - bird.Position).LimitLength(30f) * 1.2f;
                steer += (leaderVelocity - bird.Velocity) * 1.5f;
                Vector3 away = bird.Position - _leader.GlobalPosition;
                float d2 = away.LengthSquared();
                if (d2 < 2.5f * 2.5f && d2 > 0.0001f)
                    steer += away / d2 * 20f;
            }
            else
                // Circle above home.
                steer += (orbit - bird.Position).LimitLength(20f) * 0.5f;
            // Flee drones, keep clear of the ground.
            steer += AwayFromThreats(bird.Position) * 25f;
            if (bird.Position.Y < flock.Home.Y + 3f)
                steer += Vector3.Up * 10f;
        }

        // Obstacle avoidance: one feeler ray per bird every few frames; the push lingers in between.
        float speed = bird.Velocity.Length();
        if ((_frame + bird.RaySlot) % RayInterval == 0 && speed > 0.5f)
        {
            float length = returning ? Mathf.Min(FeelerLength, bird.Position.DistanceTo(bird.Perch) - 0.6f) : FeelerLength;
            bird.Avoid = Vector3.Zero;
            if (length > 0.5f)
            {
                var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(bird.Position, bird.Position + bird.Velocity / speed * length));
                if (hit.Count > 0)
                {
                    float closeness = 1f - bird.Position.DistanceTo((Vector3)hit["position"]) / length;
                    bird.Avoid = ((Vector3)hit["normal"] + Vector3.Up * 0.3f) * (MaxAccel * 1.5f * closeness);
                }
            }
        }
        steer += bird.Avoid;

        // Following the player they work harder and fly as fast as the player does (dives included).
        float maxAccel = flock.Following ? MaxAccel * 2f : MaxAccel;
        float maxSpeed = flock.Following && _leader != null ? Mathf.Max(MaxSpeed, _leader.Velocity.Length() * 1.15f) : MaxSpeed;
        bird.Accel = steer.LimitLength(maxAccel);
        bird.Velocity += bird.Accel * dt;
        speed = bird.Velocity.Length();
        float minSpeed = returning ? 0.5f : flock.Following ? 2f : MinSpeed;
        if (speed > maxSpeed)
            bird.Velocity *= maxSpeed / speed;
        else if (speed < minSpeed && speed > 0.001f)
            bird.Velocity *= minSpeed / speed;
        bird.Position += bird.Velocity * dt;

        // Flap hard while climbing or accelerating, glide otherwise.
        float effort = Mathf.Clamp(bird.Velocity.Y * 0.25f + bird.Accel.Length() / MaxAccel, 0.15f, 1f);
        bird.Flap = Mathf.Lerp(bird.Flap, effort, dt * 4f);
    }

    /// <summary>Push away from nearby drones, stronger the closer they are.</summary>
    private Vector3 AwayFromThreats(Vector3 p)
    {
        Vector3 push = Vector3.Zero;
        foreach (Vector3 threat in _threats)
        {
            Vector3 offset = p - threat;
            float d = offset.Length();
            if (d < FleeRadius && d > 0.01f)
                push += offset / d * (1f - d / FleeRadius);
        }
        return push;
    }

    private Vector3 RandomVector() => new(_rng.RandfRange(-1f, 1f), _rng.RandfRange(-1f, 1f), _rng.RandfRange(-1f, 1f));

    private static Transform3D BirdTransform(Bird bird)
    {
        if (bird.Perched)
            return new Transform3D(Basis.FromEuler(new Vector3(0f, bird.PerchYaw, 0f)), bird.Position + Vector3.Up * 0.05f);
        Vector3 forward = bird.Velocity.LengthSquared() > 0.01f ? bird.Velocity.Normalized() : Vector3.Forward;
        // Bank into turns: "up" leans towards the sideways acceleration.
        Vector3 up = (Vector3.Up * 9.8f + bird.Accel * 0.5f).Normalized();
        if (Mathf.Abs(forward.Dot(up)) > 0.98f)
            up = Vector3.Up;
        return new Transform3D(Basis.LookingAt(forward, up), bird.Position);
    }

    /// <summary>Flat low-poly bird, ~0.65 m wingspan, facing -Z.</summary>
    internal static Mesh BuildMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 n = (b - a).Cross(c - a).Normalized();
            if (n.Y < 0f)
                n = -n;
            foreach (Vector3 v in new[] { a, b, c })
            {
                st.SetNormal(n);
                st.AddVertex(v);
            }
        }
        Vector3 head = new(0f, 0.02f, -0.2f), tail = new(0f, 0f, 0.14f), top = new(0f, 0.06f, -0.02f);
        Vector3 left = new(-0.045f, 0f, -0.02f), right = new(0.045f, 0f, -0.02f), belly = new(0f, -0.04f, -0.02f);
        Tri(head, left, top); Tri(head, top, right); Tri(left, tail, top); Tri(top, tail, right);
        Tri(head, belly, left); Tri(head, right, belly); Tri(left, belly, tail); Tri(belly, right, tail);
        // Swept wings and a tail fan.
        Tri(new Vector3(-0.04f, 0.01f, -0.07f), new Vector3(-0.04f, 0.01f, 0.05f), new Vector3(-0.33f, 0.01f, 0.06f));
        Tri(new Vector3(0.04f, 0.01f, -0.07f), new Vector3(0.33f, 0.01f, 0.06f), new Vector3(0.04f, 0.01f, 0.05f));
        Tri(new Vector3(0f, 0f, 0.1f), new Vector3(-0.06f, 0f, 0.24f), new Vector3(0.06f, 0f, 0.24f));
        return st.Commit();
    }
}
