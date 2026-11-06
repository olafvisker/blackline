using System.Collections.Generic;
using Godot;

namespace Blackline.Audio;

/// <summary>
/// Cheap room acoustics from ray casts around the listener. Every frame a few rays go out
/// horizontally, upward and nearly straight up (at a random rotation, so over a few frames they sample
/// all directions) and the results are smoothed into:
/// - enclosure: how close the walls and a roof are. Drives the reverb level and muffles the outdoor
///   ambience (inside a tunnel the birds and wind are faint and dull; in the open the sound is dry);
/// - room size: the mean distance of the surfaces hit, for the reverb's decay and pre-delay;
/// - echoes: surfaces more than a few metres away throw back distinct slap echoes, timed by their
///   round trip at the speed of sound and panned to the side they are on.
/// World sounds (in the <see cref="SourceGroup"/> group) that are hidden behind something from the
/// listener's point of view go through a low-pass and get quieter.
/// </summary>
[GlobalClass]
public partial class Acoustics : Node
{
    public const string SourceGroup = "acoustic_source";

    private const float MaxDistance = 60f;
    private const float SpeedOfSound = 343f;
    /// <summary>Surfaces closer than this blend into the reverb; farther ones are heard as echoes.</summary>
    private const float EchoMinDistance = 8f;
    private const float Smoothing = 2.5f;
    private const float OcclusionSmoothing = 8f;
    /// <summary>
    /// How fast an echo's delay may change (ms per second). The delay taps jump without interpolation,
    /// so the delay glides in small steps instead of clicking.
    /// </summary>
    private const float DelaySlewMs = 40f;
    private const float OccludedVolumeDb = -6f;

    // Ray rings: elevation (deg) and ray count.
    private static readonly (float Elevation, int Count)[] Rings = { (0f, 8), (40f, 6), (82f, 2) };

    [Export] public Node3D Listener { get; set; }

    private readonly RandomNumberGenerator _random = new();
    private readonly List<(float Distance, float Pan)> _farHits = new();
    private readonly Godot.Collections.Array<Rid> _exclude = new();

    private float _enclosure;
    private float _roomDistance = MaxDistance;
    private float _nearDistance = 20f, _farDistance = 40f;
    private float _nearStrength, _farStrength;
    private float _nearPan, _farPan;
    private float _tap1Ms = 100f, _tap2Ms = 200f;

    public override void _Ready() => AudioBuses.Ensure();

    public override void _ExitTree() => AudioBuses.Reset();

    public override void _Process(double delta)
    {
        if (Listener == null || !Listener.IsInsideTree())
            return;
        float dt = (float)delta;
        PhysicsDirectSpaceState3D space = Listener.GetWorld3D().DirectSpaceState;
        UpdateExclusions();

        Probe(space, dt);
        ApplyRoom(dt);
        UpdateOcclusion(space, dt);
    }

    /// <summary>The body the listener rides on (the FPV drone) must not count as a wall.</summary>
    private void UpdateExclusions()
    {
        _exclude.Clear();
        if (Listener is Cameras.CameraRig { Target: CollisionObject3D body })
            _exclude.Add(body.GetRid());
    }

    private void Probe(PhysicsDirectSpaceState3D space, float dt)
    {
        Vector3 origin = Listener.GlobalPosition;
        Vector3 right = Listener.GlobalBasis.X;
        float yawOffset = _random.Randf() * Mathf.Tau;

        float sideCloseness = 0f, roofCloseness = 0f;
        int sideRays = 0, roofRays = 0, rays = 0, hits = 0;
        float distanceSum = 0f;
        _farHits.Clear();

        foreach ((float elevation, int count) in Rings)
        {
            for (int i = 0; i < count; i++)
            {
                float yaw = yawOffset + (i + elevation / 90f) * Mathf.Tau / count;
                float pitch = Mathf.DegToRad(Mathf.Min(elevation + _random.RandfRange(-8f, 8f), 89f));
                var direction = new Vector3(Mathf.Cos(pitch) * Mathf.Sin(yaw), Mathf.Sin(pitch), Mathf.Cos(pitch) * Mathf.Cos(yaw));

                float distance = Cast(space, origin, origin + direction * MaxDistance, out _);
                bool hit = distance < MaxDistance;
                float closeness = hit ? 1f - Mathf.SmoothStep(3f, 35f, distance) : 0f;
                if (elevation < 1f)
                {
                    sideCloseness += closeness;
                    sideRays++;
                }
                else
                {
                    roofCloseness += closeness;
                    roofRays++;
                }

                rays++;
                if (!hit)
                    continue;
                hits++;
                distanceSum += distance;
                if (distance > EchoMinDistance)
                    _farHits.Add((distance, direction.Dot(right)));
            }
        }

        // A roof matters more than walls: an alley is still mostly outdoors, a tunnel is not.
        float enclosure = 0.35f * sideCloseness / sideRays + 0.65f * roofCloseness / roofRays;
        float roomDistance = hits > 0 ? distanceSum / hits : MaxDistance;

        float blend = 1f - Mathf.Exp(-Smoothing * dt);
        _enclosure = Mathf.Lerp(_enclosure, enclosure, blend);
        _roomDistance = Mathf.Lerp(_roomDistance, roomDistance, blend);

        // Echoes: the nearer and the farther half of the distant surfaces become the two delay taps.
        float nearStrength = 0f, farStrength = 0f;
        if (_farHits.Count > 0)
        {
            _farHits.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            int half = (_farHits.Count + 1) / 2;
            Average(0, half, out float nearDistance, out float nearPan);
            _nearDistance = Mathf.Lerp(_nearDistance, nearDistance, blend);
            _nearPan = Mathf.Lerp(_nearPan, nearPan, blend);
            nearStrength = Mathf.Min(2f * half / rays, 1f);
            if (_farHits.Count > half)
            {
                Average(half, _farHits.Count, out float farDistance, out float farPan);
                _farDistance = Mathf.Lerp(_farDistance, farDistance, blend);
                _farPan = Mathf.Lerp(_farPan, farPan, blend);
                farStrength = Mathf.Min(2f * (_farHits.Count - half) / rays, 1f);
            }
        }
        _nearStrength = Mathf.Lerp(_nearStrength, nearStrength, blend);
        _farStrength = Mathf.Lerp(_farStrength, farStrength, blend);
    }

    private void Average(int from, int to, out float distance, out float pan)
    {
        distance = 0f;
        pan = 0f;
        for (int i = from; i < to; i++)
        {
            distance += _farHits[i].Distance;
            pan += _farHits[i].Pan;
        }
        distance /= to - from;
        pan /= to - from;
    }

    private void ApplyRoom(float dt)
    {
        AudioEffectReverb reverb = AudioBuses.Reverb;
        float size = Mathf.SmoothStep(2f, 30f, _roomDistance);
        // A hint of reverb even in the open (ground, distant buildings), a lot in a tunnel.
        reverb.Wet = 0.015f + 0.33f * _enclosure;
        reverb.RoomSize = Mathf.Lerp(0.3f, 0.85f, size);
        reverb.Damping = Mathf.Lerp(0.55f, 0.4f, size);
        reverb.PredelayMsec = Mathf.Lerp(20f, 50f, size);

        AudioEffectDelay echo = AudioBuses.Echo;
        float slew = DelaySlewMs * dt;
        _tap1Ms = Mathf.MoveToward(_tap1Ms, RoundTripMs(_nearDistance), slew);
        _tap2Ms = Mathf.MoveToward(_tap2Ms, RoundTripMs(_farDistance), slew);
        echo.Tap1DelayMs = _tap1Ms;
        echo.Tap2DelayMs = _tap2Ms;
        echo.Tap1LevelDb = EchoDb(_nearDistance, _nearStrength);
        echo.Tap2LevelDb = EchoDb(_farDistance, _farStrength) - 2f;
        echo.Tap1Pan = Mathf.Clamp(_nearPan * 0.8f, -1f, 1f);
        echo.Tap2Pan = Mathf.Clamp(_farPan * 0.8f, -1f, 1f);

        // Outdoor ambience heard from inside: duller and quieter.
        float muffle = Mathf.Pow(_enclosure, 1.5f);
        AudioBuses.AmbienceFilter.CutoffHz = Mathf.Exp(Mathf.Lerp(Mathf.Log(AudioBuses.OpenAirCutoffHz), Mathf.Log(900f), muffle));
        AudioServer.SetBusVolumeDb(AudioServer.GetBusIndex(AudioBuses.Ambience), -10f * muffle);
    }

    private static float RoundTripMs(float distance) => 2f * distance / SpeedOfSound * 1000f;

    /// <summary>Louder for more wall area, quieter with distance, and merged into the reverb when enclosed.</summary>
    private float EchoDb(float distance, float strength)
    {
        if (strength < 0.01f)
            return -60f;
        float db = -9f + Mathf.LinearToDb(strength) - Mathf.LinearToDb(Mathf.Max(distance, 10f) / 10f) - 8f * _enclosure;
        return Mathf.Clamp(db, -60f, -8f);
    }

    private void UpdateOcclusion(PhysicsDirectSpaceState3D space, float dt)
    {
        Vector3 origin = Listener.GlobalPosition;
        float blend = 1f - Mathf.Exp(-OcclusionSmoothing * dt);
        foreach (Node node in GetTree().GetNodesInGroup(SourceGroup))
        {
            if (node is not AudioStreamPlayer3D source)
                continue;
            Vector3 target = source.GlobalPosition;
            bool blocked = false;
            // Skip the listener's own drone; a hit right at the source is the source's own body.
            if (origin.DistanceTo(target) > 0.7f)
            {
                float distance = Cast(space, origin, target, out Vector3 point);
                blocked = distance < MaxDistance && point.DistanceTo(target) > 0.6f;
            }

            float occlusion = (float)source.GetMeta("occlusion", 0f);
            occlusion = Mathf.Lerp(occlusion, blocked ? 1f : 0f, blend);
            source.SetMeta("occlusion", occlusion);
            source.Bus = occlusion > 0.5f ? AudioBuses.WorldOccluded : AudioBuses.World;
            source.VolumeDb = OccludedVolumeDb * occlusion;
        }
    }

    /// <summary>Distance to the first surface along the segment, or <see cref="MaxDistance"/> for none.</summary>
    private float Cast(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to, out Vector3 point)
    {
        var query = PhysicsRayQueryParameters3D.Create(from, to, uint.MaxValue, _exclude);
        Godot.Collections.Dictionary result = space.IntersectRay(query);
        if (result.Count == 0)
        {
            point = to;
            return MaxDistance;
        }
        point = (Vector3)result["position"];
        return from.DistanceTo(point);
    }
}
