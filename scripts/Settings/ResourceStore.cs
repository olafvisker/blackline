using System.Collections.Generic;
using Godot;

namespace Blackline.Settings;

/// <summary>
/// Persists the stored properties of any Resource (drone config, PID tune, rates) as user
/// overrides in user://profiles/&lt;resource name&gt;.cfg, without touching the shipped .tres.
/// A property missing from the override file keeps its shipped value, so new properties
/// added in later versions are never wiped out.
/// </summary>
public static class ResourceStore
{
    private const string Directory = "user://profiles/";
    private const string Section = "values";

    public static void Save(Resource resource)
    {
        string path = FileFor(resource);
        if (path == null)
            return;

        DirAccess.MakeDirRecursiveAbsolute(Directory);
        var file = new ConfigFile();
        foreach (string name in StoredProperties(resource))
            file.SetValue(Section, name, resource.Get(name));
        file.Save(path);
    }

    /// <summary>Applies saved overrides on top of the resource's current values.</summary>
    public static void Load(Resource resource)
    {
        string path = FileFor(resource);
        var file = new ConfigFile();
        if (path == null || file.Load(path) != Error.Ok)
            return;

        foreach (string name in StoredProperties(resource))
        {
            if (file.HasSectionKey(Section, name))
                resource.Set(name, file.GetValue(Section, name));
        }
    }

    /// <summary>Restores the shipped values and deletes the user override.</summary>
    public static void Reset(Resource resource)
    {
        string path = FileFor(resource);
        if (path == null)
            return;

        if (FileAccess.FileExists(path))
            DirAccess.RemoveAbsolute(path);

        Resource shipped = ResourceLoader.Load(resource.ResourcePath, "", ResourceLoader.CacheMode.Ignore);
        foreach (string name in StoredProperties(resource))
            resource.Set(name, shipped.Get(name));
    }

    private static string FileFor(Resource resource) =>
        string.IsNullOrEmpty(resource.ResourcePath) ? null : Directory + resource.ResourcePath.GetFile().GetBaseName() + ".cfg";

    private static IEnumerable<string> StoredProperties(Resource resource)
    {
        foreach (var property in resource.GetPropertyList())
        {
            string name = property["name"].AsString();
            long usage = property["usage"].AsInt64();
            bool stored = (usage & (long)PropertyUsageFlags.Storage) != 0;
            bool builtIn = name == "script" || name.StartsWith("resource_") || name.Contains('/');
            if (stored && !builtIn)
                yield return name;
        }
    }
}
