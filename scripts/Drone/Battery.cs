using Godot;

namespace Blackline.Drone;

/// <summary>
/// LiPo pack with a state-of-charge dependent open-circuit voltage and
/// internal resistance, so the voltage sags under load like a real pack.
/// </summary>
public class Battery
{
    // Resting LiPo cell voltage at 0%, 10%, ... 100% state of charge.
    private static readonly float[] CellVoltageCurve =
        { 3.30f, 3.60f, 3.68f, 3.73f, 3.77f, 3.81f, 3.86f, 3.93f, 4.00f, 4.08f, 4.20f };

    private readonly DroneConfig _config;

    public float StateOfCharge { get; private set; } = 1f;
    public float Current { get; private set; }
    public float Voltage { get; private set; }
    public float ConsumedMah => (1f - StateOfCharge) * _config.CapacityMah;
    public float CellVoltage => Voltage / _config.CellCount;

    public Battery(DroneConfig config)
    {
        _config = config;
        Reset();
    }

    public void Reset()
    {
        StateOfCharge = 1f;
        Current = 0f;
        Voltage = RestingVoltage();
    }

    /// <summary>Draws the given motor current for one time step.</summary>
    public void Update(float motorCurrent, float delta)
    {
        Current = motorCurrent + _config.AvionicsCurrent;

        float capacityAs = _config.CapacityMah * 3.6f; // mAh -> ampere-seconds
        StateOfCharge = Mathf.Max(0f, StateOfCharge - Current * delta / capacityAs);

        Voltage = Mathf.Max(0f, RestingVoltage() - Current * _config.InternalResistance);
    }

    private float RestingVoltage()
    {
        float position = StateOfCharge * (CellVoltageCurve.Length - 1);
        int index = Mathf.Min((int)position, CellVoltageCurve.Length - 2);
        float cell = Mathf.Lerp(CellVoltageCurve[index], CellVoltageCurve[index + 1], position - index);
        return cell * _config.CellCount;
    }
}
