using System.Collections.Generic;
using Blackline.Controls;
using Blackline.Drone;
using Godot;

namespace Blackline.UI;

/// <summary>
/// Step-by-step controller setup: the pilot moves each stick / flips each switch
/// and the wizard detects which axis moved and in which direction.
/// Works for any radio channel order and any gamepad.
/// Switch functions are bound to a channel position (like Betaflight's Modes tab), so a 3-way
/// switch can carry two functions; a control that springs back when released becomes a toggle button.
/// </summary>
[GlobalClass]
public partial class CalibrationWizard : PanelContainer
{
    private const float DetectThreshold = 0.6f;
    // Switch positions can be closer together (3- and 6-position switches).
    private const float SwitchDetectThreshold = 0.3f;
    private const float HoldTime = 0.6f;
    // After a switch position is captured: how long to watch whether it springs back (button).
    private const float ReleaseWatchTime = 1.2f;

    private enum Step { Rest, Throttle, Yaw, Pitch, Roll, ArmSwitch, ModeSwitch, TurtleSwitch, AirmodeSwitch, Done }

    /// <summary>Within a switch step: find the position, check for spring-back, then wait for it to go off.</summary>
    private enum SwitchPhase { Detect, Release, BackOff }

    private static readonly Dictionary<Step, string> Instructions = new()
    {
        [Step.Rest] = "Center all sticks, throttle fully DOWN,\nall switches in their OFF position.\n\nPress ENTER when ready.",
        [Step.Throttle] = "Move THROTTLE fully UP and hold.",
        [Step.Yaw] = "Move YAW fully RIGHT and hold.",
        [Step.Pitch] = "Move PITCH fully FORWARD (stick up) and hold.",
        [Step.Roll] = "Move ROLL fully RIGHT and hold.",
        [Step.Done] = "Saved. Press ENTER to close.",
    };

    private static readonly Dictionary<Step, (string Name, string Keys)> Switches = new()
    {
        [Step.ArmSwitch] = ("ARM", "arm with R / A button"),
        [Step.ModeSwitch] = ("ANGLE MODE", "toggle with M / B button"),
        [Step.TurtleSwitch] = ("TURTLE MODE", "toggle with T / L3 button"),
        [Step.AirmodeSwitch] = ("AIRMODE", "toggle with N / X button"),
    };

    public PilotInput Pilot { get; set; }
    public DroneBody Drone { get; set; }

    [Export] public Label Text { get; set; }

    private Step _step;
    private SwitchPhase _phase;
    private float[] _rest;
    private readonly HashSet<int> _stickAxes = new();
    private ControllerMapping _mapping;
    private int _candidateAxis = -1;
    private float _holdTimer;
    private SwitchBinding _captured;
    private float _releaseTimer;

    public override void _Ready() => Visible = false;

    public override void _Process(double delta)
    {
        if (Input.IsActionJustPressed("calibrate"))
        {
            if (Visible) Close();
            else Open();
            return;
        }

        if (!Visible)
            return;

        // In the switch steps gamepad buttons are being bound, so only the keyboard cancels / skips there
        // (ui_cancel and ui_accept also include the gamepad's B and A buttons).
        if (IsSwitchStep ? Input.IsActionJustPressed("ui_cancel") && Input.IsPhysicalKeyPressed(Key.Escape) : Input.IsActionJustPressed("ui_cancel"))
        {
            Close();
            return;
        }

        if (Pilot.UsingKeyboard)
        {
            Text.Text = "CONTROLLER SETUP\n\nNo controller connected.\nPlug in your radio (USB joystick mode) or gamepad.\n\nESC to close.";
            return;
        }

        UpdateStep((float)delta);
        Text.Text = $"CONTROLLER SETUP - {Pilot.DeviceName}\n\n{Instruction()}\n\n{RawAxesText()}\nESC = cancel";
    }

    /// <summary>Starts the guided setup (also bound to F2).</summary>
    public void Open()
    {
        Visible = true;
        Pilot.Suspended = true;
        Drone?.FlightController.Disarm();
        _step = Step.Rest;
        _stickAxes.Clear();
        _mapping = new ControllerMapping
        {
            ArmSwitch = SwitchBinding.None,
            ModeSwitch = SwitchBinding.None,
            TurtleSwitch = SwitchBinding.None,
            AirmodeSwitch = SwitchBinding.None,
        };
        ResetDetection();
    }

    private void Close()
    {
        Visible = false;
        Pilot.Suspended = false;
    }

    private bool IsSwitchStep => Switches.ContainsKey(_step);

    private string Instruction()
    {
        if (!IsSwitchStep)
            return Instructions[_step];

        (string name, string keys) = Switches[_step];
        return _phase switch
        {
            SwitchPhase.Detect =>
                $"Put the switch or button for {name} in its ON position and hold.\n" +
                "Any position works: e.g. the middle of a 3-way switch.\n" +
                $"(ENTER = skip, {keys})",
            SwitchPhase.Release =>
                $"{name}: {PilotInput.ChannelName(_captured.Axis)} at {_captured.OnValue:0.00}.\nNow let go (leave a switch where it is)...",
            _ =>
                $"{name} set as a {(_captured.Button ? "BUTTON (each press toggles)" : "SWITCH (on in this position)")}.\n" +
                "Put it back to OFF to continue.",
        };
    }

    private void UpdateStep(float delta)
    {
        bool accept = Input.IsActionJustPressed("ui_accept")
                      && (!IsSwitchStep || Input.IsPhysicalKeyPressed(Key.Enter) || Input.IsPhysicalKeyPressed(Key.KpEnter));
        switch (_step)
        {
            case Step.Rest:
                if (accept)
                {
                    _rest = (float[])Pilot.RawChannels().Clone();
                    // Buttons rest released, even the one that was just pressed to continue.
                    for (int i = PilotInput.AxisCount; i < _rest.Length; i++)
                        _rest[i] = 0f;
                    _step++;
                }
                break;

            case Step.Done:
                if (accept)
                    Close();
                break;

            case Step.ArmSwitch or Step.ModeSwitch or Step.TurtleSwitch or Step.AirmodeSwitch:
                UpdateSwitchStep(delta, accept);
                break;

            default:
                if (DetectAxis(delta, DetectThreshold, PilotInput.AxisCount) is int axis)
                {
                    float[] raw = Pilot.RawAxes();
                    AssignStick(_step, new AxisBinding(axis, _rest[axis], raw[axis]));
                    _stickAxes.Add(axis);
                    NextStep();
                }
                break;
        }
    }

    private void UpdateSwitchStep(float delta, bool accept)
    {
        float[] raw = Pilot.RawChannels();
        switch (_phase)
        {
            case SwitchPhase.Detect:
                if (accept)
                {
                    NextStep();
                    return;
                }
                if (DetectAxis(delta, SwitchDetectThreshold, PilotInput.ChannelCount) is int axis)
                {
                    _captured = new SwitchBinding(axis, raw[axis]);
                    _releaseTimer = 0f;
                    _phase = SwitchPhase.Release;
                }
                break;

            case SwitchPhase.Release:
                // A button springs back to where it rested; a switch stays in the position.
                if (!_captured.InPosition(raw))
                {
                    _captured.Button = true;
                    _phase = SwitchPhase.BackOff;
                }
                else if ((_releaseTimer += delta) >= ReleaseWatchTime)
                {
                    _phase = SwitchPhase.BackOff;
                }
                break;

            case SwitchPhase.BackOff:
                // Wait until the control is back near its rest value, so the next step can't
                // pick up this same switch still sitting in its ON position.
                if (Mathf.Abs(raw[_captured.Axis] - _rest[_captured.Axis]) < SwitchDetectThreshold)
                {
                    AssignSwitch(_step, _captured);
                    NextStep();
                }
                break;
        }
    }

    private void NextStep()
    {
        _step++;
        ResetDetection();
        if (_step == Step.Done)
            Pilot.ApplyMapping(_mapping);
    }

    /// <summary>
    /// Returns a channel once one (not used by a stick) has been held far from its rest value.
    /// Sticks only look at the axes; switches also at the buttons.
    /// </summary>
    private int? DetectAxis(float delta, float threshold, int channels)
    {
        float[] raw = Pilot.RawChannels();
        int best = -1;
        float bestDeviation = threshold;
        for (int i = 0; i < channels; i++)
        {
            float deviation = Mathf.Abs(raw[i] - _rest[i]);
            if (!_stickAxes.Contains(i) && deviation > bestDeviation)
            {
                best = i;
                bestDeviation = deviation;
            }
        }

        if (best < 0 || best != _candidateAxis)
        {
            _candidateAxis = best;
            _holdTimer = 0f;
            return null;
        }

        _holdTimer += delta;
        return _holdTimer >= HoldTime ? best : null;
    }

    private void AssignStick(Step step, AxisBinding binding)
    {
        switch (step)
        {
            case Step.Throttle: _mapping.Throttle = binding; break;
            case Step.Yaw: _mapping.Yaw = binding; break;
            case Step.Pitch: _mapping.Pitch = binding; break;
            case Step.Roll: _mapping.Roll = binding; break;
        }
    }

    private void AssignSwitch(Step step, SwitchBinding binding)
    {
        switch (step)
        {
            case Step.ArmSwitch: _mapping.ArmSwitch = binding; break;
            case Step.ModeSwitch: _mapping.ModeSwitch = binding; break;
            case Step.TurtleSwitch: _mapping.TurtleSwitch = binding; break;
            case Step.AirmodeSwitch: _mapping.AirmodeSwitch = binding; break;
        }
    }

    private void ResetDetection()
    {
        _candidateAxis = -1;
        _holdTimer = 0f;
        _phase = SwitchPhase.Detect;
    }

    private string RawAxesText()
    {
        float[] raw = Pilot.RawAxes();
        string text = "";
        for (int i = 0; i < raw.Length; i++)
            text += $"axis {i}: {raw[i],6:0.00}{(_stickAxes.Contains(i) ? "  (stick)" : "")}\n";
        return text + Pilot.PressedButtonsText() + "\n";
    }
}
