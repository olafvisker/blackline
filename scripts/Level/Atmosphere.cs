using Godot;

namespace Blackline.Level;

/// <summary>
/// Air properties of a level: density, steady wind and gusts.
/// Place one in a level; drones fall back to calm sea-level air without it.
/// </summary>
[GlobalClass]
public partial class Atmosphere : Node
{
    public const float SeaLevelDensity = 1.225f;

    public static Atmosphere Current { get; private set; }

    /// <summary>Air density (kg/m^3).</summary>
    [Export] public float AirDensity { get; set; } = SeaLevelDensity;
    /// <summary>Steady wind velocity (m/s, world space).</summary>
    [Export] public Vector3 Wind { get; set; } = new(1.5f, 0f, 0.5f);
    /// <summary>Peak gust speed added on top of the steady wind (m/s).</summary>
    [Export] public float GustStrength { get; set; } = 1.5f;
    /// <summary>How quickly gusts change (Hz).</summary>
    [Export] public float GustFrequency { get; set; } = 0.3f;

    private readonly FastNoiseLite _noise = new() { NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin };
    private float _time;

    public override void _EnterTree() => Current = this;

    public override void _ExitTree()
    {
        if (Current == this)
            Current = null;
    }

    public override void _PhysicsProcess(double delta) => _time += (float)delta;

    /// <summary>Wind velocity at a world position (m/s).</summary>
    public Vector3 WindAt(Vector3 position)
    {
        float t = _time * GustFrequency * 100f;
        float x = position.X * 0.5f;
        var gust = new Vector3(
            _noise.GetNoise3D(t, x, 0f),
            _noise.GetNoise3D(t, x, 100f) * 0.3f,
            _noise.GetNoise3D(t, x, 200f));
        return Wind + gust * GustStrength;
    }

    public static float DensityOrDefault => Current?.AirDensity ?? SeaLevelDensity;

    public static Vector3 WindAtOrCalm(Vector3 position) => Current?.WindAt(position) ?? Vector3.Zero;
}
