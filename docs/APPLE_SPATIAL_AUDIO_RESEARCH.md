# Apple Spatial Audio, AirPods Pro 3 and the Windows path: research notes

Compiled 2026-12-08 for the owner's research brief ("understand how Apple's
Spatial Audio creates its sound presentation, then build an independent system
that reproduces or improves it"). Noise cancellation is out of scope.

**Method.** Web research by two research agents, which returned source links
for every item. Their findings were then checked against measurements of the
real SSAP3 engine on this PC (`docs/BASELINE_REPORT.md`). Not every source page
was re-read for this document. Treat a claim as only as strong as its label.
Everything here is paraphrased.

**Labels:**
- **Apple**: Apple's own documentation, specifications, developer pages or
  WWDC sessions.
- **Apple (interview)**: an Apple engineer quoted in the press.
- **Dolby**: Dolby's documentation.
- **Standard**: an industry-standard process.
- **Observed**: independent reviewers or measurements.
- **Hypothesis**: an inference or a patent.
- **Unknown**: not public.

## 1. What Apple documents

| Item | What is public | Label | Source |
|---|---|---|---|
| Modes | Off, Fixed (spatial, no head tracking) and Head Tracked. Saved per app; not available for all content | Apple | https://support.apple.com/102469 |
| Spatialize Stereo | The same control, for stereo sources. Head Tracked pans the sound with the head relative to the iPhone or iPad. Consumer pages do not describe the processing | Apple | https://support.apple.com/guide/beats/dev7db73ea55/web |
| Stereo treatment | WWDC21 session 10265: stereo is **up-mixed to recreate a 5.1 experience**, and head pose comes from comparing the phone's and the headphones' motion sensors, to keep the stage still. The up-mix method is not described | Apple | https://developer.apple.com/videos/play/wwdc2021/10265/ |
| Personalized Spatial Audio | iOS 16+, a TrueDepth scan of the face and each ear, processed on the device; the profile syncs end-to-end encrypted. Apple's privacy page says it changes how audio is rendered, with processing delay as its only example | Apple | https://support.apple.com/102596 ; https://www.apple.com/legal/privacy/data/en/personalized-spatial-audio/ |
| What personalization changes | Beyond the delay example | Unknown | — |
| HRTF choice | Apple measured thousands of people's HRTFs and picked one meant to suit each listener best, rather than an average. Virtual speaker distance and angle, reverb time and decay, and gains are tuned as artistic choices, and differ per playback device | Apple (interview) | https://www.whathifi.com/features/is-bluetooth-holding-back-apples-airpods-we-asked-the-man-who-made-them |
| Adaptive EQ | The inward-facing microphone adjusts the sound to the ear's fit in real time (mainly bass and some midrange, per the same interview). A separate feature from spatial audio | Apple | https://www.apple.com/airpods-pro/ |
| How Adaptive EQ and the renderer interact | — | Unknown | — |
| Room for externalization | Apple's Spatial Audio Format session says reflections are generated at playback, change with head orientation, and are key to externalization | Apple | https://developer.apple.com/videos/play/meet-with-apple/223/ |

**Developer frameworks** (Apple; names only, behaviour mostly undocumented):
- `AVAudioEnvironmentNode`: spatializes mono sources with `HRTF`, `HRTFHQ` or
  `sphericalHead` algorithms, plus reverb parameters.
- `AUSpatialMixer`: headphone, built-in and external speaker output types; a
  personalized-HRTF mode (macOS 13+, iOS 18+); head tracking (macOS 12.3+,
  iOS 18+).
- PHASE: a spatial pipeline with direct path, early reflections and late
  reverb sends.
- `CMHeadphoneMotionManager`: headphone motion on Apple platforms (iOS 14+,
  macOS 14+).
- In the EU, a third-party head-tracked binaural renderer audio unit can be
  inserted host-side.

Links: https://developer.apple.com/documentation/avfaudio/avaudioenvironmentnode ,
https://developer.apple.com/documentation/audiotoolbox/auspatialmixeroutputtype ,
https://developer.apple.com/documentation/phase/phasespatialpipeline ,
https://developer.apple.com/documentation/coremotion/cmheadphonemotionmanager ,
https://developer.apple.com/documentation/audiotoolbox/rendering-spatial-audio-from-bluetooth-headphones

## 2. Dolby Atmos is not Apple's renderer

- **Apple has its own binaural renderer.** Logic Pro's release notes offer
  monitoring "through the Apple binaural renderer" to preview Apple Music
  playback (Apple, https://support.apple.com/en-us/106014).
- **Press reports** (Observed; Mix 2021, Production Expert 2023) say:
  - Apple renders Atmos itself on the device, through a virtual 7.1.4 layout;
  - Apple Music streams the Dolby Digital Plus JOC version;
  - Apple's render can sound different from Dolby's.

  https://www.mixonline.com/recording/how-to-apple-spatial-audio-explained ,
  https://www.production-expert.com/production-expert-1/spatial-audio-and-using-audiomovers-binaural-renderer-for-apple-music
- **Dolby's binaural render modes** (Off, Near, Mid, Far; default Mid) are
  metadata for Dolby's AC-4 immersive-stereo encoding. Dolby's guide does
  not define what each mode does acoustically (Dolby,
  https://professional.dolby.com/siteassets/content-creation/dolby-atmos/dolby_atmos_renderer_guide.pdf).
- **Apple Music ignores those modes**, according to Sound On Sound (2022)
  and a mix engineer on Apple's forums (2026). Mix engineers describe a
  uniform room character with recessed vocals and softer transients
  (Observed, https://www.soundonsound.com/reviews/apple-logic-pro-107).
  There is no Apple statement either way.
- **The Atmos LFE channel** in Apple's headphone path: Unknown. Nothing in
  SSAP3 assumes how Apple handles it.

## 3. Patents (Hypothesis for shipping behaviour)

All are assigned to Apple Inc.:
- US11315277B1: a personalized HRTF from pinna geometry in an image;
- US12340631B2: guided head capture for a spatial audio profile;
- US11595754B1: personalized headphone EQ from ear geometry;
- US11647352B2: head-to-headset rotation from gravity estimates;
- US12108237B2: correlated-motion detection to choose a tracking mode;
- US12219344B2: re-centring the sound after the devices stay still.

They are on https://patents.google.com/. A patent does not show that the
product works that way.

## 4. What independent listeners report about Apple's rendering

All Observed, mostly opinion; no dummy-head measurement of Spatialize Stereo
on against off was found.

| Source | Finding |
|---|---|
| Digital Trends 2021 (Atmos, AirPods Max) | Much larger space with an audible back-wall echo; lower volume and dynamics; distant vocals; plain stereo had more punch and was preferred |
| T3 2021 | Spatialize Stereo moves the sound out of the head; head tracking during music was annoying |
| VRTonung (Rieger) | Spatialize Stereo raises the level noticeably; much of the perceived benefit may be loudness and shrinks at matched level (no data shown) |
| SoundGuys 2025 | Spatialize Stereo can disrupt a mix; Apple's Atmos render can differ a lot from the mix |
| What Hi-Fi 2026 | Atmos sounded softer than stereo on older headphones and stereo was often preferred; AirPods Max 2 changed that |
| headphones.com 2022 (measurement, one coupler) | AirPods Pro 2's response changed after Personalized Spatial Audio was set up, even with Spatialize Stereo off |

These are the same complaints the owner has made about SSAP3's Fixed mode:
less punch, softer transients, vocals pushed back. Apple's own stereo
spatialization is not a proven improvement over stereo either.

## 5. AirPods Pro 3

| Item | Value | Label |
|---|---|---|
| Chip | Apple H2 in each earbud | Apple (specs) |
| Driver, amplifier | Custom high-excursion driver, custom high-dynamic-range amplifier | Apple (specs) |
| Microphones | Dual beamforming plus an inward-facing microphone | Apple (specs) |
| Motion | Motion-detecting and speech-detecting accelerometers on the spec page. A gyroscope is mentioned only in the newsroom post, for workouts | Apple |
| Heart rate | A PPG sensor, for workouts on iOS 26+ | Apple |
| Bluetooth | 5.3; AAC and SBC (no aptX or LDAC). Apple states no codec | Apple; Observed (SoundGuys) |
| Spatial audio | Personalized, head-tracked, on Apple devices only. Non-Apple devices get basic Bluetooth headphone use | Apple |
| Frequency response (B&K 5128, vs SoundGuys' preference curve) | About +4 dB sub-bass shelf, a dip at 100–160 Hz, **+5 to +6 dB from 2 to 8 kHz**, steep fall by 16 kHz. Bass and treble rise at low volume (volume-dependent EQ). Firmware updates have changed it | Observed (SoundGuys; LTT Labs; RTINGS) |
| Fit | A poor seal loses the bass; Adaptive EQ largely normalizes below about 2 kHz | Observed (LTT Labs; headphones.com) |
| Latency | About 183 ms over SBC (RTINGS) | Observed |
| Distortion, channel matching | Not found | — |

Sources: https://www.apple.com/airpods-pro/specs/ ,
https://www.apple.com/newsroom/2025/09/introducing-airpods-pro-3-the-ultimate-audio-experience/ ,
https://www.soundguys.com/product/apple-airpods-pro-3rd-gen/ ,
https://www.soundguys.com/why-you-dont-like-the-sound-of-the-apple-airpods-pro-3-146958/ ,
https://www.lttlabs.com/articles/2025/10/07/why-are-the-airpods-pro-3-a-nightmare-to-test ,
https://www.rtings.com/headphones/reviews/apple-airpods-pro-3

## 6. The Windows path on this PC

| Item | Value | Label |
|---|---|---|
| Codec | Windows 11 picks the first common codec from aptX Adaptive, AAC, aptX, SBC; AAC since 21H2. So AirPods should get AAC; **not verified on this PC** | Microsoft Learn: https://learn.microsoft.com/windows-hardware/drivers/bluetooth/bluetooth-classic-audio |
| Microphone use | Any app opening the AirPods microphone switches to mono hands-free audio (8 or 16 kHz); spatial processing is then meaningless | Microsoft Learn |
| Endpoint format | 48 kHz, 16-bit PCM shared mode | Verified on PC |
| Equalizer APO stages | With no `Stage:` line, commands run at post-mix (and capture) | Equalizer APO Configuration reference: https://sourceforge.net/p/equalizerapo/wiki/Configuration%20reference/ |
| Equalizer APO stock config | −6 dB preamp, then `example.txt`, a "simple bass boost" (+4 dB at 20 Hz, +2 dB at 45 Hz). Equalizer APO's docs describe it as a small volume cut and a mild bass boost | Documentation; Verified on PC |
| Head tracking | No Windows path to the AirPods' motion data was found. SSAP3's own route needs a Microsoft-signed driver (`driver/SIGNING.md`) | Observed; Verified |
| Earbud processing with a Windows source | Adaptive EQ and volume-dependent EQ appear to run on the earbuds regardless of source (reviewers measure them through non-Apple transmitters); not confirmed by Apple | Observed |

## 7. Listening research

| Study | Finding |
|---|---|
| Manor, Martens, Marui, Cabrera, JAES 63(5), 2015 | Simulated near-field crosstalk was often preferred over plain headphone stereo; far-field crosstalk less so |
| Abehsera Morell, Lee, AES 151st Convention, 2021 | For pop and rock, fully binaural mixes were rated lowest and mixes closest to stereo highest (21 listeners) |
| Riionheimo, Lokki, JAES 72(12), 2024 | Normal stereo was tonally preferred to binaural; immersion judgements were split |
| Armstrong et al., Applied Sciences 8(11), 2018 (SADIE II) | A dummy-head (KU100) HRTF was preferred overall; no listener rated their own HRTF best |
| Engel et al., JAES 70(4), 2022 | A flat headphone response was preferred for binaural content, the Harman target for stereo |
| Tomasetti, Turchet, IEEE THMS, 2023 | Musicians preferred head-tracked binaural to stereo while playing (active, not passive listening) |

Links: https://www.aes.org/e-lib/browse.cfm?elib=17638 ,
https://pure.hud.ac.uk/en/publications/binaural-mixing-of-popular-music/ ,
https://research.aalto.fi/en/publications/spatial-sound-part-1-exploring-the-impact-of-listening-room-on-pe/ ,
https://www.mdpi.com/2076-3417/8/11/2029 ,
https://aes2.org/publications/elibrary-page/?id=21564 ,
https://iris.unitn.it/handle/11572/378847

## 8. The pipeline, as far as public sources support it

```mermaid
flowchart TD
    A["Source: stereo stream, or Atmos as Dolby Digital Plus JOC<br/><i>Apple (codec list) / Observed</i>"] --> B["Decode to beds and objects<br/><i>Standard; whose decoder: Unknown</i>"]
    B --> C{"Content"}
    C -->|stereo| D["Up-mix toward 5.1<br/><i>Apple (WWDC21); method Unknown</i>"]
    C -->|Atmos| E["Render to a virtual 7.1.4 layout<br/><i>Observed (press); Dolby's Near/Mid/Far ignored: Observed</i>"]
    D --> F["Binaural rendering with an Apple-chosen HRTF,<br/>tuned speaker distance, reverb and gains<br/><i>Apple (interview); filters Unknown</i>"]
    E --> F
    G["Personalized profile from a TrueDepth ear and head scan<br/><i>Apple; what it changes beyond delay: Unknown</i>"] --> F
    H["Head pose: headphone IMU against device IMU<br/><i>Apple; latency and smoothing Unknown</i>"] --> F
    F --> I["Bluetooth (AAC) to AirPods<br/><i>Apple / Observed; where rendering runs: Unknown</i>"]
    I --> J["On-earbud Adaptive EQ (inward mic) and volume-dependent EQ<br/><i>Apple / Observed; order relative to the renderer: Unknown</i>"]
    J --> K["Ear"]
```

**Not public:**
- the HRTF data, filter lengths and per-device tuning;
- the room model (reverb time, early reflections, wet/dry mix);
- the stereo up-mix algorithm;
- what personalization changes beyond delay;
- the head-tracking latency, update rate and re-centring timing;
- any loudness compensation in spatial modes;
- where AirPods audio is rendered;
- how Adaptive EQ and the renderer interact.

## 9. What this means for SSAP3

| Apple component | Can SSAP3 do it on this PC? | Status |
|---|---|---|
| Binaural rendering of stereo | Yes | Built: two virtual speakers through KEMAR HRIRs (Measured) or a parametric model (Classic), with a room |
| Stereo up-mix (Apple: toward 5.1) | Yes, independently designed | **Not built.** A direction-based renderer is candidate 5 in `docs/BASELINE_REPORT.md` §8 |
| Apple's HRTF | No: proprietary | Generic KEMAR. The research favours trying a KU100 set (would need a download and a licence check) |
| Personalization | Only by independent means: HRTF choice by blind listening, user measurements | Not built |
| Head tracking | **No**, without a Microsoft-signed driver | Blocked by signing (`driver/SIGNING.md`) |
| Room and reflections | Yes | Built (room mix) |
| Dolby Atmos objects | On Windows, object audio goes through a spatial sound provider (Windows Sonic or Dolby Atmos for Headphones). Equalizer APO's post-mix stage sees the endpoint's PCM channels, which are stereo here (general Windows knowledge, not verified on this PC) | Out of reach: SSAP3 receives stereo |
| Adaptive EQ | No: it runs on the earbuds | Not applicable; it runs after SSAP3 anyway |
| Headphone calibration | Possible but fragile: the earbuds' volume-dependent EQ and firmware changes move the response | Not built; don't hard-code a curve |

**Bottom line:**
- Even Apple's own stereo spatialization is not reliably preferred over
  stereo. Reviewers report the same punch and vocal losses the owner hears
  in SSAP3's Fixed mode.
- The research and the baseline point the same way: keep the original
  signal's tone, transients and decorrelated bass, and add spatial cues
  only where they cost nothing measurable.
- Head tracking is the main preference driver for binaural sound, and it
  cannot run on this PC without a signed driver.
