using Blackline.Settings;
using Godot;

namespace Blackline.Cameras;

public enum CameraMode
{
    Fpv,
    Chase,
    LineOfSight,
}

/// <summary>
/// Drives the single game camera: FPV (hard-mounted with uptilt, wide field of view),
/// chase, or a pilot standing at the launch spot (line of sight).
/// </summary>
[GlobalClass]
public partial class CameraRig : Camera3D
{
    private const float TiltStep = 5f;

    [Export] public CameraMode Mode { get; set; } = CameraMode.Fpv;

    [ExportGroup("FPV")]
    /// <summary>Horizontal field of view (deg) of the wide rectilinear FPV view. Real 5" FPV cameras see about 120-130 deg.</summary>
    [Export(PropertyHint.Range, "60,150,1")] public float FpvFov { get; set; } = 125f;

    [ExportGroup("Chase")]
    /// <summary>Distance behind the drone, in wheelbases, so small and large drones frame alike.</summary>
    [Export] public float ChaseDistance { get; set; } = 7f;
    [Export] public float ChaseHeight { get; set; } = 2.2f;
    [Export] public float ChaseSmoothing { get; set; } = 8f;
    [Export] public float ChaseFov { get; set; } = 90f;

    [ExportGroup("Line Of Sight")]
    /// <summary>Pilot eye position relative to the drone's spawn point.</summary>
    [Export] public Vector3 PilotOffset { get; set; } = new(0f, 1.7f, 3f);
    [Export] public float LineOfSightFov { get; set; } = 60f;

    /// <summary>Camera uptilt (deg); starts at the drone's configured tilt.</summary>
    public float FpvTilt { get; set; }

    private ICameraTarget _drone;
    private Vector3 _pilotPosition;
    private Vector3 _chaseForward = Vector3.Forward;

    /// <summary>The drone (or bird) to follow. Must already be in the scene tree.</summary>
    public ICameraTarget Target
    {
        get => _drone;
        set
        {
            _drone = value;
            FpvTilt = value.CameraTilt;
            _pilotPosition = value.GlobalPosition + PilotOffset;
            if (value.PreferredMode is { } mode)
                Mode = mode;
        }
    }

    public override void _Ready()
    {
        KeepAspect = KeepAspectEnum.Width;
        DopplerTracking = DopplerTrackingEnum.PhysicsStep;
        Near = 0.005f;
        Far = 2000f;
        Current = true;

        UserSettings.Changed += ReadSettings;
        ReadSettings();
    }

    public override void _ExitTree() => UserSettings.Changed -= ReadSettings;

    private void ReadSettings()
    {
        FpvFov = UserSettings.FpvFov;
    }

    public override void _Process(double delta)
    {
        if (_drone == null)
            return;

        if (Input.IsActionJustPressed("camera_next"))
            Mode = (CameraMode)(((int)Mode + 1) % 3);
        if (Input.IsActionJustPressed("camera_tilt_up"))
            FpvTilt = Mathf.Min(FpvTilt + TiltStep, 60f);
        if (Input.IsActionJustPressed("camera_tilt_down"))
            FpvTilt = Mathf.Max(FpvTilt - TiltStep, 0f);

        switch (Mode)
        {
            case CameraMode.Fpv:
                UpdateFpv();
                break;
            case CameraMode.Chase:
                UpdateChase((float)delta);
                break;
            case CameraMode.LineOfSight:
                UpdateLineOfSight();
                break;
        }
    }

    /// <summary>Narrowest aspect ratio that still gets the full horizontal field of view.</summary>
    private const float ReferenceAspect = 16f / 9f;

    /// <summary>
    /// The field of view settings are horizontal. On normal and wide screens that is kept as is; on screens
    /// narrower than 16:9 (a thin or portrait window) the vertical view of a 16:9 screen is kept instead and
    /// the sides crop - holding the horizontal angle there would blow the vertical one up to absurd values.
    /// </summary>
    private void SetHorizontalFov(float degrees)
    {
        Vector2 size = GetViewport().GetVisibleRect().Size;
        float aspect = size.Y > 0f ? size.X / size.Y : ReferenceAspect;
        if (aspect >= ReferenceAspect)
        {
            KeepAspect = KeepAspectEnum.Width;
            Fov = degrees;
            return;
        }
        KeepAspect = KeepAspectEnum.Height;
        float halfTan = Mathf.Tan(Mathf.DegToRad(Mathf.Min(degrees, 170f)) * 0.5f) / ReferenceAspect;
        Fov = Mathf.RadToDeg(2f * Mathf.Atan(halfTan));
    }

    private void UpdateFpv()
    {
        SetHorizontalFov(FpvFov);
        Transform3D drone = _drone.GlobalTransform;
        Basis tilt = new(Vector3.Right, Mathf.DegToRad(FpvTilt));
        GlobalTransform = new Transform3D(drone.Basis * tilt, drone * _drone.CameraMount);
    }

    private void UpdateChase(float delta)
    {
        SetHorizontalFov(ChaseFov + _drone.FovKick);
        // Follow the drone's heading; keep the last one while it points straight up or down.
        Vector3 forward = -_drone.GlobalBasis.Z with { Y = 0f };
        if (forward.LengthSquared() > 0.01f)
            _chaseForward = forward.Normalized();

        float size = _drone.CameraSize;
        Vector3 target = _drone.GlobalPosition - _chaseForward * ChaseDistance * size + Vector3.Up * ChaseHeight * size;
        float blend = 1f - Mathf.Exp(-ChaseSmoothing * delta);
        GlobalPosition = GlobalPosition.Lerp(target, blend);
        LookAt(_drone.GlobalPosition, Vector3.Up);
    }

    private void UpdateLineOfSight()
    {
        SetHorizontalFov(LineOfSightFov);
        GlobalPosition = _pilotPosition;
        if (!_pilotPosition.IsEqualApprox(_drone.GlobalPosition))
            LookAt(_drone.GlobalPosition, Vector3.Up);
    }
}
