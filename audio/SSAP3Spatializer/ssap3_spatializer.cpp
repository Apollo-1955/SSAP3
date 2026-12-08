// SSAP3 Spatial Engine: real-time binaural renderer hosted as a VST2 plug-in
// by Equalizer APO inside audiodg.exe.
//
// Real-time rules for Process(): no allocation, no locks, no file, registry or
// network access, no calls into managed code. The shared head-pose record is
// treated as untrusted input and validated on every read (SECURITY_AUDIT.md,
// finding S-04).
//
// Direct path: each virtual speaker is convolved with measured head-related
// impulse responses (MIT KEMAR, diffuse-field equalized; ssap3_hrir_data.h is
// compiled in, so nothing is parsed or loaded at run time). Per block, the
// four nearest measurements are blended bilinearly for the head-relative
// direction, resampled to the device rate with a band-limited kernel that
// also applies the sub-sample onset (ITD), and the output crossfades from the
// previous filters to the new ones, so head movement never clicks. A fitted
// stage EQ (also in ssap3_hrir_data.h) then flattens the stage's timbre and
// restores the bass the short measurements lose, alike for both ears.
//
// The classic renderer (engine 2.5's parametric model) is kept as a choice;
// the shared record selects one, and a change crossfades over one block.
//
// Centred bass (engine 2.8.0): below a crossover (60-160 Hz, fourth-order
// Linkwitz-Riley, whose low and high halves sum to an all-pass), both ears
// get the same signal: the mid of the direct path, without the room. Bass
// carries almost no direction cue, so this keeps the kick and 808 centred and
// dry without changing the stage above the crossover. The direct path's own
// bass is used (not the input), so level and timing match at the crossover
// by construction. A switch fades over 25 ms.
//
// Level match (engine 2.8.0, for the app's blind listening test): the engine
// measures, on the music being played, the K-weighted loudness (ITU-R
// BS.1770 weighting, gated against silence) of Off and of every renderer with
// and without centred bass, all in parallel, and attenuates whichever is
// playing to the quietest. It only ever turns down, so it cannot clip.
//
// Match loudness (engine 2.9.0, flag bit 1): the spatial output is about
// 6 dB quieter than the input at the default stage, and quieter sounds
// thinner and less punchy. The engine measures the K-weighted loudness of
// the input and of the rendered stage over about 3 s, and scales the
// rendered stage by the ratio (-6 to +12 dB, gliding). A stereo-linked peak
// limiter (instant attack, 80 ms release) then catches the peaks that would
// otherwise clip. Its ceiling is -0.3 dBFS from engine 2.10.0 (-1 dBFS in
// 2.9.0), close to the peaks of a loud master, which Off plays as they are;
// on such a master it is busy about half as often. Off is still bit-exact.
//
// Voice focus (engine 2.9.0, flag bit 2, measured renderer): a centred
// voice played through two virtual speakers reaches each ear twice, about
// a quarter of a millisecond apart, which notches the presence region
// (first notch near 2 kHz). The engine estimates how much of the mix is
// common to both channels (their correlation above 700 Hz over 30 ms) and
// plays that part of the mid, above a fourth-order 700 Hz split, from a
// third virtual speaker straight ahead. That speaker is level-matched to
// the pair and has its own fitted correction (kCentreEq), so it has the
// pair's tone without the comb; the rest stays on the pair. Hard-panned or
// uncorrelated sound is left where it is.
//
// Match tone (engine 2.10.0, flag bit 3, measured renderer): at low
// frequency both ears hear the two virtual speakers almost in phase, so a
// centred sound (L = R: kick, bass, vocals) adds as amplitudes and comes out
// 3 dB louder than wide or one-sided sound, which adds as powers. The stage
// EQ is fitted to the power sum, so the stage's bass was 3 dB heavy on
// centred material compared with Off. The engine measures the share of the
// bass that both pair channels carry, s = 2<LR> / (<LL> + <RR>) below the
// corner over 100 ms, and applies that much of a -3.01 dB low shelf to the
// pair's mid: the low-frequency mid gain is 1 / sqrt(1 + s), which is exact
// for any mix of centred and uncorrelated bass. The corner (about 440 Hz at
// +-30 degrees) follows the speakers' lateral angle, from shelf fits to the
// measured responses (tools/dev/EngineLab/MidModel). Both pair channels get
// the same correction, so the side and the classic renderer are unchanged.
//
// Keep Off's bass (engine 2.11.0, flag bit 4, either renderer): a virtual
// speaker pair sends each channel to both ears, and at low frequency the two
// paths are nearly equal, so the stage's bass reaches the ears almost
// identical (interaural coherence near 1 below 125 Hz, against about 0.1 for
// plain headphone stereo) and the stereo difference of the bass is lost.
// Below a 250 Hz fourth-order Linkwitz-Riley split the output is the input's
// own bass, as Off plays it; above it, the stage. The halves sum to an
// all-pass, so the bass is delayed by the split's all-pass only (about
// 1.9 ms at 60 Hz, against 7.5 ms for the stage with centred bass), and
// centred bass is not applied. The make-up gain then scales only the stage's
// part and is measured on it (input and stage above the split), so the
// input's bass keeps exactly its level. Without the make-up (match loudness
// off, or a level-matched test) the stage is about 6 dB quieter than the
// input, so the switch is ignored. Chosen offline on the real engine
// (tools/dev/EngineLab PunchLab keepbass): at +-30 degrees centred tones
// stay within 0.3 dB and one-sided tones within 0.8 dB across the split.

// Also passed on the command line; repeated so every build of this file is safe
// from the windows.h min/max macros.
#ifndef NOMINMAX
#define NOMINMAX
#endif
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#include <xmmintrin.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <initializer_list>
#include <new>

#include "ssap3_hrir_data.h"
#include "ssap3_shared_state.h"
#include "vst2_abi.h"

namespace
{
namespace hrir = ssap3::hrir;

constexpr double kPiDouble = 3.14159265358979323846;
constexpr float kPi = 3.14159265358979323846f;
constexpr float kDegreesToRadians = kPi / 180.0f;
constexpr float kRadiansToDegrees = 180.0f / kPi;
constexpr int kDelayBufferSize = 32768; // power of two
constexpr int kDelayMask = kDelayBufferSize - 1;
constexpr float kMaxDelaySamples = static_cast<float>(kDelayBufferSize - 3);
constexpr int kRoomLineCount = 4;
constexpr std::uint64_t kStaleAfterMilliseconds = 750;
constexpr float kMixRampSeconds = 0.025f;
// The app's estimator already smooths; this only removes the ~50 Hz update
// staircase between audio blocks.
constexpr float kLiveOrientationTau = 0.02f;
constexpr float kReturnToCentreTau = 0.8f;
constexpr wchar_t kStateFileRelativePath[] = L"\\SSAP3\\Runtime\\head-pose.bin";
constexpr wchar_t kStatePathOverrideVariable[] = L"SSAP3_SPATIAL_STATE_PATH";

// HRIR renderer limits. 512 device-rate taps hold the whole 96-tap (2.2 ms)
// measurement up to 235 kHz; above that the tail is faded out.
constexpr int kMaxDeviceTaps = 512;
constexpr int kKernelPhases = 128;        // resampling kernel table resolution (linearly interpolated)
constexpr int kKernelZeroCrossings = 16;  // per side, at the source rate
constexpr int kMaxKernelHalfWidth = 48;   // source samples; bounds the kernel when downsampling
constexpr int kKernelTableSize = 2 * kMaxKernelHalfWidth * kKernelPhases + 2;
constexpr int kMaxDirectionWeights = 4;   // two azimuths on each of two elevation rings
constexpr float kMaxSampleRate = 384000.0f;
// Filters are rebuilt (and crossfaded) when a speaker's head-relative
// direction moves further than this from the one they were built for.
constexpr float kDirectionEpsilonDegrees = 0.02f;
// Direct-path level of the measured renderer. With the diffuse-field
// unit-power table and the stage timbre correction, the default +-30 degree
// stage at 48 kHz has a coherent (mono) near+far ear gain of at most 2.41 below
// 1 kHz (2.62 at 15 kHz). 0.35 brings that to 0.84, the classic renderer's
// 0.82, so clipping headroom for centred bass is unchanged.
constexpr float kHrirTrim = 0.35f;
// Direct-path level of the classic (parametric) renderer, as in engine 2.5.
constexpr float kClassicTrim = 0.65f;
constexpr int kMaxStageEq = 8;
static_assert(hrir::kStageEqCount <= kMaxStageEq, "Too many stage EQ biquads.");
constexpr int kMaxCentreEq = 4;
static_assert(hrir::kCentreEqCount <= kMaxCentreEq, "Too many centre EQ biquads.");
// Centred bass: crossover used until the record asks for another one.
constexpr float kDefaultBassCrossover = 120.0f;
// Level match: loudness is averaged over about this long (a running mean
// until then), on blocks whose input is above the silence gate.
constexpr double kLevelMatchSeconds = 3.0;
constexpr double kLevelMatchGate = 1.0e-8; // K-weighted mean square, about -80 dB
constexpr float kLevelGainTau = 0.03f;
constexpr int kLevelVariants = 5; // Off, measured, measured + centred bass, classic, classic + centred bass
constexpr int kRendererCount = 2;
// Match loudness: averaging window, gain range and glide; the limiter.
constexpr double kMakeupSeconds = 3.0;
constexpr double kMakeupMinGain = 0.5; // -6 dB
constexpr double kMakeupMaxGain = 4.0; // +12 dB
constexpr double kMakeupGainTau = 0.15;
constexpr float kLimiterCeiling = 0.966f; // -0.3 dBFS (engine 2.9.0: 0.891, -1 dBFS)
constexpr float kLimiterReleaseSeconds = 0.08f;
// Match tone: the centred-bass shelf, its corner by lateral angle, and how
// the share of centred bass is measured.
constexpr double kMatchToneShelfDb = -3.0102999566398120; // a gain of exactly 1 / sqrt(2)
constexpr double kMatchToneShelfQ = 0.65;
// (1 - 1 / sqrt(2))^-1: scales 1 - 1 / sqrt(1 + s) to the share of the shelf applied.
constexpr double kMatchToneScale = 3.4142135623730950;
constexpr double kMatchToneSeconds = 0.1;
// Fitted shelf corners (Hz) at lateral angles of 10, 20, ... 90 degrees
// (MidModel on ssap3_hrir_data.h, elevation 0; Q 0.55-0.70, 0.09-0.18 dB rms).
constexpr std::array<double, 9> kMatchToneCorners{1554.0, 755.0, 436.0, 336.0, 275.0, 245.0, 218.0, 206.0, 212.0};
constexpr float kMatchToneStageEpsilon = 0.01f; // degrees; a smaller stage move keeps the filters
// Keep Off's bass: the split between the input's own bass and the stage.
constexpr double kKeepBassSplit = 250.0;
// Voice focus: band, similarity averaging, and the centre level range.
constexpr double kVoiceFocusCrossover = 700.0;
constexpr double kVoiceFocusSeconds = 0.03;
constexpr float kMinCentreGain = 0.25f;
constexpr float kMaxCentreGain = 4.0f;
// Filter sets per bank: the left and right virtual speakers and the centre one.
constexpr int kFilterSpeakers = 3;
constexpr int kCentreSpeaker = 2;

// Compile-time checks of the generated table: the lookup below relies on
// these properties, so a malformed table fails the build instead of reading
// out of bounds.
static_assert(hrir::kTaps > 0 && hrir::kTaps <= 2 * kMaxKernelHalfWidth, "Unexpected HRIR length.");
static_assert(hrir::kRingCount >= 2 && hrir::kEntryCount > 0, "The HRIR table needs at least two rings.");
static_assert([]() constexpr
{
    if (hrir::kRingStart[0] != 0 || hrir::kRingStart[hrir::kRingCount] != hrir::kEntryCount)
    {
        return false;
    }

    for (int ring = 0; ring < hrir::kRingCount; ++ring)
    {
        const int begin = hrir::kRingStart[ring];
        const int end = hrir::kRingStart[ring + 1];
        // Rings start on the median plane (0). They end at 180, or just short
        // of it when the spacing does not divide 180 (the 50-degree ring ends
        // at 176); the lookup bridges that gap with the mirror image.
        if (end <= begin || hrir::kAzimuth[begin] != 0 ||
            (end - begin > 1 && (hrir::kAzimuth[end - 1] <= 90 || hrir::kAzimuth[end - 1] > 180)) ||
            (ring > 0 && hrir::kRingElevation[ring] <= hrir::kRingElevation[ring - 1]))
        {
            return false;
        }

        for (int entry = begin + 1; entry < end; ++entry)
        {
            if (hrir::kAzimuth[entry] <= hrir::kAzimuth[entry - 1])
            {
                return false;
            }
        }
    }

    return true;
}(), "The HRIR table must list rings by rising elevation, each from azimuth 0 to (at most) 180.");

// Onsets are stored relative to the earliest one, which only removes a
// common delay.
constexpr int kCommonOnset = []() constexpr
{
    int minimum = 255;
    for (int entry = 0; entry < hrir::kEntryCount; ++entry)
    {
        minimum = std::min({minimum, static_cast<int>(hrir::kOnset[entry][0]), static_cast<int>(hrir::kOnset[entry][1])});
    }
    return minimum;
}();
constexpr int kMaxRelativeOnset = []() constexpr
{
    int maximum = 0;
    for (int entry = 0; entry < hrir::kEntryCount; ++entry)
    {
        maximum = std::max({maximum, static_cast<int>(hrir::kOnset[entry][0]), static_cast<int>(hrir::kOnset[entry][1])});
    }
    return maximum - kCommonOnset;
}();
constexpr float kMaxOnsetDelaySamples =
    static_cast<float>(kMaxRelativeOnset) * (kMaxSampleRate / static_cast<float>(hrir::kSourceRate)) + 1.0f;
static_assert(static_cast<int>(kMaxOnsetDelaySamples) + kMaxDeviceTaps + 2 < kDelayBufferSize,
    "The longest HRIR window must fit in the input history.");

using DelayLine = std::array<float, kDelayBufferSize>;

// One ear's filter for one speaker at the device rate.
struct EarFilter
{
    // Coefficients in reverse order, so the convolution is a forward dot
    // product over the input window from oldest to newest sample.
    std::array<float, kMaxDeviceTaps> reversed{};
    int length = 0;
    int wholeDelay = 0; // whole-sample part of the onset
};

using SpeakerFilters = std::array<EarFilter, 2>; // [ear]: 0 = left, 1 = right
using FilterBank = std::array<SpeakerFilters, kFilterSpeakers>; // [speaker]: 0 = left input, 1 = right input, 2 = centre (voice focus)

// Head-relative direction in degrees: azimuth positive to the listener's
// right, elevation positive up.
struct Direction
{
    float azimuth = 0.0f;
    float elevation = 0.0f;
};

using SpeakerDirections = std::array<Direction, kFilterSpeakers>; // same order as FilterBank

struct DirectionWeights
{
    std::array<int, kMaxDirectionWeights> entry{};
    std::array<float, kMaxDirectionWeights> weight{};
    // KEMAR is measured on the right half. A measurement used for a point on
    // the left is its mirror image: the same entry with the ears swapped.
    std::array<bool, kMaxDirectionWeights> swapEars{};
    int count = 0;
};

struct Quaternion
{
    float w = 1.0f;
    float x = 0.0f;
    float y = 0.0f;
    float z = 0.0f;
};

struct Vector3
{
    float x = 0.0f;
    float y = 0.0f;
    float z = 0.0f;
};

// Classic renderer: per-speaker parametric cues, interpolated per sample.
struct RenderParameters
{
    float gainLeft = 0.0f;
    float gainRight = 0.0f;
    float delayLeft = 0.0f;
    float delayRight = 0.0f;
    float alphaLeft = 1.0f;
    float alphaRight = 1.0f;
};

// Stage timbre correction biquad, normalised so a0 = 1.
struct Biquad
{
    double b0 = 1.0;
    double b1 = 0.0;
    double b2 = 0.0;
    double a1 = 0.0;
    double a2 = 0.0;
};

struct StageSettings
{
    float speakerAzimuth = 30.0f;
    float speakerDistance = 1.0f;
    float speakerElevation = 0.0f;
    float roomMix = 1.0f;
    float intensity = 1.0f;
};

struct ValidatedState
{
    ssap3::SpatialMode mode = ssap3::SpatialMode::Off;
    ssap3::Renderer renderer = ssap3::Renderer::Measured;
    bool trackedPoseUsable = false;
    Quaternion orientation{};
    StageSettings stage{};
    float bassCrossover = 0.0f; // 0 = bass not centred
    bool levelMatch = false;
    bool matchLoudness = false; // engine 2.9.0
    bool voiceFocus = false;    // engine 2.9.0
    bool matchTone = false;     // engine 2.10.0
    bool keepBass = false;      // engine 2.11.0
};

using BiquadState = std::array<double, 2>; // transposed direct form II: z1, z2

// One biquad step, transposed direct form II in double precision (the
// crossover and the loudness high-pass sit far below the sample rate).
double RunBiquad(const Biquad& filter, BiquadState& z, double input)
{
    const double output = filter.b0 * input + z[0];
    z[0] = filter.b1 * input - filter.a1 * output + z[1];
    z[1] = filter.b2 * input - filter.a2 * output;
    return output;
}

// Two identical sections in series (a Linkwitz-Riley half from a Butterworth biquad).
double RunTwice(const Biquad& filter, std::array<BiquadState, 2>& z, double input)
{
    return RunBiquad(filter, z[1], RunBiquad(filter, z[0], input));
}

enum class BiquadKind
{
    LowPass,
    HighPass,
    HighShelf,
    LowShelf,
};

// RBJ audio-EQ-cookbook designs, normalised so a0 = 1. The frequency is
// clamped below 0.45 x the rate so that low device rates stay stable.
Biquad DesignBiquad(BiquadKind kind, double frequency, double q, double gainDb, double rate)
{
    const double w0 = 2.0 * kPiDouble * std::clamp(frequency, 1.0, 0.45 * rate) / rate;
    const double cosine = std::cos(w0);
    const double alpha = std::sin(w0) / (2.0 * q);
    double b0 = 1.0;
    double b1 = 0.0;
    double b2 = 0.0;
    double a0 = 1.0;
    double a1 = 0.0;
    double a2 = 0.0;
    switch (kind)
    {
    case BiquadKind::LowPass:
        b0 = (1.0 - cosine) / 2.0;
        b1 = 1.0 - cosine;
        b2 = (1.0 - cosine) / 2.0;
        a0 = 1.0 + alpha;
        a1 = -2.0 * cosine;
        a2 = 1.0 - alpha;
        break;
    case BiquadKind::HighPass:
        b0 = (1.0 + cosine) / 2.0;
        b1 = -(1.0 + cosine);
        b2 = (1.0 + cosine) / 2.0;
        a0 = 1.0 + alpha;
        a1 = -2.0 * cosine;
        a2 = 1.0 - alpha;
        break;
    case BiquadKind::HighShelf:
    {
        const double a = std::pow(10.0, gainDb / 40.0);
        const double root = 2.0 * std::sqrt(a) * alpha;
        b0 = a * ((a + 1.0) + (a - 1.0) * cosine + root);
        b1 = -2.0 * a * ((a - 1.0) + (a + 1.0) * cosine);
        b2 = a * ((a + 1.0) + (a - 1.0) * cosine - root);
        a0 = (a + 1.0) - (a - 1.0) * cosine + root;
        a1 = 2.0 * ((a - 1.0) - (a + 1.0) * cosine);
        a2 = (a + 1.0) - (a - 1.0) * cosine - root;
        break;
    }
    case BiquadKind::LowShelf:
    {
        const double a = std::pow(10.0, gainDb / 40.0);
        const double root = 2.0 * std::sqrt(a) * alpha;
        b0 = a * ((a + 1.0) - (a - 1.0) * cosine + root);
        b1 = 2.0 * a * ((a - 1.0) - (a + 1.0) * cosine);
        b2 = a * ((a + 1.0) - (a - 1.0) * cosine - root);
        a0 = (a + 1.0) + (a - 1.0) * cosine + root;
        a1 = -2.0 * ((a - 1.0) + (a + 1.0) * cosine);
        a2 = (a + 1.0) + (a - 1.0) * cosine - root;
        break;
    }
    }

    Biquad biquad{};
    biquad.b0 = b0 / a0;
    biquad.b1 = b1 / a0;
    biquad.b2 = b2 / a0;
    biquad.a1 = a1 / a0;
    biquad.a2 = a2 / a0;
    return biquad;
}

// Flush denormals for the duration of one render call and restore the host's
// floating-point control state afterwards, so other effects in the same
// audio thread are unaffected.
class ScopedNoDenormals final
{
public:
    ScopedNoDenormals() : saved_(_mm_getcsr())
    {
        _mm_setcsr(saved_ | 0x8040u); // FTZ | DAZ
    }

    ~ScopedNoDenormals()
    {
        _mm_setcsr(saved_);
    }

    ScopedNoDenormals(const ScopedNoDenormals&) = delete;
    ScopedNoDenormals& operator=(const ScopedNoDenormals&) = delete;

private:
    unsigned int saved_;
};

bool IsFinite(float value)
{
    return std::isfinite(value);
}

bool InRange(float value, float minimum, float maximum)
{
    return IsFinite(value) && value >= minimum && value <= maximum;
}

Quaternion Normalize(const Quaternion& q)
{
    const float norm = std::sqrt(q.w * q.w + q.x * q.x + q.y * q.y + q.z * q.z);
    if (!IsFinite(norm) || norm < 1.0e-6f)
    {
        return Quaternion{};
    }

    return Quaternion{q.w / norm, q.x / norm, q.y / norm, q.z / norm};
}

Quaternion Slerp(const Quaternion& from, Quaternion to, float t)
{
    float dot = from.w * to.w + from.x * to.x + from.y * to.y + from.z * to.z;
    if (dot < 0.0f)
    {
        dot = -dot;
        to = Quaternion{-to.w, -to.x, -to.y, -to.z};
    }

    if (dot > 0.9995f)
    {
        return Normalize(Quaternion{
            from.w + (to.w - from.w) * t,
            from.x + (to.x - from.x) * t,
            from.y + (to.y - from.y) * t,
            from.z + (to.z - from.z) * t});
    }

    const float theta = std::acos(std::clamp(dot, -1.0f, 1.0f));
    const float sinTheta = std::sin(theta);
    const float a = std::sin((1.0f - t) * theta) / sinTheta;
    const float b = std::sin(t * theta) / sinTheta;
    return Normalize(Quaternion{
        a * from.w + b * to.w,
        a * from.x + b * to.x,
        a * from.y + b * to.y,
        a * from.z + b * to.z});
}

// Rotates v by the inverse of the unit quaternion q (world -> head frame).
Vector3 RotateByInverse(const Quaternion& q, const Vector3& v)
{
    // v' = conj(q) * v * q, expanded for a unit quaternion.
    const float qx = -q.x;
    const float qy = -q.y;
    const float qz = -q.z;
    const float qw = q.w;
    const float tx = 2.0f * (qy * v.z - qz * v.y);
    const float ty = 2.0f * (qz * v.x - qx * v.z);
    const float tz = 2.0f * (qx * v.y - qy * v.x);
    return Vector3{
        v.x + qw * tx + (qy * tz - qz * ty),
        v.y + qw * ty + (qz * tx - qx * tz),
        v.z + qw * tz + (qx * ty - qy * tx)};
}

// World direction of a speaker. Azimuth is positive to the listener's right.
Vector3 SpeakerDirection(float azimuthDegrees, float elevationDegrees)
{
    const float azimuth = azimuthDegrees * kDegreesToRadians;
    const float elevation = elevationDegrees * kDegreesToRadians;
    return Vector3{
        std::sin(azimuth) * std::cos(elevation),
        std::cos(azimuth) * std::cos(elevation),
        std::sin(elevation)};
}

void AddWeight(DirectionWeights& weights, int entry, float weight, bool swapEars)
{
    if (weight > 0.0f && weights.count < kMaxDirectionWeights)
    {
        weights.entry[weights.count] = entry;
        weights.weight[weights.count] = weight;
        weights.swapEars[weights.count] = swapEars;
        ++weights.count;
    }
}

// Linear interpolation between the two measured azimuths around `azimuth`
// (0-180 degrees, folded onto the measured half) on one elevation ring.
// `mirrored` says the point is really on the left.
void AddRing(DirectionWeights& weights, int ring, float azimuth, bool mirrored, float ringWeight)
{
    if (!(ringWeight > 0.0f))
    {
        return;
    }

    const int begin = hrir::kRingStart[ring];
    const int end = hrir::kRingStart[ring + 1];
    if (end - begin == 1)
    {
        // The zenith is a single measurement.
        AddWeight(weights, begin, ringWeight, mirrored);
        return;
    }

    const float last = static_cast<float>(hrir::kAzimuth[end - 1]);
    if (azimuth > last)
    {
        // Between the ring's last measurement (for example 176) and its
        // mirror image across 180 (184). At 180 both count half, so the
        // blend is the same from either side and there is no seam behind.
        const float fraction = std::clamp((azimuth - last) / (360.0f - 2.0f * last), 0.0f, 0.5f);
        AddWeight(weights, end - 1, ringWeight * (1.0f - fraction), mirrored);
        AddWeight(weights, end - 1, ringWeight * fraction, !mirrored);
        return;
    }

    int lower = begin;
    while (lower + 2 < end && static_cast<float>(hrir::kAzimuth[lower + 1]) <= azimuth)
    {
        ++lower;
    }

    const float from = static_cast<float>(hrir::kAzimuth[lower]);
    const float to = static_cast<float>(hrir::kAzimuth[lower + 1]);
    const float fraction = std::clamp((azimuth - from) / (to - from), 0.0f, 1.0f);
    AddWeight(weights, lower, ringWeight * (1.0f - fraction), mirrored);
    AddWeight(weights, lower + 1, ringWeight * fraction, mirrored);
}

// Bilinear weights over the measured grid (elevation rings, then azimuth).
// Elevations below the lowest measured ring (-40 degrees) use that ring.
DirectionWeights MeasuredDirectionWeights(const Direction& direction)
{
    DirectionWeights weights{};
    float azimuth = IsFinite(direction.azimuth) ? std::fmod(direction.azimuth, 360.0f) : 0.0f;
    if (azimuth > 180.0f)
    {
        azimuth -= 360.0f;
    }
    else if (azimuth <= -180.0f)
    {
        azimuth += 360.0f;
    }

    // Fold the left half onto the measured right half. The measured median
    // plane is identical for both ears, so the mirror image meets the
    // measured half without a seam at 0 and 180 degrees.
    const bool mirrored = azimuth < 0.0f;
    azimuth = std::min(std::abs(azimuth), 180.0f);

    const float lowest = static_cast<float>(hrir::kRingElevation[0]);
    const float highest = static_cast<float>(hrir::kRingElevation[hrir::kRingCount - 1]);
    const float elevation = std::clamp(IsFinite(direction.elevation) ? direction.elevation : 0.0f, lowest, highest);
    int lower = 0;
    while (lower + 2 < hrir::kRingCount && static_cast<float>(hrir::kRingElevation[lower + 1]) <= elevation)
    {
        ++lower;
    }

    const float from = static_cast<float>(hrir::kRingElevation[lower]);
    const float to = static_cast<float>(hrir::kRingElevation[lower + 1]);
    const float fraction = std::clamp((elevation - from) / (to - from), 0.0f, 1.0f);
    AddRing(weights, lower, azimuth, mirrored, 1.0f - fraction);
    AddRing(weights, lower + 1, azimuth, mirrored, fraction);
    return weights;
}

// SSE dot product (always available on x64), unaligned loads.
float Dot(const float* coefficients, const float* samples, int count)
{
    __m128 sum0 = _mm_setzero_ps();
    __m128 sum1 = _mm_setzero_ps();
    int index = 0;
    for (; index + 8 <= count; index += 8)
    {
        sum0 = _mm_add_ps(sum0, _mm_mul_ps(_mm_loadu_ps(coefficients + index), _mm_loadu_ps(samples + index)));
        sum1 = _mm_add_ps(sum1, _mm_mul_ps(_mm_loadu_ps(coefficients + index + 4), _mm_loadu_ps(samples + index + 4)));
    }

    float lanes[4] = {};
    _mm_storeu_ps(lanes, _mm_add_ps(sum0, sum1));
    float total = (lanes[0] + lanes[1]) + (lanes[2] + lanes[3]);
    for (; index < count; ++index)
    {
        total += coefficients[index] * samples[index];
    }

    return total;
}

bool Ssap3ValidateState(const ssap3::SharedStateV2& snapshot, ValidatedState& result)
{
    result = ValidatedState{};
    if (snapshot.magic != ssap3::kSharedStateMagic ||
        snapshot.version != ssap3::kSharedStateVersion ||
        snapshot.mode < static_cast<std::int32_t>(ssap3::SpatialMode::Off) ||
        snapshot.mode > static_cast<std::int32_t>(ssap3::SpatialMode::Tracked) ||
        (snapshot.renderer != static_cast<std::int32_t>(ssap3::Renderer::Measured) &&
         snapshot.renderer != static_cast<std::int32_t>(ssap3::Renderer::Classic)))
    {
        return false;
    }

    if (!InRange(snapshot.speakerAzimuthDegrees, ssap3::kMinSpeakerAzimuth, ssap3::kMaxSpeakerAzimuth) ||
        !InRange(snapshot.speakerDistanceMeters, ssap3::kMinSpeakerDistance, ssap3::kMaxSpeakerDistance) ||
        !InRange(snapshot.speakerElevationDegrees, ssap3::kMinSpeakerElevation, ssap3::kMaxSpeakerElevation) ||
        !InRange(snapshot.roomMix, 0.0f, 1.0f) ||
        !InRange(snapshot.intensity, 0.0f, 1.0f) ||
        !(snapshot.bassCrossoverHz == 0.0f ||
          InRange(snapshot.bassCrossoverHz, ssap3::kMinBassCrossover, ssap3::kMaxBassCrossover)) ||
        (snapshot.flags & ~ssap3::kKnownStateFlags) != 0)
    {
        return false;
    }

    result.mode = static_cast<ssap3::SpatialMode>(snapshot.mode);
    result.renderer = static_cast<ssap3::Renderer>(snapshot.renderer);
    result.bassCrossover = snapshot.bassCrossoverHz;
    result.levelMatch = (snapshot.flags & ssap3::kStateFlagLevelMatch) != 0;
    result.matchLoudness = (snapshot.flags & ssap3::kStateFlagMatchLoudness) != 0;
    result.voiceFocus = (snapshot.flags & ssap3::kStateFlagVoiceFocus) != 0;
    result.matchTone = (snapshot.flags & ssap3::kStateFlagMatchTone) != 0;
    result.keepBass = (snapshot.flags & ssap3::kStateFlagKeepBass) != 0;
    result.stage.speakerAzimuth = snapshot.speakerAzimuthDegrees;
    result.stage.speakerDistance = snapshot.speakerDistanceMeters;
    result.stage.speakerElevation = snapshot.speakerElevationDegrees;
    result.stage.roomMix = snapshot.roomMix;
    result.stage.intensity = snapshot.intensity;

    // Live, Holding and Lost poses are all produced by the app's estimator
    // (Holding freezes the pose, Lost glides it back to centre), so the engine
    // follows them. "None" means there is no usable pose.
    if (result.mode != ssap3::SpatialMode::Tracked ||
        snapshot.trackingState < static_cast<std::int32_t>(ssap3::TrackingState::Live) ||
        snapshot.trackingState > static_cast<std::int32_t>(ssap3::TrackingState::Lost))
    {
        return true;
    }

    const Quaternion raw{
        snapshot.orientation[0],
        snapshot.orientation[1],
        snapshot.orientation[2],
        snapshot.orientation[3]};
    if (!IsFinite(raw.w) || !IsFinite(raw.x) || !IsFinite(raw.y) || !IsFinite(raw.z))
    {
        return true;
    }

    const float normSquared = raw.w * raw.w + raw.x * raw.x + raw.y * raw.y + raw.z * raw.z;
    if (!(normSquared > 0.81f && normSquared < 1.21f))
    {
        return true;
    }

    const std::uint64_t now = GetTickCount64();
    if (snapshot.writerTickMs == 0 ||
        snapshot.writerTickMs > now ||
        now - snapshot.writerTickMs > kStaleAfterMilliseconds)
    {
        return true;
    }

    result.orientation = Normalize(raw);
    result.trackedPoseUsable = true;
    return true;
}

class Spatializer final
{
public:
    Spatializer()
    {
        std::memset(&effect_, 0, sizeof(effect_));
        effect_.magic = kEffectMagic;
        effect_.dispatcher = Dispatch;
        effect_.process = ProcessReplacing;
        effect_.setParameter = SetParameter;
        effect_.getParameter = GetParameter;
        effect_.numPrograms = 1;
        effect_.numParams = 0;
        effect_.numInputs = 2;
        effect_.numOutputs = 2;
        effect_.flags = kEffectCanReplacing;
        effect_.initialDelay = 0;
        effect_.ioRatio = 1.0f;
        effect_.object = this;
        effect_.uniqueId = kSsap3UniqueId;
        effect_.version = 0x00020B00;
        effect_.processReplacing = ProcessReplacing;
        ResetDsp();
    }

    ~Spatializer()
    {
        CloseState();
    }

    Spatializer(const Spatializer&) = delete;
    Spatializer& operator=(const Spatializer&) = delete;

    AEffect* Effect()
    {
        return &effect_;
    }

private:
    static Spatializer* From(AEffect* effect)
    {
        return static_cast<Spatializer*>(effect->object);
    }

    static std::intptr_t Dispatch(
        AEffect* effect,
        std::int32_t opcode,
        std::int32_t,
        std::intptr_t dispatcherValue,
        void* pointer,
        float option)
    {
        auto* self = From(effect);
        switch (opcode)
        {
        case effOpen:
            self->OpenState();
            return 1;
        case effClose:
            delete self;
            return 1;
        case effSetSampleRate:
            if (IsFinite(option))
            {
                self->sampleRate_ = std::clamp(option, 8000.0f, 384000.0f);
            }
            self->ResetDsp();
            return 1;
        case effSetBlockSize:
            return 1;
        case effMainsChanged:
            if (dispatcherValue != 0)
            {
                self->OpenState();
                self->ResetDsp();
            }
            return 1;
        case effStartProcess:
            self->OpenState();
            return 1;
        case effStopProcess:
            return 1;
        case effGetEffectName:
            CopyText(pointer, "SSAP3 Spatial Engine", 64);
            return 1;
        case effGetProductString:
            CopyText(pointer, "SSAP3 Head-Tracked Soundstage", 64);
            return 1;
        case effGetVendorString:
            CopyText(pointer, "SSAP3 contributors", 64);
            return 1;
        case effGetVendorVersion:
            return 21000;
        case effCanDo:
            if (pointer == nullptr)
            {
                return 0;
            }
            return std::strcmp(static_cast<const char*>(pointer), "plugAsChannelInsert") == 0 ||
                    std::strcmp(static_cast<const char*>(pointer), "plugAsSend") == 0
                ? 1
                : 0;
        case effGetVstVersion:
            return 2400;
        default:
            return 0;
        }
    }

    static void CopyText(void* destination, const char* value, std::size_t capacity)
    {
        if (destination == nullptr || capacity == 0)
        {
            return;
        }

        strncpy_s(static_cast<char*>(destination), capacity, value, _TRUNCATE);
    }

    static void SetParameter(AEffect*, std::int32_t, float)
    {
    }

    static float GetParameter(AEffect*, std::int32_t)
    {
        return 0.0f;
    }

    static void ProcessReplacing(
        AEffect* effect,
        float** inputs,
        float** outputs,
        std::int32_t frameCount)
    {
        From(effect)->Process(inputs, outputs, frameCount);
    }

    void Process(float** inputs, float** outputs, std::int32_t frameCount)
    {
        if (inputs == nullptr || outputs == nullptr ||
            inputs[0] == nullptr || inputs[1] == nullptr ||
            outputs[0] == nullptr || outputs[1] == nullptr ||
            frameCount <= 0)
        {
            return;
        }

        const ScopedNoDenormals noDenormals;
        ValidatedState state{};
        ReadState(state);

        const bool active = state.mode != ssap3::SpatialMode::Off;
        const float targetMix = active ? state.stage.intensity : 0.0f;
        if (!state.levelMatch && levelMatchActive_)
        {
            ResetLevelMatch();
        }

        // In a level-matched listening test Off is never bypassed: every
        // variant keeps running so its loudness stays known.
        if (mix_ <= 0.0f && targetMix <= 0.0f && !state.levelMatch && levelGain_ == 1.0)
        {
            // Fully bypassed: bit-exact pass-through. The delay lines keep
            // running so that a later fade-in starts from recent audio.
            for (std::int32_t frame = 0; frame < frameCount; ++frame)
            {
                const float inputLeft = inputs[0][frame];
                const float inputRight = inputs[1][frame];
                const float cleanLeft = Sanitize(inputLeft);
                const float cleanRight = Sanitize(inputRight);
                delayLeft_[writeIndex_] = cleanLeft;
                delayRight_[writeIndex_] = cleanRight;
                // Voice focus starts from nothing extracted after a bypass.
                delaySideLeft_[writeIndex_] = cleanLeft;
                delaySideRight_[writeIndex_] = cleanRight;
                delayCentre_[writeIndex_] = 0.0f;
                outputs[0][frame] = inputLeft;
                outputs[1][frame] = inputRight;
                writeIndex_ = (writeIndex_ + 1) & kDelayMask;
            }
            wasBypassed_ = true;
            return;
        }

        if (wasBypassed_)
        {
            ResetRenderState();
            wasBypassed_ = false;
        }

        if (state.levelMatch && !levelMatchActive_)
        {
            ResetLevelMatch();
            levelMatchActive_ = true;
        }

        if (state.bassCrossover > 0.0f && state.bassCrossover != crossover_)
        {
            ConfigureCrossover(state.bassCrossover);
        }

        // Keep Off's bass needs the make-up gain (match loudness on, no
        // level-matched test): without it the stage plays about 6 dB below
        // the input, and the input's bass would stand that much above it.
        // While it is on, centred bass is not applied: the bass is the input's.
        const bool keepBass = state.keepBass && state.matchLoudness && !state.levelMatch;
        const float targetKeep = keepBass ? 1.0f : 0.0f;
        if (!keepPrimed_)
        {
            keepBlend_ = targetKeep;
            keepPrimed_ = true;
        }

        const float targetBass = state.bassCrossover > 0.0f && !keepBass ? 1.0f : 0.0f;
        if (!bassPrimed_)
        {
            bassBlend_ = targetBass;
            bassPrimed_ = true;
        }

        // Voice focus fades in and out like centred bass. After a bypass it
        // starts at its target: the mode fade-in covers that start.
        const float targetFocus = state.voiceFocus ? 1.0f : 0.0f;
        if (!focusPrimed_)
        {
            focusBlend_ = targetFocus;
            focusPrimed_ = true;
        }

        // Match tone fades the same way; its corner follows the stage.
        const float targetTone = state.matchTone ? 1.0f : 0.0f;
        if (!tonePrimed_)
        {
            toneBlend_ = targetTone;
            tonePrimed_ = true;
        }
        if (!(std::abs(state.stage.speakerAzimuth - toneAzimuth_) <= kMatchToneStageEpsilon) ||
            !(std::abs(state.stage.speakerElevation - toneElevation_) <= kMatchToneStageEpsilon))
        {
            ConfigureMatchTone(state.stage.speakerAzimuth, state.stage.speakerElevation);
        }

        // Match loudness is off during a level-matched listening test, which
        // compares the variants at equal loudness by itself.
        const bool makeup = state.matchLoudness && !state.levelMatch;
        if (!makeup && makeupSeconds_ > 0.0)
        {
            ResetMakeupMeasurement();
        }
        // The make-up is measured on what it scales: above the split while
        // the input's bass is kept, the full band otherwise. A change of
        // basis starts the measurement over (the gain itself glides on).
        if (makeup && keepBass != makeupHighBand_)
        {
            ResetMakeupMeasurement();
            makeupHighBand_ = keepBass;
        }
        const double makeupTarget = makeup ? makeupTarget_ : 1.0;
        const double makeupAlpha = 1.0 - std::exp(-1.0 / (kMakeupGainTau * static_cast<double>(sampleRate_)));
        const float limiterRelease = 1.0f - std::exp(-1.0f / (kLimiterReleaseSeconds * sampleRate_));
        std::array<double, 2> makeupBlock{}; // K-weighted energy: [0] input, [1] rendered stage

        // Level match: turn the playing variant down to the quietest one.
        double levelTarget = 1.0;
        if (state.levelMatch)
        {
            const int playing = targetMix <= 0.0f
                ? 0
                : 1 + (state.renderer == ssap3::Renderer::Classic ? 2 : 0) + (targetBass > 0.0f ? 1 : 0);
            double quietest = levelEnergy_[0];
            for (const double energy : levelEnergy_)
            {
                quietest = std::min(quietest, energy);
            }
            if (quietest > 0.0 && levelEnergy_[playing] > 0.0)
            {
                levelTarget = std::clamp(std::sqrt(quietest / levelEnergy_[playing]), 0.0, 1.0);
            }
        }
        // Double precision, so the glide back to exactly 1 (and to the
        // bit-exact bypass) cannot stall a few float steps short of it.
        const double levelAlpha = 1.0 - std::exp(-1.0 / (static_cast<double>(kLevelGainTau) * static_cast<double>(sampleRate_)));
        std::array<double, kLevelVariants> blockEnergy{};

        const float blockSeconds = static_cast<float>(frameCount) / sampleRate_;
        const Quaternion targetOrientation =
            state.trackedPoseUsable ? state.orientation : Quaternion{};
        const float tau = state.trackedPoseUsable ? kLiveOrientationTau : kReturnToCentreTau;
        orientation_ = Slerp(orientation_, targetOrientation, 1.0f - std::exp(-blockSeconds / tau));

        const auto& stage = state.stage;
        // The voice-focus speaker sits straight ahead at the stage's height.
        const SpeakerDirections directions{
            HeadRelativeDirection(-stage.speakerAzimuth, stage.speakerElevation),
            HeadRelativeDirection(stage.speakerAzimuth, stage.speakerElevation),
            HeadRelativeDirection(0.0f, stage.speakerElevation)};
        bool crossfade = false;
        if (!filtersPrimed_)
        {
            BuildFilters(directions, banks_[activeBank_]);
            centreGain_[activeBank_] = CentreGain(banks_[activeBank_]);
            filterDirections_ = directions;
            filtersPrimed_ = true;
        }
        else if (DirectionsChanged(directions))
        {
            // The new filters go into the other bank; this block fades from
            // the old bank's output to the new one's.
            activeBank_ ^= 1;
            BuildFilters(directions, banks_[activeBank_]);
            centreGain_[activeBank_] = CentreGain(banks_[activeBank_]);
            filterDirections_ = directions;
            crossfade = true;
        }

        // Classic renderer targets for this block (interpolated per sample).
        const RenderParameters leftTarget = CalculateParameters(directions[0].azimuth, directions[0].elevation);
        const RenderParameters rightTarget = CalculateParameters(directions[1].azimuth, directions[1].elevation);
        if (!parametersPrimed_)
        {
            leftParameters_ = leftTarget;
            rightParameters_ = rightTarget;
            parametersPrimed_ = true;
        }

        // Both renderers run every sample so that either can take over
        // without a cold start; a renderer change crossfades over one block.
        const ssap3::Renderer targetRenderer = state.renderer;
        if (!rendererPrimed_)
        {
            activeRenderer_ = targetRenderer;
            rendererPrimed_ = true;
        }
        const ssap3::Renderer fromRenderer = activeRenderer_;
        const bool rendererFade = fromRenderer != targetRenderer;

        const FilterBank& current = banks_[activeBank_];
        const FilterBank& previous = banks_[activeBank_ ^ 1];
        const float distanceGain = std::clamp(1.0f / stage.speakerDistance, 0.35f, 1.5f);
        const float earlyMix = 0.285f * stage.roomMix;
        const float lateMix = 0.16f * stage.roomMix;
        const float mixStep = 1.0f / std::max(1.0f, kMixRampSeconds * sampleRate_);
        const float inverseFrames = 1.0f / static_cast<float>(frameCount);

        for (std::int32_t frame = 0; frame < frameCount; ++frame)
        {
            const float inputLeft = inputs[0][frame];
            const float inputRight = inputs[1][frame];
            const float cleanLeft = Sanitize(inputLeft);
            const float cleanRight = Sanitize(inputRight);
            delayLeft_[writeIndex_] = cleanLeft;
            delayRight_[writeIndex_] = cleanRight;
            const float progress = static_cast<float>(frame + 1) * inverseFrames;

            // Voice focus: split off the common part above the crossover. With
            // the focus off the centre is exactly 0, so the speaker pair gets
            // the input unchanged.
            if (focusBlend_ < targetFocus)
            {
                focusBlend_ = std::min(targetFocus, focusBlend_ + mixStep);
            }
            else if (focusBlend_ > targetFocus)
            {
                focusBlend_ = std::max(targetFocus, focusBlend_ - mixStep);
            }
            const float centre = ExtractCentre(cleanLeft, cleanRight);
            delayCentre_[writeIndex_] = ApplyCentreEq(centre);
            const float pairLeft = cleanLeft - centre;
            const float pairRight = cleanRight - centre;

            // Match tone: the same cut on both pair channels changes only
            // their mid. With match tone off it is exactly 0.
            if (toneBlend_ < targetTone)
            {
                toneBlend_ = std::min(targetTone, toneBlend_ + mixStep);
            }
            else if (toneBlend_ > targetTone)
            {
                toneBlend_ = std::max(targetTone, toneBlend_ - mixStep);
            }
            const float toneCut = MatchToneCut(pairLeft, pairRight);
            delaySideLeft_[writeIndex_] = pairLeft - toneCut;
            delaySideRight_[writeIndex_] = pairRight - toneCut;

            // Measured renderer: HRIR convolution, then the stage timbre correction.
            std::array<float, 2> measured{};
            for (int ear = 0; ear < 2; ++ear)
            {
                float value = Convolve(delaySideLeft_, current[0][ear]) + Convolve(delaySideRight_, current[1][ear]) +
                    Convolve(delayCentre_, current[kCentreSpeaker][ear]) * centreGain_[activeBank_];
                if (crossfade)
                {
                    const float old = Convolve(delaySideLeft_, previous[0][ear]) + Convolve(delaySideRight_, previous[1][ear]) +
                        Convolve(delayCentre_, previous[kCentreSpeaker][ear]) * centreGain_[activeBank_ ^ 1];
                    value = old + (value - old) * progress;
                }
                measured[ear] = static_cast<float>(ApplyStageEq(static_cast<double>(value), ear)) * kHrirTrim;
            }

            // Classic renderer (engine 2.5): fractional ITD, level and head-shadow low-pass.
            const RenderParameters left = Lerp(leftParameters_, leftTarget, progress);
            const RenderParameters right = Lerp(rightParameters_, rightTarget, progress);
            const float leftToLeft = FilterContribution(
                ReadDelay(delayLeft_, left.delayLeft), leftLowPass_[0], left.alphaLeft);
            const float leftToRight = FilterContribution(
                ReadDelay(delayLeft_, left.delayRight), leftLowPass_[1], left.alphaRight);
            const float rightToLeft = FilterContribution(
                ReadDelay(delayRight_, right.delayLeft), rightLowPass_[0], right.alphaLeft);
            const float rightToRight = FilterContribution(
                ReadDelay(delayRight_, right.delayRight), rightLowPass_[1], right.alphaRight);
            const std::array<float, 2> classic{
                (leftToLeft * left.gainLeft + rightToLeft * right.gainLeft) * kClassicTrim,
                (leftToRight * left.gainRight + rightToRight * right.gainRight) * kClassicTrim};

            const auto early = CalculateEarlyReflections();
            const auto late = ProcessRoom(0.5f * (delayLeft_[writeIndex_] + delayRight_[writeIndex_]));
            const std::array<float, 2> room{
                early[0] * earlyMix + late[0] * lateMix,
                early[1] * earlyMix + late[1] * lateMix};

            // Each renderer's full output, and the same with centred bass:
            // above the crossover the full output, below it the mid of the
            // direct path (no room). Both always run, so switching either
            // the renderer or the bass never starts a filter cold.
            std::array<std::array<float, 2>, kRendererCount> plain{};
            std::array<std::array<float, 2>, kRendererCount> centred{};
            for (int renderer = 0; renderer < kRendererCount; ++renderer)
            {
                const std::array<float, 2>& direct = renderer == 0 ? measured : classic;
                const double bass = RunTwice(crossoverLow_, bassLowState_[renderer],
                    0.5 * (static_cast<double>(direct[0]) + static_cast<double>(direct[1])) * distanceGain);
                for (int ear = 0; ear < 2; ++ear)
                {
                    plain[renderer][ear] = direct[ear] * distanceGain + room[ear];
                    centred[renderer][ear] = static_cast<float>(
                        RunTwice(crossoverHigh_, bassHighState_[renderer][ear], plain[renderer][ear]) + bass);
                }
            }

            if (bassBlend_ < targetBass)
            {
                bassBlend_ = std::min(targetBass, bassBlend_ + mixStep);
            }
            else if (bassBlend_ > targetBass)
            {
                bassBlend_ = std::max(targetBass, bassBlend_ - mixStep);
            }

            const auto wetFor = [&plain, &centred, this](ssap3::Renderer renderer, int ear)
            {
                const int index = renderer == ssap3::Renderer::Classic ? 1 : 0;
                return plain[index][ear] + (centred[index][ear] - plain[index][ear]) * bassBlend_;
            };
            float wetLeft = wetFor(targetRenderer, 0);
            float wetRight = wetFor(targetRenderer, 1);
            if (rendererFade)
            {
                const float fromLeft = wetFor(fromRenderer, 0);
                const float fromRight = wetFor(fromRenderer, 1);
                wetLeft = fromLeft + (wetLeft - fromLeft) * progress;
                wetRight = fromRight + (wetRight - fromRight) * progress;
            }

            if (mix_ < targetMix)
            {
                mix_ = std::min(targetMix, mix_ + mixStep);
            }
            else if (mix_ > targetMix)
            {
                mix_ = std::max(targetMix, mix_ - mixStep);
            }

            const float dryLeft = Sanitize(inputLeft);
            const float dryRight = Sanitize(inputRight);

            // Keep Off's bass: the stage above the split and the input below
            // it (and above it, for the make-up measurement). All of them
            // always run, so switching never starts a filter cold.
            if (keepBlend_ < targetKeep)
            {
                keepBlend_ = std::min(targetKeep, keepBlend_ + mixStep);
            }
            else if (keepBlend_ > targetKeep)
            {
                keepBlend_ = std::max(targetKeep, keepBlend_ - mixStep);
            }
            const std::array<double, 2> stageHigh{
                RunTwice(keepHigh_, keepStageHighState_[0], static_cast<double>(wetLeft)),
                RunTwice(keepHigh_, keepStageHighState_[1], static_cast<double>(wetRight))};
            const std::array<double, 2> inputLow{
                RunTwice(keepLow_, keepInputLowState_[0], static_cast<double>(dryLeft)),
                RunTwice(keepLow_, keepInputLowState_[1], static_cast<double>(dryRight))};
            const std::array<double, 2> inputHigh{
                RunTwice(keepHigh_, keepInputHighState_[0], static_cast<double>(dryLeft)),
                RunTwice(keepHigh_, keepInputHighState_[1], static_cast<double>(dryRight))};

            if (state.levelMatch)
            {
                // K-weighted energy of every variant as it would sound at
                // the current intensity, summed over both channels.
                const float strength = state.stage.intensity;
                const std::array<float, 2> dry{dryLeft, dryRight};
                for (int channel = 0; channel < 2; ++channel)
                {
                    const float d = dry[static_cast<std::size_t>(channel)];
                    const std::array<float, kLevelVariants> variant{
                        d,
                        d + (plain[0][channel] - d) * strength,
                        d + (centred[0][channel] - d) * strength,
                        d + (plain[1][channel] - d) * strength,
                        d + (centred[1][channel] - d) * strength};
                    for (int index = 0; index < kLevelVariants; ++index)
                    {
                        auto& z = loudnessState_[index][channel];
                        const double weighted = RunBiquad(loudnessHighPass_, z[1],
                            RunBiquad(loudnessShelf_, z[0], static_cast<double>(variant[static_cast<std::size_t>(index)])));
                        blockEnergy[static_cast<std::size_t>(index)] += weighted * weighted;
                    }
                }
            }

            if (makeup)
            {
                // K-weighted energy of the input and of the rendered stage
                // (before make-up), summed over both channels; above the
                // split only while the input's bass is kept.
                const std::array<std::array<double, 2>, 2> measuredSignals = makeupHighBand_
                    ? std::array<std::array<double, 2>, 2>{{{inputHigh[0], inputHigh[1]}, {stageHigh[0], stageHigh[1]}}}
                    : std::array<std::array<double, 2>, 2>{{{static_cast<double>(dryLeft), static_cast<double>(dryRight)},
                          {static_cast<double>(wetLeft), static_cast<double>(wetRight)}}};
                for (std::size_t signal = 0; signal < measuredSignals.size(); ++signal)
                {
                    for (std::size_t channel = 0; channel < 2; ++channel)
                    {
                        auto& z = makeupState_[signal][channel];
                        const double weighted = RunBiquad(loudnessHighPass_, z[1],
                            RunBiquad(loudnessShelf_, z[0], measuredSignals[signal][channel]));
                        makeupBlock[signal] += weighted * weighted;
                    }
                }
            }

            levelGain_ += levelAlpha * (levelTarget - levelGain_);
            if (std::abs(levelGain_ - levelTarget) < 1.0e-6)
            {
                levelGain_ = levelTarget;
            }
            makeupGain_ += makeupAlpha * (makeupTarget - makeupGain_);
            if (std::abs(makeupGain_ - makeupTarget) < 1.0e-6)
            {
                makeupGain_ = makeupTarget;
            }

            // With match loudness off, the make-up gain is exactly 1 and the
            // limiter is idle, so the output is the same as engine 2.8.0's.
            // With the input's bass not kept (blend 0) it is engine 2.10.0's.
            const float gain = static_cast<float>(levelGain_);
            const float makeupGain = static_cast<float>(makeupGain_);
            float stageLeft = wetLeft * makeupGain;
            float stageRight = wetRight * makeupGain;
            if (keepBlend_ > 0.0f)
            {
                const float keptLeft = static_cast<float>(stageHigh[0] * makeupGain_ + inputLow[0]);
                const float keptRight = static_cast<float>(stageHigh[1] * makeupGain_ + inputLow[1]);
                stageLeft += (keptLeft - stageLeft) * keepBlend_;
                stageRight += (keptRight - stageRight) * keepBlend_;
            }
            float outLeft = (dryLeft + (stageLeft - dryLeft) * mix_) * gain;
            float outRight = (dryRight + (stageRight - dryRight) * mix_) * gain;
            if (makeup || limiterGain_ < 1.0f)
            {
                // Stereo-linked peak limiter: instant attack, exponential release.
                const float peak = std::max(std::abs(outLeft), std::abs(outRight));
                const float limit = peak > kLimiterCeiling ? kLimiterCeiling / peak : 1.0f;
                limiterGain_ = limit < limiterGain_ ? limit : limiterGain_ + (limit - limiterGain_) * limiterRelease;
                if (!(limiterGain_ < 0.999999f))
                {
                    limiterGain_ = 1.0f;
                }
                outLeft *= limiterGain_;
                outRight *= limiterGain_;
            }
            outputs[0][frame] = Limit(outLeft);
            outputs[1][frame] = Limit(outRight);
            writeIndex_ = (writeIndex_ + 1) & kDelayMask;
        }

        // Match loudness: the same running mean and exponential average as the
        // level match, then the gain that brings the rendered stage to the
        // input's loudness.
        if (makeup)
        {
            const double frames = static_cast<double>(frameCount);
            if (makeupBlock[0] / frames > kLevelMatchGate && makeupBlock[1] > 0.0)
            {
                const double seconds = static_cast<double>(blockSeconds);
                makeupSeconds_ += seconds;
                const double weight = seconds / std::max(seconds, std::min(kMakeupSeconds, makeupSeconds_));
                for (std::size_t index = 0; index < makeupEnergy_.size(); ++index)
                {
                    makeupEnergy_[index] += weight * (makeupBlock[index] / frames - makeupEnergy_[index]);
                }
                if (makeupEnergy_[0] > 0.0 && makeupEnergy_[1] > 0.0)
                {
                    makeupTarget_ = std::clamp(std::sqrt(makeupEnergy_[0] / makeupEnergy_[1]), kMakeupMinGain, kMakeupMaxGain);
                }
            }
        }

        // Running mean, then an exponential average over kLevelMatchSeconds,
        // of the blocks whose input is above the silence gate.
        if (state.levelMatch)
        {
            const double frames = static_cast<double>(frameCount);
            if (blockEnergy[0] / frames > kLevelMatchGate)
            {
                const double seconds = static_cast<double>(blockSeconds);
                levelSeconds_ += seconds;
                const double weight = seconds / std::max(seconds, std::min(kLevelMatchSeconds, levelSeconds_));
                for (std::size_t index = 0; index < levelEnergy_.size(); ++index)
                {
                    levelEnergy_[index] += weight * (blockEnergy[index] / frames - levelEnergy_[index]);
                }
            }
        }

        leftParameters_ = leftTarget;
        rightParameters_ = rightTarget;
        activeRenderer_ = targetRenderer;
        if (!RenderStateIsFinite())
        {
            ResetFilterState();
        }
    }

    // Centred bass: fourth-order Linkwitz-Riley halves (each two identical
    // Butterworth sections), so low + high sums to an all-pass. Changing the
    // frequency keeps the filter memory; the step is far below audibility
    // at bass frequencies.
    void ConfigureCrossover(float frequency)
    {
        crossover_ = frequency;
        const double rate = static_cast<double>(sampleRate_);
        crossoverLow_ = DesignBiquad(BiquadKind::LowPass, static_cast<double>(frequency), 0.70710678118654752, 0.0, rate);
        crossoverHigh_ = DesignBiquad(BiquadKind::HighPass, static_cast<double>(frequency), 0.70710678118654752, 0.0, rate);
    }

    // Keep Off's bass: the same fourth-order Linkwitz-Riley halves at a fixed split.
    void ConfigureKeepBass()
    {
        const double rate = static_cast<double>(sampleRate_);
        keepLow_ = DesignBiquad(BiquadKind::LowPass, kKeepBassSplit, 0.70710678118654752, 0.0, rate);
        keepHigh_ = DesignBiquad(BiquadKind::HighPass, kKeepBassSplit, 0.70710678118654752, 0.0, rate);
    }

    // ITU-R BS.1770 K-weighting (pre-filter shelf and RLB high-pass), as RBJ
    // designs with the parameters that reproduce the standard's 48 kHz
    // coefficients, so every device rate gets the same curve.
    void ConfigureLoudnessWeighting()
    {
        const double rate = static_cast<double>(sampleRate_);
        loudnessShelf_ = DesignBiquad(BiquadKind::HighShelf, 1681.974450955533, 0.7071752369554196, 3.999843853973347, rate);
        loudnessHighPass_ = DesignBiquad(BiquadKind::HighPass, 38.13547087602444, 0.5003270373238773, 0.0, rate);
    }

    // Voice focus: the similarity band (second-order Butterworth high-pass),
    // the split of the mid (Linkwitz-Riley low-pass: the centre is the mid
    // minus it, so little above 1 kHz stays on the pair) and the similarity
    // averaging. Dispatcher thread only.
    void ConfigureVoiceFocus()
    {
        const double rate = static_cast<double>(sampleRate_);
        focusHighPass_ = DesignBiquad(BiquadKind::HighPass, kVoiceFocusCrossover, 0.7071067811865476, 0.0, rate);
        focusLowPass_ = DesignBiquad(BiquadKind::LowPass, kVoiceFocusCrossover, 0.7071067811865476, 0.0, rate);
        focusAlpha_ = 1.0 - std::exp(-1.0 / (kVoiceFocusSeconds * rate));
    }

    // Match tone for a stage: the -3.01 dB mid low shelf and the band the
    // share of centred bass is measured in (second-order Butterworth low-pass),
    // both at the corner, and the share averaging. Runs on the dispatcher
    // thread (rate change) or in Process when the stage moves: no allocation.
    // Like the crossover, a change keeps the filter memory.
    void ConfigureMatchTone(float azimuthDegrees, float elevationDegrees)
    {
        toneAzimuth_ = azimuthDegrees;
        toneElevation_ = elevationDegrees;
        const double rate = static_cast<double>(sampleRate_);
        const double corner = MatchToneCorner(azimuthDegrees, elevationDegrees);
        toneShelf_ = DesignBiquad(BiquadKind::LowShelf, corner, kMatchToneShelfQ, kMatchToneShelfDb, rate);
        toneLowPass_ = DesignBiquad(BiquadKind::LowPass, corner, 0.7071067811865476, 0.0, rate);
        toneAlpha_ = 1.0 - std::exp(-1.0 / (kMatchToneSeconds * rate));
    }

    // The shelf corner for speakers at +-azimuth and the given elevation. The
    // build-up ends where the interaural delay turns the two arrivals out of
    // phase, so the corner follows the lateral angle (from the median plane):
    // the fitted corners, interpolated in log frequency; below 10 degrees
    // (only reachable with elevation) scaled by Woodworth's theta + sin theta.
    static double MatchToneCorner(float azimuthDegrees, float elevationDegrees)
    {
        constexpr double kRadians = kPiDouble / 180.0;
        const double sine = std::sin(std::abs(static_cast<double>(azimuthDegrees)) * kRadians) *
            std::cos(static_cast<double>(elevationDegrees) * kRadians);
        const double lateral = std::asin(std::clamp(sine, 0.0, 1.0)) / kRadians;
        if (!std::isfinite(lateral))
        {
            return kMatchToneCorners[2];
        }
        if (lateral < 10.0)
        {
            const auto woodworth = [](double degrees)
            {
                const double radians = degrees * kPiDouble / 180.0;
                return radians + std::sin(radians);
            };
            return kMatchToneCorners[0] * woodworth(10.0) / woodworth(std::max(lateral, 5.0));
        }
        const double position = std::min((lateral - 10.0) / 10.0, 8.0);
        const std::size_t index = std::min(static_cast<std::size_t>(position), std::size_t{7});
        const double fraction = position - static_cast<double>(index);
        return kMatchToneCorners[index] * std::pow(kMatchToneCorners[index + 1] / kMatchToneCorners[index], fraction);
    }

    // How much match tone takes off each pair channel this sample: the share
    // of the shelf, 1 - 1 / sqrt(1 + s) scaled to 1 at s = 1, times the mid's
    // difference from its shelved self. The filters and averages run on every
    // sample, so switching match tone never starts one cold.
    float MatchToneCut(float left, float right)
    {
        const double lowLeft = RunBiquad(toneLowPass_, toneLowState_[0], static_cast<double>(left));
        const double lowRight = RunBiquad(toneLowPass_, toneLowState_[1], static_cast<double>(right));
        tonePowerLeft_ += toneAlpha_ * (lowLeft * lowLeft - tonePowerLeft_);
        tonePowerRight_ += toneAlpha_ * (lowRight * lowRight - tonePowerRight_);
        toneCross_ += toneAlpha_ * (lowLeft * lowRight - toneCross_);
        const double mid = 0.5 * (static_cast<double>(left) + static_cast<double>(right));
        const double shelved = RunBiquad(toneShelf_, toneShelfState_, mid);
        if (!(toneBlend_ > 0.0f))
        {
            return 0.0f;
        }

        const double total = tonePowerLeft_ + tonePowerRight_;
        double share = total > 1.0e-20 ? 2.0 * toneCross_ / total : 0.0;
        if (!(share > 0.0))
        {
            share = 0.0;
        }
        else if (share > 1.0)
        {
            share = 1.0;
        }
        const double amount = (1.0 - 1.0 / std::sqrt(1.0 + share)) * kMatchToneScale;
        const double cut = amount * static_cast<double>(toneBlend_) * (mid - shelved);
        return std::isfinite(cut) ? static_cast<float>(cut) : 0.0f;
    }

    void ResetMatchTone()
    {
        for (auto& z : toneLowState_)
        {
            z.fill(0.0);
        }
        toneShelfState_.fill(0.0);
        tonePowerLeft_ = 0.0;
        tonePowerRight_ = 0.0;
        toneCross_ = 0.0;
    }

    void ResetLevelMatch()
    {
        for (auto& variant : loudnessState_)
        {
            for (auto& channel : variant)
            {
                for (auto& z : channel)
                {
                    z.fill(0.0);
                }
            }
        }
        levelEnergy_.fill(0.0);
        levelSeconds_ = 0.0;
        levelMatchActive_ = false;
    }

    // Stage timbre correction: the fitted biquads in transposed direct form II
    // (double precision, so the low shelf stays accurate at high rates).
    double ApplyStageEq(double input, int ear)
    {
        double value = input;
        for (int index = 0; index < stageEqCount_; ++index)
        {
            const Biquad& filter = stageEq_[index];
            std::array<double, 2>& z = eqState_[ear][index];
            const double output = filter.b0 * value + z[0];
            z[0] = filter.b1 * value - filter.a1 * output + z[1];
            z[1] = filter.b2 * value - filter.a2 * output;
            value = output;
        }
        return value;
    }

    // Azimuth in degrees, positive to the listener's right; elevation in degrees.
    // The classic (engine 2.5) parametric model, unchanged.
    RenderParameters CalculateParameters(float azimuthDegrees, float elevationDegrees) const
    {
        const float azimuth = IsFinite(azimuthDegrees) ? azimuthDegrees : 0.0f;
        const float elevation = IsFinite(elevationDegrees) ? elevationDegrees : 0.0f;
        const float radians = azimuth * kDegreesToRadians;
        const float side = std::sin(radians);
        const float rear = std::max(0.0f, -std::cos(radians));
        const float lateral = std::abs(side);
        const float height = std::sin(std::clamp(elevation, -90.0f, 90.0f) * kDegreesToRadians);

        const float itdSamples = lateral * std::cos(elevation * kDegreesToRadians) * 0.00067f * sampleRate_;
        const float brightness = 1.0f + 0.15f * height;
        const float farEarGain = 0.59f - 0.19f * lateral - 0.06f * rear;
        const float nearEarGain = 0.72f + 0.14f * lateral - 0.04f * rear;
        const float farCutoff = std::clamp(
            (7600.0f - 4800.0f * lateral - 1700.0f * rear) * brightness, 1500.0f, 8800.0f);
        const float nearCutoff = std::clamp(
            (16500.0f - 3500.0f * rear) * brightness, 9000.0f, 18000.0f);

        RenderParameters parameters{};
        if (side >= 0.0f)
        {
            parameters.gainLeft = farEarGain;
            parameters.gainRight = nearEarGain;
            parameters.delayLeft = itdSamples;
            parameters.delayRight = 0.0f;
            parameters.alphaLeft = LowPassAlpha(farCutoff);
            parameters.alphaRight = LowPassAlpha(nearCutoff);
        }
        else
        {
            parameters.gainLeft = nearEarGain;
            parameters.gainRight = farEarGain;
            parameters.delayLeft = 0.0f;
            parameters.delayRight = itdSamples;
            parameters.alphaLeft = LowPassAlpha(nearCutoff);
            parameters.alphaRight = LowPassAlpha(farCutoff);
        }
        return parameters;
    }

    static RenderParameters Lerp(const RenderParameters& a, const RenderParameters& b, float t)
    {
        return RenderParameters{
            a.gainLeft + (b.gainLeft - a.gainLeft) * t,
            a.gainRight + (b.gainRight - a.gainRight) * t,
            a.delayLeft + (b.delayLeft - a.delayLeft) * t,
            a.delayRight + (b.delayRight - a.delayRight) * t,
            a.alphaLeft + (b.alphaLeft - a.alphaLeft) * t,
            a.alphaRight + (b.alphaRight - a.alphaRight) * t};
    }

    static float FilterContribution(float input, float& state, float alpha)
    {
        state += alpha * (input - state);
        return state;
    }

    Direction HeadRelativeDirection(float worldAzimuth, float worldElevation) const
    {
        const Vector3 head = RotateByInverse(orientation_, SpeakerDirection(worldAzimuth, worldElevation));
        Direction direction{};
        direction.azimuth = std::atan2(head.x, head.y) * kRadiansToDegrees;
        direction.elevation = std::asin(std::clamp(head.z, -1.0f, 1.0f)) * kRadiansToDegrees;
        return direction;
    }

    // Voice focus: the part of the mid above the kVoiceFocusCrossover split
    // (mid minus its Linkwitz-Riley low-pass) that both channels share,
    // scaled by focusBlend_. The similarity is 2<LR> / (<LL> + <RR>) of the
    // high-passed channels over about 30 ms: 1 for a centred source, 0 for a
    // hard-panned or uncorrelated one. It is squared, so partly correlated
    // (wide) material is mostly left on the speaker pair. Every filter runs on
    // every sample, so switching the focus never starts one cold.
    float ExtractCentre(float left, float right)
    {
        const double highLeft = RunBiquad(focusHighPass_, focusState_[0], static_cast<double>(left));
        const double highRight = RunBiquad(focusHighPass_, focusState_[1], static_cast<double>(right));
        focusPowerLeft_ += focusAlpha_ * (highLeft * highLeft - focusPowerLeft_);
        focusPowerRight_ += focusAlpha_ * (highRight * highRight - focusPowerRight_);
        focusCross_ += focusAlpha_ * (highLeft * highRight - focusCross_);
        const double mid = 0.5 * (static_cast<double>(left) + static_cast<double>(right));
        const double upperMid = mid - RunTwice(focusLowPass_, focusLowState_, mid);
        if (!(focusBlend_ > 0.0f))
        {
            return 0.0f;
        }

        const double total = focusPowerLeft_ + focusPowerRight_;
        double similarity = total > 1.0e-20 ? 2.0 * focusCross_ / total : 0.0;
        if (!(similarity > 0.0))
        {
            similarity = 0.0;
        }
        else if (similarity > 1.0)
        {
            similarity = 1.0;
        }
        const double centre = similarity * similarity * static_cast<double>(focusBlend_) * upperMid;
        return std::isfinite(centre) ? static_cast<float>(centre) : 0.0f;
    }

    // The centre speaker's own correction (kCentreEq): applied to what it
    // plays only, so the pair is unchanged and sides + centre still sum to
    // the input before the speakers' filters.
    float ApplyCentreEq(float centre)
    {
        double value = static_cast<double>(centre);
        for (int index = 0; index < centreEqCount_; ++index)
        {
            value = RunBiquad(centreEq_[static_cast<std::size_t>(index)], centreEqState_[static_cast<std::size_t>(index)], value);
        }
        return std::isfinite(value) ? static_cast<float>(value) : 0.0f;
    }

    static double FilterEnergy(const EarFilter& filter)
    {
        double energy = 0.0;
        const int length = std::clamp(filter.length, 0, kMaxDeviceTaps);
        for (int tap = 0; tap < length; ++tap)
        {
            const double value = static_cast<double>(filter.reversed[static_cast<std::size_t>(tap)]);
            energy += value * value;
        }
        return energy;
    }

    // Level of the centre speaker relative to the pair: equal broadband
    // energy at the two ears together. Above the crossover the pair's two
    // arrivals at each ear add in power on average (their interference
    // alternates between peaks and notches), so a centred voice keeps its
    // level when it moves to the centre speaker.
    static float CentreGain(const FilterBank& bank)
    {
        double pair = 0.0;
        double centre = 0.0;
        for (int ear = 0; ear < 2; ++ear)
        {
            pair += FilterEnergy(bank[0][ear]) + FilterEnergy(bank[1][ear]);
            centre += FilterEnergy(bank[kCentreSpeaker][ear]);
        }
        if (!(centre > 1.0e-20) || !std::isfinite(pair))
        {
            return 1.0f;
        }
        return std::clamp(static_cast<float>(std::sqrt(pair / centre)), kMinCentreGain, kMaxCentreGain);
    }

    void ResetMakeupMeasurement()
    {
        for (auto& signal : makeupState_)
        {
            for (auto& channel : signal)
            {
                for (auto& z : channel)
                {
                    z.fill(0.0);
                }
            }
        }
        makeupEnergy_.fill(0.0);
        makeupSeconds_ = 0.0;
    }

    void ResetVoiceFocus()
    {
        for (auto& z : focusState_)
        {
            z.fill(0.0);
        }
        for (auto& z : focusLowState_)
        {
            z.fill(0.0);
        }
        for (auto& z : centreEqState_)
        {
            z.fill(0.0);
        }
        focusPowerLeft_ = 0.0;
        focusPowerRight_ = 0.0;
        focusCross_ = 0.0;
    }

    bool DirectionsChanged(const SpeakerDirections& directions) const
    {
        for (std::size_t speaker = 0; speaker < directions.size(); ++speaker)
        {
            // Written so that a NaN also counts as a change.
            if (!(std::abs(directions[speaker].azimuth - filterDirections_[speaker].azimuth) <= kDirectionEpsilonDegrees) ||
                !(std::abs(directions[speaker].elevation - filterDirections_[speaker].elevation) <= kDirectionEpsilonDegrees))
            {
                return true;
            }
        }
        return false;
    }

    void BuildFilters(const SpeakerDirections& directions, FilterBank& bank) const
    {
        for (std::size_t speaker = 0; speaker < directions.size(); ++speaker)
        {
            const DirectionWeights weights = MeasuredDirectionWeights(directions[speaker]);
            for (int ear = 0; ear < 2; ++ear)
            {
                BuildFilter(weights, ear, bank[speaker][ear]);
            }
        }
    }

    // Blends the measured responses at the source rate, then resamples the
    // blend to the device rate. The resampling positions are shifted by the
    // fractional part of the onset, so the sub-sample ITD is band-limited
    // (no interpolation loss); the whole-sample part becomes a plain delay.
    // Runs on the audio thread: fixed-size stack arrays only.
    void BuildFilter(const DirectionWeights& weights, int ear, EarFilter& filter) const
    {
        std::array<float, hrir::kTaps> measured{};
        float onset = 0.0f;
        for (int index = 0; index < weights.count; ++index)
        {
            const int entry = weights.entry[index];
            const float weight = weights.weight[index];
            const int sourceEar = weights.swapEars[index] ? 1 - ear : ear;
            const float gain = weight * hrir::kScale;
            const std::int16_t* response = hrir::kResponse[entry][sourceEar];
            for (int tap = 0; tap < hrir::kTaps; ++tap)
            {
                measured[tap] += gain * static_cast<float>(response[tap]);
            }
            onset += weight * static_cast<float>(hrir::kOnset[entry][sourceEar] - kCommonOnset);
        }

        const float delay = std::clamp(onset * rateRatio_, 0.0f, kMaxOnsetDelaySamples);
        const int whole = static_cast<int>(delay);
        const float fraction = delay - static_cast<float>(whole);
        const int halfWidth = kernelHalfWidth_;
        const int tableLast = 2 * halfWidth * kKernelPhases;
        const int length = std::clamp(deviceTaps_, 1, kMaxDeviceTaps);
        for (int tap = 0; tap < length; ++tap)
        {
            // Source-rate position of this device-rate tap.
            const float position = (static_cast<float>(tap) - fraction) / rateRatio_;
            const int floorPosition = static_cast<int>(std::floor(position));
            const int first = std::max(0, floorPosition - halfWidth + 1);
            const int last = std::min(hrir::kTaps - 1, floorPosition + halfWidth);
            float sum = 0.0f;
            if (first <= last)
            {
                // Kernel argument for `first`; each later source sample is
                // exactly one source sample (kKernelPhases entries) closer.
                const float phase = (position - static_cast<float>(first) + static_cast<float>(halfWidth)) *
                    static_cast<float>(kKernelPhases);
                int table = std::clamp(static_cast<int>(phase), 0, tableLast);
                const float blend = std::clamp(phase - static_cast<float>(table), 0.0f, 1.0f);
                for (int source = first; source <= last && table >= 0; ++source, table -= kKernelPhases)
                {
                    const float kernel = kernelTable_[table] + (kernelTable_[table + 1] - kernelTable_[table]) * blend;
                    sum += measured[source] * kernel;
                }
            }
            filter.reversed[length - 1 - tap] = sum * tapFade_[tap];
        }

        filter.length = length;
        filter.wholeDelay = whole;
    }

    // Designs the fitted stage EQ and the voice-focus centre EQ
    // (ssap3_hrir_data.h) at the device rate with the RBJ cookbook formulas
    // the offline fitter used. Filters at or above 0.45 x the rate are skipped
    // (for example the treble ones at 8 or 16 kHz). Dispatcher thread only.
    void ConfigureStageEq()
    {
        const double rate = static_cast<double>(sampleRate_);
        stageEqCount_ = 0;
        for (int index = 0; index < hrir::kStageEqCount && stageEqCount_ < kMaxStageEq; ++index)
        {
            if (DesignFittedBiquad(hrir::kStageEq[index], rate, stageEq_[static_cast<std::size_t>(stageEqCount_)]))
            {
                ++stageEqCount_;
            }
        }
        centreEqCount_ = 0;
        for (int index = 0; index < hrir::kCentreEqCount && centreEqCount_ < kMaxCentreEq; ++index)
        {
            if (DesignFittedBiquad(hrir::kCentreEq[index], rate, centreEq_[static_cast<std::size_t>(centreEqCount_)]))
            {
                ++centreEqCount_;
            }
        }
    }

    // One fitted row {type (0 = low shelf, 1 = peaking), frequency, Q, gain dB}.
    // Writes the biquad and returns true, or leaves it alone and returns false
    // for a row out of range or too high for the rate.
    static bool DesignFittedBiquad(const float (&row)[4], double rate, Biquad& biquad)
    {
        const double type = static_cast<double>(row[0]);
        const double frequency = static_cast<double>(row[1]);
        const double q = static_cast<double>(row[2]);
        const double gainDb = static_cast<double>(row[3]);
        if (!(frequency > 0.0 && frequency < 0.45 * rate && q > 0.0 && std::abs(gainDb) <= 24.0))
        {
            return false;
        }

        const double a = std::pow(10.0, gainDb / 40.0);
        const double w0 = 2.0 * kPiDouble * frequency / rate;
        const double cosine = std::cos(w0);
        const double alpha = std::sin(w0) / (2.0 * q);
        double b0 = 1.0;
        double b1 = 0.0;
        double b2 = 0.0;
        double a0 = 1.0;
        double a1 = 0.0;
        double a2 = 0.0;
        if (type < 0.5)
        {
            // Low shelf.
            const double root = 2.0 * std::sqrt(a) * alpha;
            b0 = a * ((a + 1.0) - (a - 1.0) * cosine + root);
            b1 = 2.0 * a * ((a - 1.0) - (a + 1.0) * cosine);
            b2 = a * ((a + 1.0) - (a - 1.0) * cosine - root);
            a0 = (a + 1.0) + (a - 1.0) * cosine + root;
            a1 = -2.0 * ((a - 1.0) + (a + 1.0) * cosine);
            a2 = (a + 1.0) + (a - 1.0) * cosine - root;
        }
        else
        {
            // Peaking.
            b0 = 1.0 + alpha * a;
            b1 = -2.0 * cosine;
            b2 = 1.0 - alpha * a;
            a0 = 1.0 + alpha / a;
            a1 = -2.0 * cosine;
            a2 = 1.0 - alpha / a;
        }

        biquad.b0 = b0 / a0;
        biquad.b1 = b1 / a0;
        biquad.b2 = b2 / a0;
        biquad.a1 = a1 / a0;
        biquad.a2 = a2 / a0;
        return true;
    }

    // y[n] = sum_k h[k] x[n - wholeDelay - k], read straight from the input
    // history (masked, so it cannot leave the buffer; the window is at most
    // kMaxOnsetDelaySamples + kMaxDeviceTaps samples, checked at compile time).
    float Convolve(const DelayLine& history, const EarFilter& filter) const
    {
        const int length = std::clamp(filter.length, 0, kMaxDeviceTaps);
        const int start = (writeIndex_ - filter.wholeDelay - (length - 1)) & kDelayMask;
        const int contiguous = std::min(length, kDelayBufferSize - start);
        float sum = Dot(filter.reversed.data(), history.data() + start, contiguous);
        if (contiguous < length)
        {
            sum += Dot(filter.reversed.data() + contiguous, history.data(), length - contiguous);
        }
        return sum;
    }

    // Windowed-sinc kernel (Blackman, kKernelZeroCrossings per side) from the
    // 44.1 kHz measurements to the device rate, tabulated once per rate
    // change (dispatcher thread, never Process). Upsampling keeps the source
    // band; downsampling low-passes to the new Nyquist. The 1/ratio factor
    // keeps the frequency response, not the tap sum, unchanged.
    void ConfigureResampler()
    {
        rateRatio_ = sampleRate_ / static_cast<float>(hrir::kSourceRate);
        const double ratio = static_cast<double>(rateRatio_);
        const double cutoff = std::min(1.0, ratio);
        kernelHalfWidth_ = std::clamp(
            static_cast<int>(std::ceil(static_cast<double>(kKernelZeroCrossings) / cutoff)), 1, kMaxKernelHalfWidth);
        const int wanted = static_cast<int>(std::ceil(static_cast<double>(hrir::kTaps) * ratio)) + 1;
        deviceTaps_ = std::clamp(wanted, 1, kMaxDeviceTaps);

        kernelTable_.fill(0.0f);
        const int centre = kernelHalfWidth_ * kKernelPhases;
        const double halfWidth = static_cast<double>(kernelHalfWidth_);
        for (int index = 1; index < 2 * centre; ++index)
        {
            const double x = static_cast<double>(index - centre) / static_cast<double>(kKernelPhases);
            double sinc = 1.0;
            if (index != centre)
            {
                // Exact zeros at whole source samples when not band-limiting
                // further, so 44.1 kHz reproduces the measurements exactly.
                const double argument = kPiDouble * cutoff * x;
                sinc = (cutoff >= 1.0 && (index - centre) % kKernelPhases == 0) ? 0.0 : std::sin(argument) / argument;
            }

            const double window = 0.42 + 0.5 * std::cos(kPiDouble * x / halfWidth) +
                0.08 * std::cos(2.0 * kPiDouble * x / halfWidth);
            kernelTable_[index] = static_cast<float>(cutoff / ratio * sinc * window);
        }

        ConfigureStageEq();
        const int fadeStart = wanted > kMaxDeviceTaps ? kMaxDeviceTaps - kMaxDeviceTaps / 8 : kMaxDeviceTaps;
        for (int tap = 0; tap < kMaxDeviceTaps; ++tap)
        {
            tapFade_[tap] = tap < fadeStart
                ? 1.0f
                : static_cast<float>(0.5 * (1.0 + std::cos(kPiDouble * static_cast<double>(tap - fadeStart + 1) /
                    static_cast<double>(deviceTaps_ - fadeStart + 1))));
        }
    }

    std::array<float, 2> CalculateEarlyReflections()
    {
        // Dense, short, asymmetric taps suggest a compact, acoustically
        // treated listening room without a distinct echo.
        const auto tap = [this](const DelayLine& buffer, float milliseconds)
        {
            return ReadDelay(buffer, milliseconds * sampleRate_ * 0.001f);
        };

        const float rawLeft =
            tap(delayLeft_, 3.7f) * 0.34f +
            tap(delayRight_, 4.9f) * 0.21f -
            tap(delayLeft_, 6.1f) * 0.16f +
            tap(delayRight_, 8.3f) * 0.15f +
            tap(delayLeft_, 10.7f) * 0.13f -
            tap(delayRight_, 13.9f) * 0.10f +
            tap(delayLeft_, 17.3f) * 0.09f +
            tap(delayRight_, 22.9f) * 0.07f;
        const float rawRight =
            tap(delayRight_, 4.1f) * 0.34f +
            tap(delayLeft_, 5.3f) * 0.21f -
            tap(delayRight_, 6.7f) * 0.16f +
            tap(delayLeft_, 8.9f) * 0.15f +
            tap(delayRight_, 11.3f) * 0.13f -
            tap(delayLeft_, 14.9f) * 0.10f +
            tap(delayRight_, 18.7f) * 0.09f +
            tap(delayLeft_, 24.1f) * 0.07f;
        return {BandLimitReflection(rawLeft, 0), BandLimitReflection(rawRight, 1)};
    }

    float BandLimitReflection(float input, int channel)
    {
        earlyRoomLowPass_[channel] += earlyLowPassAlpha_ * (input - earlyRoomLowPass_[channel]);
        earlyRoomBass_[channel] += earlyBassAlpha_ * (earlyRoomLowPass_[channel] - earlyRoomBass_[channel]);
        return earlyRoomLowPass_[channel] - earlyRoomBass_[channel];
    }

    std::array<float, 2> ProcessRoom(float input)
    {
        roomInputBass_ += roomBassAlpha_ * (input - roomInputBass_);
        input -= roomInputBass_;

        std::array<float, kRoomLineCount> delayed{};
        for (int line = 0; line < kRoomLineCount; ++line)
        {
            delayed[line] = roomDelay_[line][roomIndex_[line]];
            // Air absorption in the feedback path avoids a metallic tail.
            roomDamping_[line] += 0.24f * (delayed[line] - roomDamping_[line]);
        }

        const float a = roomDamping_[0];
        const float b = roomDamping_[1];
        const float c = roomDamping_[2];
        const float d = roomDamping_[3];
        constexpr float kMatrixScale = 0.5f;
        constexpr float kFeedback = 0.625f;
        const std::array<float, kRoomLineCount> feedback{
            (a + b + c + d) * kMatrixScale,
            (a - b + c - d) * kMatrixScale,
            (a + b - c - d) * kMatrixScale,
            (a - b - c + d) * kMatrixScale};
        constexpr std::array<float, kRoomLineCount> inputPolarity{1.0f, -1.0f, 1.0f, 1.0f};
        for (int line = 0; line < kRoomLineCount; ++line)
        {
            roomDelay_[line][roomIndex_[line]] = input * inputPolarity[line] + feedback[line] * kFeedback;
            roomIndex_[line] = (roomIndex_[line] + 1) % roomLength_[line];
        }

        return {(a + b - c - d) * kMatrixScale, (a - b + c - d) * kMatrixScale};
    }

    float LowPassAlpha(float cutoff) const
    {
        return 1.0f - std::exp(-2.0f * kPi * cutoff / sampleRate_);
    }

    // Bounded fractional-delay read. Non-finite or negative delays read the
    // newest sample; the index is masked, so it can never leave the buffer.
    float ReadDelay(const DelayLine& buffer, float delaySamples) const
    {
        if (!(delaySamples >= 0.0f))
        {
            delaySamples = 0.0f;
        }
        else if (delaySamples > kMaxDelaySamples)
        {
            delaySamples = kMaxDelaySamples;
        }

        const int whole = static_cast<int>(delaySamples);
        const float fraction = delaySamples - static_cast<float>(whole);
        const int newer = (writeIndex_ - whole) & kDelayMask;
        const int older = (newer - 1) & kDelayMask;
        return buffer[newer] * (1.0f - fraction) + buffer[older] * fraction;
    }

    static float Sanitize(float value)
    {
        return IsFinite(value) ? value : 0.0f;
    }

    static float Limit(float value)
    {
        return IsFinite(value) ? std::clamp(value, -1.0f, 1.0f) : 0.0f;
    }

    bool RenderStateIsFinite() const
    {
        // The HRIR convolution keeps no recursive state (its input history is
        // sanitised on write); the stage EQ and the classic low-passes do.
        bool finite = IsFinite(roomInputBass_);
        for (const float value : leftLowPass_) finite = finite && IsFinite(value);
        for (const float value : rightLowPass_) finite = finite && IsFinite(value);
        for (const auto& ear : eqState_)
        {
            for (const auto& filter : ear)
            {
                finite = finite && std::isfinite(filter[0]) && std::isfinite(filter[1]);
            }
        }
        for (const float value : earlyRoomLowPass_) finite = finite && IsFinite(value);
        for (const float value : earlyRoomBass_) finite = finite && IsFinite(value);
        for (const float value : roomDamping_) finite = finite && IsFinite(value);
        for (const auto& renderer : bassLowState_)
        {
            for (const auto& z : renderer) finite = finite && std::isfinite(z[0]) && std::isfinite(z[1]);
        }
        for (const auto& renderer : bassHighState_)
        {
            for (const auto& ear : renderer)
            {
                for (const auto& z : ear) finite = finite && std::isfinite(z[0]) && std::isfinite(z[1]);
            }
        }
        for (const auto& variant : loudnessState_)
        {
            for (const auto& channel : variant)
            {
                for (const auto& z : channel) finite = finite && std::isfinite(z[0]) && std::isfinite(z[1]);
            }
        }
        for (const double energy : levelEnergy_) finite = finite && std::isfinite(energy);
        for (const auto& signal : makeupState_)
        {
            for (const auto& channel : signal)
            {
                for (const auto& z : channel) finite = finite && std::isfinite(z[0]) && std::isfinite(z[1]);
            }
        }
        for (const double energy : makeupEnergy_) finite = finite && std::isfinite(energy);
        for (const auto& z : focusState_) finite = finite && std::isfinite(z[0]) && std::isfinite(z[1]);
        for (const auto& z : focusLowState_) finite = finite && std::isfinite(z[0]) && std::isfinite(z[1]);
        for (const auto& z : centreEqState_) finite = finite && std::isfinite(z[0]) && std::isfinite(z[1]);
        finite = finite && std::isfinite(focusPowerLeft_) && std::isfinite(focusPowerRight_) && std::isfinite(focusCross_);
        for (const auto& z : toneLowState_) finite = finite && std::isfinite(z[0]) && std::isfinite(z[1]);
        finite = finite && std::isfinite(toneShelfState_[0]) && std::isfinite(toneShelfState_[1]);
        finite = finite && std::isfinite(tonePowerLeft_) && std::isfinite(tonePowerRight_) && std::isfinite(toneCross_);
        for (const auto* states : {&keepStageHighState_, &keepInputLowState_, &keepInputHighState_})
        {
            for (const auto& channel : *states)
            {
                for (const auto& z : channel) finite = finite && std::isfinite(z[0]) && std::isfinite(z[1]);
            }
        }
        return finite && std::isfinite(levelGain_) && std::isfinite(makeupGain_) && std::isfinite(makeupTarget_) &&
            IsFinite(limiterGain_);
    }

    void ReadState(ValidatedState& result)
    {
        result = ValidatedState{};
        if (sharedState_ == nullptr)
        {
            return;
        }

        ssap3::SharedStateV2 snapshot{};
        bool stable = false;
        for (int attempt = 0; attempt < 4 && !stable; ++attempt)
        {
            const long first = sharedState_->sequence;
            MemoryBarrier();
            if ((first & 1) != 0)
            {
                continue;
            }

            std::memcpy(&snapshot, const_cast<const ssap3::SharedStateV2*>(sharedState_), sizeof(snapshot));
            MemoryBarrier();
            stable = sharedState_->sequence == first;
        }

        if (!stable || !Ssap3ValidateState(snapshot, result))
        {
            result = ValidatedState{};
        }
    }

    void OpenState()
    {
        if (sharedState_ != nullptr)
        {
            return;
        }

        wchar_t path[MAX_PATH]{};
        const DWORD overrideLength = GetEnvironmentVariableW(kStatePathOverrideVariable, path, MAX_PATH);
        if (overrideLength == 0 || overrideLength >= MAX_PATH)
        {
            const DWORD rootLength = GetEnvironmentVariableW(L"ProgramData", path, MAX_PATH);
            if (rootLength == 0 || rootLength >= MAX_PATH ||
                wcscat_s(path, MAX_PATH, kStateFileRelativePath) != 0)
            {
                return;
            }
        }

        stateFile_ = CreateFileW(
            path,
            GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            nullptr,
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL,
            nullptr);
        if (stateFile_ == INVALID_HANDLE_VALUE)
        {
            return;
        }

        LARGE_INTEGER size{};
        if (!GetFileSizeEx(stateFile_, &size) ||
            size.QuadPart < static_cast<LONGLONG>(sizeof(ssap3::SharedStateV2)))
        {
            CloseState();
            return;
        }

        stateMapping_ = CreateFileMappingW(stateFile_, nullptr, PAGE_READONLY, 0, 0, nullptr);
        if (stateMapping_ == nullptr)
        {
            CloseState();
            return;
        }

        sharedState_ = static_cast<const volatile ssap3::SharedStateV2*>(
            MapViewOfFile(stateMapping_, FILE_MAP_READ, 0, 0, sizeof(ssap3::SharedStateV2)));
        if (sharedState_ == nullptr)
        {
            CloseState();
        }
    }

    void CloseState()
    {
        if (sharedState_ != nullptr)
        {
            UnmapViewOfFile(const_cast<const ssap3::SharedStateV2*>(sharedState_));
            sharedState_ = nullptr;
        }
        if (stateMapping_ != nullptr)
        {
            CloseHandle(stateMapping_);
            stateMapping_ = nullptr;
        }
        if (stateFile_ != INVALID_HANDLE_VALUE)
        {
            CloseHandle(stateFile_);
            stateFile_ = INVALID_HANDLE_VALUE;
        }
    }

    void ResetFilterState()
    {
        leftLowPass_.fill(0.0f);
        rightLowPass_.fill(0.0f);
        for (auto& ear : eqState_)
        {
            for (auto& filter : ear)
            {
                filter.fill(0.0);
            }
        }
        earlyRoomLowPass_.fill(0.0f);
        earlyRoomBass_.fill(0.0f);
        roomDamping_.fill(0.0f);
        roomInputBass_ = 0.0f;
        for (auto& line : roomDelay_)
        {
            line.fill(0.0f);
        }
        for (auto& renderer : bassLowState_)
        {
            for (auto& z : renderer) z.fill(0.0);
        }
        for (auto& renderer : bassHighState_)
        {
            for (auto& ear : renderer)
            {
                for (auto& z : ear) z.fill(0.0);
            }
        }
        ResetLevelMatch();
        if (!std::isfinite(levelGain_))
        {
            levelGain_ = 1.0;
        }
        // The make-up gain itself is kept (a good first guess when Fixed
        // starts again); only its measurement starts over.
        ResetMakeupMeasurement();
        if (!std::isfinite(makeupGain_) || !std::isfinite(makeupTarget_))
        {
            makeupGain_ = 1.0;
            makeupTarget_ = 1.0;
        }
        limiterGain_ = 1.0f;
        ResetVoiceFocus();
        ResetMatchTone();
        for (auto* states : {&keepStageHighState_, &keepInputLowState_, &keepInputHighState_})
        {
            for (auto& channel : *states)
            {
                for (auto& z : channel) z.fill(0.0);
            }
        }
    }

    void ResetRenderState()
    {
        ResetFilterState();
        roomIndex_.fill(0);
        filtersPrimed_ = false;
        parametersPrimed_ = false;
        rendererPrimed_ = false;
        bassPrimed_ = false;
        focusPrimed_ = false;
        tonePrimed_ = false;
        keepPrimed_ = false;
    }

    void ResetDsp()
    {
        ConfigureResampler();
        ConfigureCrossover(crossover_);
        ConfigureLoudnessWeighting();
        ConfigureVoiceFocus();
        ConfigureMatchTone(toneAzimuth_, toneElevation_);
        ConfigureKeepBass();
        levelGain_ = 1.0;
        makeupGain_ = 1.0;
        makeupTarget_ = 1.0;
        delayLeft_.fill(0.0f);
        delayRight_.fill(0.0f);
        delaySideLeft_.fill(0.0f);
        delaySideRight_.fill(0.0f);
        delayCentre_.fill(0.0f);
        ResetRenderState();
        writeIndex_ = 0;
        mix_ = 0.0f;
        wasBypassed_ = true;
        orientation_ = Quaternion{};

        constexpr std::array<float, kRoomLineCount> roomSeconds{0.0197f, 0.0239f, 0.0293f, 0.0329f};
        for (int line = 0; line < kRoomLineCount; ++line)
        {
            roomLength_[line] = std::clamp(static_cast<int>(roomSeconds[line] * sampleRate_), 3, kDelayBufferSize);
        }

        earlyLowPassAlpha_ = LowPassAlpha(4800.0f);
        earlyBassAlpha_ = LowPassAlpha(140.0f);
        roomBassAlpha_ = LowPassAlpha(160.0f);
    }

    AEffect effect_{};
    float sampleRate_ = 48000.0f;
    float mix_ = 0.0f;
    bool wasBypassed_ = true;
    bool filtersPrimed_ = false;
    bool parametersPrimed_ = false;
    bool rendererPrimed_ = false;
    ssap3::Renderer activeRenderer_ = ssap3::Renderer::Measured;
    Quaternion orientation_{};
    RenderParameters leftParameters_{};
    RenderParameters rightParameters_{};
    std::array<float, 2> leftLowPass_{};
    std::array<float, 2> rightLowPass_{};
    std::array<Biquad, kMaxStageEq> stageEq_{};
    int stageEqCount_ = 0;
    std::array<std::array<std::array<double, 2>, kMaxStageEq>, 2> eqState_{}; // [ear][biquad][z1, z2]
    std::array<FilterBank, 2> banks_{};
    std::array<float, 2> centreGain_{1.0f, 1.0f}; // per bank: voice-focus speaker level
    int activeBank_ = 0;
    SpeakerDirections filterDirections_{};
    std::array<float, kKernelTableSize> kernelTable_{};
    std::array<float, kMaxDeviceTaps> tapFade_{};
    float rateRatio_ = 1.0f;
    int kernelHalfWidth_ = 1;
    int deviceTaps_ = 1;
    DelayLine delayLeft_{};
    DelayLine delayRight_{};
    // Voice focus: what the speaker pair and the centre speaker play. With
    // the focus off they are the input and silence.
    DelayLine delaySideLeft_{};
    DelayLine delaySideRight_{};
    DelayLine delayCentre_{};
    std::array<DelayLine, kRoomLineCount> roomDelay_{};
    std::array<float, 2> earlyRoomLowPass_{};
    std::array<float, 2> earlyRoomBass_{};
    std::array<float, kRoomLineCount> roomDamping_{};
    std::array<int, kRoomLineCount> roomIndex_{};
    std::array<int, kRoomLineCount> roomLength_{};
    float roomInputBass_ = 0.0f;
    // Centred bass.
    float crossover_ = kDefaultBassCrossover;
    Biquad crossoverLow_{};
    Biquad crossoverHigh_{};
    std::array<std::array<BiquadState, 2>, kRendererCount> bassLowState_{};                 // [renderer][section]
    std::array<std::array<std::array<BiquadState, 2>, 2>, kRendererCount> bassHighState_{}; // [renderer][ear][section]
    float bassBlend_ = 0.0f;
    bool bassPrimed_ = false;
    // Level match.
    Biquad loudnessShelf_{};
    Biquad loudnessHighPass_{};
    std::array<std::array<std::array<BiquadState, 2>, 2>, kLevelVariants> loudnessState_{}; // [variant][channel][stage]
    std::array<double, kLevelVariants> levelEnergy_{};
    double levelSeconds_ = 0.0;
    bool levelMatchActive_ = false;
    double levelGain_ = 1.0;
    // Match loudness.
    std::array<std::array<std::array<BiquadState, 2>, 2>, 2> makeupState_{}; // [input, stage][channel][stage]
    std::array<double, 2> makeupEnergy_{};
    double makeupSeconds_ = 0.0;
    double makeupGain_ = 1.0;
    double makeupTarget_ = 1.0;
    bool makeupHighBand_ = false; // the measurement is of the bands above the keep-bass split
    float limiterGain_ = 1.0f;
    // Keep Off's bass.
    Biquad keepLow_{};
    Biquad keepHigh_{};
    using KeepStates = std::array<std::array<BiquadState, 2>, 2>; // [channel][section]
    KeepStates keepStageHighState_{};
    KeepStates keepInputLowState_{};
    KeepStates keepInputHighState_{};
    float keepBlend_ = 0.0f;
    bool keepPrimed_ = false;
    // Voice focus.
    Biquad focusHighPass_{};
    std::array<BiquadState, 2> focusState_{}; // [channel]
    Biquad focusLowPass_{};
    std::array<BiquadState, 2> focusLowState_{}; // [section]: the mid's Linkwitz-Riley low-pass
    std::array<Biquad, kMaxCentreEq> centreEq_{};
    int centreEqCount_ = 0;
    std::array<BiquadState, kMaxCentreEq> centreEqState_{};
    double focusAlpha_ = 0.0;
    double focusPowerLeft_ = 0.0;
    double focusPowerRight_ = 0.0;
    double focusCross_ = 0.0;
    float focusBlend_ = 0.0f;
    bool focusPrimed_ = false;
    // Match tone.
    Biquad toneShelf_{};
    BiquadState toneShelfState_{};
    Biquad toneLowPass_{};
    std::array<BiquadState, 2> toneLowState_{}; // [channel]
    double toneAlpha_ = 0.0;
    double tonePowerLeft_ = 0.0;
    double tonePowerRight_ = 0.0;
    double toneCross_ = 0.0;
    float toneBlend_ = 0.0f;
    bool tonePrimed_ = false;
    float toneAzimuth_ = 30.0f; // the stage the filters are designed for
    float toneElevation_ = 0.0f;
    float earlyLowPassAlpha_ = 0.0f;
    float earlyBassAlpha_ = 0.0f;
    float roomBassAlpha_ = 0.0f;
    int writeIndex_ = 0;
    HANDLE stateFile_ = INVALID_HANDLE_VALUE;
    HANDLE stateMapping_ = nullptr;
    const volatile ssap3::SharedStateV2* sharedState_ = nullptr;
};
} // namespace

extern "C" __declspec(dllexport) AEffect* VSTPluginMain(AudioMasterCallback)
{
    auto* spatializer = new (std::nothrow) Spatializer();
    return spatializer == nullptr ? nullptr : spatializer->Effect();
}

BOOL WINAPI DllMain(HINSTANCE, DWORD, LPVOID)
{
    return TRUE;
}
