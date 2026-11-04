using System;
using Blackline.Drone;
using Blackline.Flight;
using Blackline.Settings;
using Godot;

namespace Blackline.UI.Menu;

/// <summary>Choose a drone and edit its PID tune, physical build and camera.</summary>
public partial class DronePage : MenuPage
{
    private readonly VBoxContainer _body = new();
    private DroneConfig _config;
    private PidTune _tune;

    public override string Title => "Drone";
    public override string Subtitle => "Choose a build and tune how it flies";

    public DronePage(MenuRoot root) : base(root)
    {
        var picker = new HBoxContainer();
        picker.AddThemeConstantOverride("separation", 10);
        var group = new ButtonGroup();
        for (int i = 0; i < GameCatalog.Drones.Length; i++)
        {
            int index = i;
            var button = new Button
            {
                Text = GameCatalog.Drones[i].Name,
                ToggleMode = true,
                ButtonGroup = group,
                ButtonPressed = i == UserSettings.DroneIndex,
                CustomMinimumSize = new Vector2(220, 52),
            };
            button.Pressed += () => SelectDrone(index);
            picker.AddChild(button);
        }
        AddChild(picker);
        AddChild(_body);
        _body.AddThemeConstantOverride("separation", 6);
        Build();
    }

    private void SelectDrone(int index)
    {
        UserSettings.DroneIndex = index;
        UserSettings.Notify();
        Root.MarkBuildDirty();
        Build();
    }

    private void Build()
    {
        foreach (Node child in _body.GetChildren())
            child.QueueFree();
        Rows.Clear();

        DroneInfo drone = GameCatalog.SelectedDrone;
        if (!drone.Tunable)
        {
            Note(_body, drone.Description);
            Heading(_body, "How to fly a bird");
            Note(_body, "Throttle = flapping effort. Flapping costs stamina; gliding and perching give it back. Power flap: M / B.");
            Note(_body, "Disarm (arm switch, or R / A) folds the wings tight: a dive bomb. Arm again to open them and pull out.");
            Note(_body, "Roll banks the wings and they level out on their own - hold full roll for a barrel roll. Pull to climb (too much and you stall), push to dive, push hard with the throttle closed to tuck your wings and stoop.");
            Note(_body, "Touch down slowly with the throttle low to perch. Hit a wall too fast and you see stars. Chase camera by default; C switches to the bird's eye view.");
            return;
        }
        _config = Profiles.Get<DroneConfig>(drone.ConfigPath);
        _tune = Profiles.Get<PidTune>(drone.TunePath);

        Note(_body, drone.Description + "  Changes take effect when you " + (Root.IsPause ? "resume (the drone respawns)." : "start the flight."));

        var tabs = NewTabs();
        _body.AddChild(tabs);
        BuildTuning(Tab(tabs, "Tuning"));
        BuildHardware(Tab(tabs, "Build"));
        BuildCamera(Tab(tabs, "Camera"));

        _body.AddChild(new Control { CustomMinimumSize = new Vector2(0, 12) });
        ActionButton(_body, "Reset this drone to defaults", () =>
        {
            Profiles.ResetToDefaults(drone.ConfigPath);
            Profiles.ResetToDefaults(drone.TunePath);
            Root.MarkBuildDirty();
            RefreshRows();
        });
    }

    private Action Edited(Resource resource) => () =>
    {
        Root.Persist(resource);
        Root.MarkBuildDirty();
    };

    private void BuildTuning(VBoxContainer tab)
    {
        Action edited = Edited(_tune);

        Heading(tab, "PID gains (x1000)");
        Note(tab, "Like Betaflight: P holds the setpoint, I fights drift and wind, D damps and kills propwash but amplifies motor noise, feedforward makes sticks feel snappy.");
        Axes(tab, "P", 0f, 300f, 0.5f, () => _tune.P, v => _tune.P = v, edited);
        Axes(tab, "I", 0f, 600f, 1f, () => _tune.I, v => _tune.I = v, edited);
        Axes(tab, "D", 0f, 5f, 0.01f, () => _tune.D, v => _tune.D = v, edited);
        Axes(tab, "Feedforward", 0f, 20f, 0.05f, () => _tune.FeedForward, v => _tune.FeedForward = v, edited);

        Heading(tab, "Limits and filters");
        Number(tab, "I-term limit", 0f, 1f, 0.01f, () => _tune.IntegralLimit, v => _tune.IntegralLimit = v, edited);
        Number(tab, "D-term low-pass", 10f, 300f, 1f, () => _tune.DTermCutoffHz, v => _tune.DTermCutoffHz = v, edited, " Hz",
            "Lower = less motor noise but slower damping.");
        Number(tab, "Feedforward low-pass", 5f, 150f, 1f, () => _tune.FeedForwardCutoffHz, v => _tune.FeedForwardCutoffHz = v, edited, " Hz");
        Number(tab, "I-term relax cutoff", 1f, 60f, 1f, () => _tune.ITermRelaxCutoffHz, v => _tune.ITermRelaxCutoffHz = v, edited, " Hz");
        Number(tab, "I-term relax threshold", 10f, 200f, 1f, () => _tune.ITermRelaxThreshold, v => _tune.ITermRelaxThreshold = v, edited, " °/s",
            "Stick movement faster than this pauses the integrator (prevents bounce-back after flips).");

        Heading(tab, "Angle mode");
        Number(tab, "Max angle", 10f, 85f, 1f, () => _tune.MaxAngle, v => _tune.MaxAngle = v, edited, "°");
        Number(tab, "Angle strength", 1f, 20f, 0.1f, () => _tune.AngleStrength, v => _tune.AngleStrength = v, edited);
    }

    private void BuildHardware(VBoxContainer tab)
    {
        Action edited = Edited(_config);

        Note(tab, "Moment of inertia and body drag stay as shipped, so extreme builds are not rebalanced - stay near the real part's size.");

        Heading(tab, "Frame");
        Number(tab, "Weight (with battery)", 20f, 2500f, 1f, () => _config.Mass * 1000f, v => _config.Mass = v / 1000f, edited, " g");
        Number(tab, "Wheelbase", 30f, 450f, 1f, () => _config.Wheelbase * 1000f, v => _config.Wheelbase = v / 1000f, edited, " mm");

        Heading(tab, "Propeller");
        Number(tab, "Diameter", 30f, 300f, 0.5f, () => _config.PropDiameter * 1000f, v => _config.PropDiameter = v / 1000f, edited, " mm");
        Number(tab, "Pitch", 20f, 250f, 0.5f, () => _config.PropPitch * 1000f, v => _config.PropPitch = v / 1000f, edited, " mm");
        Number(tab, "Blades", 2f, 6f, 1f, () => _config.PropBlades, v => _config.PropBlades = Mathf.RoundToInt(v), edited);

        Heading(tab, "Motor and ESC");
        Number(tab, "Max thrust per motor", 0.3f, 50f, 0.1f, () => _config.MaxThrust, v => _config.MaxThrust = v, edited, " N",
            "At full throttle and the reference voltage. 9.81 N = 1 kgf.");
        Number(tab, "Max RPM", 5000f, 60000f, 500f, () => _config.MaxRpm, v => _config.MaxRpm = v, edited);
        Number(tab, "Spin-up time", 1f, 100f, 0.5f, () => _config.SpinUpTime * 1000f, v => _config.SpinUpTime = v / 1000f, edited, " ms");
        Number(tab, "Spin-down time", 1f, 100f, 0.5f, () => _config.SpinDownTime * 1000f, v => _config.SpinDownTime = v / 1000f, edited, " ms");
        Number(tab, "Motor idle", 0f, 15f, 0.1f, () => _config.IdleCommand * 100f, v => _config.IdleCommand = v / 100f, edited, " %");

        Heading(tab, "Battery");
        Number(tab, "Cells (S)", 1f, 8f, 1f, () => _config.CellCount, v => _config.CellCount = Mathf.RoundToInt(v), edited, "S");
        Number(tab, "Capacity", 100f, 6000f, 10f, () => _config.CapacityMah, v => _config.CapacityMah = v, edited, " mAh");
        Number(tab, "Internal resistance", 5f, 200f, 1f, () => _config.InternalResistance * 1000f, v => _config.InternalResistance = v / 1000f, edited, " mΩ");
        Number(tab, "Avionics draw", 0.1f, 3f, 0.05f, () => _config.AvionicsCurrent, v => _config.AvionicsCurrent = v, edited, " A");

        Heading(tab, "Sensors");
        Number(tab, "Gyro vibration noise", 0f, 20f, 0.1f, () => _config.GyroNoise, v => _config.GyroNoise = v, edited, " °/s");
    }

    private void BuildCamera(VBoxContainer tab)
    {
        Action edited = Edited(_config);
        Heading(tab, "FPV camera");
        Number(tab, "Uptilt", 0f, 60f, 1f, () => _config.CameraTilt, v => _config.CameraTilt = v, edited, "°",
            "Higher tilt suits faster flying. Can also be changed in flight with [ and ].");
        Number(tab, "Forward offset", 0f, 200f, 1f, () => -_config.CameraMount.Z * 1000f,
            v => _config.CameraMount = _config.CameraMount with { Z = -v / 1000f }, edited, " mm");
        Number(tab, "Height offset", -20f, 80f, 1f, () => _config.CameraMount.Y * 1000f,
            v => _config.CameraMount = _config.CameraMount with { Y = v / 1000f }, edited, " mm");
        Note(tab, "Field of view is in SETTINGS.");
    }

    private void Axes(VBoxContainer parent, string name, float min, float max, float step, Func<Vector3> get, Action<Vector3> set, Action edited)
    {
        string[] axes = { "roll", "pitch", "yaw" };
        for (int i = 0; i < 3; i++)
        {
            int axis = i;
            Number(parent, $"{name} {axes[i]}", min, max, step,
                () => get()[axis] * 1000f,
                value =>
                {
                    Vector3 vector = get();
                    vector[axis] = value / 1000f;
                    set(vector);
                },
                edited);
        }
    }
}
