using Blackline.Cameras;
using Blackline.Controls;
using Blackline.Flight;
using Blackline.Level;
using Blackline.Settings;
using Godot;

namespace Blackline.Drone;

/// <summary>
/// The physical quadcopter. Every physics tick it:
/// 1. runs the flight controller on the gyro and stick inputs,
/// 2. spins the motors up/down with the current battery voltage,
/// 3. applies rotor thrust, rotor drag, prop torques and body drag,
/// 4. drains the battery by the electrical power drawn.
/// Motor order and spin follow Betaflight's Quad-X "props in" layout.
/// </summary>
[GlobalClass]
public partial class DroneBody : RigidBody3D, ICameraTarget
{
    private const float GroundProbeLength = 0.5f;

    [Export] public DroneConfig Config { get; set; }
    [Export] public PidTune Tune { get; set; }
    [Export] public RateProfile Rates { get; set; }
    [Export] public PilotInput Pilot { get; set; }

    public Motor[] Motors { get; private set; }
    public Battery Battery { get; private set; }
    public FlightController FlightController { get; private set; }
    /// <summary>Current stick input. Comes from <see cref="Pilot"/>, or is set externally (AI, tests) when no pilot is assigned.</summary>
    public Sticks Sticks { get; set; }
    public float PropWash { get; private set; }
    public float FlightTime { get; private set; }

    public Vector3 CameraMount => Config.CameraMount;
    public float CameraTilt => Config.CameraTilt;
    public float CameraSize => Config.Wheelbase;
    public CameraMode? PreferredMode => CameraMode.Fpv;

    private Aerodynamics _aero;
    private float[] _outputs;
    private Transform3D _spawn;
    private PhysicsRayQueryParameters3D _groundRay;
    private float _time;
    private bool? _lastArmSwitch;
    private bool? _lastAngleSwitch;
    private bool? _lastTurtleSwitch;
    private bool? _lastAirmodeSwitch;
    // Last seen press counts of controller buttons bound to arm / angle / turtle / airmode.
    private int? _lastArmPresses, _lastAnglePresses, _lastTurtlePresses, _lastAirmodePresses;
    private bool _wasArmed;
    private Vector3 _dragCenter;
    private readonly RandomNumberGenerator _random = new();

    public override void _Ready()
    {
        Config ??= new DroneConfig();
        Tune ??= new PidTune();
        Rates ??= new RateProfile();

        ConfigureRigidBody();
        CreateMotors();

        _aero = new Aerodynamics(Config);
        Battery = new Battery(Config);
        _outputs = new float[Motors.Length];
        _spawn = GlobalTransform;
        _groundRay = new PhysicsRayQueryParameters3D { Exclude = new() { GetRid() } };

        var positions = new Vector3[Motors.Length];
        var spins = new float[Motors.Length];
        for (int i = 0; i < Motors.Length; i++)
        {
            positions[i] = Motors[i].Position;
            spins[i] = Motors[i].SpinDirection;
        }
        FlightController = new FlightController(Tune, Rates, new Mixer(positions, spins), Config.IdleCommand);
        RollImperfections();
    }

    /// <summary>
    /// Every fall after a disarm is a little different, like in real life: the motors coast down at
    /// different rates and the drag acts slightly off-center, so the drone tumbles a bit.
    /// Only used while disarmed, so it never changes how the drone flies.
    /// </summary>
    private void RollImperfections()
    {
        foreach (Motor motor in Motors)
            motor.SpinDownScale = _random.RandfRange(0.85f, 1.25f);

        float spread = Config.DragCenterSpread;
        _dragCenter = new Vector3(
            _random.RandfRange(-spread, spread),
            _random.RandfRange(-spread, spread) * 0.5f,
            _random.RandfRange(-spread, spread));
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        _time += dt;

        HandlePilotCommands();
        if (_wasArmed != FlightController.Armed)
        {
            if (FlightController.Armed)
                ClearImperfections();
            else
                RollImperfections();
        }
        _wasArmed = FlightController.Armed;

        Basis basis = GlobalBasis;
        Basis toLocal = basis.Inverse();
        Vector3 localAngularVelocity = toLocal * AngularVelocity;

        FlightController.Update(Sticks, ReadGyro(localAngularVelocity), basis, dt, _outputs);
        for (int i = 0; i < Motors.Length; i++)
            Motors[i].Update(_outputs[i], Battery.Voltage, dt);

        ApplyAerodynamics(basis, toLocal, localAngularVelocity, out float motorCurrent);
        Battery.Update(motorCurrent, dt);

        if (FlightController.Armed)
            FlightTime += dt;
    }

    public void ResetToSpawn()
    {
        FlightController.Disarm();
        foreach (Motor motor in Motors)
            motor.Stop();
        Battery.Reset();
        FlightTime = 0f;

        GlobalTransform = _spawn;
        LinearVelocity = Vector3.Zero;
        AngularVelocity = Vector3.Zero;
    }

    private void ClearImperfections()
    {
        foreach (Motor motor in Motors)
            motor.SpinDownScale = 1f;
        _dragCenter = Vector3.Zero;
    }

    /// <summary>Puts the drone upright where it is, keeping its heading (like picking it up and setting it down).</summary>
    public void ResetInPlace()
    {
        FlightController.Disarm();
        foreach (Motor motor in Motors)
            motor.Stop();

        Vector3 forward = -GlobalBasis.Z with { Y = 0f };
        if (forward.LengthSquared() < 0.01f)
            forward = GlobalBasis.Y with { Y = 0f }; // nose pointing straight up/down: use the belly direction
        Basis upright = Basis.LookingAt(forward.Normalized(), Vector3.Up);

        // Set it down on whatever is below, or keep the height if nothing is close.
        Vector3 position = GlobalPosition;
        _groundRay.From = position + Vector3.Up;
        _groundRay.To = position + Vector3.Down * 2f;
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(_groundRay);
        if (hit.Count > 0)
            position = (Vector3)hit["position"] + Vector3.Up * (Config.Wheelbase * 0.3f);

        GlobalTransform = new Transform3D(upright, position);
        LinearVelocity = Vector3.Zero;
        AngularVelocity = Vector3.Zero;
    }

    /// <summary>
    /// Gyro as the flight controller sees it: the true rotation rate plus frame
    /// vibration from the props, which grows with motor speed.
    /// </summary>
    private Vector3 ReadGyro(Vector3 trueRate)
    {
        float vibration = 0f;
        foreach (Motor motor in Motors)
            vibration += motor.NormalizedSpeed / Motors.Length;

        float noise = Mathf.DegToRad(Config.GyroNoise) * (0.1f + vibration);
        return trueRate + new Vector3(_random.Randfn(), _random.Randfn(), _random.Randfn()) * noise;
    }

    private void HandlePilotCommands()
    {
        if (Pilot != null)
            Sticks = Pilot.Sticks;

        FlightController fc = FlightController;

        if (Input.IsActionJustPressed("reset_drone"))
            ResetToSpawn();
        if (Input.IsActionJustPressed("reset_in_place"))
            ResetInPlace();
        if (Input.IsActionJustPressed("turtle") || Pressed(Pilot?.TurtlePresses, ref _lastTurtlePresses))
        {
            if (fc.Armed)
                fc.ExitTurtle();
            else
                fc.TurtleRequested = !fc.TurtleRequested;
        }
        if (Input.IsActionJustPressed("flight_mode") || Pressed(Pilot?.AnglePresses, ref _lastAnglePresses))
            fc.Mode = fc.Mode == FlightMode.Acro ? FlightMode.Angle : FlightMode.Acro;
        if (Input.IsActionJustPressed("airmode") || Pressed(Pilot?.AirmodePresses, ref _lastAirmodePresses))
            fc.AirmodeEnabled = !fc.AirmodeEnabled;

        // Radio switches act on change only (like Betaflight): a switch that is already
        // on at startup must be cycled before it arms, and keys can still override.
        bool? angleSwitch = Pilot?.AngleSwitch;
        if (angleSwitch.HasValue && angleSwitch != _lastAngleSwitch)
            fc.Mode = angleSwitch.Value ? FlightMode.Angle : FlightMode.Acro;
        _lastAngleSwitch = angleSwitch;

        bool? turtleSwitch = Pilot?.TurtleSwitch;
        if (turtleSwitch.HasValue && turtleSwitch != _lastTurtleSwitch)
        {
            if (!fc.Armed)
                fc.TurtleRequested = turtleSwitch.Value;
            else if (!turtleSwitch.Value)
                fc.ExitTurtle();
        }
        _lastTurtleSwitch = turtleSwitch;

        bool? airmodeSwitch = Pilot?.AirmodeSwitch;
        if (airmodeSwitch.HasValue && airmodeSwitch != _lastAirmodeSwitch)
            fc.AirmodeEnabled = airmodeSwitch.Value;
        _lastAirmodeSwitch = airmodeSwitch;

        bool? armSwitch = Pilot?.ArmSwitch;
        bool armPressed = Input.IsActionJustPressed("arm") | Pressed(Pilot?.ArmPresses, ref _lastArmPresses);
        bool switchedOn = armSwitch == true && _lastArmSwitch == false;
        bool switchedOff = armSwitch == false && _lastArmSwitch == true;
        _lastArmSwitch = armSwitch;

        if (fc.Armed && (switchedOff || armPressed))
            fc.Disarm();
        else if (!fc.Armed && (switchedOn || armPressed))
        {
            fc.ArmAngleLimit = UserSettings.ArmAngleLimit;
            fc.TryArm(Sticks, GlobalBasis);
        }
    }

    /// <summary>True when a bound button was pressed since the last check (the first check only records).</summary>
    private static bool Pressed(int? presses, ref int? last)
    {
        bool pressed = presses.HasValue && last.HasValue && presses != last;
        last = presses;
        return pressed;
    }

    private void ApplyAerodynamics(Basis basis, Basis toLocal, Vector3 localAngularVelocity, out float motorCurrent)
    {
        float density = Atmosphere.DensityOrDefault;
        Vector3 localAirVelocity = toLocal * (LinearVelocity - Atmosphere.WindAtOrCalm(GlobalPosition));

        Vector3 torque = Vector3.Zero;
        Vector3 rotorMomentum = Vector3.Zero;
        float washSum = 0f;
        motorCurrent = 0f;

        for (int i = 0; i < Motors.Length; i++)
        {
            Motor motor = Motors[i];
            Vector3 hubVelocity = localAirVelocity + localAngularVelocity.Cross(motor.Position);
            float groundDistance = GroundDistance(basis * motor.Position, -basis.Y);

            RotorForces rotor = _aero.Rotor(i, motor, hubVelocity, groundDistance, density, _time);
            ApplyForce(basis * rotor.Force, basis * motor.Position);

            // Prop drag twists the frame against the spin; so does spinning the rotor up.
            float spinAxisTorque = -motor.SpinDirection * (rotor.DragTorque + Config.RotorInertia * motor.OmegaRate);
            torque += new Vector3(0f, spinAxisTorque, 0f);
            rotorMomentum += new Vector3(0f, motor.SpinDirection * Config.RotorInertia * motor.Omega, 0f);
            washSum += rotor.WashIntensity;

            float shaftPower = _aero.StaticThrust(motor.Omega) * Config.TorqueToThrust * Mathf.Abs(motor.Omega);
            motorCurrent += shaftPower / (Config.DriveEfficiency * Mathf.Max(Battery.Voltage, 1f));
        }

        // Gyroscopic precession of the spinning rotors.
        torque -= localAngularVelocity.Cross(rotorMomentum);

        ApplyTorque(basis * torque);
        ApplyForce(basis * _aero.BodyDrag(localAirVelocity, density), basis * _dragCenter);
        PropWash = washSum / Motors.Length;
    }

    private float GroundDistance(Vector3 offset, Vector3 down)
    {
        _groundRay.From = GlobalPosition + offset;
        _groundRay.To = _groundRay.From + down * GroundProbeLength;
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(_groundRay);
        return hit.Count > 0 ? _groundRay.From.DistanceTo((Vector3)hit["position"]) : float.PositiveInfinity;
    }

    private void ConfigureRigidBody()
    {
        Mass = Config.Mass;
        Inertia = Config.Inertia;
        CenterOfMassMode = CenterOfMassModeEnum.Custom;
        CenterOfMass = Vector3.Zero;
        LinearDampMode = DampMode.Replace;
        AngularDampMode = DampMode.Replace;
        LinearDamp = 0f;
        AngularDamp = 0f;
        CanSleep = false;
        ContinuousCd = true;
    }

    private void CreateMotors()
    {
        float offset = Config.Wheelbase / (2f * Mathf.Sqrt2);
        float y = Config.PropHeight;
        Motors = new[]
        {
            new Motor(Config, new Vector3(offset, y, offset), -1f),   // 1: rear right, CW
            new Motor(Config, new Vector3(offset, y, -offset), 1f),   // 2: front right, CCW
            new Motor(Config, new Vector3(-offset, y, offset), 1f),   // 3: rear left, CCW
            new Motor(Config, new Vector3(-offset, y, -offset), -1f), // 4: front left, CW
        };
    }
}
