using Godot;

namespace Blackline.UI.Menu;

/// <summary>
/// The BLACKLINE splash: italic wordmark on light grey with three slanted stripes (dark, grey,
/// red). <see cref="Reveal"/> animates the stripes sliding in; the same drawing is rendered once to
/// assets/ui/boot_splash.png for the engine's boot screen. <see cref="PlayIntro"/> runs it as an
/// overlay that wipes away to reveal the menu.
/// </summary>
public partial class BrandSplash : Control
{
    public static readonly Color Background = new(0.92f, 0.93f, 0.95f);
    private static readonly Color Ink = new(0.07f, 0.08f, 0.1f);
    private static readonly Color[] StripeColors = { Ink, new(0.62f, 0.64f, 0.68f), new(0.89f, 0.15f, 0.12f) };

    private float _reveal = 1f;

    /// <summary>0 = stripes off screen, 1 = in place.</summary>
    public float Reveal
    {
        get => _reveal;
        set
        {
            _reveal = value;
            QueueRedraw();
        }
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
    }

    public override void _Draw()
    {
        Vector2 size = Size;
        DrawRect(new Rect2(Vector2.Zero, size), Background);

        float h = size.Y;
        float ease = 1f - Mathf.Pow(1f - Mathf.Clamp(_reveal, 0f, 1f), 3f);
        // Three tall slanted stripes on the right, each sliding in a little later.
        for (int i = 0; i < 3; i++)
        {
            float delay = Mathf.Clamp(ease * 1.3f - i * 0.15f, 0f, 1f);
            float x = size.X * (0.62f + i * 0.085f) + (1f - delay) * size.X * 0.6f;
            float w = size.X * 0.05f, slant = h * 0.35f;
            DrawColoredPolygon(new[]
            {
                new Vector2(x + slant, 0f), new Vector2(x + slant + w, 0f),
                new Vector2(x + w - slant * 0.4f, h), new Vector2(x - slant * 0.4f, h),
            }, StripeColors[i]);
        }

        int fontSize = (int)(h * 0.15f);
        Vector2 position = new(size.X * 0.08f, h * 0.5f + fontSize * 0.33f);
        DrawString(UiTheme.Logo, position, "BLACKLINE", HorizontalAlignment.Left, -1, fontSize, new Color(Ink, ease));
        DrawString(UiTheme.DisplaySemi, position + new Vector2(fontSize * 0.06f, fontSize * 0.42f), "FPV DRONE SIMULATOR",
            HorizontalAlignment.Left, -1, (int)(fontSize * 0.22f), new Color(StripeColors[2], ease));
    }

    /// <summary>
    /// Adds the splash on top of <paramref name="parent"/>, starting exactly like the boot image:
    /// it holds, the stripes sweep away and it fades out to reveal what is behind.
    /// </summary>
    public static void PlayIntro(Control parent)
    {
        var splash = new BrandSplash();
        parent.AddChild(splash);
        Tween tween = splash.CreateTween();
        tween.TweenInterval(0.35f);
        tween.TweenProperty(splash, "Reveal", 0f, 0.65f).SetTrans(Tween.TransitionType.Sine);
        tween.Parallel().TweenProperty(splash, "modulate:a", 0f, 0.65f).SetDelay(0.25f);
        tween.TweenCallback(Callable.From(splash.QueueFree));
    }
}
