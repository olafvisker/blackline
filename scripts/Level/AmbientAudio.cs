using Blackline.Settings;
using Godot;

namespace Blackline.Level;

/// <summary>
/// Background ambience of a level: a wind bed that follows the level's wind and gusts
/// (and picks up with altitude) and meadow birds and insects that fade out as you climb away from them.
/// Both are looping recordings played from random positions so every flight sounds a little different.
/// </summary>
[GlobalClass]
public partial class AmbientAudio : Node
{
    // Altitude range (m) over which the birds fade from full volume to almost nothing.
    private const float BirdsFadeStart = 1f;
    private const float BirdsFadeEnd = 5f;
    private const float BirdsFloor = 0f;
    // Wind speed (m/s) at which the wind bed reaches full volume, and the extra gain at high altitude.
    private const float FullWindSpeed = 6f;
    private const float AltitudeWindGain = 0.4f;
    private const float AltitudeWindRange = 80f;
    private const float FadeInSeconds = 2f;
    private const float Smoothing = 1.5f;

    [Export] public AudioStream WindLoop { get; set; }
    [Export] public AudioStream BirdsLoop { get; set; }
    /// <summary>Where the listener is; the camera rig. Used for altitude and local wind.</summary>
    [Export] public Node3D Listener { get; set; }
    /// <summary>Volume of the wind bed at full wind, and of the birds at full volume (dB, the recordings are normalised).</summary>
    [Export(PropertyHint.Range, "-60,0,0.5")] public float WindDb { get; set; } = -17f;
    [Export(PropertyHint.Range, "-60,0,0.5")] public float BirdsDb { get; set; } = -21f;

    private AudioStreamPlayer _wind;
    private AudioStreamPlayer _birds;
    private float _windLevel;
    private float _birdsLevel = 1f;
    private float _age;

    public override void _Ready()
    {
        _wind = CreatePlayer(WindLoop);
        _birds = CreatePlayer(BirdsLoop);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _age += dt;

        Vector3 position = Listener?.GlobalPosition ?? Vector3.Zero;
        float altitude = Mathf.Max(position.Y, 0f);

        float windSpeed = Atmosphere.WindAtOrCalm(position).Length();
        float windTarget = 0.45f + 0.55f * Mathf.Clamp(windSpeed / FullWindSpeed, 0f, 1f);
        windTarget *= 1f + AltitudeWindGain * Mathf.SmoothStep(0f, AltitudeWindRange, altitude);
        float birdsTarget = Mathf.Lerp(1f, BirdsFloor, Mathf.SmoothStep(BirdsFadeStart, BirdsFadeEnd, altitude));

        float blend = 1f - Mathf.Exp(-Smoothing * dt);
        _windLevel = Mathf.Lerp(_windLevel, windTarget, blend);
        _birdsLevel = Mathf.Lerp(_birdsLevel, birdsTarget, blend);

        float master = UserSettings.AmbientVolume * Mathf.Min(_age / FadeInSeconds, 1f);
        SetVolume(_wind, WindDb, _windLevel * master);
        SetVolume(_birds, BirdsDb, _birdsLevel * master);
    }

    private AudioStreamPlayer CreatePlayer(AudioStream stream)
    {
        var player = new AudioStreamPlayer { Stream = stream, VolumeDb = -80f };
        AddChild(player);
        if (stream != null)
            player.Play((float)GD.RandRange(0.0, stream.GetLength()));
        return player;
    }

    private static void SetVolume(AudioStreamPlayer player, float baseDb, float level)
        => player.VolumeDb = baseDb + Mathf.LinearToDb(Mathf.Max(level, 0.0001f));
}
