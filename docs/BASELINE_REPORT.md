# Unprocessed-audio baseline (engine 2.10.0)

The owner's requirement (2026-12-08): before any further DSP change, establish
a verified unprocessed baseline, compare every module against it, and keep a
table of what each change did. The unprocessed signal is the quality
reference. If the spatial renderer cannot beat it without damaging the sound,
the original signal wins.

**Evidence labels:** *Verified on PC* (read or measured on the development
PC), *Simulated* (the real engine DLL rendering synthetic signals offline),
*User report* (what the owner heard), *Not verified*.

**Context: User report (2026-12-08), engine 2.10.0 installed:** "Off still is
better". This is the fifth listening result. 2.6.0 was worse than the
parametric engine, 2.7.0 Measured was judged good against Classic, and from
2.8.0 on Off has been preferred every time.

## 1. The real signal path (Verified on PC, read-only)

| Stage | What it is on this PC | Evidence |
|---|---|---|
| Player | Any Windows app, shared mode | — |
| Windows audio engine | Mixes all streams in 32-bit float | Windows design |
| Equalizer APO 1.4.2, installed in the stream (SFX) and mode (MFX) effect slots of the AirPods endpoint | Its `config.txt` runs, in order, at the **post-mix** stage (Equalizer APO's default when no `Stage:` line precedes them): `Preamp: -6 dB`, `Include: example.txt`, a flat `GraphicEQ`, then `Include: ssap3.txt` | Verified on PC; stage rule from Equalizer APO's Configuration reference |
| `example.txt` (Equalizer APO's stock file, dated 2012, "Simple bass boost") | `PK 20 Hz +4 dB Q 1` and `PK 45 Hz +2 dB Q 1` | Verified on PC |
| `ssap3.txt` | `Stage: post-mix`, then `VSTPlugin: Library "SSAP3Spatializer.dll"` for the AirPods endpoint only | Verified on PC |
| Endpoint shared-mode format | 48 kHz, 2 channels (front left/right), **16-bit PCM**. The driver's default format is 32-bit float | Verified on PC (registry, read-only) |
| Bluetooth | A2DP. Windows 11 picks AAC when both sides support it (Microsoft Learn); AirPods support AAC and SBC. The active codec on this PC is **not verified** | Documentation; Not verified |
| AirPods Pro 3 | Their own processing runs after all of this: Adaptive EQ (inward microphone) and volume-dependent EQ, as far as independent reviewers can tell | Independent observation |

**So "Off" is not the unprocessed signal.** Equalizer APO's stock lines
apply to every mode, before the engine. Computed from the RBJ peaking
formula, which is Equalizer APO's `PK` type, the stock chain gives:

| Frequency | 20 Hz | 31.5 Hz | 45 Hz | 63 Hz | 100 Hz | 125 Hz | 250 Hz | 1 kHz | 10 kHz |
|---|---|---|---|---|---|---|---|---|---|
| Gain, dB | −1.5 | −2.6 | −3.0 | −4.2 | −5.3 | −5.6 | −5.9 | −6.0 | −6.0 |

That is −6 dB overall, with a sub-bass shelf of +4.5 dB at 20 Hz and +3 dB at
45 Hz relative to the mids. Off and Fixed get it alike, so the A/B
comparisons are fair. But part of the bass the owner likes in Off comes from
this demo file, not from the recording. SSAP3 did not write these lines and
does not own them. Changing them is the owner's decision, and Setup made the
folder admin-only.

## 2. Off is a true bypass inside the engine (Simulated)

Off was rendered through the installed DLL (`0C13C105…`, CI run #60) with
the same 480-frame blocks Equalizer APO uses. The largest sample difference
from the input was **0.0** for the test music, a loud master, a drum track
and full-scale noise. Off adds no gain change, no resampling, no channel
mixing and no latency (impulse onset 0 samples). CI checks the same thing on
every push.

## 3. Every module against the input (Simulated)

The installed DLL, the owner's saved stage (Measured, ±30°, 1 m, 0°, room 1,
intensity 1, centred bass below 120 Hz, flags 14), 24 s of synthetic music
(analysed from 6 s). The input measures −15.6 LUFS (BS.1770 integrated),
−0.24 dBTP, crest 14.6 dB. Values are dB relative to Off, except true peak
(dBTP), PLR and correlation, which are absolute. No variant clipped (0
samples beyond ±1.0). "Mono" is how much the L+R fold-down changes beyond the
change of L and R; it stayed within ±0.2 dB everywhere (above 2 kHz: −0.0 to
−0.3 dB), so mono compatibility is not a problem.

| Variant | LUFS | dBTP | crest | sub | bass | low-mid | mid | presence | air | kick click | punch | corr |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| **Off (bypass)** | 0.0 | −0.24 | 0.0 | 0.0 | 0.0 | 0.0 | 0.0 | 0.0 | 0.0 | 0.0 | 0.0 | 1.00 |
| **Fixed, your settings** | 0.0 | −1.96 | **−1.5** | −0.1 | +0.1 | +0.3 | −0.2 | **−0.9** | **−1.5** | **−1.6** | −0.2 | 0.99 |
| *Bare renderer + one module:* | | | | | | | | | | | | |
| bare renderer (room 0, no modules) | −1.7 | −3.43 | −1.4 | −1.6 | −1.5 | −2.8 | −5.8 | −4.5 | −5.8 | −5.1 | 0.0 | 1.00 |
| + room 1 | −1.9 | −3.72 | −1.5 | −1.7 | −1.8 | −2.6 | −5.2 | −4.2 | −5.7 | −4.9 | −0.1 | 0.99 |
| + centred bass 120 Hz | −1.7 | −4.29 | **−2.2** | −1.6 | −1.5 | −2.8 | −5.8 | −4.5 | −5.8 | −5.1 | **−0.6** | 1.00 |
| + match loudness | 0.0 | −1.73 | −1.4 | +0.1 | +0.2 | −1.1 | −4.1 | −2.8 | −4.1 | −3.3 | 0.0 | 1.00 |
| + voice focus | −1.8 | −3.28 | −1.2 | −1.7 | −1.6 | −3.5 | −5.2 | −5.7 | −6.2 | −6.3 | 0.0 | 1.00 |
| + match tone | −4.6 | −5.73 | −0.7 | −4.6 | −4.5 | −5.0 | −6.0 | −4.5 | −5.8 | −5.1 | 0.0 | 1.00 |
| *Your settings minus one module:* | | | | | | | | | | | | |
| − room | 0.0 | −1.81 | −1.4 | −0.1 | +0.2 | 0.0 | −0.8 | −1.2 | −1.7 | −1.8 | −0.5 | 1.00 |
| − centred bass | 0.0 | −1.04 | **−0.7** | +0.1 | 0.0 | +0.6 | 0.0 | −0.7 | −1.3 | −1.4 | −0.1 | 0.98 |
| − match loudness | −4.5 | −6.48 | −1.5 | −4.6 | −4.4 | −4.2 | −4.8 | −5.4 | −6.0 | −6.1 | −0.2 | 0.99 |
| − voice focus | 0.0 | −2.01 | −1.6 | 0.0 | +0.1 | +0.1 | −0.8 | **+0.4** | −1.1 | **−0.3** | −0.3 | 0.99 |
| − match tone (= 2.9.0) | 0.0 | −2.75 | −2.4 | +0.2 | +0.2 | −1.7 | −2.9 | −3.6 | −4.2 | −4.3 | −0.4 | 1.00 |
| *Other renderers:* | | | | | | | | | | | | |
| Classic, your stage | 0.0 | −1.61 | −1.3 | +0.2 | +0.1 | −1.0 | −3.7 | −2.6 | −4.0 | −3.2 | −0.5 | 1.00 |
| Original (upstream) | −1.5 | −2.94 | −1.2 | −1.1 | −1.4 | −3.0 | −5.6 | −4.6 | −5.8 | −4.9 | −0.3 | 0.99 |

Bands: sub 20–60 Hz, bass 60–200, low-mid 200–800, mid 0.8–2.5 kHz,
presence 2.5–6 kHz, air 6–16 kHz. Kick click: 2–8 kHz energy in the first
15 ms of each kick. Punch: 95th percentile of 10 ms RMS over the mean. Crest:
sample peak over RMS.

**On a loud master** (−9.0 LUFS, limited to −0.2 dBFS): Fixed is −0.2 LU,
−0.14 dBTP, presence −1.9, air −2.2, click −2.7 dB, and the limiter takes
0.7 dB on kicks. The module pattern is the same as above.

**Drums alone** (absolute direct-to-tail ratio, first 40 ms over 40–500 ms;
higher is drier): Off −1.7 dB for the kick and 3.9 dB for the snare. Fixed
−2.6 / 3.6, bare renderer −2.3 / 4.0, + room −2.6 / 4.1, Classic −2.8 / 4.1,
Original −2.3 / 4.3. Every stage blurs the kick a little (0.6–1.1 dB wetter);
the room accounts for about 0.3 dB of it.

## 4. Tone, cues and timing (Simulated)

**Response to steady pink noise** (output minus input, dB, both ears summed;
pink so the make-up gain sees a music-like spectrum):

| Input | Variant | 31.5 | 63 | 125 | 250 | 500 | 1k | 2k | 4k | 8k | 12.5k | 18–23.5k |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| centred | Fixed, yours | −0.2 | 0.2 | 0.1 | 1.7 | 1.5 | 0.1 | 0.6 | 0.2 | −0.8 | −0.1 | **−7.9** |
| one side | Fixed, yours | −0.2 | 0.3 | −0.2 | 0.8 | 1.1 | 0.6 | 0.9 | 0.1 | −0.5 | 0.2 | **−8.0** |
| **side (L = −R)** | Fixed, yours | **−47.4** | **−30.0** | **−13.0** | −4.7 | −0.2 | 1.8 | 3.1 | −0.1 | 0.4 | 1.0 | −7.1 |
| side (L = −R) | bare renderer | −22.0 | −19.4 | −16.0 | −10.7 | −5.7 | −3.6 | −2.3 | −5.5 | −4.9 | −4.3 | −12.4 |
| uncorrelated | Fixed, yours | −0.4 | 0.1 | −0.3 | 0.8 | 1.1 | 0.6 | 1.0 | 0.2 | −0.5 | 0.2 | −7.9 |

- Overall tone after 2.10.0 is within about ±1.7 dB of Off from 31.5 Hz to
  16 kHz for centred, one-sided and uncorrelated sound.
- **The top band, 18–23.5 kHz, is about 8 dB down.** The bare renderer loses
  13 dB there against about 5 dB elsewhere, which points at the HRIR data or
  its resampling. Not yet traced.
- **Bass that differs between the channels is removed.** At low frequencies
  the two virtual speakers reach each ear almost equally, so L − R cancels
  (§5.13 of the technical report). Centred bass then sums what is left to
  mono below 120 Hz. Stereo bass, reverb and room tone in the low end become
  mono.

**Interaural cues per octave (pink noise):**

| Quantity | Variant | 31.5 | 63 | 125 | 250 | 500 | 1k | 2k | 4k | 8k | 12.5k |
|---|---|---|---|---|---|---|---|---|---|---|---|
| ILD, left-only source, dB | Off | >60 | >60 | >60 | >60 | >60 | >60 | >60 | >60 | >60 | >60 |
| | Fixed, yours | 0.0 | 0.2 | 0.2 | 1.9 | 3.0 | 5.6 | 6.3 | 9.2 | 12.1 | 10.6 |
| | Classic, bare | 4.1 | 4.1 | 4.1 | 4.1 | 4.1 | 4.2 | 4.7 | 5.9 | 8.4 | 10.5 |
| **IACC, uncorrelated input** | Off | 0.14 | 0.11 | 0.05 | 0.02 | 0.02 | 0.04 | 0.02 | 0.02 | 0.01 | 0.01 |
| | Fixed, yours | **1.00** | **1.00** | **0.93** | 0.71 | 0.27 | 0.24 | 0.47 | 0.32 | 0.19 | 0.22 |
| | Classic, bare | 0.92 | 0.91 | 0.84 | 0.75 | 0.33 | 0.47 | 0.45 | 0.39 | 0.29 | 0.24 |
| | Original | 0.91 | 0.86 | 0.77 | 0.60 | 0.16 | 0.54 | 0.37 | 0.34 | 0.27 | 0.21 |
| IACC, centred input | Off | 1.00 | 1.00 | 1.00 | 1.00 | 1.00 | 1.00 | 1.00 | 1.00 | 1.00 | 1.00 |
| | Fixed, yours | 1.00 | 1.00 | 0.97 | 0.93 | 0.88 | 0.83 | 0.92 | 0.95 | 0.97 | 0.99 |

IACC is the largest |correlation| between the ears within ±1 ms (1 =
identical ears, 0 = unrelated). Headphone stereo (Off) keeps the two channels
apart: wide content gives each ear different sound at every frequency. Every
virtual-speaker stage, SSAP3's and upstream's alike, makes the ears
**identical below about 125 Hz** and much more alike up to 4 kHz. This is
what a real speaker pair does too. It is also the measurable opposite of
"wide" and "enveloping" bass, which depends on the ears getting different
low-frequency sound (see §7).

**Impulse timing (room 0; with the room on, the tail makes group delay
meaningless):**

| Variant | Onset | Left / right onset, left-only impulse | ITD (below 1.5 kHz) | Group delay 60 Hz | 125 Hz | 1 kHz | 8 kHz |
|---|---|---|---|---|---|---|---|
| Off | 0 | 0 / − samples | − | 0 | 0 | 0 | 0 |
| your stage | 0.17 ms | 8 / 19 samples | 292 µs | **7.59 ms** | 5.14 ms | 0.29 ms | 0.32 ms |
| without centred bass | 0.17 ms | 8 / 19 | 292 µs | 3.17 ms | 1.56 ms | 0.24 ms | 0.32 ms |
| Classic, bare | 0 | 0 / 16 | 354 µs | 0.14 ms | 0.14 ms | 0 | 0.04 ms |
| Original stage | 0 | 0 / 19 | 438 µs | 0.16 ms | 0.16 ms | −0.31 ms | −0.08 ms |

The Measured renderer's bass arrives about 3 ms after its treble. The
centred-bass crossover (fourth-order Linkwitz–Riley at 120 Hz) adds another
4.4 ms at 60 Hz, so a kick's body trails its click by about 7 ms. It also
costs 0.8 dB of crest factor and 0.6 dB of punch (table above).

## 5. Distortion, latency and CPU (Simulated)

**THD+N of a centred sine** (dB relative to the fundamental; the sine sits
on an FFT bin, so no window limits the floor):

| Variant | 60 Hz, −1 dBFS | 60 Hz, −12 dBFS | 1 kHz, −1 dBFS | 1 kHz, −12 dBFS |
|---|---|---|---|---|
| Off | −152.9 | −152.7 | −152.9 | −152.7 |
| Fixed, your settings | −72.9 | −72.9 | −65.1 | −65.1 |
| Fixed without match loudness | −140.5 | −140.6 | −138.1 | −137.7 |

The renderer, room, voice focus and match tone are linear (−138 dB or
better). Match loudness adds products at −65 to −73 dB **at both levels**, so
they come from gain modulation, not the limiter: the make-up target is
recomputed every 480-frame block and the gain glides towards it. That is far
below audibility next to the music it rides on, but it is avoidable (§8).

**Latency:**
- the engine adds 0 samples in Off;
- the Measured renderer's first arrival is 8 samples (0.17 ms), the HRIR's
  own onset;
- Classic and Original add none;
- Equalizer APO adds no buffering of its own;
- the Bluetooth link adds far more: RTINGS measured about 183 ms for AirPods
  Pro 3 over SBC (independent measurement, not on this PC).

**CPU:** Fixed with your settings rendered 24 s in 1.28 s on this PC, a
real-time factor of 0.053 on one core. That includes the measuring harness.
CI measures the engine alone at 0.026.

## 6. Change log against the baseline

Each engine change, what it addressed, what it measured, what was heard, and
whether it stayed. "Heard" is always the owner's report, in Fixed mode, at
the stage they had saved.

| Engine | Module | Problem addressed | Before → after (measured) | Heard | Status |
|---|---|---|---|---|---|
| 2.6.0 | Measured (KEMAR HRIR) renderer | Parametric cues | Real HRIR cues | Worse than the parametric engine: thin bass, harsh or muffled, wrong space | Kept, corrected in 2.7.0 |
| 2.7.0 | Stage EQ; Classic/Measured switch | 2.6.0's thin bass | Stage bass −0.4 dB (CI #23) | Measured judged good **against Classic** | Kept |
| 2.8.0 | Centred bass (LR4, 120 Hz) | Guide's "keep bass centred" | Left-only 50 Hz ear difference 0.20 → 0.006 | "substantially worse than Off" (the stage was also 6 dB quieter) | Kept, on by default. **This baseline:** crest −0.8 dB, punch −0.6 dB, +4.4 ms bass group delay, stereo bass removed. Candidate to switch off |
| 2.8.0 | Level-matched blind test | Fair comparisons | Off −24.13, Measured −24.12 dB K-weighted (CI #48) | — | Kept |
| Original preset | Upstream's Fixed mode, copied | Owner asked for an exact copy | Within 9.4e-7 of upstream; 6.19 dB quieter than the input | Not reported separately | Kept as a preset |
| 2.9.0 | Match loudness + limiter | Stage 6 dB quieter than Off | −5.8 → 0.0 LU | "Off still sounds more punchy" | Kept (needed for any fair A/B) |
| 2.9.0 | Voice focus (centre speaker above 700 Hz) | Comb on a centred voice | Ripple 8.77 → 5.21 dB (CI #56) | Not heard separately | Kept. **This baseline:** on the test music it costs 1.3 dB of presence and of kick click. Candidate to revisit |
| 2.10.0 | Match tone | Centred bass 3 dB heavy | Music mid −2.9 → −0.2 dB from Off | "Off still is better" | Kept |
| 2.10.0 | Limiter ceiling −0.3 dBFS | Limiter busy on loud masters | Kick on a loud master −0.7 → −0.2 dB | Not heard separately | Kept |
| 2.11.0 | Keep Off's bass (input below 250 Hz, LR4) | §7 point 3: mono bass, softened transients, bass delay | IACC 63 Hz 1.00 → 0.11 (Off 0.11); side 50 Hz −37.3 → 0.0 dB; crest −1.5 → −0.4 dB; click −1.6 → −1.0 dB; bass group delay 7.5 → 1.9 ms (prototype on the 2.10.0 DLL). The installed 2.11.0 DLL with the owner's settings gives the same: IACC 63 Hz 0.11, crest −0.4 dB, click −1.0 dB, group delay 1.87 ms (`docs/TECHNICAL_REPORT.md` §5.15) | Not heard yet | Installed 2026-12-08 15:31, on by default, awaiting the owner's listening |

Nothing has been reverted yet. With keep Off's bass on, centred bass (2.8.0)
is not applied, and match tone (2.10.0) only acts above 250 Hz.

## 7. What the baseline says

**Measured (Simulated, the real DLL):**
1. Off is a true bypass inside the engine. The chain's "Off" is not: it
   includes Equalizer APO's stock −6 dB and +4.5 dB sub-bass shelf (§1).
2. After 2.10.0, Fixed matches Off's loudness, and its broad tone is within
   about ±1.7 dB from 31.5 Hz to 16 kHz.
3. **What is left is not tone.** Against Off, every virtual-speaker stage:
   - softens transients: crest factor −1.5 dB, kick click −1.6 dB, the kick
     0.9 dB wetter;
   - removes stereo bass: L − R content is −13 to −47 dB below 125 Hz;
   - **makes the two ears hear the same bass**: IACC 0.93–1.00 below 125 Hz,
     against about 0.1 for Off;
   - narrows the image up to 4 kHz;
   - delays the bass 3–7.6 ms behind the treble;
   - loses about 8 dB above 18 kHz.
4. What the stage adds: direction-dependent level and time differences (ILD
   2–12 dB, rising with frequency; ITD about 0.3 ms) and room reflections.
   Those are the ingredients of externalization. Externalization itself
   cannot be measured offline.

**Research (see `docs/APPLE_SPATIAL_AUDIO_RESEARCH.md`):**
- Published listening tests often find plain stereo tonally preferred to
  binaural renders of music, and fully binaural pop mixes rated lowest.
- Head tracking is the main driver of preference for binaural sound, and
  this PC cannot read the AirPods' motion sensors.
- Headphone virtualisation with a generic HRTF and no head tracking
  externalises weakly for many listeners.

**Interpretation (Hypothesis, not proven):** the owner hears the costs in
point 3 and gets little of the benefit in point 4. The bass result fits what
they asked for most: Off keeps decorrelated stereo bass, which is what makes
bass sound wide and enveloping on headphones. A speaker simulation turns it
into mono. Fixing the tone (2.9.0, 2.10.0) could not change that, because
the crosstalk itself does it.

## 8. Candidates for the next change

Under the owner's rule that the unprocessed sound is the reference, each
candidate must beat Off in a blind test, or at least close a measured gap
without opening another.

1. **Keep Off's low end. Built as engine 2.11.0** (the owner chose it on
   2026-12-08; `docs/TECHNICAL_REPORT.md` §5.15). Below the split the output
   is the original left and right, and the stage only above it.
   - As proposed: restores stereo bass and Off's low-frequency IACC, removes
     most of the bass group delay, and makes centred bass unnecessary down
     there. It costs little: below 125 Hz the stage's ILD is under 2 dB.
   - As built, after the offline prototype: the split is 250 Hz, not
     150–200 Hz, and the form is out = LP(x) + HP(stage)·g with LR4 halves,
     not x + HP(stage − x), because that complement leaks about −3 dB two
     octaves away. The make-up g is measured above the split only. Delaying
     the input's bass to the stage's group delay made the dips worse.
   - Installed 2026-12-08 15:31. PunchLab `baseline` on the installed DLL
     now also lists "+ match loudness + keep bass" and "- keep Off's bass".
     Not heard yet.
2. **Defaults by this table.** Centred bass off measures better on every
   column. Voice focus costs presence and click on this music. Both need a
   blind test before the defaults change.
3. **Trace the 18–23.5 kHz loss** (HRIR data or resampling) and correct it.
4. **Smooth the make-up target** (per sample, not per block). This removes
   the −65 dB modulation products.
5. **A direction-based renderer.**
   - Estimate a direction for each time-frequency tile of the stereo signal
     (inter-channel level and coherence), and render each tile with one
     HRTF instead of two virtual speakers.
   - Normalise the HRTFs to the front direction, so a centred source comes
     out exactly as in Off. Render the uncorrelated part diffusely, keeping
     the ears decorrelated.
   - This avoids the two-speaker comb and the bass correlation by design.
   - It is a research build: STFT latency of 20–40 ms, and musical-noise
     risk to test.
6. **Or accept the result.** Keep Off as the recommended mode and Fixed as
   an option, as the owner's rule allows when the renderer cannot win.

## 9. How to reproduce

```powershell
# copy the saved record (read-only) so "your settings" are the saved ones
$fs = [IO.File]::Open("C:\ProgramData\SSAP3\Runtime\head-pose.bin", 'Open', 'Read', 'ReadWrite')
$b = New-Object byte[] 96; [void]$fs.Read($b, 0, 96); $fs.Dispose()
[IO.File]::WriteAllBytes("$env:TEMP\saved-record.bin", $b)
$env:PATH = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"
dotnet run -c Release --project tools\dev\EngineLab\PunchLab -- audio\bin\SSAP3Spatializer.dll "$env:TEMP\punchlab" baseline "$env:TEMP\saved-record.bin"
```

The DLL must be a CI artifact unpacked by `tools\dev\Get-SpatialEngineArtifact.ps1`.
The synthetic music is in `tools/dev/EngineLab/PunchLab/Program.cs` (`Signals`):
a kick on every beat, a snare on 2 and 4, a centred bass line and vowel, an
off-beat hi-hat panned right, an arpeggio hard left and an uncorrelated pad.
