using System;
using Blackline.Controls;
using Blackline.Flight;
using Blackline.Settings;
using Godot;

namespace Blackline.UI.Menu;

/// <summary>Rates with a live curve preview, plus a stick monitor and the radio calibration.</summary>
public partial class ControllerPage : MenuPage
{
    private sealed record Preset(string Name, float RollPitchCenter, float RollPitchMax, float RollPitchExpo, float YawCenter, float YawMax, float YawExpo);

    private static readonly Preset[] Presets =
    {
        new("Beginner", 100f, 360f, 0.3f, 100f, 300f, 0.3f),
        new("Freestyle", 180f, 670f, 0.5f, 180f, 500f, 0.4f),
        new("Race", 200f, 850f, 0.3f, 200f, 600f, 0.3f),
        new("Cinematic", 90f, 450f, 0.65f, 80f, 250f, 0.6f),
    };

    private readonly RateProfile _rates;
    private readonly Label _deviceInfo = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly Label _rawAxes = new() { ThemeTypeVariation = UiTheme.Muted };
    private ChoiceRow _presetRow;
    private bool _linkRollPitch = true;
    private int _preset;

    public override string Title => "Controller";
    public override string Subtitle => "Rates, stick monitor and radio setup";

    public ControllerPage(MenuRoot root) : base(root)
    {
        _rates = Profiles.Get<RateProfile>(GameCatalog.RatesPath);
        _preset = MatchingPreset(_rates);

        var tabs = NewTabs();
        AddChild(tabs);
        BuildRates(Tab(tabs, "Rates"));
        BuildSticks(Tab(tabs, "Sticks & radio"));
    }

    public override void OnShown()
    {
        _preset = MatchingPreset(_rates);
        base.OnShown();
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree())
            return;

        PilotInput pilot = Root.Pilot;
        _deviceInfo.Text = pilot.UsingKeyboard
            ? "No controller found - using the keyboard (W/S throttle, A/D yaw, arrow keys pitch and roll).\nPlug in a radio in USB joystick mode or a gamepad."
            : $"{pilot.DeviceName}  -  {(pilot.IsRadio ? "radio" : "gamepad")}, {(pilot.IsCalibrated ? "calibrated" : "NOT calibrated yet - run the calibration below")}";

        float[] axes = pilot.RawAxes();
        string text = "Raw axes:";
        for (int i = 0; i < axes.Length; i++)
            text += $"  {i}: {axes[i],5:0.00}";
        _rawAxes.Text = text + "\n" + pilot.PressedButtonsText();
    }

    private void BuildRates(VBoxContainer tab)
    {
        Note(tab, "Rate = how fast the drone rotates for a given stick position. Center sets the feel around the middle of the stick, Max the full-stick flip speed, Expo how sharply the curve bends between them. Changes apply instantly, also while paused in flight.");

        _presetRow = Choice(tab, "Preset", PresetNames(), () => _preset, SelectPreset, null);
        Toggle(tab, "Link roll and pitch", () => _linkRollPitch, v => _linkRollPitch = v, null,
            "Edit roll and pitch together; most pilots fly them identical.");

        var graph = new RateCurveGraph { Rates = _rates, Pilot = Root.Pilot };
        tab.AddChild(new Control { CustomMinimumSize = new Vector2(0, 8) });
        tab.AddChild(graph);

        Heading(tab, "Roll");
        Rate(tab, "Center sensitivity", 10f, 600f, 1f, " °/s", () => _rates.RollCenter,
            v => { _rates.RollCenter = v; if (_linkRollPitch) _rates.PitchCenter = v; });
        Rate(tab, "Max rate", 100f, 1500f, 5f, " °/s", () => _rates.RollMax,
            v => { _rates.RollMax = v; if (_linkRollPitch) _rates.PitchMax = v; });
        Rate(tab, "Expo", 0f, 1f, 0.01f, "", () => _rates.RollExpo,
            v => { _rates.RollExpo = v; if (_linkRollPitch) _rates.PitchExpo = v; });

        Heading(tab, "Pitch");
        Rate(tab, "Center sensitivity", 10f, 600f, 1f, " °/s", () => _rates.PitchCenter,
            v => { _rates.PitchCenter = v; if (_linkRollPitch) _rates.RollCenter = v; });
        Rate(tab, "Max rate", 100f, 1500f, 5f, " °/s", () => _rates.PitchMax,
            v => { _rates.PitchMax = v; if (_linkRollPitch) _rates.RollMax = v; });
        Rate(tab, "Expo", 0f, 1f, 0.01f, "", () => _rates.PitchExpo,
            v => { _rates.PitchExpo = v; if (_linkRollPitch) _rates.RollExpo = v; });

        Heading(tab, "Yaw");
        Rate(tab, "Center sensitivity", 10f, 600f, 1f, " °/s", () => _rates.YawCenter, v => _rates.YawCenter = v);
        Rate(tab, "Max rate", 100f, 1500f, 5f, " °/s", () => _rates.YawMax, v => _rates.YawMax = v);
        Rate(tab, "Expo", 0f, 1f, 0.01f, "", () => _rates.YawExpo, v => _rates.YawExpo = v);

        tab.AddChild(new Control { CustomMinimumSize = new Vector2(0, 12) });
        ActionButton(tab, "Reset rates to defaults", () =>
        {
            ResourceStore.Reset(_rates);
            _preset = MatchingPreset(_rates);
            RefreshRows();
        });
    }

    private void BuildSticks(VBoxContainer tab)
    {
        Heading(tab, "Controller");
        tab.AddChild(_deviceInfo);
        ActionButton(tab, "Calibrate controller / radio", Root.OpenCalibration, UiTheme.Primary);

        Heading(tab, "Live input");
        var monitor = new StickMonitor { Pilot = Root.Pilot };
        tab.AddChild(monitor);
        tab.AddChild(_rawAxes);
        Note(tab, "Move your sticks and flip your switches: they should show up here exactly as you expect. If not, run the calibration.");

        Heading(tab, "Gamepad");
        Number(tab, "Stick deadband", 0f, 30f, 0.5f, () => UserSettings.GamepadDeadband * 100f, v => UserSettings.GamepadDeadband = v / 100f,
            UserSettings.Notify, " %", "Ignores small stick movement around the center. Radios use no deadband.");
    }

    /// <summary>A rate row: any edit marks the preset as custom and saves.</summary>
    private void Rate(VBoxContainer parent, string label, float min, float max, float step, string suffix, Func<float> get, Action<float> set)
    {
        Number(parent, label, min, max, step, get, set, OnRateEdited, suffix);
    }

    private void OnRateEdited()
    {
        _preset = MatchingPreset(_rates);
        _presetRow?.Refresh();
        if (_linkRollPitch)
            RefreshRows();
        Root.Persist(_rates);
    }

    private void SelectPreset(int index)
    {
        if (index <= 0)
        {
            _preset = 0;
            return;
        }

        Preset p = Presets[index - 1];
        _rates.RollCenter = _rates.PitchCenter = p.RollPitchCenter;
        _rates.RollMax = _rates.PitchMax = p.RollPitchMax;
        _rates.RollExpo = _rates.PitchExpo = p.RollPitchExpo;
        _rates.YawCenter = p.YawCenter;
        _rates.YawMax = p.YawMax;
        _rates.YawExpo = p.YawExpo;
        _preset = index;
        RefreshRows();
        Root.Persist(_rates);
    }

    private static string[] PresetNames()
    {
        var names = new string[Presets.Length + 1];
        names[0] = "Custom";
        for (int i = 0; i < Presets.Length; i++)
            names[i + 1] = Presets[i].Name;
        return names;
    }

    /// <summary>"Freestyle", "Race", ... or "Custom" for the given rates.</summary>
    public static string PresetName(RateProfile rates) => PresetNames()[MatchingPreset(rates)];

    private static int MatchingPreset(RateProfile rates)
    {
        for (int i = 0; i < Presets.Length; i++)
        {
            Preset p = Presets[i];
            bool same = Mathf.IsEqualApprox(rates.RollCenter, p.RollPitchCenter) && Mathf.IsEqualApprox(rates.PitchCenter, p.RollPitchCenter)
                && Mathf.IsEqualApprox(rates.RollMax, p.RollPitchMax) && Mathf.IsEqualApprox(rates.PitchMax, p.RollPitchMax)
                && Mathf.IsEqualApprox(rates.RollExpo, p.RollPitchExpo) && Mathf.IsEqualApprox(rates.PitchExpo, p.RollPitchExpo)
                && Mathf.IsEqualApprox(rates.YawCenter, p.YawCenter) && Mathf.IsEqualApprox(rates.YawMax, p.YawMax)
                && Mathf.IsEqualApprox(rates.YawExpo, p.YawExpo);
            if (same)
                return i + 1;
        }
        return 0;
    }
}
