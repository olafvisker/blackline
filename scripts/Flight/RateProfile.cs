using Godot;

namespace Blackline.Flight;

/// <summary>
/// Betaflight "Actual" rates: center sensitivity and max rate in deg/s,
/// expo only moves the bend of the curve between them.
/// </summary>
[GlobalClass]
public partial class RateProfile : Resource
{
    [ExportGroup("Roll")]
    [Export] public float RollCenter { get; set; } = 180f;
    [Export] public float RollMax { get; set; } = 670f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float RollExpo { get; set; } = 0.5f;

    [ExportGroup("Pitch")]
    [Export] public float PitchCenter { get; set; } = 180f;
    [Export] public float PitchMax { get; set; } = 670f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float PitchExpo { get; set; } = 0.5f;

    [ExportGroup("Yaw")]
    [Export] public float YawCenter { get; set; } = 180f;
    [Export] public float YawMax { get; set; } = 500f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float YawExpo { get; set; } = 0.4f;

    public float RollRate(float stick) => ActualRate(stick, RollCenter, RollMax, RollExpo);
    public float PitchRate(float stick) => ActualRate(stick, PitchCenter, PitchMax, PitchExpo);
    public float YawRate(float stick) => ActualRate(stick, YawCenter, YawMax, YawExpo);

    /// <summary>Returns the requested rotation rate in rad/s.</summary>
    private static float ActualRate(float stick, float center, float max, float expo)
    {
        float x = Mathf.Clamp(stick, -1f, 1f);
        float x5 = x * x * x * x * x;
        float expoCurve = Mathf.Abs(x) * (x5 * expo + x * (1f - expo));
        float degreesPerSecond = x * center + Mathf.Max(0f, max - center) * expoCurve;
        return Mathf.DegToRad(degreesPerSecond);
    }
}
