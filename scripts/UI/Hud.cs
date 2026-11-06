using Blackline.Cameras;
using Blackline.Controls;
using Blackline.Creatures;
using Blackline.Drone;
using Blackline.Flight;
using Blackline.Settings;
using Blackline.UI.Menu;
using Godot;

namespace Blackline.UI;

/// <summary>Betaflight-style OSD plus help text and a controller setup panel (F1).</summary>
[GlobalClass]
public partial class Hud : CanvasLayer
{
    [Export] public PilotInput Pilot { get; set; }
    [Export] public CameraRig CameraRig { get; set; }

    [ExportGroup("Labels")]
    [Export] public Label Help { get; set; }
    [Export] public Label Setup { get; set; }
    [Export] public CalibrationWizard Calibration { get; set; }

    private DroneBody _drone;

    /// <summary>The drone whose telemetry is shown.</summary>
    public DroneBody Drone
    {
        get => _drone;
        set
        {
            _drone = value;
            _osd.Drone = value;
            Calibration.Drone = value;
        }
    }

    private string _droneHelp;

    /// <summary>The bird, when the player flies one instead of a drone.</summary>
    public BirdBody Bird
    {
        get => _osd.Bird;
        set
        {
            _osd.Bird = value;
            _droneHelp ??= Help.Text.Replace(((char)13).ToString(), "");
            Help.Text = value == null ? _droneHelp : BirdHelp;
        }
    }

    private const string BirdHelp =
        "Throttle: flap (costs stamina, gliding refills it)   R / A / arm switch: fold wings (dive bomb)   M / B: power flap   Roll: bank (full stick = barrel roll)\n" +
        "Pitch: pull to climb, push to dive, push hard + throttle off = tuck wings   Yaw: tail   Land slowly with low throttle to perch\n" +
        "C / Y: camera   F / Start: recover   Backspace / Back: back to start   V / D-pad up: next drone   F3: OSD   F4: help   Esc: menu\n" +
        "Keyboard: W/S flap effort, A/D yaw, arrows pitch + roll";

    private MenuRoot _pauseMenu;
    private Label _players;
    private string _lastNetStatus = "";
    private double _netStatusTimer;
    private readonly OsdView _osd = new() { Name = "Osd" };

    public override void _Ready()
    {
        AddChild(_osd);
        MoveChild(_osd, 0);

        // Multiplayer: who is flying, top right under the timer; connection news for a few seconds.
        _players = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            LabelSettings = new LabelSettings
            {
                Font = GD.Load<Font>("res://assets/fonts/ShareTechMono-Regular.ttf"),
                FontSize = 18,
                OutlineSize = 4,
                OutlineColor = new Color(0f, 0f, 0f, 0.6f),
            },
        };
        _players.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        _players.OffsetLeft = -500f;
        _players.OffsetRight = -40f;
        _players.OffsetTop = 110f;
        AddChild(_players);
        MoveChild(_players, 1);
        Setup.Visible = false;
        Calibration.Pilot = Pilot;

        _pauseMenu = new MenuRoot { Mode = MenuRoot.MenuMode.Pause };
        AddChild(_pauseMenu);

        UserSettings.Changed += ApplySettings;
        ApplySettings();
    }

    public override void _ExitTree() => UserSettings.Changed -= ApplySettings;

    public override void _UnhandledInput(InputEvent @event)
    {
        // Escape only: the gamepad's B button (ui_cancel) is the flight mode switch in flight.
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F3 or Key.F4 } toggle)
        {
            GetViewport().SetInputAsHandled();
            if (toggle.Keycode == Key.F3)
                UserSettings.ShowOsd = !UserSettings.ShowOsd;
            else
                UserSettings.ShowKeyHelp = !UserSettings.ShowKeyHelp;
            UserSettings.Notify();
            return;
        }
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } && !_pauseMenu.Visible && !Calibration.Visible)
        {
            GetViewport().SetInputAsHandled();
            _pauseMenu.Open();
        }
    }

    private void ApplySettings()
    {
        Help.Visible = UserSettings.ShowKeyHelp;
        _osd.Visible = UserSettings.ShowOsd;
    }

    public override void _Process(double delta)
    {
        UpdatePlayers(delta);
        if (Input.IsActionJustPressed("toggle_setup"))
            Setup.Visible = !Setup.Visible;
        if (Setup.Visible && _drone == null)
            Setup.Text = SetupText();
        if (_drone == null)
            return;

        FlightController fc = Drone.FlightController;
        Battery battery = Drone.Battery;

        _osd.Warning = WarningText(fc, battery);

        if (Setup.Visible)
            Setup.Text = SetupText();
    }


    private void UpdatePlayers(double delta)
    {
        if (Net.NetSession.Status != _lastNetStatus)
        {
            _lastNetStatus = Net.NetSession.Status;
            _netStatusTimer = 6.0;
        }
        _netStatusTimer -= delta;
        string text = "";
        if (Net.NetSession.Instance is { Connected: true } net)
            text = $"ONLINE {net.PlayerCount}\n" + string.Join("\n", net.PlayerNames());
        if (_netStatusTimer > 0.0 && _lastNetStatus != "")
            text = text == "" ? _lastNetStatus.ToUpperInvariant() : text + "\n" + _lastNetStatus.ToUpperInvariant();
        _players.Text = text;
        _players.Visible = _osd.Visible;
    }

    private string WarningText(FlightController fc, Battery battery)
    {
        if (Pilot.IsRadio && !Pilot.IsCalibrated)
            return "RADIO NOT CALIBRATED (F2)";
        if (!fc.Armed && fc.ArmBlockReason != "")
            return $"ARM BLOCKED: {fc.ArmBlockReason}";
        if (battery.CellVoltage < 3.3f && fc.Armed)
            return "LOW BATTERY";
        if (Drone.PropWash > 0.3f)
            return "PROP WASH";
        return "";
    }

    private string SetupText()
    {
        string text = Pilot.UsingKeyboard
            ? "No controller found: using keyboard\n"
            : $"Controller: {Pilot.DeviceName}  ({(Pilot.IsRadio ? "radio" : "gamepad")})\nF2 = calibrate\n";

        float[] axes = Pilot.RawAxes();
        for (int i = 0; i < axes.Length; i++)
            text += $"axis {i}: {axes[i],6:0.00}\n";
        if (!Pilot.UsingKeyboard)
            text += Pilot.PressedButtonsText() + "\n";

        Sticks s = Pilot.Sticks;
        return text + $"\nthrottle {s.Throttle:0.00}  yaw {s.Yaw:0.00}\npitch {s.Pitch:0.00}  roll {s.Roll:0.00}";
    }

}
