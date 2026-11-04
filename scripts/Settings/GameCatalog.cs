using Godot;

namespace Blackline.Settings;

/// <param name="Tag">Short label shown on the map card.</param>
/// <param name="Seeded">True when the map is generated from <see cref="UserSettings.MapSeed"/>.</param>
public record MapInfo(string Name, string Description, string ScenePath, string Tag = "", bool Seeded = false);

/// <param name="ConfigPath">Null for things that are not drones (the bird): no tuning pages.</param>
public record DroneInfo(string Name, string Description, string ScenePath, string ConfigPath = null, string TunePath = null)
{
    public bool Tunable => ConfigPath != null;
}

/// <summary>Everything the menu can offer. Add a map or drone here and it shows up in the UI.</summary>
public static class GameCatalog
{
    public const string MainMenuScene = "res://scenes/menu/MainMenu.tscn";
    public const string RatesPath = "res://resources/rates/Freestyle.tres";

    public static readonly MapInfo[] Maps =
    {
        new("Training Grounds", "Clean white plaza with a race course through arches, a colonnade, a rotating ring, an atrium tower and a reflecting pool.", "res://scenes/levels/TrainingGround.tscn", "RACE COURSE"),
        new("Construction Park", "Huge concrete construction site: skeleton towers, car parks, warehouses, ruins, cranes and container yards.", "res://scenes/levels/ConstructionPark.tscn", "GENERATED", true),
    };

    /// <summary>Same order as DroneSelector.Drones in the map scenes.</summary>
    public static readonly DroneInfo[] Drones =
    {
        new("5\" Freestyle", "6S 5-inch freestyle quad. Fast, powerful, unforgiving.",
            "res://scenes/drones/Drone5Inch.tscn", "res://resources/drones/Drone5Inch.tres", "res://resources/drones/Drone5Inch_Tune.tres"),
        new("Air75 Whoop", "1S 75mm whoop. Light, slow and fun around the house.",
            "res://scenes/drones/Whoop75.tscn", "res://resources/drones/Whoop75.tres", "res://resources/drones/Whoop75_Tune.tres"),
        new("Hawk", "Not a drone: a bird. Flap with throttle, glide to rest, tuck your wings and dive. Fly near a flock and it joins you.",
            "res://scenes/birds/Hawk.tscn"),
    };

    public static MapInfo SelectedMap => Maps[Mathf.Clamp(UserSettings.MapIndex, 0, Maps.Length - 1)];
    public static DroneInfo SelectedDrone => Drones[Mathf.Clamp(UserSettings.DroneIndex, 0, Drones.Length - 1)];
}
