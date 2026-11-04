using Blackline.Cameras;
using Blackline.Creatures;
using Blackline.Drone;
using Blackline.Settings;
using Godot;

namespace Blackline.UI.Menu;

/// <summary>
/// Main menu backdrop: the selected drone hovering in the level with its props spinning (or the
/// bird gliding with the odd lazy wingbeat), physics off, gently bobbing and banking, filmed by a
/// slowly drifting camera. Swaps live when another drone is picked; the framing scales with its size.
/// </summary>
[GlobalClass]
public partial class MenuShowcase : Node3D
{
    /// <summary>Size (<see cref="ICameraTarget.CameraSize"/>) the offsets below were framed for: the 5" quad's wheelbase.</summary>
    private const float ReferenceSize = 0.225f;

    [Export] public Camera3D Camera { get; set; }
    /// <summary>Where the camera looks, relative to the drone, so the drone sits right of the menu.</summary>
    [Export] public Vector3 LookOffset { get; set; } = new(-0.34f, 0.22f, 0f);
    [Export] public Vector3 CameraOffset { get; set; } = new(-0.45f, -0.5f, 0.75f);
    /// <summary>Look and camera offsets while a menu page is open: the drone moves into the free space right of the panel.</summary>
    [Export] public Vector3 PanelLookOffset { get; set; } = new(-0.16f, -0.1f, 0f);
    [Export] public Vector3 PanelCameraOffset { get; set; } = new(-0.36f, 0.3f, 0.72f);

    private Node3D _model;
    private DroneBody _drone;
    private BirdBody _bird;
    private int _shownIndex = -1;
    private float _scale = 1f;
    private Transform3D _home;
    private float _time;
    private float _panel;
    private float _panelTarget;

    /// <summary>Called by the menu: pans the camera so the drone is not hidden behind the page panel.</summary>
    public void SetPanelOpen(bool open, bool animate)
    {
        _panelTarget = open ? 1f : 0f;
        if (!animate)
            _panel = _panelTarget;
    }

    public override void _Ready()
    {
        _home = GlobalTransform;
        UserSettings.Changed += OnSettingsChanged;
        ShowSelected();
    }

    public override void _ExitTree() => UserSettings.Changed -= OnSettingsChanged;

    private void OnSettingsChanged()
    {
        if (UserSettings.DroneIndex != _shownIndex)
            ShowSelected();
    }

    private void ShowSelected()
    {
        _model?.QueueFree();
        _shownIndex = UserSettings.DroneIndex;
        DroneInfo info = GameCatalog.SelectedDrone;
        Profiles.Prepare(info); // show the user's build (wheelbase etc.), not the shipped one
        _model = GD.Load<PackedScene>(info.ScenePath).Instantiate<Node3D>();
        AddChild(_model);
        _model.SetPhysicsProcess(false);

        _drone = _model as DroneBody;
        _bird = _model as BirdBody;
        if (_drone != null)
            _drone.Freeze = true;
        // Silent in the menu.
        foreach (Node child in _model.GetChildren())
            if (child is MotorAudio or BirdAudio)
                child.QueueFree();
        _scale = _model is ICameraTarget target ? target.CameraSize / ReferenceSize : 1f;
        if (_bird != null)
            _scale *= 1.6f; // a wide flat shape: give it more room than its body size suggests
    }

    public override void _Process(double delta)
    {
        if (_model == null)
            return;
        float dt = (float)delta;
        _time += dt;

        if (_drone?.Motors != null)
        {
            // Hover power with a little life in it.
            for (int i = 0; i < _drone.Motors.Length; i++)
            {
                float output = 0.32f + 0.04f * Mathf.Sin(_time * 1.7f + i * 1.3f);
                _drone.Motors[i].Update(output, _drone.Battery.Voltage, dt);
            }
        }
        else if (_bird != null)
        {
            // Glide, with a few slow wingbeats every few seconds.
            float burst = Mathf.Clamp(Mathf.Sin(_time * 0.7f) * 3f - 2f, 0f, 1f);
            _bird.Pose(0.04f + 0.5f * burst, _time * Mathf.Tau * 2.6f, 0f);
        }

        Vector3 bob = new Vector3(Mathf.Sin(_time * 0.37f) * 0.03f, Mathf.Sin(_time * 0.83f) * 0.025f, Mathf.Sin(_time * 0.29f) * 0.03f) * _scale;
        // Tilted towards the camera so the top of the drone shows.
        Vector3 attitude = new Vector3(Mathf.Sin(_time * 0.6f) * 0.04f + 0.2f, Mathf.Sin(_time * 0.21f) * 0.15f + 0.75f, Mathf.Sin(_time * 0.45f) * 0.05f + 0.25f);
        Vector3 lift = Vector3.Zero;
        if (_bird != null)
        {
            // Up in the air, nose level, in a gentle gliding bank.
            attitude = new Vector3(Mathf.Sin(_time * 0.5f) * 0.04f + 0.05f, Mathf.Sin(_time * 0.21f) * 0.15f + 0.75f, Mathf.Sin(_time * 0.35f) * 0.12f + 0.3f);
            lift = Vector3.Up * 0.45f;
        }
        _model.GlobalTransform = new Transform3D(_home.Basis * Basis.FromEuler(attitude), _home.Origin + lift + bob);

        if (Camera != null)
        {
            _panel = Mathf.Lerp(_panel, _panelTarget, 1f - Mathf.Exp(-dt * 5f));
            float t = Mathf.SmoothStep(0f, 1f, _panel);
            Vector3 drift = new Vector3(Mathf.Sin(_time * 0.11f) * 0.12f, Mathf.Sin(_time * 0.17f) * 0.05f, 0f) * _scale;
            Vector3 center = _home.Origin + (_bird != null ? Vector3.Up * 0.45f : Vector3.Zero);
            Vector3 eye = center + _home.Basis * ((CameraOffset.Lerp(PanelCameraOffset, t) * _scale) + drift);
            Camera.LookAtFromPosition(eye, center + _home.Basis * (LookOffset.Lerp(PanelLookOffset, t) * _scale), Vector3.Up);
        }
    }
}
