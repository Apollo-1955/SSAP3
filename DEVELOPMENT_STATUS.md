# SSAP3 development status

- **Branch:** `development/ssap3` (from `main` at `114143c`)
- **Updated:** 2026-12-08

## Milestones

| # | Milestone | State |
| --- | --- | --- |
| 1 | Repository and architecture audit | **Done** |
| 2 | Project transformation (identity, security fixes, CI) | **Done.** CI builds and tests everything on every push (first all-green run: #4) |
| 3 | Bluetooth and AAP | **Implemented and unit-tested.** Not hardware-verified (no signed driver) |
| 4 | Motion streaming and quaternion head tracking | **Implemented and unit-tested.** Not hardware-verified |
| 5 | Spatial engine | **Implemented:** measured-HRIR (MIT KEMAR) convolution with crossfaded updates and a fitted timbre correction; the classic parametric renderer is selectable; configurable stage and room. 2.6.0 was heard and judged worse; 2.7.0 (with the fixes) was heard and judged good (subjective listening test, Fixed mode). 2.8.0 adds centred bass, Punch/Immersive presets and a level-matched blind listening test (CI-tested, not yet heard). 2.9.0 adds match loudness and voice focus (installed; the owner still preferred Off). 2.10.0 adds match tone and a −0.3 dBFS limiter (CI-tested, installed 2026-12-08; the owner still preferred Off). An unprocessed baseline (`docs/BASELINE_REPORT.md`) now gates every further DSP change. 2.11.0 keeps Off's own stereo bass below 250 Hz, the baseline's first candidate (prototyped against the baseline, CI-tested, installed 2026-12-08 15:31; not heard yet). SOFA import not started |
| 6 | Windows audio integration | **Partial:** opt-in Equalizer APO host with exact restore. Exclusive-mode detection not started |
| 7 | AirPods controls | **Partial:** confirmed listening modes; conversation switching on AirPods speech notifications. Mic VAD not wired; AACP battery parsed |
| 8 | App and tray | **Partial:** tray panel and a 6-tab settings window (Listening test added in 2.8.0). Not the full 11-page app |
| 9 | Installer, updater, uninstaller | **Implemented. Install executed** on this PC (2026-11-13 and 2026-11-14; a failed first attempt rolled back cleanly). Uninstall not yet run. No updater |
| 10 | Security and hardware validation | **Partial:** see `SECURITY_REPORT.md` §6 |
| 11 | Production release | **Blocked:** attestation signing, code-signing certificate, hardware validation |

## Commits on this branch

| Commit | Change |
| --- | --- |
| `6eb2c13` | docs: architecture, security and hardware audits |
| `8a3d870` | chore: rename project to SSAP3 (plus security analyzers, DLL search policy, `asInvoker`) |
| `e3b2074` | security(driver): bounded waits, session caps, PDO address binding, outbound allowlist |
| `a1e1fee` | security(audio): validated shared state, crossfaded mode changes |
| `4ba926e` | feat: protocol, motion and connection core; supervised control center; 115 tests |
| `b98e17d` | security(installer): manifest-driven setup, verifier, SBOM, dev tools, CI |
| `c1e151d` | docs: install/development/architecture guides, security report, status |
| `414b091`–`0f29dec` | CI to green: SDK pin, C# 14 overload fix, `NOMINMAX`, `C4018` fix (runs #1–#4) |
| `c27f642`–`2fe076c` | Equalizer APO hardening (S-23 to S-28), installer fixes from the first elevated run, Fixed mode confirmed by a listening test |
| `99555e1`–`7e64910` | Driver pre-submission pipeline: attestation CAB, HVCI image checks, Microsoft driver CodeQL, PDB (runs #9–#12) |
| `99ed229`–`8d8082e` | SensorDataWX motion decoder; driver protocol v3 (MTU 2582, `0x17` allowlist) (run #14) |
| `1bbc87d`–`41253d1` | Motion sources (AirPods sensors, companion, simulator), tracking states, nod-calibrated pitch/roll, companion protocol, `--investigate` (run #16) |
| `d93db80`–`855e6c6` | Measured-HRIR renderer (engine 2.6.0); deterministic pairing-code test (runs #18–#20) |
| `14d8a5a`–`62c6b78` | Engine 2.7.0 (stage EQ, Classic/Measured switch); installer waits for SSAP3 to exit; Measured judged good (runs #22–#23) |
| `85f4495`–`3946d76` | Signing verification, EV-signing helper, driver protocol v4 (runs #27–#29) |
| `0b4fc23`–`1a2ce63` | Temporary development signing for test-mode development PCs (runs #31–#35) |
| `2a68412` | Engine 2.8.0: centred bass, Punch/Immersive presets, level-matched blind listening test (run #48) |
| `1552ff3` | fix(app): opening Settings crashed SSAP3 (crossover slider raised ValueChanged during `InitializeComponent`) |
| `b192563` | Listening test asks "Which do you prefer?" per sound instead of 1–10 sliders (run #52) |
| `1a234e0` | Original preset (upstream SoundStage's own Fixed mode) and an engine test against a port of upstream's code (run #53) |
| `edcd548`–`aac0142` | Engine 2.9.0: match loudness and voice focus (runs #55–#56); installed |
| `4595327` | `tools/dev/EngineLab` (PunchLab, MidModel): why Off still sounds punchier than 2.9.0 |
| `a638088` | Engine 2.10.0: match tone, limiter ceiling −0.3 dBFS (run #60) |
| `1b8f845` | Unprocessed baseline and research; PunchLab `baseline` (run #62) |
| `a0c544a` | Engine 2.11.0: keep Off's bass below 250 Hz; PunchLab `keepbass` (run #63) |

## Verification status

The status legend:

- **Tested (simulated):** passes automated tests without hardware.
- **Executed:** run for real on this PC.
- **Hardware-verified:** observed working with AirPods Pro 3. So far only
  the Fixed-mode soundstage (a subjective listening test) has reached this
  state.

| Area | Implemented | Tested (simulated) | Executed on this PC | Hardware-verified |
| --- | --- | --- | --- | --- |
| Managed build, 0 warnings, security analyzers | ✓ | n/a | ✓ | n/a |
| Core tests (284 on this PC, 2026-12-08) | ✓ | ✓ | ✓ | — |
| Motion providers (AirPods sensors, companion, simulator) and tracking states | ✓ | ✓ (simulator end to end; companion over loopback TCP) | Installed with the 2026-11-14 build; not exercised with motion (no driver, no companion app) | — (no signed driver, no companion app) |
| Pitch/roll nod calibration | ✓ | ✓ (arbitrary simulated mountings) | — | — |
| Windows motion-access investigation | ✓ | n/a | ✓ (`--investigate`: no user-mode path; see `docs/TECHNICAL_REPORT.md` §2) | n/a |
| Motion protocol (SensorDataWX protobuf, quaternion yaw, service discovery, MTU 2582) | ✓ | ✓ (synthetic packets in the documented layout; byte-exact vs 6 published commands) | — (needs the signed driver) | — |
| App launch, status rendering, `--tray` | ✓ | — | ✓ (Bluetooth off, no driver) | — |
| BLE advertisement probe | ✓ | — | ✓ (radio off, so 0 advertisements) | — |
| BLE battery sender lock (`AdvertisementSenderLock`, S-12 follow-up) | ✓ | ✓ (8 unit tests: acquire, interleaved pairs, address rotation, takeover, identity, one-message senders) | ✓ Installed 2026-12-06. The installed panel still flickered, because the pair was "Not paired" (see the next row) | — (the lock cannot prove which pair is the user's) |
| Renamed-AirPods recognition (`AirPodsDeviceIdentity`, product ID `0x2027`) and known-model-only filter | ✓ | ✓ (14 unit tests) | ✓ The finder finds the user's renamed pair (connected, product ID `0x2027`, model filter `0x2720`). Two real 30 s captures replayed through the old and new rules: 58 and 85 display changes before, 0 after. Installed 2026-12-06 23:49: the panel says "Connected (audio only)" and the battery holds steady | **Partly (User report, 2026-12-06):** buds 70 % and case 90 % in SSAP3 vs 70 % and 91 % on the user's iPad, which matches within the advertisement's 10 % steps. Ownership is still unproven (no IRK) |
| Case battery saved as soon as it changes (`CaseBatterySaveGate`) | ✓ | ✓ (8 unit tests: first reading, repeats, level and charging changes, 5-minute refresh, clock moving backwards) | ✓ Installed 2026-12-07 00:02. With the buds in the open case, the live 90 % was written to `settings.json` at once (00:07:41), with the app still running. It survived the 00:33 reinstall (the panel showed "90%*" afterwards) | — (the case value is a 10 % step from an unverified sender) |
| Spatial engine (C++) and its tests | ✓ | ✓ (CI run #4: `/W4 /WX` build, all tests pass) | ✗ (no MSVC locally) | — |
| Measured-HRIR renderer (KEMAR table, offline converter, crossfaded updates) | ✓ | ✓ design checked offline (C# port on the generated table); **CI run #19: `/W4 /WX` build, CodeQL clean, all HRIR, click and real-time tests pass** (`docs/TECHNICAL_REPORT.md` §5.3) | ✓ engine 2.6.0 installed, then 2.7.0 (CI run #23 artifact, digest-verified; install log clean), 2026-11-14 | **Fixed mode ✓ (engine 2.7.0, 2026-11-14):** the user compared Measured and Classic on AirPods Pro 3 and found Measured good. The uncorrected 2.6.0 had been judged worse (thin bass, harsh or muffled tone, space felt wrong). This is a subjective listening test; head-tracked rendering is not verified (needs the signed driver) |
| Centred bass, Punch/Immersive presets, blind listening test with engine level match (engine 2.8.0) | ✓ | ✓ 31 xUnit tests (shared-state fields, presets, shuffle, preferences, reveal). **CI run #48:** `/W4 /WX` build; crossover flat within 0.024 dB; a left-only 50 Hz tone's ear difference 0.20 → 0.0057; Off, Measured + bass and Classic level-matched within 0.012 dB, never louder; bit-exact Off afterwards; 1.8 % of one core | ✓ **Installed 2026-12-07 14:32** (elevated update after a passing preflight; 13 steps reverted and re-applied, no revert errors). The engine DLL is the run #48 artifact (zip digest-verified; DLL SHA-256 `D857686D…0659` in place), and the installed `SSAP3.exe` matches the staged build. **That app crashed when Settings opened** (user report; Application log `NullReferenceException` in `ApplyStageFromControls`), so the new controls could not be reached. Fixed in `1552ff3`, **reinstalled 15:11** (same clean update log, same DLL). Through UI Automation: the installed build opens Settings with centred bass, the 120 Hz crossover, Punch, Immersive and the Listening test tab. On the development build, Start gave letters A–C with the level-match flag set, and End put back Fixed, flags 0 and 120 Hz. **The test now asks "Which do you prefer?"** for bass, sub-bass, treble and clarity instead of 1–10 sliders (owner's request). This was driven through UI Automation on the development build: 16 choices, 4 of 4 answered, the reveal showed each sound's winner and the most preferred letter, choices locked afterwards, and End put back the saved mode. **Reinstalled 15:36** (clean log, same DLL; installed `SSAP3.exe` matches the staged build) | — (not heard yet) |
| Original preset: upstream SoundStage's Fixed mode (Classic, ±38°, 1 m, 0°, full room, bass not centred) | ✓ | ✓ 3 xUnit tests (values, record). **CI run #53:** against a port of upstream engine 2.4.0 (`upstream_fixed_reference.h`), noise and tones at 48 and 44.1 kHz in 480- and 128-sample blocks match within **9.4e-7** per sample after the fade-in (±30° differs by 0.086). The original is **6.19 dB quieter** than the input (K-weighted) | ✓ **Installed 2026-12-07 17:16** (preflight OK, clean update log, same engine DLL; installed `SSAP3.exe` matches the staged build). The Original button and its tooltip were found through UI Automation on the installed build (not clicked) | — (not heard yet) |
| Match loudness (K-weighted make-up gain, −1 dBFS limiter) and voice focus (virtual centre speaker with a fitted correction) (engine 2.9.0) | ✓ | ✓ 17 xUnit tests (defaults, older settings, flag round trip, rejection of unknown bits, presets, Original, listening test). **CI run #56:** `/W4 /WX` build; the stage ends +0.025 dB (Measured) and +0.014 dB (Classic) from the input's loudness; loud noise held at a 0.891 peak; Off bit-exact. A centred source's 1–8 kHz ripple goes from 8.77 to 5.21 dB, with balance −3.67/+3.35 dB and loudness +0.27 dB. A one-sided source is unchanged, uncorrelated noise changes by 0.05 %, and switching does not click. 1.8 % of one core. (Run #55 failed the ripple check; see `docs/TECHNICAL_REPORT.md` §5.10) | ✓ **Installed 2026-12-07 19:09** (preflight OK; 13 steps reverted and re-applied, no revert errors). The engine DLL is the run #56 artifact (zip digest-verified; DLL SHA-256 `F726BB4A…CAA2A` in place), and the installed `SSAP3.exe` matches the staged build. Through UI Automation on the installed build, Settings shows both checkboxes ticked, and Voice focus is enabled with Measured (not clicked). The saved mode was Off | ✗ **User report (2026-12-08):** "Off still sounds more punchy and overall sounds better than the fixed soundstage". Measured cause: centred sound comes out 3 dB bass-heavy through the speaker pair, so at matched loudness everything above about 800 Hz is 3–4 dB below Off (`docs/TECHNICAL_REPORT.md` §5.12). Fix built as engine 2.10.0 (next row) |
| Match tone (correlation-scaled −3 dB mid low shelf, corner by lateral angle) and limiter ceiling −0.3 dBFS (engine 2.10.0) | ✓ | ✓ xUnit tests updated (flag 8, defaults and older settings, round trip, rejection of bit 4, presets, Original, listening test; 282 pass locally). Prototype on the 2.9.0 DLL (C#, PunchLab `adaptive`): centred minus one-sided bass 2.9–3.0 → within 0.31 dB at five stages; music mid −2.9 → −0.2 dB and kick click −4.3 → −1.5 dB from Off. **CI run #60:** `/W4 /WX` build; centred minus one-sided 60 Hz 2.95 → −0.05 dB at ±30°, worst of five checks 0.089 dB; centred 3 kHz −0.013 dB; uncorrelated 0.34 %; one-sided and Classic bit-exact; no click; peak 0.966; real-time factor 0.026 | ✓ **Installed 2026-12-08 14:19** (preflight OK; 13 steps reverted and re-applied, no revert errors). The engine DLL is the run #60 artifact (zip digest-verified; DLL SHA-256 `0C13C105…` in place). PunchLab on that DLL with the owner's settings: music mid −0.2, presence −0.9, air −1.5, click −1.6 dB from Off, loudness 0.0 dB. Through UI Automation, Settings shows Match loudness, Voice focus and Match tone ticked and enabled (not clicked), and the engine record carries flags 14. The saved mode was Off | ✗ **User report (2026-12-08):** "Off still is better". Then an unprocessed-audio baseline and research (`docs/BASELINE_REPORT.md`, `docs/APPLE_SPATIAL_AUDIO_RESEARCH.md`): what is left against Off is not tone but transient softening, stereo bass turned mono (IACC about 1 below 125 Hz), bass group delay and an 18 kHz+ loss |
| Keep Off's bass: the input's own stereo bass below a 250 Hz LR4 split, the stage above it, make-up measured above the split; needs match loudness, ignored in a level-matched test (engine 2.11.0) | ✓ | ✓ xUnit tests updated (flag 16, defaults and older settings, round trip, rejection of bit 5, presets, Original, listening test; 284 pass locally). Prototype on the 2.10.0 DLL (C#, PunchLab `keepbass`) with the owner's settings, against Off: IACC at 63 Hz 1.00 → 0.11 (Off 0.11), side bass at 50 Hz −37.3 → 0.0 dB, crest −1.5 → −0.4 dB, kick click −1.6 → −1.0 dB, bass group delay 7.5 → 1.9 ms. **CI run #63 (all jobs green):** `/W4 /WX` build at the first attempt; a side 50 Hz tone −8.78 dB without it, −0.030 dB with it; a one-sided 50 Hz tone's far ear −1.51 → −59.9 dB; steady tones 50 Hz–1 kHz within 0.17 dB (centred) and 0.69 dB (one-sided); centred 3 kHz −1.2e-6 dB; bit-exact when ignored; no click; earlier measurements unchanged; real-time factor 0.028 | ✓ **Installed 2026-12-08 15:31** (preflight OK; 13 steps reverted and re-applied, no revert errors). The engine DLL is the run #63 artifact (zip digest-verified; DLL SHA-256 `8EA84882…D800` in place), and the installed `SSAP3.exe` matches the staged build. Through UI Automation, Settings shows Keep Off's bass ticked and enabled, with centred bass and the crossover slider greyed out (not clicked); the engine record carries flags 30. The saved mode was Off. PunchLab `baseline` on that DLL with the owner's settings (synthetic music, against Off): crest −0.4, kick click −1.0, presence −0.2, air −0.8 dB (−1.5, −1.6, −0.9, −1.5 with keep Off's bass off); side input at 31.5–125 Hz within 0.9 dB of Off; IACC at 63 Hz 0.11 (Off 0.11); bass group delay at 60 Hz 1.87 ms (7.59 with centred bass); THD+N at 60 Hz ~~−95.8 dB~~ (withdrawn: a 2 s unwindowed test; −144 dB measured properly). **Quality investigation (PunchLab `quality` and `fixes`, Simulated, `docs/BASELINE_REPORT.md` §10):** loudness 0.0 LU and bass within 0.1 dB of Off; no harmonic, intermodulation or modulation products above −147 dB at normal levels. Left against Off: an 11 dB comb on centred sound, +2.7 dB centred low mids, smear at 200–315 Hz, and the limiter on loud masters. As designed, the level-matched listening test turns keep Off's bass off, so it does not play what Fixed plays | — (not heard yet) |
| Driver signing verification (`Test-Ssap3Driver.ps1`, Setup's signature rule, `Sign-AttestationCab.ps1`) | ✓ | ✓ CI: unsigned, tampered and spoofed-publisher packages; EV-helper rehearsal | ✓ on real Microsoft-signed catalogs on this PC (79 WHQL and 1 attestation accepted, 5 third-party refused; a one-bit change detected); health check on this PC: all security checks pass, driver not installed | — (no Microsoft-signed SSAP3 driver yet) |
| Temporary development signing (`tools/dev/Ssap3DevSigning.ps1`): local certificate, signing, four-level verification, gated test mode, driver install and removal, tracking watcher | ✓ | **CI run #35: 93 checks.** These cover the full lifecycle on a throwaway runner certificate (`tools/dev/Test-DevSigning.ps1`). On a root-enumerated test device (no Bluetooth), the **kernel loaded the development-signed driver under test signing**, the device started, the control interface answered with protocol v4, and its access checks held. The driver was then removed cleanly | ✓ read-only checks, certificate round trip and watcher on this PC. Test mode is **blocked by Secure Boot** here, by design | — (needs a development PC with AirPods and Secure Boot off; `tools/dev/README.md`) |
| Driver (C) | ✓ | protocol v4 after an independent review: compiles, links, passes InfVerif, the HVCI image checks, Microsoft's driver CodeQL suites and Inf2Cat; submission CAB built; signing-pipeline checks 16/16 (CI run #29). Loaded only on a CI test-mode runner, development-signed and without Bluetooth (CI run #35) | ✗ (no WDK locally) | — |
| Installer and uninstaller | ✓ | parse-checked; permission hardening and exact restore tested non-elevated on a scratch folder (S-23, S-27); registry key removal without parent write access (`installer/tests/Test-RegistryKeyRemoval.ps1`, 2026-12-07) | **Install ✓** (`Install-SSAP3Local.ps1 -EnableSpatialEngine`, 2026-11-13; rollback also exercised by a failed first attempt). Updates on 2026-12-06 23:49 and 2026-12-07 00:02 could not remove `HKLM\SOFTWARE\SSAP3` (fixed by `Remove-Ssap3RegistryKey` and `New-Ssap3RegistryKey`). **Update ✓ 2026-12-07 00:33**, started from the same restricted context: "Reverted step 2", all 13 steps applied, product key re-created. Uninstall ✗ not yet run | — |
| Spatial engine deployed in the Equalizer APO host | ✓ | — | ✓ plug-in installed and scoped to the AirPods endpoint; the app writes fresh state (≈200 ms old, engine limit 750 ms) | **Fixed mode ✓:** the user heard a clear difference between Off and Fixed on AirPods Pro 3 (subjective listening test, 2026-11-13; state record confirmed `Mode=Fixed`). Tracked mode not verified (needs the signed AAP driver) |
| Package staging (`build-installer.ps1 -StageOnly`) | ✓ | — | ✓ (app published, SBOM written, engine DLL added from the CI artifact) | n/a |
| System-state verifier | ✓ | — | ✓ (`-Verify` pass) | n/a |
| CI workflow | ✓ | — | ✓ (runs on every push) | n/a |

## CI history

| Run | Commit | Result |
| --- | --- | --- |
| #1 | `414b091` | CodeQL C# and C/C++, gitleaks and script checks passed. The spatial engine compiled cleanly. Two failures: the managed test build (the runner used a newer SDK, and C# 14 binds `array.Reverse()` to the in-place span overload) and the spatial-engine tests (failure text only in the sign-in-gated log). Fixed with a `global.json` SDK pin, an explicit `Enumerable.Reverse`, test-failure annotations, and a separate driver job. |
| #2 | `fda1a94` | Managed job green. The spatializer test failed to compile (`C2589`: the `windows.h` `max` macro shadowed `std::max`). Driver failed with no detail. |
| #3 | `d56b0d3` | Spatial engine built and passed all tests. Driver: `queue.c(230)` `C4018` signed/unsigned compare against `FIELD_OFFSET`, fatal under `/WX`. |
| #4 | `f3cf186` | **All jobs green:** managed build and 115 tests, NuGet audit, spatial engine build and tests, driver compile, link and InfVerif, CodeQL C# and C/C++, gitleaks, script checks. |
| #9–#11 | `99555e1`–`dcf93eb` | New driver pre-submission jobs, fixed one by one:<br>- source scan read a build folder;<br>- the `microsoft/cpp-queries` dependency wasn't downloaded;<br>- no PDB was produced (now `/Z7` + `/DEBUG`);<br>- the CAB check misread `expand -D` output;<br>- 2 role-type warnings. |
| #12 | `7da096c` | **All jobs green**, including driver image checks, Microsoft's driver CodeQL suites (0 must-fix, 0 recommended), Inf2Cat and the attestation CAB artifact. |
| #14 | `99ed229` | **All jobs green** after the motion-protocol rewrite and driver protocol v3. Covers MTU 2582, the `0x17` allowlist and the structure-size checks. Results: 158 tests pass, Microsoft's driver CodeQL suites are clean, and the attestation CAB was rebuilt. |
| #16 | `4c4d99d` | **All jobs green** with the motion providers, tracking states, pitch/roll calibration, companion protocol and new UI (186 tests). |
| #18 | `d93db80` | HRIR renderer. The engine failed to compile: a `static_assert` assumed every KEMAR ring ends at 180°, but the 50° ring ends at 176°. The lookup now bridges 176–184° with the mirror image (no seam behind the head). Build diagnostics are now published as annotations. |
| #19 | `40f968f` | Spatial engine and CodeQL C/C++ **green**, with every HRIR, click and real-time test passing. The managed tests failed on a pre-existing flaky test: the pairing-code check failed for the ~19 % of random keys whose code has no `A`. Fixed and made deterministic; failed tests are now named in annotations. |
| #20 | `7515eff` | **All jobs green** with the measured-HRIR renderer, including spatial-engine tests and CodeQL (C/C++, C#, driver). Engine measurements were identical to #19; real-time factor 0.013. |
| #22 | `14d8a5a` | Engine 2.7.0 (timbre correction, Classic/Measured switch). The engine built and passed CodeQL. The test program did not compile, because its `near`/`far` parameter names are empty macros in `windows.h`; they were renamed. |
| #23 | `275d029` | **All jobs green.** Results: stage bass -0.4 dB; 1/3-octave balance -4.3/+1.3 dB; cues unchanged; classic renderer, invalid-renderer rejection and switch-click tests pass; 1.1 % of one core. |
| #27–#28 | `85f4495`, `0354f70` | Signing readiness and driver protocol v4. The driver built and passed Microsoft's driver CodeQL suites both times. The new signing-pipeline test harness failed on two Windows PowerShell 5.1 pitfalls (an empty `$PSScriptRoot` in parameter defaults; an expected refusal on stderr) and was fixed. |
| #29 | `b6a2acc` | **All jobs green.** Signing pipeline 16/16: unsigned, tampered and spoofed-publisher packages handled; EV helper refuses non-EV and signs in rehearsal; a real attestation-signed runner driver accepted (`docs/DRIVER_TEST_REPORT.md`). |
| #31–#34 | `0b4fc23`–`10026c3` | Temporary development signing. Signing, verification, trust and the CI harness worked from #31. Fixes along the way:<br>- #31 showed that GitHub's runner image already runs in test mode with Secure Boot off, so the harness now tests the real install and a kernel load there;<br>- two PowerShell case-insensitive name collisions (`$stage`/`$Stage`, `$package`/`[string]$Package`);<br>- the watcher rejected an empty sample list. |
| #35 | `255fc4e` | **All jobs green.** Development signing 93/93, including a kernel load of the development-signed driver on a root-enumerated test device: started, protocol v4, access checks enforced, then a clean removal (`docs/DRIVER_TEST_REPORT.md`, Test F). |
| #48 | `2a68412` | **All jobs green** with engine 2.8.0, which compiled `/W4 /WX` at the first attempt. Results: crossover flat within 0.024 dB; a left-only 50 Hz tone's ear difference 0.20 → 0.0057; stage bass −0.46 dB with centred bass; level match Off −24.13, Measured + bass −24.12, Classic −24.13 dB (K-weighted), never louder; bit-exact Off after a test; earlier cue and tone measurements unchanged; 1.8 % of one core. 263 managed tests; CodeQL (C#, C/C++, driver) clean. |
| #53 | `1a234e0` | **All jobs green** with the Original preset. Against a port of upstream engine 2.4.0, the largest sample difference was 9.4e-7 (±30° differs by 0.086); the original is 6.19 dB quieter than the input. |
| #55 | `edcd548` | Engine 2.9.0, first build. Everything passed except one spatial-engine check: with voice focus a centred source's 1–8 kHz ripple got larger. An offline model from the HRIR table traced it to a second-order split and the 0° speaker's tone. |
| #56 | `c842afc` | **All jobs green** with engine 2.9.0. Match loudness +0.025 dB (Measured) and +0.014 dB (Classic) from the input, peak 0.891; voice-focus ripple 8.77 → 5.21 dB, balance −3.67/+3.35 dB, loudness +0.27 dB; earlier measurements unchanged; real-time factor 0.018. 280 managed tests. |
| #60 | `a638088` | **All jobs green** with engine 2.10.0, which compiled `/W4 /WX` at the first attempt. Centred minus one-sided 60 Hz at ±30°: 2.95 dB with match tone off, −0.05 dB with it on; worst of five checks 0.089 dB; centred 3 kHz −0.013 dB; uncorrelated noise 0.34 %; one-sided input and Classic bit-exact with match tone off; no switching click; loud-noise peak 0.966; Original vs upstream 9.4e-7; earlier measurements unchanged; real-time factor 0.026. 282 managed tests. |
| #62 | `1b8f845` | **All jobs green** (baseline and research; no engine change). |
| #63 | `a0c544a` | **All jobs green** with engine 2.11.0 (keep Off's bass), which compiled `/W4 /WX` at the first attempt. A side 50 Hz tone: −8.78 dB without it, −0.030 dB with it; a one-sided 50 Hz tone's far ear −1.51 → −59.9 dB; steady tones 50 Hz–1 kHz within 0.172 dB (centred) and 0.689 dB (one-sided); centred 3 kHz −1.2e-6 dB; bit-exact when ignored (no match loudness; level-matched test); no switching click; earlier measurements unchanged (match tone 2.95 → −0.05 dB, Original vs upstream 9.4e-7, peak 0.966); real-time factor 0.028. 284 managed tests; CodeQL (C#, C/C++, driver) clean. |

## Blockers (need the maintainer)

1. **Microsoft attestation signing** for `ssap3aap.sys`. Without it the AAP
   features (head tracking, listening modes, AACP battery) cannot run on a
   Secure Boot PC, by design. The maintainer needs:
   - a registered organization;
   - an EV code-signing certificate;
   - a Windows Hardware Developer Program account.

   CI now builds the submission CAB (`ssap3-driver-attestation-cab-unsigned`)
   and gates it on driver image checks and Microsoft's must-fix driver CodeQL
   queries. Steps are in `driver/SIGNING.md`.
2. **Hardware validation:** turn Bluetooth on and run
   `SSAP3-TransportProbe --ble 30` to confirm model ID `0x2720`. AACP and
   motion tests need the signed driver, or a separate development PC
   (`tools/dev`).
3. **Code-signing certificate** for `SSAP3-Setup.exe`.

## Next steps

1. ~~Fixed-mode soundstage on this PC~~ **done 2026-11-13** (user listening
   test). Still to do: run `Uninstall-SSAP3Local.ps1` and compare with a
   `Test-Ssap3SystemState.ps1 -Snapshot`.
2. Load-test the driver on a development PC with Driver Verifier, and
   submit it for attestation signing. The development PC procedure,
   including its temporary test signature, is in `tools/dev/README.md`.
   This PC cannot do it, because Secure Boot is on. Before any driver test,
   rebuild and reinstall the app from the current branch. The build
   installed on this PC since 2026-12-06 (`46795ef`) speaks protocol v4. The
   one before it (staged 2026-11-14) still spoke v3, whose IOCTL codes the
   current driver does not accept.
3. Run the installer and uninstaller on a disposable Windows 11 VM with
   before/after snapshots.
4. ~~HRIR convolution renderer~~ **done 2026-11-13** (MIT KEMAR, compiled in).
   ~~Listening test on AirPods~~ **done 2026-11-14:** 2.6.0 was judged worse;
   2.7.0 with the stage EQ (Measured) was judged good. Still to do: SOFA
   import in the offline converter (ADR-5), with a fuzzed reader.
5. ~~Install engine 2.8.0~~ **done 2026-12-07 14:32**, and reinstalled at
   15:11 with the Settings crash fix (`1552ff3`). Add a UI smoke test that
   builds each WPF window, because no test caught that crash. Still to do: listen
   to centred bass on and off, the Punch and Immersive presets, and one
   blind test (Settings → Listening test). Record the result here as a user
   report.
6. Wire the microphone VAD (non-AirPods input), and add exclusive-mode
   bypass detection.
7. Expand the app to the full multi-page window.
8. ~~Install engine 2.11.0~~ **done 2026-12-08 15:31.** Still to do: listen
   in Fixed mode with Keep Off's bass on and off (the saved mode is Off), and
   record the result here as a user report. Every further DSP change still
   needs the baseline comparison first (`docs/BASELINE_REPORT.md`).
