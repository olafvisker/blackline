using Godot;

namespace Blackline.Flight;

/// <summary>
/// One rate-loop axis: P on error, I with clamp, D on measurement (no setpoint
/// kick) and feedforward on the setpoint change, both low-pass filtered.
/// I-term relax (as in Betaflight) pauses the integrator during fast stick
/// moves, which prevents bounce-back at the end of flips and rolls.
/// </summary>
public class PidController
{
    private readonly LowPassFilter _dFilter;
    private readonly LowPassFilter _ffFilter;
    private readonly LowPassFilter _relaxFilter;
    private float _integral;
    private float _lastMeasurement;
    private float _lastSetpoint;

    public PidController(float dCutoffHz, float ffCutoffHz, float relaxCutoffHz)
    {
        _dFilter = new LowPassFilter(dCutoffHz);
        _ffFilter = new LowPassFilter(ffCutoffHz);
        _relaxFilter = new LowPassFilter(relaxCutoffHz);
    }

    public float Update(float setpoint, float measurement, PidGains gains, bool integrate, float delta)
    {
        float error = setpoint - measurement;

        float stickSpeed = Mathf.Abs(setpoint - _relaxFilter.Apply(setpoint, delta));
        float relax = Mathf.Max(0f, 1f - stickSpeed / gains.RelaxThreshold);

        if (integrate)
            _integral = Mathf.Clamp(_integral + gains.I * error * relax * delta, -gains.IntegralLimit, gains.IntegralLimit);
        else
            _integral = 0f;

        float measurementRate = _dFilter.Apply((measurement - _lastMeasurement) / delta, delta);
        float setpointRate = _ffFilter.Apply((setpoint - _lastSetpoint) / delta, delta);
        _lastMeasurement = measurement;
        _lastSetpoint = setpoint;

        return gains.P * error + _integral - gains.D * measurementRate + gains.FeedForward * setpointRate;
    }

    public void Reset(float measurement = 0f)
    {
        _integral = 0f;
        _lastMeasurement = measurement;
        _lastSetpoint = 0f;
        _dFilter.Reset();
        _ffFilter.Reset();
        _relaxFilter.Reset();
    }
}

public readonly record struct PidGains(float P, float I, float D, float FeedForward, float IntegralLimit, float RelaxThreshold);
