/*
 * SSAP3 head-pose / soundstage state shared between the unprivileged SSAP3
 * Control Center (writer) and the SSAP3 Spatial Engine running inside
 * audiodg.exe (reader).
 *
 * The record is UNTRUSTED input for the reader: every field is validated
 * before use (see Ssap3ValidateState in ssap3_spatializer.cpp).
 *
 * Layout (little-endian, natural alignment, 96 bytes at offset 0 of a
 * 4096-byte file). It must stay identical to SharedStateLayout in
 * src/SSAP3.Core/Spatial/SharedStateLayout.cs.
 *
 * Coordinate system (right-handed):
 *   +X = listener's right, +Y = forward (towards the monitor), +Z = up.
 *   The orientation quaternion (w, x, y, z) rotates head-frame vectors into
 *   the calibrated world frame. Yaw is positive when turning LEFT
 *   (counter-clockwise seen from above, about +Z). Pitch is positive when
 *   looking UP (about +X). Roll is positive when the RIGHT ear tilts down
 *   (about +Y).
 *
 * Synchronisation: a sequence lock. The writer makes `sequence` odd,
 * writes the payload, then makes it even. Readers retry while the sequence
 * is odd or changed during the copy.
 *
 * Staleness: `writerTickMs` is GetTickCount64() at write time, which is
 * monotonic and system-wide.
 */
#pragma once

#include <cstddef>
#include <cstdint>

namespace ssap3
{
constexpr std::uint32_t kSharedStateMagic = 0x50483353u; // "S3HP"
constexpr std::uint32_t kSharedStateVersion = 2u;
constexpr std::uint32_t kSharedStateFileSize = 4096u;

enum class SpatialMode : std::int32_t
{
    Off = 0,
    Fixed = 1,
    Tracked = 2,
};

enum class TrackingState : std::int32_t
{
    None = 0,
    Live = 1,
    Holding = 2,
    Lost = 3,
};

// Direct-path renderer. Occupies what was reserved0: writers before engine
// 2.7.0 wrote 0 there, which selects the measured renderer, so the v2 layout
// and older writers stay compatible. Any other value rejects the record.
enum class Renderer : std::int32_t
{
    Measured = 0, // MIT KEMAR HRIR convolution with the stage timbre correction
    Classic = 1,  // the parametric model of engine 2.5 (ITD, level, head-shadow low-pass)
};

// Bits of SharedStateV2::flags (engine 2.8.0; was reserved2[0], always 0
// before). A record with any other bit set is rejected, so an older engine
// rejects a newer app's record instead of misreading it.
constexpr std::uint32_t kStateFlagLevelMatch = 1u; // blind listening test: loudness-match Off and every renderer
// Engine 2.9.0: raise (or lower) the spatial output to the input's K-weighted
// loudness, with a stereo-linked peak limiter. Ignored while kStateFlagLevelMatch is set.
constexpr std::uint32_t kStateFlagMatchLoudness = 2u;
// Engine 2.9.0, measured renderer only: play the centre of the mix above
// about 700 Hz (vocals) from a virtual speaker straight ahead.
constexpr std::uint32_t kStateFlagVoiceFocus = 4u;
// Engine 2.10.0, measured renderer only: take the centred bass build-up of
// the virtual speaker pair back out (up to -3 dB below about 440 Hz at
// +-30 degrees, as much as the bass is common to both channels).
constexpr std::uint32_t kStateFlagMatchTone = 8u;
// Engine 2.11.0, either renderer: below 250 Hz play the input's own stereo
// bass (Off's), the stage above it. Needs kStateFlagMatchLoudness; ignored
// without it and while kStateFlagLevelMatch is set.
constexpr std::uint32_t kStateFlagKeepBass = 16u;
constexpr std::uint32_t kKnownStateFlags =
    kStateFlagLevelMatch | kStateFlagMatchLoudness | kStateFlagVoiceFocus | kStateFlagMatchTone | kStateFlagKeepBass;

struct SharedStateV2
{
    std::uint32_t magic;
    std::uint32_t version;
    volatile long sequence;
    std::int32_t mode;
    std::int32_t trackingState;
    std::int32_t renderer;
    float orientation[4];
    float yawDegrees;
    float pitchDegrees;
    float rollDegrees;
    // Engine 2.8.0 (was reserved1, always 0 before): 0 = bass not centred;
    // otherwise the crossover in Hz (kMinBassCrossover..kMaxBassCrossover)
    // below which both ears get the same, room-free direct-path bass.
    float bassCrossoverHz;
    std::uint64_t writerTickMs;
    float speakerAzimuthDegrees;
    float speakerDistanceMeters;
    float roomMix;
    float intensity;
    float speakerElevationDegrees;
    std::uint32_t flags;
    float reserved2[2];
};

static_assert(sizeof(long) == 4, "LONG must be 32-bit (Windows LLP64).");
static_assert(offsetof(SharedStateV2, sequence) == 8);
static_assert(offsetof(SharedStateV2, mode) == 12);
static_assert(offsetof(SharedStateV2, trackingState) == 16);
static_assert(offsetof(SharedStateV2, renderer) == 20);
static_assert(offsetof(SharedStateV2, orientation) == 24);
static_assert(offsetof(SharedStateV2, yawDegrees) == 40);
static_assert(offsetof(SharedStateV2, bassCrossoverHz) == 52);
static_assert(offsetof(SharedStateV2, writerTickMs) == 56);
static_assert(offsetof(SharedStateV2, speakerAzimuthDegrees) == 64);
static_assert(offsetof(SharedStateV2, speakerElevationDegrees) == 80);
static_assert(offsetof(SharedStateV2, flags) == 84);
static_assert(sizeof(SharedStateV2) == 96);

// Accepted parameter ranges. Out-of-range records are rejected as a whole.
constexpr float kMinSpeakerAzimuth = 10.0f;
constexpr float kMaxSpeakerAzimuth = 90.0f;
constexpr float kMinSpeakerDistance = 0.3f;
constexpr float kMaxSpeakerDistance = 5.0f;
constexpr float kMinSpeakerElevation = -30.0f;
constexpr float kMaxSpeakerElevation = 30.0f;
constexpr float kMinBassCrossover = 60.0f; // 0 is also accepted: bass not centred
constexpr float kMaxBassCrossover = 160.0f;
} // namespace ssap3
