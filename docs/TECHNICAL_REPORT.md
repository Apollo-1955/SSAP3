# SSAP3 technical report: audio engine, motion acquisition and tracking

Status as of 2026-11-13, branch `development/ssap3`. This report separates
what was **verified on real hardware**, what was **tested in software**, and
what is **blocked**. Simulated results are never reported as real tracking.

## 1. Summary

| Area | State |
| --- | --- |
| Fixed soundstage | **Working on the development PC.** Verified by a listening test with AirPods Pro 3 through the Equalizer APO host. |
| Tracked mode, simulated motion | **Working in software, end to end.** The simulator feeds the real decoder, estimator and tracking-state manager. The UI labels it **SIMULATED**. |
| Tracked mode, AirPods sensors over SSAP3's driver | **Implemented, blocked on Microsoft signing.** The driver package is submission-ready (`driver/SIGNING.md`). The motion decoder follows the published protocol but is unverified on AirPods Pro 3. |
| Tracked mode, companion device | **Implemented on Windows** (authenticated, encrypted, tested over loopback). No real companion app exists yet. One hardware question is open (§3.3). |
| Pitch and roll | **Implemented** with a guided nod calibration. Tested with simulated mountings. |
| HRTF rendering | Two renderers, switchable while listening (§5.5):<br>- **Measured:** HRIR convolution (MIT KEMAR dummy head), interpolated across 710 directions, crossfaded on every update and timbre-corrected;<br>- **Classic:** the earlier parametric model.<br>Both add a compact room and render full 3-D head orientation. The first listening test of the uncorrected measured renderer (engine 2.6.0) was negative (thin, harsh or muffled, wrong space). Engine 2.7.0 adds the timbre correction and the switch. **Heard on AirPods Pro 3 and judged good** (Fixed mode, subjective, 2026-11-14). SOFA import is not implemented. |

## 2. Motion access on Windows (measured on the development PC)

`SSAP3-TransportProbe --investigate` runs these checks read-only. It sends
nothing to the AirPods, and its output is redacted.

| Check | Result |
| --- | --- |
| User-mode L2CAP socket (`AF_BTH`, `BTHPROTO_L2CAP`) | **Refused**: Winsock error 10044, socket type not supported |
| AirPods SDP records (8) | Motion is only on **AAP, L2CAP PSM `0x1001`**. Other services: GATT over BR/EDR (ATT), UARP firmware update, Hands-Free (RFCOMM channel 7), AVRCP, A2DP sink. **No RFCOMM, LE or HID path to motion.** |
| RFCOMM services (uncached) | none returned |
| Bluetooth LE | the AirPods have **no paired LE identity** on Windows |
| HID interfaces from Bluetooth or Apple | none |
| Windows sensor platform (accelerometer, gyrometer, orientation) | **0 sensors** |
| AAP service node | a raw PDO (`RawDeviceOK`) with no driver. Its device interface **cannot be opened** (error 50, `ERROR_NOT_SUPPORTED`) |

**Conclusion.** No documented user-mode interface carries the motion data.
L2CAP PSM `0x1001` needs a kernel profile driver: SSAP3's own driver (needs
Microsoft's signature) or the third-party MagicAAP driver. MagicAAP's own
users report it needs **Test Mode** because it is not signed, so SSAP3 does
not use it.

## 3. Driver-independent architectures

### 3.1 Evaluated

| Option | Outcome |
| --- | --- |
| Windows Bluetooth, BLE/GATT, HID, sensor APIs | Not viable (§2) |
| Existing signed driver | None found that exposes AAP to user mode. MagicAAP requires Test Mode. |
| User-mode Bluetooth stack on a radio rebound to Microsoft's WinUSB (internal Intel AX201, or a dedicated USB dongle) | Technically possible without Test Mode. But Windows Bluetooth is off while it runs, the AirPods must be re-paired, all audio must be routed through SSAP3, and it adds a large attack surface that parses untrusted radio input. **Not implemented; the owner chose not to take this route.** |
| Companion device | **Implemented** (§3.2) |
| Webcam head tracking | Offered and declined by the owner (not AirPods sensors) |

### 3.2 Companion implementation

The protocol is documented in `docs/COMPANION_PROTOCOL.md`, and the code is in
`src/SSAP3.Core/Motion/Companion`.

- SSAP3 connects out, only to local or private addresses.
- Both sides prove the pairing key with HMAC-SHA256. Records are AES-256-GCM
  with an HKDF session key and strictly increasing counters.
- Records are fixed-size and validated, and the sender is rate-limited.
- The pairing key is stored with DPAPI.
- Companion clock offsets are mapped by tracking the fastest packet, so
  network jitter does not reach the estimator.
- The source reconnects with exponential backoff.
- `SSAP3-TransportProbe --companion-sim` is a working simulated companion
  (localhost only, always flagged simulated).

Two companion kinds are defined:

- **Head orientation:** for example Apple's documented `CMHeadphoneMotionManager`
  on iOS or macOS.
- **AirPods attitude:** for a Linux bridge using BlueZ's user-mode L2CAP,
  decoded by SSAP3's own decoder.

### 3.3 Open hardware question

AirPods accept one AAP control connection. Windows opens none without SSAP3's
driver, so a companion can hold it. **Unverified:** whether AirPods Pro 3 stay
connected to the companion while Windows streams A2DP audio to them. This
decides whether the companion route can give head tracking during PC
playback.

## 4. Orientation processing

| Component | What it does | Tests |
| --- | --- | --- |
| `SensorDataWx` and `ProtobufReader` | A total, bounded protobuf parser for the AAP sensor channel | byte-exact against 6 published commands, malformed inputs, 200 000 randomized inputs |
| `DeviceMotionReport` | Q15 attitude with the implied `w`, rotation rate, gravity | encoding, rejection of invalid vectors |
| `DeviceMotionOrientationDecoder` | Yaw = twist about gravity (independent of the ear fit). Pitch and roll after the nod calibration, with the axis saved in the bud's frame and rejected if the fit changed. Handles the sign ambiguity and re-anchors on discontinuities. | arbitrary mountings, nodding while turning, sign flips, bud switches, clock resets |
| `HeadPoseEstimator` (existing) | Reference calibration and recentering, timestamped One-Euro SLERP smoothing, outlier rejection, hold → lost → return to centre, resume blending, drift correction | existing tests and 50 000 hostile samples |
| `TrackingStatusEvaluator` | One explicit state: Off / Fixed / Unavailable (with reason) / Starting / Live / Degraded / Lost / Recovering, plus a simulated flag and a real-tracking flag | state tests and a full simulated dropout cycle |
| Audio engine (C++) | Validated shared state; block-wise SLERP toward the target; ease to centre when stale; HRIR filters rebuilt per block while the head moves, with an output crossfade; crossfaded mode changes | NaN, Inf, stale, HRIR cue and click tests in CI (§5) |

No prediction is applied. With 50 Hz input, light One-Euro smoothing and the
engine's short time constant, extrapolating would mainly amplify noise.
Measured input-to-render latency on hardware will decide whether a bounded
predictor is worth adding.

## 5. Spatial audio engine

The renderer rotates the two virtual speakers into the head frame with the
full head quaternion (yaw, pitch, roll). The measured renderer convolves each
speaker with **measured head-related impulse responses** for its
head-relative direction and applies a fitted stage timbre correction. Early
reflections and a short late room follow. The earlier parametric model (ITD,
level and low-pass approximations) remains selectable as **Classic** (§5.5).

### 5.1 Dataset and offline conversion

- **Data:** MIT KEMAR, diffuse-field equalized set (Gardner and Martin, MIT
  Media Lab, 1994; citation and terms in `THIRD_PARTY.md`). It has 710
  directions from -40° to +90° elevation, measured on a dummy head at
  44.1 kHz: 368 on the right half plus their mirror images.
- **Conversion** (`tools/hrtf/HrirTableBuilder`) runs at build time on a
  developer PC, never in `audiodg.exe`. It:
  - validates every file;
  - confirms from the data which side is the right ear;
  - aligns each response to its onset and stores the onset separately;
  - truncates to 96 taps (99.02 % of the energy kept at worst);
  - normalises to diffuse-field unit power;
  - writes `ssap3_hrir_data.h`, recording the archive's SHA-256.
- **In the engine:** the table is compiled in. `static_assert`s check its
  layout, so a malformed table fails the build.

### 5.2 Rendering (audio thread: no allocation, locks or I/O)

1. **Lookup.** Bilinear weights over the measured grid: the two nearest
   elevation rings, and the two nearest azimuths on each. That gives up to
   four measurements.
   - The left half is the mirror image with the ears swapped. KEMAR's median
     plane is identical for both ears, so there is no seam at 0° or 180°.
   - The 50° ring is measured every 8°, so its right half stops at 176°.
     Between 176° and 184° the lookup blends the 176° response with its
     mirror image; at 180° each counts half.
   - A seam probe over the whole sphere (every elevation, both ears, a
     0.01° step every 0.25°) changes a filter by at most 0.8 %.
   - Below -40° there are no measurements; those directions use the -40°
     ring.
2. **Blend.** The four onset-aligned responses are blended, and their onsets
   (the ITD) are blended separately. This avoids the comb filtering that
   blending unaligned responses causes.
3. **Resample to the device rate.** A Blackman-windowed sinc with 16 zero
   crossings per side, tabulated at 128 phases and interpolated.
   - The same kernel applies the fractional part of the onset, so sub-sample
     ITD changes carry no interpolation loss. (A cubic interpolator was tried
     first; it lost up to 2.5 dB at 15 kHz, varying with the fraction.)
   - At 44.1 kHz the measurements are reproduced exactly.
   - Up to 235 kHz the whole response fits in 512 taps. Above that it is
     faded out after about 1.3 ms (at 384 kHz), which costs some bass (§5.3).
4. **Update without clicks.** Filters are rebuilt only when a speaker's
   head-relative direction moves more than 0.02° from the direction they
   were built for. The new set goes into a second bank, and that block's
   output crossfades linearly from the old filters to the new ones. Head
   turns, recentring glides and stage changes therefore never step the
   output.
5. **Timbre correction (engine 2.7.0).** The offline builder fits six biquads
   (a low shelf at 133 Hz, +8.8 dB, and five peaking filters) to the ±30°
   stage's power response. See `tools/hrtf/README.md` for the fitting rules.
   - The engine designs the biquads at the device rate and runs them in
     double precision on the measured direct path, alike for both ears.
   - ITD is unchanged, and ILD changes by at most 0.2 dB at 0–90°
     (0.9 dB at 150°).

   | Band | Before correction | After |
   | --- | --- | --- |
   | 20–100 Hz | -9 to -6 dB | within ±0.5 dB |
   | 1.3 kHz | -2.9 dB | +0.1 dB |
   | 2 kHz | +2.0 dB | +1.8 dB |
   | 4 kHz | +2.6 dB | +0.2 dB |
   | 8 kHz | -9.9 dB (pinna notch) | -3.8 dB (filled only partly on purpose) |

   Values are relative to the 200 Hz – 8 kHz mean, smoothed to 1/3 octave.

   The bass loss is a measurement artifact, not a head effect: the
   diffuse-field average of all 710 directions is flat to ±0.3 dB from
   300 Hz to 15 kHz but falls 9 dB by 20 Hz, because 128-tap responses
   cannot hold low frequencies.
6. **Level.** The measured renderer's trim is 0.35. That gives centred
   (mono) bass at ±30° a peak gain of 0.84 after the bass is restored, the
   same headroom as the classic renderer (0.82). Distance gain, room,
   intensity, the 25 ms mode crossfade, input sanitising, the output limiter
   and the bit-exact Off path are unchanged.

Cost at 48 kHz: four 106-tap FIRs per sample (eight during a crossfade),
SSE, plus about 10 000 multiply-adds per filter rebuild.

In CI (run #19), with the head turning continuously in 10 ms blocks, the
engine used **1.3 % of one core**. In the same run:

- the full renderer (room on) was **4.4 dB below the input** for broadband
  noise;
- a head sweep plus two abrupt jumps stepped the output by **0.998×** the
  largest step of a stationary head (limit 1.3×);
- **no clicks** were detected.

### 5.3 Measured cues

These are interaural level difference (ILD, right minus left) and time
difference (ITD, onset at 15 % of peak) of the rendered responses, at
48 kHz.

- The table comes from the design check: a C# port of the same algorithm,
  run on the generated table.
- The C++ engine measured itself in CI (run #19, `spatializer_smoke.cpp`)
  and agreed to the reported precision:
  - -30°: ILD -9.49 dB, ITD -0.229 ms;
  - -90°: ILD -14.86 dB, ITD -0.688 ms;
  - front/back: 4.93 dB.
- CI asserts ranges around these values.
- These are engine 2.6.0 values. The 2.7.0 timbre correction:
  - leaves the ITD unchanged;
  - moves the ILD by at most 0.2 dB (0.9 dB at 150°);
  - lowers the front/back difference to 3.75 dB, because the 8 kHz notch is
    partly filled.

  CI run #23 confirmed this: -30° measures 9.51 dB / 0.229 ms, and -90°
  measures 14.78 dB / 0.688 ms.

| Head-relative direction | ILD | ITD (right ear leads) |
| --- | --- | --- |
| 0° (ahead) | 0.00 dB | 0.000 ms |
| +30° | +9.5 dB | +0.229 ms |
| +90° | +14.9 dB | +0.688 ms |
| +150° | +6.8 dB | +0.271 ms |
| 180° (behind) | 0.00 dB | 0.000 ms |

- The left side mirrors these exactly.
- The front (0°) is about 4.9 dB stronger than the back (180°).
- At 44.1, 96 and 192 kHz the cues agree with 48 kHz at every direction
  above:
  - ILD within 0.01 dB;
  - ITD within 0.022 ms, which is one sample of the onset measure;
  - energy (corrected for the rate) within 0.2 %.
- At 384 kHz the faded tail costs about 3 dB at 200 Hz.
- At 8 and 16 kHz (hands-free profile rates) the band-limited responses
  keep the ITD, but the ILD at 30° and 90° shrinks to 6.6–9.5 dB because the
  high frequencies are gone.

### 5.4 Limitations

- **One generic head.** KEMAR is a dummy head. Front/back and elevation cues
  vary between listeners, and nothing here is personalised. It has nothing
  to do with Apple's Personalized Spatial Audio.
- **Ambiguous far-ear onsets.** The far-ear onset of a few directions near
  90° is ambiguous in the data: it jumps from 32 to 28 samples between 90°
  and 95°. Blends there are slightly coloured. The transition is continuous:
  a 0.01° step changes the filter by at most 0.5 %.
- **Elevation.** No data below -40°.
- **SOFA import is not implemented.** A different dataset needs the offline
  converter extended. Any SOFA/HDF5 parser belongs there (ADR-5), never in
  the engine.
- **The timbre correction fits one stage.** It is fitted to the default ±30°
  stage at 0° elevation with the head forward. Other stage widths and head
  turns keep their own colouration, as real speakers do.
- **Listening results.** Engine 2.6.0 (measured, uncorrected) was heard on
  AirPods Pro 3 on 2026-11-14. The user found it worse than the classic
  renderer:
  - thinner bass;
  - harsh or muffled tone;
  - space that felt wrong.

  The first two match the measured deviations in step 5 above. Engine 2.7.0
  was heard on 2026-11-14 in Fixed mode. The user compared it with Classic
  using the switch and found **Measured good**. This is a subjective
  listening test by one person, not a measurement.

  Spatial impressions from a generic head vary from person to person, which
  is why the classic renderer stays one click away (§5.5). Head-tracked
  rendering is still unverified, because it needs the signed driver.

### 5.5 Renderer choice

Settings → Soundstage → **Renderer**: *Measured* (the default) or *Classic*.

- **How it is sent:** the app writes the choice into the shared record at
  offset 20, previously reserved. Older apps wrote 0 there, which means
  Measured, so the v2 layout is unchanged. The engine rejects the whole
  record for any other value.
- **No clicks when switching:** both renderers run every sample, so the
  newly selected one has no cold start. A change crossfades over one audio
  block. CI checks this with a measured → classic → measured switch.
- **Cost:** CI run #23 measured **1.1 % of one core** at 48 kHz, with both
  renderers active and the head turning continuously.
- **The engine's own measurements (CI run #23):**
  - measured renderer: stage bass -0.4 dB relative to the mid-range;
    1/3-octave bands from 40 Hz to 12.5 kHz within -4.3/+1.3 dB;
  - ILD/ITD at -30°: -9.51 dB / -0.229 ms; at -90°: -14.78 dB / -0.688 ms;
  - front/back: 3.75 dB;
  - classic renderer at -30°: ILD -8.2 dB, ITD -0.333 ms;
  - level for broadband noise: 5.8 dB below the input (1.4 dB lower than
    2.6.0, which keeps headroom for the restored bass);
  - head sweep and renderer switches: no clicks.

### 5.6 Centred bass (engine 2.8.0)

Settings → Soundstage → **Keep bass centred**, on by default at 120 Hz
(60–160 Hz, in 5 Hz steps). In a mixing room the kick and bass sit in the
middle and hit both ears together, and speakers place little below about
120 Hz. The AirPods Pro 3 listening guide this feature follows gives the same advice. The
engine had been sending bass through the same speaker cues as everything
else. For a bass that is hard-panned in the mix, that gave a lopsided,
roomy low end.

- **Crossover:** fourth-order Linkwitz-Riley. Each half is two identical
  RBJ Butterworth biquads (Q = 1/√2), in double precision, transposed
  direct form II. LR4 low-pass plus high-pass sums to an all-pass: flat
  magnitude, and the same phase in both ears.
- **What each ear gets:**
  - above the crossover, HP4 of the renderer's full output (direct path at
    distance gain, plus room), per ear;
  - below it, LP4 of the **mid of the direct path**, ½(direct L + direct R)
    × distance gain. Both ears get the same signal, with no room.
- **Why the direct path's mid and not the input:** it has the renderer's
  own level, timbre correction and delay. That means the two halves meet
  at the crossover with matched gain and phase, with no estimate needed.
  What is lost below the crossover is the interaural difference and the
  room. That is the point of the feature.
- **Always running:** both renderers' "plain" and "centred" outputs are
  computed every sample, so switching either the renderer or the bass
  never starts a filter cold. The bass blend ramps over 25 ms.
- **Wire format:** offset 52 (`bassCrossoverHz`, previously reserved). 0 =
  off; otherwise 60–160 Hz. Any other value rejects the whole record (bit-exact
  pass-through). Older apps wrote 0 there, so the v2 layout is unchanged.
- **Default:** settings saved before 2.8.0 have no `KeepBassCentred`, so
  they load with it on. This changes how Fixed mode sounds for existing
  users. The checkbox turns it off.

### 5.7 Punch and Immersive presets

Two buttons on the Soundstage tab. They only set the existing controls and
keep the chosen renderer:

| Preset | Angle | Distance | Height | Room | Intensity | Bass centred |
| --- | --- | --- | --- | --- | --- | --- |
| Punch | ±30° | 1.0 m | 0° | 0.2 | 100 % | below 120 Hz |
| Immersive | ±45° | 1.5 m | +10° | 1.0 | 100 % | below 100 Hz |

- Punch keeps room reflections low, because reflections soften attack.
  It stays at 1 m: closer raises the direct level (distance gain up to
  1.5×) and eats clipping headroom.
- Immersive sounds quieter than Punch, because the speakers are further
  away. That is why the listening test level-matches (§5.8).
- These values follow common mixing practice. They are **not** a
  measurement of what sounds best, and nobody has listened to them yet.

**Original** (added after 2.8.0, engine unchanged) is the Fixed mode of the
project SSAP3 was forked from: SoundStage 0.4.0, engine 2.4.0, upstream
commit `114143c`. The owner asked for that feature "exactly with its same
setup". Unlike Punch and Immersive it also sets the renderer, because
upstream only had one:

| Preset | Renderer | Angle | Distance | Height | Room | Intensity | Bass centred |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Original | Classic | ±38° | 1.0 m | 0° | 1.0 | 100 % | no |

Why these values reproduce upstream:

- Upstream's Fixed mode sets yaw and pitch to 0 and renders two sources at
  −38° and +38° with the parametric model. That is: an ITD of
  lateral × 0.67 ms; far-ear gain 0.59 − 0.19·lateral − 0.06·rear and
  near-ear gain 0.72 + 0.14·lateral − 0.04·rear; and one-pole head-shadow
  low-passes. The direct path is trimmed by 0.65, and the room is added as
  0.285 × early reflections plus 0.16 × a 4-line FDN. The output is clamped
  to ±1.
- SSAP3's Classic renderer is that model with elevation terms added
  (height brightness, a far-ear cutoff clamp raised from 7.6 to 8.8 kHz, and
  cos(elevation) on the ITD). At 0° elevation and ±38° none of them change
  anything. The far-ear cutoff is 4.6 kHz, inside both clamps. At 1 m the
  distance gain is 1; room 1.0 gives the same 0.285 and 0.16 mixes; and
  with the crossover at 0 the centred-bass blend is 0.
- The only differences left are float rounding (SSAP3 computes the angle
  from a head-relative vector, and sums in a different order) and SSAP3's
  25 ms fade-in from Off. Upstream instead resets its DSP and switches at
  once.
- **Smoke test.** `audio/SSAP3Spatializer/upstream_fixed_reference.h` is a
  test-only port of upstream's Fixed path, attributed and GPL-3.0. It keeps
  upstream's arithmetic and drops only the state file and VST plumbing.
  `spatializer_smoke.cpp` streams noise and tones through both, at 48 and
  44.1 kHz in 480- and 128-sample blocks. It requires a maximum sample
  difference below 1e-4 from 50 ms on, and that ±30° does *not* match.
  It prints the difference and the original's K-weighted loudness against
  the input. **CI run #53:** the largest difference was 9.4e-7, which is
  float rounding (about −107 dB relative to the noise's 0.2 peak); ±30°
  differs by 0.086.
- **Setup.** Upstream's Fixed mode runs as a VST plug-in in Equalizer APO,
  post-mix on the AirPods endpoint, and the app turns Windows Sonic off
  first. SSAP3 does the same (§6, S-23 to S-28). Upstream's driver
  installer turns on test-signing, adds its certificate to the machine's
  Root and TrustedPublisher stores, and refuses to run with Secure Boot on.
  That serves the head-tracking driver, not the Fixed sound, and SSAP3
  does not copy it (§6).
- Upstream has no loudness make-up, so Original is as much quieter than Off
  as upstream is: 6.19 dB K-weighted on broadband noise (run #53). The
  Measured renderer at ±30° measures −5.83 dB on plain RMS.

### 5.8 Blind listening test with level match

Settings → **Listening test**. SSAP3 plays the friend who switches
settings out of sight.

- **Variants:** Off, and Fixed with Measured or Classic, each with or
  without centred bass (2 to 5 of them). Every Fixed variant uses the
  listener's own angle, distance, height, room, intensity and crossover.
  Head tracked is not offered: it needs real tracking (not available on
  this PC), and a moving source cannot be compared blind against fixed ones.
- **Shuffle:** Fisher-Yates with `RandomNumberGenerator.GetInt32`, so every
  order is equally likely and the letters cannot be predicted from the
  pick order.
- **Which do you prefer?** For each of **bass, sub-bass, treble and
  clarity** the listener picks the letter they prefer, or "No preference"
  when they cannot hear a difference. Playing a letter and choosing one are
  separate, so a choice never changes what is playing. **Reveal** locks the
  choices and shows the winner for each sound, how many sounds each letter
  won and the letter preferred most (or a tie). It saves this as JSON in
  `%LocalAppData%\SSAP3\ListeningTests`. The file holds the choices, the
  variant names and the stage values. No device name, address or user
  name.
  - The first 2.8.0 build instead scored each letter 1–10 with sliders on
    the guide's 12 rows. The owner asked for forced preferences on
    2026-12-07, and named the four sounds. Choosing between letters is
    easier than rating each one on its own scale, and a preference is what
    a blind A/B test is for.
- **Override, not a setting:** the test replaces the state the service
  publishes. It does not change `settings.json`. The main window's
  Off/Fixed/Tracked buttons are disabled meanwhile. Closing Settings,
  pressing End test or exiting SSAP3 returns the saved mode. On exit the
  service writes the saved state as its last record.
- **Why the engine level-matches:** louder sounds better in a quick
  comparison, and the variants differ by several dB. Only the engine
  hears the audio, and it has no channel back to the app, so the engine
  matches levels itself when flag bit 0 at offset 84 is set:
  - It runs all five variants' outputs through ITU-R BS.1770 K-weighting.
    The weighting uses RBJ designs whose parameters reproduce the
    standard's 48 kHz coefficients, so every device rate gets the same
    curve. Each variant is computed as it would sound at the current
    intensity, d + (w − d) · intensity.
  - The mean square is gated at 1e-8 (about −80 dB) so silence does not
    count. It is a running mean for the first 3 s, then an exponential
    average over 3 s.
  - The playing variant is attenuated to the quietest one:
    gain = √(E_quietest / E_playing), clamped to at most 1. **Nothing is
    ever turned up.** The gain glides with a 30 ms time constant in double
    precision, so it can return exactly to 1.
  - While the flag is set Off is not bypassed: it is processed at mix 0
    so its gain can follow. Once the flag clears and the gain is exactly
    1, the bit-exact bypass returns.
  - Unknown flag bits reject the whole record.
- **Cost:** the level match adds 5 × 2 × 2 biquads per sample. The
  real-time test runs with everything on: both renderers, centred bass,
  the level match and continuous head motion.
- **The engine's own measurements (CI run #48, `2a68412`):**
  - crossover flatness: a centred tone at 40, 80, 120, 160 and 240 Hz
    changes level by at most **0.024 dB** with centred bass on (limit 0.3);
  - a 50 Hz tone from the left input only, room on: the ear difference
    RMS(L − R) / RMS(L + R) drops from **0.20** without centred bass to
    **0.0057** with it;
  - with centred bass the stage's bass is −0.46 dB relative to the
    mid-range (−0.39 dB without). ILD and ITD above the crossover are
    unchanged;
  - level match on 8 s of noise, K-weighted: input −17.93 dB; Off
    −24.13 dB, Measured with centred bass −24.12 dB (−23.85 dB
    unmatched), Classic −24.13 dB. All three are **within 0.012 dB**.
    Off is turned down by about 6 dB in a test, because the processed
    variants are that much quieter than the input;
  - bit-exact Off after a test ends; no click when centred bass is toggled;
  - cost with everything on and the head turning: **1.8 % of one core**
    (2.7.0: 1.1 %);
  - all earlier measurements (cues, stage tone, classic renderer, level
    for broadband noise −5.83 dB) match run #23 to the precision reported
    there. Without centred bass the stage is unchanged.
- **Not verified by listening.** Engine 2.8.0 was installed on the
  development PC on 2026-12-07 (the run #48 DLL, digest-verified). Nobody
  has listened to centred bass, the presets or the test on AirPods Pro 3 yet.
- **The first 2.8.0 app crashed when Settings opened.** WPF builds the
  window's controls in XAML order. The bass crossover slider has Minimum 60,
  so setting it moves the slider's value from 0 up to 60 and raises
  ValueChanged during `InitializeComponent`. The handler ran before
  `LoadFromSettings`, reached controls declared later in the XAML that were
  still null, and threw a `NullReferenceException`. Windows' Application
  log recorded it, from `ApplyStageFromControls` up to
  `MainWindow.OpenSettings`. `_loading` now starts as `true`, so the handlers
  ignore everything until the saved settings are loaded. The fixed app was
  reinstalled the same day (15:11). Settings now opens with the new
  controls, checked through UI Automation on the installed build. No
  automated test builds the WPF windows, so the CI runs did not catch this.

### 5.9 Match loudness (engine 2.9.0)

The owner asked for Fixed to have "much more punchy" bass, sub-bass,
treble and voices. The largest measurable difference between Fixed and Off
is level: the stage is about 6 dB quieter (run #48: −5.83 dB RMS for
Measured at ±30°; run #53: −6.19 dB K-weighted for Original). At equal
spectrum a quieter playback sounds thinner, because hearing's
equal-loudness contours (ISO 226) flatten as level rises. Bass and treble
lose the most.

- **Flag bit 1 at offset 84** (`kStateFlagMatchLoudness`). Settings →
  Soundstage → "Match Off's loudness", on by default. Settings saved
  before 2.9.0 load with it on.
- **Measurement:** the input (dry) and the rendered stage before make-up
  (wet) go through the same K-weighting biquads as the level match (§5.8),
  summed over both channels. Blocks whose input is below the 1e-8 gate do
  not count. A running mean for the first 3 s, then an exponential average
  over 3 s.
- **Gain:** g = √(E_dry / E_wet), clamped to 0.5–4 (−6 to +12 dB),
  gliding with τ = 0.15 s in double precision. Only the wet is scaled:
  out = (dry + (wet · g − dry) · mix) · levelGain. The intensity blend
  therefore mixes two signals of equal loudness.
- **Peak limiter:** stereo-linked (one gain from max(|L|, |R|)), ceiling
  0.891 (−1 dBFS), instant attack, 80 ms exponential release, no
  look-ahead and so no added latency. It runs only while make-up is on or
  its gain is still below 1. The existing final clamp still follows.
- **Ignored during a level-matched listening test** (bit 0 set): the test
  already turns every variant down to the quietest, and make-up would fight
  it.
- **Off stays bit-exact.** Off is bypassed as before. After Fixed with
  make-up, the bypass returns once the 25 ms fade-out ends.
- **Across a bypass** the gain is kept as the starting point for the next
  Fixed session. Only its measurement restarts.
- **Not a tone change:** it adds no EQ. The level rises to Off's, so the
  stage's own tone (§5.3) is unchanged.
- **CI run #56 (`c842afc`), K-weighted on 5 s of noise, measured from
  3.5 s:**
  - the stage ends **+0.025 dB** from the input with Measured and
    **+0.014 dB** with Classic (it was −5.83 dB RMS without make-up; the
    limit is 0.5 dB);
  - on noise at 0.95 the peak is held at **0.891**;
  - Off is bit-exact with both new flags set, and again from 2.5 s after
    Fixed with make-up;
  - a level-matched listening test gives identical output with or without
    the flag.
- **Not verified by listening.**

### 5.10 Voice focus (engine 2.9.0, Measured renderer)

A voice mixed to the centre is the same signal in both channels. Through a
virtual ±30° pair each ear receives it twice: once from the near speaker
and about a quarter of a millisecond later from the far one (Woodworth's
spherical-head formula gives 0.26 ms). That sum is a comb filter, with its
first notch near 2 kHz, in the presence region. A real room fills the notch
with reflections; earphones do not. A centre speaker, as in a cinema,
avoids it because each ear gets one arrival. These are textbook estimates;
the smoke test measures the real ripple (below).

- **Flag bit 2 at offset 84** (`kStateFlagVoiceFocus`). Settings →
  Soundstage → "Voice focus (Measured)", on by default, greyed out with
  Classic. The engine ignores it for Classic, so Original (Classic) is
  unaffected either way.
- **Extraction, per sample:**
  1. second-order Butterworth high-pass at 700 Hz on L and R (for the
     similarity only);
  2. one-pole averages over 30 ms of LL, RR and LR of those;
  3. similarity s = 2⟨LR⟩ / (⟨LL⟩ + ⟨RR⟩), clamped to 0–1: 1 for an
     identical signal, 0 for one-sided, uncorrelated or out-of-phase sound;
  4. the upper mid u = m − LP₄(m), where m = ½(L + R) and LP₄ is a
     fourth-order Linkwitz-Riley low-pass at 700 Hz;
  5. centre c = s² · blend · u. Squaring keeps partly correlated, wide
     material mostly on the pair;
  6. sides = input − c per channel, so sides + centre = input exactly.
- **Why m − LP₄(m) and not a high-pass of m:** whatever the centre does
  not take stays on the pair, which is the complement of the centre
  filter. For a second-order high-pass that complement falls only 6 dB per
  octave, so about half of a voice at 2 kHz stayed on the pair and
  interfered with the centre speaker. With m − LP₄(m) the pair keeps the
  low-pass itself: −12 dB at 1.4 kHz, −18 dB at 2 kHz.
- **Centre correction (`kCentreEq`):** the 0° response has a different
  tone from the ±30° pair, and the stage correction (§5.3) was fitted to
  the pair. `tools/hrtf/HrirTableBuilder` now fits three peaking filters
  (0.50 dB RMS residual) that give the centre speaker the pair's 1/3-octave
  power response from 500 Hz to 16 kHz, after the same broadband level
  match as CentreGain. They run on the centre speaker's feed only, before
  its HRIR; the stage correction then flattens everything alike. The rows
  were computed with the tool's code from the header's own taps and
  `kScale`, which are exactly the tool's inputs. A regeneration from the
  KEMAR archive was not run, because the archive is not on the development
  PC.
- **Rendering:** the sides go through the pair's HRIRs as before. The
  centre goes through an HRIR at 0° azimuth, at the stage's height. It is
  placed like the pair (world-anchored, converted to head-relative with
  the current orientation), so with real tracking it would stay at the
  screen. It is scaled
  by **CentreGain** = √(pair filter energy / centre filter energy) over
  both ears, clamped to 0.25–4. Above 700 Hz the pair's two arrivals add in
  power on average, so this keeps a centred voice at the same level. It is
  recomputed with every filter rebuild, and crossfades with the filters.
- **Fades** over 25 ms when switched, like centred bass.
- **With it off** the centre is exactly 0 and the sides are the input,
  so the output is 2.8.0's. Below 700 Hz nothing moves; centred bass (§5.6)
  handles the low end.
- **Cost:** one more convolution per ear (three per ear, six during a
  filter crossfade), seven biquads and three averages per sample.
- **First build failed in CI** (run for `edcd548`): with the
  second-order split and no centre correction, a centred impulse's
  1–8 kHz ripple got larger, not smaller. An offline model of the left ear
  built from the header's HRIRs, stage correction and onsets reproduced it
  (12.5 dB with focus vs 8.8 dB without, at 48 kHz, room off). It then
  compared alternatives. A fourth-order high-pass alone was worse
  (15.7 dB), and m − LP₄(m) alone was about neutral (8.7 dB). m − LP₄(m)
  with the centre correction gave 5.2 dB, with the tone at −3.7/+3.3 dB
  and the K-weighted loudness +0.3 dB. That is what `c842afc` builds.
  These are model numbers; the smoke test measures the engine itself.
- **CI run #56 (`c842afc`), the engine itself, at 48 kHz:**
  - a centred impulse, room off, left ear: 1–8 kHz ripple **8.77 dB
    without voice focus, 5.21 dB with it**;
  - 1/3-octave balance with it **−3.67 to +3.35 dB** (limit −8/+6);
  - the source stays centred (ILD < 0.5 dB, ITD < 0.03 ms);
  - centred noise, room on: loudness changes by **+0.27 dB**;
  - uncorrelated noise changes by **0.05 %** (normalised difference), and
    a left-only source is bit-identical with or without voice focus;
  - no click when it is switched;
  - real-time factor **0.018** with everything on and the head turning.

  The offline model had predicted 8.81 / 5.22 dB and −3.7/+3.3 dB.
  Earlier measurements (cues, stage tone, centred bass, level match,
  Original within 9.4e-7 of upstream) are unchanged from runs #48 and #53.
- **Installed on the development PC, 2026-12-07 19:09:** the run #56 zip
  was digest-verified, and the update log is clean. Through UI Automation
  on the installed build, both checkboxes are present and ticked.
- **Not verified by listening.**
- **Limits:** the estimate is broadband above 700 Hz, not per frequency
  band. Two different correlated instruments in one 30 ms window move
  partly to the centre; squaring the similarity keeps that small. It does
  not personalise the HRTF and is not Apple's method, which is unpublished.

### 5.11 What 2.9.0 cannot do

The owner also asked for the result to be "1:1 like the apple spitual
audio" and to "use the sennsors in the airpods and the the high quality
drrivers". None of these can be delivered on this PC, and SSAP3 does not
pretend otherwise:

- **1:1 Apple:** Apple's renderer is proprietary. Its Personalized Spatial
  Audio uses an HRTF fitted from an ear scan, and its head tracking runs on
  the AirPods' own processor. SSAP3 uses a generic dummy head (MIT KEMAR)
  and cannot reproduce either.
- **The AirPods' motion sensors:** reading them needs SSAP3's kernel
  driver (§2, §3). With Secure Boot on, Windows loads it only with a
  Microsoft signature. SSAP3 never enables test mode or weakens Secure
  Boot to get around that, so Tracked mode still has no real sensor data.
- **"High quality drivers"** (the AirPods' speakers and the Bluetooth
  link): Windows picks the Bluetooth codec, and the AirPods endpoint on
  this PC runs at 48 kHz, 16-bit, 2 channels. SSAP3 processes in 32-bit
  float in Equalizer APO, post-mix, and has no control over the codec or
  the earbuds' drivers.

### 5.12 Listening result for 2.9.0, and centred bass build-up

**User report (2026-12-08):** with 2.9.0 installed, at the default stage and
with both new features on, the owner found that "Off still sounds more punchy
and overall sounds better than the fixed soundstage".

**Measured on this PC.** `tools/dev/EngineLab/PunchLab` loads the installed
DLL (SHA-256 `F726BB4A…`) with a private state file and renders synthetic test
music (kick, snare, hi-hats, bass line, a sung vowel, a hard-left arpeggio, a
wide pad). Relative to Off, at matched loudness:

| | Sub | Bass | Low-mid | Mid | Presence | Air | Kick click |
|---|---|---|---|---|---|---|---|
| Fixed, the owner's settings | +0.2 | +0.2 | −1.7 | −2.9 | −3.6 | −4.2 | −4.3 |
| Room 0 | +0.1 | +0.2 | −1.8 | −3.4 | −3.9 | −4.4 | −4.5 |

- The room is not the cause.
- The limiter takes about 1.1 dB off kick peaks, and only on a mastering-limited
  copy (−9 LUFS).
- The cause shows with noise, with make-up and voice focus off:
  - **centred noise (L = R) comes out 3.0 dB hotter below 250 Hz than one-sided
    or uncorrelated noise**;
  - those two are flat within about 1.5 dB.

**Why.** Each ear hears both virtual speakers. For a centred signal the two
arrivals add as amplitudes, |Hn + Hf|², which at low frequency, where Hn ≈ Hf,
is twice their power sum. Above a corner set by the interaural delay they drift
out of phase and average to the power sum. `StageEq.Fit` flattens the power sum
(|Hn|² + |Hf|²)/2, which is right only for uncorrelated sound. Music's low end
is almost all centred, so Match loudness keeps the bass at Off's level and
leaves everything above about 800 Hz 3–4 dB down.

`tools/dev/EngineLab/MidModel` computes the build-up from the HRIR table:
- −3.0 dB at low frequency for every azimuth from 10° to 90°;
- fitted within 0.09–0.18 dB by a −3 dB low shelf, Q about 0.65, at
  455 / (θ + sin θ) Hz (436 Hz at 30°).

Applying that shelf to the input's mid ahead of the engine changes the table
above to: mid −0.2, presence −0.7, air −1.4, kick click −1.5 dB; bass +0.1 dB.

That fixed shelf would also cut one-sided and wide bass by 3 dB: at low
frequency the pair turns everything into mid. A fix should therefore scale the
cut by how correlated the bass is: gain 1/√(1 + s), with
s = 2⟨LR⟩ / (⟨LL⟩ + ⟨RR⟩) below the corner. Built as engine 2.10.0 (§5.13).

### 5.13 Match tone and a higher limiter ceiling (engine 2.10.0)

The owner approved the fix ("Yes, build it", 2026-12-08). It has its own
checkbox, "Match Off's tone", on by default, so it can be compared by ear.

**Why 1/√(1 + s) is exact at low frequency.** There Hn ≈ Hf = H, so each ear
gets H·(L + R) = 2H·mid and the side cancels. With the stage EQ the pair's
power sum is 1, so |H|² = ½ and the ear power is 2⟨mid²⟩. Split the bass into
a common part of power C and uncorrelated parts of power U on each channel.
Off plays C + U per ear; the pair plays 2C + U. A gain g on the mid makes them
equal when g² = (C + U)/(2C + U) = 1/(1 + s), with s = C/(C + U), which is
2⟨LR⟩/(⟨LL⟩ + ⟨RR⟩). This holds for any such mix and for panned bass.

**Engine (`ssap3_spatializer.cpp`, flag bit 3, Measured renderer):**
- the pair's input (after voice focus has taken out its centre) is low-passed
  at the corner (second-order Butterworth, both channels), and ⟨LL⟩, ⟨RR⟩ and
  ⟨LR⟩ are averaged over 100 ms;
- s is clamped to 0–1, and the share (1 − 1/√(1 + s)) / (1 − 1/√2) of a
  −3.0103 dB RBJ low shelf (Q 0.65, a gain of exactly 1/√2) is applied to the
  mid. Both pair channels get the same cut, so the side, the room, the
  centre speaker and the classic renderer are unchanged;
- the corner is the fitted value for the speakers' lateral angle,
  asin(sin az · cos el), interpolated in log frequency between the elevation-0
  fits at 10°, 20° … 90° (1554, 755, 436, 336, 275, 245, 218, 206, 212 Hz).
  MidModel fits at ±10–30° elevation agree within about 15 %;
- the filters and averages run on every sample, and the share fades over
  25 ms, so switching never starts a filter cold. With the flag off the cut is
  exactly 0, so the output is 2.9.0's.

**Limiter.** The ceiling is now −0.3 dBFS (0.966) instead of −1 dBFS. Off
plays a master's own peaks unchanged (the test master peaks at −0.2 dBFS),
so for such material the stage is no hotter than Off. Measured by replaying the output stage on a
mastering-limited copy (−9 LUFS) of the test music: the limiter is busy in 32 %
of 5 ms windows instead of 60 %, and the kick is −0.2 dB instead of −0.7 dB
from Off. A 40 ms release was also tried; it changed little and modulates the
gain within one cycle of a 41 Hz bass note, so the release stays 80 ms.

**Prototype on the real engine (measured on this PC, 2.9.0 DLL `F726BB4A…`
with the correction replayed ahead of it in C#, PunchLab `adaptive`).**
- Centred minus one-sided sine, both ears, dB, before / after:

  | Stage | 60 Hz | 0.7 × corner | At the corner |
  |---|---|---|---|
  | ±30°, 0° (corner 436 Hz) | 2.95 / −0.05 | 2.32 / 0.01 | 1.64 / 0.14 |
  | ±60°, +20° (261 Hz) | 2.88 / −0.09 | 2.34 / 0.04 | 1.68 / 0.18 |
  | ±10°, −30° (1796 Hz) | 3.00 / −0.01 | 2.28 / −0.03 | 1.73 / 0.22 |
  | ±90°, 0° (212 Hz) | 2.91 / −0.04 | 2.37 / 0.06 | 1.64 / 0.14 |
  | ±20°, +10° (772 Hz) | 2.98 / −0.02 | 2.03 / −0.28 | 1.20 / −0.31 |

- Noise: centred noise's low end goes from −1.9 to −4.9 dB, the same as
  one-sided and uncorrelated noise, which change by 0.1 dB at most.
- Test music, relative to Off after make-up: mid −0.2, presence −0.7,
  air −1.3, kick click −1.5 dB; sub and bass +0.1 dB (before: −2.9, −3.6,
  −4.2, −4.3; +0.2). The bass share s averaged 1.00, because the music's low
  end is centred.

**CI run #60 (`a638088`), the engine itself, at 48 kHz:**
- centred minus one-sided 60 Hz sine at ±30°: 2.95 dB with match tone off,
  −0.0485 dB with it on. The worst of 60 Hz and 300 Hz at ±30° and 60 Hz at
  ±60°/+20°, ±10°/−30° and ±90°/0° is 0.089 dB;
- a centred 3 kHz tone: −0.013 dB; uncorrelated noise: 0.34 %; one-sided
  input and the classic renderer bit-exact with match tone off; no click on
  switching;
- loud noise peaks at 0.966 (−0.3 dBFS); real-time factor 0.026;
- Original vs upstream: 9.4e-7; voice focus ripple 8.77 → 5.21 dB, as before.

**The installed DLL (`0C13C105…`, run #60 artifact, digest-verified),
PunchLab on this PC.** Relative to Off on the test music, with the owner's
settings: mid −0.2, presence −0.9, air −1.5, kick click −1.6 dB, sub −0.1,
bass +0.1 dB, loudness 0.0 dB. With match tone off on the same DLL: mid −2.9,
presence −3.6, air −4.2, click −4.3 dB. On the mastering-limited copy the
limiter takes at most 0.7 dB, in 1 % of the time. Per octave, centred noise
now gets 0.1–0.2 dB more than one-sided noise at 31.5 and 63 Hz (3.0 dB with
make-up, voice focus and match tone all off).
Installed 2026-12-08 14:19 with a clean update log.

**Not verified on hardware yet.** Whether it now sounds as punchy as Off is for
the owner to judge. The remaining 1–1.5 dB above 2 kHz is the stage's own
timbre (the HRIR comb and the room), which match tone does not change.

### 5.14 Unprocessed baseline and research (2026-12-08)

**User report (engine 2.10.0 installed):** "Off still is better". The owner
then asked for research into Apple's Spatial Audio and an unprocessed-audio
baseline before any further DSP change. Details are in
`docs/BASELINE_REPORT.md` and `docs/APPLE_SPATIAL_AUDIO_RESEARCH.md`.

- **The real chain's Off is not unprocessed.** Equalizer APO's stock lines
  (−6 dB preamp, then `example.txt`: +4 dB at 20 Hz and +2 dB at 45 Hz) run
  at post-mix before the engine, in every mode. The endpoint is 48 kHz,
  16-bit.
- **Inside the engine, Off is bit-exact** (largest difference 0.0 on four
  signals).
- **Fixed against Off, after 2.10.0 (Simulated):**
  - loudness 0.0 LU and broad tone within about ±1.7 dB;
  - crest factor −1.5 dB and kick click −1.6 dB;
  - L − R bass −13 to −47 dB below 125 Hz;
  - interaural coherence 0.93–1.00 below 125 Hz for uncorrelated input
    (Off about 0.1);
  - bass group delay 7.6 ms at 60 Hz (4.4 ms of it from centred bass);
  - 18–23.5 kHz about −8 dB;
  - ~~make-up gain modulation at −65 to −73 dB THD+N~~ (withdrawn
    2026-12-08: a 2 s, unwindowed measurement while the make-up was still
    settling; §5.16).
- **Research:** listening studies and reviews often prefer plain stereo to
  binaural renders, Apple's Spatialize Stereo included. Head tracking, which
  this PC cannot provide, is the main driver of preference.
- The candidates for the next change are in the baseline report, §8.
  Candidate 1 became engine 2.11.0 (§5.15).

### 5.15 Keep Off's bass (engine 2.11.0, either renderer)

**Owner's choice (2026-12-08):** "Keep Off's bass", the first candidate of
the baseline report. It was prototyped offline against the baseline before
any engine code was written.

**Problem (Simulated, from §5.14):** a virtual speaker pair sends each
channel to both ears, and at low frequency the two paths are nearly equal.
The stage therefore makes the bass almost identical at the two ears
(interaural coherence 0.93–1.00 below 125 Hz, against about 0.1 for Off),
cancels side (L = −R) bass, and delays the bass by up to 7.5 ms. Tone
corrections (2.9.0, 2.10.0) cannot change this, because the crosstalk does it.

**What the engine does (flag bit 4, value 16, at offset 84):**

- Below a fixed 250 Hz split the output is the input's own stereo bass, as
  Off plays it. Above it, the output is the stage.
  - out = HP(stage)·g + LP(input), where LP and HP are the two halves of a
    fourth-order Linkwitz-Riley crossover (each two RBJ Butterworth biquads,
    Q 0.7071, cascaded). They sum to a second-order all-pass, so the bass is
    delayed only by that all-pass: 2√2/ωc at DC, 1.8 ms at 250 Hz.
- **The make-up gain g scales only the stage's part, and is measured on it:**
  K-weighted HP(input) against HP(stage). So the input's bass keeps exactly
  its level and the stage above the split is brought to the input's
  loudness there. A change between the full-band and the high-band
  measurement starts the measurement over; the gain itself glides on.
- **Needs match loudness.** Without the make-up the stage plays about 6 dB
  below the input, so the input's bass would stand 6 dB above it. The flag
  is therefore ignored without match loudness and during a level-matched
  listening test (the test sets the levels itself).
- **Centred bass is not applied while it is on**: below 250 Hz the bass is
  the input's.
- Switching fades over the engine's usual mix time. All six filter pairs
  always run, so a switch never starts a filter cold.
- With it off the output is engine 2.10.0's (blend 0 is the same float
  expression). Off is still bit-exact.

**Prototype (Simulated, the real 2.10.0 DLL, PunchLab `keepbass`):** the
engine's render, then the split and the engine's make-up and limiter
replayed in C#. Replay check: within 7e-4 of the engine from 12 s on (the
early difference is the engine's 25 ms fade-in). Your saved settings: Measured,
±30°, 1 m, room 1, centred bass 120 Hz, match loudness, voice focus, match tone.

| Measure (against Off, dB unless stated) | Fixed (2.10.0) | Keep Off's bass, 250 Hz |
|---|---|---|
| Test music crest factor | −1.5 | −0.4 |
| Test music kick click | −1.6 | −1.0 |
| Test music presence | −0.9 | −0.2 |
| Kick, first 40 ms | −0.6 | −0.3 |
| Kick direct/tail ratio (Off −1.7) | −2.6 | −2.1 |
| Side pink noise, 50 Hz band | −37.3 | 0.0 |
| Side pink noise, 100 Hz band | −20.6 | −0.3 |
| IACC, uncorrelated noise, 63 Hz octave (Off 0.11) | 1.00 | 0.11 |
| IACC, 125 Hz octave (Off 0.05) | 0.93 | 0.05 |
| ILD of a left-only source, 63 Hz octave | 0.2 | 38.3 |
| Bass group delay at 60 Hz, centred impulse | 7.50 ms | 1.86 ms |
| Steady centred tones 50 Hz–1 kHz, worst | — | 0.3 below the input |
| Steady one-sided tones 50 Hz–1 kHz, worst | — | 0.8 below the input |
| Make-up gain on the test music | 4.7 | 5.2 |

**Choices tested and rejected:**

- **Splits of 200 and 300 Hz.** 200 Hz leaves bigger dips across the split
  (one-sided −0.9 dB, side −3.7 dB at 200 Hz) and more bass group delay.
  300 Hz is flatter still but gives more of the low mids to the input, so
  less of the stage remains.
- **Delaying the input's bass** by 0.4 or 0.8 ms to line up with the stage's
  group delay. It made every dip worse (one-sided 250 Hz −0.8 → −3.3 dB,
  side −2.6 → −11.4 dB). Group delay is not a phase offset: the stage's
  phase at the split is not a pure delay.
- **The subtractive form** x + HP(stage − x) from the baseline report.
  Its low part is the complement of a steep high-pass and leaks about −3 dB
  two octaves away, so it does not give Off's bass exactly.

**What it does not fix (Simulated):** above the split the stage is
unchanged. A side signal still dips 2.3–3.4 dB from 200 to 400 Hz (the
stage's own cancellation just above the split), the low-mid build-up of
centred sound around 315–400 Hz is +1.4 dB, and the air band is still 0.9 dB
down on the test music. Interaural coherence at 250 Hz is 0.48 (Off 0.02).

**Engine smoke tests (new):** a side 50 Hz tone within 0.5 dB of the input
(and below −3 dB without it); a one-sided 50 Hz tone below −25 dB at the far
ear (and above −3 dB without it); steady tones from 50 Hz to 1 kHz within
1 dB (centred) and 1.5 dB (one-sided); a centred 3 kHz tone within 0.2 dB;
bit-exact with the flag ignored (no match loudness, and a level-matched
test); no click when switched. The prototype's values are −0.07, −64.3,
0.28, 0.80 and 0.000 dB. **CI run #63 (`a0c544a`, all jobs green, `/W4 /WX`
at the first attempt):** −0.030 dB (−8.78 dB without it), −59.9 dB (−1.51 dB
without it), 0.172 and 0.689 dB, and −1.2e-6 dB; earlier measurements
unchanged; real-time factor 0.028.

**Installed (Verified on PC, 2026-12-08 15:31):** the run #63 artifact
(zip digest-verified; DLL SHA-256 `8EA84882…D800`), through the usual
elevated update (preflight OK, 13 steps reverted and re-applied, no revert
errors). Through UI Automation, Settings shows Keep Off's bass ticked and
enabled, with centred bass and the crossover slider greyed out (not
clicked). The engine record carries flags 30, and the saved mode was Off.

**The installed DLL with the owner's settings (Simulated input, PunchLab
`baseline`):** an identical copy of the installed DLL, fed the saved engine
record. "Without" is the same settings minus flag 16, which is engine
2.10.0's output.

| Measure (against Off, dB unless stated) | Without (2.10.0) | 2.11.0 as installed |
|---|---|---|
| Test music crest factor | −1.5 | −0.4 |
| Test music kick click | −1.6 | −1.0 |
| Test music presence | −0.9 | −0.2 |
| Test music air | −1.5 | −0.8 |
| Test music true peak | −1.96 dBTP | −0.81 dBTP |
| Loud master presence | −1.9 | −1.0 |
| Loud master air | −2.2 | −1.4 |
| Loud master kick click | −2.7 | −2.0 |
| Kick, first 40 ms | −0.6 | −0.3 |
| Kick direct/tail ratio (Off −1.7) | −2.6 | −2.1 |
| Side input, 31.5/63/125/250 Hz octaves | −47.4/−30.0/−13.0/−4.7 | −0.0/−0.1/−0.9/−3.1 |
| IACC, uncorrelated noise, 31.5/63/125/250 Hz (Off 0.14/0.11/0.05/0.02) | 1.00/1.00/0.93/0.71 | 0.14/0.11/0.06/0.48 |
| ILD of a left-only source, 63 Hz octave | 0.2 | 38.2 |
| Centred pink noise, 250/500 Hz octaves | +1.7/+1.5 | +1.0/+1.3 |
| Bass group delay at 60 Hz, room 0 (3.17 ms with neither) | 7.59 ms | 1.87 ms |
| THD+N, 60 Hz tone | ~~−72.9~~ | ~~−95.8~~ |
| THD+N, 1 kHz tone | ~~−65.1~~ | ~~−65.0~~ |

The two THD+N rows are withdrawn (2026-12-08): the test rendered 2 s with
no window, while the make-up was still settling, and read that slow change as
distortion. Measured properly (12 s, Blackman-Harris) Fixed is at −138 to
−144 dB on tones at −12 dBFS. The one real product is the limiter on a
near-full-scale tone (§5.16).

The "minus centred bass" row equals the full setting, which confirms the
engine skips centred bass while keep Off's bass is on. The Classic renderer
with the same stage: crest −0.3, click −0.4 dB. Real-time factor 0.018–0.026
(one core, including the harness). These agree with the prototype above.

**PunchLab metric fixed:** the limiter column compares the output's 5 ms
peaks with the same render without the make-up (flags without bit 1). With
keep Off's bass on that reference also loses keep Off's bass (the engine
ignores it without match loudness), so the column read −4.0 dB (−5.7 dB on
the loud master) that the limiter did not cause. It now prints n/a there.
The test music's true peak is −0.81 dBTP, below the −0.3 dBFS ceiling, so
the limiter is idle on it.

**App:** `SoundstageSettings.KeepOffBass`, on by default and for settings
saved before it existed; the Original preset turns it off. The Soundstage
tab has a checkbox, enabled only while Match Off's loudness is ticked. Keep
bass centred and its crossover are greyed out while it is on. The default
flags are now 30.

**Not verified on hardware yet.** Whether it now sounds as good as Off is
for the owner to judge.

### 5.16 Quality against Off after 2.11.0 (2026-12-08, tools only)

**Owner's brief:** match Off's loudness and bass, then, in that order,
remove distortion and raspiness, improve clarity and bass definition, and
improve real 3D presentation. Find the causes rather than adding EQ. **User
report** (the settings heard are not stated): the bass "sounds rough and
unclear", and the sound is "raspy, rough, and unclear".

**Method (Simulated):** PunchLab `quality` and `fixes`, run on an identical
copy of the installed DLL with the saved record (Classic, ±38°, room 1,
flags 18). The full tables are in `docs/BASELINE_REPORT.md` §10.

- **Already met:** loudness 0.0 LU, and 20–250 Hz within 0.1 dB of Off by
  energy and by tone burst.
- **Ruled out:** harmonics, intermodulation, and slow or block-rate gain
  modulation are all below −147 dB at normal levels. There is no pre-echo,
  and bass decay below 125 Hz is the same as Off's.
- **Found:**
  - the two-speaker comb on centred sound (11.2 dB peak to peak, −4.8 dB at
    1.25 kHz) and on side sound;
  - centred low mids +2.7 dB (match tone acts only with Measured);
  - late energy at 200 and 315 Hz 11 and 23.5 dB above Off's;
  - on a loud master, the limiter acting 40.6 % of the time with an instant
    attack.
- **Corrected:** the baseline's THD+N of −65 to −73 dB was the test itself
  (a 2 s render, no window). It is now −138 to −144 dB (`Baseline.Thd`
  renders 12 s with a Blackman-Harris window).
- **Prototyped, not built:**
  - keeping Off's centre above the split: centred ripple 11.2 → 1.5 dB;
  - a look-ahead limiter: THD of a −1 dBFS tone −67 → −163 dB;
  - a ceiling that follows Off's own peak: limiter activity 40.6 → 34–35 %.
  - Costs and candidates are in the baseline report §10.
- **Known (vault G16), restated:** the level-matched listening test turns off
  match loudness and keep Off's bass (`ssap3_spatializer.cpp`, `keepBass`
  and `makeup` both require `!state.levelMatch`). It therefore does not play
  what Fixed plays.

## 6. Security

The details are in `SECURITY_REPORT.md`. Points specific to this work:

- **No system security setting is changed.** There is no Test Mode, the
  driver is not signed by anyone but Microsoft, and the Equalizer APO
  hardening stays as before.
- **Driver protocol v4.** Inbound MTU is 2582 with a bounded queue.
  - Opcode `0x17` only accepts sensor start/stop with a bounded interval.
  - Every other outbound packet must be exactly one SSAP3 sends.
  - IOCTLs require read or write access to the handle.
  - The signature checks and test plan are in `driver/SIGNING.md` and
    `docs/DRIVER_TEST_REPORT.md`.
- **New network surface:** the optional, outbound-only, authenticated and
  encrypted companion connection.

## 7. Testing

- **xUnit: 284 tests** (2026-12-08), all passing. They cover:
  - protocol parsing and the command builder;
  - the decoder and calibration;
  - the simulator pipeline and dropout and recovery states;
  - the companion handshake and records, including tamper, replay, wrong-key
    and address-policy cases;
  - loopback TCP sessions;
  - the AirPods-sensor provider;
  - battery display filtering and saving;
  - centred bass, the presets (including Original) and the blind listening test (shared-state
    fields, shuffle, preferences, ties and reveal);
  - randomized robustness.
- **CI** runs these plus the C++ engine tests, the driver build and
  pre-submission checks, CodeQL (C#, C/C++ and Microsoft's driver suites)
  and gitleaks.

**Not yet executed:**

- SSAP3's uninstaller on this PC;
- any real AirPods motion stream (driver unsigned, no companion app);
- audio-engine latency measurement.

## 8. What each remaining step needs

| Needs | Item |
| --- | --- |
| The owner's organization and an EV certificate | Microsoft attestation signing (checklist in `driver/SIGNING.md`) |
| Real AirPods Pro 3 | Decoder verification (`SSAP3-TransportProbe <address> Motion`); yaw sign; nod calibration on a real fit |
| A companion app | iOS/macOS `CMHeadphoneMotionManager` sender, or a Linux BlueZ bridge; then the dual-connection test (§3.3) |
| Reinstalling the new build | ~~Listening test of the HRIR renderer on AirPods Pro 3 (§5.4)~~ done 2026-11-14. Listening to centred bass, the presets and the blind test (§5.6–5.8) |
| Engineering time | SOFA import in the offline converter, for other or personalised datasets (§5.4) |
