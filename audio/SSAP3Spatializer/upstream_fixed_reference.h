// Test-only reference: the Fixed mode of the engine SSAP3 was forked from.
//
// Ported from SoundStage 0.4.0 (capriqqw/soundstage-for-airpods, upstream
// commit 114143c, audio/SoundStageSpatializer/soundstage_spatializer.cpp,
// engine 2.4.0), GPL-3.0-or-later like the rest of this fork. Only the Fixed path is
// kept: the state file, the VST plumbing and the head-tracked yaw/pitch input
// are removed. In Fixed mode upstream forces yaw and pitch to 0, so the
// smoothing below always stays at 0; it is kept so the maths reads like the
// original. The DSP arithmetic is otherwise unchanged, including the order of
// operations, so the smoke test can check that SSAP3's Classic renderer at
// SoundstagePresets.Original produces the same output.
//
// Not part of the plug-in: only spatializer_smoke.cpp includes it.

#pragma once

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <memory>

namespace upstream
{
class FixedReference
{
public:
    explicit FixedReference(float sampleRate)
        : sampleRate_(sampleRate),
          state_(std::make_unique<State>())
    {
        ResetDsp();
    }

    void Process(const float* const* inputs, float* const* outputs, std::int32_t frameCount)
    {
        float targetYaw = 0.0f;   // Fixed: upstream sets both to 0
        float targetPitch = 0.0f;
        targetYaw = std::clamp(targetYaw, -120.0f, 120.0f);
        targetPitch = std::clamp(targetPitch, -45.0f, 45.0f);
        const auto blockSeconds = static_cast<float>(frameCount) / sampleRate_;
        const auto smoothing = 1.0f - std::exp(-blockSeconds / 0.055f);
        smoothedYaw_ += WrapDegrees(targetYaw - smoothedYaw_) * smoothing;
        smoothedPitch_ += (targetPitch - smoothedPitch_) * smoothing;

        // Upstream: "A moderately large +/- 38 degree stage".
        const auto leftSource = CalculateParameters(-38.0f - smoothedYaw_);
        const auto rightSource = CalculateParameters(38.0f - smoothedYaw_);
        const auto elevationGain = std::clamp(1.0f + (smoothedPitch_ / 45.0f) * 0.035f, 0.965f, 1.035f);

        auto& s = *state_;
        for (std::int32_t frame = 0; frame < frameCount; ++frame)
        {
            const float inputLeft = inputs[0][frame];
            const float inputRight = inputs[1][frame];
            s.delayLeft[delayWriteIndex_] = inputLeft;
            s.delayRight[delayWriteIndex_] = inputRight;

            const float leftToLeft = FilterContribution(
                ReadDelay(s.delayLeft, leftSource.delayLeft), leftLowPass_[0], leftSource.alphaLeft);
            const float leftToRight = FilterContribution(
                ReadDelay(s.delayLeft, leftSource.delayRight), leftLowPass_[1], leftSource.alphaRight);
            const float rightToLeft = FilterContribution(
                ReadDelay(s.delayRight, rightSource.delayLeft), rightLowPass_[0], rightSource.alphaLeft);
            const float rightToRight = FilterContribution(
                ReadDelay(s.delayRight, rightSource.delayRight), rightLowPass_[1], rightSource.alphaRight);

            const auto earlyRoom = CalculateEarlyReflections();
            const auto lateRoom = ProcessRoom(0.5f * (inputLeft + inputRight));
            constexpr float kDirectTrim = 0.65f;
            constexpr float kEarlyRoomMix = 0.285f;
            constexpr float kLateRoomMix = 0.16f;
            outputs[0][frame] = SoftLimit(
                (leftToLeft * leftSource.gainLeft + rightToLeft * rightSource.gainLeft) * kDirectTrim * elevationGain +
                earlyRoom[0] * kEarlyRoomMix +
                lateRoom[0] * kLateRoomMix);
            outputs[1][frame] = SoftLimit(
                (leftToRight * leftSource.gainRight + rightToRight * rightSource.gainRight) * kDirectTrim * elevationGain +
                earlyRoom[1] * kEarlyRoomMix +
                lateRoom[1] * kLateRoomMix);

            delayWriteIndex_ = (delayWriteIndex_ + 1) % kDelayBufferSize;
        }
    }

private:
    static constexpr float kPi = 3.14159265358979323846f;
    static constexpr int kDelayBufferSize = 32768;
    static constexpr int kRoomLineCount = 4;
    using DelayLine = std::array<float, kDelayBufferSize>;

    struct RenderParameters
    {
        float gainLeft;
        float gainRight;
        float delayLeft;
        float delayRight;
        float alphaLeft;
        float alphaRight;
    };

    // About 640 KB, so it lives on the heap like upstream's `new Spatializer()`.
    struct State
    {
        DelayLine delayLeft{};
        DelayLine delayRight{};
        std::array<DelayLine, kRoomLineCount> roomDelay{};
    };

    std::array<float, 2> CalculateEarlyReflections()
    {
        const auto& s = *state_;
        const auto tap = [this](const DelayLine& buffer, float milliseconds)
        {
            return ReadDelay(buffer, milliseconds * sampleRate_ / 1000.0f);
        };

        const float rawLeft =
            tap(s.delayLeft, 3.7f) * 0.34f +
            tap(s.delayRight, 4.9f) * 0.21f -
            tap(s.delayLeft, 6.1f) * 0.16f +
            tap(s.delayRight, 8.3f) * 0.15f +
            tap(s.delayLeft, 10.7f) * 0.13f -
            tap(s.delayRight, 13.9f) * 0.10f +
            tap(s.delayLeft, 17.3f) * 0.09f +
            tap(s.delayRight, 22.9f) * 0.07f;
        const float rawRight =
            tap(s.delayRight, 4.1f) * 0.34f +
            tap(s.delayLeft, 5.3f) * 0.21f -
            tap(s.delayRight, 6.7f) * 0.16f +
            tap(s.delayLeft, 8.9f) * 0.15f +
            tap(s.delayRight, 11.3f) * 0.13f -
            tap(s.delayLeft, 14.9f) * 0.10f +
            tap(s.delayRight, 18.7f) * 0.09f +
            tap(s.delayLeft, 24.1f) * 0.07f;
        return {BandLimitReflection(rawLeft, 0), BandLimitReflection(rawRight, 1)};
    }

    float BandLimitReflection(float input, int channel)
    {
        const float lowPassAlpha = 1.0f - std::exp(-2.0f * kPi * 4800.0f / sampleRate_);
        const float bassAlpha = 1.0f - std::exp(-2.0f * kPi * 140.0f / sampleRate_);
        earlyRoomLowPass_[channel] += lowPassAlpha * (input - earlyRoomLowPass_[channel]);
        earlyRoomBass_[channel] += bassAlpha * (earlyRoomLowPass_[channel] - earlyRoomBass_[channel]);
        return earlyRoomLowPass_[channel] - earlyRoomBass_[channel];
    }

    std::array<float, 2> ProcessRoom(float input)
    {
        auto& s = *state_;
        const float bassAlpha = 1.0f - std::exp(-2.0f * kPi * 160.0f / sampleRate_);
        roomInputBass_ += bassAlpha * (input - roomInputBass_);
        input -= roomInputBass_;

        std::array<float, kRoomLineCount> delayed{};
        for (int line = 0; line < kRoomLineCount; ++line)
        {
            delayed[line] = s.roomDelay[line][roomIndex_[line]];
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
            s.roomDelay[line][roomIndex_[line]] = input * inputPolarity[line] + feedback[line] * kFeedback;
            roomIndex_[line] = (roomIndex_[line] + 1) % roomLength_[line];
        }

        return {(a + b - c - d) * kMatrixScale, (a - b + c - d) * kMatrixScale};
    }

    RenderParameters CalculateParameters(float azimuthDegrees) const
    {
        const auto azimuth = WrapDegrees(azimuthDegrees);
        const auto radians = azimuth * kPi / 180.0f;
        const auto side = std::sin(radians);
        const auto rear = std::max(0.0f, -std::cos(radians));
        const auto lateral = std::abs(side);

        const auto itdSamples = lateral * 0.00067f * sampleRate_;
        const auto farEarGain = 0.59f - 0.19f * lateral - 0.06f * rear;
        const auto nearEarGain = 0.72f + 0.14f * lateral - 0.04f * rear;
        const auto farCutoff = std::clamp(7600.0f - 4800.0f * lateral - 1700.0f * rear, 1500.0f, 7600.0f);
        const auto nearCutoff = std::clamp(16500.0f - 3500.0f * rear, 9000.0f, 18000.0f);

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

    float LowPassAlpha(float cutoff) const
    {
        return 1.0f - std::exp(-2.0f * kPi * cutoff / sampleRate_);
    }

    float ReadDelay(const DelayLine& buffer, float delaySamples) const
    {
        const auto clamped = std::clamp(delaySamples, 0.0f, static_cast<float>(kDelayBufferSize - 3));
        const auto whole = static_cast<int>(clamped);
        const auto fraction = clamped - static_cast<float>(whole);
        const auto newerIndex = (delayWriteIndex_ - whole + kDelayBufferSize) % kDelayBufferSize;
        const auto olderIndex = (newerIndex - 1 + kDelayBufferSize) % kDelayBufferSize;
        return buffer[newerIndex] * (1.0f - fraction) + buffer[olderIndex] * fraction;
    }

    static float FilterContribution(float input, float& state, float alpha)
    {
        state += alpha * (input - state);
        return state;
    }

    static float SoftLimit(float value)
    {
        return std::clamp(value, -1.0f, 1.0f);
    }

    static float WrapDegrees(float value)
    {
        while (value > 180.0f)
        {
            value -= 360.0f;
        }
        while (value < -180.0f)
        {
            value += 360.0f;
        }
        return value;
    }

    // Upstream calls this when the mode changes; here it is the start state.
    void ResetDsp()
    {
        constexpr std::array<float, kRoomLineCount> roomSeconds{0.0197f, 0.0239f, 0.0293f, 0.0329f};
        for (int line = 0; line < kRoomLineCount; ++line)
        {
            roomLength_[line] = std::clamp(static_cast<int>(roomSeconds[line] * sampleRate_), 3, kDelayBufferSize);
        }
        delayWriteIndex_ = 0;
        smoothedYaw_ = 0.0f;
        smoothedPitch_ = 0.0f;
    }

    float sampleRate_;
    std::unique_ptr<State> state_;
    float smoothedYaw_ = 0.0f;
    float smoothedPitch_ = 0.0f;
    std::array<float, 2> leftLowPass_{};
    std::array<float, 2> rightLowPass_{};
    std::array<float, 2> earlyRoomLowPass_{};
    std::array<float, 2> earlyRoomBass_{};
    std::array<float, kRoomLineCount> roomDamping_{};
    std::array<int, kRoomLineCount> roomIndex_{};
    std::array<int, kRoomLineCount> roomLength_{};
    float roomInputBass_ = 0.0f;
    int delayWriteIndex_ = 0;
};
} // namespace upstream
