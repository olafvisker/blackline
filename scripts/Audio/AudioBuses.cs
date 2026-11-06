using Godot;

namespace Blackline.Audio;

/// <summary>
/// The mixer buses that world sounds go through, created on first use:
/// - World: everything that sounds in the level (motors, birds). Carries the echo taps and the reverb
///   that <see cref="Acoustics"/> tunes to the space around the listener.
/// - WorldOccluded: a low-pass in front of World for sources that are behind a wall.
/// - Ambience: the outdoor ambience bed, muffled and lowered when the listener is inside.
/// With no <see cref="Acoustics"/> in the scene all of them are neutral (dry, unfiltered).
/// </summary>
public static class AudioBuses
{
    public const string World = "World";
    public const string WorldOccluded = "WorldOccluded";
    public const string Ambience = "Ambience";

    public const int EchoEffect = 0;
    public const int ReverbEffect = 1;
    public const float OpenAirCutoffHz = 20000f;

    public static void Ensure()
    {
        if (AudioServer.GetBusIndex(World) >= 0)
            return;

        int world = Add(World, "Master");
        AudioServer.AddBusEffect(world, new AudioEffectDelay
        {
            Dry = 1f,
            Tap1Active = true,
            Tap1DelayMs = 100f,
            Tap1LevelDb = -60f,
            Tap2Active = true,
            Tap2DelayMs = 200f,
            Tap2LevelDb = -60f,
            FeedbackActive = false,
        }, EchoEffect);
        AudioServer.AddBusEffect(world, new AudioEffectReverb
        {
            Dry = 1f,
            Wet = 0f,
            RoomSize = 0.4f,
            Damping = 0.45f,
            Spread = 1f,
            Hipass = 0.1f,
            PredelayMsec = 20f,
            PredelayFeedback = 0.2f,
        }, ReverbEffect);

        int occluded = Add(WorldOccluded, World);
        AudioServer.AddBusEffect(occluded, new AudioEffectLowPassFilter { CutoffHz = 900f, Resonance = 0.5f });

        int ambience = Add(Ambience, "Master");
        AudioServer.AddBusEffect(ambience, new AudioEffectLowPassFilter { CutoffHz = OpenAirCutoffHz, Resonance = 0.5f });
    }

    public static AudioEffectDelay Echo => (AudioEffectDelay)AudioServer.GetBusEffect(AudioServer.GetBusIndex(World), EchoEffect);
    public static AudioEffectReverb Reverb => (AudioEffectReverb)AudioServer.GetBusEffect(AudioServer.GetBusIndex(World), ReverbEffect);
    public static AudioEffectLowPassFilter AmbienceFilter => (AudioEffectLowPassFilter)AudioServer.GetBusEffect(AudioServer.GetBusIndex(Ambience), 0);

    /// <summary>Back to open air: no echo, no reverb, unfiltered ambience.</summary>
    public static void Reset()
    {
        Ensure();
        Echo.Tap1LevelDb = -60f;
        Echo.Tap2LevelDb = -60f;
        Reverb.Wet = 0f;
        AmbienceFilter.CutoffHz = OpenAirCutoffHz;
        AudioServer.SetBusVolumeDb(AudioServer.GetBusIndex(Ambience), 0f);
    }

    private static int Add(string name, string send)
    {
        int index = AudioServer.BusCount;
        AudioServer.AddBus(index);
        AudioServer.SetBusName(index, name);
        AudioServer.SetBusSend(index, send);
        return index;
    }
}
