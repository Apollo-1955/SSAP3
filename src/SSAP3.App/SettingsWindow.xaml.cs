using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using SSAP3.App.Services;
using SSAP3.Core.Spatial;
using SSAP3.Diagnostics;
using SSAP3.Platform.Windows;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using RadioButton = System.Windows.Controls.RadioButton;

namespace SSAP3.App;

public partial class SettingsWindow : Window
{
    private readonly MainWindow _owner;
    private readonly List<CheckBox> _variantChecks = [];
    private readonly List<RadioButton> _preferenceButtons = [];
    private readonly List<RadioButton> _letterButtons = [];
    private BlindListeningTest? _test;

    // True until LoadFromSettings has run. While InitializeComponent builds the
    // controls, a slider whose Minimum is above 0 (the bass crossover's is 60)
    // coerces its value and raises ValueChanged before the later controls
    // exist. The handlers must ignore that, or they would dereference controls
    // that are still null and overwrite the saved soundstage with defaults.
    private bool _loading = true;

    internal SettingsWindow(MainWindow owner)
    {
        _owner = owner;
        InitializeComponent();
        BuildListeningTestControls();
        LoadFromSettings();
        VersionText.Text = "Version " + (Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown");
        Closed += (_, _) => EndListeningTest();
    }

    internal void Render(ServiceSnapshot snapshot)
    {
        var pose = snapshot.Pose;
        LivePoseText.Text = pose.Calibrated
            ? $"Yaw {pose.YawDegrees,7:+0.0;-0.0}°  Pitch {pose.PitchDegrees,7:+0.0;-0.0}°  Roll {pose.RollDegrees,7:+0.0;-0.0}°"
            : "No calibrated orientation (head tracking inactive).";
        var source = snapshot.Source;
        var tracking = snapshot.Tracking;
        LiveMotionText.Text =
            $"{tracking.Summary}{(tracking.Detail is { } detail ? " · " + detail : string.Empty)}{Environment.NewLine}" +
            $"Provider: {source.Description} · {source.State} · {source.RateHz:0} Hz · sample age {(source.LastSampleAge is { } age ? $"{age.TotalMilliseconds:0} ms" : "—")} · " +
            $"received {source.SamplesReceived} · rejected {source.SamplesRejected + snapshot.RejectedSamples}";
        DecoderText.Text = source.IsSimulated
            ? "SIMULATED data: this is a development facility, not AirPods tracking."
            : $"Decoder: {snapshot.DecoderName} (NOT yet verified on AirPods Pro 3 hardware).";
        CalibrationStatusText.Text = source.Calibration switch
        {
            Core.Motion.HeadAxisCalibrationState.Collecting => "Calibrating: look up, then nod…",
            Core.Motion.HeadAxisCalibrationState.Calibrated => "Calibrated: pitch and roll are active.",
            Core.Motion.HeadAxisCalibrationState.Failed => "Calibration failed: the nod was too small or not clean. Try again with clearer up-and-down nods.",
            Core.Motion.HeadAxisCalibrationState.Rejected => "The saved calibration does not fit how the AirPods sit now. Calibrate again.",
            _ => source.ProvidesPitchRoll ? "The provider supplies pitch and roll itself." : "Not calibrated: yaw only.",
        };
        CalibrateButton.IsEnabled = tracking.Kind is Core.Motion.TrackingStatusKind.Live or Core.Motion.TrackingStatusKind.Degraded;
        DrawRoom(pose.Calibrated ? pose.YawDegrees : 0f);

        var latency = snapshot.DriverLatency.Count == 0
            ? "no samples"
            : $"median {snapshot.DriverLatency.MedianMs:0.0} ms, p95 {snapshot.DriverLatency.P95Ms:0.0} ms over {snapshot.DriverLatency.Count} packets";
        DiagnosticsText.Text = string.Join(Environment.NewLine, new[]
        {
            $"Device:            {snapshot.Status.Title}",
            $"Detail:            {snapshot.Status.Detail}",
            $"AAP driver:        {(snapshot.DriverPresent ? "present" : "not installed")}",
            $"Listening mode:    {(snapshot.ReportedMode is { } mode ? MainWindow.Label(mode) + " (reported)" : "unknown")}",
            $"Tracking:          {snapshot.Tracking.Kind} · {(snapshot.Tracking.IsRealTracking ? "REAL AirPods measurements" : snapshot.Tracking.IsSimulated ? "SIMULATED (not real tracking)" : "not tracking")}",
            $"Motion provider:   {snapshot.Source.Kind} · {snapshot.Source.Description}",
            $"Provider state:    {snapshot.Source.State}{(snapshot.Source.Problem is { } problem ? " · " + problem : string.Empty)}",
            $"Last measurement:  {(snapshot.Source.LastSampleAge is { } sampleAge ? $"{sampleAge.TotalMilliseconds:0} ms ago" : "none yet")}",
            $"Update rate:       {snapshot.Source.RateHz:0.0} Hz ({snapshot.Source.SamplesReceived} received, {snapshot.Source.SamplesRejected} rejected)",
            $"Transport delay:   {(snapshot.Source.TransportDelayMs is { } delay ? $"{delay:0.0} ms beyond the fastest packet" : "n/a")}",
            $"Calibration:       reference {(snapshot.Pose.Calibrated ? "set" : "not set")} · pitch/roll {snapshot.Source.Calibration}",
            $"Driver→app delay:  {latency} (measured)",
            $"Audio latency:     engine block size from Windows (Equalizer APO host); not measured by SSAP3",
            $"Kernel timestamps: {(MonotonicClock.UsesInterruptTime ? "available" : "unavailable")}",
            $"Spatial engine:    {(snapshot.SpatialEngineInstalled ? "installed" : "not installed")} · mode {snapshot.SpatialMode}",
            $"Engine state:      {snapshot.SpatialEngineError ?? "ok"}",
            $"Conversation:      {snapshot.ConversationPhase}",
        });
    }

    private void LoadFromSettings()
    {
        _loading = true;
        var settings = _owner.Settings;
        var stage = settings.Soundstage;
        AzimuthSlider.Value = stage.SpeakerAzimuthDegrees;
        DistanceSlider.Value = stage.SpeakerDistanceMeters;
        ElevationSlider.Value = stage.SpeakerElevationDegrees;
        RoomSlider.Value = stage.RoomMix;
        IntensitySlider.Value = stage.Intensity;
        RendererMeasuredRadio.IsChecked = stage.Renderer == SpatialRenderer.Measured;
        RendererClassicRadio.IsChecked = stage.Renderer == SpatialRenderer.Classic;
        BassCentredCheck.IsChecked = stage.KeepBassCentred;
        CrossoverSlider.Value = stage.BassCrossoverHz;
        MatchLoudnessCheck.IsChecked = stage.MatchLoudness;
        VoiceFocusCheck.IsChecked = stage.VoiceFocus;
        MatchToneCheck.IsChecked = stage.MatchTone;
        KeepOffBassCheck.IsChecked = stage.KeepOffBass;
        UpdateStageControlsEnabled(stage);
        HeadTrackingCheck.IsChecked = settings.HeadTrackingEnabled;
        DriftCheck.IsChecked = settings.DriftCorrection;
        InvertYawCheck.IsChecked = settings.InvertYaw;
        InvertPitchCheck.IsChecked = settings.InvertPitch;
        SilenceSlider.Value = settings.ConversationSilenceSeconds;
        SourceSensorsRadio.IsChecked = settings.MotionSource == Core.Motion.MotionSourceKind.AirPodsSensors;
        SourceCompanionRadio.IsChecked = settings.MotionSource == Core.Motion.MotionSourceKind.Companion;
        SourceSimulatedRadio.IsChecked = settings.MotionSource == Core.Motion.MotionSourceKind.Simulated;
        CompanionHostBox.Text = settings.CompanionHost ?? string.Empty;
        CompanionPortBox.Text = settings.CompanionPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        CompanionPanel.IsEnabled = settings.MotionSource == Core.Motion.MotionSourceKind.Companion;
        PairingStatusText.Text = CompanionPairingStore.Exists ? "Paired (the pairing code is not shown again)." : "Not paired.";
        _loading = false;
        UpdateLabels();
        DrawRoom(0);
    }

    private void StageSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => ApplyStageFromControls();

    private void Renderer_OnChanged(object sender, RoutedEventArgs e) => ApplyStageFromControls();

    private void ApplyStageFromControls()
    {
        if (_loading)
        {
            return;
        }

        var stage = new SoundstageSettings
        {
            SpeakerAzimuthDegrees = (float)AzimuthSlider.Value,
            SpeakerDistanceMeters = (float)DistanceSlider.Value,
            SpeakerElevationDegrees = (float)ElevationSlider.Value,
            RoomMix = (float)RoomSlider.Value,
            Intensity = (float)IntensitySlider.Value,
            Renderer = RendererClassicRadio.IsChecked == true ? SpatialRenderer.Classic : SpatialRenderer.Measured,
            KeepBassCentred = BassCentredCheck.IsChecked == true,
            BassCrossoverHz = (float)CrossoverSlider.Value,
            MatchLoudness = MatchLoudnessCheck.IsChecked == true,
            VoiceFocus = VoiceFocusCheck.IsChecked == true,
            MatchTone = MatchToneCheck.IsChecked == true,
            KeepOffBass = KeepOffBassCheck.IsChecked == true,
        }.Sanitized();
        _owner.Settings.Soundstage = stage;
        UpdateStageControlsEnabled(stage);
        _owner.ApplySettings();
        UpdateLabels();
        DrawRoom(_owner.LatestSnapshot?.Pose.YawDegrees ?? 0f);
        PlayCurrentLetter();
    }

    /// <summary>
    /// Greys out what the engine would ignore: voice focus and match tone on Classic,
    /// keep Off's bass without match loudness, and centred bass while Off's bass is kept.
    /// Only IsEnabled changes, so no Click fires and the saved values stay as they are.
    /// </summary>
    private void UpdateStageControlsEnabled(SoundstageSettings stage)
    {
        var measured = stage.Renderer == SpatialRenderer.Measured;
        var keepingOffBass = stage.KeepOffBass && stage.MatchLoudness;
        VoiceFocusCheck.IsEnabled = measured;
        MatchToneCheck.IsEnabled = measured;
        KeepOffBassCheck.IsEnabled = stage.MatchLoudness;
        BassCentredCheck.IsEnabled = !keepingOffBass;
        CrossoverSlider.IsEnabled = stage.KeepBassCentred && !keepingOffBass;
    }

    private void RestoreStage_OnClick(object sender, RoutedEventArgs e) => ApplyPreset(SoundstageSettings.Default);

    private void PunchPreset_OnClick(object sender, RoutedEventArgs e) => ApplyPreset(SoundstagePresets.Punch(_owner.Settings.Soundstage));

    private void ImmersivePreset_OnClick(object sender, RoutedEventArgs e) => ApplyPreset(SoundstagePresets.Immersive(_owner.Settings.Soundstage));

    private void OriginalPreset_OnClick(object sender, RoutedEventArgs e) => ApplyPreset(SoundstagePresets.Original(_owner.Settings.Soundstage));

    private void ApplyPreset(SoundstageSettings stage)
    {
        _owner.Settings.Soundstage = stage.Sanitized();
        _owner.ApplySettings();
        LoadFromSettings();
        PlayCurrentLetter();
    }

    // ---- Blind listening test ----

    private void BuildListeningTestControls()
    {
        foreach (var variant in ListeningVariant.All)
        {
            var check = new CheckBox
            {
                Content = variant.Name,
                Tag = variant,
                IsChecked = variant == ListeningVariant.Off ||
                    variant == ListeningVariant.MeasuredCentredBass ||
                    variant == ListeningVariant.MeasuredFullBass,
            };
            VariantPanel.Children.Add(check);
            _variantChecks.Add(check);
        }
    }

    /// <summary>
    /// One row per category: a choice of every letter, plus No preference.
    /// Built when a test starts, because the number of letters depends on it.
    /// </summary>
    private void BuildPreferenceRows(int letters)
    {
        PreferenceGrid.Children.Clear();
        PreferenceGrid.RowDefinitions.Clear();
        _preferenceButtons.Clear();
        for (var category = 0; category < BlindListeningTest.Categories.Count; category++)
        {
            PreferenceGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = BlindListeningTest.Categories[category], FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
            var choices = new WrapPanel();
            for (var letter = 0; letter < letters; letter++)
            {
                choices.Children.Add(PreferenceButton(category, letter, BlindListeningTest.LabelOf(letter), 52));
            }

            choices.Children.Add(PreferenceButton(category, BlindListeningTest.NoPreference, "No preference", 112));
            Grid.SetRow(label, category);
            Grid.SetRow(choices, category);
            Grid.SetColumn(choices, 1);
            PreferenceGrid.Children.Add(label);
            PreferenceGrid.Children.Add(choices);
        }
    }

    private RadioButton PreferenceButton(int category, int letter, string text, double width)
    {
        var categoryName = BlindListeningTest.Categories[category];
        var button = new RadioButton
        {
            Content = text,
            GroupName = "Prefer" + category.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Style = (Style)FindResource("SegmentStyle"),
            Width = width,
            Margin = new Thickness(0, 0, 6, 6),
            Tag = (category, letter),
            ToolTip = letter == BlindListeningTest.NoPreference
                ? $"No preference for {categoryName.ToLowerInvariant()}"
                : $"I prefer {text} for {categoryName.ToLowerInvariant()}",
        };
        System.Windows.Automation.AutomationProperties.SetName(button, $"{categoryName}: {text}");
        button.Checked += Preference_OnChecked;
        _preferenceButtons.Add(button);
        return button;
    }

    private void StartTest_OnClick(object sender, RoutedEventArgs e)
    {
        var chosen = _variantChecks.Where(check => check.IsChecked == true).Select(check => (ListeningVariant)check.Tag).ToList();
        if (chosen.Count < BlindListeningTest.MinVariants)
        {
            TestStatusText.Text = "Tick at least two settings to compare.";
            return;
        }

        if (_owner.LatestSnapshot is not { SpatialEngineInstalled: true })
        {
            TestStatusText.Text = "The spatial engine is not installed or not reachable, so SSAP3 cannot switch or level-match the settings.";
            return;
        }

        _test = new BlindListeningTest(chosen);
        LetterPanel.Children.Clear();
        _letterButtons.Clear();
        for (var index = 0; index < _test.Count; index++)
        {
            var letter = index;
            var button = new RadioButton
            {
                Content = BlindListeningTest.LabelOf(index),
                GroupName = "BlindLetter",
                Style = (Style)FindResource("SegmentStyle"),
                Width = 52,
                Margin = new Thickness(0, 0, 6, 6),
                ToolTip = "Play " + BlindListeningTest.LabelOf(index),
            };
            button.Checked += (_, _) => SelectLetter(letter);
            LetterPanel.Children.Add(button);
            _letterButtons.Add(button);
        }

        foreach (var check in _variantChecks)
        {
            check.IsEnabled = false;
        }

        BuildPreferenceRows(_test.Count);
        StartTestButton.IsEnabled = false;
        EndTestButton.IsEnabled = true;
        RevealButton.IsEnabled = true;
        ScoringCard.Visibility = Visibility.Visible;
        ResultsCard.Visibility = Visibility.Collapsed;
        _letterButtons[0].IsChecked = true;
        TestStatusText.Text = $"Test running with {_test.Count} hidden settings. Your saved mode is paused until you end the test. Give the engine about 5 seconds of music to match the levels before you judge.";
    }

    private void SelectLetter(int index)
    {
        if (_test is null)
        {
            return;
        }

        _test.Select(index);
        PlayCurrentLetter();
        UpdateScoringTitle();
    }

    /// <summary>Sends the selected letter's variant to the engine (with the current soundstage).</summary>
    private void PlayCurrentLetter()
    {
        if (_test is not null)
        {
            _owner.Service.SetListeningTestState(_test.EngineStateFor(_test.Current, _owner.Settings.Soundstage));
        }
    }

    private void Preference_OnChecked(object sender, RoutedEventArgs e)
    {
        if (_test is null || _test.Revealed || sender is not RadioButton { Tag: (int category, int letter) })
        {
            return;
        }

        _test.SetPreference(category, letter);
        UpdateScoringTitle();
    }

    private void UpdateScoringTitle()
    {
        if (_test is not null)
        {
            ScoringTitle.Text = $"Playing {BlindListeningTest.LabelOf(_test.Current)} · {_test.AnsweredCount} of {BlindListeningTest.Categories.Count} questions answered";
        }
    }

    private void Reveal_OnClick(object sender, RoutedEventArgs e)
    {
        if (_test is null || _test.Revealed)
        {
            return;
        }

        var unanswered = _test.Unanswered;
        if (unanswered.Count > 0 &&
            System.Windows.MessageBox.Show(
                this,
                $"No choice yet for {string.Join(", ", unanswered).ToLowerInvariant()}. Reveal anyway? The choices cannot be changed afterwards.",
                "Reveal results",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }

        var results = _test.Reveal();
        foreach (var button in _preferenceButtons)
        {
            button.IsEnabled = false;
        }

        RevealButton.IsEnabled = false;
        ResultsText.Text = FormatResults(_test, results);
        ResultsSavedText.Text = SaveResults(_test, results);
        ResultsCard.Visibility = Visibility.Visible;
        TestStatusText.Text = "Revealed. The letters still play their settings, so you can listen again knowing which is which. End the test to return to your saved mode.";
    }

    /// <summary>The answer for one category as text: a letter, "no preference" or "not answered".</summary>
    private static string AnswerText(int? answer) => answer switch
    {
        null => "not answered",
        BlindListeningTest.NoPreference => "no preference",
        { } letter => BlindListeningTest.LabelOf(letter),
    };

    private static string FormatResults(BlindListeningTest test, IReadOnlyList<ListeningResult> results)
    {
        var text = new System.Text.StringBuilder();
        for (var category = 0; category < BlindListeningTest.Categories.Count; category++)
        {
            text.AppendLine($"{BlindListeningTest.Categories[category],-10}{AnswerText(test.GetPreference(category))}");
        }

        text.AppendLine();
        foreach (var result in results)
        {
            text.AppendLine($"{result.Label}  {result.Wins} of {BlindListeningTest.Categories.Count}  {result.Variant.Name}");
        }

        var most = test.MostPreferred;
        text.AppendLine().Append(most.Count switch
        {
            0 => "No letter was preferred for any sound.",
            1 => $"Preferred most: {most[0]}.",
            _ => $"Tied: {string.Join(" and ", most)}.",
        });
        return text.ToString();
    }

    /// <summary>Saves the revealed results as JSON in %LocalAppData%\SSAP3\ListeningTests (this PC only).</summary>
    private string SaveResults(BlindListeningTest test, IReadOnlyList<ListeningResult> results)
    {
        try
        {
            var folder = Path.Combine(Path.GetDirectoryName(Ssap3UserSettings.FilePath)!, "ListeningTests");
            Directory.CreateDirectory(folder);
            var now = DateTimeOffset.Now;
            var path = Path.Combine(folder, $"listening-test-{now:yyyyMMdd-HHmmss}.json");
            var stage = _owner.Settings.Soundstage;
            var document = new
            {
                Taken = now,
                LevelMatched = true,
                Stage = new
                {
                    stage.SpeakerAzimuthDegrees,
                    stage.SpeakerDistanceMeters,
                    stage.SpeakerElevationDegrees,
                    stage.RoomMix,
                    stage.Intensity,
                    stage.BassCrossoverHz,
                },
                Choices = BlindListeningTest.Categories.Select((category, index) => new
                {
                    Category = category,
                    Preferred = test.GetPreference(index) switch
                    {
                        null => null,
                        BlindListeningTest.NoPreference => "No preference",
                        { } letter => BlindListeningTest.LabelOf(letter),
                    },
                }),
                Variants = results.Select(result => new
                {
                    result.Label,
                    result.Variant.Name,
                    Mode = result.Variant.Mode.ToString(),
                    Renderer = result.Variant.Mode == SpatialEngineMode.Off ? null : result.Variant.Renderer.ToString(),
                    BassCentred = result.Variant.Mode != SpatialEngineMode.Off && result.Variant.KeepBassCentred,
                    result.PreferredFor,
                    result.Wins,
                }),
                test.MostPreferred,
            };
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(document, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            return $"Saved on this PC: {path}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Ssap3AppLog.Write($"Listening test results could not be saved: {exception.Message}");
            return "The results could not be saved (see the log). Copy them from above if you want to keep them.";
        }
    }

    private void EndTest_OnClick(object sender, RoutedEventArgs e)
    {
        EndListeningTest();
        TestStatusText.Text = "Test ended. Your saved mode and soundstage are back.";
    }

    private void EndListeningTest()
    {
        if (_test is null)
        {
            return;
        }

        _test = null;
        _owner.Service.SetListeningTestState(null);
        foreach (var check in _variantChecks)
        {
            check.IsEnabled = true;
        }

        StartTestButton.IsEnabled = true;
        EndTestButton.IsEnabled = false;
        ScoringCard.Visibility = Visibility.Collapsed;
        LetterPanel.Children.Clear();
        _letterButtons.Clear();
        PreferenceGrid.Children.Clear();
        PreferenceGrid.RowDefinitions.Clear();
        _preferenceButtons.Clear();
    }

    private void Calibration_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        var settings = _owner.Settings;
        settings.HeadTrackingEnabled = HeadTrackingCheck.IsChecked == true;
        settings.DriftCorrection = DriftCheck.IsChecked == true;
        settings.InvertYaw = InvertYawCheck.IsChecked == true;
        settings.InvertPitch = InvertPitchCheck.IsChecked == true;
        _owner.ApplySettings();
    }

    private void SilenceSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
        {
            return;
        }

        _owner.Settings.ConversationSilenceSeconds = (int)Math.Round(SilenceSlider.Value);
        _owner.Settings.Save();
        UpdateLabels();
    }

    private void Recenter_OnClick(object sender, RoutedEventArgs e) => _owner.Service.Recenter();

    private void MotionSource_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        var kind = SourceCompanionRadio.IsChecked == true ? Core.Motion.MotionSourceKind.Companion
            : SourceSimulatedRadio.IsChecked == true ? Core.Motion.MotionSourceKind.Simulated
            : Core.Motion.MotionSourceKind.AirPodsSensors;
        _owner.Settings.MotionSource = kind;
        CompanionPanel.IsEnabled = kind == Core.Motion.MotionSourceKind.Companion;
        _owner.ApplyMotionSource();
    }

    private void CompanionApply_OnClick(object sender, RoutedEventArgs e)
    {
        var host = CompanionHostBox.Text.Trim();
        if (!int.TryParse(CompanionPortBox.Text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) || port is < 1024 or > 65535)
        {
            PairingStatusText.Text = "The port must be a number from 1024 to 65535.";
            return;
        }

        if (System.Net.IPAddress.TryParse(host, out var address) && !Core.Motion.Companion.CompanionProtocol.IsAllowedAddress(address))
        {
            PairingStatusText.Text = "SSAP3 only connects to companions on this PC, your local network or a private overlay (for example Tailscale).";
            return;
        }

        _owner.Settings.CompanionHost = host.Length == 0 ? null : host;
        _owner.Settings.CompanionPort = port;
        _owner.ApplyMotionSource();
        PairingStatusText.Text = CompanionPairingStore.Exists ? "Saved. Connecting…" : "Saved. Create a pairing code next.";
    }

    private void CreatePairing_OnClick(object sender, RoutedEventArgs e)
    {
        var answer = System.Windows.MessageBox.Show(
            this,
            "Create a new pairing code? Any companion paired before stops working.\n\nAnyone with this code can send head motion to SSAP3, so enter it only in your own companion app and do not share it.",
            "Pair a companion",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        PairingCodeBox.Text = CompanionPairingStore.CreateNew();
        PairingCodeBox.Visibility = Visibility.Visible;
        PairingStatusText.Text = "Enter this code in the companion. It is stored encrypted for your Windows account and is not shown again after you close this window.";
        _owner.ApplyMotionSource();
    }

    private void Unpair_OnClick(object sender, RoutedEventArgs e)
    {
        CompanionPairingStore.Delete();
        PairingCodeBox.Text = string.Empty;
        PairingCodeBox.Visibility = Visibility.Collapsed;
        PairingStatusText.Text = "Not paired.";
        _owner.ApplyMotionSource();
    }

    private void Calibrate_OnClick(object sender, RoutedEventArgs e)
    {
        _owner.Service.BeginPitchRollCalibration();
        CalibrationStatusText.Text = "Calibrating: look up, then nod three or four times…";
    }

    private void ForgetCalibration_OnClick(object sender, RoutedEventArgs e) => _owner.ForgetPitchRollCalibration();

    private async void Report_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
        {
            button.IsEnabled = false;
        }

        try
        {
            var result = await Ssap3DiagnosticCollector.CollectAsync();
            _ = Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"/select,\"{result.ZipPath}\"", UseShellExecute = true });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            System.Windows.MessageBox.Show(this, exception.Message, "SSAP3 diagnostics", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (sender is Button finished)
            {
                finished.IsEnabled = true;
            }
        }
    }

    private void OpenLogs_OnClick(object sender, RoutedEventArgs e)
    {
        var folder = Path.GetDirectoryName(Ssap3AppLog.FilePath)!;
        Directory.CreateDirectory(folder);
        _ = Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{folder}\"", UseShellExecute = true });
    }

    private void UpdateLabels()
    {
        AzimuthLabel.Text = $"Speaker angle: ±{AzimuthSlider.Value:0}°";
        DistanceLabel.Text = $"Distance: {DistanceSlider.Value:0.0} m";
        ElevationLabel.Text = $"Height: {ElevationSlider.Value:+0;-0;0}°";
        RoomLabel.Text = $"Room reflections: {RoomSlider.Value:P0}";
        IntensityLabel.Text = $"Spatial intensity: {IntensitySlider.Value:P0}";
        CrossoverLabel.Text = BassCentredCheck.IsChecked == true
            ? $"Bass crossover: {CrossoverSlider.Value:0} Hz"
            : "Bass crossover (off: the bass keeps its stereo placement)";
        SilenceLabel.Text = $"Silence before restoring: {SilenceSlider.Value:0} s";
    }

    private void DrawRoom(float yawDegrees)
    {
        const double centerX = 150;
        const double centerY = 152;
        var radius = 40 + (DistanceSlider.Value / 5.0 * 90);
        var azimuth = AzimuthSlider.Value * Math.PI / 180;
        Canvas.SetLeft(RoomLeftSpeaker, centerX - (radius * Math.Sin(azimuth)) - 8);
        Canvas.SetTop(RoomLeftSpeaker, centerY - (radius * Math.Cos(azimuth)) - 8);
        Canvas.SetLeft(RoomRightSpeaker, centerX + (radius * Math.Sin(azimuth)) - 8);
        Canvas.SetTop(RoomRightSpeaker, centerY - (radius * Math.Cos(azimuth)) - 8);
        RoomOutline.Opacity = 0.3 + (0.7 * RoomSlider.Value);

        var yaw = yawDegrees * Math.PI / 180;
        RoomNose.X2 = centerX - (32 * Math.Sin(yaw));
        RoomNose.Y2 = centerY - (32 * Math.Cos(yaw));
    }
}
