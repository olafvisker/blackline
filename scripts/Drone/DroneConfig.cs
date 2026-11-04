using Godot;

namespace Blackline.Drone;

/// <summary>
/// All physical parameters of one drone build. Create one .tres per drone class
/// (5", 3", 7", cinewhoop, ...). Defaults describe a typical 6S 5" freestyle quad.
/// </summary>
[GlobalClass]
public partial class DroneConfig : Resource
{
    [ExportGroup("Frame")]
    [Export] public string DisplayName { get; set; } = "5\" Freestyle";
    /// <summary>All-up weight incl. battery and action cam (kg).</summary>
    [Export] public float Mass { get; set; } = 0.65f;
    /// <summary>Diagonal motor-to-motor distance (m).</summary>
    [Export] public float Wheelbase { get; set; } = 0.225f;
    /// <summary>Height of the prop plane above the center of mass (m).</summary>
    [Export] public float PropHeight { get; set; } = 0.0f;
    /// <summary>Principal moments of inertia (kg*m^2): X = pitch, Y = yaw, Z = roll.</summary>
    [Export] public Vector3 Inertia { get; set; } = new(0.0022f, 0.0040f, 0.0020f);

    [ExportGroup("Body Aerodynamics")]
    /// <summary>Drag coefficient times reference area per local axis (m^2): X = side, Y = top, Z = front.</summary>
    [Export] public Vector3 DragArea { get; set; } = new(0.008f, 0.020f, 0.006f);

    /// <summary>
    /// How far the point where air drag acts is typically off the center of mass (m). Never zero on a real quad
    /// (battery, camera, stack), and it is what makes a disarmed drone tumble instead of falling like a brick.
    /// </summary>
    [Export] public float DragCenterSpread { get; set; } = 0.002f;

    [ExportGroup("Propeller")]
    [Export] public float PropDiameter { get; set; } = 0.127f;
    /// <summary>Geometric pitch (m). 5.1x4.3 prop = 0.109 m.</summary>
    [Export] public float PropPitch { get; set; } = 0.109f;
    [Export] public int PropBlades { get; set; } = 3;
    /// <summary>Reaction torque / thrust (m). Measured on thrust stands: ~0.012 for 5" tri-blades.</summary>
    [Export] public float TorqueToThrust { get; set; } = 0.012f;
    /// <summary>
    /// In-plane rotor drag (H-force + blade flapping) per rad/s and per m/s (N*s/m).
    /// Measured on racing quads as a mass-normalised d = 0.39..0.54 1/s at hover
    /// (Faessler et al. 2018), i.e. coefficient = mass * d / (4 * hover rad/s).
    /// </summary>
    [Export] public float RotorDragCoefficient { get; set; } = 6.5e-5f;
    /// <summary>Rotating inertia of prop + motor bell (kg*m^2).</summary>
    [Export] public float RotorInertia { get; set; } = 9.0e-6f;

    [ExportGroup("Motor")]
    /// <summary>Static thrust of one motor at full command and reference voltage (N). 2306/2207 1950KV @ 6S, 5.1" tri: ~1.9 kgf.</summary>
    [Export] public float MaxThrust { get; set; } = 18.5f;
    /// <summary>Loaded RPM at full command and reference voltage.</summary>
    [Export] public float MaxRpm { get; set; } = 34000f;
    [Export] public float ReferenceVoltage { get; set; } = 24.0f;
    /// <summary>First-order time constants of the RPM response (s).</summary>
    [Export] public float SpinUpTime { get; set; } = 0.015f;
    [Export] public float SpinDownTime { get; set; } = 0.018f;
    /// <summary>Betaflight motor_idle: minimum output while armed (0..1).</summary>
    [Export] public float IdleCommand { get; set; } = 0.055f;
    /// <summary>Electrical-to-mechanical efficiency of motor + ESC.</summary>
    [Export] public float DriveEfficiency { get; set; } = 0.8f;

    [ExportGroup("Battery")]
    [Export] public int CellCount { get; set; } = 6;
    [Export] public float CapacityMah { get; set; } = 1100f;
    /// <summary>Pack + wiring internal resistance (Ohm).</summary>
    [Export] public float InternalResistance { get; set; } = 0.025f;
    /// <summary>Constant draw of FC, VTX and camera (A).</summary>
    [Export] public float AvionicsCurrent { get; set; } = 0.8f;

    [ExportGroup("Sensors")]
    /// <summary>Gyro noise from frame vibration at full motor speed (deg/s, RMS).</summary>
    [Export] public float GyroNoise { get; set; } = 4f;

    [ExportGroup("FPV Camera")]
    /// <summary>Camera lens position relative to the center of mass (m).</summary>
    [Export] public Vector3 CameraMount { get; set; } = new(0f, 0.005f, -0.06f);
    /// <summary>Default camera uptilt (deg).</summary>
    [Export] public float CameraTilt { get; set; } = 30f;

    public float PropRadius => PropDiameter * 0.5f;
    public float PropDiskArea => Mathf.Pi * PropRadius * PropRadius;
    public float MaxOmega => MaxRpm * Mathf.Tau / 60f;
}
