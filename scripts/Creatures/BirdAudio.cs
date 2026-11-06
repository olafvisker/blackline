using System;
using Blackline.Audio;
using Godot;

namespace Blackline.Creatures;

/// <summary>
/// Procedural bird sound: rushing air that brightens and swells with speed, a soft feathery
/// "whump" on every wingbeat, and a thud when the bird hits something.
/// </summary>
public partial class BirdAudio : AudioStreamPlayer
{
    private const int SampleRate = 44100;

    public BirdBody Bird { get; set; }

    private AudioStreamGeneratorPlayback _playback;
    private readonly Random _random = new();
    private float _windLow, _windLow2, _flapLow, _flapBand;
    private float _flapEnvelope, _flapGain;
    private float _thumpEnvelope, _thumpPhase;
    private float _speed;

    public override void _Ready()
    {
        Stream = new AudioStreamGenerator { MixRate = SampleRate, BufferLength = 0.1f };
        VolumeDb = -4f;
        AudioBuses.Ensure();
        Bus = AudioBuses.World;
        Play();
        _playback = (AudioStreamGeneratorPlayback)GetStreamPlayback();
    }

    public void Flap(float strength)
    {
        _flapEnvelope = 1f;
        _flapGain = Mathf.Clamp(strength, 0f, 1.2f);
    }

    public void Thump(float strength)
    {
        _thumpEnvelope = strength;
        _thumpPhase = 0f;
    }

    public override void _Process(double delta)
    {
        if (_playback == null || Bird == null)
            return;
        int frames = _playback.GetFramesAvailable();
        if (frames <= 0)
            return;

        float targetSpeed = Bird.State == BirdState.Flying ? Bird.Airspeed : 0f;
        var buffer = new Vector2[frames];
        for (int i = 0; i < frames; i++)
        {
            _speed += (targetSpeed - _speed) * 0.0005f;
            float noise = (float)_random.NextDouble() * 2f - 1f;

            // Wind: low-passed noise, cutoff and level rise with airspeed (a stoop roars).
            float speed01 = Mathf.Clamp(_speed / 35f, 0f, 1f);
            float cutoff = 0.01f + 0.12f * speed01;
            _windLow += (noise - _windLow) * cutoff;
            _windLow2 += (_windLow - _windLow2) * cutoff;
            float wind = _windLow2 * (0.05f + 1.6f * speed01 * speed01);

            // Wingbeat: band of noise with a fast attack and soft decay.
            _flapLow += (noise - _flapLow) * 0.08f;
            _flapBand += (_flapLow - _flapBand) * 0.02f;
            float flap = (_flapLow - _flapBand) * _flapEnvelope * _flapGain * 1.6f;
            _flapEnvelope *= 0.99975f;

            // Impact: a falling low tone plus a burst of noise.
            float thump = 0f;
            if (_thumpEnvelope > 0.001f)
            {
                _thumpPhase += Mathf.Tau * (55f + 90f * _thumpEnvelope) / SampleRate;
                thump = (Mathf.Sin(_thumpPhase) * 0.9f + noise * 0.25f) * _thumpEnvelope;
                _thumpEnvelope *= 0.99985f;
            }

            float sample = Mathf.Clamp(wind + flap + thump, -1f, 1f);
            buffer[i] = new Vector2(sample, sample);
        }
        _playback.PushBuffer(buffer);
    }
}
