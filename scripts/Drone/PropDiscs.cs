using Godot;

namespace Blackline.Drone;

/// <summary>
/// Propellers drawn like a camera sees them: blades turn with the simulated motor speed and are
/// smeared over a short shutter time (see prop_blur.gdshader). Slow props look crisp and strobe,
/// fast ones blur into a disc.
/// </summary>
[GlobalClass]
public partial class PropDiscs : Node3D
{
    private static readonly Shader PropShader = GD.Load<Shader>("res://assets/shaders/prop_blur.gdshader");

    [Export] public DroneBody Drone { get; set; }
    [Export] public Color BladeColor { get; set; } = new(0.07f, 0.07f, 0.09f);
    [Export] public Color TipColor { get; set; } = new(0.85f, 0.15f, 0.12f);
    /// <summary>Exposure time of the virtual camera (s). Daylight action cams use about 1/500.</summary>
    [Export] public float ShutterTime { get; set; } = 1f / 500f;
    /// <summary>Mesh node of the model's own (static) props: shown while the motors are stopped.</summary>
    [Export] public string StaticPropsNode { get; set; } = "Motor_Top";

    private Node3D _staticProps;
    private MeshInstance3D[] _discs;

    private ShaderMaterial[] _materials;
    private float[] _angles;

    public override void _Ready()
    {
        Drone ??= GetParent<DroneBody>();
        CallDeferred(MethodName.CreateProps);
    }

    public override void _Process(double delta)
    {
        if (_materials == null)
            return;

        bool spinning = false;
        foreach (Motor motor in Drone.Motors)
            spinning |= motor.NormalizedSpeed > 0.01f;
        if (_staticProps != null)
            _staticProps.Visible = !spinning;
        foreach (MeshInstance3D disc in _discs)
            disc.Visible = spinning || _staticProps == null;

        for (int i = 0; i < _materials.Length; i++)
        {
            Motor motor = Drone.Motors[i];
            float omega = motor.Omega;
            _angles[i] = Mathf.PosMod(_angles[i] + omega * (float)delta, Mathf.Tau);
            _materials[i].SetShaderParameter("angle", _angles[i]);
            _materials[i].SetShaderParameter("blur", Mathf.Abs(omega) * ShutterTime);
            _materials[i].SetShaderParameter("spin", motor.SpinDirection * Mathf.Sign(omega == 0f ? 1f : omega));
        }
    }

    private void CreateProps()
    {
        float diameter = Drone.Config.PropRadius * 2f;
        var mesh = new PlaneMesh { Size = new Vector2(diameter, diameter) };
        _staticProps = Drone.FindChild(StaticPropsNode, true, false) as Node3D;
        _discs = new MeshInstance3D[Drone.Motors.Length];
        _materials = new ShaderMaterial[Drone.Motors.Length];
        _angles = new float[Drone.Motors.Length];
        for (int i = 0; i < Drone.Motors.Length; i++)
        {
            _materials[i] = new ShaderMaterial { Shader = PropShader };
            _materials[i].SetShaderParameter("blade_color", BladeColor);
            _materials[i].SetShaderParameter("tip_color", TipColor);
            _materials[i].SetShaderParameter("blades", Drone.Config.PropBlades);
            _angles[i] = GD.Randf() * Mathf.Tau;
            AddChild(_discs[i] = new MeshInstance3D
            {
                Mesh = mesh,
                MaterialOverride = _materials[i],
                Position = Drone.Motors[i].Position + new Vector3(0f, 0.004f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
    }
}
