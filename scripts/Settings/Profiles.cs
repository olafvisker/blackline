using System.Collections.Generic;
using Godot;

namespace Blackline.Settings;

/// <summary>
/// Hands out the shared drone / tune / rate resources with the user's overrides applied.
/// The instances are kept alive here, so the scenes that reference the same .tres files
/// (e.g. the drone scenes) get these exact instances and see live edits from the menu.
/// </summary>
public static class Profiles
{
    private static readonly Dictionary<string, Resource> Cache = new();

    public static T Get<T>(string path) where T : Resource
    {
        if (!Cache.TryGetValue(path, out Resource resource))
        {
            resource = ResourceLoader.Load<T>(path);
            ResourceStore.Load(resource);
            Cache[path] = resource;
        }
        return (T)resource;
    }

    /// <summary>Loads the overrides of a drone's resources; call before its scene is instantiated.</summary>
    public static void Prepare(DroneInfo drone)
    {
        if (!drone.Tunable)
            return;
        Get<Blackline.Drone.DroneConfig>(drone.ConfigPath);
        Get<Blackline.Flight.PidTune>(drone.TunePath);
        Get<Blackline.Flight.RateProfile>(GameCatalog.RatesPath);
    }

    public static void ResetToDefaults(string path)
    {
        Resource resource = Cache.TryGetValue(path, out Resource cached) ? cached : null;
        if (resource != null)
            ResourceStore.Reset(resource);
    }
}
