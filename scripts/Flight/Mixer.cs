using Godot;

namespace Blackline.Flight;

/// <summary>
/// Quad-X mixer with Betaflight-style airmode: when a correction does not fit
/// between 0 and 1, throttle is shifted (and the mix scaled) instead of clipping,
/// so the drone keeps full authority at zero and full throttle.
/// </summary>
public class Mixer
{
    private readonly Vector3[] _factors; // per motor: (roll, pitch, yaw)

    public int MotorCount => _factors.Length;

    /// <summary>How motor <paramref name="index"/> responds to (roll, pitch, yaw) demand, each -1..1.</summary>
    public Vector3 Factor(int index) => _factors[index];

    /// <param name="positions">Motor positions relative to the center of mass (local space, -Z forward).</param>
    /// <param name="spinDirections">+1 = counter-clockwise seen from above.</param>
    public Mixer(Vector3[] positions, float[] spinDirections)
    {
        float maxX = 0f, maxZ = 0f;
        foreach (Vector3 p in positions)
        {
            maxX = Mathf.Max(maxX, Mathf.Abs(p.X));
            maxZ = Mathf.Max(maxZ, Mathf.Abs(p.Z));
        }

        _factors = new Vector3[positions.Length];
        for (int i = 0; i < positions.Length; i++)
        {
            _factors[i] = new Vector3(
                -positions[i].X / maxX,  // roll right: push the left motors
                positions[i].Z / maxZ,   // pitch forward: push the rear motors
                spinDirections[i]);      // yaw right: push the CCW props (their drag twists the frame clockwise)
        }
    }

    /// <param name="demand">Normalised (roll, pitch, yaw) demand from the PID loop.</param>
    /// <param name="outputs">Receives motor commands in 0..1.</param>
    public void Mix(float throttle, Vector3 demand, bool airmode, float[] outputs)
    {
        float min = float.MaxValue, max = float.MinValue;
        for (int i = 0; i < _factors.Length; i++)
        {
            outputs[i] = _factors[i].Dot(demand);
            min = Mathf.Min(min, outputs[i]);
            max = Mathf.Max(max, outputs[i]);
        }

        float range = max - min;
        if (range > 1f)
        {
            for (int i = 0; i < outputs.Length; i++)
                outputs[i] /= range;
            min /= range;
            max /= range;
        }

        // Like Betaflight: without airmode the mix is only shifted at high throttle, so at
        // low throttle the motors can't slow below idle and control becomes weak and one-sided.
        if (airmode || throttle > 0.5f)
            throttle = Mathf.Clamp(throttle, -min, Mathf.Max(-min, 1f - max));

        for (int i = 0; i < outputs.Length; i++)
            outputs[i] = Mathf.Clamp(throttle + outputs[i], 0f, 1f);
    }
}
