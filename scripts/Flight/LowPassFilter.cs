using Godot;

namespace Blackline.Flight;

/// <summary>First-order (PT1) low-pass filter, as used in Betaflight.</summary>
public class LowPassFilter
{
    private readonly float _cutoffHz;

    public float Value { get; private set; }

    public LowPassFilter(float cutoffHz) => _cutoffHz = cutoffHz;

    public float Apply(float input, float delta)
    {
        float rc = 1f / (Mathf.Tau * _cutoffHz);
        Value += (input - Value) * delta / (rc + delta);
        return Value;
    }

    public void Reset(float value = 0f) => Value = value;
}
