# Engine lab: measure the real spatial engine on this PC

There is no local C++ compiler, so the engine is built in CI. These two .NET 8
console programs measure what a built `SSAP3Spatializer.dll` does to sound,
without an audio device and without touching the live system.

| Program | What it does |
|---|---|
| `PunchLab` | Loads the DLL like Equalizer APO's VST host does, gives it a **private state file** through `SSAP3_SPATIAL_STATE_PATH` (as the smoke test does), and renders synthetic test music in 480-sample blocks at 48 kHz. Reports, relative to Off: loudness, peak, six tone bands, kick level and attack click, a punch measure, the limiter's gain reduction, and the direct-to-tail ratio of drum hits |
| `MidModel` | Reads `ssap3_hrir_data.h` and computes how much louder a centred sound is than a wide one through the speaker pair, per frequency, azimuth and (optionally) elevation, then fits a low shelf to it |

PunchLab modes:
- no mode: Off, Fixed and its variants, with the 2.10.0 app's flags (14), so
  keep Off's bass (2.11.0, flag 16) is not set. An engine rejects a flag
  newer than itself and plays Off, so for 2.9.0 use `adaptive`, or variants
  with flags 6 or less;
- `tone`: per-octave tone of centred, one-sided and uncorrelated noise;
- `proto`: the fixed mid low shelf ahead of the engine;
- `adaptive`: match tone (engine 2.10.0) replayed in C# ahead of a 2.9.0
  render, the output stage replayed with several limiter ceilings and
  releases, and the quantities `spatializer_smoke.cpp` checks.
- `baseline [state file]` (`Baseline.cs`): the unprocessed input as the
  reference. It checks that Off is bit-exact, then measures Fixed, the bare
  renderer plus each module, Fixed minus each module, Classic and Original:
  BS.1770 integrated loudness, 4× true peak, crest factor, clipped samples,
  six tone bands, kick click, punch, L/R correlation, mono fold-down (all and
  above 2 kHz), limiter gain reduction, drum direct-to-tail, per-octave
  response to centred, one-sided, side and uncorrelated noise, ILD and IACC
  per octave, impulse onset, ITD and group delay, THD+N at 60 Hz and 1 kHz,
  and CPU. With a state file (e.g. a copy of the saved record) "your
  settings" are read from it; the engine still reads only the private file.
  For a 2.11.0 engine it also lists "+ match loudness + keep bass" and
  "- keep Off's bass". The limiter column is n/a while keep Off's bass is on:
  its reference render drops the make-up, and the engine then drops keep
  Off's bass too, so the column would read a level change the limiter did
  not cause. `docs/BASELINE_REPORT.md` holds the results.
- `keepbass [state file]` (`KeepBass.cs`): keep Off's bass (engine 2.11.0)
  prototyped on a 2.10.0 render. The output is LP(input) + HP(stage)·g with
  fourth-order Linkwitz-Riley halves, and the engine's make-up (measured on
  the high bands only), glide and limiter replayed in C#. It compares Off,
  the stage and several variants (split 200, 250 or 300 Hz, with or without
  the input's bass delayed): music and drum metrics, third-octave response
  to centred, left, side and uncorrelated noise, IACC, ILD, group delay,
  steady sines, and last the quantities the engine's smoke test checks.
  The replay matches the engine within 7e-4 from 12 s on; the first seconds
  differ because the engine fades the stage in over 25 ms.
- `quality [state file] [earlier state file]` (`Quality.cs`): what the
  frequency response does not show, for Off, your settings, your settings
  minus each module, the other renderer and the earlier settings.
  - Loudness and five bands on the test music and a loud master.
  - Steady centred sines (12 s each, bin-centred, Blackman-Harris): the
    fundamental's level, harmonics, slow and block-rate gain modulation.
  - Intermodulation: SMPTE, twin tone, and the music's bass notes.
  - Limiter activity by a scale test: everything before the limiter is
    linear or scale-invariant, so render(x) − 2·render(x/2) is what the
    limiter did.
  - The H1 response to centred, left and side pink noise with its ripple,
    and the non-coherent share per octave.
  - Bass tone bursts (decay, late energy, pre-echo), and the room
    (direct-to-room ratio by band, T20, strongest arrivals).
- `fixes [state file] [earlier state file]` (`Fixes.cs`): candidate fixes in
  C# around the real engine, measured with the quality tests. These are
  keep Off's centre (with or without the room, 30 or 10 ms detector,
  make-up on the staged part or the whole top), the centre from 0°, and
  limiter variants (Off's peak as ceiling, 2 ms look-ahead, both). It first
  checks that replaying the engine's limiter on 2·render(x/2) gives the
  engine's output. `PUNCHLAB_ONLY="a,b"` limits it to the variants whose
  names contain those strings.

Simulated input only. These measure the engine, not what anyone hears.

## Run

```powershell
$env:PATH = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"
dotnet run -c Release --project tools\dev\EngineLab\PunchLab -- audio\bin\SSAP3Spatializer.dll "$env:TEMP\punchlab"
dotnet run -c Release --project tools\dev\EngineLab\PunchLab -- audio\bin\SSAP3Spatializer.dll "$env:TEMP\punchlab" tone
dotnet run -c Release --project tools\dev\EngineLab\PunchLab -- audio\bin\SSAP3Spatializer.dll "$env:TEMP\punchlab" adaptive
dotnet run -c Release --project tools\dev\EngineLab\PunchLab -- audio\bin\SSAP3Spatializer.dll "$env:TEMP\punchlab" baseline "$env:TEMP\saved-record.bin"
dotnet run -c Release --project tools\dev\EngineLab\PunchLab -- audio\bin\SSAP3Spatializer.dll "$env:TEMP\punchlab" keepbass "$env:TEMP\saved-record.bin"
dotnet run -c Release --project tools\dev\EngineLab\PunchLab -- audio\bin\SSAP3Spatializer.dll "$env:TEMP\punchlab" quality "$env:TEMP\saved-record.bin"
dotnet run -c Release --project tools\dev\EngineLab\PunchLab -- audio\bin\SSAP3Spatializer.dll "$env:TEMP\punchlab" fixes "$env:TEMP\saved-record.bin"
dotnet run -c Release --project tools\dev\EngineLab\MidModel -- audio\SSAP3Spatializer\ssap3_hrir_data.h
dotnet run -c Release --project tools\dev\EngineLab\MidModel -- audio\SSAP3Spatializer\ssap3_hrir_data.h 30,60,90 -30,0,30
```

- The DLL is the CI artifact that `Get-SpatialEngineArtifact.ps1` unpacked and
  digest-checked. PunchLab prints the first 8 hex digits of its SHA-256.
- PunchLab loads the DLL into its own process. Run it only on an engine built by
  this repository's CI.
- The state record layout is `ssap3_shared_state.h`. The `AEffect` offsets
  (x64) are `vst2_abi.h`: dispatcher at 8, processReplacing at 120.

## What it found (2026-12-08, engine 2.9.0)

Through the speaker pair, a centred sound has about 3 dB more bass than a wide
one, because the near and far arrivals add as amplitudes below a corner of about
455 / (θ + sin θ) Hz. The stage EQ flattens the pair's power response instead.
With Match loudness on, the test music's bass stays at Off's level, and
everything above about 800 Hz is 3–4 dB below Off. Details are in
`docs/TECHNICAL_REPORT.md` §5.12.

## The fix it prototyped (2026-12-08, engine 2.10.0)

`adaptive` replays the correction that became match tone: centred minus
one-sided bass goes from 2.9–3.0 dB to within 0.31 dB at five stages, and the
test music's mid goes from −2.9 to −0.2 dB from Off. MidModel at ±10–30°
elevation showed that the corner follows the lateral angle,
asin(sin az · cos el), within about 15 %. `docs/TECHNICAL_REPORT.md` §5.13.

## Keep Off's bass (2026-12-08, engine 2.11.0)

`keepbass` chose the design of the owner's pick from the baseline report:
a 250 Hz split, no delay on the input's bass, and the make-up measured above
the split. With the owner's settings, against Off: IACC at 63 Hz 1.00 →
0.11, side bass at 50 Hz −37.3 → 0.0 dB, crest −1.5 → −0.4 dB, bass group
delay 7.5 → 1.9 ms. Delaying the input's bass to the stage's group delay made
the dips across the split worse, because the stage's phase there is not a
pure delay. `docs/TECHNICAL_REPORT.md` §5.15.

`baseline` on the installed 2.11.0 DLL (CI run #63) with the owner's saved
record gives the same picture: crest −0.4, click −1.0 dB, IACC at 63 Hz
0.11, bass group delay 1.87 ms; with flag 16 removed the output is 2.10.0's
(crest −1.5, click −1.6 dB).

## Quality against Off (2026-12-08, installed 2.11.0)

`quality` and `fixes` were run with the saved record (Classic, ±38°, room 1,
flags 18). The full tables are in `docs/BASELINE_REPORT.md` §10.

- **Met:** loudness 0.0 LU, and the bass within 0.1 dB of Off. Harmonics,
  intermodulation and gain modulation are below −147 dB at normal levels.
- **Found:**
  - the two-speaker comb on centred sound (11.2 dB peak to peak);
  - centred low mids +2.7 dB;
  - late energy at 200–315 Hz 11–23 dB above Off's;
  - the limiter acting on 40.6 % of a loud master.
- **Prototyped:**
  - keep Off's centre (with the room, a 10 ms detector, and the whole-top
    make-up within 1.5 dB): centred ripple 1.5 dB, 250 Hz +0.5 dB, the
    music's balance within 0.1 dB of the engine's;
  - a 2 ms look-ahead with Off's peak as the ceiling: limiter THD −67 →
    −163 dB.
- **Corrected:** the baseline's THD+N of −65 dB was the test itself (2 s, no
  window). `Baseline.Thd` now renders 12 s with a Blackman-Harris window.
