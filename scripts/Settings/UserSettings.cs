using System;
using Godot;

namespace Blackline.Settings;

/// <summary>Display, camera, audio and selection preferences, saved in user://settings.cfg.</summary>
public static class UserSettings
{
    private const string SavePath = "user://settings.cfg";
    private const string Section = "settings";

    public static readonly int[] MsaaLevels = { 0, 2, 4, 8 };
    /// <summary>Frame rate caps; 0 = unlimited. Uncapped, cheap scenes (menus) render thousands of
    /// fps and drive the GPU at full power, which can trip marginal PSUs or overheat the card.</summary>
    public static readonly int[] FpsLimits = { 60, 120, 144, 165, 240, 360, 0 };

    /// <summary>Sun shadow map size, edge filtering and how far shadows reach, per quality level.</summary>
    public record ShadowPreset(string Name, int AtlasSize, RenderingServer.ShadowQuality Filter, float MaxDistance);

    public static readonly ShadowPreset[] ShadowPresets =
    {
        new("Low", 2048, RenderingServer.ShadowQuality.SoftLow, 200f),
        new("Medium", 4096, RenderingServer.ShadowQuality.SoftMedium, 350f),
        new("High", 8192, RenderingServer.ShadowQuality.SoftHigh, 500f),
        new("Ultra", 16384, RenderingServer.ShadowQuality.SoftUltra, 800f),
    };

    public static bool Fullscreen { get; set; }
    public static bool VSync { get; set; }
    /// <summary>Index into <see cref="FpsLimits"/>; default 240.</summary>
    public static int FpsLimitIndex { get; set; } = 4;
    /// <summary>Index into <see cref="MsaaLevels"/>.</summary>
    public static int MsaaIndex { get; set; } = 1;
    /// <summary>0 low .. 3 ultra, see <see cref="ShadowPresets"/>.</summary>
    public static int ShadowQuality { get; set; } = 2;
    public static float MasterVolume { get; set; } = 1f;
    /// <summary>Wind and wildlife ambience, relative to the master volume.</summary>
    public static float AmbientVolume { get; set; } = 1f;
    public static float FpvFov { get; set; } = 125f;
    /// <summary>Upper limit of the fisheye render scale; higher = sharper center, more GPU load.</summary>
    /// <summary>Key help and OSD are not saved: every launch starts with the OSD on and the help off.</summary>
    public static bool ShowKeyHelp { get; set; }
    public static bool ShowOsd { get; set; } = true;
    public static float GamepadDeadband { get; set; } = 0.05f;
    /// <summary>Arming is refused above this tilt (deg); 180 never blocks.</summary>
    public static float ArmAngleLimit { get; set; } = 180f;
    public static int DroneIndex { get; set; }
    public static int MapIndex { get; set; }
    /// <summary>Seed for generated maps (Construction Park).</summary>
    public static int MapSeed { get; set; } = 1337;
    /// <summary>Multiplayer: name shown above your drone, and the last address joined.</summary>
    public static string PlayerName { get; set; } = "Pilot";
    public static string JoinAddress { get; set; } = "127.0.0.1";

    /// <summary>Raised after any setting changed, so live objects (camera, HUD) can re-read them.</summary>
    public static event Action Changed;

    static UserSettings() => Load();

    public static void Notify()
    {
        Changed?.Invoke();
        Save();
    }

    public static void ResetPreferences()
    {
        Fullscreen = false;
        VSync = false;
        FpsLimitIndex = 4;
        MsaaIndex = 1;
        ShadowQuality = 2;
        MasterVolume = 1f;
        AmbientVolume = 1f;
        FpvFov = 125f;
        ShowKeyHelp = false;
        ShowOsd = true;
        GamepadDeadband = 0.05f;
        ArmAngleLimit = 180f;
    }

    /// <summary>Pushes the engine-level settings (window, vsync, AA, volume) to the running game.</summary>
    public static void ApplyEngineSettings(Window root)
    {
        DisplayServer.WindowSetMode(Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);
        DisplayServer.WindowSetVsyncMode(VSync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = FpsLimits[Mathf.Clamp(FpsLimitIndex, 0, FpsLimits.Length - 1)];
        root.Msaa3D = MsaaLevels[Mathf.Clamp(MsaaIndex, 0, MsaaLevels.Length - 1)] switch
        {
            2 => Viewport.Msaa.Msaa2X,
            4 => Viewport.Msaa.Msaa4X,
            8 => Viewport.Msaa.Msaa8X,
            _ => Viewport.Msaa.Disabled,
        };
        AudioServer.SetBusVolumeDb(0, Mathf.LinearToDb(Mathf.Max(MasterVolume, 0.0001f)));
        ApplyShadows(root);
    }

    /// <summary>
    /// Sun shadows: atlas size and filter globally, reach and cascade splits on every directional
    /// light in the scene. The first cascade is kept tight (~12 m) so a 5" drone, with arms about
    /// 1 cm thick, still gets a crisp shadow; a small normal bias keeps thin parts from being eaten.
    /// </summary>
    public static void ApplyShadows(Node root)
    {
        ShadowPreset preset = ShadowPresets[Mathf.Clamp(ShadowQuality, 0, ShadowPresets.Length - 1)];
        RenderingServer.DirectionalShadowAtlasSetSize(preset.AtlasSize, true);
        RenderingServer.DirectionalSoftShadowFilterSetQuality(preset.Filter);

        foreach (Node node in root.FindChildren("*", "DirectionalLight3D", true, false))
            ConfigureSun((DirectionalLight3D)node, preset.MaxDistance);
    }

    public static void ConfigureSun(DirectionalLight3D sun, float maxDistance)
    {
        if (!sun.ShadowEnabled)
            return;
        sun.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits;
        sun.DirectionalShadowMaxDistance = maxDistance;
        // Absolute split distances (m), as fractions of the reach.
        sun.DirectionalShadowSplit1 = Mathf.Min(12f / maxDistance, 0.2f);
        sun.DirectionalShadowSplit2 = Mathf.Min(45f / maxDistance, 0.45f);
        sun.DirectionalShadowSplit3 = Mathf.Min(160f / maxDistance, 0.75f);
        sun.DirectionalShadowBlendSplits = true;
        sun.DirectionalShadowFadeStart = 0.85f;
        // A sun size > 0 switches Godot to PCSS, whose blocker search blurs small casters away:
        // the drone had no shadow at all even 1 m above the ground. The soft filter still smooths edges.
        sun.LightAngularDistance = 0f;
        sun.ShadowBias = 0.03f;
        sun.ShadowNormalBias = 0.5f;
    }

    private static void Load()
    {
        var file = new ConfigFile();
        if (file.Load(SavePath) != Error.Ok)
            return;

        Fullscreen = (bool)file.GetValue(Section, "fullscreen", Fullscreen);
        VSync = (bool)file.GetValue(Section, "vsync", VSync);
        FpsLimitIndex = (int)file.GetValue(Section, "fps_limit", FpsLimitIndex);
        MsaaIndex = (int)file.GetValue(Section, "msaa", MsaaIndex);
        ShadowQuality = (int)file.GetValue(Section, "shadows", ShadowQuality);
        MasterVolume = (float)file.GetValue(Section, "volume", MasterVolume);
        AmbientVolume = (float)file.GetValue(Section, "ambient_volume", AmbientVolume);
        FpvFov = (float)file.GetValue(Section, "fpv_fov", FpvFov);
        GamepadDeadband = (float)file.GetValue(Section, "deadband", GamepadDeadband);
        ArmAngleLimit = (float)file.GetValue(Section, "arm_angle", ArmAngleLimit);
        DroneIndex = (int)file.GetValue(Section, "drone", DroneIndex);
        MapIndex = (int)file.GetValue(Section, "map", MapIndex);
        MapSeed = (int)file.GetValue(Section, "map_seed", MapSeed);
        PlayerName = (string)file.GetValue(Section, "player_name", PlayerName);
        JoinAddress = (string)file.GetValue(Section, "join_address", JoinAddress);
    }

    private static void Save()
    {
        var file = new ConfigFile();
        file.SetValue(Section, "fullscreen", Fullscreen);
        file.SetValue(Section, "vsync", VSync);
        file.SetValue(Section, "fps_limit", FpsLimitIndex);
        file.SetValue(Section, "msaa", MsaaIndex);
        file.SetValue(Section, "shadows", ShadowQuality);
        file.SetValue(Section, "volume", MasterVolume);
        file.SetValue(Section, "ambient_volume", AmbientVolume);
        file.SetValue(Section, "fpv_fov", FpvFov);
        file.SetValue(Section, "deadband", GamepadDeadband);
        file.SetValue(Section, "arm_angle", ArmAngleLimit);
        file.SetValue(Section, "drone", DroneIndex);
        file.SetValue(Section, "map", MapIndex);
        file.SetValue(Section, "map_seed", MapSeed);
        file.SetValue(Section, "player_name", PlayerName);
        file.SetValue(Section, "join_address", JoinAddress);
        file.Save(SavePath);
    }
}
