using System;
using System.Threading.Tasks;
using Blackline.Drone;
using Blackline.Flight;
using Godot;

namespace Blackline.Tests;

/// <summary>
/// Headless flight-model check. Flies scripted manoeuvres and prints key numbers
/// to compare against real quads. Run with:
/// godot --headless --fixed-fps 60 res://tests/FlightTest.tscn [-- --drone=res://scenes/drones/X.tscn]
/// </summary>
public partial class FlightTest : Node3D
{
    [Export] public PackedScene DroneScene { get; set; }

    private DroneBody _drone;
    private float _hoverThrottle;

    public override async void _Ready()
    {
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--drone="))
                DroneScene = GD.Load<PackedScene>(arg["--drone=".Length..]);
        }

        AddGround();
        _drone = DroneScene.Instantiate<DroneBody>();
        AddChild(_drone);
        GD.Print($"DRONE  {_drone.Config.DisplayName}  {_drone.Config.Mass * 1000f:0}g");
        // Listener for the motor sound when recording with --write-movie.
        _drone.AddChild(new Camera3D { Position = new Vector3(0f, 0.3f, 1.2f), Current = true });
        await Tick(1);

        await Hover();
        await RollStep();
        await YawStep();
        await PunchOut();
        await TopSpeed();
        await ThrottleChop();
        await ChopWobble();
        await DisarmDrop();
        await FreeFall(disarm: false);
        await FreeFall(disarm: true);
        await Coast();
        await Landing(airmode: true);
        await Landing(airmode: false);
        foreach (float stick in new[] { 0.5f, 0.7f, 0.9f })
            await Turtle(stick);
        GetTree().Quit();
    }

    private async Task Hover()
    {
        Launch(FlightMode.Angle);
        float integral = 0.3f;
        for (int i = 0; i < 480 * 6; i++)
        {
            float climb = _drone.LinearVelocity.Y;
            float altitudeError = 50f - _drone.GlobalPosition.Y;
            integral += (altitudeError * 0.02f - climb * 0.05f) / 480f * 5f;
            _drone.Sticks = new Sticks { Throttle = Mathf.Clamp(integral - climb * 0.05f, 0f, 1f) };
            await Tick(1);
        }

        _hoverThrottle = _drone.Sticks.Throttle;
        Battery b = _drone.Battery;
        GD.Print($"HOVER  throttle {_hoverThrottle:P0}  rpm {_drone.Motors[0].Rpm:0}  {b.Current:0.0}A  {b.Voltage:0.00}V  alt {_drone.GlobalPosition.Y:0.0}m");
    }

    private async Task RollStep()
    {
        Launch(FlightMode.Acro);
        await Hold(new Sticks { Throttle = _hoverThrottle }, 0.3f);

        float target = _drone.Rates.RollRate(1f);
        float peak = 0f, riseTime = -1f;
        for (int i = 0; i < 480 / 2; i++)
        {
            _drone.Sticks = new Sticks { Throttle = _hoverThrottle, Roll = 1f };
            await Tick(1);
            float rate = RollRate();
            peak = Mathf.Max(peak, rate);
            if (riseTime < 0f && rate > target * 0.9f)
                riseTime = i / 480f;
        }

        float stopPeak = 0f;
        for (int i = 0; i < 480 / 2; i++)
        {
            _drone.Sticks = new Sticks { Throttle = _hoverThrottle };
            await Tick(1);
            if (i > 480 / 10)
                stopPeak = Mathf.Max(stopPeak, Mathf.Abs(RollRate()));
        }

        GD.Print($"ROLL   target {Mathf.RadToDeg(target):0}deg/s  90% in {riseTime * 1000:0}ms  overshoot {(peak / target - 1f) * 100f:0}%  residual after stop {Mathf.RadToDeg(stopPeak):0}deg/s");
    }

    private async Task YawStep()
    {
        Launch(FlightMode.Acro);
        await Hold(new Sticks { Throttle = _hoverThrottle }, 0.3f);
        float target = _drone.Rates.YawRate(1f);
        float riseTime = -1f, peak = 0f;
        for (int i = 0; i < 480; i++)
        {
            _drone.Sticks = new Sticks { Throttle = _hoverThrottle, Yaw = 1f };
            await Tick(1);
            float rate = -(_drone.GlobalBasis.Inverse() * _drone.AngularVelocity).Y;
            peak = Mathf.Max(peak, rate);
            if (riseTime < 0f && rate > target * 0.9f)
                riseTime = i / 480f;
        }
        GD.Print($"YAW    target {Mathf.RadToDeg(target):0}deg/s  90% in {riseTime * 1000:0}ms  overshoot {(peak / target - 1f) * 100f:0}%");
    }

    private async Task PunchOut()
    {
        Launch(FlightMode.Angle);
        await Hold(new Sticks { Throttle = _hoverThrottle }, 0.5f);

        float maxAccel = 0f, minVoltage = 100f, maxCurrent = 0f;
        float lastVy = _drone.LinearVelocity.Y;
        for (int i = 0; i < 480 * 3; i++)
        {
            _drone.Sticks = new Sticks { Throttle = 1f };
            await Tick(1);
            float vy = _drone.LinearVelocity.Y;
            maxAccel = Mathf.Max(maxAccel, (vy - lastVy) * 480f);
            lastVy = vy;
            minVoltage = Mathf.Min(minVoltage, _drone.Battery.Voltage);
            maxCurrent = Mathf.Max(maxCurrent, _drone.Battery.Current);
        }
        GD.Print($"PUNCH  peak accel {maxAccel / 9.81f + 1f:0.0}g (TWR)  climb after 3s {_drone.LinearVelocity.Y:0.0}m/s  peak {maxCurrent:0}A  sag to {minVoltage:0.0}V");
    }

    private async Task TopSpeed()
    {
        Launch(FlightMode.Acro);
        _drone.GlobalPosition = new Vector3(0f, 500f, 0f);
        await Hold(new Sticks { Throttle = _hoverThrottle }, 0.3f);

        // Simple autopilot: hold altitude by pitching, full throttle.
        float speed = 0f;
        for (int i = 0; i < 480 * 10; i++)
        {
            Vector3 forward = -_drone.GlobalBasis.Z;
            float pitchAngle = Mathf.Asin(Mathf.Clamp(-forward.Y, -1f, 1f)); // nose down positive
            float desired = Mathf.Clamp(Mathf.DegToRad(75f) + _drone.LinearVelocity.Y * 0.08f, 0f, 1.45f);
            float pitchStick = Mathf.Clamp((desired - pitchAngle) * 3f, -1f, 1f);
            _drone.Sticks = new Sticks { Throttle = 1f, Pitch = pitchStick };
            await Tick(1);
            speed = new Vector2(_drone.LinearVelocity.X, _drone.LinearVelocity.Z).Length();
        }
        Vector3 f = -_drone.GlobalBasis.Z;
        GD.Print($"SPEED  level top speed {speed * 3.6f:0}km/h  pitch {Mathf.RadToDeg(Mathf.Asin(-f.Y)):0}deg  vy {_drone.LinearVelocity.Y:0.0}m/s  {_drone.Battery.Voltage:0.0}V");
    }

    /// <summary>Long fall from hover: how fast speed builds and where it levels off (terminal velocity).</summary>
    private async Task FreeFall(bool disarm)
    {
        Launch(FlightMode.Acro);
        _drone.GlobalPosition = new Vector3(0f, 400f, 0f);
        await Hold(new Sticks { Throttle = 0.35f }, 0.1f);
        await Hold(new Sticks { Throttle = _hoverThrottle }, 0.5f);
        if (disarm)
            _drone.FlightController.Disarm();
        string r = disarm ? "FALL   disarmed:      " : "FALL   zero throttle: ";
        float t = 0f;
        foreach (float time in new[] { 0.5f, 1f, 2f, 3f, 4f, 6f, 8f })
        {
            await Hold(new Sticks(), time - t);
            t = time;
            r += $"  {time}s {-_drone.LinearVelocity.Y:0.0}";
        }
        r += " m/s";
        GD.Print(r);
    }

    private async Task ThrottleChop()
    {
        Launch(FlightMode.Angle);
        await Hold(new Sticks { Throttle = _hoverThrottle }, 0.5f);
        await Hold(new Sticks { Throttle = 0f }, 1f);
        GD.Print($"CHOP   1s at zero throttle: falling {-_drone.LinearVelocity.Y:0.0}m/s (vacuum 9.8)");
    }

    /// <summary>Disarming mid-air: every drop should tumble a little differently, not fall perfectly straight.</summary>
    private async Task DisarmDrop()
    {
        string result = "DROP   disarm in hover, tilt / spin after 1.5s:";
        for (int trial = 0; trial < 5; trial++)
        {
            Launch(FlightMode.Angle);
            await Hold(new Sticks { Throttle = _hoverThrottle }, 0.5f);
            _drone.FlightController.Disarm();
            await Hold(new Sticks(), 1.5f);
            float tilt = Mathf.RadToDeg(_drone.GlobalBasis.Y.AngleTo(Vector3.Up));
            result += $"  {tilt:0}deg/{Mathf.RadToDeg(_drone.AngularVelocity.Length()):0}";
        }
        GD.Print(result);
    }

    private async Task Coast()
    {
        Launch(FlightMode.Angle);
        await Hold(new Sticks { Throttle = _hoverThrottle }, 0.3f);
        _drone.LinearVelocity = new Vector3(0f, 0f, -20f);

        string result = "COAST  level at hover throttle from 20m/s:";
        for (int second = 1; second <= 3; second++)
        {
            await Hold(new Sticks { Throttle = _hoverThrottle }, 1f);
            result += $"  {second}s {-_drone.LinearVelocity.Z:0.0}m/s";
        }
        GD.Print(result);
    }

    /// <summary>Drops onto the ground slightly tilted with the thumbs resting on the sticks, without disarming.</summary>
    private async Task Landing(bool airmode)
    {
        Launch(FlightMode.Acro);
        _drone.FlightController.AirmodeEnabled = airmode;
        _drone.GlobalTransform = new Transform3D(new Basis(Vector3.Forward, Mathf.DegToRad(8f)), new Vector3(0f, 0.6f, 0f));
        await Hold(new Sticks { Throttle = 0.3f }, 0.05f); // airmode engages after a throttle-up

        float maxHeightAfterTouchdown = 0f, maxTilt = 0f;
        bool touched = false;
        var resting = new Sticks { Throttle = 0f, Roll = 0.03f, Pitch = -0.02f };
        for (int i = 0; i < 480 * 4; i++)
        {
            _drone.Sticks = resting;
            await Tick(1);
            float height = _drone.GlobalPosition.Y;
            touched |= height < 0.04f;
            if (touched)
                maxHeightAfterTouchdown = Mathf.Max(maxHeightAfterTouchdown, height);
            maxTilt = Mathf.Max(maxTilt, Mathf.RadToDeg(_drone.GlobalBasis.Y.AngleTo(Vector3.Up)));
        }

        _drone.FlightController.AirmodeEnabled = true;
        GD.Print($"LAND   airmode {(airmode ? "ON " : "OFF")}: bounced to {maxHeightAfterTouchdown * 100f:0}cm, max tilt {maxTilt:0}deg, motors {_drone.Motors[0].NormalizedSpeed * 100f:0}%");
    }

    /// <summary>Upside down on the ground: turtle mode roll stick should flip it back over.</summary>
    private async Task Turtle(float stick)
    {
        _drone.ResetToSpawn();
        _drone.GlobalTransform = new Transform3D(new Basis(Vector3.Forward, Mathf.Pi), new Vector3(0f, 0.05f, 0f));
        await Hold(new Sticks(), 0.5f);

        _drone.FlightController.TurtleRequested = true;
        _drone.FlightController.TryArm(new Sticks(), _drone.GlobalBasis);
        float seconds = 0f, maxHeight = 0f;
        // Like a pilot: hold the stick until the quad passes vertical, then let gravity finish the flip.
        while (seconds < 3f && _drone.GlobalBasis.Y.AngleTo(Vector3.Up) > Mathf.DegToRad(90f))
        {
            await Hold(new Sticks { Roll = stick }, 0.05f);
            seconds += 0.05f;
            maxHeight = Mathf.Max(maxHeight, _drone.GlobalPosition.Y);
        }
        _drone.FlightController.Disarm();
        _drone.FlightController.TurtleRequested = false;
        await Hold(new Sticks(), 1f);

        float tilt = Mathf.RadToDeg(_drone.GlobalBasis.Y.AngleTo(Vector3.Up));
        GD.Print($"TURTLE stick {stick:0.0}: {(tilt < 30f ? $"flipped upright, stick held {seconds:0.00}s" : $"not upright: {tilt:0}deg")}  (max height {maxHeight * 100f:0}cm)");
    }

    /// <summary>Punch out, chop to zero throttle, then a small roll input: how much does the frame shake?</summary>
    private async Task ChopWobble()
    {
        Launch(FlightMode.Acro);
        _drone.FlightController.AirmodeEnabled = true;
        await Hold(new Sticks { Throttle = _hoverThrottle }, 0.5f);
        await Hold(new Sticks { Throttle = 1f }, 1f);
        await Hold(new Sticks(), 0.6f);
        float sumOff = 0f, sumErr = 0f, wash = 0f;
        int n = 0;
        for (int i = 0; i < 480 * 2; i++)
        {
            _drone.Sticks = new Sticks { Roll = 0.08f };
            await Tick(1);
            Vector3 w = _drone.GlobalBasis.Inverse() * _drone.AngularVelocity;
            Vector3 sp = _drone.FlightController.Setpoint;
            sumOff += w.X * w.X + w.Y * w.Y;
            sumErr += Mathf.Pow(-w.Z - sp.X, 2f);
            wash += _drone.PropWash;
            n++;
            if (OS.HasEnvironment("WOBBLE_TRACE") && i % 8 == 0 && i < 480) GD.Print($"T {i/480f:0.000} roll {Mathf.RadToDeg(-w.Z):0} sp {Mathf.RadToDeg(sp.X):0} pitch {Mathf.RadToDeg(-w.X):0} m {_drone.Motors[0].NormalizedSpeed:0.00} {_drone.Motors[1].NormalizedSpeed:0.00} {_drone.Motors[2].NormalizedSpeed:0.00} {_drone.Motors[3].NormalizedSpeed:0.00} out {_drone.Motors[0].Output:0.00} {_drone.Motors[1].Output:0.00}");
        }
        GD.Print($"WOBBLE zero-throttle nudge: off-axis {Mathf.RadToDeg(Mathf.Sqrt(sumOff / n)):0.0}deg/s rms  roll error {Mathf.RadToDeg(Mathf.Sqrt(sumErr / n)):0.0}deg/s rms  wash {wash / n:0.00}  vy {_drone.LinearVelocity.Y:0.0}m/s");
    }

    private void AddGround()
    {
        var ground = new StaticBody3D();
        ground.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(200f, 1f, 200f) }, Position = Vector3.Down * 0.5f });
        AddChild(ground);
    }

    private void Launch(FlightMode mode)
    {
        _drone.ResetToSpawn();
        _drone.GlobalPosition = new Vector3(0f, 50f, 0f);
        _drone.Sticks = new Sticks();
        _drone.FlightController.Mode = mode;
        if (!_drone.FlightController.TryArm(_drone.Sticks, _drone.GlobalBasis))
            throw new InvalidOperationException("Arming failed: " + _drone.FlightController.ArmBlockReason);
    }

    private float RollRate() => -(_drone.GlobalBasis.Inverse() * _drone.AngularVelocity).Z;

    private async Task Hold(Sticks sticks, float seconds)
    {
        for (int i = 0; i < (int)(seconds * 480); i++)
        {
            _drone.Sticks = sticks;
            await Tick(1);
        }
    }

    private async Task Tick(int count)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }
}
