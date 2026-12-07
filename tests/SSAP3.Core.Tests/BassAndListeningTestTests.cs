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
        SharedStateLayout.WritePayload(record, Fixed(SoundstageSettings.Default, levelMatched: true), 1);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(SharedStateLayout.FlagsOffset)));
        Assert.True(SharedStateLayout.TryRead(record, out var state, out _));
        Assert.True(state.LevelMatched);

        foreach (var flags in new[] { 2u, 0x80000000u, 0xFFFFFFFFu })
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
    }
}

public class BlindListeningTestTests
{
    /// <summary>A picker that always returns the same offset, wrapped into range.</summary>
    private static Func<int, int> Fixed(int value) => bound => value % bound;

    [Fact]
    public void Scorecard_has_the_twelve_guide_rows()
    {
        Assert.Equal(12, BlindListeningTest.Attributes.Count);
        Assert.Equal("Sub-bass", BlindListeningTest.Attributes[0]);
        Assert.Equal("Enjoyment", BlindListeningTest.Attributes[^1]);
        Assert.Equal(BlindListeningTest.Attributes.Count, BlindListeningTest.Attributes.Distinct().Count());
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
    public void Scores_are_one_to_ten_or_cleared_and_final_after_the_reveal()
    {
        var test = new BlindListeningTest([ListeningVariant.Off, ListeningVariant.MeasuredCentredBass], Fixed(0));
        test.SetScore(0, 0, 7);
        test.SetScore(0, 11, 10);
        test.SetScore(1, 3, 1);
        Assert.Equal(7, test.GetScore(0, 0));
        Assert.Equal(2, test.ScoredCount(0));
        Assert.Equal(1, test.ScoredCount(1));

        test.SetScore(0, 11, null);
        Assert.Null(test.GetScore(0, 11));
        Assert.Equal(1, test.ScoredCount(0));

        Assert.Throws<ArgumentOutOfRangeException>(() => test.SetScore(0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => test.SetScore(0, 0, 11));
        Assert.Throws<ArgumentOutOfRangeException>(() => test.SetScore(2, 0, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => test.SetScore(0, 12, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => test.Select(2));

        var results = test.Reveal();
        Assert.Throws<InvalidOperationException>(() => test.SetScore(0, 0, 5));
        Assert.Equal(7, results[0].Average);
        Assert.Equal(1, results[1].Average);
        Assert.Equal(12, results[0].Scores.Count);
    }

    [Fact]
    public void Average_is_null_without_scores()
    {
        var test = new BlindListeningTest([ListeningVariant.Off, ListeningVariant.MeasuredCentredBass]);
        Assert.All(test.Reveal(), result => Assert.Null(result.Average));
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
