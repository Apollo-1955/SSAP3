namespace SSAP3.Core.Spatial;

/// <summary>
/// The engine's direct-path renderer (shared state v2, offset 20). Values
/// must match <c>ssap3::Renderer</c> in audio/SSAP3Spatializer/ssap3_shared_state.h.
/// </summary>
public enum SpatialRenderer
{
    /// <summary>Measured dummy-head HRTFs (MIT KEMAR) with the stage timbre correction.</summary>
    Measured = 0,

    /// <summary>The earlier parametric model (time and level differences, head-shadow filter).</summary>
    Classic = 1,
}

/// <summary>
/// User-configurable virtual soundstage. Ranges match the validation in the
/// SSAP3 Spatial Engine (audio/SSAP3Spatializer/ssap3_shared_state.h); values
/// outside them would make the engine reject the whole state record.
/// </summary>
public sealed record SoundstageSettings
{
    public const float MinSpeakerAzimuth = 10f;
    public const float MaxSpeakerAzimuth = 90f;
    public const float MinSpeakerDistance = 0.3f;
    public const float MaxSpeakerDistance = 5f;
    public const float MinSpeakerElevation = -30f;
    public const float MaxSpeakerElevation = 30f;
    public const float MinBassCrossover = 60f;
    public const float MaxBassCrossover = 160f;
    public const float DefaultBassCrossover = 120f;

    public static SoundstageSettings Default { get; } = new();

    /// <summary>Half-angle of the virtual speaker pair, in degrees (30 = standard stereo triangle).</summary>
    public float SpeakerAzimuthDegrees { get; init; } = 30f;

    public float SpeakerDistanceMeters { get; init; } = 1.0f;

    public float SpeakerElevationDegrees { get; init; }

    /// <summary>Virtual room reflections, 0 (anechoic) to 1.</summary>
    public float RoomMix { get; init; } = 1.0f;

    /// <summary>Spatial rendering strength, 0 (pass-through) to 1.</summary>
    public float Intensity { get; init; } = 1.0f;

    /// <summary>Direct-path renderer; settings saved before it existed load as <see cref="SpatialRenderer.Measured"/>.</summary>
    public SpatialRenderer Renderer { get; init; } = SpatialRenderer.Measured;

    /// <summary>
    /// Below <see cref="BassCrossoverHz"/> both ears get the same, room-free
    /// direct-path bass, so the kick and 808 stay centred and dry (engine 2.8.0).
    /// On by default; settings saved before it existed load with it on.
    /// </summary>
    public bool KeepBassCentred { get; init; } = true;

    /// <summary>Crossover for <see cref="KeepBassCentred"/>, 60 to 160 Hz.</summary>
    public float BassCrossoverHz { get; init; } = DefaultBassCrossover;

    /// <summary>
    /// Brings the spatial output to the loudness of the unprocessed input
    /// (K-weighted, measured on the music), with a peak limiter (engine 2.9.0;
    /// at -0.3 dBFS from engine 2.10.0). Without it Fixed plays about 6 dB below Off, which
    /// sounds thinner and less punchy. On by default; settings saved before it
    /// existed load with it on.
    /// </summary>
    public bool MatchLoudness { get; init; } = true;

    /// <summary>
    /// Measured renderer: plays the centre of the mix above about 700 Hz
    /// (vocals) from a virtual speaker straight ahead, instead of from both
    /// speakers of the pair (engine 2.9.0). On by default; settings saved
    /// before it existed load with it on.
    /// </summary>
    public bool VoiceFocus { get; init; } = true;

    /// <summary>
    /// Measured renderer: takes out the extra bass that centred sound (kick,
    /// bass, vocals) gets from the virtual speaker pair, up to 3 dB below
    /// about 440 Hz at ±30°, as much as the bass is common to both channels,
    /// so the stage keeps Off's balance of bass to treble (engine 2.10.0).
    /// On by default; settings saved before it existed load with it on.
    /// </summary>
    public bool MatchTone { get; init; } = true;

    /// <summary>
    /// Either renderer: below 250 Hz plays the input's own stereo bass, as Off
    /// plays it, and the stage above it (engine 2.11.0). A virtual speaker pair
    /// makes the bass almost the same at both ears; this keeps Off's bass width,
    /// side bass and punch. Applies only with <see cref="MatchLoudness"/>, and
    /// while it is on <see cref="KeepBassCentred"/> has no effect. On by default;
    /// settings saved before it existed load with it on.
    /// </summary>
    public bool KeepOffBass { get; init; } = true;

    /// <summary>The value the engine receives at offset 52: 0 when bass is not centred.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public float EngineBassCrossoverHz => KeepBassCentred ? BassCrossoverHz : 0f;

    /// <summary>Returns a copy with every value clamped into its valid range; NaN becomes the default.</summary>
    public SoundstageSettings Sanitized() => new()
    {
        SpeakerAzimuthDegrees = Clamp(SpeakerAzimuthDegrees, MinSpeakerAzimuth, MaxSpeakerAzimuth, 30f),
        SpeakerDistanceMeters = Clamp(SpeakerDistanceMeters, MinSpeakerDistance, MaxSpeakerDistance, 1f),
        SpeakerElevationDegrees = Clamp(SpeakerElevationDegrees, MinSpeakerElevation, MaxSpeakerElevation, 0f),
        RoomMix = Clamp(RoomMix, 0f, 1f, 1f),
        Intensity = Clamp(Intensity, 0f, 1f, 1f),
        Renderer = Enum.IsDefined(Renderer) ? Renderer : SpatialRenderer.Measured,
        KeepBassCentred = KeepBassCentred,
        BassCrossoverHz = Clamp(BassCrossoverHz, MinBassCrossover, MaxBassCrossover, DefaultBassCrossover),
        MatchLoudness = MatchLoudness,
        VoiceFocus = VoiceFocus,
        MatchTone = MatchTone,
        KeepOffBass = KeepOffBass,
    };

    private static float Clamp(float value, float minimum, float maximum, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}

/// <summary>
/// One-click starting points for the Soundstage tab. They only set the
/// existing controls and keep the chosen renderer. The values follow common
/// mixing practice (room reflections soften attack; bass is kept centred), not
/// a measurement of what sounds best, so they are a place to start listening from.
/// </summary>
public static class SoundstagePresets
{
    /// <summary>
    /// Close and dry: a standard ±30° pair at 1 m with little room, and the
    /// bass centred below 120 Hz, so kicks and transients stay hard-edged.
    /// The distance stays at 1 m because closer raises the direct level and
    /// would cut into clipping headroom.
    /// </summary>
    public static SoundstageSettings Punch(SoundstageSettings current) => (current ?? SoundstageSettings.Default) with
    {
        SpeakerAzimuthDegrees = 30f,
        SpeakerDistanceMeters = 1.0f,
        SpeakerElevationDegrees = 0f,
        RoomMix = 0.2f,
        Intensity = 1.0f,
        KeepBassCentred = true,
        BassCrossoverHz = 120f,
    };

    /// <summary>
    /// Wide and roomy: a ±45° pair at 1.5 m, slightly raised, with the full
    /// room, and the bass still centred (below 100 Hz) so it keeps its weight.
    /// It sounds quieter than Punch, because the speakers are further away.
    /// </summary>
    public static SoundstageSettings Immersive(SoundstageSettings current) => (current ?? SoundstageSettings.Default) with
    {
        SpeakerAzimuthDegrees = 45f,
        SpeakerDistanceMeters = 1.5f,
        SpeakerElevationDegrees = 10f,
        RoomMix = 1.0f,
        Intensity = 1.0f,
        KeepBassCentred = true,
        BassCrossoverHz = 100f,
    };

    /// <summary>The upstream SoundStage Fixed mode's speaker angle (its engine 2.4.0 hard-codes ±38°).</summary>
    public const float OriginalSpeakerAzimuth = 38f;

    /// <summary>
    /// SoundStage's own Fixed mode, as the project SSAP3 was forked from ships
    /// it (SoundStage 0.4.0, engine 2.4.0, upstream commit 114143c). That
    /// engine is the parametric model SSAP3 keeps as the Classic renderer, with
    /// its speakers fixed at ±38°, no distance or height change, the full
    /// room, full intensity and no bass management. At these values the
    /// Classic renderer reproduces it; the engine's smoke test compares the two
    /// against a copy of the upstream code. Unlike the other presets this one
    /// also selects the renderer, because the original only had that one.
    /// It also turns off match loudness and voice focus (engine 2.9.0), match
    /// tone (engine 2.10.0) and keep Off's bass (engine 2.11.0), which upstream
    /// did not have, so the output is upstream's, level included.
    /// The crossover setting is kept for when centred bass is switched back on.
    /// </summary>
    public static SoundstageSettings Original(SoundstageSettings current) => (current ?? SoundstageSettings.Default) with
    {
        SpeakerAzimuthDegrees = OriginalSpeakerAzimuth,
        SpeakerDistanceMeters = 1.0f,
        SpeakerElevationDegrees = 0f,
        RoomMix = 1.0f,
        Intensity = 1.0f,
        Renderer = SpatialRenderer.Classic,
        KeepBassCentred = false,
        MatchLoudness = false,
        VoiceFocus = false,
        MatchTone = false,
        KeepOffBass = false,
    };
}
