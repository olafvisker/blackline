namespace Blackline.Flight;

/// <summary>Pilot stick positions. Throttle 0..1, other axes -1..1 (right / forward / right = positive).</summary>
public struct Sticks
{
    public float Throttle;
    public float Roll;
    public float Pitch;
    public float Yaw;
}
