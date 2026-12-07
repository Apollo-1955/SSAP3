using System.Numerics;
using System.Security.Cryptography;
using SSAP3.Core.Motion;

namespace SSAP3.Core.Spatial;

/// <summary>
/// What one variant of the blind listening test plays. Every Fixed variant
/// uses the listener's own speaker angle, distance, height, room, intensity
/// and bass crossover; only the mode, the renderer and whether the bass is
/// centred differ, which is what the engine can loudness-match in parallel.
/// Head tracked is not offered: it needs real tracking, and a moving source
/// cannot be compared blind against fixed ones anyway.
/// </summary>
public sealed record ListeningVariant(string Name, SpatialEngineMode Mode, SpatialRenderer Renderer, bool KeepBassCentred)
{
    public static ListeningVariant Off { get; } =
        new("Off: the stereo mix, no processing", SpatialEngineMode.Off, SpatialRenderer.Measured, false);

    public static ListeningVariant MeasuredCentredBass { get; } =
        new("Fixed, Measured renderer, bass centred", SpatialEngineMode.Fixed, SpatialRenderer.Measured, true);

    public static ListeningVariant MeasuredFullBass { get; } =
        new("Fixed, Measured renderer, bass not centred", SpatialEngineMode.Fixed, SpatialRenderer.Measured, false);

    public static ListeningVariant ClassicCentredBass { get; } =
        new("Fixed, Classic renderer, bass centred", SpatialEngineMode.Fixed, SpatialRenderer.Classic, true);

    public static ListeningVariant ClassicFullBass { get; } =
        new("Fixed, Classic renderer, bass not centred", SpatialEngineMode.Fixed, SpatialRenderer.Classic, false);

    public static IReadOnlyList<ListeningVariant> All { get; } =
        [Off, MeasuredCentredBass, MeasuredFullBass, ClassicCentredBass, ClassicFullBass];

    /// <summary>The engine state for this variant, loudness-matched.</summary>
    public SpatialEngineState ToEngineState(SoundstageSettings stage)
    {
        var settings = (stage ?? SoundstageSettings.Default).Sanitized() with
        {
            Renderer = Renderer,
            KeepBassCentred = KeepBassCentred,
        };
        return new SpatialEngineState(Mode, TrackingState.None, Quaternion.Identity, settings, LevelMatched: true);
    }
}

/// <summary>One variant's scores once the test has been revealed.</summary>
public sealed record ListeningResult(string Label, ListeningVariant Variant, IReadOnlyList<int?> Scores)
{
    /// <summary>Mean of the rows that were scored, or null when none were.</summary>
    public double? Average => Scores.Any(score => score.HasValue) ? Scores.Where(score => score.HasValue).Average(score => score!.Value) : null;
}

/// <summary>
/// A blind A/B(/C/D/E) comparison: SSAP3 plays the part of the friend who
/// switches settings out of sight. The variants are shuffled behind letters,
/// the listener scores each one on the scorecard, and only <see cref="Reveal"/>
/// shows which letter was which. Scores cannot change after that.
/// </summary>
public sealed class BlindListeningTest
{
    public const int MinScore = 1;
    public const int MaxScore = 10;
    public const int MinVariants = 2;

    /// <summary>The scorecard rows, from the AirPods Pro 3 listening guide.</summary>
    public static IReadOnlyList<string> Attributes { get; } =
    [
        "Sub-bass",
        "Mid-bass punch",
        "Kick impact",
        "Vocal presence",
        "Treble detail",
        "Separation",
        "Width",
        "Depth",
        "Height",
        "Front-back clarity",
        "Immersion",
        "Enjoyment",
    ];

    private readonly ListeningVariant[] _order;
    private readonly int?[,] _scores;

    /// <param name="variants">The settings to compare (2 to 5, all different).</param>
    /// <param name="pickBelow">
    /// Returns a whole number from 0 up to (not including) its argument. Leave
    /// it null to use the operating system's random generator; tests pass a
    /// fixed sequence.
    /// </param>
    public BlindListeningTest(IEnumerable<ListeningVariant> variants, Func<int, int>? pickBelow = null)
    {
        ArgumentNullException.ThrowIfNull(variants);
        pickBelow ??= RandomNumberGenerator.GetInt32;
        var distinct = variants.Distinct().ToArray();
        if (distinct.Length < MinVariants || distinct.Length > ListeningVariant.All.Count)
        {
            throw new ArgumentException($"Choose {MinVariants} to {ListeningVariant.All.Count} different variants.", nameof(variants));
        }

        // Fisher-Yates, so every order is equally likely.
        for (var index = distinct.Length - 1; index > 0; index--)
        {
            var other = pickBelow(index + 1);
            if (other < 0 || other > index)
            {
                throw new InvalidOperationException("The picker returned a number outside the range it was given.");
            }

            (distinct[index], distinct[other]) = (distinct[other], distinct[index]);
        }

        _order = distinct;
        _scores = new int?[distinct.Length, Attributes.Count];
    }

    public int Count => _order.Length;

    /// <summary>The variant playing now (index into the letters).</summary>
    public int Current { get; private set; }

    public bool Revealed { get; private set; }

    public static string LabelOf(int index) => ((char)('A' + index)).ToString();

    public void Select(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        Current = index;
    }

    /// <summary>What the engine should play for <paramref name="index"/>. The app sends it; it never shows it.</summary>
    public SpatialEngineState EngineStateFor(int index, SoundstageSettings stage)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        return _order[index].ToEngineState(stage);
    }

    public int? GetScore(int variant, int attribute)
    {
        CheckCell(variant, attribute);
        return _scores[variant, attribute];
    }

    /// <summary>Sets one score (1-10), or clears it with null. Not allowed after the reveal.</summary>
    public void SetScore(int variant, int attribute, int? score)
    {
        CheckCell(variant, attribute);
        if (Revealed)
        {
            throw new InvalidOperationException("Scores are final once the test has been revealed.");
        }

        if (score is < MinScore or > MaxScore)
        {
            throw new ArgumentOutOfRangeException(nameof(score), $"Scores run from {MinScore} to {MaxScore}.");
        }

        _scores[variant, attribute] = score;
    }

    /// <summary>How many rows of <paramref name="variant"/> have a score.</summary>
    public int ScoredCount(int variant)
    {
        CheckCell(variant, 0);
        var count = 0;
        for (var attribute = 0; attribute < Attributes.Count; attribute++)
        {
            count += _scores[variant, attribute].HasValue ? 1 : 0;
        }

        return count;
    }

    public IReadOnlyList<ListeningResult> Reveal()
    {
        Revealed = true;
        return Results;
    }

    public IReadOnlyList<ListeningResult> Results
    {
        get
        {
            if (!Revealed)
            {
                throw new InvalidOperationException("The variants stay hidden until the test is revealed.");
            }

            return Enumerable.Range(0, Count)
                .Select(variant => new ListeningResult(
                    LabelOf(variant),
                    _order[variant],
                    Enumerable.Range(0, Attributes.Count).Select(attribute => _scores[variant, attribute]).ToArray()))
                .ToArray();
        }
    }

    private void CheckCell(int variant, int attribute)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(variant);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(variant, Count);
        ArgumentOutOfRangeException.ThrowIfNegative(attribute);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(attribute, Attributes.Count);
    }
}
