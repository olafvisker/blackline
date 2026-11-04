using Blackline.Cameras;
using Blackline.Controls;
using Blackline.Creatures;
using Blackline.Drone;
using Blackline.Settings;
using Blackline.UI;
using Godot;
using Godot.Collections;

namespace Blackline.Level;

/// <summary>
/// Spawns the selected drone at this node's position and hooks it up to the
/// pilot, camera and HUD. Entries can be drones or the bird. "next_drone" swaps to the next drone in the list.
/// </summary>
[GlobalClass]
public partial class DroneSelector : Node3D
{
    [Export] public Array<PackedScene> Drones { get; set; } = new();
    [Export] public PilotInput Pilot { get; set; }
    [Export] public CameraRig CameraRig { get; set; }
    [Export] public Hud Hud { get; set; }

    /// <summary>The flying player: a <see cref="DroneBody"/> or a <see cref="BirdBody"/>.</summary>
    public Node3D Current { get; private set; }

    private int _index;

    public override void _Ready() => Spawn(Mathf.Clamp(UserSettings.DroneIndex, 0, Drones.Count - 1));

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event.IsActionPressed("next_drone") && Drones.Count > 1)
        {
            Spawn((_index + 1) % Drones.Count);
            UserSettings.DroneIndex = _index;
            UserSettings.Notify();
        }
    }

    private void Spawn(int index)
    {
        Current?.QueueFree();

        _index = index;
        // The menu's tuning and rates apply to the shared resources the drone scene uses.
        if (index < GameCatalog.Drones.Length)
            Profiles.Prepare(GameCatalog.Drones[index]);
        Current = Drones[index].Instantiate<Node3D>();
        if (Current is DroneBody drone)
            drone.Pilot = Pilot;
        else if (Current is BirdBody bird)
            bird.Pilot = Pilot;
        AddChild(Current);

        CameraRig.Target = (ICameraTarget)Current;
        Hud.Drone = Current as DroneBody;
        Hud.Bird = Current as BirdBody;
    }
}
