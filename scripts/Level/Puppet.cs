using Blackline.Creatures;
using Blackline.Drone;
using Blackline.Settings;
using Godot;

namespace Blackline.Level;

/// <summary>
/// A drone or bird that is only shown, not simulated: physics off, no collisions, posed from outside.
/// Used for the main menu showcase and for other players in multiplayer.
/// </summary>
public static class Puppet
{
    public static Node3D Spawn(int droneIndex, Node parent, bool keepSound)
    {
        DroneInfo info = GameCatalog.Drones[Mathf.Clamp(droneIndex, 0, GameCatalog.Drones.Length - 1)];
        Profiles.Prepare(info);
        var model = GD.Load<PackedScene>(info.ScenePath).Instantiate<Node3D>();
        parent.AddChild(model);
        model.SetPhysicsProcess(false);
        if (model is CollisionObject3D body)
        {
            body.CollisionLayer = 0;
            body.CollisionMask = 0;
        }
        if (model is DroneBody drone)
            drone.Freeze = true;
        foreach (Node child in model.GetChildren())
            if (child is BirdAudio || (child is MotorAudio && !keepSound))
                child.QueueFree();
        return model;
    }

    /// <summary>Spins a puppet drone's props at a motor command, or flaps a puppet bird's wings.</summary>
    public static void Animate(Node3D model, float flapOrThrottle, float fold, float phase, float dt)
    {
        if (model is DroneBody { Motors: not null } drone)
        {
            foreach (Motor motor in drone.Motors)
                motor.Update(flapOrThrottle, drone.Battery.Voltage, dt);
        }
        else if (model is BirdBody bird)
            bird.Pose(flapOrThrottle, phase, fold);
    }
}
