using Blackline.Cameras;
using Blackline.Controls;
using Blackline.Flight;
using Blackline.Level;
using Godot;

namespace Blackline.Creatures;

public enum BirdState
{
    Perched,
    Flying,
    Stunned,
}

/// <summary>
/// A bird the player flies. Nothing like a quad: there is no flight controller holding an attitude.
/// The body weathervanes into the airflow and the sticks only ask for things a bird can do:
/// - roll banks the wings (they level out again on their own); full stick keeps rolling (barrel roll),
/// - pitch sets the angle of attack: pull for lift (and a stall if you overdo it), push to dive,
///   push hard to tuck the wings in and stoop like a falcon,
/// - throttle is flapping effort: each downstroke is a push up and forward, which costs stamina;
///   gliding gets it back. The arm button is a single power flap,
/// - yaw is the tail: a gentle sideways nudge.
/// Lift and drag come from a simple wing (lift curve with stall, induced and flat-plate drag),
/// so speed and height trade like they should. Touch down slowly to perch, hit a wall fast and you
/// are stunned for a moment in a cloud of feathers.
/// </summary>
[GlobalClass]
public partial class BirdBody : CharacterBody3D, ICameraTarget
{
    private const float Gravity = 9.81f;
    private const float Radius = 0.16f;
    private const float ModelScale = 2.2f; // flock bird mesh (0.65 m) scaled up to a ~1.4 m hawk

    [Export] public PilotInput Pilot { get; set; }

    [ExportGroup("Body")]
    [Export] public float BirdMass { get; set; } = 1.0f;
    /// <summary>Wing area with the wings spread (m^2).</summary>
    [Export] public float WingArea { get; set; } = 0.3f;
    [Export] public Color BodyColor { get; set; } = new(0.36f, 0.24f, 0.15f);
    [Export] public Color WingColor { get; set; } = new(0.55f, 0.40f, 0.26f);

    [ExportGroup("Handling")]
    [Export] public float MaxBank { get; set; } = Mathf.DegToRad(75f);
    /// <summary>Roll rate at full stick, past the bank limit (rad/s).</summary>
    [Export] public float RollRate { get; set; } = Mathf.DegToRad(300f);
    /// <summary>Most angle of attack with the pitch stick centred: slow, the bird settles into a glide.</summary>
    [Export] public float TrimAlpha { get; set; } = Mathf.DegToRad(8f);
    /// <summary>How far past the stall a full pull can drag the wing.</summary>
    [Export] public float PullAlpha { get; set; } = Mathf.DegToRad(4f);
    [Export] public float DiveAlpha { get; set; } = Mathf.DegToRad(14f);
    /// <summary>Airspeed the bird settles to with the pitch stick centred (m/s).</summary>
    [Export] public float TrimSpeed { get; set; } = 11f;
    /// <summary>Load factor at full pull (g).</summary>
    [Export] public float MaxPullG { get; set; } = 6f;
    /// <summary>Average flapping force at full effort, in body weights.</summary>
    [Export] public float FlapStrength { get; set; } = 1.7f;
    /// <summary>Above this airspeed flapping stops adding thrust (m/s).</summary>
    [Export] public float FlapTopSpeed { get; set; } = 32f;
    /// <summary>Head-on impact speed that knocks the bird out (m/s).</summary>
    [Export] public float SplatSpeed { get; set; } = 11f;

    public Sticks Sticks { get; set; }
    public BirdState State { get; private set; } = BirdState.Perched;
    /// <summary>0 = exhausted, 1 = fresh.</summary>
    public float Stamina { get; private set; } = 1f;
    public float Airspeed { get; private set; }
    public float TopSpeed { get; private set; }
    public float Height { get; private set; }
    public float AngleOfAttack { get; private set; }
    public float Fold { get; private set; }
    public float FlapEffort { get; private set; }
    public float FlightTime { get; private set; }
    public int Splats { get; private set; }
    /// <summary>Visible wingbeat amplitude and phase (multiplayer sends these).</summary>
    public float WingFlap { get; private set; }
    public float FlapPhase => _flapPhase;
    /// <summary>Flock birds currently flying with the player (set by <see cref="Birds"/>).</summary>
    public int Followers { get; set; }
    /// <summary>"Disarmed": wings folded tight, no flapping - a dive bomb. Arm again to open them.</summary>
    public bool Tucked { get; private set; }
    public bool Stalled => State == BirdState.Flying && AngleOfAttack > StallAlpha && Airspeed > 4f && FlapEffort < 0.3f;

    public Vector3 CameraMount => new(0f, 0.12f, -0.45f);
    public float CameraTilt => 0f;
    public float CameraSize => 0.75f;
    public float FovKick => Mathf.Clamp((Airspeed - 12f) * 0.9f, 0f, 28f);
    public CameraMode? PreferredMode => CameraMode.Chase;

    private static readonly float StallAlpha = Mathf.DegToRad(17f);
    private const float LiftSlope = 5f;     // per rad
    private const float MaxLift = 1.5f;
    private const float ZeroLiftDrag = 0.012f;
    private const float InducedDrag = 0.06f;
    private const float BodyDragArea = 0.0025f; // m^2, head + body + tail

    private MultiMesh _visual;
    private CpuParticles3D _feathers;
    private BirdAudio _audio;
    private Transform3D _spawn;
    private PhysicsRayQueryParameters3D _ray;
    private bool? _lastArmSwitch;
    private int? _lastArmPresses;
    private float _bank, _yaw, _flapPhase, _flapVisual, _powerCooldown, _stun, _perchGrace;
    private Vector3 _tumble;
    private int _frame;
    private readonly RandomNumberGenerator _rng = new();

    public override void _Ready()
    {
        MotionMode = MotionModeEnum.Floating;
        WallMinSlideAngle = 0f;
        AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = Radius } });
        _ray = new PhysicsRayQueryParameters3D { Exclude = new() { GetRid() } };

        _visual = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = Birds.BuildMesh(),
            InstanceCount = 1,
        };
        _visual.SetInstanceTransform(0, Transform3D.Identity);
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/bird.gdshader") };
        material.SetShaderParameter("flap_rate", 0f); // the wingbeat phase comes from the flight model
        material.SetShaderParameter("body_color", BodyColor);
        material.SetShaderParameter("wing_color", WingColor);
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = _visual,
            MaterialOverride = material,
            Scale = Vector3.One * ModelScale,
            CustomAabb = new Aabb(new Vector3(-0.5f, -0.5f, -0.5f), Vector3.One),
        });

        _feathers = new CpuParticles3D
        {
            Emitting = false,
            OneShot = true,
            Amount = 28,
            Lifetime = 2.2f,
            Explosiveness = 0.95f,
            Mesh = new QuadMesh { Size = new Vector2(0.07f, 0.03f), Material = new StandardMaterial3D { AlbedoColor = WingColor.Lightened(0.25f), CullMode = BaseMaterial3D.CullModeEnum.Disabled } },
            Direction = Vector3.Up,
            Spread = 180f,
            InitialVelocityMin = 1.5f,
            InitialVelocityMax = 4f,
            Gravity = new Vector3(0f, -1.2f, 0f),
            DampingMin = 2f,
            DampingMax = 4f,
            AngularVelocityMin = -360f,
            AngularVelocityMax = 360f,
            ParticleFlagRotateY = true,
            LocalCoords = false,
        };
        AddChild(_feathers);

        _audio = new BirdAudio { Bird = this };
        AddChild(_audio);

        GlobalPosition += Vector3.Up * Radius; // spawn points sit on the ground
        _spawn = GlobalTransform;
        _yaw = GlobalRotation.Y;
        Land();
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        if (Pilot != null)
            Sticks = Pilot.Sticks;
        _powerCooldown -= dt;
        _frame++;

        if (Input.IsActionJustPressed("reset_drone"))
            ResetToSpawn();
        if (Input.IsActionJustPressed("reset_in_place"))
            Recover();
        // Arm/disarm opens/folds the wings: radio switch on change only (like the drones), arm button toggles.
        bool? armSwitch = Pilot?.ArmSwitch;
        if (armSwitch.HasValue && _lastArmSwitch.HasValue && armSwitch != _lastArmSwitch)
            Tucked = !armSwitch.Value;
        _lastArmSwitch = armSwitch;
        int? armPresses = Pilot?.ArmPresses;
        bool armButton = armPresses.HasValue && _lastArmPresses.HasValue && armPresses != _lastArmPresses;
        _lastArmPresses = armPresses;
        if (Input.IsActionJustPressed("arm") || armButton)
            Tucked = !Tucked;
        bool powerFlap = Input.IsActionJustPressed("flight_mode") && _powerCooldown <= 0f && Stamina > 0.08f;
        if (powerFlap)
            Tucked = false;

        switch (State)
        {
            case BirdState.Perched:
                UpdatePerched(dt, powerFlap);
                break;
            case BirdState.Flying:
                UpdateFlying(dt, powerFlap);
                FlightTime += dt;
                break;
            case BirdState.Stunned:
                UpdateStunned(dt);
                break;
        }

        Airspeed = Velocity.Length();
        if (State == BirdState.Flying)
            TopSpeed = Mathf.Max(TopSpeed, Airspeed);
        if (_frame % 6 == 0)
            Height = MeasureHeight();

        _flapVisual = Mathf.Lerp(_flapVisual, State == BirdState.Flying ? FlapEffort : 0f, 1f - Mathf.Exp(-10f * dt));
        // Gliding birds still twitch their wings a little; the full stroke follows the flapping effort.
        float amplitude = WingFlap = Mathf.Max(_flapVisual, State == BirdState.Flying ? 0.04f : 0f);
        _visual.SetInstanceCustomData(0, new Color(amplitude, _flapPhase, Fold, 0f));
    }

    // ---------------------------------------------------------------- states

    private void UpdatePerched(float dt, bool powerFlap)
    {
        Sticks s = Sticks;
        Velocity = Vector3.Zero;
        Fold = Mathf.MoveToward(Fold, 1f, dt * 4f);
        FlapEffort = 0f;
        Stamina = Mathf.Min(1f, Stamina + dt * 0.35f);

        // Shuffle around on the perch.
        _yaw -= (s.Yaw + s.Roll) * 2.5f * dt;
        GlobalBasis = Basis.FromEuler(new Vector3(0f, _yaw, 0f));
        _perchGrace -= dt;

        if (powerFlap || (s.Throttle > 0.35f && _perchGrace <= 0f && !Tucked))
        {
            TakeOff();
            return;
        }
        // The perch is gone (or we were set down in mid-air): start falling.
        if (_frame % 10 == 0 && !GroundBelow(Radius + 0.25f))
            State = BirdState.Flying;
    }

    private void TakeOff()
    {
        State = BirdState.Flying;
        Vector3 forward = -GlobalBasis.Z;
        Velocity = forward * 3.5f + Vector3.Up * 4.5f;
        _bank = 0f;
        _flapPhase = Mathf.Pi; // start on a downstroke
        FlapEffort = 1f;
        _audio.Flap(1f);
        Stamina = Mathf.Max(0f, Stamina - 0.05f);
    }

    private void UpdateFlying(float dt, bool powerFlap)
    {
        Sticks s = Sticks;
        Basis body = GlobalBasis.Orthonormalized();
        Vector3 forward = -body.Z, up = body.Y, right = body.X;
        Vector3 air = Velocity - Atmosphere.WindAtOrCalm(GlobalPosition);
        float speed = air.Length();
        Vector3 flow = speed > 0.01f ? air / speed : forward;

        // ---- wings: bank, angle of attack and tuck
        if (Mathf.Abs(s.Roll) > 0.9f)
            _bank = Mathf.Wrap(_bank + Mathf.Sign(s.Roll) * RollRate * dt, -Mathf.Pi, Mathf.Pi);
        else
        {
            float target = s.Roll * MaxBank;
            _bank += Mathf.Wrap(target - _bank, -Mathf.Pi, Mathf.Pi) * (1f - Mathf.Exp(-5f * dt));
        }
        float tuck = Tucked ? 1f : Mathf.Clamp((s.Pitch - 0.45f) / 0.4f, 0f, 1f) * (1f - s.Throttle);
        Fold = Mathf.Lerp(Fold, tuck, 1f - Mathf.Exp((Tucked ? -12f : -6f) * dt));
        // Pitch asks for a load factor, which the bird turns into an angle of attack: centred = 1 g (straight
        // path, more in a bank so turns hold height), pulling = up to MaxPullG, pushing = negative g.
        // Fast, that is a small angle; slow, a big one - and pulling hard when slow stalls the wing.
        float area = WingArea * (1f - 0.75f * Fold);
        float q = 0.5f * Atmosphere.DensityOrDefault * speed * speed;
        // Centred, the bird flies like a trimmed glider: enough lift to keep the path straight, plus a
        // little more when faster than its trim speed (it eases into a climb) and less when slower.
        float pathCos = Mathf.Sqrt(Mathf.Max(0f, 1f - flow.Y * flow.Y));
        float load = (pathCos + Mathf.Clamp((speed - TrimSpeed) * 0.035f, -0.6f, 0.8f)) / Mathf.Max(Mathf.Cos(_bank), 0.4f);
        load = Mathf.Clamp(load, 0f, 2.5f);
        load -= s.Pitch * (s.Pitch < 0f ? MaxPullG - 1f : 3f);
        float alphaCommand = load * BirdMass * Gravity / Mathf.Max(q * area * LiftSlope, 0.01f);
        float maxAlpha = s.Pitch < -0.1f ? Mathf.Lerp(TrimAlpha, StallAlpha + PullAlpha, -s.Pitch) : TrimAlpha;
        alphaCommand = Mathf.Clamp(alphaCommand, -DiveAlpha, maxAlpha);

        // ---- attitude: nose into the airflow at the commanded angle of attack (weathervane);
        // when slow (hovering, taking off) the bird keeps its body level instead.
        Basis banked = PathBasis(flow, right).Rotated(flow, _bank);
        Basis path = banked.Rotated(banked.X, alphaCommand);
        Vector3 heading = forward with { Y = 0f };
        if (heading.LengthSquared() < 0.01f)
            heading = up with { Y = 0f };
        if (heading.LengthSquared() < 0.0001f)
            heading = Vector3.Forward;
        Basis level = Basis.LookingAt(heading.Normalized(), Vector3.Up);
        level = level.Rotated(-level.Z, _bank * 0.6f);
        level = level.Rotated(level.X, Mathf.DegToRad(12f) - s.Pitch * Mathf.DegToRad(30f));
        float fast = Mathf.SmoothStep(2.5f, 7f, speed);
        var targetAttitude = new Quaternion(level).Slerp(new Quaternion(path), fast);
        var attitude = new Quaternion(body).Slerp(targetAttitude, 1f - Mathf.Exp(-12f * dt));
        // Slow flight: steer the heading directly with roll + yaw (like a bird turning on the spot).
        if (fast < 1f)
            attitude = new Quaternion(Vector3.Up, -(s.Roll + s.Yaw) * 2f * (1f - fast) * dt) * attitude;
        body = new Basis(attitude.Normalized());
        GlobalBasis = body;
        forward = -body.Z;
        up = body.Y;
        right = body.X;

        // ---- aerodynamics
        // In flight the wing is where the bird wants it (the visible body only smooths towards it);
        // when slow it is wherever the body points relative to the air.
        float alpha = Mathf.Lerp(Mathf.Atan2(-air.Dot(up), air.Dot(forward)), alphaCommand, fast);
        AngleOfAttack = alpha;
        float cl = LiftCoefficient(alpha);
        Vector3 liftDir = (up - flow * up.Dot(flow));
        liftDir = liftDir.LengthSquared() > 0.0001f ? liftDir.Normalized() : up;
        liftDir = liftDir.Lerp(banked.Y, fast).Normalized();
        float sinAlpha = Mathf.Sin(alpha);
        float cd = ZeroLiftDrag * (1f - 0.6f * Fold) + InducedDrag * cl * cl + 1.1f * sinAlpha * sinAlpha;
        Vector3 force = liftDir * (q * area * cl) - flow * (q * (area * cd + BodyDragArea));

        // ---- flapping: a push on every downstroke
        float effort = Tucked ? 0f : s.Throttle * (Stamina > 0f ? 1f : 0.25f);
        FlapEffort = Mathf.Lerp(FlapEffort, effort, 1f - Mathf.Exp(-6f * dt));
        float frequency = 2.2f + 3.3f * FlapEffort;
        float previous = _flapPhase;
        _flapPhase = Mathf.Wrap(_flapPhase + Mathf.Tau * frequency * dt, 0f, Mathf.Tau);
        if (previous < Mathf.Pi * 0.5f && _flapPhase >= Mathf.Pi * 0.5f && FlapEffort > 0.15f)
            _audio.Flap(FlapEffort);
        float stroke = Mathf.Max(0f, -Mathf.Cos(_flapPhase)) * Mathf.Pi; // averages to 1
        float thrust = Mathf.Clamp(1f - speed / FlapTopSpeed, 0.15f, 1f);
        // Slow, flapping holds the bird up; fast, the wings do that and flapping mostly pushes it along.
        force += (up * (0.75f * (1f - 0.7f * fast)) + forward * (0.65f * thrust)) * (FlapEffort * FlapStrength * BirdMass * Gravity * stroke * (1f - Fold));
        Stamina = Mathf.Clamp(Stamina + (effort > 0.1f ? -effort * 0.07f : 0.06f) * dt, 0f, 1f);

        if (powerFlap)
        {
            Velocity += (up * 0.8f + forward * 0.6f).Normalized() * 4f;
            Stamina = Mathf.Max(0f, Stamina - 0.08f);
            _powerCooldown = 0.3f;
            _flapPhase = Mathf.Pi * 0.5f;
            FlapEffort = 1f;
            _audio.Flap(1.2f);
        }

        // Tail rudder.
        force += right * (s.Yaw * 4f * BirdMass);
        Velocity += (force / BirdMass + Vector3.Down * Gravity) * dt;

        Move(s, dt);
    }

    private void Move(Sticks s, float dt)
    {
        Vector3 before = Velocity;
        MoveAndSlide();

        float impact = 0f;
        Vector3 normal = Vector3.Up;
        bool floor = false;
        for (int i = 0; i < GetSlideCollisionCount(); i++)
        {
            Vector3 n = GetSlideCollision(i).GetNormal();
            float into = -before.Dot(n);
            floor |= n.Y > 0.65f;
            if (into > impact)
            {
                impact = into;
                normal = n;
            }
        }
        if (impact > SplatSpeed)
            Splat(before, normal);
        else if (floor && Velocity.Length() < 10f && s.Throttle < 0.35f)
            Land();
        else if (floor)
            Velocity *= 1f - Mathf.Min(1f, 2.5f * dt); // skidding along on its belly
    }

    private void UpdateStunned(float dt)
    {
        _stun -= dt;
        Fold = Mathf.MoveToward(Fold, 0.6f, dt * 3f);
        FlapEffort = 0f;
        Velocity += Vector3.Down * Gravity * dt;
        Velocity *= 1f - 0.4f * dt;
        GlobalBasis = (new Basis(new Quaternion(_tumble.Normalized(), _tumble.Length() * dt)) * GlobalBasis).Orthonormalized();
        _tumble *= 1f - 1.5f * dt;

        Vector3 before = Velocity;
        MoveAndSlide();
        bool floor = false;
        for (int i = 0; i < GetSlideCollisionCount(); i++)
        {
            Vector3 n = GetSlideCollision(i).GetNormal();
            floor |= n.Y > 0.65f;
            if (-before.Dot(n) > 2f)
                Velocity = before.Bounce(n) * 0.3f;
        }
        if (_stun <= 0f)
        {
            if (floor || GroundBelow(Radius + 0.3f))
                Land();
            else
                Recover();
        }
    }

    private void Splat(Vector3 velocity, Vector3 normal)
    {
        State = BirdState.Stunned;
        _stun = 1.4f;
        Splats++;
        Velocity = velocity.Bounce(normal) * 0.3f;
        _tumble = new Vector3(_rng.RandfRange(-1f, 1f), _rng.RandfRange(-1f, 1f), _rng.RandfRange(-1f, 1f)).Normalized() * 14f;
        _feathers.GlobalPosition = GlobalPosition;
        _feathers.Restart();
        _audio.Thump(Mathf.Clamp(velocity.Length() / 25f, 0.3f, 1f));
    }

    private void Land()
    {
        State = BirdState.Perched;
        Vector3 forward = -GlobalBasis.Z with { Y = 0f };
        if (forward.LengthSquared() > 0.01f)
            _yaw = Mathf.Atan2(-forward.X, -forward.Z);
        GlobalBasis = Basis.FromEuler(new Vector3(0f, _yaw, 0f));
        Velocity = Vector3.Zero;
        _bank = 0f;
        _perchGrace = 0.4f; // landing with some throttle still up must not hop straight off again
    }

    /// <summary>Back in control, upright, gliding in the direction we were facing.</summary>
    private void Recover()
    {
        State = BirdState.Flying;
        Vector3 forward = -GlobalBasis.Z with { Y = 0f };
        if (forward.LengthSquared() < 0.01f)
            forward = Vector3.Forward;
        GlobalBasis = Basis.LookingAt(forward.Normalized(), Vector3.Up);
        Velocity = forward.Normalized() * 6f + Vector3.Up * 2f;
        _bank = 0f;
        Fold = 0f;
    }

    public void ResetToSpawn()
    {
        GlobalTransform = _spawn;
        _yaw = _spawn.Basis.GetEuler().Y;
        Stamina = 1f;
        FlightTime = 0f;
        TopSpeed = 0f;
        Land();
    }

    /// <summary>Sets the wings directly, for a bird that is only shown (menu showcase, physics off).</summary>
    public void Pose(float flap, float phase, float fold) => _visual?.SetInstanceCustomData(0, new Color(flap, phase, fold, 0f));

    /// <summary>Puts the bird in the air at <paramref name="position"/>, flying level along <paramref name="velocity"/> (tests).</summary>
    public void Launch(Vector3 position, Vector3 velocity)
    {
        GlobalPosition = position;
        GlobalBasis = Basis.LookingAt(velocity.Normalized(), Vector3.Up);
        Velocity = velocity;
        State = BirdState.Flying;
        Stamina = 1f;
        Fold = 0f;
        _bank = 0f;
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Frame aligned with the flight path: -Z along the flow, X level to the horizon if possible.</summary>
    private static Basis PathBasis(Vector3 flow, Vector3 fallbackRight)
    {
        Vector3 right = flow.Cross(Vector3.Up);
        if (right.LengthSquared() < 0.04f)
            right = fallbackRight;
        right = (right - flow * right.Dot(flow)).Normalized();
        return new Basis(right, right.Cross(flow), -flow);
    }

    private static float LiftCoefficient(float alpha)
    {
        float a = Mathf.Abs(alpha);
        float stall = StallAlpha;
        float cl = a < stall
            ? LiftSlope * a
            : Mathf.Max(LiftSlope * stall - 2.5f * (a - stall), 0.9f * Mathf.Sin(2f * a));
        return Mathf.Sign(alpha) * Mathf.Min(cl, MaxLift);
    }

    private bool GroundBelow(float distance)
    {
        _ray.From = GlobalPosition;
        _ray.To = GlobalPosition + Vector3.Down * distance;
        return GetWorld3D().DirectSpaceState.IntersectRay(_ray).Count > 0;
    }

    private float MeasureHeight()
    {
        _ray.From = GlobalPosition;
        _ray.To = GlobalPosition + Vector3.Down * 300f;
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(_ray);
        return hit.Count > 0 ? GlobalPosition.Y - ((Vector3)hit["position"]).Y - Radius : 300f;
    }
}
