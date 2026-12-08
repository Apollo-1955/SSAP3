// Baseline mode: the unprocessed input is the quality reference (the owner's "establish an unprocessed
// audio baseline" requirement, 2026-12-08). It checks that Off is a true bypass, then measures Fixed
// and each of its modules against the input: loudness (BS.1770 integrated), true peak, crest factor,
// clipping, tone by band, transients, reverb tail, stereo correlation, mono fold-down, per-ear
// response, interaural cues and coherence, latency and group delay, distortion and CPU cost.
// Simulated input only: these numbers describe the engine, not what anyone hears.
using System.Diagnostics;
using System.Numerics;

static class Baseline
{
    const int Rate = 48000;
    static readonly double[] Octaves = { 31.5, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 12500 };

    // Copies the stage from a state record (read-only, shared) so "your settings" are the saved ones.
    // The mode is forced to Fixed and the listening-test bit is dropped.
    public static StateRecord Settings(string? path, out string source)
    {
        var fallback = new StateRecord();
        source = "app defaults";
        if (path is null || !File.Exists(path)) return fallback;
        var b = new byte[96];
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (f.Read(b, 0, 96) < 96) return fallback;
        }
        if (BitConverter.ToUInt32(b, 0) != 0x50483353u || BitConverter.ToUInt32(b, 4) != 2u) return fallback;
        source = "the saved record";
        return fallback with
        {
            Renderer = BitConverter.ToInt32(b, 20),
            Crossover = BitConverter.ToSingle(b, 52),
            Azimuth = BitConverter.ToSingle(b, 64),
            Distance = BitConverter.ToSingle(b, 68),
            Room = BitConverter.ToSingle(b, 72),
            Intensity = BitConverter.ToSingle(b, 76),
            Elevation = BitConverter.ToSingle(b, 80),
            Flags = BitConverter.ToUInt32(b, 84) & ~1u,
        };
    }

    public static void Run(Engine engine, StateRecord yours, string source, bool responseOnly = false)
    {
        Console.WriteLine("BASELINE: the unprocessed input is the reference. 48 kHz, 32-bit float, stereo, 480-frame blocks.");
        Console.WriteLine($"Your settings ({source}): {(yours.Renderer == 0 ? "Measured" : "Classic")}, ±{yours.Azimuth:0}°, {yours.Distance:0.##} m, " +
            $"elevation {yours.Elevation:0}°, room {yours.Room:0.##}, intensity {yours.Intensity:0.##}, " +
            $"centred bass {(yours.Crossover > 0 ? $"below {yours.Crossover:0} Hz" : "off")}, flags {yours.Flags}");

        var music = Signals.Music(24.0, out var kicks);
        var loud = Signals.Master(music, 2.8, 0.977);
        var drums = Signals.Drums(12.0, out var drumKicks, out var snares);
        var off = yours with { Mode = 0 };
        var bare = yours with { Room = 0f, Crossover = 0f, Flags = 0 };
        float room = yours.Room > 0 ? yours.Room : 1f;
        float crossover = yours.Crossover > 0 ? yours.Crossover : 120f;
        var original = new StateRecord() with { Renderer = 1, Azimuth = 38f, Distance = 1f, Elevation = 0f, Room = 1f, Intensity = 1f, Crossover = 0f, Flags = 0 };

        if (responseOnly)
        {
            Response(engine, yours, off, bare, original);
            return;
        }

        // 1. Bypass.
        Console.WriteLine();
        Console.WriteLine("1. Off is a true bypass (largest sample difference from the input, gain, latency)");
        foreach (var (name, input) in new[] { ("test music", music), ("loud master", loud), ("drums", drums), ("full-scale noise", Noise("uncorrelated", 4, 3, 0.999f)) })
        {
            var y = engine.Render(off, input);
            Console.WriteLine($"  {name,-18} max |out - in| = {Analysis.MaxDiff(y, input):E1}");
        }

        var variants = new List<(string Name, StateRecord? State)>
        {
            ("Off (bypass)", off),
            ("Fixed, your settings", yours),
            ("-- bare renderer + one module --", null),
            ("bare renderer", bare),
            ($"+ room {room:0.##}", bare with { Room = room }),
            ($"+ centred bass {crossover:0} Hz", bare with { Crossover = crossover }),
            ("+ match loudness", bare with { Flags = 2 }),
            ("+ voice focus", bare with { Flags = 4 }),
            ("+ match tone", bare with { Flags = 8 }),
            // Keep Off's bass (engine 2.11.0) needs match loudness, so it is added with it.
            ("+ match loudness + keep bass", bare with { Flags = 2 | 16 }),
            ("-- your settings minus one module --", null),
            ("- room", yours with { Room = 0f }),
            ("- centred bass", yours with { Crossover = 0f }),
            ("- match loudness", yours with { Flags = yours.Flags & ~2u }),
            ("- voice focus", yours with { Flags = yours.Flags & ~4u }),
            ("- match tone", yours with { Flags = yours.Flags & ~8u }),
            ("- keep Off's bass", yours with { Flags = yours.Flags & ~16u }),
            ("-- other renderers --", null),
            ("Classic, your stage", yours with { Renderer = 1 }),
            ("Original (upstream)", original),
        };

        // 2. Music tables.
        foreach (var (title, input) in new[] { ("test music (dynamic mix, peaks -0.4 dBFS)", music), ("loud master (limited to -0.2 dBFS)", loud) })
        {
            Console.WriteLine();
            Console.WriteLine($"2. {title}: dB relative to Off unless marked");
            var refM = Analysis.Measure(input, kicks, 6, null);
            var refL = Lufs(input, 6);
            var refC = Crest(input, 6);
            var refMono = MonoDb(input, 6, 0);
            var refMonoHi = MonoDb(input, 6, 2000);
            Console.WriteLine($"  input: {refL:F1} LUFS (integrated, BS.1770 gating), true peak {TruePeakDb(input, 6):F2} dBTP, crest {refC:F1} dB, " +
                $"correlation {refM.Width:F2}");
            Console.WriteLine($"  {"variant",-30}{"LUFS",6}{"dBTP",7}{"crest",6}{"PLR",6}{"clip",5}{"sub",6}{"bass",6}{"lowmid",7}{"mid",6}{"pres",6}{"air",6}{"click",6}{"punch",6}{"corr",6}{"mono",6}{"monoHi",7}{"limGR",6}");
            foreach (var (name, state) in variants)
            {
                if (state is null) { Console.WriteLine($"  {name}"); continue; }
                var y = engine.Render(state, input);
                float[][]? noMakeup = (state.Flags & 2) != 0 ? engine.Render(state with { Flags = state.Flags & ~2u }, input) : null;
                var m = Analysis.Measure(y, kicks, 6, noMakeup);
                double l = Lufs(y, 6), tp = TruePeakDb(y, 6);
                // limGR compares peaks with the same render without make-up. Without make-up the
                // engine also ignores keep Off's bass, so the twin's bass differs and the ratio is not
                // the limiter's: no estimate then (the true peak shows whether the ceiling was reached).
                bool keptBass = state.Mode != 0 && (state.Flags & 18) == 18;
                string limiter = noMakeup is null ? "" : keptBass ? $"{"n/a",6}" : $"{m.LimiterGr,6:F1}";
                Console.WriteLine($"  {name,-30}{l - refL,6:F1}{tp,7:F2}{Crest(y, 6) - refC,6:F1}{tp - l,6:F1}{Clips(y),5}" +
                    $"{m.Sub - refM.Sub,6:F1}{m.Bass - refM.Bass,6:F1}{m.LowMid - refM.LowMid,7:F1}{m.Mid - refM.Mid,6:F1}{m.Presence - refM.Presence,6:F1}{m.Air - refM.Air,6:F1}" +
                    $"{m.Click - refM.Click,6:F1}{m.Punch - refM.Punch,6:F1}{m.Width,6:F2}{MonoDb(y, 6, 0) - refMono,6:F1}{MonoDb(y, 6, 2000) - refMonoHi,7:F1}" +
                    limiter);
            }
        }
        Console.WriteLine("  crest = sample peak over RMS (change from Off); PLR = true peak minus loudness (absolute); clip = samples beyond ±1.0;");
        Console.WriteLine("  corr = L/R correlation (absolute); mono / monoHi = change of the (L+R) fold-down beyond the change of L and R, all / above 2 kHz.");
        Console.WriteLine("  limGR = limiter gain reduction at the kicks, estimated against the render without make-up; n/a with keep Off's bass.");
        Console.WriteLine("  Removing match loudness also removes keep Off's bass (the engine needs the make-up for it).");

        // 3. Drums.
        Console.WriteLine();
        Console.WriteLine("3. Drums alone: kick and snare, direct (0-40 ms) vs tail (40-500 ms)");
        Console.WriteLine($"  {"variant",-30}{"kick 0-40 ms",13}{"kick tail",10}{"kick D/T",9}{"snare D/T",10}");
        var drumRef = Analysis.Hits(drums, drumKicks, snares, 3.0);
        foreach (var (name, state) in variants)
        {
            if (state is null) { Console.WriteLine($"  {name}"); continue; }
            var h = Analysis.Hits(engine.Render(state, drums), drumKicks, snares, 3.0);
            Console.WriteLine($"  {name,-30}{h.KickDirect - drumRef.KickDirect,13:F1}{h.KickTail - drumRef.KickTail,10:F1}{h.KickRatio,9:F1}{h.SnareRatio,10:F1}");
        }
        Console.WriteLine("  D/T in dB (absolute; higher = drier). Off's values are the input's.");

        Response(engine, yours, off, bare, original);

        // 7. Distortion.
        Console.WriteLine();
        Console.WriteLine("7. THD+N of a centred sine (dB relative to the fundamental, both ears)");
        Console.WriteLine($"  {"variant",-24}{"60 Hz -1",10}{"60 Hz -12",11}{"1 kHz -1",10}{"1 kHz -12",11}");
        foreach (var (name, state) in new[] { ("Off", off), ("Fixed, your settings", yours), ("  - keep Off's bass", yours with { Flags = yours.Flags & ~16u }), ("  - match loudness", yours with { Flags = yours.Flags & ~2u }) })
        {
            Console.WriteLine($"  {name,-24}{Thd(engine, state, 60, -1),10:F1}{Thd(engine, state, 60, -12),11:F1}{Thd(engine, state, 1000, -1),10:F1}{Thd(engine, state, 1000, -12),11:F1}");
        }
        Console.WriteLine("  input level is the peak per channel in dBFS.");

        // 8. CPU.
        var sw = Stopwatch.StartNew();
        engine.Render(yours, music);
        sw.Stop();
        Console.WriteLine();
        Console.WriteLine($"8. CPU: Fixed with your settings renders 24 s of stereo in {sw.Elapsed.TotalSeconds:F2} s on this PC, a real-time factor of {sw.Elapsed.TotalSeconds / 24:F3} (one core, including the harness).");

        // 9. Equalizer APO's stock lines, computed.
        Console.WriteLine();
        Console.WriteLine("9. Equalizer APO's stock config (Preamp -6 dB; example.txt: PK 20 Hz +4 dB Q 1, PK 45 Hz +2 dB Q 1), computed with the RBJ peaking formula:");
        var pk1 = Peaking(20, 4, 1);
        var pk2 = Peaking(45, 2, 1);
        Console.WriteLine("  " + string.Concat(new[] { 20.0, 31.5, 45, 63, 100, 125, 250, 1000, 10000 }.Select(f =>
            $"{(f >= 1000 ? $"{f / 1000:0.#}k" : $"{f:0.#}")} Hz {-6 + MagDb(pk1, f) + MagDb(pk2, f):+0.0;-0.0}  ")));
        Console.WriteLine("  (gain of the whole stock chain, dB, applied to Off and Fixed alike, before the engine if those lines run at pre-mix)");
    }

    // Sections 4-6: response, interaural cues and impulse timing. Pink noise (about -3 dB per octave,
    // like music) so the make-up gain sees a realistic spectrum; the 18-23.5 kHz column shows the top band.
    static void Response(Engine engine, StateRecord yours, StateRecord off, StateRecord bare, StateRecord original)
    {
        var key = new List<(string Name, StateRecord State)>
        {
            ("Off", off),
            ("Fixed, your settings", yours),
            ("  - keep Off's bass", yours with { Flags = yours.Flags & ~16u }),
            ("bare renderer", bare),
            ("Classic, bare", bare with { Renderer = 1 }),
            ("Original (upstream)", original),
        };
        string Header() => $"    {"variant",-24}" + string.Concat(Octaves.Select(c => $"{(c >= 1000 ? $"{c / 1000:0.#}k" : $"{c:0.#}"),7}"));
        Console.WriteLine();
        Console.WriteLine("4. Response per octave to steady pink noise: output minus input, dB, both ears summed");
        foreach (var kind in new[] { "centred", "left", "side", "uncorrelated" })
        {
            var input = Noise(kind, 8, 7, 0.25f, pink: true);
            var inBands = Octaves.Select(c => BandDb(input, c, 4, -1)).ToArray();
            double inTop = RangeDb(input, 18000, 23500, 4);
            Console.WriteLine($"  {kind} input{(kind == "side" ? " (L = -R)" : "")}");
            Console.WriteLine(Header() + $"{"18-23.5k",10}");
            foreach (var (name, state) in key)
            {
                var y = engine.Render(state, input);
                Console.WriteLine($"    {name,-24}" + string.Concat(Octaves.Select((c, i) => $"{BandDb(y, c, 4, -1) - inBands[i],7:F1}")) + $"{RangeDb(y, 18000, 23500, 4) - inTop,10:F1}");
            }
        }

        Console.WriteLine();
        Console.WriteLine("5. Interaural cues per octave (pink noise)");
        foreach (var (title, input, what) in new[]
        {
            ("ILD for a left-only source: left ear minus right ear, dB (Off: right ear silent)", Noise("left", 6, 11, 0.25f, pink: true), "ild"),
            ("IACC for uncorrelated input (max |correlation| within ±1 ms; Off near 0 = fully separate ears)", Noise("uncorrelated", 6, 13, 0.25f, pink: true), "iacc"),
            ("IACC for centred input (1 = identical ears)", Noise("centred", 6, 17, 0.25f, pink: true), "iacc"),
        })
        {
            Console.WriteLine($"  {title}");
            Console.WriteLine(Header());
            foreach (var (name, state) in key)
            {
                var y = engine.Render(state, input);
                string Cell(double c)
                {
                    if (what == "ild")
                    {
                        double d = BandDb(y, c, 3, 0) - BandDb(y, c, 3, 1);
                        return d > 60 ? "    >60" : $"{d,7:F1}";
                    }
                    return $"{Iacc(y, c, 3),7:F2}";
                }
                Console.WriteLine($"    {name,-24}" + string.Concat(Octaves.Select(Cell)));
            }
        }

        Console.WriteLine();
        Console.WriteLine("6. Impulse responses, room 0 (group delay is only meaningful without the room's tail)");
        Console.WriteLine($"  {"variant",-26}{"onset ms",9}{"L/R onset",11}{"ITD us",8}{"gd 60 Hz",10}{"gd 125",8}{"gd 1k",8}{"gd 8k",8}");
        foreach (var (name, state) in new[]
        {
            ("Off", off),
            ("your stage, room 0", yours with { Flags = 0, Room = 0f }),
            ("  without centred bass", bare),
            // The make-up is still about 1 when the impulse arrives (100 ms in, after silence).
            ("  keep Off's bass instead", bare with { Flags = 2 | 16 }),
            ("Classic, bare", bare with { Renderer = 1 }),
            ("Original stage, room 0", original with { Room = 0f }),
        })
        {
            var centre = ImpulseResponse(engine, state, true, true);
            var left = ImpulseResponse(engine, state, true, false);
            double itd = ItdMicroseconds(left);
            string onsets = left[1].Any(v => v != 0) ? $"{Onset(left[0])}/{Onset(left[1])}" : $"{Onset(left[0])}/-";
            Console.WriteLine($"  {name,-26}{Onset(centre[0]) * 1000.0 / Rate,9:F2}{onsets,11}{(double.IsNaN(itd) ? "-" : $"{itd:F0}"),8}" +
                $"{GroupDelayMs(centre[0], 60),10:F2}{GroupDelayMs(centre[0], 125),8:F2}{GroupDelayMs(centre[0], 1000),8:F2}{GroupDelayMs(centre[0], 8000),8:F2}");
        }
        Console.WriteLine("  onset = first sample above 10 % of the peak (centred impulse, left ear, ms); L/R onset = the same per ear for a left-only");
        Console.WriteLine("  impulse, in samples; ITD = cross-correlation lag of the two ears below 1.5 kHz (positive = left ear first); gd = group delay, ms.");
    }

    static double RangeDb(float[][] x, double lo, double hi, double from)
    {
        int start = (int)(from * Rate);
        double e = 0;
        foreach (var ch in x)
        {
            var y = Filter(ch, lo, hi);
            for (int i = start; i < y.Length; i++) e += y[i] * y[i];
        }
        return 10 * Math.Log10(e + 1e-30);
    }

    internal static float[][] Noise(string kind, double seconds, int seed, float amplitude, bool pink = false)
    {
        int n = (int)(seconds * Rate) / 480 * 480;
        var rng = new Random(seed);
        var l = new float[n];
        var r = new float[n];
        // Paul Kellet's pink filter (about -3 dB/octave from 10 Hz to 20 kHz), one per source.
        var pa = new double[7];
        var pb = new double[7];
        double Pink(double w, double[] s)
        {
            s[0] = 0.99886 * s[0] + w * 0.0555179; s[1] = 0.99332 * s[1] + w * 0.0750759; s[2] = 0.96900 * s[2] + w * 0.1538520;
            s[3] = 0.86650 * s[3] + w * 0.3104856; s[4] = 0.55000 * s[4] + w * 0.5329522; s[5] = -0.7616 * s[5] - w * 0.0168980;
            double y = s[0] + s[1] + s[2] + s[3] + s[4] + s[5] + s[6] + w * 0.5362;
            s[6] = w * 0.115926;
            return y * 0.11;
        }
        for (int i = 0; i < n; i++)
        {
            double wa = rng.NextDouble() * 2 - 1, wb = rng.NextDouble() * 2 - 1;
            float a = (float)(amplitude * (pink ? Pink(wa, pa) : wa));
            float b = (float)(amplitude * (pink ? Pink(wb, pb) : wb));
            (l[i], r[i]) = kind switch { "centred" => (a, a), "left" => (a, 0f), "side" => (a, -a), _ => (a, b) };
        }
        return new[] { l, r };
    }

    internal static double[] Filter(float[] x, double lo, double hi)
    {
        var f = new List<Biquad>();
        if (lo > 0) { f.Add(Biquad.Make("hp", lo, 0.5412)); f.Add(Biquad.Make("hp", lo, 1.3066)); }
        if (hi > 0) { f.Add(Biquad.Make("lp", hi, 0.5412)); f.Add(Biquad.Make("lp", hi, 1.3066)); }
        var y = new double[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            double v = x[i];
            foreach (var q in f) v = q.Run(v);
            y[i] = v;
        }
        return y;
    }

    // Octave-band energy from `from` seconds; channel -1 = both.
    internal static double BandDb(float[][] x, double centre, double from, int channel)
    {
        double lo = centre / Math.Sqrt(2), hi = Math.Min(centre * Math.Sqrt(2), 20000);
        int start = (int)(from * Rate);
        double e = 0;
        for (int c = 0; c < 2; c++)
        {
            if (channel >= 0 && c != channel) continue;
            var y = Filter(x[c], lo, hi);
            for (int i = start; i < y.Length; i++) e += y[i] * y[i];
        }
        return 10 * Math.Log10(e + 1e-30);
    }

    internal static double Iacc(float[][] x, double centre, double from)
    {
        double lo = centre / Math.Sqrt(2), hi = Math.Min(centre * Math.Sqrt(2), 20000);
        var a = Filter(x[0], lo, hi);
        var b = Filter(x[1], lo, hi);
        int start = (int)(from * Rate), lag = Rate / 1000;
        double ea = 0, eb = 0;
        for (int i = start; i < a.Length; i++) { ea += a[i] * a[i]; eb += b[i] * b[i]; }
        if (ea < 1e-20 || eb < 1e-20) return 0;
        double best = 0;
        for (int k = -lag; k <= lag; k++)
        {
            double s = 0;
            for (int i = start + lag; i < a.Length - lag; i++) s += a[i] * b[i + k];
            best = Math.Max(best, Math.Abs(s));
        }
        return best / Math.Sqrt(ea * eb);
    }

    internal static double MonoDb(float[][] x, double from, double above)
    {
        var l = above > 0 ? Filter(x[0], above, 0) : x[0].Select(v => (double)v).ToArray();
        var r = above > 0 ? Filter(x[1], above, 0) : x[1].Select(v => (double)v).ToArray();
        double mono = 0, stereo = 0;
        for (int i = (int)(from * Rate); i < l.Length; i++) { double m = l[i] + r[i]; mono += m * m; stereo += l[i] * l[i] + r[i] * r[i]; }
        return 10 * Math.Log10((mono + 1e-30) / (stereo + 1e-30));
    }

    internal static double Crest(float[][] x, double from)
    {
        double peak = 0, e = 0;
        int n = 0;
        foreach (var ch in x) for (int i = (int)(from * Rate); i < ch.Length; i++) { peak = Math.Max(peak, Math.Abs(ch[i])); e += (double)ch[i] * ch[i]; n++; }
        return 20 * Math.Log10(peak) - 10 * Math.Log10(e / n);
    }

    static int Clips(float[][] x) => x.Sum(ch => ch.Count(v => Math.Abs(v) > 1f));

    // BS.1770-4 integrated loudness at 48 kHz: K-weighting, 400 ms blocks every 100 ms, -70 LUFS and -10 LU gates.
    internal static double Lufs(float[][] x, double from)
    {
        int start = (int)(from * Rate), block = Rate * 4 / 10, hop = Rate / 10;
        var z = new List<double[]>();
        foreach (var ch in x)
        {
            var shelf = Biquad.Raw(1.53512485958697, -2.69169618940638, 1.19839281085285, -1.69065929318241, 0.73248077421585);
            var hp = Biquad.Raw(1.0, -2.0, 1.0, -1.99004745483398, 0.99007225036621);
            var sq = new double[ch.Length];
            for (int i = 0; i < ch.Length; i++) { double y = hp.Run(shelf.Run(ch[i])); sq[i] = y * y; }
            z.Add(sq);
        }
        var blocks = new List<double>();
        for (int s = start; s + block <= x[0].Length; s += hop)
        {
            double sum = 0;
            foreach (var sq in z) { double e = 0; for (int i = s; i < s + block; i++) e += sq[i]; sum += e / block; }
            blocks.Add(sum);
        }
        double L(double ms) => -0.691 + 10 * Math.Log10(ms + 1e-30);
        var gated = blocks.Where(b => L(b) > -70).ToList();
        if (gated.Count == 0) return double.NegativeInfinity;
        double relative = L(gated.Average()) - 10;
        var final = gated.Where(b => L(b) > relative).ToList();
        return L(final.Average());
    }

    // 4x oversampled peak (Hann-windowed sinc, 64 taps), as BS.1770 true peak approximately.
    internal static double TruePeakDb(float[][] x, double from)
    {
        const int up = 4, taps = 64;
        var h = new double[taps];
        for (int k = 0; k < taps; k++)
        {
            double t = (k - (taps - 1) / 2.0) / up;
            double sinc = Math.Abs(t) < 1e-12 ? 1 : Math.Sin(Math.PI * t) / (Math.PI * t);
            h[k] = sinc * (0.5 - 0.5 * Math.Cos(2 * Math.PI * (k + 0.5) / taps));
        }
        double max = 0;
        foreach (var ch in x)
        {
            for (int n = Math.Max((int)(from * Rate), taps); n < ch.Length; n++)
            {
                for (int p = 0; p < up; p++)
                {
                    double y = 0;
                    for (int j = 0; j * up + p < taps; j++) y += ch[n - j] * h[j * up + p];
                    max = Math.Max(max, Math.Abs(y));
                }
            }
        }
        return 20 * Math.Log10(max);
    }

    static float[][] ImpulseResponse(Engine engine, StateRecord state, bool leftIn, bool rightIn)
    {
        int n = 480 * 150, at = 4800;
        var input = new[] { new float[n], new float[n] };
        if (leftIn) input[0][at] = 0.5f;
        if (rightIn) input[1][at] = 0.5f;
        var y = engine.Render(state, input);
        return y.Select(ch => ch.Skip(at).Take(65536).Select(v => v * 2f).ToArray()).ToArray();
    }

    static int Peak(float[] h)
    {
        int best = 0;
        for (int i = 1; i < h.Length; i++) if (Math.Abs(h[i]) > Math.Abs(h[best])) best = i;
        return best;
    }

    internal static int Onset(float[] h)
    {
        double limit = 0.1 * Math.Abs(h[Peak(h)]);
        for (int i = 0; i < h.Length; i++) if (Math.Abs(h[i]) >= limit) return i;
        return 0;
    }

    static double ItdMicroseconds(float[][] h)
    {
        var a = Filter(h[0], 0, 1500);
        var b = Filter(h[1], 0, 1500);
        if (b.Sum(v => v * v) < 1e-20) return double.NaN; // Off: nothing reaches the other ear
        int lag = Rate / 1000, best = 0;
        double bestS = double.NegativeInfinity;
        for (int k = -lag; k <= lag; k++)
        {
            // From sample 0: an impulse response starts at once, so skipping the first `lag` samples
            // (as an earlier version did) loses the near ear's arrival and picks the wrong lobe.
            double s = 0;
            for (int i = Math.Max(0, -k); i < 8192; i++) s += a[i] * b[i + k];
            if (s > bestS) { bestS = s; best = k; }
        }
        return best * 1e6 / Rate;
    }

    static Complex[] Fft(double[] x)
    {
        int n = x.Length;
        var a = x.Select(v => new Complex(v, 0)).ToArray();
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (a[i], a[j]) = (a[j], a[i]);
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            var w = Complex.FromPolarCoordinates(1, -2 * Math.PI / len);
            for (int i = 0; i < n; i += len)
            {
                var wn = Complex.One;
                for (int k = 0; k < len / 2; k++)
                {
                    var u = a[i + k];
                    var v = a[i + k + len / 2] * wn;
                    a[i + k] = u + v;
                    a[i + k + len / 2] = u - v;
                    wn *= w;
                }
            }
        }
        return a;
    }

    // Group delay -dphi/domega from the impulse response's spectrum, averaged over +-2 bins.
    internal static double GroupDelayMs(float[] h, double f)
    {
        var spectrum = Fft(h.Select(v => (double)v).ToArray());
        int n = spectrum.Length, k = (int)Math.Round(f * n / Rate);
        double sum = 0;
        int count = 0;
        for (int i = k - 2; i <= k + 1; i++)
        {
            double dphi = (spectrum[i + 1] / spectrum[i]).Phase;
            sum += -dphi / (2 * Math.PI / n);
            count++;
        }
        return sum / count * 1000.0 / Rate;
    }

    // The sine sits exactly on an FFT bin. A Blackman-Harris (periodic) window then keeps it within
    // k0 ± 3 bins, and keeps a slowly changing gain from leaking far.
    // Until 2026-12-08 this rendered only 2 s and used no window. The make-up gain is still settling then
    // (its 3 s running mean, and the room filling up), and the rectangular window spread that slow change
    // across the spectrum: it read -65 dB (1 kHz) and -73 dB (60 Hz). That was the measurement, not
    // distortion. After 12 s, with the window, the same path reads below -135 dB (quality mode, Q2).
    static double Thd(Engine engine, StateRecord state, double f, double levelDb)
    {
        int n = 480 * 1200, size = 131072, start = n - size;
        int k0 = (int)Math.Round(f * size / Rate);
        double fb = k0 * (double)Rate / size, a = Math.Pow(10, levelDb / 20);
        var input = new[] { new float[n], new float[n] };
        for (int i = 0; i < n; i++) { float v = (float)(a * Math.Sin(2 * Math.PI * fb * i / Rate)); input[0][i] = v; input[1][i] = v; }
        var y = engine.Render(state, input);
        double fundamental = 0, rest = 0;
        foreach (var ch in y)
        {
            var s = Fft(ch.Skip(start).Take(size).Select((v, i) =>
            {
                double t = 2 * Math.PI * i / size;
                return v * (0.35875 - 0.48829 * Math.Cos(t) + 0.14128 * Math.Cos(2 * t) - 0.01168 * Math.Cos(3 * t));
            }).ToArray());
            for (int k = 10; k < size / 2; k++)
            {
                double p = s[k].Magnitude * s[k].Magnitude;
                if (Math.Abs(k - k0) <= 6) fundamental += p; else rest += p;
            }
        }
        return 10 * Math.Log10((rest + 1e-300) / fundamental);
    }

    static (double b0, double b1, double b2, double a1, double a2) Peaking(double f0, double gainDb, double q)
    {
        double A = Math.Pow(10, gainDb / 40), w = 2 * Math.PI * f0 / Rate, alpha = Math.Sin(w) / (2 * q), c = Math.Cos(w);
        double a0 = 1 + alpha / A;
        return ((1 + alpha * A) / a0, -2 * c / a0, (1 - alpha * A) / a0, -2 * c / a0, (1 - alpha / A) / a0);
    }

    static double MagDb((double b0, double b1, double b2, double a1, double a2) q, double f)
    {
        var z = Complex.FromPolarCoordinates(1, -2 * Math.PI * f / Rate);
        var num = q.b0 + q.b1 * z + q.b2 * z * z;
        var den = 1 + q.a1 * z + q.a2 * z * z;
        return 20 * Math.Log10((num / den).Magnitude);
    }
}
