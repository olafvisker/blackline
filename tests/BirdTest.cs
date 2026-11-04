using System.Threading.Tasks;
using Blackline.Creatures;
using Blackline.Flight;
using Godot;

namespace Blackline.Tests;

/// <summary>
/// Headless check of the bird flight model: take-off, glide, stoop, pull-out, turn, splat. Run with:
/// godot --headless res://tests/BirdTest.tscn
/// </summary>
public partial class BirdTest : Node3D
{
    private BirdBody _bird;

    public override async void _Ready()
    {
        var ground = new StaticBody3D();
        ground.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(2000f, 1f, 2000f) }, Position = Vector3.Down * 0.5f });
        ground.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(40f, 60f, 2f) }, Position = new Vector3(0f, 30f, -300f) });
        AddChild(ground);
        _bird = GD.Load<PackedScene>("res://scenes/birds/Hawk.tscn").Instantiate<BirdBody>();
        AddChild(_bird);
        await Seconds(0.2f);

        // Take-off at full flapping.
        _bird.Sticks = new Sticks { Throttle = 1f };
        await Seconds(3f);
        Report("takeoff 3s full flap");
        _bird.Sticks = new Sticks { Throttle = 1f };
        await Seconds(7f);
        Report("full flap 10s");

        // Glide.
        _bird.Launch(new Vector3(0f, 120f, 0f), new Vector3(0f, 0f, 12f));
        _bird.Sticks = new Sticks();
        await Seconds(4f);
        Vector3 start = _bird.GlobalPosition;
        await Seconds(6f);
        Vector3 d = _bird.GlobalPosition - start;
        GD.Print($"glide: ratio {new Vector2(d.X, d.Z).Length() / -d.Y:0.0}:1  sink {-d.Y / 6f:0.0} m/s");
        Report("glide");

        // Stoop then pull out.
        _bird.Launch(new Vector3(0f, 200f, 0f), new Vector3(0f, 0f, 12f));
        _bird.Sticks = new Sticks { Pitch = 1f };
        await Seconds(5f);
        Report("stoop 5s");
        float bottom = _bird.GlobalPosition.Y;
        _bird.Sticks = new Sticks { Pitch = -1f };
        float peak = 0f;
        for (int i = 0; i < 6 * 60; i++)
        {
            await Seconds(1f / 60f);
            peak = Mathf.Max(peak, _bird.GlobalPosition.Y);
            if (_bird.Velocity.Y > 3f)
                _bird.Sticks = new Sticks(); // pulled through: let it zoom
        }
        GD.Print($"pull-out: climbed {peak - bottom:0} m from the stoop");
        Report("after pull");

        // Bank and turn.
        _bird.Launch(new Vector3(0f, 120f, 0f), new Vector3(0f, 0f, 14f));
        _bird.Sticks = new Sticks { Roll = 0.8f, Throttle = 0.5f };
        float y0 = _bird.GlobalPosition.Y;
        float turned = 0f;
        Vector3 v = _bird.Velocity;
        for (int i = 0; i < 4 * 60; i++)
        {
            await Seconds(1f / 60f);
            Vector3 now = _bird.Velocity;
            turned += Mathf.RadToDeg(Mathf.Atan2(now.X, now.Z) - Mathf.Atan2(v.X, v.Z) is var a && a > Mathf.Pi ? a - Mathf.Tau : a < -Mathf.Pi ? a + Mathf.Tau : a);
            v = now;
        }
        GD.Print($"turn: {turned:0} deg in 4 s, height change {_bird.GlobalPosition.Y - y0:0.0} m");
        Report("turn");

        // Stall: hold full pull.
        _bird.Launch(new Vector3(0f, 120f, 0f), new Vector3(0f, 0f, 14f));
        _bird.Sticks = new Sticks { Pitch = -1f };
        await Seconds(4f);
        Report("full pull 4s");

        // Fly into the wall.
        _bird.Launch(new Vector3(0f, 20f, -250f), new Vector3(0f, 0f, -24f));
        _bird.Sticks = new Sticks { Pitch = 0.15f };
        await Seconds(3f);
        Report("wall");
        await Seconds(5f);
        Report("after wall");

        // Land.
        _bird.Launch(new Vector3(0f, 3f, 0f), new Vector3(0f, 0f, 9f));
        _bird.Sticks = new Sticks();
        await Seconds(8f);
        Report("landing");
        GetTree().Quit();
    }

    private void Report(string label) =>
        GD.Print($"{label,-22} state {_bird.State,-8} pos {_bird.GlobalPosition.Y,6:0.0} m z {_bird.GlobalPosition.Z,6:0}  speed {_bird.Airspeed * 3.6f,5:0} km/h  aoa {Mathf.RadToDeg(_bird.AngleOfAttack),5:0} deg  stamina {_bird.Stamina:0.00}  splats {_bird.Splats}");

    private async Task Seconds(float seconds)
    {
        int ticks = Mathf.Max(1, Mathf.RoundToInt(seconds * Engine.PhysicsTicksPerSecond));
        for (int i = 0; i < ticks; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }
}
