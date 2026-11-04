using Godot;

namespace Blackline.Drone;

/// <summary>Forces and torques produced by one rotor, in drone-local space.</summary>
public struct RotorForces
{
    public Vector3 Force;
    public float Thrust;
    /// <summary>Aerodynamic drag torque magnitude of the prop (N*m).</summary>
    public float DragTorque;
    /// <summary>0..1, how deep the rotor is in its own wake (prop wash / vortex ring state).</summary>
    public float WashIntensity;
}

/// <summary>
/// Aerodynamic model of the airframe and propellers.
/// Rotor: static thrust T = kT*w^2, reduced by axial inflow (advance ratio),
/// boosted near the ground (Cheeseman-Bennett), disturbed in its own wake,
/// and opposed in-plane by rotor drag proportional to w * v.
/// Body: quadratic drag with a different area per axis.
/// </summary>
public class Aerodynamics
{
    // Real props keep producing a little thrust beyond their geometric pitch speed.
    private const float PitchSpeedMargin = 1.15f;
    private const float MaxGroundEffect = 1.25f;
    private const float MaxWashThrustLoss = 0.3f;
    // Per-rotor random part of the wash loss. Kept small: it is differential between the rotors
    // and turns straight into a shake of the frame when it is large.
    private const float WashTurbulence = 0.06f;
    private const float WashTurbulenceHz = 7f;
    // Air bouncing back off the ground makes low hovering and landings unsteady.
    private const float GroundTurbulence = 0.15f;
    private const float GroundTurbulenceHz = 20f;
    // Props are shaped for one direction; spun backwards (turtle mode) they push much less.
    private const float ReverseThrustEfficiency = 0.65f;

    private readonly DroneConfig _config;
    private readonly float _thrustCoefficient;
    private readonly FastNoiseLite _turbulence = new() { NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Frequency = 1f };

    public Aerodynamics(DroneConfig config)
    {
        _config = config;
        _thrustCoefficient = config.MaxThrust / (config.MaxOmega * config.MaxOmega);
        _turbulence.Seed = (int)GD.Randi();
    }

    /// <summary>Thrust in still air, used for power draw.</summary>
    public float StaticThrust(float omega) => _thrustCoefficient * omega * omega;

    /// <param name="index">Rotor index, used to decorrelate turbulence.</param>
    /// <param name="airVelocity">Velocity of the rotor hub relative to the air (local space).</param>
    /// <param name="groundDistance">Distance along the rotor axis to the ground, or +inf.</param>
    public RotorForces Rotor(int index, Motor motor, Vector3 airVelocity, float groundDistance, float density, float time)
    {
        if (motor.Omega < 0f)
            return ReversedRotor(motor, density);

        float omega = motor.Omega;
        float densityRatio = density / Level.Atmosphere.SeaLevelDensity;
        float thrust = StaticThrust(omega) * densityRatio;

        // Axial inflow: climbing pushes air into the prop and unloads it.
        float axialSpeed = airVelocity.Y;
        float zeroThrustSpeed = omega / Mathf.Tau * _config.PropPitch * PitchSpeedMargin;
        if (zeroThrustSpeed > 0.1f)
        {
            // Faster than the pitch speed the prop windmills: thrust turns into braking drag, but
            // more rpm still means more thrust (blade element: T ~ v*w - v^2), so a flight
            // controller keeps authority right after a punch-out and chop instead of floating.
            float advance = axialSpeed / zeroThrustSpeed;
            thrust *= advance <= 1f ? Mathf.Min(1f - advance, 1.3f) : advance * (1f - advance);
        }

        thrust *= GroundEffect(groundDistance);

        float nearGround = Mathf.Clamp(1f - groundDistance / (_config.PropDiameter * 1.5f), 0f, 1f);
        if (nearGround > 0f)
            thrust *= 1f + GroundTurbulence * nearGround * _turbulence.GetNoise2D(time * GroundTurbulenceHz, index * 37f + 500f);

        var inPlane = new Vector3(airVelocity.X, 0f, airVelocity.Z);
        float washIntensity = WashIntensity(thrust, density, -axialSpeed, inPlane.Length());
        if (washIntensity > 0f)
        {
            float gust = _turbulence.GetNoise2D(time * WashTurbulenceHz, index * 37f);
            float loss = washIntensity * (MaxWashThrustLoss + WashTurbulence * gust);
            thrust *= 1f - loss;
        }

        Vector3 rotorDrag = -_config.RotorDragCoefficient * omega * inPlane;

        return new RotorForces
        {
            Force = new Vector3(rotorDrag.X, thrust, rotorDrag.Z),
            Thrust = thrust,
            DragTorque = thrust * _config.TorqueToThrust,
            WashIntensity = washIntensity,
        };
    }

    /// <summary>Reversed prop (turtle mode): weak thrust towards the bottom of the drone.</summary>
    private RotorForces ReversedRotor(Motor motor, float density)
    {
        float thrust = -StaticThrust(motor.Omega) * ReverseThrustEfficiency * density / Level.Atmosphere.SeaLevelDensity;
        return new RotorForces
        {
            Force = new Vector3(0f, thrust, 0f),
            Thrust = thrust,
            DragTorque = -StaticThrust(motor.Omega) * _config.TorqueToThrust,
        };
    }

    /// <summary>Quadratic body drag (local space).</summary>
    public Vector3 BodyDrag(Vector3 airVelocity, float density)
    {
        float speed = airVelocity.Length();
        return -0.5f * density * speed * (_config.DragArea * airVelocity);
    }

    private float GroundEffect(float distance)
    {
        float radius = _config.PropRadius;
        float height = Mathf.Max(distance, radius * 0.75f);
        float ratio = radius / (4f * height);
        return Mathf.Min(1f / (1f - ratio * ratio), MaxGroundEffect);
    }

    /// <summary>
    /// Vortex ring state / prop wash: strongest when descending at about the
    /// hover induced velocity with little sideways speed to escape the wake.
    /// </summary>
    private float WashIntensity(float thrust, float density, float descentSpeed, float sidewaysSpeed)
    {
        if (thrust < 0.05f || descentSpeed <= 0f)
            return 0f;

        float inducedVelocity = Mathf.Sqrt(thrust / (2f * density * _config.PropDiskArea));
        float descentRatio = descentSpeed / inducedVelocity;
        float inWake = Mathf.Clamp(1f - Mathf.Abs(descentRatio - 1f) / 0.8f, 0f, 1f);
        float trapped = Mathf.Clamp(1f - sidewaysSpeed / inducedVelocity, 0f, 1f);
        return inWake * trapped;
    }
}
