# Changelog

## SSAP3 0.5.0-dev (unreleased, branch `development/ssap3`)

- **Quality investigation against Off (tools and docs only, no engine
  change).** The owner's brief: keep Off's loudness and bass, then remove
  roughness, then clarity, then 3D. Details are in `docs/BASELINE_REPORT.md`
  §10. All results are Simulated, on the installed 2.11.0 DLL with the saved
  settings.
  - **New PunchLab modes:**
    - `quality` (`Quality.cs`): long windowed tone tests (harmonics, slow
      and block-rate modulation), three intermodulation tests, the limiter
      by a scale test (render(x) − 2·render(x/2)), the H1 response and
      coherence, bass tone bursts and the room.
    - `fixes` (`Fixes.cs`): candidate fixes prototyped around the real
      engine. Its replay of the engine's limiter matches within 1.1e-4.
  - **Met already:** loudness 0.0 LU and the bass band within 0.1 dB of
    Off. Harmonics, intermodulation and gain modulation are below −147 dB
    at normal levels.
  - **Found:**
    - a comb on centred sound from the two virtual speakers (11.2 dB peak
      to peak, −4.8 dB at 1.25 kHz, +3.1 dB at 2.5 kHz);
    - centred low mids +2.7 dB;
    - late energy at 200–315 Hz 11–23 dB above Off's;
    - the limiter acting on 40.6 % of a loud master, with instant-attack
      distortion.
  - **Prototyped, not built:**
    - keep Off's centre above the split (with the room, a 10 ms detector,
      and the whole-top make-up within 1.5 dB): centred ripple 11.2 →
      1.5 dB peak to peak, 250 Hz +2.7 → +0.5 dB, the music's bass
      against vocals +0.5 dB (the engine's +0.4). Its cost is the loud
      master's 250–500 Hz at −1.1 dB;
    - a 2 ms look-ahead limiter with Off's own peak as its ceiling: THD of
      a −1 dBFS tone −67 → −163 dB, activity 40.6 → 35.3 %.
    - Rejected: the staged-part-only make-up (bass against vocals +0.9 dB),
      the unbounded whole-top make-up (unstable on centred material), the
      centre from 0°, and room 0.5.
  - **Known, restated for the brief's level-matched tests:** the
    level-matched listening test turns keep Off's bass off, so it does not
    play what Fixed plays.
  - **Corrected:** the baseline's THD+N of −65 to −73 dB ("make-up gain
    modulation") was a 2 s, unwindowed measurement. Measured properly it is
    −138 to −144 dB. `Baseline.Thd` now renders 12 s with a Blackman-Harris
    window.

- **Engine 2.11.0: Keep Off's bass.** The owner chose the baseline report's
  first candidate. Details are in `docs/TECHNICAL_REPORT.md` §5.15.
  - Below a fixed 250 Hz split (fourth-order Linkwitz-Riley) the output is
    the input's own stereo bass, as Off plays it; above it, the stage. Either
    renderer, on by default, its own checkbox.
  - The make-up gain scales only the stage's part and is measured above the
    split, so the input's bass keeps its exact level. It needs match
    loudness, and is ignored in a level-matched listening test. Centred bass
    is not applied while it is on.
  - Prototype on the 2.10.0 DLL (Simulated), against Off: interaural
    coherence at 63 Hz 1.00 → 0.11 (Off 0.11); side bass at 50 Hz −37.3 →
    0.0 dB; crest factor −1.5 → −0.4 dB; kick click −1.6 → −1.0 dB; bass
    group delay at 60 Hz 7.5 → 1.9 ms. Steady tones stay within 0.3 dB
    (centred) and 0.8 dB (one-sided) across the split.
  - Rejected after testing: 200 and 300 Hz splits, delaying the input's
    bass, and the subtractive form x + HP(stage − x).
  - **Original** turns it off. With it off the output is 2.10.0's; Off is
    still bit-exact.
  - **Shared state:** flag bit 4 (16) at offset 84; the app's default flags
    are 30. Older engines reject the bit and pass audio through, so the app
    and engine are updated together.
  - **Tools:** PunchLab `keepbass` mode (`KeepBass.cs`).
  - xUnit tests updated (284). New engine smoke tests: side and one-sided
    50 Hz bass, flatness from 50 Hz to 1 kHz, 3 kHz unchanged, bit-exact
    when ignored, no click when switched.
  - **CI run #63 (`a0c544a`), all jobs green:**
    - a side 50 Hz tone −8.78 dB without it, −0.030 dB with it;
    - a one-sided 50 Hz tone's far ear −1.51 → −59.9 dB;
    - steady tones 50 Hz–1 kHz within 0.17 dB (centred) and 0.69 dB
      (one-sided); centred 3 kHz unchanged;
    - earlier measurements unchanged; real-time factor 0.028.
  - **Installed 2026-12-08 15:31** (run #63 artifact, digest-verified; clean
    update log). Settings shows the checkbox ticked, with centred bass and
    the crossover greyed out; the engine record carries flags 30.
  - **The installed DLL, measured** (PunchLab `baseline`, synthetic music,
    the owner's settings, against Off): crest −0.4, click −1.0, presence
    −0.2, air −0.8 dB, against −1.5, −1.6, −0.9 and −1.5 with it off;
    interaural coherence at 63 Hz 0.11 (Off 0.11); bass group delay 1.87 ms.
    PunchLab `baseline` now has keep-Off's-bass rows and prints its limiter
    column as n/a when the setting is on (that column's reference render
    drops it too).
  - **Not heard yet.**

- **Unprocessed baseline and research (no engine change).** With 2.10.0
  installed the owner reported "Off still is better", and asked for
  research and a verified unprocessed baseline before any further DSP
  change.
  - New `docs/BASELINE_REPORT.md`:
    - the real chain;
    - Off bit-exact;
    - every module alone and removed;
    - tone, transients, mono fold-down, interaural cues, latency, group
      delay, THD+N and CPU;
    - a change log against the baseline;
    - candidates for the next change.
  - New `docs/APPLE_SPATIAL_AUDIO_RESEARCH.md`: what Apple, Dolby,
    reviewers and listening studies say, with every item labelled, and a
    pipeline diagram.
  - PunchLab `baseline` and `response` modes (`Baseline.cs`).
  - Findings:
    - Equalizer APO's stock −6 dB and sub-bass boost apply to Off too;
    - the stage turns stereo bass to mono (interaural coherence near 1
      below 125 Hz, against about 0.1 for Off);
    - centred bass costs 0.8 dB of crest factor and adds 4.4 ms of bass
      group delay;
    - voice focus costs 1.3 dB of presence on the test music;
    - the stage loses about 8 dB above 18 kHz.

- **Engine 2.10.0: Match tone, and a higher limiter ceiling.** With 2.9.0
  the owner still found that "Off still sounds more punchy and overall sounds
  better". Measured cause: through the virtual speaker pair, centred sound
  (kick, bass, vocals) has 3 dB more bass than one-sided or wide sound, so at
  matched loudness everything above about 800 Hz was 3–4 dB below Off.
  Details are in `docs/TECHNICAL_REPORT.md` §5.12–5.13.
  - **Match Off's tone** (Measured renderer, on by default, its own
    checkbox). The engine measures how much of the bass both channels share
    (100 ms) and applies that much of a −3 dB low shelf to the pair's mid,
    below about 440 Hz at ±30° (the corner follows the speakers' lateral
    angle). Centred bass now matches one-sided bass within 0.31 dB at five
    stages in the prototype; one-sided bass is untouched, uncorrelated bass
    nearly so.
  - **Limiter ceiling −0.3 dBFS** (was −1 dBFS): on a loud master it is busy
    about half as often and takes less off the kick.
  - **Original** turns match tone off too, so it still matches upstream.
    With match tone off the output is 2.9.0's except for the limiter ceiling.
    Off is still bit-exact.
  - **Shared state:** flag bit 3 at offset 84. Older engines reject it and
    pass audio through, so the app and engine are updated together.
  - **Tools:** PunchLab `adaptive` mode (prototype, limiter options, the
    smoke test's quantities); MidModel takes elevations.
  - xUnit tests updated for the new flag (282). New engine smoke tests:
    centred vs one-sided 60 Hz within 0.5 dB at four stages (and 300 Hz at
    ±30°) with at least 2 dB build-up without it, a centred 3 kHz tone within
    0.3 dB, one-sided input bit-exact, uncorrelated input within 5 %, the
    classic renderer unchanged, no click on switching, limiter peak between
    −0.5 and −0.3 dBFS.
  - **CI run #60 (`a638088`), all jobs green:**
    - centred minus one-sided 60 Hz at ±30°: 2.95 dB without match tone,
      −0.05 dB with it; the worst of the five checks is 0.09 dB;
    - a centred 3 kHz tone changes by −0.013 dB and uncorrelated noise by
      0.34 %;
    - loud noise peaks at 0.966; real-time factor 0.026;
    - Original matches upstream within 9.4e-7, and every earlier
      measurement is unchanged.

    Installed on the development PC 2026-12-08 14:19 (the run #60
    artifact, digest-verified, DLL `0C13C105…`, with a clean update log).
    On the installed DLL the test music's mid is −0.2 dB from Off (2.9.0:
    −2.9 dB), as the prototype predicted. Not heard yet.

- **Engine 2.9.0: Match loudness and Voice focus.** The owner asked for
  Fixed to have "much more punchy" bass, sub-bass, treble and voices.
  Details are in `docs/TECHNICAL_REPORT.md` §5.9–5.11.
  - **Match Off's loudness** (Settings → Soundstage, on by default). The
    stage played about 6 dB below Off, and quieter sounds thinner. The
    engine now measures the K-weighted loudness of the input and of the
    stage over about 3 s and raises the stage to match (−6 to +12 dB,
    gliding). A stereo-linked peak limiter at −1 dBFS stops the extra
    level from clipping. It is ignored during a level-matched listening
    test. It adds no EQ.
  - **Voice focus** (Measured renderer, on by default). A centred voice
    played through the two virtual speakers reaches each ear twice, which
    dips the presence region near 2 kHz. Above a fourth-order 700 Hz split,
    the part of the mix common to both channels now plays from a virtual
    speaker straight ahead. That speaker is level-matched to the pair and
    has its own fitted correction (`kCentreEq`, 3 peaking filters, from
    `tools/hrtf/HrirTableBuilder`), so a voice keeps the pair's tone
    without the comb. One-sided and uncorrelated sound stays where it was.
    The first build (`edcd548`) used a second-order split and no
    correction, and failed its own CI check: the ripple got worse. An
    offline model built from the HRIR table found both causes before the
    fix was pushed (`c842afc`).
  - **Original** turns both off, so it still matches upstream's Fixed mode.
    With both off the engine's output is 2.8.0's. Off is still bit-exact.
  - **Shared state:** flag bits 1 and 2 at offset 84. An older engine
    rejects them and passes audio through, so the app and the engine must
    be updated together (the installer does both).
  - **Not possible, and not attempted:** a 1:1 copy of Apple's spatial
    audio (proprietary, personalised HRTF, on-device tracking); reading
    the AirPods' motion sensors on this PC (needs a Microsoft-signed
    driver while Secure Boot is on); choosing the Bluetooth codec.
  - 17 new xUnit tests (280). New engine smoke tests: loudness within
    0.5 dB of the input for both renderers, the limiter ceiling, bit-exact
    Off, the level match unaffected, a centred source staying centred with
    less presence ripple, level kept, one-sided input unchanged,
    uncorrelated input nearly unchanged, and no click on switching.
  - **CI run #56 (`c842afc`), all jobs green:**
    - match loudness ends +0.025 dB (Measured) and +0.014 dB (Classic)
      from the input, and holds loud noise at a 0.891 peak;
    - voice focus cuts a centred source's 1–8 kHz ripple from 8.77 to
      5.21 dB, with its balance −3.67/+3.35 dB and its loudness +0.27 dB;
    - uncorrelated noise changes by 0.05 %;
    - real-time factor 0.018;
    - every earlier measurement is unchanged.

    Installed on the development PC 2026-12-07 19:09 (the run #56
    artifact, digest-verified, with a clean update log). Not heard yet.

- **Engine 2.8.0: centred bass, Punch and Immersive presets, and a blind
  listening test.** These come from an AirPods Pro 3 listening guide the
  owner provided. Details are in `docs/TECHNICAL_REPORT.md` §5.6–5.8.
  - **Keep bass centred** (Settings → Soundstage, on by default at
    120 Hz, 60–160 Hz). Below the crossover both ears get the same,
    room-free bass from the direct path. Above it, the stage is unchanged.
    The crossover is fourth-order Linkwitz-Riley, so the two halves sum
    flat. Settings saved before 2.8.0 load with it on, so Fixed mode
    sounds different until it is switched off.
  - **Punch** (±30°, 1 m, room 0.2, bass centred below 120 Hz) and
    **Immersive** (±45°, 1.5 m, +10°, full room, below 100 Hz) presets.
    They set the existing controls and keep the chosen renderer. Their
    values follow common mixing practice and have not been listened to yet.
  - **Listening test** (new Settings tab). Pick 2–5 of: Off, or Fixed with
    Measured or Classic, each with or without centred bass. SSAP3 shuffles
    them behind letters. For bass, sub-bass, treble and clarity you pick
    the letter you prefer, or No preference. (The first 2.8.0 build used
    sliders to score each letter 1–10 on 12 rows; the owner asked for
    preferences instead.) Reveal locks the choices, shows which letter won
    each sound and which won most, and saves the result on this PC
    (`%LocalAppData%\SSAP3\ListeningTests`). The test never changes your
    saved settings. Head tracked is not offered.
  - **Level match in the engine.** While a test runs, the engine measures
    the K-weighted (ITU-R BS.1770) loudness of all five variants at once.
    It turns the one playing down to the quietest, and never turns
    anything up. Off returns to bit-exact pass-through when the test ends.
  - **Shared state v2 stays 96 bytes.** Offset 52 is now the bass
    crossover (0 = off) and offset 84 the flags (bit 0 = level match).
    Older apps wrote 0 to both. Any other value rejects the record.
  - 31 new xUnit tests (263; 264 after the switch to preferences), plus new engine smoke tests: crossover
    flatness, a one-sided 50 Hz tone reaching both ears equally, stage
    limits, no click on toggling, rejection of bad values, the level
    match, and bit-exact Off after a test.
  - Installed on the development PC on 2026-12-07 (the CI run #48 DLL,
    digest-verified; the update log is clean). Not verified by listening yet.
  - **Fixed: Settings crashed SSAP3 in the first 2.8.0 build.** The bass
    crossover slider (minimum 60 Hz) raised a value change while the window
    was still being built. Its handler then used controls that did not
    exist yet (`NullReferenceException` in `ApplyStageFromControls`). The
    handlers now wait until the saved settings are loaded. The fix was
    reinstalled at 15:11 the same day; Settings opens with the new controls.
- **Original preset: SoundStage's own Fixed mode.** The owner asked for
  the upstream project's Fixed spatial audio "exactly with its same
  setup". Upstream engine 2.4.0 (SoundStage 0.4.0, commit `114143c`) is
  the parametric model SSAP3 keeps as the Classic renderer, with the
  speakers fixed at ±38°, no distance or height change, the full room,
  full intensity and no bass management. The new **Original** button
  (Settings → Soundstage, next to Punch and Immersive) sets exactly that,
  including the Classic renderer and centred bass off. The engine is
  unchanged (2.8.0).
  - A new engine smoke test runs a port of upstream's Fixed code
    (`audio/SSAP3Spatializer/upstream_fixed_reference.h`, test-only,
    attributed) next to SSAP3. Noise and tones at 48 and 44.1 kHz, in
    480- and 128-sample blocks, must match to within 1e-4 per sample after
    the 25 ms fade-in from Off. The test also checks that ±30° does not match.
    CI run #53 measured a largest difference of 9.4e-7 (float rounding);
    ±30° differs by 0.086.
  - Upstream's setup for Fixed is Equalizer APO with the plug-in post-mix
    on the AirPods, with Windows Sonic turned off. SSAP3 already does both.
    Upstream's driver setup (test-signing, a root CA, refusing to install
    with Secure Boot on) belongs to its head-tracking driver, not to the
    Fixed sound. It is not copied, because SSAP3 never weakens Windows security.
  - Upstream has no make-up gain either, so Original is quieter than Off,
    as upstream is: 6.19 dB (K-weighted, run #53).
  - Three new xUnit tests (267).
  - Installed on the development PC on 2026-12-07 at 17:16 (clean update
    log, same engine DLL). Not verified by listening yet.
- **Setup can remove its registry key without write access to
  `HKLM\SOFTWARE`.** Two updates on the user's PC (2026-12-06 23:49 and
  2026-12-07 00:02) logged "Could not revert step 2 (RegistryValue):
  Requested registry access is not allowed", and left `HKLM\SOFTWARE\SSAP3`
  in place. Both were started from a sandboxed tool's shell. A read-only
  probe there found that an elevated process was refused write access to
  `HKLM\SOFTWARE`, while it still had DELETE on `HKLM\SOFTWARE\SSAP3`.
  `Remove-Item` opens the parent key for full write access first. Deleting
  a key needs only DELETE on that key. The updates the user ran from their
  own window removed the key normally.
  - The new `Remove-Ssap3RegistryKey` opens the parent with read rights only.
    It refuses hive roots and their direct children, and keys that still
    have subkeys unless `-Recurse` is given.
  - The undo engine and the uninstaller's no-manifest fallback use it. The
    fallback used to hide failures (`-ErrorAction SilentlyContinue`); it
    now logs them.
  - A failed revert now names the key or file it was working on.
  - **Creating the key had the same problem.** Once the old key is removed,
    the update has to create it again. `New-Item -Path ... -Force` also
    opens the parent for full write access. In Windows PowerShell 5.1 it
    then creates the key and still throws "Requested registry access is not
    allowed", so the install would have stopped. The new
    `New-Ssap3RegistryKey` asks only for KEY_CREATE_SUB_KEY on the parent,
    which that context allows. `Set-Ssap3RegistryValue` uses it.
  - `installer/tests/Test-RegistryKeyAccess.ps1` (30 checks, no elevation,
    HKCU only) gives a parent key the same restriction: no set-value, but
    creating subkeys is allowed. `Remove-Item` and `New-Item -Force` then
    fail with the message from the log, and the two new functions still
    work. Two more checks create and undo the real product key, only where
    SSAP3 is not installed (CI). CI runs the script in the script checks
    job.
- **The case battery is saved as soon as it changes.** The case reports
  only while its lid is open, and SSAP3 shows the last reading as "NN%*"
  after that. That reading was saved only when SSAP3 exited cleanly. A
  crash, the process being ended, or a reinstall lost it, because the
  installer force-stops SSAP3, and the panel then showed an older value.
  `CaseBatterySaveGate` saves a live reading when its level or charging
  state changes. An unchanged reading is saved at most every 5 minutes, to
  keep its "last seen" time current. 8 new tests (232).
- **Renamed AirPods are recognised** (S-12 second follow-up). SSAP3 found
  paired AirPods only by "AirPods" in the Windows device name. A renamed
  pair showed "Not paired", and the battery filter then had no model, so
  it accepted messages from every Apple device nearby.
  `AirPodsDeviceIdentity` also accepts the Apple product ID that Windows
  records for the pair (vendor `0x004C`, e.g. `0x2027` for AirPods Pro 3).
  The app's finder and the diagnostics repair tool both use it.
  - With no paired model, the filter accepts only known AirPods models.
  - The sender lock takes only a sender heard at least 3 times, because some
    devices use a new address for almost every message.
  - On the user's PC the finder now finds the pair, by product ID
    `0x2027`. In two 30 s captures, the old rules changed the display 58
    and 85 times; the new rules changed it 0 times.
  - 15 new tests (224).
- **Steady Bluetooth LE battery display** (S-12 follow-up). Other people's
  AirPods Pro 3 nearby could pass the model and RSSI filter, and the window
  showed whichever advertisement arrived last. A 30 s capture on the user's
  PC heard 3 such senders, and the display changed 11 times.
  `AdvertisementSenderLock` keeps one sender: the strongest after a 3 s
  listen. It moves only when that sender is silent for 12 s (AirPods rotate
  their address), or when another sender stays at least 8 dB stronger for
  10 s. An identity-resolved sender always wins. A tooltip on the battery
  source says how many other nearby pairs are ignored. Replaying the capture
  gives 0 changes. 7 new tests.
- **Temporary development driver signing** (`tools/dev/Ssap3DevSigning.ps1`,
  `tools/dev/README.md`). For a dedicated development PC only, so that the
  driver and real head tracking can be tested before Microsoft signs it.
  - The certificate is generated locally: `CN=SSAP3 Temporary Driver
    Signing`, RSA 3072/SHA-256, a non-exportable key, code signing only, not
    a CA, valid 1–90 days.
  - Commands cover the whole lifecycle: GenerateCertificate,
    InstallCertificate, SignDriver, VerifySignature, CheckCertificate,
    RenewCertificate, RemoveCertificate, Enable/DisableTestSigning,
    InstallDriver, RemoveDriver, Report and WatchTracking.
  - Statuses are reported separately: cryptographically signed, locally
    trusted, accepted under test signing, and Microsoft-signed (never, for
    this package).
  - The tool refuses while Secure Boot is on, which Windows requires for
    test mode. It never changes firmware, Memory Integrity, Defender or Code
    Integrity policy, and touches only its own certificates, packages and
    test-signing change.
  - SSAP3 Setup still refuses the package. The production path is unchanged.
  - CI rehearses the full lifecycle on a throwaway runner certificate
    (`tools/dev/Test-DevSigning.ps1`; run #35: 93 checks). GitHub's runner
    image already runs in test mode, so CI also loads the
    development-signed driver in the kernel on a root-enumerated test device
    (no Bluetooth). There it checks that the device starts, that the
    control interface answers with protocol v4, and that its access checks
    hold, then removes everything. CI also checks that published driver
    artifacts stay unsigned, and that production setup never references the
    tool.
  - `driver\package-driver.ps1` no longer test-signs, and
    `tools\dev\New-DevTestCertificate.ps1` is replaced.
- **Driver signing readiness** (`driver/SIGNING.md`,
  `docs/DRIVER_TEST_REPORT.md`). Microsoft's signature itself still needs
  the maintainer's organization, EV certificate and Partner Center account.
  - **Stricter signature rule** in packaging and Setup:
    - the root is pinned to Microsoft;
    - the driver-publisher EKU is required;
    - the `.sys` and `.inf` must be exactly the signed files;
    - the INF must be SSAP3's own.

    Tested on real WHQL and attestation catalogs; CI tests unsigned,
    tampered and spoofed-publisher packages.
  - `installer\Test-Ssap3Driver.ps1`: a read-only driver health check. It
    reports signature, system security, install, device state, control
    interface and head-tracking freshness, each level separately.
  - `driver\Sign-AttestationCab.ps1`: EV signing of the submission CAB.
  - Setup and uninstall now say when Windows needs a restart to finish a
    driver change.
  - **Driver protocol v4**, after an independent review with no critical
    or high findings:
    - access-checked IOCTLs;
    - an exact outbound packet allowlist;
    - capped parked sessions;
    - close requests that reach the Bluetooth stack during device stop;
    - `FILE_DEVICE_SECURE_OPEN`;
    - read-buffer and CLOSE fixes;
    - IRQL annotations.

- **Spatial engine 2.7.0: timbre correction and a renderer choice**, after a
  listening test of 2.6.0. On AirPods Pro 3, the measured renderer sounded
  thin, harsh or muffled, and spatially wrong. Measurement confirmed it:
  - the ±30° stage was 6–9 dB down below 100 Hz, a measurement artifact of
    128-tap HRIRs;
  - it was 3–10 dB off around 1.3, 4 and 8 kHz.

  Changes:
  - A fitted 6-biquad stage EQ now flattens the stage to within about ±1 dB
    (the 8 kHz notch is filled only partly). It applies to both ears alike,
    so the ITD is unchanged.
  - The trim is now 0.35, which keeps the bass headroom of the classic
    renderer.
  - **Settings → Soundstage → Renderer**: Measured or Classic (the earlier
    parametric model), switchable without clicks.
  - The choice uses the shared record's formerly reserved field. Older
    writers' 0 means Measured; any other value is rejected.
  - New tests cover tonal balance, the classic renderer, invalid renderer
    values and renderer-switch clicks.
- **Measured-HRTF soundstage** (`docs/TECHNICAL_REPORT.md` §5). The spatial
  engine (version 2.6.0) convolves each virtual speaker with measured
  head-related impulse responses (MIT KEMAR, credited in `THIRD_PARTY.md`)
  instead of the parametric model.
  - Directions are interpolated between measurements.
  - The ITD is exact to a fraction of a sample at any device rate.
  - Filter updates crossfade, so turning the head never clicks.
  - Loudness and headroom match the previous renderer.
  - The table is generated offline (`tools/hrtf`) and compiled in. The engine
    loads no files.
  - New C++ tests cover:
    - ITD/ILD at known directions, left/right mirroring, front/back and
      elevation differences;
    - consistency from 8 to 384 kHz;
    - loudness;
    - clicks while the head sweeps or the stage moves;
    - bit-exact Off after On;
    - real-time headroom.
- **Motion providers** (`docs/TECHNICAL_REPORT.md`). Tracked mode now runs on
  a provider interface (`IMotionSource`) with three implementations:
  - AirPods sensors over the AAP driver;
  - an authenticated, encrypted **companion** device
    (`docs/COMPANION_PROTOCOL.md`);
  - a clearly labelled **simulator** for development.

  Providers can be switched in Settings without restarting the audio engine.
- **Tracking states.** Tracked mode always shows an explicit state: Off,
  Fixed, Unavailable (with the reason), Starting, Live, Degraded, Lost or
  Recovering. It shows whether measurements are real or simulated, and it
  never silently behaves like Fixed.
- **Pitch and roll** from a guided nod calibration, saved per fit and
  rejected if the fit changes.
- **Diagnostics** show:
  - provider, real vs simulated, and state;
  - last measurement age, rate and transport delay;
  - calibration;
  - errors.
- `SSAP3-TransportProbe --investigate`: a read-only check of every Windows
  interface for AirPods motion access. `--companion-sim`: a simulated
  reference companion.
- `driver/SIGNING.md` now has a full signing checklist.

- **Head tracking decoder rebuilt from the documented motion protocol**
  (`HARDWARE_COMPATIBILITY.md`, *Motion protocol*):
  - motion packets are parsed as RTBuddy SensorDataWX protobuf. The old fixed
    offsets misread every 80-byte packet;
  - yaw comes from the fused attitude quaternion (Q15) as its twist about the
    gravity-aligned axis, so it works however the bud sits in the ear. The
    old heuristic is gone;
  - the AirPods' sensor-service announcements are used to find a dynamically
    numbered `devmotion6` service. Otherwise the app tries 16, then 14, and
    locks onto the one that streams;
  - unexplained attitude jumps re-anchor instead of snapping (for example a
    bud switch, detected with the rotation-rate field);
  - `SSAP3-TransportProbe <address> Motion` prints the decoded stream for
    first-run hardware checks.
- **Driver protocol v3:**
  - inbound L2CAP MTU raised to 2582 (iOS's value) so the AirPods announce
    the motion service; the queue stays bounded;
  - opcode `0x17` from user mode is limited to the documented sensor
    start/stop command (S-29);
  - compile-time structure-size checks.

- **Driver signing preparation:**
  - CI builds the Partner Center attestation CAB
    (`ssap3-driver-attestation-cab-unsigned`), with `.sys`, `.inf`, `.pdb`
    and an Inf2Cat catalog in one `ssap3aap\` folder.
  - CI runs `driver/Test-DriverImage.ps1`, which checks the HVCI-relevant PE
    properties and that only non-executable pool is used.
  - CI runs Microsoft's Windows driver CodeQL queries (WHCP 26H1 pack
    1.10.0) and fails on any must-fix result.
  - `driver/SIGNING.md` walks the maintainer through the EV certificate,
    Hardware Developer Program registration, signing, submission and first
    install.
- **Fixed-mode soundstage verified** on the development PC with AirPods Pro
  3. Installed with `Install-SSAP3Local.ps1`, now with a transcript at
  `artifacts\install-local.log`. Two installer bugs found by that first run
  are fixed: `$PSScriptRoot` in parameter defaults, and the setup log writing
  into function return values.

- **Spatial engine on an existing Equalizer APO:** the engine task can now
  use an Equalizer APO 1.4.2 that you installed with its official installer,
  instead of a bundled copy. It hardens that install:
  - the config folder is made admin-only for writing (S-23);
  - the update-checker task is removed (S-24);
  - Equalizer APO's load paths must be admin-only (S-26);
  - Device Selector attachments are kept (S-25);
  - the plug-in is scoped to the AirPods endpoints by GUID (S-28).

  Every change is recorded and restored on uninstall.
- **Fixed** Setup's admin-only check (S-27). It counted read-only ACEs as
  write access, failed on capability SIDs, and could not read registry ACLs
  in Windows PowerShell 5.1. Each of these would have stopped every install.
- Added `installer/Install-SSAP3Local.ps1` and `Uninstall-SSAP3Local.ps1` to
  install a staged package without Inno Setup, plus `build-installer.ps1
  -StageOnly`.
- Added `tools/dev/Get-SpatialEngineArtifact.ps1`. It accepts a CI-built
  engine DLL only if its zip matches the digest GitHub recorded, and checks
  that the DLL is a PE32+ x64 DLL.
- `build-installer.ps1` now finds a per-user .NET SDK when the machine-wide
  `dotnet.exe` has no SDK.

- Renamed the product to **SSAP3** (Spatial Sound for AirPods Pro 3). This
  covers assemblies, namespaces, executables, driver, DSP, installer and
  brand mark. Upstream attribution is kept in `THIRD_PARTY.md`.
- Added the repository audit: `ARCHITECTURE_AUDIT.md`, `SECURITY_AUDIT.md`,
  `HARDWARE_COMPATIBILITY.md`, `IMPLEMENTATION_ROADMAP.md` and
  `DEVELOPMENT_STATUS.md`.
- Enabled the .NET security analyzers (`AnalysisModeSecurity=All`) as build
  errors. P/Invokes now load native DLLs from System32 only, and AES usage
  is confined to a validated single-block helper.
- The app manifest now declares `asInvoker`, so the app never runs elevated.
- **Security:** fixed all critical and high findings from `SECURITY_AUDIT.md`
  in source:
  - root-CA trust, the ProgramData LPE and the Test Mode installer are gone;
  - the DSP out-of-bounds read is fixed;
  - the driver has session caps, bounded waits, a race-free reader stop, PDO
    address binding and an outbound allowlist, and its INF device security
    is now in the `.HW` section;
  - the system-wide engine's security change is opt-in and restored exactly.

  `SECURITY_REPORT.md` tracks the status of each finding.
- **Protocol:** strict AACP framing. Listening-mode changes are reported only
  when the AirPods confirm them. Conversation-awareness notifications are
  parsed. AirPods Pro 3 IDs are added: Bluetooth product ID `0x2027` was
  observed; the advertisement model ID `0x2720` is inferred.
- **Motion:** quaternion head-pose estimator with recenter, timestamped
  One-Euro SLERP smoothing, glitch rejection, hold/lost/resume states and
  drift correction. Kernel receive timestamps; measured driver-to-app
  latency.
- **Spatial engine:** v2 validated state record, per-sample parameter
  interpolation, crossfaded mode changes, configurable speaker angle,
  distance, height, room and intensity.
- **App:** a supervised motion service with bounded reconnect backoff,
  sleep/resume handling and explicit "Bluetooth off" / "audio only" /
  "motion stalled" states. Adds Recenter, a live top-down soundstage view,
  a settings window, SSAP3's own conversation switching, `--tray` autostart
  and redacted diagnostics.
- **Installer:** manifest-driven install with rollback, idempotent standard
  and complete uninstall, and a before/after system-state verifier. The
  driver is installed only when Microsoft-signed.
- **Engineering:** 115 xUnit tests including randomized-input tests, a
  CycloneDX SBOM generator, and CI for builds, tests, native code, CodeQL,
  gitleaks, dependency review and script checks, with SHA-pinned actions.

## SoundStage 0.4.0 (upstream) — Compatibility and diagnostics

- Fixed a boot-state bug that could leave Test Mode active for one session but
  disabled in BCD for the next restart, causing driver problem code 52.
- Added persistent Test Mode verification and repair to both setup phases.
- Added the Apple UARP service as a fallback driver PDO when Windows does not
  recreate the AAP PDO after an AirPods reconnect.
- Added automatic and manual AAP/UARP service refresh through the documented
  Windows Bluetooth service API.
- Added periodic classic connection-state reconciliation without treating a
  randomized BLE advertisement address as the paired control address.
- Added robust BLE watcher restart and passive-scan fallback for vendor
  adapters that reject active scanning.
- Added **Repair** and **Report** actions to the tray panel.
- Added a one-click diagnostic ZIP containing Windows, Bluetooth, audio,
  Code Integrity, BCD, PnP, service, installer, and application state.
- Added explicit diagnostics for Windows 10, Windows 11 Insider builds,
  TP-Link/BARROT adapters, Apple AAP/UARP presence, and the A2DP/HFP route.
- Kept the v0.3 spatial renderer and head-tracking tuning unchanged.

## SoundStage 0.3.0 (upstream) — Experimental prerelease

- Added a compact English WPF tray control center.
- Added ANC, Transparency, Adaptive, and Off AAP controls.
- Added generic Apple AAP profile matching for known AirPods product IDs.
- Added live left/right/case battery and charging telemetry.
- Added a system-wide Fixed binaural room renderer.
- Added calibrated and adaptively smoothed AirPods head tracking.
- Added reversible Equalizer APO endpoint-effect chaining.
- Added two-stage test-driver install with BCD backup and BitLocker handling.
- Added reversible driver, certificate, audio-effect, and Test Mode uninstall.
- Added a single `SoundStage-Setup.exe` with Apps & Features integration.
- Added automatic migration from pre-SoundStage development builds.
- Added single-instance and responsive tray behavior.
- Added the SoundStage AirPods-in-case visual identity.
