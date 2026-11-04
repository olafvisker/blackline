using System.Collections.Generic;
using Godot;

namespace Blackline.Level;

/// <summary>
/// Other pilots' quads cruising the level. Each one is a steering agent (not the full flight sim):
/// it seeks a random free waypoint, keeps apart from the other drones and the player, and avoids
/// geometry in 3D with a fan of feeler rays (ahead, left/right, up/down) plus a ground ray.
/// The body tilts along its thrust vector like a real quad, and a fading ribbon trail follows it.
/// Each NPC has a small kinematic collider, so the player can bump into them.
/// </summary>
[GlobalClass]
public partial class NpcDrones : Node3D
{
    [Export] public DroneSelector Selector { get; set; }
    [Export] public int Count { get; set; } = 6;
    /// <summary>Half extent of the square the waypoints are picked in (m).</summary>
    [Export] public float AreaRadius { get; set; } = 200f;
    [Export] public float CruiseSpeed { get; set; } = 17f;
    [Export] public float MaxSpeed { get; set; } = 26f;
    /// <summary>Steering acceleration limit (m/s^2): a 5" has ~4 g of thrust.</summary>
    [Export] public float MaxAccel { get; set; } = 32f;
    [Export] public float TrailSeconds { get; set; } = 2.2f;
    [Export] public float TrailWidth { get; set; } = 0.22f;
    [Export] public int Seed { get; set; } = 11;

    private const float SampleInterval = 0.04f;
    private const float SeparationRadius = 8f;
    private const float WaypointReach = 8f;
    private static readonly Color[] Palette =
    {
        new(1f, 0.32f, 0.2f), new(0.2f, 0.85f, 1f), new(1f, 0.85f, 0.15f),
        new(0.55f, 1f, 0.35f), new(1f, 0.35f, 0.75f), new(0.65f, 0.5f, 1f),
    };

    private sealed class Npc
    {
        public Vector3 Position, Velocity, Accel, Target, Heading = Vector3.Forward;
        public Color Color;
        public AnimatableBody3D Body;
        public float Stuck, SampleTimer;
        public readonly List<(Vector3 Point, float Age)> Trail = new();
    }

    private readonly List<Npc> _npcs = new();
    private readonly List<Vector3> _positions = new();
    private readonly Godot.Collections.Array<Rid> _exclude = new();
    private RandomNumberGenerator _rng;
    private ImmediateMesh _trailMesh;
    private bool _initialised;

    /// <summary>Current NPC positions (for birds to flee from).</summary>
    public IReadOnlyList<Vector3> Positions => _positions;

    public override void _Ready()
    {
        _rng = new RandomNumberGenerator { Seed = (ulong)Seed };
        _trailMesh = new ImmediateMesh();
        AddChild(new MeshInstance3D
        {
            Mesh = _trailMesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                VertexColorUseAsAlbedo = true,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                NoDepthTest = false,
            },
            CustomAabb = new Aabb(new Vector3(-1000f, -50f, -1000f), new Vector3(2000f, 600f, 2000f)),
        });
    }

    /// <summary>Spawning needs the level colliders in the physics space, which happens after the first frame.</summary>
    private void Initialise()
    {
        _initialised = true;
        var shape = new SphereShape3D { Radius = 0.16f };
        for (int i = 0; i < Count; i++)
        {
            var npc = new Npc { Color = Palette[i % Palette.Length] };
            npc.Position = FindFreePoint() ?? new Vector3(_rng.RandfRange(-30f, 30f), 30f, _rng.RandfRange(-30f, 30f));
            npc.Target = FindFreePoint() ?? npc.Position;
            npc.Body = new AnimatableBody3D { Name = $"Npc{i}", SyncToPhysics = true, Position = npc.Position };
            npc.Body.AddChild(new CollisionShape3D { Shape = shape });
            npc.Body.AddChild(BuildModel(npc.Color));
            AddChild(npc.Body);
            _exclude.Add(npc.Body.GetRid());
            _npcs.Add(npc);
        }
    }

    /// <summary>A random point in open air (nothing within 2.5 m), from street level up to above the towers.</summary>
    private Vector3? FindFreePoint()
    {
        PhysicsDirectSpaceState3D space = GetWorld3D().DirectSpaceState;
        var query = new PhysicsShapeQueryParameters3D { Shape = new SphereShape3D { Radius = 2.5f }, Exclude = _exclude };
        for (int attempt = 0; attempt < 12; attempt++)
        {
            var p = new Vector3(_rng.RandfRange(-AreaRadius, AreaRadius), _rng.RandfRange(3f, 55f), _rng.RandfRange(-AreaRadius, AreaRadius));
            query.Transform = new Transform3D(Basis.Identity, p);
            if (space.IntersectShape(query, 1).Count == 0)
                return p;
        }
        return null;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_initialised)
        {
            Initialise();
            return;
        }
        float dt = (float)delta;
        PhysicsDirectSpaceState3D space = GetWorld3D().DirectSpaceState;
        Vector3? player = Selector?.Current is { } drone && IsInstanceValid(drone) ? drone.GlobalPosition : null;

        _positions.Clear();
        foreach (Npc npc in _npcs)
        {
            Steer(npc, space, player, dt);
            _positions.Add(npc.Position);
        }
    }

    private void Steer(Npc npc, PhysicsDirectSpaceState3D space, Vector3? player, float dt)
    {
        // New waypoint when reached or when stuck behind something.
        Vector3 toTarget = npc.Target - npc.Position;
        npc.Stuck = npc.Velocity.Length() < 3f ? npc.Stuck + dt : 0f;
        if (toTarget.Length() < WaypointReach || npc.Stuck > 2f)
        {
            npc.Target = FindFreePoint() ?? npc.Target;
            npc.Stuck = 0f;
            toTarget = npc.Target - npc.Position;
        }
        Vector3 steer = (toTarget.Normalized() * CruiseSpeed - npc.Velocity) * 1.5f;

        // Separation from the other quads and the player.
        foreach (Npc other in _npcs)
            if (other != npc)
                steer += Repel(npc.Position, other.Position, SeparationRadius) * 30f;
        if (player is { } p)
            steer += Repel(npc.Position, p, SeparationRadius) * 40f;

        // 3D obstacle avoidance: feelers ahead and fanned out, longer the faster it flies.
        float speed = npc.Velocity.Length();
        Vector3 forward = speed > 0.5f ? npc.Velocity / speed : npc.Heading;
        Vector3 side = forward.Cross(Vector3.Up);
        side = side.LengthSquared() < 0.01f ? Vector3.Right : side.Normalized();
        Vector3 up = side.Cross(forward);
        float reach = 4f + speed * 0.9f;
        float brake = 0f;
        foreach ((Vector3 dir, float scale) in new[]
        {
            (forward, 1f), ((forward + side * 0.6f).Normalized(), 0.6f), ((forward - side * 0.6f).Normalized(), 0.6f),
            ((forward + up * 0.6f).Normalized(), 0.6f), ((forward - up * 0.6f).Normalized(), 0.6f),
        })
        {
            float length = reach * scale;
            var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(npc.Position, npc.Position + dir * length, uint.MaxValue, _exclude));
            if (hit.Count == 0)
                continue;
            float closeness = 1f - npc.Position.DistanceTo((Vector3)hit["position"]) / length;
            Vector3 normal = (Vector3)hit["normal"];
            // Push off the surface and slide along it (the sideways part keeps it from stopping dead).
            Vector3 slide = (normal - forward * forward.Dot(normal)).Normalized();
            steer += (normal + slide) * MaxAccel * 1.5f * closeness;
            if (scale == 1f)
                brake = closeness;
        }
        steer -= npc.Velocity * brake * 2f;
        var ground = space.IntersectRay(PhysicsRayQueryParameters3D.Create(npc.Position, npc.Position + Vector3.Down * 2.5f, uint.MaxValue, _exclude));
        if (ground.Count > 0)
            steer += Vector3.Up * MaxAccel;

        npc.Accel = steer.LimitLength(MaxAccel);
        npc.Velocity = (npc.Velocity + npc.Accel * dt).LimitLength(MaxSpeed);
        npc.Position += npc.Velocity * dt;
        npc.Body.Transform = new Transform3D(Attitude(npc, dt), npc.Position);

        UpdateTrail(npc, dt);
    }

    private static Vector3 Repel(Vector3 self, Vector3 other, float radius)
    {
        Vector3 offset = self - other;
        float d = offset.Length();
        return d < radius && d > 0.01f ? offset / d * (1f - d / radius) : Vector3.Zero;
    }

    /// <summary>A quad points its thrust along (acceleration + gravity) and yaws towards where it flies.</summary>
    private static Basis Attitude(Npc npc, float dt)
    {
        Vector3 thrust = (npc.Accel + Vector3.Up * 9.81f).Normalized();
        Vector3 flat = npc.Velocity with { Y = 0f };
        if (flat.LengthSquared() > 1f)
            npc.Heading = npc.Heading.Slerp(flat.Normalized(), Mathf.Min(1f, dt * 4f));
        Vector3 forward = (npc.Heading - thrust * npc.Heading.Dot(thrust)).Normalized();
        if (forward.LengthSquared() < 0.01f)
            return Basis.Identity;
        return Basis.LookingAt(forward, thrust);
    }

    // ---------------------------------------------------------------- trails

    private void UpdateTrail(Npc npc, float dt)
    {
        for (int i = 0; i < npc.Trail.Count; i++)
            npc.Trail[i] = (npc.Trail[i].Point, npc.Trail[i].Age + dt);
        while (npc.Trail.Count > 0 && npc.Trail[0].Age > TrailSeconds)
            npc.Trail.RemoveAt(0);
        npc.SampleTimer -= dt;
        if (npc.SampleTimer <= 0f)
        {
            npc.SampleTimer = SampleInterval;
            npc.Trail.Add((npc.Position, 0f));
        }
    }

    public override void _Process(double delta)
    {
        _trailMesh.ClearSurfaces();
        Camera3D camera = GetViewport().GetCamera3D();
        if (camera == null || _npcs.Count == 0)
            return;
        Vector3 eye = camera.GlobalPosition;
        bool any = false;
        foreach (Npc npc in _npcs)
        {
            // The newest segment runs to the drone itself so the ribbon stays attached.
            int count = npc.Trail.Count;
            if (count < 2)
                continue;
            if (!any)
            {
                _trailMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
                any = true;
            }
            Vector3 previousA = default, previousB = default;
            Color previousColor = default;
            for (int i = 0; i <= count; i++)
            {
                Vector3 point = i < count ? npc.Trail[i].Point : npc.Position;
                float age = i < count ? npc.Trail[i].Age : 0f;
                Vector3 next = i < count ? (i + 1 < count ? npc.Trail[i + 1].Point : npc.Position) : point;
                Vector3 prev = i > 0 ? (i - 1 < count ? npc.Trail[i - 1].Point : point) : point;
                Vector3 along = next - prev;
                // Camera-facing ribbon: widen perpendicular to both the trail and the view.
                Vector3 across = along.Cross(eye - point);
                across = across.LengthSquared() > 1e-8f ? across.Normalized() : Vector3.Up;
                float life = 1f - age / TrailSeconds;
                float halfWidth = TrailWidth * (0.3f + 0.7f * life) * 0.5f;
                Vector3 a = point + across * halfWidth, b = point - across * halfWidth;
                var color = new Color(npc.Color, 0.55f * life * life);
                if (i > 0)
                {
                    _trailMesh.SurfaceSetColor(previousColor); _trailMesh.SurfaceAddVertex(previousA);
                    _trailMesh.SurfaceSetColor(previousColor); _trailMesh.SurfaceAddVertex(previousB);
                    _trailMesh.SurfaceSetColor(color); _trailMesh.SurfaceAddVertex(a);
                    _trailMesh.SurfaceSetColor(previousColor); _trailMesh.SurfaceAddVertex(previousB);
                    _trailMesh.SurfaceSetColor(color); _trailMesh.SurfaceAddVertex(b);
                    _trailMesh.SurfaceSetColor(color); _trailMesh.SurfaceAddVertex(a);
                }
                previousA = a;
                previousB = b;
                previousColor = color;
            }
        }
        if (any)
            _trailMesh.SurfaceEnd();
    }

    // ---------------------------------------------------------------- model

    /// <summary>Simple 5" quad: X frame, stack, four blurred prop discs and a coloured canopy + LED.</summary>
    private static Node3D BuildModel(Color color)
    {
        var root = new Node3D { Name = "Model" };
        var frame = new StandardMaterial3D { AlbedoColor = new Color(0.08f, 0.08f, 0.09f), Roughness = 0.6f };
        var canopy = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.5f };
        var led = new StandardMaterial3D { AlbedoColor = color, EmissionEnabled = true, Emission = color, EmissionEnergyMultiplier = 3f };
        var disc = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.15f, 0.15f, 0.17f, 0.35f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        void Part(Mesh mesh, Material mat, Vector3 position, float yawDeg = 0f) =>
            root.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = position, RotationDegrees = new Vector3(0f, yawDeg, 0f) });

        var arm = new BoxMesh { Size = new Vector3(0.022f, 0.006f, 0.31f) };
        Part(arm, frame, Vector3.Zero, 45f);
        Part(arm, frame, Vector3.Zero, -45f);
        Part(new BoxMesh { Size = new Vector3(0.05f, 0.03f, 0.1f) }, canopy, new Vector3(0f, 0.02f, 0f));
        Part(new BoxMesh { Size = new Vector3(0.02f, 0.01f, 0.01f) }, led, new Vector3(0f, 0.02f, 0.055f));
        var prop = new CylinderMesh { TopRadius = 0.064f, BottomRadius = 0.064f, Height = 0.004f, RadialSegments = 16, Rings = 1 };
        var motor = new CylinderMesh { TopRadius = 0.014f, BottomRadius = 0.014f, Height = 0.018f, RadialSegments = 8, Rings = 1 };
        float r = 0.155f * 0.7071f;
        foreach (Vector3 corner in new[] { new Vector3(r, 0f, r), new Vector3(-r, 0f, r), new Vector3(r, 0f, -r), new Vector3(-r, 0f, -r) })
        {
            Part(motor, frame, corner + Vector3.Up * 0.01f);
            Part(prop, disc, corner + Vector3.Up * 0.022f);
        }
        return root;
    }
}
