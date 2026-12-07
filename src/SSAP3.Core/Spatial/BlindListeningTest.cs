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

/// <summary>One variant once the test has been revealed: the categories it was preferred for.</summary>
public sealed record ListeningResult(string Label, ListeningVariant Variant, IReadOnlyList<string> PreferredFor)
{
    /// <summary>How many categories the listener preferred this variant for.</summary>
    public int Wins => PreferredFor.Count;
}

/// <summary>
/// A blind A/B(/C/D/E) comparison: SSAP3 plays the part of the friend who
/// switches settings out of sight. The variants are shuffled behind letters.
/// For each category the listener picks the letter they prefer (or no
/// preference), and only <see cref="Reveal"/> shows which letter was which.
/// The choices cannot change after that.
/// </summary>
public sealed class BlindListeningTest
{
    public const int MinVariants = 2;

    /// <summary>The answer for a category where the listener has no preference (cannot hear a difference).</summary>
    public const int NoPreference = -1;

    /// <summary>
    /// What the listener picks a favourite for. The owner chose these on
    /// 2026-12-07, in place of the guide's 12 rows scored 1-10 with sliders.
    /// </summary>
    public static IReadOnlyList<string> Categories { get; } =
    [
        "Bass",
        "Sub-bass",
        "Treble",
        "Clarity",
    ];

    private readonly ListeningVariant[] _order;
    private readonly int?[] _preferences;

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
        _preferences = new int?[Categories.Count];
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

    /// <summary>
    /// The letter (index) preferred for <paramref name="category"/>,
    /// <see cref="NoPreference"/>, or null when it has not been answered.
    /// </summary>
    public int? GetPreference(int category)
    {
        CheckCategory(category);
        return _preferences[category];
    }

    /// <summary>
    /// Records which letter the listener prefers for <paramref name="category"/>:
    /// a letter index, <see cref="NoPreference"/>, or null to clear the answer.
    /// Not allowed after the reveal.
    /// </summary>
    public void SetPreference(int category, int? letter)
    {
        CheckCategory(category);
        if (Revealed)
        {
            throw new InvalidOperationException("The choices are final once the test has been revealed.");
        }

        if (letter is { } chosen && chosen != NoPreference && (chosen < 0 || chosen >= Count))
        {
            throw new ArgumentOutOfRangeException(nameof(letter), $"Choose a letter from A to {LabelOf(Count - 1)}, or no preference.");
        }

        _preferences[category] = letter;
    }

    /// <summary>How many categories have an answer (a letter or no preference).</summary>
    public int AnsweredCount => _preferences.Count(answer => answer.HasValue);

    /// <summary>The categories with no answer yet, in order.</summary>
    public IReadOnlyList<string> Unanswered =>
        Enumerable.Range(0, Categories.Count).Where(category => !_preferences[category].HasValue).Select(category => Categories[category]).ToArray();

    /// <summary>
    /// The letter or letters preferred for the most categories, or none when no
    /// category has a preferred letter. Available after the reveal.
    /// </summary>
    public IReadOnlyList<string> MostPreferred
    {
        get
        {
            var results = Results;
            var most = results.Max(result => result.Wins);
            return most == 0 ? [] : results.Where(result => result.Wins == most).Select(result => result.Label).ToArray();
        }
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
                    Enumerable.Range(0, Categories.Count).Where(category => _preferences[category] == variant).Select(category => Categories[category]).ToArray()))
                .ToArray();
        }
    }

    private static void CheckCategory(int category)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(category);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(category, Categories.Count);
    }
}
