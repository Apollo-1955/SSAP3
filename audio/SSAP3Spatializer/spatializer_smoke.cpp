// SSAP3 Spatial Engine smoke and robustness tests.
//
// Loads SSAP3Spatializer.dll like Equalizer APO's VST host does and drives it
// with a private state file (SSAP3_SPATIAL_STATE_PATH) so the test never
// touches %ProgramData%. Simulated input only: no audio device is used.

// windows.h otherwise defines min/max macros that break std::min/std::max.
#ifndef NOMINMAX
#define NOMINMAX
#endif
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <iostream>
#include <iterator>
#include <limits>
#include <stdexcept>
#include <string>
#include <vector>

#include "ssap3_shared_state.h"
#include "upstream_fixed_reference.h"
#include "vst2_abi.h"

namespace
{
using PluginEntry = AEffect* (*)(AudioMasterCallback);
using Buffers = std::array<std::vector<float>, 2>;

constexpr float kNaN = std::numeric_limits<float>::quiet_NaN();
constexpr float kInfinity = std::numeric_limits<float>::infinity();
std::wstring g_statePath;

std::intptr_t AudioMaster(AEffect*, std::int32_t opcode, std::int32_t, std::intptr_t, void*, float)
{
    return opcode == 1 ? 2400 : 0;
}

struct StateRequest
{
    std::int32_t mode = 0;
    std::int32_t tracking = static_cast<std::int32_t>(ssap3::TrackingState::None);
    float yawDegrees = 0.0f;
    float quaternion[4] = {1.0f, 0.0f, 0.0f, 0.0f};
    bool useYaw = true;
    std::uint64_t tickOffsetMs = 0;
    float speakerAzimuth = 30.0f;
    float speakerDistance = 1.0f;
    float speakerElevation = 0.0f;
    float roomMix = 1.0f;
    float intensity = 1.0f;
    std::int32_t renderer = 0; // 0 = measured, 1 = classic
    float bassCrossover = 0.0f; // 0 = bass not centred
    std::uint32_t flags = 0;    // ssap3::kStateFlagLevelMatch
};

void WriteState(const StateRequest& request)
{
    HANDLE file = CreateFileW(
        g_statePath.c_str(),
        GENERIC_READ | GENERIC_WRITE,
        FILE_SHARE_READ | FILE_SHARE_WRITE,
        nullptr,
        OPEN_ALWAYS,
        FILE_ATTRIBUTE_NORMAL,
        nullptr);
    if (file == INVALID_HANDLE_VALUE)
    {
        throw std::runtime_error("Could not open the test state file.");
    }

    // Only grow the file: SetEndOfFile fails while the plug-in has it mapped.
    LARGE_INTEGER current{};
    if (!GetFileSizeEx(file, &current))
    {
        CloseHandle(file);
        throw std::runtime_error("Could not inspect the test state file.");
    }
    if (current.QuadPart < static_cast<LONGLONG>(ssap3::kSharedStateFileSize))
    {
        LARGE_INTEGER size{};
        size.QuadPart = ssap3::kSharedStateFileSize;
        if (!SetFilePointerEx(file, size, nullptr, FILE_BEGIN) || !SetEndOfFile(file))
        {
            CloseHandle(file);
            throw std::runtime_error("Could not size the test state file.");
        }
    }

    HANDLE mapping = CreateFileMappingW(file, nullptr, PAGE_READWRITE, 0, 0, nullptr);
    if (mapping == nullptr)
    {
        CloseHandle(file);
        throw std::runtime_error("Could not map the test state file.");
    }

    auto* state = static_cast<ssap3::SharedStateV2*>(
        MapViewOfFile(mapping, FILE_MAP_WRITE, 0, 0, sizeof(ssap3::SharedStateV2)));
    if (state == nullptr)
    {
        CloseHandle(mapping);
        CloseHandle(file);
        throw std::runtime_error("Could not view the test state file.");
    }

    const long odd = (state->sequence + 1) | 1;
    InterlockedExchange(&state->sequence, odd);
    MemoryBarrier();
    state->magic = ssap3::kSharedStateMagic;
    state->version = ssap3::kSharedStateVersion;
    state->mode = request.mode;
    state->trackingState = request.tracking;
    state->renderer = request.renderer;
    if (request.useYaw)
    {
        // Yaw is positive to the LEFT: rotation about +Z.
        const float half = request.yawDegrees * 3.14159265f / 360.0f;
        state->orientation[0] = std::cos(half);
        state->orientation[1] = 0.0f;
        state->orientation[2] = 0.0f;
        state->orientation[3] = std::sin(half);
    }
    else
    {
        for (int index = 0; index < 4; ++index)
        {
            state->orientation[index] = request.quaternion[index];
        }
    }
    state->yawDegrees = request.yawDegrees;
    state->pitchDegrees = 0.0f;
    state->rollDegrees = 0.0f;
    state->writerTickMs = GetTickCount64() - request.tickOffsetMs;
    state->speakerAzimuthDegrees = request.speakerAzimuth;
    state->speakerDistanceMeters = request.speakerDistance;
    state->roomMix = request.roomMix;
    state->intensity = request.intensity;
    state->speakerElevationDegrees = request.speakerElevation;
    state->bassCrossoverHz = request.bassCrossover;
    state->flags = request.flags;
    state->reserved2[0] = 0.0f;
    state->reserved2[1] = 0.0f;
    MemoryBarrier();
    InterlockedExchange(&state->sequence, odd + 1);

    UnmapViewOfFile(state);
    CloseHandle(mapping);
    CloseHandle(file);
}

Buffers MakeInput(std::int32_t frames)
{
    Buffers input{std::vector<float>(frames), std::vector<float>(frames)};
    for (std::int32_t frame = 0; frame < frames; ++frame)
    {
        input[0][frame] = static_cast<float>(0.35 * std::sin(2.0 * 3.141592653589793 * 997.0 * frame / 48000.0));
        input[1][frame] = static_cast<float>(0.22 * std::sin(2.0 * 3.141592653589793 * 613.0 * frame / 48000.0));
    }
    return input;
}

class Plugin
{
public:
    explicit Plugin(PluginEntry entry, float sampleRate = 48000.0f) : effect_(entry(AudioMaster))
    {
        if (effect_ == nullptr || effect_->magic != kEffectMagic)
        {
            throw std::runtime_error("The VST entry point returned an invalid effect.");
        }
        effect_->dispatcher(effect_, effOpen, 0, 0, nullptr, 0.0f);
        effect_->dispatcher(effect_, effSetSampleRate, 0, 0, nullptr, sampleRate);
        effect_->dispatcher(effect_, effSetBlockSize, 0, 4096, nullptr, 0.0f);
        effect_->dispatcher(effect_, effMainsChanged, 0, 1, nullptr, 0.0f);
        effect_->dispatcher(effect_, effStartProcess, 0, 0, nullptr, 0.0f);
    }

    ~Plugin()
    {
        effect_->dispatcher(effect_, effStopProcess, 0, 0, nullptr, 0.0f);
        effect_->dispatcher(effect_, effMainsChanged, 0, 0, nullptr, 0.0f);
        effect_->dispatcher(effect_, effClose, 0, 0, nullptr, 0.0f);
    }

    Plugin(const Plugin&) = delete;
    Plugin& operator=(const Plugin&) = delete;

    void Process(Buffers& input, Buffers& output, std::int32_t offset, std::int32_t frames)
    {
        float* inputs[] = {input[0].data() + offset, input[1].data() + offset};
        float* outputs[] = {output[0].data() + offset, output[1].data() + offset};
        effect_->processReplacing(effect_, inputs, outputs, frames);
    }

private:
    AEffect* effect_;
};

Buffers Render(PluginEntry entry, const StateRequest& request, Buffers input)
{
    WriteState(request);
    Plugin plugin(entry);
    const auto frames = static_cast<std::int32_t>(input[0].size());
    Buffers output{std::vector<float>(frames), std::vector<float>(frames)};
    plugin.Process(input, output, 0, frames);
    return output;
}

double Difference(const Buffers& left, const Buffers& right)
{
    double squared = 0;
    std::size_t count = 0;
    for (std::size_t channel = 0; channel < left.size(); ++channel)
    {
        for (std::size_t frame = 0; frame < left[channel].size(); ++frame)
        {
            const double delta = left[channel][frame] - right[channel][frame];
            squared += delta * delta;
            ++count;
        }
    }
    return std::sqrt(squared / static_cast<double>(count));
}

// Largest sample difference between two renders from `begin` on, both channels.
double MaxDifference(const Buffers& left, const Buffers& right, std::size_t begin)
{
    double maximum = 0.0;
    for (std::size_t channel = 0; channel < left.size(); ++channel)
    {
        for (std::size_t frame = begin; frame < left[channel].size(); ++frame)
        {
            const double delta = std::abs(static_cast<double>(left[channel][frame]) - right[channel][frame]);
            // Written so that a NaN counts as the largest difference.
            maximum = delta <= maximum ? maximum : (std::isnan(delta) ? std::numeric_limits<double>::infinity() : delta);
        }
    }
    return maximum;
}

// Upstream SoundStage's Fixed mode (upstream_fixed_reference.h), processed in
// the same blocks as Stream() gives the plug-in.
Buffers RenderUpstreamFixed(const Buffers& input, std::int32_t block, float sampleRate)
{
    const auto frames = static_cast<std::int32_t>(input[0].size());
    Buffers output{std::vector<float>(frames), std::vector<float>(frames)};
    upstream::FixedReference reference(sampleRate);
    for (std::int32_t offset = 0; offset + block <= frames; offset += block)
    {
        const float* inputs[] = {input[0].data() + offset, input[1].data() + offset};
        float* outputs[] = {output[0].data() + offset, output[1].data() + offset};
        reference.Process(inputs, outputs, block);
    }
    return output;
}

bool AllFinite(const Buffers& buffers)
{
    for (const auto& channel : buffers)
    {
        for (const float value : channel)
        {
            if (!std::isfinite(value) || std::abs(value) > 1.0f)
            {
                return false;
            }
        }
    }
    return true;
}

void Require(bool condition, const char* message)
{
    if (!condition)
    {
        throw std::runtime_error(message);
    }
}

float MaxStep(const std::vector<float>& signal, std::size_t begin, std::size_t end)
{
    float maximum = 0.0f;
    for (std::size_t index = std::max<std::size_t>(begin, 1); index < end; ++index)
    {
        maximum = std::max(maximum, std::abs(signal[index] - signal[index - 1]));
    }
    return maximum;
}

float MaxStepBoth(const Buffers& buffers, std::size_t begin)
{
    return std::max(MaxStep(buffers[0], begin, buffers[0].size()), MaxStep(buffers[1], begin, buffers[1].size()));
}

bool FiniteSignal(const std::vector<float>& signal)
{
    return std::all_of(signal.begin(), signal.end(), [](float value) { return std::isfinite(value) && std::abs(value) <= 1.0f; });
}

// Two tones per channel, all multiples of 150 Hz, so at 48 kHz the signal
// repeats exactly every 320 samples: any window longer than that contains its
// true largest sample-to-sample step, which makes step comparisons between
// renders fair.
Buffers MakeTones(std::int32_t frames)
{
    Buffers input{std::vector<float>(frames), std::vector<float>(frames)};
    constexpr double kTwoPi = 2.0 * 3.141592653589793;
    for (std::int32_t frame = 0; frame < frames; ++frame)
    {
        const double t = frame / 48000.0;
        input[0][frame] = static_cast<float>(0.25 * std::sin(kTwoPi * 450.0 * t) + 0.12 * std::sin(kTwoPi * 1200.0 * t));
        input[1][frame] = static_cast<float>(0.22 * std::sin(kTwoPi * 600.0 * t) + 0.10 * std::sin(kTwoPi * 1500.0 * t));
    }
    return input;
}

bool SameState(const StateRequest& a, const StateRequest& b)
{
    return a.mode == b.mode && a.tracking == b.tracking && a.yawDegrees == b.yawDegrees && a.useYaw == b.useYaw &&
        std::equal(std::begin(a.quaternion), std::end(a.quaternion), std::begin(b.quaternion)) &&
        a.tickOffsetMs == b.tickOffsetMs && a.speakerAzimuth == b.speakerAzimuth &&
        a.speakerDistance == b.speakerDistance && a.speakerElevation == b.speakerElevation &&
        a.roomMix == b.roomMix && a.intensity == b.intensity && a.renderer == b.renderer &&
        a.bassCrossover == b.bassCrossover && a.flags == b.flags;
}

// A sine on each channel (amplitude 0 leaves that channel silent).
Buffers MakeSine(std::int32_t frames, double frequency, float leftAmplitude, float rightAmplitude)
{
    Buffers input{std::vector<float>(frames), std::vector<float>(frames)};
    for (std::int32_t frame = 0; frame < frames; ++frame)
    {
        const double value = std::sin(2.0 * 3.141592653589793 * frequency * frame / 48000.0);
        input[0][frame] = static_cast<float>(leftAmplitude * value);
        input[1][frame] = static_cast<float>(rightAmplitude * value);
    }
    return input;
}

// RMS of one channel over [begin, end).
double ChannelRms(const std::vector<float>& signal, std::size_t begin, std::size_t end)
{
    double sum = 0.0;
    for (std::size_t index = begin; index < end; ++index)
    {
        sum += static_cast<double>(signal[index]) * signal[index];
    }
    return std::sqrt(sum / static_cast<double>(std::max<std::size_t>(end - begin, 1)));
}

// How different the two ears are over [begin, end): RMS(L - R) / RMS(L + R).
double EarDifference(const Buffers& buffers, std::size_t begin, std::size_t end)
{
    double difference = 0.0;
    double sum = 0.0;
    for (std::size_t index = begin; index < end; ++index)
    {
        const double left = buffers[0][index];
        const double right = buffers[1][index];
        difference += (left - right) * (left - right);
        sum += (left + right) * (left + right);
    }
    return std::sqrt(difference / std::max(sum, 1.0e-30));
}

// K-weighted level of both channels over [begin, end), in dB: ITU-R BS.1770's
// channel sum without the -0.691 offset or gating. Uses the standard's
// published 48 kHz coefficients, independent of the engine's own design.
double KWeightedDb(const Buffers& buffers, std::size_t begin, std::size_t end)
{
    constexpr double shelfB[3] = {1.53512485958697, -2.69169618940638, 1.19839281085285};
    constexpr double shelfA[2] = {-1.69065929318241, 0.73248077421585};
    constexpr double highB[3] = {1.0, -2.0, 1.0};
    constexpr double highA[2] = {-1.99004745483398, 0.99007225036621};
    double total = 0.0;
    for (const auto& channel : buffers)
    {
        double shelf[2] = {0.0, 0.0};
        double high[2] = {0.0, 0.0};
        double sum = 0.0;
        const std::size_t last = std::min(end, channel.size());
        for (std::size_t index = 0; index < last; ++index)
        {
            const double x = channel[index];
            const double y = shelfB[0] * x + shelf[0];
            shelf[0] = shelfB[1] * x - shelfA[0] * y + shelf[1];
            shelf[1] = shelfB[2] * x - shelfA[1] * y;
            const double z = highB[0] * y + high[0];
            high[0] = highB[1] * y - highA[0] * z + high[1];
            high[1] = highB[2] * y - highA[1] * z;
            if (index >= begin)
            {
                sum += z * z;
            }
        }
        total += sum / static_cast<double>(std::max<std::size_t>(last - std::min(begin, last), 1));
    }
    return 10.0 * std::log10(std::max(total, 1.0e-30));
}

// Deterministic, uncorrelated white noise in each channel.
Buffers MakeNoise(std::int32_t frames, float amplitude)
{
    Buffers input{std::vector<float>(frames), std::vector<float>(frames)};
    std::uint32_t seed = 0x5EED1234u;
    for (auto& channel : input)
    {
        for (auto& value : channel)
        {
            seed = seed * 1664525u + 1013904223u;
            value = amplitude * (static_cast<float>(seed >> 8) / 8388608.0f - 1.0f);
        }
    }
    return input;
}

double Rms(const Buffers& buffers, std::size_t begin)
{
    double sum = 0.0;
    std::size_t count = 0;
    for (const auto& channel : buffers)
    {
        for (std::size_t index = begin; index < channel.size(); ++index)
        {
            sum += static_cast<double>(channel[index]) * channel[index];
            ++count;
        }
    }
    return std::sqrt(sum / static_cast<double>(std::max<std::size_t>(count, 1)));
}

// Processes `input` in fixed-size blocks. stateForBlock(index) is written
// before a block when it changed, and every 32 blocks regardless, which keeps
// a tracked pose well inside the engine's 750 ms freshness limit.
template <typename StateForBlock>
Buffers Stream(PluginEntry entry, Buffers input, std::int32_t block, StateForBlock stateForBlock, float sampleRate = 48000.0f)
{
    const auto frames = static_cast<std::int32_t>(input[0].size());
    Buffers output{std::vector<float>(frames), std::vector<float>(frames)};
    StateRequest written = stateForBlock(0);
    WriteState(written);
    Plugin plugin(entry, sampleRate);
    for (std::int32_t index = 0; index * block + block <= frames; ++index)
    {
        if (index > 0)
        {
            const StateRequest next = stateForBlock(index);
            if (!SameState(next, written) || index % 32 == 0)
            {
                WriteState(next);
                written = next;
            }
        }
        plugin.Process(input, output, index * block, block);
    }
    return output;
}

struct EarResponse
{
    std::vector<float> left;
    std::vector<float> right;
    float sampleRate = 48000.0f;
};

// What each ear receives from an impulse on one input channel, with the room
// off (direct HRIR path only), after the 25 ms mix ramp and any head glide
// have settled.
EarResponse ImpulseResponse(PluginEntry entry, StateRequest request, int channel, float sampleRate = 48000.0f)
{
    request.roomMix = 0.0f;
    constexpr std::int32_t kBlock = 256;
    constexpr std::int32_t kResponseFrames = 2048;
    const auto settle = static_cast<std::int32_t>(std::ceil(0.4 * sampleRate / kBlock)) * kBlock;
    Buffers input{std::vector<float>(settle + kResponseFrames), std::vector<float>(settle + kResponseFrames)};
    input[static_cast<std::size_t>(channel)][static_cast<std::size_t>(settle)] = 0.5f;
    const Buffers output = Stream(entry, input, kBlock, [&request](std::int32_t) { return request; }, sampleRate);

    EarResponse response{};
    response.sampleRate = sampleRate;
    for (std::size_t frame = static_cast<std::size_t>(settle); frame < output[0].size(); ++frame)
    {
        response.left.push_back(output[0][frame] * 2.0f);
        response.right.push_back(output[1][frame] * 2.0f);
    }
    Require(FiniteSignal(response.left) && FiniteSignal(response.right), "An impulse response is not finite and bounded.");
    return response;
}

double Energy(const std::vector<float>& signal)
{
    double sum = 0.0;
    for (const float value : signal)
    {
        sum += static_cast<double>(value) * value;
    }
    return sum;
}

// Arrival time: the first sample at 15 % of the peak (the same rule the
// table builder used to align the measurements).
double OnsetMs(const std::vector<float>& signal, float sampleRate)
{
    float peak = 0.0f;
    for (const float value : signal)
    {
        peak = std::max(peak, std::abs(value));
    }
    for (std::size_t index = 0; index < signal.size(); ++index)
    {
        if (std::abs(signal[index]) >= 0.15f * peak)
        {
            return 1000.0 * static_cast<double>(index) / sampleRate;
        }
    }
    return 0.0;
}

// Interaural level difference, positive when the right ear is louder.
double IldDb(const EarResponse& response)
{
    const double left = Energy(response.left);
    const double right = Energy(response.right);
    Require(left > 1.0e-12 && right > 1.0e-12, "The direct path produced no sound at one ear.");
    return 10.0 * std::log10(right / left);
}

// Interaural time difference, positive when the right ear hears it first.
double ItdMs(const EarResponse& response)
{
    return OnsetMs(response.left, response.sampleRate) - OnsetMs(response.right, response.sampleRate);
}

// |DFT|^2 of a response at one frequency.
double PowerAt(const std::vector<float>& signal, double frequency, double sampleRate)
{
    double real = 0.0;
    double imaginary = 0.0;
    const double step = 2.0 * 3.141592653589793 * frequency / sampleRate;
    for (std::size_t index = 0; index < signal.size(); ++index)
    {
        real += signal[index] * std::cos(step * static_cast<double>(index));
        imaginary -= signal[index] * std::sin(step * static_cast<double>(index));
    }
    return real * real + imaginary * imaginary;
}

struct ToneBalance
{
    double bassDb = 0.0;    // mean of the 1/3-octave bands from 40 to 160 Hz
    double lowestDb = 0.0;  // extremes of the bands from 40 Hz to 12.5 kHz
    double highestDb = 0.0;
};

// Power response at one ear for uncorrelated stereo (near + far speaker),
// 1/3-octave smoothed, relative to its 300 Hz - 3 kHz mean. (Not "near" and
// "far": windows.h defines both as empty macros.)
ToneBalance StageTone(const std::vector<float>& nearSpeaker, const std::vector<float>& farSpeaker, double sampleRate)
{
    std::vector<std::pair<double, double>> bands;
    for (double centre = 31.5; centre <= 16500.0; centre *= std::pow(2.0, 1.0 / 3.0))
    {
        double power = 0.0;
        int count = 0;
        for (double frequency = centre * std::pow(2.0, -1.0 / 6.0); frequency <= centre * std::pow(2.0, 1.0 / 6.0);
             frequency *= std::pow(2.0, 1.0 / 24.0))
        {
            power += PowerAt(nearSpeaker, frequency, sampleRate) + PowerAt(farSpeaker, frequency, sampleRate);
            ++count;
        }
        bands.emplace_back(centre, power / std::max(count, 1));
    }

    double reference = 0.0;
    int referenceCount = 0;
    for (const auto& [centre, power] : bands)
    {
        if (centre >= 300.0 && centre <= 3000.0)
        {
            reference += power;
            ++referenceCount;
        }
    }
    reference /= std::max(referenceCount, 1);

    ToneBalance balance{};
    balance.lowestDb = 1.0e9;
    balance.highestDb = -1.0e9;
    double bass = 0.0;
    int bassCount = 0;
    for (const auto& [centre, power] : bands)
    {
        const double db = 10.0 * std::log10(std::max(power, 1.0e-30) / reference);
        if (centre >= 39.0 && centre <= 12700.0)
        {
            balance.lowestDb = std::min(balance.lowestDb, db);
            balance.highestDb = std::max(balance.highestDb, db);
        }
        if (centre >= 39.0 && centre <= 165.0)
        {
            bass += db;
            ++bassCount;
        }
    }
    balance.bassDb = bass / std::max(bassCount, 1);
    return balance;
}

// Peak-to-dip range of the 1/3-octave bands from 1 to 8 kHz (the presence
// region, where a phantom centre's comb filter sits), in dB.
double PresenceRippleDb(const std::vector<float>& signal, double sampleRate)
{
    double lowest = 1.0e9;
    double highest = -1.0e9;
    for (double centre = 1000.0; centre <= 8100.0; centre *= std::pow(2.0, 1.0 / 3.0))
    {
        double power = 0.0;
        int count = 0;
        for (double frequency = centre * std::pow(2.0, -1.0 / 6.0); frequency <= centre * std::pow(2.0, 1.0 / 6.0);
             frequency *= std::pow(2.0, 1.0 / 24.0))
        {
            power += PowerAt(signal, frequency, sampleRate);
            ++count;
        }
        const double db = 10.0 * std::log10(std::max(power / std::max(count, 1), 1.0e-30));
        lowest = std::min(lowest, db);
        highest = std::max(highest, db);
    }
    return highest - lowest;
}

// What each ear receives from the same impulse on both inputs (a centred
// source), room off, after settling.
EarResponse MonoImpulseResponse(PluginEntry entry, StateRequest request)
{
    request.roomMix = 0.0f;
    constexpr std::int32_t kBlock = 256;
    constexpr std::int32_t kResponseFrames = 2048;
    constexpr std::int32_t kSettle = kBlock * 75; // 0.4 s
    Buffers input{std::vector<float>(kSettle + kResponseFrames), std::vector<float>(kSettle + kResponseFrames)};
    input[0][kSettle] = 0.5f;
    input[1][kSettle] = 0.5f;
    const Buffers output = Stream(entry, input, kBlock, [&request](std::int32_t) { return request; });
    EarResponse response{};
    for (std::size_t frame = kSettle; frame < output[0].size(); ++frame)
    {
        response.left.push_back(output[0][frame] * 2.0f);
        response.right.push_back(output[1][frame] * 2.0f);
    }
    Require(FiniteSignal(response.left) && FiniteSignal(response.right), "A centred impulse response is not finite and bounded.");
    return response;
}

double PeakFrom(const Buffers& buffers, std::size_t begin)
{
    double peak = 0.0;
    for (const auto& channel : buffers)
    {
        for (std::size_t index = begin; index < channel.size(); ++index)
        {
            peak = std::max(peak, static_cast<double>(std::abs(channel[index])));
        }
    }
    return peak;
}

double NormalizedDifference(const std::vector<float>& reference, const std::vector<float>& other)
{
    double difference = 0.0;
    double energy = 0.0;
    for (std::size_t index = 0; index < std::min(reference.size(), other.size()); ++index)
    {
        const double delta = static_cast<double>(reference[index]) - other[index];
        difference += delta * delta;
        energy += static_cast<double>(reference[index]) * reference[index];
    }
    return std::sqrt(difference / std::max(energy, 1.0e-30));
}

// Output power at both ears over input power on both channels, in dB, for a
// steady sine (room off, second half of about 1 s).
double SineGainDb(PluginEntry entry, StateRequest request, double frequency, float leftAmplitude, float rightAmplitude)
{
    request.roomMix = 0.0f;
    constexpr std::int32_t block = 256;
    constexpr std::int32_t frames = block * 200;
    const Buffers tone = MakeSine(frames, frequency, leftAmplitude, rightAmplitude);
    const Buffers output = Stream(entry, tone, block, [&request](std::int32_t) { return request; });
    const auto from = static_cast<std::size_t>(frames) / 2;
    const auto to = static_cast<std::size_t>(frames);
    const auto power = [from, to](const Buffers& buffers)
    {
        const double left = ChannelRms(buffers[0], from, to);
        const double right = ChannelRms(buffers[1], from, to);
        return left * left + right * right;
    };
    return 10.0 * std::log10(std::max(power(output), 1.0e-30) / std::max(power(tone), 1.0e-30));
}
} // namespace

int wmain(int argc, wchar_t** argv)
{
    try
    {
        Require(argc == 2, "Usage: spatializer_smoke.exe <SSAP3Spatializer.dll>");

        wchar_t tempDirectory[MAX_PATH]{};
        Require(GetTempPathW(MAX_PATH, tempDirectory) != 0, "GetTempPathW failed.");
        g_statePath = std::wstring(tempDirectory) + L"ssap3-spatializer-smoke-" +
            std::to_wstring(GetCurrentProcessId()) + L".bin";
        Require(SetEnvironmentVariableW(L"SSAP3_SPATIAL_STATE_PATH", g_statePath.c_str()) != 0,
            "Could not set SSAP3_SPATIAL_STATE_PATH.");

        HMODULE library = LoadLibraryW(argv[1]);
        Require(library != nullptr, "Could not load the spatializer DLL.");
        const auto entry = reinterpret_cast<PluginEntry>(GetProcAddress(library, "VSTPluginMain"));
        Require(entry != nullptr, "VSTPluginMain was not exported.");

        const Buffers input = MakeInput(4096);
        StateRequest off{};
        const Buffers offOutput = Render(entry, off, input);
        Require(offOutput[0] == input[0] && offOutput[1] == input[1], "Off mode is not bit-exact.");

        StateRequest fixed{};
        fixed.mode = 1;
        const Buffers fixedOutput = Render(entry, fixed, input);
        const double fixedDifference = Difference(offOutput, fixedOutput);
        Require(fixedDifference > 0.01, "Fixed soundstage did not alter the signal.");
        Require(AllFinite(fixedOutput), "Fixed output is not finite and bounded.");

        StateRequest tracked = fixed;
        tracked.mode = 2;
        tracked.tracking = static_cast<std::int32_t>(ssap3::TrackingState::Live);
        tracked.yawDegrees = 70.0f;
        const Buffers trackedOutput = Render(entry, tracked, input);
        const double trackedDifference = Difference(fixedOutput, trackedOutput);
        Require(trackedDifference > 0.005, "A tracked head turn did not change the rendering.");

        // S-04 regression: a NaN orientation must not poison or crash the engine.
        StateRequest nanPose = tracked;
        nanPose.useYaw = false;
        nanPose.quaternion[0] = kNaN;
        const Buffers nanPoseOutput = Render(entry, nanPose, input);
        Require(AllFinite(nanPoseOutput), "NaN orientation produced non-finite output.");
        Require(Difference(nanPoseOutput, fixedOutput) < 1.0e-6, "NaN orientation was not ignored.");

        // Non-unit quaternion is ignored as well.
        StateRequest hugePose = tracked;
        hugePose.useYaw = false;
        hugePose.quaternion[0] = 40.0f;
        Require(Difference(Render(entry, hugePose, input), fixedOutput) < 1.0e-6,
            "A non-unit quaternion was not ignored.");

        // Invalid stage parameters reject the whole record (engine stays bypassed).
        for (const float bad : {kNaN, kInfinity, -kInfinity, 1000.0f})
        {
            StateRequest badStage = fixed;
            badStage.speakerAzimuth = bad;
            const Buffers badOutput = Render(entry, badStage, input);
            Require(badOutput[0] == input[0] && badOutput[1] == input[1],
                "An invalid stage parameter was not rejected.");
        }

        // A stale tracked pose falls back to the calibrated forward direction.
        StateRequest stale = tracked;
        stale.tickOffsetMs = 5000;
        Require(Difference(Render(entry, stale, input), fixedOutput) < 1.0e-6,
            "A stale head pose was not ignored.");

        // Non-finite audio input must not leak into the output.
        Buffers poisoned = input;
        poisoned[0][100] = kNaN;
        poisoned[1][200] = kInfinity;
        Require(AllFinite(Render(entry, fixed, poisoned)), "Non-finite input leaked into the output.");

        // Mode switches crossfade instead of stepping (no clicks).
        {
            constexpr std::int32_t block = 256;
            constexpr std::int32_t blocks = 32;
            Buffers streamInput = MakeInput(block * blocks);
            Buffers streamOutput{std::vector<float>(block * blocks), std::vector<float>(block * blocks)};
            WriteState(off);
            Plugin plugin(entry);
            for (std::int32_t index = 0; index < blocks; ++index)
            {
                if (index == blocks / 2)
                {
                    WriteState(fixed);
                }
                plugin.Process(streamInput, streamOutput, index * block, block);
            }

            const std::size_t switchFrame = static_cast<std::size_t>(block * (blocks / 2));
            const float inputStep = MaxStep(streamInput[0], 0, streamInput[0].size());
            const float transitionStep = MaxStep(streamOutput[0], switchFrame - 8, switchFrame + 2400);
            Require(transitionStep < inputStep * 2.5f, "Switching Off -> Fixed produced a step (click).");
        }

        // ---- Measured HRIR direct path (MIT KEMAR, diffuse-field equalized) ----
        // Reference values are KEMAR's own (table builder and docs/TECHNICAL_REPORT.md
        // section 5): ILD 9.5 dB / ITD 0.23-0.25 ms at 30 degrees, 14.9 dB / 0.68 ms at 90.
        const StateRequest stage = fixed; // speakers at -30 and +30 degrees, 1 m
        const EarResponse left30 = ImpulseResponse(entry, stage, 0);
        const EarResponse right30 = ImpulseResponse(entry, stage, 1);
        const double ild30 = IldDb(left30);
        const double itd30 = ItdMs(left30);
        Require(ild30 < -6.0 && ild30 > -13.0, "Left speaker at -30 degrees: the left ear is not 6-13 dB louder.");
        Require(itd30 < -0.15 && itd30 > -0.35, "Left speaker at -30 degrees: the left ear does not lead by 0.15-0.35 ms.");
        Require(std::abs(ild30 + IldDb(right30)) < 0.01 && std::abs(itd30 + ItdMs(right30)) < 1.0e-9,
            "The left and right speakers are not mirror images.");

        StateRequest turned = tracked; // a live head pose
        turned.yawDegrees = 30.0f;     // turning left by 30 degrees puts the left speaker straight ahead
        const EarResponse ahead = ImpulseResponse(entry, turned, 0);
        Require(std::abs(IldDb(ahead)) < 0.5 && std::abs(ItdMs(ahead)) < 0.03, "A source straight ahead is not centred.");
        turned.yawDegrees = 210.0f;    // ... and directly behind
        const EarResponse behind = ImpulseResponse(entry, turned, 0);
        Require(std::abs(IldDb(behind)) < 0.5 && std::abs(ItdMs(behind)) < 0.03, "A source directly behind is not centred.");
        const double frontBackDb = 10.0 * std::log10(Energy(ahead.left) / Energy(behind.left));
        Require(frontBackDb > 1.5, "Front and back sound the same (KEMAR: the front is about 5 dB stronger).");
        Require(NormalizedDifference(ahead.left, behind.left) > 0.3, "Front and back responses are not distinct.");

        turned.yawDegrees = -60.0f;    // turning right by 60 degrees puts the left speaker at -90
        const EarResponse leftSide = ImpulseResponse(entry, turned, 0);
        Require(IldDb(leftSide) < -10.0 && ItdMs(leftSide) < -0.55 && ItdMs(leftSide) > -0.80,
            "A source at -90 degrees does not reach the left ear 10+ dB louder and 0.55-0.80 ms earlier.");
        turned.yawDegrees = 60.0f;     // and the right speaker at +90
        const EarResponse rightSide = ImpulseResponse(entry, turned, 1);
        Require(IldDb(rightSide) > 10.0 && ItdMs(rightSide) > 0.55 && ItdMs(rightSide) < 0.80,
            "A source at +90 degrees does not reach the right ear 10+ dB louder and 0.55-0.80 ms earlier.");

        // ITD and ILD grow with the stage width (right speaker at +10, +30, +60, +90).
        {
            constexpr std::array<float, 4> azimuths{10.0f, 30.0f, 60.0f, 90.0f};
            double previousItd = 0.0;
            std::array<double, 4> ild{};
            for (std::size_t index = 0; index < azimuths.size(); ++index)
            {
                StateRequest wide = stage;
                wide.speakerAzimuth = azimuths[index];
                const EarResponse response = ImpulseResponse(entry, wide, 1);
                const double itd = ItdMs(response);
                Require(itd > previousItd + 0.02, "The ITD does not grow with azimuth (10, 30, 60, 90 degrees).");
                previousItd = itd;
                ild[index] = IldDb(response);
            }
            Require(ild[3] > ild[0] + 6.0, "The ILD at 90 degrees is not well above the ILD at 10 degrees.");
        }

        StateRequest raised = stage;
        raised.speakerElevation = 30.0f;
        Require(NormalizedDifference(left30.left, ImpulseResponse(entry, raised, 0).left) > 0.2,
            "Speaker elevation does not change the measured response.");

        // Timbre: with the stage EQ the default stage is close to flat, and the
        // bass the short measurements lose is back (engine 2.6 was 6-9 dB down
        // below 100 Hz, and 3-14 dB off around 1.3, 4 and 8 kHz).
        const ToneBalance tone = StageTone(left30.left, right30.left, 48000.0);
        Require(tone.bassDb > -3.0 && tone.bassDb < 3.0, "The measured stage's bass (40-160 Hz) is not within 3 dB of its mid-range.");
        Require(tone.lowestDb > -6.0 && tone.highestDb < 4.0,
            "The measured stage's 1/3-octave balance (40 Hz - 12.5 kHz) is outside -6/+4 dB of its mid-range.");

        // The classic renderer (engine 2.5's parametric model) is still selectable.
        StateRequest classicStage = stage;
        classicStage.renderer = 1;
        const EarResponse classicLeft = ImpulseResponse(entry, classicStage, 0);
        Require(IldDb(classicLeft) < -2.0 && ItdMs(classicLeft) < -0.1,
            "The classic renderer does not put the left speaker on the left.");
        Require(NormalizedDifference(left30.left, classicLeft.left) > 0.2, "The classic renderer sounds the same as the measured one.");

        // Any other renderer value rejects the whole record (engine stays bypassed).
        for (const std::int32_t bad : {2, -1, 1000})
        {
            StateRequest badRenderer = fixed;
            badRenderer.renderer = bad;
            const Buffers badOutput = Render(entry, badRenderer, input);
            Require(badOutput[0] == input[0] && badOutput[1] == input[1], "An invalid renderer value was not rejected.");
        }

        // Switching renderers crossfades (measured -> classic -> measured).
        {
            constexpr std::int32_t block = 256;
            StateRequest still = stage;
            still.roomMix = 0.0f;
            float baseline = 0.0f;
            for (const std::int32_t renderer : {0, 1})
            {
                still.renderer = renderer;
                const Buffers output = Stream(entry, MakeTones(block * 64), block, [&still](std::int32_t) { return still; });
                baseline = std::max(baseline, MaxStepBoth(output, static_cast<std::size_t>(block) * 16));
            }

            StateRequest switching = still;
            const Buffers switched = Stream(entry, MakeTones(block * 96), block, [&switching](std::int32_t index)
            {
                switching.renderer = (index / 32) % 2 == 0 ? 0 : 1;
                return switching;
            });
            Require(MaxStepBoth(switched, static_cast<std::size_t>(block) * 16) < baseline * 1.3f,
                "Switching renderers produced a step (click).");
        }

        // The same cues at every device rate (the table is 44.1 kHz).
        for (const float rate : {44100.0f, 96000.0f, 192000.0f})
        {
            const EarResponse atRate = ImpulseResponse(entry, stage, 0, rate);
            Require(std::abs(ItdMs(atRate) - itd30) < 0.05, "The ITD depends on the sample rate.");
            Require(std::abs(IldDb(atRate) - ild30) < 1.0, "The ILD depends on the sample rate.");
            // For the same frequency response, energy per tap scales with 1/rate.
            const double energyRatio = Energy(atRate.left) * rate / (Energy(left30.left) * 48000.0);
            Require(energyRatio > 0.8 && energyRatio < 1.25, "The direct-path level depends on the sample rate.");
        }
        for (const float rate : {8000.0f, 16000.0f, 384000.0f})
        {
            Require(IldDb(ImpulseResponse(entry, stage, 0, rate)) < -3.0, "Rendering at 8, 16 or 384 kHz lost the stage.");
        }

        // Loudness sanity: broadband noise through the full renderer (room on).
        double loudnessDb = 0.0;
        {
            const Buffers noise = MakeNoise(48000, 0.1f);
            const Buffers rendered = Render(entry, fixed, noise);
            Require(AllFinite(rendered), "Rendered noise is not finite and bounded.");
            loudnessDb = 20.0 * std::log10(Rms(rendered, 4800) / Rms(noise, 4800));
            Require(loudnessDb > -12.0 && loudnessDb < 3.0, "Fixed-mode loudness is not within -12..+3 dB of the input.");
        }

        // SoundStage's own Fixed mode (the app's Original preset): the Classic
        // renderer at +/-38 degrees, 1 m, ear height, full room and intensity,
        // bass not centred, must produce what the upstream engine produces
        // (a port of its code, upstream_fixed_reference.h) once the 25 ms
        // fade-in from Off is over. Noise and tones, two block sizes, two rates.
        double originalMaxDifference = 0.0;
        double originalLoudnessDb = 0.0;
        double originalOtherAngleDifference = 0.0;
        {
            StateRequest original{};
            original.mode = 1;
            original.renderer = 1;
            original.speakerAzimuth = 38.0f;
            original.speakerDistance = 1.0f;
            original.speakerElevation = 0.0f;
            original.roomMix = 1.0f;
            original.intensity = 1.0f;
            original.bassCrossover = 0.0f;
            for (const float rate : {48000.0f, 44100.0f})
            {
                const auto frames = static_cast<std::int32_t>(rate);
                const auto from = static_cast<std::size_t>(rate * 0.05f);
                const Buffers noise = MakeNoise(frames, 0.2f);
                const Buffers tones = MakeTones(frames);
                for (const Buffers* input : {&noise, &tones})
                {
                    for (const std::int32_t block : {480, 128})
                    {
                        const Buffers expected = RenderUpstreamFixed(*input, block, rate);
                        const Buffers actual = Stream(entry, *input, block, [&](std::int32_t) { return original; }, rate);
                        Require(AllFinite(expected) && AllFinite(actual), "The original Fixed mode is not finite and bounded.");
                        originalMaxDifference = std::max(originalMaxDifference, MaxDifference(expected, actual, from));
                        if (rate == 48000.0f && block == 480 && input == &noise)
                        {
                            originalLoudnessDb = KWeightedDb(expected, from, expected[0].size()) -
                                KWeightedDb(noise, from, noise[0].size());
                            // The comparison can fail: the default +/-30 degrees is not the original.
                            StateRequest other = original;
                            other.speakerAzimuth = 30.0f;
                            const Buffers otherOutput = Stream(entry, noise, block, [&](std::int32_t) { return other; }, rate);
                            originalOtherAngleDifference = MaxDifference(expected, otherOutput, from);
                        }
                    }
                }
            }
            Require(originalMaxDifference < 1.0e-4,
                "The Original preset (Classic, +/-38 degrees, 1 m, 0 degrees, full room, bass not centred) does not match upstream SoundStage's Fixed mode.");
            Require(originalOtherAngleDifference > 1.0e-2, "The upstream comparison cannot tell +/-30 degrees from +/-38 degrees.");
        }

        // No clicks while the head turns: a full turn in 2 s, then two abrupt
        // jumps, must not step more than a stationary head at any angle does.
        double sweepRatio = 0.0;
        {
            constexpr std::int32_t block = 128;
            constexpr std::int32_t settleBlocks = 188; // 0.5 s
            StateRequest still = tracked;
            still.roomMix = 0.0f;
            float baseline = 0.0f;
            for (int angle = 0; angle < 360; angle += 5)
            {
                still.yawDegrees = static_cast<float>(angle);
                const Buffers output =
                    Stream(entry, MakeTones(block * (settleBlocks + 64)), block, [&still](std::int32_t) { return still; });
                baseline = std::max(baseline, MaxStepBoth(output, static_cast<std::size_t>(block) * settleBlocks));
            }

            constexpr std::int32_t sweepBlocks = 750;
            constexpr std::int32_t holdBlocks = 94;
            StateRequest moving = still;
            const Buffers swept = Stream(entry, MakeTones(block * (settleBlocks + sweepBlocks + 2 * holdBlocks)), block,
                [&](std::int32_t index)
                {
                    if (index < settleBlocks)
                    {
                        moving.yawDegrees = 0.0f;
                    }
                    else if (index < settleBlocks + sweepBlocks)
                    {
                        moving.yawDegrees = 360.0f * static_cast<float>(index - settleBlocks) / static_cast<float>(sweepBlocks);
                    }
                    else
                    {
                        moving.yawDegrees = index < settleBlocks + sweepBlocks + holdBlocks ? 120.0f : -90.0f;
                    }
                    return moving;
                });
            Require(AllFinite(swept), "Turning the head produced non-finite output.");
            const float sweepStep = MaxStepBoth(swept, static_cast<std::size_t>(block) * settleBlocks);
            sweepRatio = sweepStep / baseline;
            Require(sweepStep < baseline * 1.3f, "Turning the head produced a step (click).");
        }

        // No clicks when the virtual speakers move (no orientation glide, so
        // the new filters arrive in one block and the crossfade alone smooths it).
        {
            constexpr std::int32_t block = 256;
            StateRequest still = stage;
            still.roomMix = 0.0f;
            float baseline = 0.0f;
            for (const float azimuth : {10.0f, 30.0f, 90.0f})
            {
                still.speakerAzimuth = azimuth;
                const Buffers output = Stream(entry, MakeTones(block * 64), block, [&still](std::int32_t) { return still; });
                baseline = std::max(baseline, MaxStepBoth(output, static_cast<std::size_t>(block) * 16));
            }

            StateRequest jumping = still;
            const Buffers jumped = Stream(entry, MakeTones(block * 96), block, [&jumping](std::int32_t index)
            {
                jumping.speakerAzimuth = index < 32 ? 30.0f : (index < 64 ? 90.0f : 10.0f);
                return jumping;
            });
            Require(MaxStepBoth(jumped, static_cast<std::size_t>(block) * 16) < baseline * 1.3f,
                "Moving the virtual speakers produced a step (click).");
        }

        // Off is bit-exact again once the fade-out after Fixed has finished.
        {
            constexpr std::int32_t block = 256;
            const Buffers tones = MakeTones(block * 64);
            const Buffers output =
                Stream(entry, tones, block, [&fixed, &off](std::int32_t index) { return index < 32 ? fixed : off; });
            const auto from = static_cast<std::ptrdiff_t>(block) * 40; // 25 ms ramp ends within 8 blocks
            Require(std::equal(output[0].begin() + from, output[0].end(), tones[0].begin() + from) &&
                    std::equal(output[1].begin() + from, output[1].end(), tones[1].begin() + from),
                "Off is not bit-exact after the soundstage was on.");
        }

        // ---- Centred bass (engine 2.8.0) ----
        StateRequest bassOn = fixed;
        bassOn.bassCrossover = 120.0f;

        // Off stays bit-exact with centred bass selected.
        {
            StateRequest offBass = off;
            offBass.bassCrossover = 120.0f;
            const Buffers offBassOutput = Render(entry, offBass, input);
            Require(offBassOutput[0] == input[0] && offBassOutput[1] == input[1], "Off is not bit-exact with centred bass selected.");
        }

        // Crossovers outside 60-160 Hz (other than 0) and unknown flags reject the whole record.
        for (const float bad : {-1.0f, 30.0f, 59.0f, 161.0f, 500.0f, kNaN, kInfinity})
        {
            StateRequest badBass = fixed;
            badBass.bassCrossover = bad;
            const Buffers badOutput = Render(entry, badBass, input);
            Require(badOutput[0] == input[0] && badOutput[1] == input[1], "An invalid bass crossover was not rejected.");
        }
        for (const std::uint32_t bad : {32u, 0x80000000u, 0xFFFFFFFFu})
        {
            StateRequest badFlags = fixed;
            badFlags.flags = bad;
            const Buffers badOutput = Render(entry, badFlags, input);
            Require(badOutput[0] == input[0] && badOutput[1] == input[1], "Unknown state flags were not rejected.");
        }

        // The crossover sums flat: a centred tone (the stage is symmetric,
        // so both ears already match) keeps its level with centred bass on,
        // below, at and above the crossover. Room off: only the crossover differs.
        double crossoverDeviationDb = 0.0;
        {
            constexpr std::int32_t block = 256;
            constexpr std::int32_t frames = block * 120; // 0.64 s
            for (const double frequency : {40.0, 80.0, 120.0, 160.0, 240.0})
            {
                StateRequest dryStage = fixed;
                dryStage.roomMix = 0.0f;
                StateRequest dryBass = dryStage;
                dryBass.bassCrossover = 120.0f;
                const Buffers tone = MakeSine(frames, frequency, 0.3f, 0.3f);
                const Buffers plainOutput = Stream(entry, tone, block, [&dryStage](std::int32_t) { return dryStage; });
                const Buffers bassOutput = Stream(entry, tone, block, [&dryBass](std::int32_t) { return dryBass; });
                const std::size_t from = static_cast<std::size_t>(frames) / 2;
                const double deviation = 20.0 * std::log10(
                    ChannelRms(bassOutput[0], from, static_cast<std::size_t>(frames)) /
                    ChannelRms(plainOutput[0], from, static_cast<std::size_t>(frames)));
                crossoverDeviationDb = std::max(crossoverDeviationDb, std::abs(deviation));
            }
            Require(crossoverDeviationDb < 0.3, "Centred bass changes the level of a centred tone by 0.3 dB or more (40-240 Hz).");
        }

        // A 50 Hz tone on the left input only (room on): without centred bass
        // the ears differ (timing, level, room); with it they match.
        double bassSideOff = 0.0;
        double bassSideOn = 0.0;
        {
            constexpr std::int32_t block = 256;
            constexpr std::int32_t frames = block * 200; // 1.07 s
            const Buffers tone = MakeSine(frames, 50.0, 0.3f, 0.0f);
            const Buffers plainOutput = Stream(entry, tone, block, [&fixed](std::int32_t) { return fixed; });
            const Buffers bassOutput = Stream(entry, tone, block, [&bassOn](std::int32_t) { return bassOn; });
            const std::size_t from = static_cast<std::size_t>(frames) / 2;
            bassSideOff = EarDifference(plainOutput, from, static_cast<std::size_t>(frames));
            bassSideOn = EarDifference(bassOutput, from, static_cast<std::size_t>(frames));
            // At 50 Hz the 120 Hz high half passes about 3 % of the old difference.
            Require(bassSideOn < 0.02 && bassSideOn < 0.1 * bassSideOff,
                "Centred bass did not make a 50 Hz tone from the left speaker the same at both ears.");
            Require(AllFinite(bassOutput), "Centred bass produced non-finite output.");
        }

        // With centred bass the stage keeps its timbre limits.
        const EarResponse bassLeft30 = ImpulseResponse(entry, bassOn, 0);
        const EarResponse bassRight30 = ImpulseResponse(entry, bassOn, 1);
        const ToneBalance bassTone = StageTone(bassLeft30.left, bassRight30.left, 48000.0);
        Require(bassTone.bassDb > -3.0 && bassTone.bassDb < 3.0, "With centred bass, the stage's bass (40-160 Hz) is not within 3 dB of its mid-range.");
        Require(bassTone.lowestDb > -6.0 && bassTone.highestDb < 4.0,
            "With centred bass, the stage's 1/3-octave balance (40 Hz - 12.5 kHz) is outside -6/+4 dB of its mid-range.");
        Require(IldDb(bassLeft30) < -6.0 && ItdMs(bassLeft30) < -0.15,
            "Centred bass moved the left speaker (ILD/ITD above the crossover).");

        // Switching centred bass on and off fades (no click).
        {
            constexpr std::int32_t block = 256;
            StateRequest still = fixed;
            still.roomMix = 0.0f;
            float baseline = 0.0f;
            for (const float crossover : {0.0f, 120.0f})
            {
                still.bassCrossover = crossover;
                const Buffers output = Stream(entry, MakeTones(block * 64), block, [&still](std::int32_t) { return still; });
                baseline = std::max(baseline, MaxStepBoth(output, static_cast<std::size_t>(block) * 16));
            }

            StateRequest switching = still;
            const Buffers switched = Stream(entry, MakeTones(block * 96), block, [&switching](std::int32_t index)
            {
                switching.bassCrossover = (index / 32) % 2 == 0 ? 0.0f : 120.0f;
                return switching;
            });
            Require(MaxStepBoth(switched, static_cast<std::size_t>(block) * 16) < baseline * 1.3f,
                "Switching centred bass produced a step (click).");
        }

        // ---- Level match for the blind listening test (engine 2.8.0) ----
        // Off, Measured with centred bass and Classic end up equally loud
        // (K-weighted), and nothing is ever turned up.
        double matchedOffDb = 0.0;
        double matchedMeasuredDb = 0.0;
        double matchedClassicDb = 0.0;
        double unmatchedMeasuredDb = 0.0;
        double inputDb = 0.0;
        {
            constexpr std::int32_t block = 480; // 10 ms, 100 blocks per second
            constexpr std::int32_t second = 48000;
            const Buffers noise = MakeNoise(second * 8, 0.1f);
            StateRequest matched = bassOn;
            matched.flags = ssap3::kStateFlagLevelMatch;
            StateRequest matchedOff = matched;
            matchedOff.mode = 0;
            StateRequest matchedClassic = matched;
            matchedClassic.renderer = 1;
            matchedClassic.bassCrossover = 0.0f;
            const Buffers output = Stream(entry, noise, block, [&](std::int32_t index)
            {
                return index < 400 ? matchedOff : (index < 600 ? matched : matchedClassic);
            });
            Require(AllFinite(output), "Level-matched output is not finite and bounded.");
            const auto at = [](double seconds) { return static_cast<std::size_t>(seconds * 48000.0); };
            inputDb = KWeightedDb(noise, at(3.0), at(4.0));
            matchedOffDb = KWeightedDb(output, at(3.0), at(4.0));
            matchedMeasuredDb = KWeightedDb(output, at(4.5), at(6.0));
            matchedClassicDb = KWeightedDb(output, at(6.5), at(8.0));
            const Buffers unmatched = Render(entry, bassOn, MakeNoise(second * 2, 0.1f));
            unmatchedMeasuredDb = KWeightedDb(unmatched, at(1.0), at(2.0));
            Require(std::abs(matchedOffDb - matchedMeasuredDb) < 0.5 && std::abs(matchedOffDb - matchedClassicDb) < 0.5,
                "Level match left Off, Measured and Classic more than 0.5 dB apart.");
            Require(matchedOffDb < inputDb + 0.05 && matchedMeasuredDb < unmatchedMeasuredDb + 0.3,
                "Level match turned a variant up.");
        }

        // Ending the test returns Off to bit-exact pass-through.
        {
            constexpr std::int32_t block = 480;
            StateRequest matchedOff = off;
            matchedOff.flags = ssap3::kStateFlagLevelMatch;
            matchedOff.bassCrossover = 120.0f;
            const Buffers noise = MakeNoise(48000 * 3, 0.1f);
            const Buffers output = Stream(entry, noise, block, [&](std::int32_t index) { return index < 200 ? matchedOff : off; });
            const auto from = static_cast<std::ptrdiff_t>(48000) * 5 / 2; // the gain glides back within 0.5 s
            Require(std::equal(output[0].begin() + from, output[0].end(), noise[0].begin() + from) &&
                    std::equal(output[1].begin() + from, output[1].end(), noise[1].begin() + from),
                "Off is not bit-exact after a level-matched listening test.");
        }

        // ---- Match loudness (engine 2.9.0) ----
        // The rendered stage is brought to the input's K-weighted loudness,
        // for both renderers; loud input is held at -0.3 dBFS by the limiter;
        // Off stays bit-exact; the listening test's level match ignores it.
        double makeupMeasuredDb = 0.0;
        double makeupClassicDb = 0.0;
        double makeupLoudPeak = 0.0;
        {
            constexpr std::int32_t block = 480;
            const auto at = [](double seconds) { return static_cast<std::size_t>(seconds * 48000.0); };
            const Buffers noise = MakeNoise(48000 * 5, 0.1f);
            StateRequest louder = fixed;
            louder.flags = ssap3::kStateFlagMatchLoudness;
            StateRequest louderClassic = louder;
            louderClassic.renderer = 1;
            const Buffers measuredOutput = Stream(entry, noise, block, [&louder](std::int32_t) { return louder; });
            const Buffers classicOutput = Stream(entry, noise, block, [&louderClassic](std::int32_t) { return louderClassic; });
            Require(AllFinite(measuredOutput) && AllFinite(classicOutput), "Match loudness produced non-finite output.");
            const double noiseDb = KWeightedDb(noise, at(3.5), at(5.0));
            makeupMeasuredDb = KWeightedDb(measuredOutput, at(3.5), at(5.0)) - noiseDb;
            makeupClassicDb = KWeightedDb(classicOutput, at(3.5), at(5.0)) - noiseDb;
            const std::string makeupLevel = "Match loudness left the stage more than 0.5 dB from the input's loudness: Measured " +
                std::to_string(makeupMeasuredDb) + " dB, Classic " + std::to_string(makeupClassicDb) + " dB.";
            Require(std::abs(makeupMeasuredDb) < 0.5 && std::abs(makeupClassicDb) < 0.5, makeupLevel.c_str());

            const Buffers loud = MakeNoise(48000 * 3, 0.95f);
            const Buffers loudOutput = Stream(entry, loud, block, [&louder](std::int32_t) { return louder; });
            Require(AllFinite(loudOutput), "Match loudness on loud input produced non-finite output.");
            makeupLoudPeak = PeakFrom(loudOutput, 0);
            const std::string peakMessage = "The match-loudness limiter let a peak above -0.3 dBFS through: " + std::to_string(makeupLoudPeak) + ".";
            Require(makeupLoudPeak <= 0.9661, peakMessage.c_str());
            const std::string ceilingMessage = "The match-loudness limiter held loud input below -0.5 dBFS (ceiling not -0.3 dBFS): " +
                std::to_string(makeupLoudPeak) + ".";
            Require(makeupLoudPeak > 0.944, ceilingMessage.c_str());

            StateRequest offLouder = off;
            offLouder.flags = ssap3::kStateFlagMatchLoudness | ssap3::kStateFlagVoiceFocus | ssap3::kStateFlagMatchTone |
                ssap3::kStateFlagKeepBass;
            const Buffers offOutput = Render(entry, offLouder, noise);
            Require(offOutput[0] == noise[0] && offOutput[1] == noise[1],
                "Off is not bit-exact with match loudness, voice focus, match tone and keep Off's bass selected.");

            // Fixed with match loudness, then Off: bit-exact again after the fade.
            const Buffers backToOff = Stream(entry, noise, block, [&](std::int32_t index) { return index < 200 ? louder : off; });
            const auto from = static_cast<std::ptrdiff_t>(48000) * 5 / 2;
            Require(std::equal(backToOff[0].begin() + from, backToOff[0].end(), noise[0].begin() + from) &&
                    std::equal(backToOff[1].begin() + from, backToOff[1].end(), noise[1].begin() + from),
                "Off is not bit-exact after Fixed with match loudness.");

            // During a level-matched test the flag changes nothing.
            StateRequest matchedOnly = bassOn;
            matchedOnly.flags = ssap3::kStateFlagLevelMatch;
            StateRequest matchedLouder = matchedOnly;
            matchedLouder.flags = ssap3::kStateFlagLevelMatch | ssap3::kStateFlagMatchLoudness;
            const Buffers shortNoise = MakeNoise(48000 * 2, 0.1f);
            const Buffers withoutMakeup = Stream(entry, shortNoise, block, [&matchedOnly](std::int32_t) { return matchedOnly; });
            const Buffers withMakeup = Stream(entry, shortNoise, block, [&matchedLouder](std::int32_t) { return matchedLouder; });
            Require(withoutMakeup[0] == withMakeup[0] && withoutMakeup[1] == withMakeup[1],
                "Match loudness changed the output of a level-matched listening test.");
        }

        // ---- Voice focus (engine 2.9.0) ----
        // A centred source moves to a virtual speaker straight ahead above
        // 700 Hz: it stays centred, keeps its level, and loses the pair's
        // comb filter in the presence region. A one-sided source is untouched,
        // uncorrelated stereo nearly so, and switching it does not click.
        double focusRippleOff = 0.0;
        double focusRippleOn = 0.0;
        double focusMonoDb = 0.0;
        double focusUncorrelatedChange = 0.0;
        ToneBalance focusTone{};
        {
            StateRequest focus = fixed;
            focus.flags = ssap3::kStateFlagVoiceFocus;
            const EarResponse monoOff = MonoImpulseResponse(entry, fixed);
            const EarResponse monoOn = MonoImpulseResponse(entry, focus);
            const std::string centring = "Voice focus moved a centred source off centre: ILD " + std::to_string(IldDb(monoOn)) +
                " dB, ITD " + std::to_string(ItdMs(monoOn)) + " ms.";
            Require(std::abs(IldDb(monoOn)) < 0.5 && std::abs(ItdMs(monoOn)) < 0.03, centring.c_str());
            focusRippleOff = PresenceRippleDb(monoOff.left, 48000.0);
            focusRippleOn = PresenceRippleDb(monoOn.left, 48000.0);
            const std::string ripple = "Voice focus did not smooth a centred source's presence region (1-8 kHz): ripple off " +
                std::to_string(focusRippleOff) + " dB, on " + std::to_string(focusRippleOn) + " dB.";
            Require(focusRippleOn < focusRippleOff, ripple.c_str());
            focusTone = StageTone(monoOn.left, {}, 48000.0);
            const std::string balance = "With voice focus, a centred source's 1/3-octave balance (40 Hz - 12.5 kHz) is outside -8/+6 dB of its mid-range: " +
                std::to_string(focusTone.lowestDb) + " to " + std::to_string(focusTone.highestDb) + " dB.";
            Require(focusTone.lowestDb > -8.0 && focusTone.highestDb < 6.0, balance.c_str());

            constexpr std::int32_t block = 480;
            const auto at = [](double seconds) { return static_cast<std::size_t>(seconds * 48000.0); };
            Buffers mono = MakeNoise(48000 * 2, 0.1f);
            mono[1] = mono[0];
            const Buffers monoNoiseOff = Stream(entry, mono, block, [&fixed](std::int32_t) { return fixed; });
            const Buffers monoNoiseOn = Stream(entry, mono, block, [&focus](std::int32_t) { return focus; });
            focusMonoDb = KWeightedDb(monoNoiseOn, at(1.0), at(2.0)) - KWeightedDb(monoNoiseOff, at(1.0), at(2.0));
            const std::string monoLevel = "Voice focus changed the loudness of a centred source by 1.5 dB or more: " + std::to_string(focusMonoDb) + " dB.";
            Require(std::abs(focusMonoDb) < 1.5, monoLevel.c_str());

            Buffers leftOnly = MakeNoise(48000, 0.1f);
            std::fill(leftOnly[1].begin(), leftOnly[1].end(), 0.0f);
            const Buffers leftOff = Stream(entry, leftOnly, block, [&fixed](std::int32_t) { return fixed; });
            const Buffers leftOn = Stream(entry, leftOnly, block, [&focus](std::int32_t) { return focus; });
            Require(leftOff[0] == leftOn[0] && leftOff[1] == leftOn[1], "Voice focus changed a source on one channel only.");

            const Buffers wide = MakeNoise(48000 * 2, 0.1f);
            const Buffers wideOff = Stream(entry, wide, block, [&fixed](std::int32_t) { return fixed; });
            const Buffers wideOn = Stream(entry, wide, block, [&focus](std::int32_t) { return focus; });
            focusUncorrelatedChange = NormalizedDifference(wideOff[0], wideOn[0]);
            const std::string wideChange = "Voice focus changed uncorrelated stereo by 10 % or more: " + std::to_string(focusUncorrelatedChange) + ".";
            Require(focusUncorrelatedChange < 0.1, wideChange.c_str());

            // Switching it fades (no click), on a centred source.
            constexpr std::int32_t toggleBlock = 256;
            StateRequest still = fixed;
            still.roomMix = 0.0f;
            Buffers tones = MakeTones(toggleBlock * 96);
            tones[1] = tones[0];
            float baseline = 0.0f;
            for (const std::uint32_t flags : {0u, ssap3::kStateFlagVoiceFocus})
            {
                still.flags = flags;
                const Buffers output = Stream(entry, tones, toggleBlock, [&still](std::int32_t) { return still; });
                baseline = std::max(baseline, MaxStepBoth(output, static_cast<std::size_t>(toggleBlock) * 16));
            }
            StateRequest switching = still;
            const Buffers switched = Stream(entry, tones, toggleBlock, [&switching](std::int32_t index)
            {
                switching.flags = (index / 32) % 2 == 0 ? 0u : ssap3::kStateFlagVoiceFocus;
                return switching;
            });
            Require(MaxStepBoth(switched, static_cast<std::size_t>(toggleBlock) * 16) < baseline * 1.3f,
                "Switching voice focus produced a step (click).");
        }

        // ---- Match tone (engine 2.10.0) ----
        // Without it a centred low tone reaches the two ears about 3 dB louder
        // than the same tone on one channel (the pair's two arrivals add in
        // phase). With it the two match, at any stage; a centred tone above
        // the corner, one channel alone, uncorrelated stereo and the classic
        // renderer are unchanged or nearly so, and switching it does not click.
        double toneExcessOff = 0.0;
        double toneExcessOn = 0.0;
        double toneWorstOn = 0.0;
        double toneHighChange = 0.0;
        double toneUncorrelatedChange = 0.0;
        {
            StateRequest matched = fixed;
            matched.flags = ssap3::kStateFlagMatchTone;
            const auto excess = [&entry](const StateRequest& request, double frequency)
            {
                return SineGainDb(entry, request, frequency, 0.2f, 0.2f) - SineGainDb(entry, request, frequency, 0.2f, 0.0f);
            };
            toneExcessOff = excess(fixed, 60.0);
            toneExcessOn = excess(matched, 60.0);
            const std::string buildUp = "A centred 60 Hz tone is not at least 2 dB louder than a one-sided one without match tone: " +
                std::to_string(toneExcessOff) + " dB.";
            Require(toneExcessOff > 2.0, buildUp.c_str());
            toneWorstOn = std::max(std::abs(toneExcessOn), std::abs(excess(matched, 300.0)));
            for (const auto& [azimuth, elevation] : {std::pair{60.0f, 20.0f}, std::pair{10.0f, -30.0f}, std::pair{90.0f, 0.0f}})
            {
                StateRequest other = matched;
                other.speakerAzimuth = azimuth;
                other.speakerElevation = elevation;
                toneWorstOn = std::max(toneWorstOn, std::abs(excess(other, 60.0)));
            }
            const std::string balance = "With match tone a centred low tone (60 Hz at four stages, 300 Hz at +-30 degrees) is 0.5 dB or more "
                "from a one-sided one: worst " + std::to_string(toneWorstOn) + " dB (60 Hz at +-30: " + std::to_string(toneExcessOn) + " dB).";
            Require(toneWorstOn < 0.5, balance.c_str());

            toneHighChange = SineGainDb(entry, matched, 3000.0, 0.2f, 0.2f) - SineGainDb(entry, fixed, 3000.0, 0.2f, 0.2f);
            const std::string high = "Match tone changed a centred 3 kHz tone by 0.3 dB or more: " + std::to_string(toneHighChange) + " dB.";
            Require(std::abs(toneHighChange) < 0.3, high.c_str());

            constexpr std::int32_t block = 480;
            Buffers leftOnly = MakeNoise(48000, 0.1f);
            std::fill(leftOnly[1].begin(), leftOnly[1].end(), 0.0f);
            const Buffers leftOff = Stream(entry, leftOnly, block, [&fixed](std::int32_t) { return fixed; });
            const Buffers leftOn = Stream(entry, leftOnly, block, [&matched](std::int32_t) { return matched; });
            Require(leftOff[0] == leftOn[0] && leftOff[1] == leftOn[1], "Match tone changed a source on one channel only.");

            const Buffers wide = MakeNoise(48000 * 2, 0.1f);
            const Buffers wideOff = Stream(entry, wide, block, [&fixed](std::int32_t) { return fixed; });
            const Buffers wideOn = Stream(entry, wide, block, [&matched](std::int32_t) { return matched; });
            toneUncorrelatedChange = NormalizedDifference(wideOff[0], wideOn[0]);
            const std::string wideChange = "Match tone changed uncorrelated stereo by 5 % or more: " + std::to_string(toneUncorrelatedChange) + ".";
            Require(toneUncorrelatedChange < 0.05, wideChange.c_str());

            StateRequest classic = fixed;
            classic.renderer = 1;
            StateRequest classicMatched = classic;
            classicMatched.flags = ssap3::kStateFlagMatchTone;
            const Buffers classicOff = Stream(entry, wide, block, [&classic](std::int32_t) { return classic; });
            const Buffers classicOn = Stream(entry, wide, block, [&classicMatched](std::int32_t) { return classicMatched; });
            Require(classicOff[0] == classicOn[0] && classicOff[1] == classicOn[1], "Match tone changed the classic renderer.");

            // Switching it fades (no click), on a centred source.
            constexpr std::int32_t toggleBlock = 256;
            StateRequest still = fixed;
            still.roomMix = 0.0f;
            Buffers tones = MakeTones(toggleBlock * 96);
            tones[1] = tones[0];
            float baseline = 0.0f;
            for (const std::uint32_t flags : {0u, ssap3::kStateFlagMatchTone})
            {
                still.flags = flags;
                const Buffers output = Stream(entry, tones, toggleBlock, [&still](std::int32_t) { return still; });
                baseline = std::max(baseline, MaxStepBoth(output, static_cast<std::size_t>(toggleBlock) * 16));
            }
            StateRequest switching = still;
            const Buffers switched = Stream(entry, tones, toggleBlock, [&switching](std::int32_t index)
            {
                switching.flags = (index / 32) % 2 == 0 ? 0u : ssap3::kStateFlagMatchTone;
                return switching;
            });
            Require(AllFinite(switched), "Switching match tone produced non-finite output.");
            Require(MaxStepBoth(switched, static_cast<std::size_t>(toggleBlock) * 16) < baseline * 1.3f,
                "Switching match tone produced a step (click).");
        }

        // ---- Keep Off's bass (engine 2.11.0) ----
        // Below the 250 Hz split the output is the input's own bass, as Off
        // plays it: a side (L = -R) bass keeps its level instead of
        // cancelling at the ears, a one-sided bass stays on its side, and
        // steady tones keep the input's level across the split (the make-up
        // then matches each tone, so what is left is how flat the two halves
        // sum). Far above the split nothing changes. It needs match loudness
        // and is ignored without it and in a level-matched test; Off stays
        // bit-exact (checked with the match-loudness tests) and switching it
        // does not click.
        double keepSideOff = 0.0;
        double keepSideOn = 0.0;
        double keepCrosstalkOff = 0.0;
        double keepCrosstalkOn = 0.0;
        double keepWorstCentred = 0.0;
        double keepWorstOneSided = 0.0;
        double keepHighChange = 0.0;
        {
            StateRequest louder = fixed;
            louder.flags = ssap3::kStateFlagMatchLoudness;
            StateRequest kept = louder;
            kept.flags = ssap3::kStateFlagMatchLoudness | ssap3::kStateFlagKeepBass;

            keepSideOff = SineGainDb(entry, louder, 50.0, 0.2f, -0.2f);
            keepSideOn = SineGainDb(entry, kept, 50.0, 0.2f, -0.2f);
            const std::string side = "Keep Off's bass: a side (L = -R) 50 Hz tone is not within 0.5 dB of the input (" +
                std::to_string(keepSideOn) + " dB), or the stage alone does not cancel it by 3 dB (" + std::to_string(keepSideOff) + " dB).";
            Require(std::abs(keepSideOn) < 0.5 && keepSideOff < -3.0, side.c_str());

            // Far ear over near ear for a 50 Hz tone on the left channel only.
            const auto crosstalkDb = [&entry](StateRequest request)
            {
                request.roomMix = 0.0f;
                constexpr std::int32_t block = 256;
                constexpr std::int32_t frames = block * 200;
                const Buffers tone = MakeSine(frames, 50.0, 0.2f, 0.0f);
                const Buffers output = Stream(entry, tone, block, [&request](std::int32_t) { return request; });
                const auto from = static_cast<std::size_t>(frames) / 2;
                const double nearEar = ChannelRms(output[0], from, static_cast<std::size_t>(frames));
                const double farEar = ChannelRms(output[1], from, static_cast<std::size_t>(frames));
                return 20.0 * std::log10(std::max(farEar, 1.0e-12) / std::max(nearEar, 1.0e-12));
            };
            keepCrosstalkOff = crosstalkDb(louder);
            keepCrosstalkOn = crosstalkDb(kept);
            const std::string crosstalk = "Keep Off's bass: a one-sided 50 Hz tone reaches the other ear at " + std::to_string(keepCrosstalkOn) +
                " dB (want below -25 dB; the stage alone: " + std::to_string(keepCrosstalkOff) + " dB, want above -3 dB).";
            Require(keepCrosstalkOn < -25.0 && keepCrosstalkOff > -3.0, crosstalk.c_str());

            for (const double frequency : {50.0, 100.0, 160.0, 200.0, 250.0, 315.0, 400.0, 630.0, 1000.0})
            {
                keepWorstCentred = std::max(keepWorstCentred, std::abs(SineGainDb(entry, kept, frequency, 0.2f, 0.2f)));
                keepWorstOneSided = std::max(keepWorstOneSided, std::abs(SineGainDb(entry, kept, frequency, 0.2f, 0.0f)));
            }
            const std::string flat = "Keep Off's bass: across the split (50 Hz-1 kHz) a centred tone is " + std::to_string(keepWorstCentred) +
                " dB from the input (want below 1 dB) and a one-sided tone " + std::to_string(keepWorstOneSided) + " dB (want below 1.5 dB).";
            Require(keepWorstCentred < 1.0 && keepWorstOneSided < 1.5, flat.c_str());

            keepHighChange = SineGainDb(entry, kept, 3000.0, 0.2f, 0.2f) - SineGainDb(entry, louder, 3000.0, 0.2f, 0.2f);
            const std::string high = "Keep Off's bass changed a centred 3 kHz tone by 0.2 dB or more: " + std::to_string(keepHighChange) + " dB.";
            Require(std::abs(keepHighChange) < 0.2, high.c_str());

            // Ignored without match loudness, and in a level-matched test.
            constexpr std::int32_t block = 480;
            const Buffers wide = MakeNoise(48000 * 2, 0.1f);
            StateRequest keepOnly = fixed;
            keepOnly.flags = ssap3::kStateFlagKeepBass;
            const Buffers plainOutput = Stream(entry, wide, block, [&fixed](std::int32_t) { return fixed; });
            const Buffers keepOnlyOutput = Stream(entry, wide, block, [&keepOnly](std::int32_t) { return keepOnly; });
            Require(plainOutput[0] == keepOnlyOutput[0] && plainOutput[1] == keepOnlyOutput[1],
                "Keep Off's bass changed the output without match loudness.");
            StateRequest matchedOnly = bassOn;
            matchedOnly.flags = ssap3::kStateFlagLevelMatch;
            StateRequest matchedKept = matchedOnly;
            matchedKept.flags = ssap3::kStateFlagLevelMatch | ssap3::kStateFlagMatchLoudness | ssap3::kStateFlagKeepBass;
            const Buffers matchedOutput = Stream(entry, wide, block, [&matchedOnly](std::int32_t) { return matchedOnly; });
            const Buffers matchedKeptOutput = Stream(entry, wide, block, [&matchedKept](std::int32_t) { return matchedKept; });
            Require(matchedOutput[0] == matchedKeptOutput[0] && matchedOutput[1] == matchedKeptOutput[1],
                "Keep Off's bass changed the output of a level-matched listening test.");

            // Switching it fades (no click), on tones with a side bass below the split.
            constexpr std::int32_t toggleBlock = 256;
            StateRequest still = louder;
            still.roomMix = 0.0f;
            Buffers tones = MakeTones(toggleBlock * 96);
            for (std::size_t frame = 0; frame < tones[0].size(); ++frame)
            {
                const double bass = std::sin(2.0 * 3.141592653589793 * 75.0 * static_cast<double>(frame) / 48000.0);
                tones[0][frame] = 0.5f * tones[0][frame] + static_cast<float>(0.15 * bass);
                tones[1][frame] = 0.5f * tones[1][frame] - static_cast<float>(0.12 * bass);
            }
            float baseline = 0.0f;
            for (const std::uint32_t flags : {ssap3::kStateFlagMatchLoudness, ssap3::kStateFlagMatchLoudness | ssap3::kStateFlagKeepBass})
            {
                still.flags = flags;
                const Buffers output = Stream(entry, tones, toggleBlock, [&still](std::int32_t) { return still; });
                baseline = std::max(baseline, MaxStepBoth(output, static_cast<std::size_t>(toggleBlock) * 16));
            }
            StateRequest switching = still;
            const Buffers switched = Stream(entry, tones, toggleBlock, [&switching](std::int32_t index)
            {
                switching.flags = (index / 32) % 2 == 0 ? ssap3::kStateFlagMatchLoudness
                                                        : ssap3::kStateFlagMatchLoudness | ssap3::kStateFlagKeepBass;
                return switching;
            });
            Require(AllFinite(switched), "Switching keep Off's bass produced non-finite output.");
            Require(MaxStepBoth(switched, static_cast<std::size_t>(toggleBlock) * 16) < baseline * 1.3f,
                "Switching keep Off's bass produced a step (click).");
        }

        // Real-time headroom: 10 s at 48 kHz in 10 ms blocks with the head
        // turning continuously (filters rebuilt and crossfaded every block),
        // centred bass on and the level match running (the heaviest case).
        double realTimeFactor = 0.0;
        {
            constexpr std::int32_t block = 480;
            constexpr std::int32_t blocks = 1000;
            Buffers tones = MakeTones(block * blocks);
            Buffers output{std::vector<float>(tones[0].size()), std::vector<float>(tones[1].size())};
            StateRequest moving = tracked;
            moving.bassCrossover = 120.0f;
            moving.flags = ssap3::kStateFlagLevelMatch | ssap3::kStateFlagVoiceFocus | ssap3::kStateFlagMatchTone;
            WriteState(moving);
            Plugin plugin(entry);
            LARGE_INTEGER frequency{};
            QueryPerformanceFrequency(&frequency);
            long long ticks = 0;
            for (std::int32_t index = 0; index < blocks; ++index)
            {
                if (index % 2 == 0) // the app writes the pose at about 50 Hz
                {
                    moving.yawDegrees = 1.8f * static_cast<float>(index);
                    WriteState(moving);
                }
                LARGE_INTEGER started{};
                LARGE_INTEGER finished{};
                QueryPerformanceCounter(&started);
                plugin.Process(tones, output, index * block, block);
                QueryPerformanceCounter(&finished);
                ticks += finished.QuadPart - started.QuadPart;
            }
            Require(AllFinite(output), "Continuous head motion produced non-finite output.");
            realTimeFactor = static_cast<double>(ticks) / static_cast<double>(frequency.QuadPart) / 10.0;
            Require(realTimeFactor < 0.25, "The renderer needs more than 25 % of one core in real time.");
        }

        StateRequest reset{};
        WriteState(reset);
        FreeLibrary(library);
        DeleteFileW(g_statePath.c_str());

        std::cout << "SSAP3 spatializer tests passed. fixed RMS delta=" << fixedDifference
                  << ", tracked RMS delta=" << trackedDifference << std::endl
                  << "HRIR at -30 deg: ILD=" << ild30 << " dB, ITD=" << itd30 << " ms; at -90 deg: ILD="
                  << IldDb(leftSide) << " dB, ITD=" << ItdMs(leftSide) << " ms; front/back=" << frontBackDb
                  << " dB" << std::endl
                  << "Stage tone: bass=" << tone.bassDb << " dB, 1/3-octave range " << tone.lowestDb << " to "
                  << tone.highestDb << " dB; classic at -30 deg: ILD=" << IldDb(classicLeft) << " dB, ITD="
                  << ItdMs(classicLeft) << " ms" << std::endl
                  << "Loudness vs input=" << loudnessDb << " dB, head-sweep step ratio=" << sweepRatio
                  << ", real-time factor=" << realTimeFactor << std::endl
                  << "Centred bass: crossover deviation=" << crossoverDeviationDb << " dB, 50 Hz ear difference off="
                  << bassSideOff << " on=" << bassSideOn << ", stage bass=" << bassTone.bassDb << " dB" << std::endl
                  << "Level match (K-weighted dB): input=" << inputDb << ", Off=" << matchedOffDb << ", Measured+bass="
                  << matchedMeasuredDb << " (unmatched " << unmatchedMeasuredDb << "), Classic=" << matchedClassicDb
                  << std::endl
                  << "Original (upstream Fixed) vs ported upstream engine: max sample difference=" << originalMaxDifference
                  << " (vs +/-30 deg: " << originalOtherAngleDifference << "), loudness vs input=" << originalLoudnessDb
                  << " dB (K-weighted)" << std::endl
                  << "Match loudness vs input (K-weighted dB): Measured=" << makeupMeasuredDb << ", Classic=" << makeupClassicDb
                  << ", loud-input peak=" << makeupLoudPeak << std::endl
                  << "Voice focus: centred-source presence ripple off=" << focusRippleOff << " dB, on=" << focusRippleOn
                  << " dB; balance " << focusTone.lowestDb << " to " << focusTone.highestDb << " dB (bass " << focusTone.bassDb
                  << " dB); centred loudness change=" << focusMonoDb << " dB; uncorrelated change=" << focusUncorrelatedChange
                  << std::endl
                  << "Match tone: centred minus one-sided at 60 Hz off=" << toneExcessOff << " dB, on=" << toneExcessOn
                  << " dB (worst of 4 stages and 300 Hz: " << toneWorstOn << " dB); centred 3 kHz change=" << toneHighChange
                  << " dB; uncorrelated change=" << toneUncorrelatedChange << std::endl
                  << "Keep Off's bass: side 50 Hz off=" << keepSideOff << " dB, on=" << keepSideOn << " dB; one-sided 50 Hz far ear off="
                  << keepCrosstalkOff << " dB, on=" << keepCrosstalkOn << " dB; worst across the split centred=" << keepWorstCentred
                  << " dB, one-sided=" << keepWorstOneSided << " dB; centred 3 kHz change=" << keepHighChange << " dB" << std::endl;
        return 0;
    }
    catch (const std::exception& exception)
    {
        if (!g_statePath.empty())
        {
            DeleteFileW(g_statePath.c_str());
        }
        std::cerr << "FAILED: " << exception.what() << std::endl;
        return 1;
    }
}
