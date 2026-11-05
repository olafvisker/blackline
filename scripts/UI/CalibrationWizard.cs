using System.Collections.Generic;
using Blackline.Controls;
using Blackline.Drone;
using Godot;

namespace Blackline.UI;

/// <summary>
/// Step-by-step controller setup: the pilot moves each stick / flips each switch
/// and the wizard detects which axis moved and in which direction.
/// Works for any radio channel order and any gamepad.
/// </summary>
[GlobalClass]
public partial class CalibrationWizard : PanelContainer
{
    private const float DetectThreshold = 0.6f;
    private const float HoldTime = 0.6f;

    private enum Step { Rest, Throttle, Yaw, Pitch, Roll, ArmSwitch, ModeSwitch, TurtleSwitch, AirmodeSwitch, Done }

    private static readonly Dictionary<Step, string> Instructions = new()
    {
        [Step.Rest] = "Center all sticks, throttle fully DOWN,\narm switch OFF, mode switch to ACRO, turtle OFF, airmode OFF.\n\nPress ENTER when ready.",
        [Step.Throttle] = "Move THROTTLE fully UP and hold.",
        [Step.Yaw] = "Move YAW fully RIGHT and hold.",
        [Step.Pitch] = "Move PITCH fully FORWARD (stick up) and hold.",
        [Step.Roll] = "Move ROLL fully RIGHT and hold.",
        [Step.ArmSwitch] = "Flip your ARM switch ON.\n(ENTER = skip, arm with R / A button)",
        [Step.ModeSwitch] = "Flip your ANGLE mode switch ON.\n(ENTER = skip, toggle with M / B button)",
        [Step.TurtleSwitch] = "Flip your TURTLE mode switch ON.\n(ENTER = skip, toggle with T / L3 button)",
        [Step.AirmodeSwitch] = "Flip your AIRMODE switch ON.\n(ENTER = skip, toggle with N / X button)",
        [Step.Done] = "Saved. Press ENTER to close.",
    };

    public PilotInput Pilot { get; set; }
    public DroneBody Drone { get; set; }

    [Export] public Label Text { get; set; }

    private Step _step;
    private float[] _rest;
    private readonly HashSet<int> _usedAxes = new();
    private ControllerMapping _mapping;
    private int _candidateAxis = -1;
    private float _holdTimer;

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

        if (Input.IsActionJustPressed("ui_cancel"))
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
        Text.Text = $"CONTROLLER SETUP - {Pilot.DeviceName}\n\n{Instructions[_step]}\n\n{RawAxesText()}\nESC = cancel";
    }

    /// <summary>Starts the guided setup (also bound to F2).</summary>
    public void Open()
    {
        Visible = true;
        Pilot.Suspended = true;
        Drone?.FlightController.Disarm();
        _step = Step.Rest;
        _usedAxes.Clear();
        _mapping = new ControllerMapping
        {
            ArmSwitch = AxisBinding.None,
            ModeSwitch = AxisBinding.None,
            TurtleSwitch = AxisBinding.None,
            AirmodeSwitch = AxisBinding.None,
        };
    }

    private void Close()
    {
        Visible = false;
        Pilot.Suspended = false;
    }

    private void UpdateStep(float delta)
    {
        bool accept = Input.IsActionJustPressed("ui_accept");
        switch (_step)
        {
            case Step.Rest:
                if (accept)
                {
                    _rest = (float[])Pilot.RawAxes().Clone();
                    _step++;
                }
                break;

            case Step.ArmSwitch or Step.ModeSwitch or Step.TurtleSwitch or Step.AirmodeSwitch when accept:
                _step++;
                ResetDetection();
                if (_step == Step.Done)
                    Pilot.ApplyMapping(_mapping);
                break;

            case Step.Done:
                if (accept)
                    Close();
                break;

            default:
                if (DetectAxis(delta) is AxisBinding binding)
                {
                    Assign(_step, binding);
                    _usedAxes.Add(binding.Axis);
                    _step++;
                    ResetDetection();
                    if (_step == Step.Done)
                        Pilot.ApplyMapping(_mapping);
                }
                break;
        }
    }

    /// <summary>Returns a binding once one unused axis has been held far from its rest value.</summary>
    private AxisBinding? DetectAxis(float delta)
    {
        float[] raw = Pilot.RawAxes();
        int best = -1;
        float bestDeviation = DetectThreshold;
        for (int i = 0; i < raw.Length; i++)
        {
            float deviation = Mathf.Abs(raw[i] - _rest[i]);
            if (!_usedAxes.Contains(i) && deviation > bestDeviation)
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
        return _holdTimer >= HoldTime ? new AxisBinding(best, _rest[best], raw[best]) : null;
    }

    private void Assign(Step step, AxisBinding binding)
    {
        switch (step)
        {
            case Step.Throttle: _mapping.Throttle = binding; break;
            case Step.Yaw: _mapping.Yaw = binding; break;
            case Step.Pitch: _mapping.Pitch = binding; break;
            case Step.Roll: _mapping.Roll = binding; break;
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
    }

    private string RawAxesText()
    {
        float[] raw = Pilot.RawAxes();
        string text = "";
        for (int i = 0; i < raw.Length; i++)
            text += $"axis {i}: {raw[i],6:0.00}{(_usedAxes.Contains(i) ? "  (set)" : "")}\n";
        return text;
    }
}
