using Godot;

namespace Blackline.Flight;

/// <summary>
/// Rate-loop gains per axis. Error is in rad/s, output is a normalised motor
/// mix demand, so gains are independent of the drone's size and power.
/// </summary>
[GlobalClass]
public partial class PidTune : Resource
{
    /// <summary>X = roll, Y = pitch, Z = yaw.</summary>
    [Export] public Vector3 P { get; set; } = new(0.055f, 0.057f, 0.15f);
    [Export] public Vector3 I { get; set; } = new(0.35f, 0.37f, 0.8f);
    [Export] public Vector3 D { get; set; } = new(0.0004f, 0.00042f, 0f);
    /// <summary>Feedforward on the setpoint change (per rad/s^2).</summary>
    [Export] public Vector3 FeedForward { get; set; } = new(0.001f, 0.001f, 0.004f);
    /// <summary>
    /// Betaflight thrust_linear (0..0.7): thrust grows with rpm squared, so near idle the same
    /// motor command change gives far less torque. This boosts the mix at low motor speed.
    /// </summary>
    [Export(PropertyHint.Range, "0,0.7,0.01")] public float ThrustLinearization { get; set; } = 0.4f;
    [Export] public float IntegralLimit { get; set; } = 0.3f;
    [Export] public float DTermCutoffHz { get; set; } = 90f;
    [Export] public float FeedForwardCutoffHz { get; set; } = 30f;

    [ExportGroup("I-Term Relax")]
    [Export] public float ITermRelaxCutoffHz { get; set; } = 15f;
    /// <summary>Setpoint change (deg/s) above which the integrator is fully paused.</summary>
    [Export] public float ITermRelaxThreshold { get; set; } = 40f;

    [ExportGroup("Angle Mode")]
    [Export] public float MaxAngle { get; set; } = 55f;
    /// <summary>Requested rate per radian of attitude error (1/s).</summary>
    [Export] public float AngleStrength { get; set; } = 7f;
}
