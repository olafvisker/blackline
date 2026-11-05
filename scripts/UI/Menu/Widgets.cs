using System;
using Blackline.Controls;
using Blackline.Flight;
using Godot;

namespace Blackline.UI.Menu;

/// <summary>Label on the left, control on the right; <see cref="Refresh"/> re-reads the bound value.</summary>
public abstract partial class SettingRow : HBoxContainer
{
    protected SettingRow(string label, string tip)
    {
        CustomMinimumSize = new Vector2(0, 42);
        AddThemeConstantOverride("separation", 18);
        AddChild(new Label
        {
            Text = label,
            CustomMinimumSize = new Vector2(230, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TooltipText = tip,
            MouseFilter = MouseFilterEnum.Pass,
        });
    }

    public abstract void Refresh();
}

/// <summary>Slider plus a typeable number box. Values are in display units; the lambdas convert.</summary>
public partial class NumberRow : SettingRow
{
    private readonly HSlider _slider;
    private readonly SpinBox _box;
    private readonly Func<float> _get;
    private readonly Action<float> _set;
    private readonly Action _changed;
    private bool _busy;

    public NumberRow(string label, float min, float max, float step, Func<float> get, Action<float> set, Action changed,
        string suffix = "", string tip = "") : base(label, tip)
    {
        _get = get;
        _set = set;
        _changed = changed;

        _slider = new HSlider
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            CustomMinimumSize = new Vector2(160, 26),
            TooltipText = tip,
        };
        _box = new SpinBox
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            Suffix = suffix,
            AllowGreater = true,
            AllowLesser = true,
            CustomMinimumSize = new Vector2(104, 0),
        };
        _box.FocusMode = FocusModeEnum.None; // pads and keys navigate sliders only, the box is for mouse typing
        _box.GetLineEdit().FocusMode = FocusModeEnum.Click;

        AddChild(_slider);
        AddChild(_box);
        Refresh();
        _slider.ValueChanged += value => Apply((float)value);
        _box.ValueChanged += value => Apply((float)value);
    }

    public override void Refresh()
    {
        _busy = true;
        float value = _get();
        _slider.Value = value;
        _box.Value = value;
        _busy = false;
    }

    private void Apply(float value)
    {
        if (_busy)
            return;

        _busy = true;
        _slider.Value = value;
        _box.Value = value;
        _busy = false;
        _set(value);
        _changed?.Invoke();
    }
}

public partial class ToggleRow : SettingRow
{
    private readonly CheckButton _button;
    private readonly Func<bool> _get;
    private bool _busy;

    public ToggleRow(string label, Func<bool> get, Action<bool> set, Action changed, string tip = "") : base(label, tip)
    {
        _get = get;
        _button = new CheckButton { TooltipText = tip };
        AddChild(_button);
        Refresh();
        _button.Toggled += on =>
        {
            if (_busy)
                return;
            set(on);
            changed?.Invoke();
        };
    }

    public override void Refresh()
    {
        _busy = true;
        _button.ButtonPressed = _get();
        _busy = false;
    }
}

public partial class ChoiceRow : SettingRow
{
    private readonly OptionButton _option;
    private readonly Func<int> _get;
    private bool _busy;

    public ChoiceRow(string label, string[] choices, Func<int> get, Action<int> set, Action changed, string tip = "") : base(label, tip)
    {
        _get = get;
        _option = new OptionButton { CustomMinimumSize = new Vector2(260, 0), TooltipText = tip };
        foreach (string choice in choices)
            _option.AddItem(choice);
        AddChild(_option);
        Refresh();
        _option.ItemSelected += index =>
        {
            if (_busy)
                return;
            set((int)index);
            changed?.Invoke();
        };
    }

    public override void Refresh()
    {
        _busy = true;
        _option.Selected = _get();
        _busy = false;
    }
}

/// <summary>Stick position (0..1) against rotation rate (deg/s) for all three axes, with a live marker for the real sticks.</summary>
public partial class RateCurveGraph : Control
{
    private static readonly Color RollColor = UiTheme.Accent;
    private static readonly Color PitchColor = new(0.35f, 0.75f, 1f);
    private static readonly Color YawColor = new(0.5f, 0.9f, 0.5f);

    public RateProfile Rates { get; set; }
    public PilotInput Pilot { get; set; }

    public RateCurveGraph() => CustomMinimumSize = new Vector2(0, 300);

    public override void _Process(double delta)
    {
        if (IsVisibleInTree())
            QueueRedraw();
    }

    public override void _Draw()
    {
        if (Rates == null)
            return;

        Font font = GetThemeDefaultFont();
        var plot = new Rect2(64, 14, Size.X - 64 - 16, Size.Y - 14 - 34);
        DrawRect(plot, UiTheme.Panel);

        float top = Mathf.Max(Mathf.Max(Rates.RollMax, Rates.PitchMax), Mathf.Max(Rates.YawMax, 100f));
        float gridStep = top > 900f ? 200f : 100f;
        float yMax = Mathf.Ceil(top / gridStep) * gridStep;

        for (float rate = 0f; rate <= yMax + 0.1f; rate += gridStep)
        {
            float y = plot.End.Y - rate / yMax * plot.Size.Y;
            DrawLine(new Vector2(plot.Position.X, y), new Vector2(plot.End.X, y), UiTheme.Raised, 1f);
            DrawString(font, new Vector2(4, y + 5), $"{rate:0}°/s", HorizontalAlignment.Left, 56, 14, UiTheme.Dim);
        }
        for (int i = 0; i <= 4; i++)
        {
            float x = plot.Position.X + plot.Size.X * i / 4f;
            DrawLine(new Vector2(x, plot.Position.Y), new Vector2(x, plot.End.Y), UiTheme.Raised, 1f);
            DrawString(font, new Vector2(x - 20, plot.End.Y + 22), $"{i * 25}%", HorizontalAlignment.Center, 40, 14, UiTheme.Dim);
        }

        Sticks sticks = Pilot?.Sticks ?? default;
        DrawCurve(plot, yMax, Rates.PitchRate, PitchColor, sticks.Pitch);
        DrawCurve(plot, yMax, Rates.YawRate, YawColor, sticks.Yaw);
        DrawCurve(plot, yMax, Rates.RollRate, RollColor, sticks.Roll);

        float legendX = plot.Position.X + 14;
        DrawLegend(font, ref legendX, plot.Position.Y + 20, "ROLL", Rates.RollMax, RollColor);
        DrawLegend(font, ref legendX, plot.Position.Y + 20, "PITCH", Rates.PitchMax, PitchColor);
        DrawLegend(font, ref legendX, plot.Position.Y + 20, "YAW", Rates.YawMax, YawColor);
    }

    private void DrawCurve(Rect2 plot, float yMax, Func<float, float> rate, Color color, float liveStick)
    {
        const int Steps = 64;
        var points = new Vector2[Steps + 1];
        for (int i = 0; i <= Steps; i++)
        {
            float stick = i / (float)Steps;
            points[i] = Point(plot, yMax, stick, Mathf.RadToDeg(rate(stick)));
        }
        DrawPolyline(points, color, 3f, true);

        float live = Mathf.Abs(liveStick);
        if (live > 0.01f)
            DrawCircle(Point(plot, yMax, live, Mathf.RadToDeg(rate(live))), 6f, color);
    }

    private void DrawLegend(Font font, ref float x, float y, string name, float max, Color color)
    {
        DrawRect(new Rect2(x, y - 10, 14, 4), color);
        string text = $"{name} {max:0}°/s";
        DrawString(font, new Vector2(x + 20, y - 4), text, HorizontalAlignment.Left, -1, 15, UiTheme.Text);
        x += 20 + font.GetStringSize(text, HorizontalAlignment.Left, -1, 15).X + 26;
    }

    private static Vector2 Point(Rect2 plot, float yMax, float stick, float degreesPerSecond) =>
        new(plot.Position.X + stick * plot.Size.X, plot.End.Y - Mathf.Min(degreesPerSecond, yMax) / yMax * plot.Size.Y);
}

/// <summary>Live view of both gimbals (mode 2) and the switches, so a radio can be checked without flying.</summary>
public partial class StickMonitor : Control
{
    public PilotInput Pilot { get; set; }

    public StickMonitor() => CustomMinimumSize = new Vector2(0, 210);

    public override void _Process(double delta)
    {
        if (IsVisibleInTree())
            QueueRedraw();
    }

    public override void _Draw()
    {
        if (Pilot == null)
            return;

        Sticks s = Pilot.Sticks;
        float side = Mathf.Min(Size.Y - 30, 180f);
        DrawGimbal(new Vector2(0, 0), side, s.Yaw, s.Throttle * 2f - 1f, "YAW / THROTTLE");
        DrawGimbal(new Vector2(side + 40, 0), side, s.Roll, s.Pitch, "ROLL / PITCH");

        Font font = GetThemeDefaultFont();
        float x = side * 2 + 100;
        DrawSwitch(font, new Vector2(x, 34), "ARM", Pilot.ArmSwitch);
        DrawSwitch(font, new Vector2(x, 74), "ANGLE MODE", Pilot.AngleSwitch);
        DrawSwitch(font, new Vector2(x, 114), "TURTLE", Pilot.TurtleSwitch);
        DrawSwitch(font, new Vector2(x, 154), "AIRMODE", Pilot.AirmodeSwitch);
    }

    private void DrawGimbal(Vector2 origin, float side, float x, float y, string label)
    {
        var box = new Rect2(origin, new Vector2(side, side));
        DrawRect(box, UiTheme.Panel);
        DrawRect(box, UiTheme.Raised, false, 2f);
        DrawLine(box.GetCenter() - new Vector2(side / 2f, 0), box.GetCenter() + new Vector2(side / 2f, 0), UiTheme.Raised, 1f);
        DrawLine(box.GetCenter() - new Vector2(0, side / 2f), box.GetCenter() + new Vector2(0, side / 2f), UiTheme.Raised, 1f);

        Vector2 dot = box.GetCenter() + new Vector2(Mathf.Clamp(x, -1f, 1f), -Mathf.Clamp(y, -1f, 1f)) * (side / 2f - 8f);
        DrawCircle(dot, 8f, UiTheme.Accent);
        DrawString(GetThemeDefaultFont(), origin + new Vector2(0, side + 22), label, HorizontalAlignment.Left, side, 14, UiTheme.Dim);
    }

    private void DrawSwitch(Font font, Vector2 position, string name, bool? state)
    {
        Color color = state switch { true => UiTheme.Accent, false => UiTheme.Dim, null => UiTheme.Raised };
        DrawCircle(position + new Vector2(8, -6), 8f, color);
        string text = state switch { true => "ON", false => "off", null => "not assigned" };
        DrawString(font, position + new Vector2(26, 0), $"{name}  {text}", HorizontalAlignment.Left, -1, 17, state == null ? UiTheme.Dim : UiTheme.Text);
    }
}
