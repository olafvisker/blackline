using Godot;

namespace Blackline.Controls;

/// <summary>
/// One controller axis mapped onto a pilot input. <see cref="Zero"/> is the raw
/// value that means 0 (stick centered / throttle down / switch off) and
/// <see cref="Full"/> the raw value that means 1 (full right / forward / up / on).
/// This handles inverted axes and off-center radios with one formula.
/// </summary>
public struct AxisBinding
{
    public int Axis;
    public float Zero;
    public float Full;

    public AxisBinding(int axis, float zero, float full)
    {
        Axis = axis;
        Zero = zero;
        Full = full;
    }

    public static AxisBinding None => new(-1, 0f, 1f);

    public bool IsBound => Axis >= 0 && !Mathf.IsEqualApprox(Zero, Full);

    public float Read(float[] raw) => IsBound && Axis < raw.Length ? (raw[Axis] - Zero) / (Full - Zero) : 0f;
}

/// <summary>
/// A function on a radio channel, like a mode range in Betaflight's Modes tab: it is active while the
/// channel sits at <see cref="OnValue"/>. Any position of any channel works, so a 3-way switch can
/// drive two functions (e.g. middle = angle, up = airmode). A <see cref="Button"/> springs back by
/// itself, so each press toggles the function instead.
/// </summary>
public struct SwitchBinding
{
    /// <summary>How far (raw units, full travel = 2) the channel may be from the position; fits 6-position switches.</summary>
    public const float Tolerance = 0.25f;

    public int Axis;
    public float OnValue;
    public bool Button;

    public SwitchBinding(int axis, float onValue, bool button = false)
    {
        Axis = axis;
        OnValue = onValue;
        Button = button;
    }

    public static SwitchBinding None => new(-1, 1f);

    public bool IsBound => Axis >= 0;

    public bool InPosition(float[] raw) => IsBound && Axis < raw.Length && Mathf.Abs(raw[Axis] - OnValue) <= Tolerance;
}

/// <summary>Which controller axis drives which stick, saved per device in user://controls.cfg.</summary>
public class ControllerMapping
{
    private const string SavePath = "user://controls.cfg";

    public AxisBinding Throttle;
    public AxisBinding Yaw;
    public AxisBinding Pitch;
    public AxisBinding Roll;
    public SwitchBinding ArmSwitch;
    /// <summary>Flight mode switch: off = acro, on = angle.</summary>
    public SwitchBinding ModeSwitch;
    /// <summary>Turtle mode (flip over after crash) switch.</summary>
    public SwitchBinding TurtleSwitch;
    /// <summary>Airmode switch (on = airmode), like Betaflight's AIR MODE on an aux channel.</summary>
    public SwitchBinding AirmodeSwitch;

    /// <summary>Mode 2 gamepad. Sticks report "up" as -1; the throttle uses only the upper half of the stick.</summary>
    public static ControllerMapping GamepadDefault() => new()
    {
        Throttle = new((int)JoyAxis.LeftY, 0f, -1f),
        Yaw = new((int)JoyAxis.LeftX, 0f, 1f),
        Pitch = new((int)JoyAxis.RightY, 0f, -1f),
        Roll = new((int)JoyAxis.RightX, 0f, 1f),
        ArmSwitch = SwitchBinding.None,
        ModeSwitch = SwitchBinding.None,
        TurtleSwitch = SwitchBinding.None,
        AirmodeSwitch = SwitchBinding.None,
    };

    /// <summary>EdgeTX/OpenTX USB joystick, AETR order: CH1..CH7 = axes 0..6, arm CH5, angle CH6, turtle CH7.</summary>
    public static ControllerMapping RadioDefault() => new()
    {
        Roll = new(0, 0f, 1f),
        Pitch = new(1, 0f, 1f),
        Throttle = new(2, -1f, 1f),
        Yaw = new(3, 0f, 1f),
        ArmSwitch = new(4, 1f),
        ModeSwitch = new(5, 1f),
        TurtleSwitch = new(6, 1f),
        AirmodeSwitch = SwitchBinding.None,
    };

    public static ControllerMapping Load(string deviceName)
    {
        var file = new ConfigFile();
        if (file.Load(SavePath) != Error.Ok || !file.HasSection(deviceName))
            return null;

        return new ControllerMapping
        {
            Throttle = LoadBinding(file, deviceName, "throttle"),
            Yaw = LoadBinding(file, deviceName, "yaw"),
            Pitch = LoadBinding(file, deviceName, "pitch"),
            Roll = LoadBinding(file, deviceName, "roll"),
            ArmSwitch = LoadSwitch(file, deviceName, "arm"),
            ModeSwitch = LoadSwitch(file, deviceName, "mode"),
            TurtleSwitch = LoadSwitch(file, deviceName, "turtle"),
            AirmodeSwitch = LoadSwitch(file, deviceName, "airmode"),
        };
    }

    public void Save(string deviceName)
    {
        var file = new ConfigFile();
        file.Load(SavePath); // keep other devices; a missing file is fine
        SaveBinding(file, deviceName, "throttle", Throttle);
        SaveBinding(file, deviceName, "yaw", Yaw);
        SaveBinding(file, deviceName, "pitch", Pitch);
        SaveBinding(file, deviceName, "roll", Roll);
        SaveSwitch(file, deviceName, "arm", ArmSwitch);
        SaveSwitch(file, deviceName, "mode", ModeSwitch);
        SaveSwitch(file, deviceName, "turtle", TurtleSwitch);
        SaveSwitch(file, deviceName, "airmode", AirmodeSwitch);
        file.Save(SavePath);
    }

    private static AxisBinding LoadBinding(ConfigFile file, string section, string name) => new(
        (int)file.GetValue(section, name + "_axis", -1),
        (float)file.GetValue(section, name + "_zero", 0f),
        (float)file.GetValue(section, name + "_full", 1f));

    /// <summary>Older files stored switches like sticks (zero/full); their "full" end is the on position.</summary>
    private static SwitchBinding LoadSwitch(ConfigFile file, string section, string name)
    {
        int axis = (int)file.GetValue(section, name + "_axis", -1);
        float on = (float)file.GetValue(section, name + "_on", file.GetValue(section, name + "_full", 1f));
        bool button = (bool)file.GetValue(section, name + "_button", false);
        return new SwitchBinding(axis, on, button);
    }

    private static void SaveSwitch(ConfigFile file, string section, string name, SwitchBinding binding)
    {
        foreach (string legacy in new[] { "_zero", "_full" })
        {
            if (file.HasSectionKey(section, name + legacy))
                file.EraseSectionKey(section, name + legacy);
        }
        file.SetValue(section, name + "_axis", binding.Axis);
        file.SetValue(section, name + "_on", binding.OnValue);
        file.SetValue(section, name + "_button", binding.Button);
    }

    private static void SaveBinding(ConfigFile file, string section, string name, AxisBinding binding)
    {
        file.SetValue(section, name + "_axis", binding.Axis);
        file.SetValue(section, name + "_zero", binding.Zero);
        file.SetValue(section, name + "_full", binding.Full);
    }
}
