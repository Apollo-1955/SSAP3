using System.Buffers.Binary;
using System.Numerics;
using SSAP3.Core.Motion;
using SSAP3.Core.Spatial;

namespace SSAP3.Core.Tests;

public class CentredBassStateTests
{
    private static SpatialEngineState Fixed(SoundstageSettings stage, bool levelMatched = false) =>
        new(SpatialEngineMode.Fixed, TrackingState.None, Quaternion.Identity, stage, levelMatched);

    [Fact]
    public void New_fields_sit_where_the_native_header_expects_them()
    {
        // Mirrors the static_asserts in audio/SSAP3Spatializer/ssap3_shared_state.h.
        Assert.Equal(52, SharedStateLayout.BassCrossoverOffset);
        Assert.Equal(84, SharedStateLayout.FlagsOffset);
        Assert.Equal(1u, SharedStateLayout.LevelMatchFlag);
    }

    [Fact]
    public void Bass_is_centred_at_120_Hz_by_default_and_for_older_settings()
    {
        Assert.True(SoundstageSettings.Default.KeepBassCentred);
        Assert.Equal(120f, SoundstageSettings.Default.BassCrossoverHz);
        Assert.Equal(120f, SoundstageSettings.Default.EngineBassCrossoverHz);

        // A settings file written before 2.8.0 has neither property.
        var loaded = System.Text.Json.JsonSerializer.Deserialize<SoundstageSettings>("""{"SpeakerAzimuthDegrees":40,"RoomMix":0.5}""")!;
        Assert.True(loaded.KeepBassCentred);
        Assert.Equal(120f, loaded.BassCrossoverHz);
        Assert.Equal(40f, loaded.SpeakerAzimuthDegrees);
    }

    [Theory]
    [InlineData(true, 80f, 80f)]
    [InlineData(true, 160f, 160f)]
    [InlineData(false, 100f, 0f)]
    public void Crossover_round_trips_at_offset_52(bool centred, float crossover, float wire)
    {
        var record = new byte[SharedStateLayout.RecordSize];
        var stage = new SoundstageSettings { KeepBassCentred = centred, BassCrossoverHz = crossover };
        SharedStateLayout.WritePayload(record, Fixed(stage), 1);

        Assert.Equal(wire, BinaryPrimitives.ReadSingleLittleEndian(record.AsSpan(SharedStateLayout.BassCrossoverOffset)));
        Assert.True(SharedStateLayout.TryRead(record, out var state, out _));
        Assert.Equal(centred, state.Stage.KeepBassCentred);
        Assert.Equal(centred ? crossover : SoundstageSettings.DefaultBassCrossover, state.Stage.BassCrossoverHz);
        Assert.False(state.LevelMatched);
    }

    [Theory]
    [InlineData(float.NaN, 120f)]
    [InlineData(float.PositiveInfinity, 120f)]
    [InlineData(10f, 60f)]
    [InlineData(900f, 160f)]
    public void Out_of_range_crossovers_are_clamped_before_publishing(float crossover, float expected)
    {
        var record = new byte[SharedStateLayout.RecordSize];
        SharedStateLayout.WritePayload(record, Fixed(new SoundstageSettings { BassCrossoverHz = crossover }), 1);
        Assert.True(SharedStateLayout.TryRead(record, out var state, out _));
        Assert.Equal(expected, state.Stage.BassCrossoverHz);
    }

    [Theory]
    [InlineData(-1f)]
    [InlineData(30f)]
    [InlineData(59f)]
    [InlineData(161f)]
    [InlineData(float.NaN)]
    public void Records_with_a_bad_crossover_are_rejected(float crossover)
    {
        var record = new byte[SharedStateLayout.RecordSize];
        SharedStateLayout.WritePayload(record, Fixed(SoundstageSettings.Default), 1);
        BinaryPrimitives.WriteSingleLittleEndian(record.AsSpan(SharedStateLayout.BassCrossoverOffset), crossover);
        Assert.False(SharedStateLayout.TryRead(record, out _, out _));
    }

    [Fact]
    public void Level_match_flag_round_trips_and_unknown_flags_are_rejected()
    {
        var record = new byte[SharedStateLayout.RecordSize];
        var plain = SoundstageSettings.Default with { MatchLoudness = false, VoiceFocus = false, MatchTone = false, KeepOffBass = false };
        SharedStateLayout.WritePayload(record, Fixed(plain, levelMatched: true), 1);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(SharedStateLayout.FlagsOffset)));
        Assert.True(SharedStateLayout.TryRead(record, out var state, out _));
        Assert.True(state.LevelMatched);

        foreach (var flags in new[] { 32u, 0x80000000u, 0xFFFFFFFFu })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(SharedStateLayout.FlagsOffset), flags);
            Assert.False(SharedStateLayout.TryRead(record, out _, out _));
        }
    }

    [Fact]
    public void The_reserved_tail_is_cleared()
    {
        var record = new byte[SharedStateLayout.RecordSize];
        record.AsSpan(88).Fill(0xAB);
        SharedStateLayout.WritePayload(record, Fixed(SoundstageSettings.Default, levelMatched: true), 1);
        Assert.All(record.AsSpan(88, SharedStateLayout.RecordSize - 88).ToArray(), value => Assert.Equal(0, value));
    }
}

public class LoudnessAndVoiceFocusTests
{
    private static SpatialEngineState Fixed(SoundstageSettings stage, bool levelMatched = false) =>
        new(SpatialEngineMode.Fixed, TrackingState.None, Quaternion.Identity, stage, levelMatched);

    private static uint FlagsOf(SpatialEngineState state)
    {
        var record = new byte[SharedStateLayout.RecordSize];
        SharedStateLayout.WritePayload(record, state, 1);
        return BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(SharedStateLayout.FlagsOffset));
    }

    [Fact]
    public void Flag_bits_match_the_native_header()
    {
        // Mirrors kStateFlag* in audio/SSAP3Spatializer/ssap3_shared_state.h.
        Assert.Equal(2u, SharedStateLayout.MatchLoudnessFlag);
        Assert.Equal(4u, SharedStateLayout.VoiceFocusFlag);
        Assert.Equal(8u, SharedStateLayout.MatchToneFlag);
        Assert.Equal(16u, SharedStateLayout.KeepBassFlag);
        Assert.Equal(31u, SharedStateLayout.KnownFlags);
    }

    [Fact]
    public void All_four_are_on_by_default_and_for_older_settings()
    {
        Assert.True(SoundstageSettings.Default.MatchLoudness);
        Assert.True(SoundstageSettings.Default.VoiceFocus);
        Assert.True(SoundstageSettings.Default.MatchTone);
        Assert.True(SoundstageSettings.Default.KeepOffBass);

        // A settings file written before 2.9.0 has none of the properties.
        var loaded = System.Text.Json.JsonSerializer.Deserialize<SoundstageSettings>("""{"SpeakerAzimuthDegrees":40,"KeepBassCentred":false}""")!;
        Assert.True(loaded.MatchLoudness);
        Assert.True(loaded.VoiceFocus);
        Assert.True(loaded.MatchTone);
        Assert.True(loaded.KeepOffBass);
        Assert.False(loaded.KeepBassCentred);

        // One written by 2.9.0 has the first two, and gets match tone on.
        var older = System.Text.Json.JsonSerializer.Deserialize<SoundstageSettings>("""{"MatchLoudness":false,"VoiceFocus":true}""")!;
        Assert.False(older.MatchLoudness);
        Assert.True(older.VoiceFocus);
        Assert.True(older.MatchTone);

        // One written by 2.10.0 has match tone, and gets keep Off's bass on.
        var toned = System.Text.Json.JsonSerializer.Deserialize<SoundstageSettings>("""{"MatchLoudness":true,"VoiceFocus":true,"MatchTone":false}""")!;
        Assert.False(toned.MatchTone);
        Assert.True(toned.KeepOffBass);
    }

    [Fact]
    public void A_saved_choice_survives_saving_and_sanitising()
    {
        var stage = new SoundstageSettings { MatchLoudness = false, VoiceFocus = true, MatchTone = false, KeepOffBass = false };
        var json = System.Text.Json.JsonSerializer.Serialize(stage);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<SoundstageSettings>(json)!.Sanitized();
        Assert.False(loaded.MatchLoudness);
        Assert.True(loaded.VoiceFocus);
        Assert.False(loaded.MatchTone);
        Assert.False(loaded.KeepOffBass);
    }

    [Theory]
    [InlineData(false, false, false, false, false, 0u)]
    [InlineData(true, false, false, false, false, 2u)]
    [InlineData(false, true, false, false, false, 4u)]
    [InlineData(false, false, true, false, false, 8u)]
    [InlineData(false, false, false, true, false, 16u)]
    [InlineData(true, true, false, false, false, 6u)]
    [InlineData(true, true, true, false, false, 14u)]
    [InlineData(true, true, true, true, false, 30u)]
    [InlineData(true, true, true, true, true, 31u)]
    [InlineData(false, false, false, false, true, 1u)]
    public void Flags_round_trip_at_offset_84(bool matchLoudness, bool voiceFocus, bool matchTone, bool keepOffBass, bool levelMatched, uint wire)
    {
        var stage = new SoundstageSettings { MatchLoudness = matchLoudness, VoiceFocus = voiceFocus, MatchTone = matchTone, KeepOffBass = keepOffBass };
        var state = Fixed(stage, levelMatched);
        Assert.Equal(wire, FlagsOf(state));

        var record = new byte[SharedStateLayout.RecordSize];
        SharedStateLayout.WritePayload(record, state, 1);
        Assert.True(SharedStateLayout.TryRead(record, out var read, out _));
        Assert.Equal(matchLoudness, read.Stage.MatchLoudness);
        Assert.Equal(voiceFocus, read.Stage.VoiceFocus);
        Assert.Equal(matchTone, read.Stage.MatchTone);
        Assert.Equal(keepOffBass, read.Stage.KeepOffBass);
        Assert.Equal(levelMatched, read.LevelMatched);
    }

    [Fact]
    public void Flags_the_engine_would_ignore_are_still_sent()
    {
        // The engine ignores voice focus and match tone for Classic, and keep
        // Off's bass without match loudness; the app does not drop them, so
        // switching back keeps the listener's choices.
        var classic = new SoundstageSettings { Renderer = SpatialRenderer.Classic, VoiceFocus = true, MatchTone = true, MatchLoudness = false, KeepOffBass = true };
        Assert.Equal(SharedStateLayout.VoiceFocusFlag | SharedStateLayout.MatchToneFlag | SharedStateLayout.KeepBassFlag, FlagsOf(Fixed(classic)));
    }

    [Fact]
    public void Presets_keep_the_listeners_loudness_focus_tone_and_bass_choices()
    {
        var current = new SoundstageSettings { MatchLoudness = false, VoiceFocus = true, MatchTone = false, KeepOffBass = false };
        foreach (var preset in new[] { SoundstagePresets.Punch(current), SoundstagePresets.Immersive(current) })
        {
            Assert.False(preset.MatchLoudness);
            Assert.True(preset.VoiceFocus);
            Assert.False(preset.MatchTone);
            Assert.False(preset.KeepOffBass);
        }
    }

    [Fact]
    public void Original_turns_all_four_off_and_restore_defaults_turns_them_on()
    {
        var original = SoundstagePresets.Original(SoundstageSettings.Default);
        Assert.False(original.MatchLoudness);
        Assert.False(original.VoiceFocus);
        Assert.False(original.MatchTone);
        Assert.False(original.KeepOffBass);
        Assert.Equal(0u, FlagsOf(Fixed(original)));

        Assert.Equal(SharedStateLayout.MatchLoudnessFlag | SharedStateLayout.VoiceFocusFlag | SharedStateLayout.MatchToneFlag | SharedStateLayout.KeepBassFlag,
            FlagsOf(Fixed(SoundstageSettings.Default)));
    }

    [Fact]
    public void A_listening_test_keeps_the_listeners_choices_and_level_matches()
    {
        // During the test the engine ignores make-up gain and keep Off's bass
        // (level match wins), so the record may carry them without changing
        // what is compared. Voice focus and match tone are part of the
        // Measured variants' sound.
        var stage = new SoundstageSettings { MatchLoudness = true, VoiceFocus = false, MatchTone = true, KeepOffBass = true };
        var state = ListeningVariant.MeasuredCentredBass.ToEngineState(stage);
        Assert.True(state.LevelMatched);
        Assert.True(state.Stage.MatchLoudness);
        Assert.False(state.Stage.VoiceFocus);
        Assert.True(state.Stage.MatchTone);
        Assert.True(state.Stage.KeepOffBass);
        Assert.Equal(SharedStateLayout.LevelMatchFlag | SharedStateLayout.MatchLoudnessFlag | SharedStateLayout.MatchToneFlag | SharedStateLayout.KeepBassFlag, FlagsOf(state));
    }
}

public class SoundstagePresetTests
{
    public static TheoryData<SpatialRenderer> Renderers => [SpatialRenderer.Measured, SpatialRenderer.Classic];

    [Theory]
    [MemberData(nameof(Renderers))]
    public void Presets_are_valid_and_keep_the_chosen_renderer(SpatialRenderer renderer)
    {
        var current = new SoundstageSettings { Renderer = renderer, KeepBassCentred = false, RoomMix = 0.7f };
        foreach (var preset in new[] { SoundstagePresets.Punch(current), SoundstagePresets.Immersive(current) })
        {
            Assert.Equal(preset, preset.Sanitized());
            Assert.Equal(renderer, preset.Renderer);
            Assert.True(preset.KeepBassCentred);
            Assert.Equal(1f, preset.Intensity);
        }
    }

    [Fact]
    public void Punch_is_closer_and_drier_than_immersive()
    {
        var punch = SoundstagePresets.Punch(SoundstageSettings.Default);
        var immersive = SoundstagePresets.Immersive(SoundstageSettings.Default);
        Assert.True(punch.RoomMix < immersive.RoomMix);
        Assert.True(punch.SpeakerAzimuthDegrees < immersive.SpeakerAzimuthDegrees);
        Assert.True(punch.SpeakerDistanceMeters < immersive.SpeakerDistanceMeters);
        Assert.Equal(1f, punch.SpeakerDistanceMeters);
    }

    [Fact]
    public void Presets_accept_null()
    {
        Assert.Equal(SpatialRenderer.Measured, SoundstagePresets.Punch(null!).Renderer);
        Assert.Equal(SpatialRenderer.Measured, SoundstagePresets.Immersive(null!).Renderer);
        Assert.Equal(SpatialRenderer.Classic, SoundstagePresets.Original(null!).Renderer);
    }

    [Theory]
    [MemberData(nameof(Renderers))]
    public void Original_is_the_upstream_fixed_mode_whatever_was_chosen_before(SpatialRenderer renderer)
    {
        // SoundStage 0.4.0 (engine 2.4.0): the classic model, speakers at ±38°,
        // no distance or height change, the full room and no bass management.
        var current = new SoundstageSettings
        {
            Renderer = renderer, SpeakerAzimuthDegrees = 60f, SpeakerDistanceMeters = 2.5f,
            SpeakerElevationDegrees = 20f, RoomMix = 0.3f, Intensity = 0.5f, KeepBassCentred = true, BassCrossoverHz = 145f,
        };
        var original = SoundstagePresets.Original(current);
        Assert.Equal(original, original.Sanitized());
        Assert.Equal(SpatialRenderer.Classic, original.Renderer);
        Assert.Equal(38f, original.SpeakerAzimuthDegrees);
        Assert.Equal(1f, original.SpeakerDistanceMeters);
        Assert.Equal(0f, original.SpeakerElevationDegrees);
        Assert.Equal(1f, original.RoomMix);
        Assert.Equal(1f, original.Intensity);
        Assert.False(original.KeepBassCentred);
        Assert.Equal(0f, original.EngineBassCrossoverHz);
        Assert.Equal(145f, original.BassCrossoverHz);
    }

    [Fact]
    public void Original_reaches_the_engine_as_classic_with_no_crossover()
    {
        var record = new byte[SharedStateLayout.RecordSize];
        var stage = SoundstagePresets.Original(SoundstageSettings.Default);
        var state = new SpatialEngineState(SpatialEngineMode.Fixed, TrackingState.None, Quaternion.Identity, stage, false);
        SharedStateLayout.WritePayload(record, state, 1);
        Assert.Equal(0f, BinaryPrimitives.ReadSingleLittleEndian(record.AsSpan(SharedStateLayout.BassCrossoverOffset)));
        Assert.Equal(38f, BinaryPrimitives.ReadSingleLittleEndian(record.AsSpan(SharedStateLayout.SpeakerAzimuthOffset)));
        Assert.Equal(1f, BinaryPrimitives.ReadSingleLittleEndian(record.AsSpan(SharedStateLayout.SpeakerDistanceOffset)));
        Assert.Equal(0f, BinaryPrimitives.ReadSingleLittleEndian(record.AsSpan(SharedStateLayout.SpeakerElevationOffset)));
        Assert.Equal(1f, BinaryPrimitives.ReadSingleLittleEndian(record.AsSpan(SharedStateLayout.RoomMixOffset)));
        Assert.Equal(1f, BinaryPrimitives.ReadSingleLittleEndian(record.AsSpan(SharedStateLayout.IntensityOffset)));
        Assert.Equal((int)SpatialRenderer.Classic, BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(SharedStateLayout.RendererOffset)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(SharedStateLayout.FlagsOffset)));
    }
}

public class BlindListeningTestTests
{
    /// <summary>A picker that always returns the same offset, wrapped into range.</summary>
    private static Func<int, int> Fixed(int value) => bound => value % bound;

    [Fact]
    public void The_questions_are_the_four_sounds_the_owner_chose()
    {
        Assert.Equal(["Bass", "Sub-bass", "Treble", "Clarity"], BlindListeningTest.Categories);
        Assert.True(BlindListeningTest.NoPreference < 0);
    }

    [Fact]
    public void Needs_two_to_five_different_variants()
    {
        Assert.Throws<ArgumentException>(() => new BlindListeningTest([ListeningVariant.Off]));
        Assert.Throws<ArgumentException>(() => new BlindListeningTest([ListeningVariant.Off, ListeningVariant.Off]));
        Assert.Throws<ArgumentNullException>(() => new BlindListeningTest(null!));
        Assert.Equal(5, new BlindListeningTest(ListeningVariant.All).Count);
        Assert.Equal(2, new BlindListeningTest([ListeningVariant.Off, ListeningVariant.Off, ListeningVariant.MeasuredCentredBass]).Count);
    }

    [Fact]
    public void A_picker_out_of_range_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => new BlindListeningTest(ListeningVariant.All, bound => bound));
        Assert.Throws<InvalidOperationException>(() => new BlindListeningTest(ListeningVariant.All, _ => -1));
    }

    [Fact]
    public void Every_order_of_three_can_come_up()
    {
        // Fisher-Yates with n = 3 draws from {0,1,2} then {0,1}: 6 picker
        // combinations map to the 6 orders, one each.
        var orders = new HashSet<string>();
        var variants = new[] { ListeningVariant.Off, ListeningVariant.MeasuredCentredBass, ListeningVariant.ClassicFullBass };
        for (var first = 0; first < 3; first++)
        {
            for (var second = 0; second < 2; second++)
            {
                var picks = new Queue<int>([first, second]);
                var test = new BlindListeningTest(variants, _ => picks.Dequeue());
                test.Reveal();
                orders.Add(string.Join("|", test.Results.Select(result => result.Variant.Name)));
            }
        }

        Assert.Equal(6, orders.Count);
    }

    [Fact]
    public void The_default_shuffle_is_not_stuck_on_one_order()
    {
        var orders = new HashSet<string>();
        for (var run = 0; run < 200 && orders.Count < 2; run++)
        {
            var test = new BlindListeningTest(ListeningVariant.All);
            test.Reveal();
            orders.Add(string.Join("|", test.Results.Select(result => result.Variant.Name)));
        }

        Assert.True(orders.Count >= 2);
    }

    [Fact]
    public void Variants_stay_hidden_until_the_reveal()
    {
        var test = new BlindListeningTest([ListeningVariant.Off, ListeningVariant.MeasuredFullBass], Fixed(0));
        Assert.False(test.Revealed);
        Assert.Throws<InvalidOperationException>(() => test.Results);
        Assert.Equal("A", BlindListeningTest.LabelOf(0));
        Assert.Equal("B", BlindListeningTest.LabelOf(1));
    }

    [Fact]
    public void Each_question_takes_one_letter_or_no_preference_and_is_final_after_the_reveal()
    {
        var test = new BlindListeningTest([ListeningVariant.Off, ListeningVariant.MeasuredCentredBass, ListeningVariant.MeasuredFullBass], Fixed(0));
        Assert.Equal(0, test.AnsweredCount);
        Assert.Equal(BlindListeningTest.Categories, test.Unanswered);

        test.SetPreference(0, 1);
        test.SetPreference(1, 2);
        test.SetPreference(1, 1); // changing your mind replaces the answer
        test.SetPreference(3, BlindListeningTest.NoPreference);
        Assert.Equal(1, test.GetPreference(0));
        Assert.Equal(1, test.GetPreference(1));
        Assert.Null(test.GetPreference(2));
        Assert.Equal(BlindListeningTest.NoPreference, test.GetPreference(3));
        Assert.Equal(3, test.AnsweredCount);
        Assert.Equal(["Treble"], test.Unanswered);

        test.SetPreference(3, null);
        Assert.Null(test.GetPreference(3));
        Assert.Equal(2, test.AnsweredCount);

        Assert.Throws<ArgumentOutOfRangeException>(() => test.SetPreference(0, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => test.SetPreference(0, -2));
        Assert.Throws<ArgumentOutOfRangeException>(() => test.SetPreference(4, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => test.SetPreference(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => test.GetPreference(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => test.Select(3));

        var results = test.Reveal();
        Assert.Throws<InvalidOperationException>(() => test.SetPreference(2, 0));
        Assert.Empty(results[0].PreferredFor);
        Assert.Equal(["Bass", "Sub-bass"], results[1].PreferredFor);
        Assert.Equal(2, results[1].Wins);
        Assert.Equal(0, results[2].Wins);
        Assert.Equal(["B"], test.MostPreferred);
    }

    [Fact]
    public void No_preference_counts_for_no_letter_and_ties_are_reported()
    {
        var test = new BlindListeningTest([ListeningVariant.Off, ListeningVariant.MeasuredCentredBass], Fixed(0));
        test.SetPreference(0, 0);
        test.SetPreference(1, 1);
        test.SetPreference(2, BlindListeningTest.NoPreference);
        var results = test.Reveal();
        Assert.Equal(1, results[0].Wins);
        Assert.Equal(1, results[1].Wins);
        Assert.Equal(["A", "B"], test.MostPreferred);
    }

    [Fact]
    public void Nothing_is_most_preferred_without_a_chosen_letter()
    {
        var test = new BlindListeningTest([ListeningVariant.Off, ListeningVariant.MeasuredCentredBass]);
        Assert.Throws<InvalidOperationException>(() => test.MostPreferred);
        test.SetPreference(0, BlindListeningTest.NoPreference);
        Assert.All(test.Reveal(), result => Assert.Equal(0, result.Wins));
        Assert.Empty(test.MostPreferred);
    }

    [Fact]
    public void Each_letter_plays_its_variant_level_matched_with_the_listeners_stage()
    {
        var stage = new SoundstageSettings { SpeakerAzimuthDegrees = 40, RoomMix = 0.4f, BassCrossoverHz = 90, Renderer = SpatialRenderer.Measured };
        var test = new BlindListeningTest(ListeningVariant.All);
        test.Reveal();
        for (var index = 0; index < test.Count; index++)
        {
            var variant = test.Results[index].Variant;
            var state = test.EngineStateFor(index, stage);
            Assert.True(state.LevelMatched);
            Assert.Equal(variant.Mode, state.Mode);
            Assert.Equal(TrackingState.None, state.Tracking);
            Assert.Equal(Quaternion.Identity, state.Orientation);
            Assert.Equal(variant.Renderer, state.Stage.Renderer);
            Assert.Equal(variant.KeepBassCentred, state.Stage.KeepBassCentred);
            Assert.Equal(40f, state.Stage.SpeakerAzimuthDegrees);
            Assert.Equal(0.4f, state.Stage.RoomMix);
            Assert.Equal(90f, state.Stage.BassCrossoverHz);
        }
    }

    [Fact]
    public void Head_tracked_is_never_offered()
    {
        Assert.DoesNotContain(ListeningVariant.All, variant => variant.Mode == SpatialEngineMode.Tracked);
        Assert.Equal(ListeningVariant.All.Count, ListeningVariant.All.Distinct().Count());
    }

    [Fact]
    public void A_test_state_survives_the_shared_state_record()
    {
        var record = new byte[SharedStateLayout.RecordSize];
        var state = ListeningVariant.ClassicFullBass.ToEngineState(SoundstageSettings.Default);
        SharedStateLayout.WritePayload(record, state, 5);
        Assert.True(SharedStateLayout.TryRead(record, out var read, out _));
        Assert.Equal(state.Mode, read.Mode);
        Assert.Equal(state.Stage, read.Stage);
        Assert.False(read.Stage.KeepBassCentred);
        Assert.True(read.LevelMatched);
    }
}
