<p align="center">
  <img src="assets/ssap3-mark.png" width="112" alt="SSAP3 logo">
</p>

<h1 align="center">SSAP3</h1>

<p align="center">
  <b>Spatial Sound for AirPods Pro 3</b>: a head-tracked, computer-anchored
  soundstage and AirPods controls for Windows 11.
</p>

<p align="center">
  <a href="LICENSE"><img alt="GPL-3.0-or-later" src="https://img.shields.io/badge/license-GPL--3.0--or--later-5965F2"></a>
  <img alt="Windows 11 x64" src="https://img.shields.io/badge/Windows-11%20x64-0078D4">
  <img alt="Status: in development" src="https://img.shields.io/badge/status-in%20development-F5A524">
</p>

> [!IMPORTANT]
> SSAP3 is under active development on the `development/ssap3` branch and has
> **not been released**. `DEVELOPMENT_STATUS.md` is the authoritative,
> dated record of what is implemented, what is tested, and what has been
> verified on real AirPods Pro 3 hardware.

SSAP3 turns ordinary Windows playback into a virtual pair of speakers fixed
in front of your monitor. As you turn your head, the sound stays where the
speakers are, as if it came from the room and not from inside your head.
SSAP3 also gives you the AirPods controls that Windows lacks: listening
modes, battery, and conversation-aware mode switching.

## Security first

SSAP3 **never** asks you to turn off Secure Boot, enable Test Mode, disable
Memory Integrity or Defender, or trust a self-signed certificate. That is a
deliberate break from the upstream project (see `SECURITY_AUDIT.md`).

Features are offered in tiers:

| Tier | Needs | Features |
| --- | --- | --- |
| Driverless | Nothing beyond the app | Battery, in-ear and lid status from Bluetooth LE advertisements; the tray app; diagnostics |
| System-wide audio (opt-in) | Equalizer APO host, enabled only after explicit consent | The binaural soundstage for shared-mode Windows audio |
| AAP | A **Microsoft-signed** SSAP3 profile driver | Listening modes (ANC, Transparency, Adaptive), AACP battery, conversation awareness, head tracking |

Windows has no user-mode API for the classic Bluetooth L2CAP channel that
AirPods use for control and motion data, so the AAP tier needs a small
kernel driver. Until that driver is production-signed through Microsoft
attestation signing, SSAP3 shows those features as **unavailable** and says
why. It does not weaken your PC to enable them. Developers can test a
locally signed driver on their **own development machine** with the
separate tools in `tools/dev/`.

## Privacy

- No accounts, cloud services, analytics, telemetry or advertising.
- The app, driver and DSP contain no network code.
- Audio, microphone, motion data and Bluetooth identifiers never leave the
  computer.
- Diagnostic reports are created only when you ask, are saved locally, and
  are redacted by default.
- Blind listening test results are saved only when you press Reveal, to
  `%LocalAppData%\SSAP3\ListeningTests`. They hold your choices and
  soundstage values, no device or user identifiers.

## Project layout

| Path | Component |
| --- | --- |
| `src/SSAP3.App` | SSAP3 Control Center: WPF tray app (`SSAP3.exe`) |
| `src/SSAP3.Core` | Protocol, motion and state logic (no I/O, unit-tested) |
| `src/SSAP3.Platform.Windows` | Bluetooth LE, driver client, audio endpoint integration |
| `src/SSAP3.Diagnostics` | Local, redacted support reports (`SSAP3-Diagnostics.exe`) |
| `src/SSAP3.TransportProbe` | Developer tool for AACP transport tests |
| `driver/Ssap3Aap` | KMDF AACP profile driver (`ssap3aap.sys`) |
| `audio/SSAP3Spatializer` | SSAP3 Spatial Engine: real-time binaural renderer |
| `installer` | Setup, uninstall and system-integrity verification |
| `tests` | Unit, simulated and randomized-input tests |

Build and test instructions are in [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).
Installation and removal are covered in [docs/INSTALL.md](docs/INSTALL.md).

## Known limitations

- AirPods Pro 3 support is **not hardware-verified** yet. See
  `HARDWARE_COMPATIBILITY.md`.
- Apple does not document the AirPods motion stream. SSAP3 decodes it from
  community research (the RTBuddy SensorDataWX message: a Q15 attitude
  quaternion; yaw is the twist about gravity; pitch and roll after a guided
  nod calibration). Independent projects confirmed that layout on other
  AirPods models. SSAP3's tests parse synthetic packets in it and match the
  published start/stop commands byte for byte, but the stream has **never
  been seen from AirPods Pro 3**. Until it has, the decoder is labelled
  unverified. Details: `HARDWARE_COMPATIBILITY.md`, *Motion protocol*.
- WASAPI exclusive-mode and ASIO streams bypass endpoint effects, so SSAP3
  cannot process them.
- Classic Bluetooth cannot carry A2DP stereo and the AirPods microphone at the
  same time. Use another microphone for calls and games.
- The soundstage uses measured HRTFs from a generic dummy head (MIT KEMAR).
  It is not personalised, and it does not give you Apple's Personalized
  Spatial Audio or use an ear scan.
- The Punch and Immersive presets are starting points from common mixing
  practice, not measured optima. The blind listening test matches loudness
  with a standard weighting (ITU-R BS.1770), which is close to, but not the
  same as, how loud each setting sounds to you.
- The Original preset reproduces SoundStage's own Fixed mode (Classic
  renderer, ±38°, full room, bass not centred), which a test checks against
  a port of upstream's code. Like upstream, it is quieter than Off. SSAP3
  does not copy upstream's driver setup: test-signing, a root certificate,
  and refusing to install with Secure Boot on.
- **Match Off's loudness** raises the stage to the measured (K-weighted)
  loudness of the unprocessed sound, with a peak limiter at −0.3 dBFS. It
  does not change the tone, and the limiter can soften very loud peaks.
  **Voice focus** moves the centred part of the mix to a virtual speaker
  straight ahead (Measured renderer). It is estimated from the correlation
  between the channels, so it can briefly move a correlated instrument as
  well. **Match Off's tone** (Measured renderer) takes out the extra bass,
  up to 3 dB, that the virtual speaker pair gives centred sound, by as much
  as the bass is shared by both channels. All three are on by default and
  can be switched off, and Original turns them off. None of them makes
  SSAP3 sound the same as Apple's spatial audio.

## License and credits

SSAP3 is licensed under [GPL-3.0-or-later](LICENSE). It is derived from
SoundStage for AirPods, and its protocol work builds on the GPL LibrePods
ecosystem. Full attribution is in [THIRD_PARTY.md](THIRD_PARTY.md).

AirPods and Apple are trademarks of Apple Inc. SSAP3 is an independent
project, not affiliated with or endorsed by Apple.
