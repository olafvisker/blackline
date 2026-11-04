using Blackline.Creatures;
using Blackline.Drone;
using Blackline.Flight;
using Godot;

namespace Blackline.UI;

/// <summary>
/// Clean digital OSD over the FPV view: a few monospaced white items with a soft outline
/// (mode, timer, battery, speed) and blinking warnings. Toggle with F3.
/// </summary>
public partial class OsdView : Control
{
    private const int Size = 24;
    private const int SmallSize = 18;
    private static readonly Color Ink = new(1f, 1f, 1f, 0.95f);
    private static readonly Color Outline = new(0f, 0f, 0f, 0.6f);
    private static readonly Color Alert = new(1f, 0.32f, 0.25f, 1f);

    public DroneBody Drone { get; set; }
    public BirdBody Bird { get; set; }
    /// <summary>Warning shown blinking in the center (empty = none).</summary>
    public string Warning { get; set; } = "";

    private readonly Font _font = GD.Load<Font>("res://assets/fonts/ShareTechMono-Regular.ttf");

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        if (Bird != null)
        {
            DrawBird();
            return;
        }
        if (Drone == null)
            return;
        FlightController fc = Drone.FlightController;
        Battery battery = Drone.Battery;
        Vector2 size = GetRect().Size;
        float margin = Mathf.Round(size.Y * 0.05f);
        float line = Size * 1.2f;
        bool blink = Time.GetTicksMsec() / 450 % 2 == 0;

        string mode = fc.TurtleActive ? "TURTLE" : fc.Mode == FlightMode.Angle ? "ANGLE" : "ACRO";
        Text(new Vector2(margin, margin + Size), fc.AirmodeEnabled ? $"{mode} AIR" : mode, Size);
        Text(new Vector2(size.X - margin, margin + Size), $"{(int)Drone.FlightTime / 60:00}:{(int)Drone.FlightTime % 60:00}", Size, HorizontalAlignment.Right);

        float bottom = size.Y - margin;
        bool low = battery.CellVoltage < 3.5f && fc.Armed;
        Text(new Vector2(margin, bottom - line), $"{battery.Voltage:0.0}V", Size, HorizontalAlignment.Left, low && blink ? Alert : Ink);
        Text(new Vector2(margin, bottom), $"{battery.ConsumedMah:0} MAH", SmallSize);
        Text(new Vector2(size.X - margin, bottom), $"{Drone.LinearVelocity.Length() * 3.6f:0} KMH", Size, HorizontalAlignment.Right);

        Vector2 center = size * 0.5f + new Vector2(0f, size.Y * 0.2f);
        if (!fc.Armed && blink)
            Text(center, "DISARMED", Size, HorizontalAlignment.Center);
        if (Warning != "" && blink)
            Text(center + new Vector2(0f, line), Warning, SmallSize, HorizontalAlignment.Center, Alert);
    }

    /// <summary>Same look, bird telemetry: state, stamina, speed, height and the flock flying with you.</summary>
    private void DrawBird()
    {
        BirdBody bird = Bird;
        Vector2 size = GetRect().Size;
        float margin = Mathf.Round(size.Y * 0.05f);
        float line = Size * 1.2f;
        bool blink = Time.GetTicksMsec() / 450 % 2 == 0;

        string state = bird.State switch
        {
            BirdState.Perched => "PERCHED",
            BirdState.Stunned => "OUCH",
            _ when bird.Tucked => "DIVE BOMB",
            _ when bird.Stalled => "STALL",
            _ when bird.Fold > 0.5f => "STOOP",
            _ when bird.FlapEffort > 0.15f => "FLAPPING",
            _ => "GLIDING",
        };
        Text(new Vector2(margin, margin + Size), state, Size, HorizontalAlignment.Left, bird.Stalled && blink ? Alert : Ink);
        Text(new Vector2(size.X - margin, margin + Size), $"{(int)bird.FlightTime / 60:00}:{(int)bird.FlightTime % 60:00}", Size, HorizontalAlignment.Right);
        if (bird.Followers > 0)
            Text(new Vector2(size.X * 0.5f, margin + Size), $"FLOCK {bird.Followers}", Size, HorizontalAlignment.Center);

        float bottom = size.Y - margin;
        // Stamina bar.
        bool tired = bird.Stamina < 0.2f;
        var bar = new Rect2(margin, bottom - line - 14f, 180f, 10f);
        DrawRect(bar.Grow(2f), Outline);
        DrawRect(bar with { Size = bar.Size with { X = bar.Size.X * bird.Stamina } }, tired && blink ? Alert : Ink);
        Text(new Vector2(margin, bottom), tired ? "TIRED" : "STAMINA", SmallSize, HorizontalAlignment.Left, tired ? Alert : Ink);

        Text(new Vector2(size.X - margin, bottom - line), $"{bird.Height:0} M", SmallSize, HorizontalAlignment.Right);
        Text(new Vector2(size.X - margin, bottom), $"{bird.Airspeed * 3.6f:0} KMH", Size, HorizontalAlignment.Right);
        Text(new Vector2(size.X - margin, bottom - line * 2f), $"TOP {bird.TopSpeed * 3.6f:0}", SmallSize, HorizontalAlignment.Right);

        Vector2 center = size * 0.5f + new Vector2(0f, size.Y * 0.2f);
        if (bird.State == BirdState.Perched && blink)
            Text(center, bird.Tucked ? "ARM TO OPEN YOUR WINGS" : "THROTTLE UP TO TAKE OFF", SmallSize, HorizontalAlignment.Center);
        else if (bird.State == BirdState.Stunned)
            Text(center, "* SPLAT *", Size, HorizontalAlignment.Center, Alert);
    }

    private void Text(Vector2 baseline, string text, int fontSize, HorizontalAlignment align = HorizontalAlignment.Left, Color? color = null)
    {
        float width = _font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X;
        float x = align switch
        {
            HorizontalAlignment.Right => baseline.X - width,
            HorizontalAlignment.Center => baseline.X - width * 0.5f,
            _ => baseline.X,
        };
        var position = new Vector2(Mathf.Round(x), Mathf.Round(baseline.Y));
        DrawStringOutline(_font, position, text, HorizontalAlignment.Left, -1, fontSize, 4, Outline);
        DrawString(_font, position, text, HorizontalAlignment.Left, -1, fontSize, color ?? Ink);
    }
}
