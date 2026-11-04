using Godot;

namespace Blackline.Drone;

/// <summary>
/// One brushless motor + prop. Models the RPM response as a first-order lag
/// whose top speed scales with battery voltage (rpm ~ KV * volts).
/// </summary>
public class Motor
{
    private readonly DroneConfig _config;

    /// <summary>Position of the prop hub relative to the center of mass (local space).</summary>
    public Vector3 Position { get; }
    /// <summary>+1 = counter-clockwise seen from above, -1 = clockwise.</summary>
    public float SpinDirection { get; }

    public float Output { get; private set; }
    /// <summary>Angular speed (rad/s).</summary>
    public float Omega { get; private set; }
    /// <summary>Angular acceleration of the last step (rad/s^2).</summary>
    public float OmegaRate { get; private set; }
    public float Rpm => Omega * 60f / Mathf.Tau;
    /// <summary>|Omega| / max, for visuals and sound.</summary>
    public float NormalizedSpeed => Mathf.Abs(Omega) / _config.MaxOmega;
    /// <summary>Multiplies the spin-down time: no two motors coast down at the same rate after a disarm.</summary>
    public float SpinDownScale { get; set; } = 1f;

    public Motor(DroneConfig config, Vector3 position, float spinDirection)
    {
        _config = config;
        Position = position;
        SpinDirection = spinDirection;
    }

    /// <param name="output">ESC output -1..1 (0 = stopped, negative = reversed, used by turtle mode).</param>
    public void Update(float output, float voltage, float delta)
    {
        Output = Mathf.Clamp(output, -1f, 1f);

        float topSpeed = _config.MaxOmega * voltage / _config.ReferenceVoltage;
        float target = Output * topSpeed;
        float timeConstant = Mathf.Abs(target) > Mathf.Abs(Omega) ? _config.SpinUpTime : _config.SpinDownTime * SpinDownScale;

        // Exact discretisation of the first-order lag, stable for any step size.
        float previous = Omega;
        Omega = target + (Omega - target) * Mathf.Exp(-delta / timeConstant);
        OmegaRate = (Omega - previous) / delta;
    }

    public void Stop()
    {
        Output = 0f;
        Omega = 0f;
        OmegaRate = 0f;
    }
}
