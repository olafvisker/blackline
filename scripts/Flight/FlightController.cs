using Godot;

namespace Blackline.Flight;

public enum FlightMode
{
    /// <summary>Rate mode: sticks command rotation rates, nothing self-levels.</summary>
    Acro,
    /// <summary>Self-level: sticks command tilt angles.</summary>
    Angle,
}

/// <summary>
/// Simulated flight controller firmware, modelled after Betaflight:
/// rates -> rate PID loop -> mixer with airmode -> ESC output with motor idle.
/// Axes in here are pilot axes: roll right, pitch forward (nose down), yaw right.
/// </summary>
public class FlightController
{
    private const float ArmThrottleLimit = 0.05f;
    // Betaflight airmode_start_throttle_percent: airmode only kicks in once you have flown.
    private const float AirmodeStartThrottle = 0.25f;
    private const float TurtleDeadband = 0.15f;
    // Betaflight crashflip_expo: softer response near center for gentle flips.
    private const float TurtleExpo = 0.35f;

    private readonly PidTune _tune;
    private readonly RateProfile _rates;
    private readonly Mixer _mixer;
    private readonly float _idleOutput;
    private readonly PidController[] _pids;
    private readonly float[] _mix;
    private bool _airmodeLatched;

    public bool Armed { get; private set; }
    /// <summary>
    /// Airmode keeps full stabilisation and control at zero throttle (needed for flips
    /// and dives). Without it the motors just idle at low throttle, like a real quad.
    /// </summary>
    public bool AirmodeEnabled { get; set; } = true;
    /// <summary>True while armed with airmode enabled and the throttle has been raised since arming.</summary>
    public bool AirmodeActive { get; private set; }
    public FlightMode Mode { get; set; } = FlightMode.Acro;
    /// <summary>Turtle mode (flip over after crash) is used for the next arming.</summary>
    public bool TurtleRequested { get; set; }
    /// <summary>Armed in turtle mode: sticks spin motors in reverse to flip the drone back over.</summary>
    public bool TurtleActive { get; private set; }
    /// <summary>Arming is refused when the drone is tilted more than this (deg). 180 = never refuse.</summary>
    public float ArmAngleLimit { get; set; } = 180f;
    public string ArmBlockReason { get; private set; } = "";
    /// <summary>Requested (roll, pitch, yaw) rates in rad/s.</summary>
    public Vector3 Setpoint { get; private set; }

    public FlightController(PidTune tune, RateProfile rates, Mixer mixer, float idleOutput)
    {
        _tune = tune;
        _rates = rates;
        _mixer = mixer;
        _idleOutput = idleOutput;
        _mix = new float[mixer.MotorCount];
        _pids = new PidController[3];
        for (int i = 0; i < 3; i++)
            _pids[i] = new PidController(tune.DTermCutoffHz, tune.FeedForwardCutoffHz, tune.ITermRelaxCutoffHz);
    }

    public bool TryArm(Sticks sticks, Basis attitude)
    {
        float tilt = Mathf.RadToDeg(attitude.Y.AngleTo(Vector3.Up));
        if (tilt > ArmAngleLimit && !TurtleRequested)
            ArmBlockReason = "ANGLE (use turtle mode)";
        else
            ArmBlockReason = "";

        if (ArmBlockReason != "")
            return false;

        Armed = true;
        TurtleActive = TurtleRequested;
        AirmodeActive = false;
        _airmodeLatched = false;
        foreach (PidController pid in _pids)
            pid.Reset();
        return true;
    }

    /// <summary>
    /// Leaves turtle mode and flies normally again without disarming (like switching the
    /// crashflip switch off in Betaflight). Turtle can only be entered by arming with it requested.
    /// </summary>
    public void ExitTurtle()
    {
        TurtleRequested = false;
        if (!TurtleActive)
            return;

        TurtleActive = false;
        _airmodeLatched = false;
        foreach (PidController pid in _pids)
            pid.Reset();
    }

    public void Disarm()
    {
        Armed = false;
        TurtleActive = false;
        AirmodeActive = false;
    }

    /// <param name="angularVelocity">Gyro reading: body angular velocity in local space (rad/s).</param>
    /// <param name="attitude">Body orientation (for angle mode and arming checks).</param>
    /// <param name="outputs">Receives ESC outputs 0..1, one per motor.</param>
    public void Update(Sticks sticks, Vector3 angularVelocity, Basis attitude, float delta, float[] outputs)
    {
        if (!Armed)
        {
            System.Array.Fill(outputs, 0f);
            return;
        }

        if (TurtleActive)
        {
            TurtleOutputs(sticks, outputs);
            return;
        }

        // Like Betaflight, airmode waits until the throttle has been raised once after arming,
        // so touching the sticks on the ground right after arming does not make the drone flip.
        _airmodeLatched |= sticks.Throttle > AirmodeStartThrottle;
        AirmodeActive = AirmodeEnabled && _airmodeLatched;

        // Godot: +X right, +Y up, -Z forward. Convert the gyro to pilot axes.
        var gyro = new Vector3(-angularVelocity.Z, -angularVelocity.X, -angularVelocity.Y);
        Setpoint = Mode == FlightMode.Angle ? AngleSetpoint(sticks, attitude) : RateSetpoint(sticks);

        bool integrate = AirmodeActive || sticks.Throttle > ArmThrottleLimit;
        var demand = new Vector3(
            _pids[0].Update(Setpoint.X, gyro.X, Gains(0), integrate, delta),
            _pids[1].Update(Setpoint.Y, gyro.Y, Gains(1), integrate, delta),
            _pids[2].Update(Setpoint.Z, gyro.Z, Gains(2), integrate, delta));

        // Mix in the (roughly) thrust-linear domain, then map back to motor commands.
        float linear = _tune.ThrustLinearization;
        float throttle = linear * sticks.Throttle * sticks.Throttle + (1f - linear) * sticks.Throttle;
        _mixer.Mix(throttle, demand, AirmodeActive, _mix);

        for (int i = 0; i < outputs.Length; i++)
            outputs[i] = _idleOutput + (1f - _idleOutput) * ToMotorCommand(_mix[i], linear);
    }

    /// <summary>
    /// Betaflight "flip over after crash": the motors on the side the roll/pitch stick
    /// points to spin backwards, lifting that side until the drone tips over.
    /// </summary>
    private void TurtleOutputs(Sticks sticks, float[] outputs)
    {
        var stick = new Vector2(sticks.Roll, sticks.Pitch);
        float deflection = Mathf.Clamp((stick.Length() - TurtleDeadband) / (1f - TurtleDeadband), 0f, 1f);
        deflection = (1f - TurtleExpo) * deflection + TurtleExpo * deflection * deflection * deflection;
        Vector2 direction = stick.Normalized();

        // Straight roll/pitch drives the two motors on that side, a diagonal stick the one motor in that corner.
        for (int i = 0; i < outputs.Length; i++)
        {
            Vector3 factor = _mixer.Factor(i);
            float alignment = factor.X * direction.X + factor.Y * direction.Y;
            outputs[i] = -deflection * Mathf.Clamp(alignment, 0f, 1f);
        }
    }

    /// <summary>Inverse of thrust = L*cmd^2 + (1-L)*cmd: steeper near zero, flatter near full.</summary>
    private static float ToMotorCommand(float thrust, float linear)
    {
        if (linear <= 0f)
            return thrust;
        float b = (1f - linear) / (2f * linear);
        return Mathf.Sqrt(thrust / linear + b * b) - b;
    }

    private Vector3 RateSetpoint(Sticks sticks) => new(
        _rates.RollRate(sticks.Roll),
        _rates.PitchRate(sticks.Pitch),
        _rates.YawRate(sticks.Yaw));

    private Vector3 AngleSetpoint(Sticks sticks, Basis attitude)
    {
        // World up seen from the body tells us how far we are rolled / pitched.
        Vector3 up = attitude.Inverse() * Vector3.Up;
        float roll = Mathf.Atan2(-up.X, up.Y);
        float pitch = Mathf.Atan2(up.Z, up.Y);

        float maxAngle = Mathf.DegToRad(_tune.MaxAngle);
        return new Vector3(
            (sticks.Roll * maxAngle - roll) * _tune.AngleStrength,
            (sticks.Pitch * maxAngle - pitch) * _tune.AngleStrength,
            _rates.YawRate(sticks.Yaw));
    }

    private PidGains Gains(int axis) => new(
        _tune.P[axis], _tune.I[axis], _tune.D[axis], _tune.FeedForward[axis], _tune.IntegralLimit,
        Mathf.DegToRad(_tune.ITermRelaxThreshold));
}
