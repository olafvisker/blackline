using System;
using System.Threading;
using Blackline.Audio;
using Godot;

namespace Blackline.Drone;

/// <summary>
/// Procedural motor sound, driven by each motor's simulated RPM:
/// - blade-pass buzz (rpm/60 * blades) with harmonics: the main "tone" of a quad,
/// - electrical whine (rpm/60 * pole pairs): the high-pitched motor scream,
/// - shaft-rate rumble from slight prop imbalance,
/// - air rush noise band-passed around the blade frequency, louder in prop wash,
/// - load: a motor that is spinning up draws a current spike and the props bite harder, so it gets
///   louder and brighter for a moment (the "brap" of a flip), and while the quad rotates the blades
///   cut through crossflow and their own wash, which adds rasp and air noise.
/// - rasp: real blades never shed the same vortex twice, so every blade pass is a little louder or softer
///   than the last (rough amplitude jitter) and each pass sheds a short burst of turbulence.
/// Four motors at slightly different RPM beat against each other like a real quad.
/// The audio is generated on its own thread so a slow frame can never starve the buffer and cut the sound.
/// </summary>
[GlobalClass]
public partial class MotorAudio : AudioStreamPlayer3D
{
    private const int SampleRate = 44100;
    private const int BuzzHarmonics = 16;
    // Harmonics fade out between these frequencies: keeps the full-throttle
    // sound as before and avoids aliasing, while low RPM gets the upper harmonics that make it audible.
    private const float HarmonicFadeStartHz = 7000f;
    private const float HarmonicFadeEndHz = 10000f;
    // Small props hardly radiate their lowest tones: everything below this is rolled off (first order),
    // so idle is a buzz instead of a deep drone. Full-throttle tones (1.7 kHz and up) are unaffected.
    private const float RadiationCutoffHz = 350f;
    private const float BufferSeconds = 0.12f;
    private const int TargetBufferedFrames = (int)(0.05f * SampleRate);
    private const int PollMilliseconds = 4;
    // The sound follows the motor RPM through this low-pass: the raw RPM jitters at the physics rate
    // (gyro noise through the PID), which would be heard as vibrato.
    private const float SpeedSmoothingSeconds = 0.015f;
    private const float SpeedSmoothing = 1f / (SpeedSmoothingSeconds * SampleRate);
    // Volume = IdleGain + speed^GainExponent: a spinning motor has a clear floor, yet every bit of
    // throttle is still heard on top of it (a flat floor hid all changes below ~25%). The floor puts
    // idle (~5.5% motor speed, zero throttle in airmode) at the loudness that ~17% speed (about 12%
    // throttle) had without it: idle props in the air are plainly audible on a real quad.
    private const float IdleGain = 0.042f;
    private const float GainExponent = 1.7f;

    [Export] public DroneBody Drone { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float Loudness { get; set; } = 0.35f;
    /// <summary>Magnet pole pairs of the motor (12N14P = 7).</summary>
    [Export] public int PolePairs { get; set; } = 7;
    [Export(PropertyHint.Range, "0,1,0.01")] public float WhineLevel { get; set; } = 0.08f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float AirLevel { get; set; } = 0.35f;
    /// <summary>Shaft-rate rumble from prop imbalance; big props have more.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float RumbleLevel { get; set; } = 0.12f;
    /// <summary>How fast the buzz harmonics fade: lower = brighter, thinner sound (small props).</summary>
    [Export(PropertyHint.Range, "0.3,2,0.05")] public float HarmonicRolloff { get; set; } = 1.2f;
    /// <summary>How much spin-up load (current spikes) boosts loudness and brightness.</summary>
    [Export(PropertyHint.Range, "0,3,0.05")] public float LoadLevel { get; set; } = 1.2f;
    /// <summary>How much body rotation (rolls, flips, yaw spins) adds rasp and air noise.</summary>
    [Export(PropertyHint.Range, "0,3,0.05")] public float RotationLevel { get; set; } = 1f;
    /// <summary>Blade-to-blade roughness: amplitude jitter plus turbulence bursts on every blade pass.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float RaspLevel { get; set; } = 0.12f;

    // Bandwidth of the amplitude jitter (Hz): wide enough to sound rough, not wobbly.
    private const float RoughnessHz = 700f;
    private static readonly float RoughnessSmoothing = 1f - Mathf.Exp(-Mathf.Tau * RoughnessHz / SampleRate);
    // One-pole low-passed uniform noise has this standard deviation; used to normalise the jitter.
    private static readonly float RoughnessStd = Mathf.Sqrt(RoughnessSmoothing / (2f - RoughnessSmoothing) / 3f);

    // Body rotation rate (rad/s) at which the rotation effect is at full strength (~860 deg/s).
    private const float FullRotationRate = 15f;
    private const float LoadSmoothing = 1f / (0.03f * SampleRate);

    private AudioStreamGeneratorPlayback _playback;
    private Thread _thread;
    private volatile bool _running;
    private readonly Random _random = new();

    private double[] _bladePhase;
    private double[] _whinePhase;
    private float[] _speed;
    // State-variable band-pass filter for the air noise, and a final tone-softening low-pass.
    private float _bandLow, _bandPass;
    private float _outputLowPass;
    private float[] _load;
    private float[] _harmonicWeights = new float[BuzzHarmonics];
    // No two real motors are matched: each sounds slightly detuned and its RPM wanders a little, so the
    // four beat against each other instead of merging into one static tone (most audible at idle).
    private static readonly float[] Detune = { -0.012f, 0.004f, -0.003f, 0.010f };
    private const float WanderDepth = 0.008f;
    private const float WanderSeconds = 0.35f;
    private const float WanderSmoothing = 1f / (WanderSeconds * SampleRate);
    private float[] _wander;
    private float[] _roughness;
    private float[] _wanderTarget;
    private float _rotation;
    // Written on the main thread (engine API), read by the audio thread.
    private volatile float _rotationTarget;

    public override void _Ready()
    {
        Drone ??= GetParent<DroneBody>();
        AudioBuses.Ensure();
        Bus = AudioBuses.World;
        AddToGroup(Acoustics.SourceGroup);
        Stream = new AudioStreamGenerator { MixRate = SampleRate, BufferLength = BufferSeconds };
        UnitSize = 8f;
        // No Doppler: the listener usually rides on the drone, and velocity jitter would warble the pitch.
        DopplerTracking = DopplerTrackingEnum.Disabled;
        Play();
        _playback = (AudioStreamGeneratorPlayback)GetStreamPlayback();

        _running = true;
        _thread = new Thread(Run) { IsBackground = true, Name = "MotorAudio" };
        _thread.Start();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Drone != null)
            _rotationTarget = Mathf.Min(Drone.AngularVelocity.Length() / FullRotationRate, 1f);
    }

    public override void _ExitTree()
    {
        _running = false;
        _thread?.Join();
        _thread = null;
    }

    private void Run()
    {
        int capacity = (int)(BufferSeconds * SampleRate);
        while (_running)
        {
            Thread.Sleep(PollMilliseconds);

            Motor[] motors = Drone?.Motors;
            if (motors == null)
                continue; // children are ready before the drone has created its motors

            int free = _playback.GetFramesAvailable();
            int frames = Math.Clamp(TargetBufferedFrames - (capacity - free), 0, free);
            if (frames > 0)
                Generate(motors, frames);
        }
    }

    private void Generate(Motor[] motors, int frames)
    {
        if (_bladePhase == null)
        {
            _bladePhase = new double[motors.Length];
            _whinePhase = new double[motors.Length];
            _speed = new float[motors.Length];
            _load = new float[motors.Length];
            _wander = new float[motors.Length];
            _wanderTarget = new float[motors.Length];
            _roughness = new float[motors.Length];
        }
        // Pick a new wander target now and then (on average every WanderSeconds).
        for (int m = 0; m < motors.Length; m++)
            if (_random.NextDouble() < (double)frames / (WanderSeconds * SampleRate))
                _wanderTarget[m] = (float)(_random.NextDouble() * 2.0 - 1.0) * WanderDepth;
        // Spin-up rate as a fraction of the fastest possible (full step through the motor lag).
        float maxRate = Drone.Config.MaxOmega / Drone.Config.SpinUpTime;
        var targetLoad = new float[motors.Length];
        for (int m = 0; m < motors.Length; m++)
            targetLoad[m] = Mathf.Clamp(motors[m].OmegaRate / maxRate * 4f, 0f, 1f);
        float rotationTarget = _rotationTarget;

        var targetSpeed = new float[motors.Length];
        float averageSpeed = 0f;
        for (int m = 0; m < motors.Length; m++)
        {
            targetSpeed[m] = motors[m].NormalizedSpeed;
            averageSpeed += targetSpeed[m] / motors.Length;
        }

        float maxRps = Drone.Config.MaxRpm / 60f;
        int blades = Drone.Config.PropBlades;

        for (int f = 0; f < frames; f++)
        {
            float sample = 0f;
            _rotation += (rotationTarget - _rotation) * LoadSmoothing;
            float rotation = _rotation * RotationLevel;

            for (int m = 0; m < motors.Length; m++)
            {
                _speed[m] += (targetSpeed[m] - _speed[m]) * SpeedSmoothing;
                _load[m] += (targetLoad[m] - _load[m]) * LoadSmoothing;
                float speed = _speed[m];
                float load = _load[m] * LoadLevel;
                if (speed < 0.005f)
                    continue;

                _wander[m] += (_wanderTarget[m] - _wander[m]) * WanderSmoothing;
                double rps = speed * maxRps * (1f + Detune[m % Detune.Length] + _wander[m]);
                _bladePhase[m] = (_bladePhase[m] + rps * blades / SampleRate) % blades;
                _whinePhase[m] = (_whinePhase[m] + rps * PolePairs / SampleRate) % 1.0;

                float bladeAngle = (float)_bladePhase[m] * Mathf.Tau; // goes through `blades` cycles per turn
                float shaftAngle = bladeAngle / blades;
                float bladeHz = (float)rps * blades;

                // Saw-like buzz. Load and rotation make it brighter (stronger upper harmonics = harsher,
                // raspier). Low RPM fades its harmonics fast: idle is a smooth whirr, not a grinding buzz.
                float rolloff = Mathf.Max(0.35f, HarmonicRolloff + 0.4f - 0.9f * speed - 0.35f * load - 0.3f * rotation);
                for (int k = 1; k <= BuzzHarmonics; k++)
                    _harmonicWeights[k - 1] = Radiation(bladeHz * k) * HarmonicFade(bladeHz * k) / Mathf.Pow(k, rolloff);
                // sin(k x) by the Chebyshev recurrence: one Sin/Cos per sample instead of one per harmonic.
                float sin1 = Mathf.Sin(bladeAngle), twoCos = 2f * Mathf.Cos(bladeAngle);
                float sinPrev = 0f, sinK = sin1, buzz = 0f;
                for (int k = 0; k < BuzzHarmonics; k++)
                {
                    buzz += sinK * _harmonicWeights[k];
                    float next = twoCos * sinK - sinPrev;
                    sinPrev = sinK;
                    sinK = next;
                }

                float rumble = RumbleLevel * Radiation(bladeHz / blades) * Mathf.Sin(shaftAngle);
                float whinePhase = (float)_whinePhase[m] * Mathf.Tau;
                float whine = WhineLevel * Radiation((float)rps * PolePairs) * (1f + 2f * load) * Mathf.Sin(whinePhase);


                // A motor at idle still spins a prop and is clearly audible (airmode with throttle cut keeps
                // the motors at idle in the air), and the volume keeps rising with every bit of throttle.
                // The idle part fades in over the lowest speeds, so a spin-down after disarm fades out.
                float idlePart = IdleGain * Mathf.SmoothStep(0.005f, 0.04f, speed);
                float gain = (idlePart + Mathf.Pow(speed, GainExponent)) * (1f + 0.6f * load + 0.25f * rotation);

                // Rasp: grows with RPM, load and rotation, but stays a texture under the tone.
                float rasp = RaspLevel * (0.4f + 0.6f * speed + 0.5f * load + 0.5f * rotation);
                _roughness[m] += (Uniform() - _roughness[m]) * RoughnessSmoothing;
                float jitter = 1f + rasp * _roughness[m] / RoughnessStd;
                float pulse = 0.5f + 0.5f * Mathf.Cos(bladeAngle);
                float turbulence = rasp * 1.2f * pulse * pulse * pulse * Uniform();

                sample += (buzz * 0.5f * jitter + rumble + whine + turbulence) * gain;
            }

            sample += AirNoise(averageSpeed, blades * averageSpeed * maxRps) * (1f + 1.5f * rotation);

            // Soften the digital edge and saturate gently instead of clipping.
            _outputLowPass += (sample - _outputLowPass) * 0.55f;
            float value = Mathf.Tanh(_outputLowPass * Loudness);
            _playback.PushFrame(new Vector2(value, value));
        }
    }

    /// <summary>First-order high-pass response: how well the prop radiates a tone of this frequency.</summary>
    private static float Radiation(float hz) => hz / Mathf.Sqrt(hz * hz + RadiationCutoffHz * RadiationCutoffHz);

    private static float HarmonicFade(float hz) => 1f - Mathf.SmoothStep(HarmonicFadeStartHz, HarmonicFadeEndHz, hz);

    private float AirNoise(float speed, float bladeHz)
    {
        // Chamberlin state-variable filter, centre tracks the blade frequency.
        float centerHz = Mathf.Clamp(bladeHz * 2f + 400f, 200f, 9000f);
        float cutoff = 2f * Mathf.Sin(Mathf.Pi * centerHz / SampleRate);
        const float damping = 1.2f;

        float input = Gauss();
        float high = input - _bandLow - damping * _bandPass;
        _bandPass += cutoff * high;
        _bandLow += cutoff * _bandPass;

        float wash = 1f + Drone.PropWash * 4f;
        return _bandPass * AirLevel * speed * speed * wash * 3f;
    }

    private float Uniform() => (float)_random.NextDouble() * 2f - 1f;

    /// <summary>Standard normal random number (Box-Muller).</summary>
    private float Gauss()
    {
        double u1 = 1.0 - _random.NextDouble();
        double u2 = _random.NextDouble();
        return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(Math.Tau * u2));
    }
}
