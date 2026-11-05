using System;
using Blackline.Settings;
using Godot;

namespace Blackline.UI.Menu;

/// <summary>Display, camera, audio and interface preferences. Everything applies immediately.</summary>
public partial class SettingsPage : MenuPage
{
    public override string Title => "Settings";
    public override string Subtitle => "Display, camera and audio";

    public SettingsPage(MenuRoot root) : base(root)
    {
        Heading(this, "Display");
        Toggle(this, "Fullscreen", () => UserSettings.Fullscreen, v => UserSettings.Fullscreen = v, Apply);
        Toggle(this, "VSync", () => UserSettings.VSync, v => UserSettings.VSync = v, Apply,
            "Off gives the lowest input latency; turn it on if you see tearing.");
        Choice(this, "Frame rate limit", Array.ConvertAll(UserSettings.FpsLimits, f => f == 0 ? "Unlimited" : $"{f} fps"),
            () => UserSettings.FpsLimitIndex, v => UserSettings.FpsLimitIndex = v, Apply,
            "Caps GPU load. Unlimited can push the GPU to full power even in menus.");
        Choice(this, "Anti-aliasing (MSAA)", new[] { "Off", "2x", "4x", "8x" }, () => UserSettings.MsaaIndex, v => UserSettings.MsaaIndex = v, Apply);
        Choice(this, "Shadow quality", Array.ConvertAll(UserSettings.ShadowPresets, p => p.Name),
            () => UserSettings.ShadowQuality, v => UserSettings.ShadowQuality = v, Apply,
            "Sharpness and reach of sun shadows. Ultra uses the softest filter and shows shadows up to 800 m.");

        Heading(this, "FPV camera");
        Number(this, "Field of view", 60f, 150f, 1f, () => UserSettings.FpvFov, v => UserSettings.FpvFov = v, Apply, "°",
            "Horizontal field of view of the FPV camera. 120-130° is typical.");

        Heading(this, "Audio");
        Number(this, "Master volume", 0f, 100f, 1f, () => UserSettings.MasterVolume * 100f, v => UserSettings.MasterVolume = v / 100f, Apply, " %");
        Number(this, "Ambient volume", 0f, 100f, 1f, () => UserSettings.AmbientVolume * 100f, v => UserSettings.AmbientVolume = v / 100f, Apply, " %",
            "Wind and wildlife in the background.");

        Heading(this, "Flight");
        Number(this, "Arming angle limit", 0f, 180f, 5f, () => UserSettings.ArmAngleLimit, v => UserSettings.ArmAngleLimit = v, Apply, "°",
            "Arming is refused when the drone is tilted more than this. 180° never blocks arming (turtle mode and flips included).");

        Heading(this, "Interface");
        Toggle(this, "Show OSD", () => UserSettings.ShowOsd, v => UserSettings.ShowOsd = v, Apply, "Flight data overlay. F3 in flight.");
        Toggle(this, "Show key help", () => UserSettings.ShowKeyHelp, v => UserSettings.ShowKeyHelp = v, Apply, "Key and button reference. F4 in flight.");

        AddChild(new Control { CustomMinimumSize = new Vector2(0, 16) });
        ActionButton(this, "Reset settings to defaults", () =>
        {
            UserSettings.ResetPreferences();
            Apply();
            RefreshRows();
        });
    }

    private void Apply()
    {
        UserSettings.Notify();
        UserSettings.ApplyEngineSettings(GetTree().Root);
    }
}
