using Blackline.Drone;
using Godot;

namespace Blackline.UI.Menu;

/// <summary>
/// Main menu backdrop: a drone hovering in the level with its props spinning (physics off),
/// gently bobbing and banking, filmed by a slowly drifting camera.
/// </summary>
[GlobalClass]
public partial class MenuShowcase : Node3D
{
    [Export] public PackedScene DroneScene { get; set; }
    [Export] public Camera3D Camera { get; set; }
    /// <summary>Where the camera looks, relative to the drone, so the drone sits right of the menu.</summary>
    [Export] public Vector3 LookOffset { get; set; } = new(-0.34f, 0.22f, 0f);
    [Export] public Vector3 CameraOffset { get; set; } = new(-0.45f, -0.5f, 0.75f);
    /// <summary>Look and camera offsets while a menu page is open: the drone moves into the free space right of the panel.</summary>
    [Export] public Vector3 PanelLookOffset { get; set; } = new(-0.16f, -0.1f, 0f);
    [Export] public Vector3 PanelCameraOffset { get; set; } = new(-0.36f, 0.3f, 0.72f);

    private DroneBody _drone;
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
        _drone = DroneScene.Instantiate<DroneBody>();
        AddChild(_drone);
        _drone.Freeze = true;
        _drone.SetPhysicsProcess(false);
        // Silent in the menu: no motor sound.
        foreach (Node child in _drone.GetChildren())
            if (child is MotorAudio audio)
                audio.QueueFree();
    }

    public override void _Process(double delta)
    {
        if (_drone?.Motors == null)
            return;
        float dt = (float)delta;
        _time += dt;

        // Hover power with a little life in it.
        for (int i = 0; i < _drone.Motors.Length; i++)
        {
            float output = 0.32f + 0.04f * Mathf.Sin(_time * 1.7f + i * 1.3f);
            _drone.Motors[i].Update(output, _drone.Battery.Voltage, dt);
        }

        var bob = new Vector3(Mathf.Sin(_time * 0.37f) * 0.03f, Mathf.Sin(_time * 0.83f) * 0.025f, Mathf.Sin(_time * 0.29f) * 0.03f);
        // Tilted towards the camera so the top of the drone shows.
        var attitude = new Vector3(Mathf.Sin(_time * 0.6f) * 0.04f + 0.2f, Mathf.Sin(_time * 0.21f) * 0.15f + 0.75f, Mathf.Sin(_time * 0.45f) * 0.05f + 0.25f);
        _drone.GlobalTransform = new Transform3D(_home.Basis * Basis.FromEuler(attitude), _home.Origin + bob);

        if (Camera != null)
        {
            _panel = Mathf.Lerp(_panel, _panelTarget, 1f - Mathf.Exp(-dt * 5f));
            float t = Mathf.SmoothStep(0f, 1f, _panel);
            Vector3 drift = new(Mathf.Sin(_time * 0.11f) * 0.12f, Mathf.Sin(_time * 0.17f) * 0.05f, 0f);
            Vector3 eye = _home.Origin + _home.Basis * (CameraOffset.Lerp(PanelCameraOffset, t) + drift);
            Camera.LookAtFromPosition(eye, _home.Origin + _home.Basis * LookOffset.Lerp(PanelLookOffset, t), Vector3.Up);
        }
    }
}
