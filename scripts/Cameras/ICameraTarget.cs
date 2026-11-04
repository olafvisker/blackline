using Godot;

namespace Blackline.Cameras;

/// <summary>Anything the camera rig can follow: a drone or the player's bird.</summary>
public interface ICameraTarget
{
    Transform3D GlobalTransform { get; }
    Vector3 GlobalPosition { get; }
    Basis GlobalBasis { get; }
    /// <summary>Eye/FPV camera position relative to the body (m).</summary>
    Vector3 CameraMount { get; }
    /// <summary>Default FPV uptilt (deg).</summary>
    float CameraTilt { get; }
    /// <summary>Rough body size (m); the chase camera distance scales with it.</summary>
    float CameraSize { get; }
    /// <summary>Extra chase field of view (deg), e.g. a speed rush.</summary>
    float FovKick => 0f;
    /// <summary>Camera mode to start in when this target spawns (null = keep the current one).</summary>
    CameraMode? PreferredMode => null;
}
