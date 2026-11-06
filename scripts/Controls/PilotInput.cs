using Blackline.Flight;
using Blackline.Settings;
using Godot;

namespace Blackline.Controls;

public enum ControllerProfile
{
    /// <summary>Detect by device name: RC radios get the radio mapping, everything else the gamepad one.</summary>
    Auto,
    /// <summary>Xbox/PlayStation style gamepad, mode 2 (throttle on the left stick).</summary>
    Gamepad,
    /// <summary>RC transmitter in USB joystick mode (EdgeTX/OpenTX, e.g. RadioMaster, Jumper, FrSky).</summary>
    RadioTransmitter,
}

/// <summary>
/// Reads the pilot's sticks and switches from a radio, a gamepad or the keyboard.
/// The axis mapping comes from the calibration wizard (F2) or a profile default.
/// </summary>
[GlobalClass]
public partial class PilotInput : Node
{
    public const int AxisCount = 8;
    /// <summary>Joystick buttons read as extra switch channels after the axes (0 = released, 1 = pressed).</summary>
    public const int ButtonCount = 32;
    public const int ChannelCount = AxisCount + ButtonCount;

    private const float KeyboardThrottleSpeed = 0.6f;
    private const float KeyboardStickSpeed = 6f;
    private static readonly string[] RadioNameHints =
        { "radiomaster", "edgetx", "opentx", "taranis", "frsky", "jumper", "betafpv", "tbs", "flysky", "t8l", "tx16", "boxer", "zorro", "pocket" };

    [Export] public ControllerProfile Profile { get; set; } = ControllerProfile.Auto;
    [Export(PropertyHint.Range, "0,0.3,0.01")] public float GamepadDeadband { get; set; } = 0.05f;

    public Sticks Sticks { get; private set; }
    /// <summary>Arm switch position, or null if no switch is mapped.</summary>
    public bool? ArmSwitch { get; private set; }
    /// <summary>Flight mode switch (on = angle), or null if no switch is mapped.</summary>
    public bool? AngleSwitch { get; private set; }
    /// <summary>Turtle mode switch, or null if no switch is mapped.</summary>
    public bool? TurtleSwitch { get; private set; }
    /// <summary>Airmode switch, or null if no switch is mapped.</summary>
    public bool? AirmodeSwitch { get; private set; }

    // Functions bound to a button (springs back) are not switches: every press counts up instead and
    // works like the function's key, flipping whatever the current state is. Switch properties stay null.
    public int ArmPresses => _switchStates[0].Presses;
    public int AnglePresses => _switchStates[1].Presses;
    public int TurtlePresses => _switchStates[2].Presses;
    public int AirmodePresses => _switchStates[3].Presses;

    public int Device { get; private set; } = -1;
    public string DeviceName => Device >= 0 ? Input.GetJoyName(Device) : "Keyboard";
    public bool UsingKeyboard => Device < 0;
    public bool IsRadio { get; private set; }
    public ControllerMapping Mapping { get; private set; }
    /// <summary>False while running on a guessed default mapping (calibrate with F2).</summary>
    public bool IsCalibrated { get; private set; }
    /// <summary>While true (e.g. during calibration) all inputs read as neutral.</summary>
    public bool Suspended { get; set; }

    private readonly float[] _raw = new float[AxisCount];
    private readonly float[] _channels = new float[ChannelCount];
    // Arm, angle, turtle, airmode: press edges of button bindings.
    private readonly SwitchState[] _switchStates = { new(), new(), new(), new() };

    private sealed class SwitchState
    {
        public int Presses;
        public bool WasInPosition;
    }
    private Sticks _keyboard;
    // Default gamepad actions taken off a button because a switch function is bound to it (restored on change).
    private static readonly System.Collections.Generic.List<(StringName Action, InputEvent Event)> _releasedActions = new();

    /// <summary>Raised after a controller mapping was saved, so every PilotInput (game and menu) reloads it.</summary>
    private static event System.Action MappingChanged;

    public override void _Ready()
    {
        Input.JoyConnectionChanged += OnJoyConnectionChanged;
        MappingChanged += SelectDevice;
        UserSettings.Changed += ReadSettings;
        ReadSettings();
        SelectDevice();
    }

    public override void _ExitTree()
    {
        Input.JoyConnectionChanged -= OnJoyConnectionChanged;
        MappingChanged -= SelectDevice;
        UserSettings.Changed -= ReadSettings;
    }

    private void OnJoyConnectionChanged(long device, bool connected) => SelectDevice();

    private void ReadSettings() => GamepadDeadband = UserSettings.GamepadDeadband;

    public override void _PhysicsProcess(double delta)
    {
        if (Suspended)
        {
            Sticks = default;
            ArmSwitch = AngleSwitch = TurtleSwitch = AirmodeSwitch = null;
            return;
        }

        if (UsingKeyboard)
        {
            UpdateKeyboard((float)delta);
            Sticks = _keyboard;
            ArmSwitch = AngleSwitch = TurtleSwitch = AirmodeSwitch = null;
            return;
        }

        float[] raw = RawAxes();
        float deadband = IsRadio ? 0f : GamepadDeadband;
        Sticks = new Sticks
        {
            Throttle = Mathf.Clamp(Mapping.Throttle.Read(raw), 0f, 1f),
            Yaw = ApplyDeadband(Mapping.Yaw.Read(raw), deadband),
            Pitch = ApplyDeadband(Mapping.Pitch.Read(raw), deadband),
            Roll = ApplyDeadband(Mapping.Roll.Read(raw), deadband),
        };
        float[] channels = RawChannels();
        ArmSwitch = ReadSwitch(Mapping.ArmSwitch, channels, _switchStates[0]);
        AngleSwitch = ReadSwitch(Mapping.ModeSwitch, channels, _switchStates[1]);
        TurtleSwitch = ReadSwitch(Mapping.TurtleSwitch, channels, _switchStates[2]);
        AirmodeSwitch = ReadSwitch(Mapping.AirmodeSwitch, channels, _switchStates[3]);
    }

    /// <summary>Current raw axis values of the active controller (shared buffer).</summary>
    public float[] RawAxes()
    {
        for (int i = 0; i < AxisCount; i++)
            _raw[i] = Device >= 0 ? Input.GetJoyAxis(Device, (JoyAxis)i) : 0f;
        return _raw;
    }

    /// <summary>
    /// Axes followed by buttons (shared buffer): what switch functions can be bound to. Gamepad buttons
    /// (e.g. a bumper) and radio switches that EdgeTX sends as joystick buttons show up here.
    /// </summary>
    public float[] RawChannels()
    {
        float[] axes = RawAxes();
        System.Array.Copy(axes, _channels, AxisCount);
        for (int i = 0; i < ButtonCount; i++)
            _channels[AxisCount + i] = Device >= 0 && Input.IsJoyButtonPressed(Device, (JoyButton)i) ? 1f : 0f;
        return _channels;
    }

    /// <summary>"buttons: 3 9" for the buttons held right now (empty if none), for the raw input readouts.</summary>
    public string PressedButtonsText()
    {
        float[] channels = RawChannels();
        string text = "";
        for (int i = 0; i < ButtonCount; i++)
            if (channels[AxisCount + i] > 0.5f)
                text += $" {i}";
        return text.Length > 0 ? "buttons held:" + text : "buttons held: none";
    }

    /// <summary>"channel 5" for an axis, "button 10" for a button.</summary>
    public static string ChannelName(int channel)
        => channel < AxisCount ? $"channel {channel + 1}" : $"button {channel - AxisCount}";

    /// <summary>Uses and saves a new mapping for the current controller.</summary>
    public void ApplyMapping(ControllerMapping mapping)
    {
        Mapping = mapping;
        ResetSwitchStates();
        ReleaseBoundButtons();
        if (!UsingKeyboard)
        {
            mapping.Save(DeviceName);
            IsCalibrated = true;
            MappingChanged?.Invoke();
        }
    }

    /// <summary>Prefers a connected RC radio, then any joypad, then the keyboard.</summary>
    private void SelectDevice()
    {
        var joypads = Input.GetConnectedJoypads();
        Device = joypads.Count > 0 ? joypads[0] : -1;
        foreach (int id in joypads)
        {
            if (LooksLikeRadio(Input.GetJoyName(id)))
            {
                Device = id;
                break;
            }
        }

        IsRadio = Profile switch
        {
            ControllerProfile.RadioTransmitter => true,
            ControllerProfile.Gamepad => false,
            _ => Device >= 0 && LooksLikeRadio(DeviceName),
        };

        Mapping = UsingKeyboard ? null : ControllerMapping.Load(DeviceName);
        IsCalibrated = Mapping != null;
        ResetSwitchStates();
        if (!UsingKeyboard)
            Mapping ??= IsRadio ? ControllerMapping.RadioDefault() : ControllerMapping.GamepadDefault();
        ReleaseBoundButtons();
    }

    /// <summary>
    /// A button bound to a switch function (e.g. airmode on the right bumper) should only do that, so its
    /// default action (there: camera tilt) is removed from the input map while the mapping is in use.
    /// </summary>
    private void ReleaseBoundButtons()
    {
        foreach ((StringName action, InputEvent inputEvent) in _releasedActions)
            InputMap.ActionAddEvent(action, inputEvent);
        _releasedActions.Clear();
        if (Mapping == null)
            return;

        var bound = new System.Collections.Generic.HashSet<JoyButton>();
        foreach (SwitchBinding binding in new[] { Mapping.ArmSwitch, Mapping.ModeSwitch, Mapping.TurtleSwitch, Mapping.AirmodeSwitch })
        {
            if (binding.IsBound && binding.Axis >= AxisCount)
                bound.Add((JoyButton)(binding.Axis - AxisCount));
        }
        if (bound.Count == 0)
            return;

        foreach (StringName action in InputMap.GetActions())
        {
            if (action.ToString().StartsWith("ui_"))
                continue; // menus keep their buttons
            foreach (InputEvent inputEvent in InputMap.ActionGetEvents(action))
            {
                if (inputEvent is InputEventJoypadButton button && bound.Contains(button.ButtonIndex))
                {
                    InputMap.ActionEraseEvent(action, inputEvent);
                    _releasedActions.Add((action, inputEvent));
                }
            }
        }
    }

    /// <summary>A switch is on while in its position; a button counts a press instead (and reads as null).</summary>
    private static bool? ReadSwitch(SwitchBinding binding, float[] raw, SwitchState state)
    {
        if (!binding.IsBound)
            return null;
        bool inPosition = binding.InPosition(raw);
        if (binding.Button && inPosition && !state.WasInPosition)
            state.Presses++;
        state.WasInPosition = inPosition;
        return binding.Button ? null : inPosition;
    }

    /// <summary>Press counters keep counting (listeners compare against the last count they saw).</summary>
    private void ResetSwitchStates()
    {
        foreach (SwitchState state in _switchStates)
            state.WasInPosition = false;
    }

    private static bool LooksLikeRadio(string name)
    {
        string lower = name.ToLowerInvariant();
        foreach (string hint in RadioNameHints)
        {
            if (lower.Contains(hint))
                return true;
        }
        return false;
    }

    private static float ApplyDeadband(float value, float deadband)
    {
        value = Mathf.Clamp(value, -1f, 1f);
        if (Mathf.Abs(value) < deadband)
            return 0f;
        return Mathf.Sign(value) * (Mathf.Abs(value) - deadband) / (1f - deadband);
    }

    /// <summary>Keyboard fallback: W/S throttle (held), A/D yaw, arrow keys pitch and roll.</summary>
    private void UpdateKeyboard(float delta)
    {
        float throttleInput = Input.GetAxis("throttle_down", "throttle_up");
        _keyboard.Throttle = Mathf.Clamp(_keyboard.Throttle + throttleInput * KeyboardThrottleSpeed * delta, 0f, 1f);

        float step = KeyboardStickSpeed * delta;
        _keyboard.Yaw = Mathf.MoveToward(_keyboard.Yaw, Input.GetAxis("yaw_left", "yaw_right"), step);
        _keyboard.Pitch = Mathf.MoveToward(_keyboard.Pitch, Input.GetAxis("pitch_back", "pitch_forward"), step);
        _keyboard.Roll = Mathf.MoveToward(_keyboard.Roll, Input.GetAxis("roll_left", "roll_right"), step);
    }
}
