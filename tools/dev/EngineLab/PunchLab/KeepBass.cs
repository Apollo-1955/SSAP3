// Keep Off's bass (candidate 1 of docs/BASELINE_REPORT.md section 8), prototyped on the real engine
// DLL before any C++. The stage is rendered by the engine without make-up and without centred bass;
// this file then replays the engine's output stage in C# with the change:
//
//   out = HP(stage) * g + LP(input)      (fourth-order Linkwitz-Riley halves at the split)
//
// so below the split the output is the input's own stereo bass (Off's), and above it the stage.
// g is the engine's make-up gain, replayed block by block as the engine computes it, measured either
// on the full band (as engine 2.10.0 does) or on the high band only (input HP vs stage HP). Then the
// engine's stereo-linked limiter (-0.3 dBFS, instant attack, 80 ms release).
// Simulated input only; every number is relative to Off (the unprocessed input).
static class KeepBass
{
    const int Rate = 48000, Block = 480;

    sealed class Lr4
    {
        readonly Biquad a, b;
        public Lr4(string kind, double f) { a = Biquad.Make(kind, f, Math.Sqrt(0.5)); b = Biquad.Make(kind, f, Math.Sqrt(0.5)); }
        public double Run(double x) => b.Run(a.Run(x));
    }

    sealed class KWeight
    {
        readonly Biquad shelf = Biquad.Raw(1.53512485958697, -2.69169618940638, 1.19839281085285, -1.69065929318241, 0.73248077421585);
        readonly Biquad hp = Biquad.Raw(1.0, -2.0, 1.0, -1.99004745483398, 0.99007225036621);
        public double Run(double x) => hp.Run(shelf.Run(x));
    }

    public record Variant(string Name, double Split, bool HighBandMakeup, int DryDelay = 0);

    static float[][] Output(float[][] input, float[][] stage, Variant v, double? fixedGain, out double finalGainDb) =>
        Output(input, stage, v.Split, v.HighBandMakeup, fixedGain, out finalGainDb, v.DryDelay);

    // split <= 0: no split (out = stage * g), which must reproduce the engine's own make-up and limiter.
    // dryDelay: samples by which the input's low band is delayed, to line its phase up with the stage's at the split.
    public static float[][] Output(float[][] input, float[][] stage, double split, bool highBandMakeup, double? fixedGain, out double finalGainDb, int dryDelay = 0)
    {
        if (dryDelay > 0)
        {
            input = input.Select(ch => { var d = new float[ch.Length]; Array.Copy(ch, 0, d, dryDelay, ch.Length - dryDelay); return d; }).ToArray();
        }
        int n = input[0].Length;
        var y = new[] { new float[n], new float[n] };
        bool doSplit = split > 0;
        var lp = new[] { new Lr4("lp", Math.Max(split, 1)), new Lr4("lp", Math.Max(split, 1)) };
        var hp = new[] { new Lr4("hp", Math.Max(split, 1)), new Lr4("hp", Math.Max(split, 1)) };
        var hx = new[] { new Lr4("hp", Math.Max(split, 1)), new Lr4("hp", Math.Max(split, 1)) };
        var kd = new[] { new KWeight(), new KWeight() };
        var kw = new[] { new KWeight(), new KWeight() };
        double alpha = 1 - Math.Exp(-1 / (0.15 * Rate)), release = 1 - Math.Exp(-1 / (0.08 * Rate));
        double target = 1, gain = 1, e0 = 0, e1 = 0, seconds = 0, lim = 1;
        var high = new double[2];
        var low = new double[2];
        for (int start = 0; start + Block <= n; start += Block)
        {
            double b0 = 0, b1 = 0;
            for (int i = start; i < start + Block; i++)
            {
                for (int c = 0; c < 2; c++)
                {
                    double s = stage[c][i], x = input[c][i];
                    high[c] = doSplit ? hp[c].Run(s) : s;
                    low[c] = doSplit ? lp[c].Run(x) : 0;
                    double md = doSplit && highBandMakeup ? hx[c].Run(x) : x;
                    double mw = doSplit && highBandMakeup ? high[c] : s;
                    double a = kd[c].Run(md), b = kw[c].Run(mw);
                    b0 += a * a;
                    b1 += b * b;
                }
                gain += alpha * (target - gain);
                if (Math.Abs(gain - target) < 1e-6) gain = target;
                double g = fixedGain ?? (float)gain;
                double ol = (float)(high[0] * g) + low[0], or = (float)(high[1] * g) + low[1];
                double peak = Math.Max(Math.Abs(ol), Math.Abs(or));
                double limit = peak > 0.966 ? 0.966 / peak : 1;
                lim = limit < lim ? limit : lim + (limit - lim) * release;
                if (!(lim < 0.999999)) lim = 1;
                y[0][i] = (float)Math.Clamp(ol * lim, -1, 1);
                y[1][i] = (float)Math.Clamp(or * lim, -1, 1);
            }
            if (b0 / Block > 1e-8 && b1 > 0)
            {
                double sec = Block / (double)Rate;
                seconds += sec;
                double w = sec / Math.Max(sec, Math.Min(3.0, seconds));
                e0 += w * (b0 / Block - e0);
                e1 += w * (b1 / Block - e1);
                if (e0 > 0 && e1 > 0) target = Math.Clamp(Math.Sqrt(e0 / e1), 0.5, 4.0);
            }
        }
        finalGainDb = 20 * Math.Log10(fixedGain ?? gain);
        return y;
    }

    public static void Run(Engine engine, StateRecord yours, string source)
    {
        Console.WriteLine("KEEP OFF'S BASS prototype on the real engine: out = HP(stage) * makeup + LP(input), LR4 halves; then the engine's limiter.");
        Console.WriteLine($"Your settings ({source}): {(yours.Renderer == 0 ? "Measured" : "Classic")}, ±{yours.Azimuth:0}°, {yours.Distance:0.##} m, " +
            $"room {yours.Room:0.##}, centred bass {(yours.Crossover > 0 ? $"{yours.Crossover:0} Hz" : "off")}, flags {yours.Flags}");
        var off = yours with { Mode = 0 };
        // The stage as the engine renders it without make-up and without centred bass (both replaced here).
        var stageState = yours with { Flags = yours.Flags & ~2u, Crossover = 0f };
        var variants = new List<Variant>
        {
            new("keep 200 Hz", 200, true),
            new("keep 200 Hz, dry +0.8 ms", 200, true, 38),
            new("keep 250 Hz", 250, true),
            new("keep 250 Hz, dry +0.4 ms", 250, true, 19),
            new("keep 250 Hz, dry +0.8 ms", 250, true, 38),
            new("keep 300 Hz", 300, true),
        };

        var music = Signals.Music(24.0, out var kicks);
        var loud = Signals.Master(music, 2.8, 0.977);
        var drums = Signals.Drums(12.0, out var drumKicks, out var snares);

        // 0. Replay check: with no split the replay must match the engine's own output stage
        // (centred bass off so both sides render the same stage).
        {
            var engineOut = engine.Render(yours with { Crossover = 0f }, music);
            var replay = Output(music, engine.Render(stageState, music), 0, false, null, out double g);
            Console.WriteLine();
            string Window(int from, int to)
            {
                double d = 0, p = 0;
                for (int c = 0; c < 2; c++)
                    for (int i = from * Rate; i < Math.Min(to * Rate, music[0].Length); i++) { d = Math.Max(d, Math.Abs(replay[c][i] - engineOut[c][i])); p = Math.Max(p, Math.Abs(engineOut[c][i])); }
                return $"{from}-{to} s {d:E1} (peak {p:F2})";
            }
            Console.WriteLine($"0. Replay check (no split): max |replay - engine| by window: {Window(0, 1)}, {Window(1, 3)}, {Window(3, 6)}, {Window(6, 12)}, {Window(12, 24)}; final make-up {g:F2} dB");
            Console.WriteLine("   (the engine fades the stage in over 25 ms and measures make-up on the unfaded stage; the replay sees the faded render)");
        }

        // 0b. The stage's own phase lag against the input around the split (room 0, no centred bass, no make-up):
        // the LR4 halves sum flat only where the two paths are in phase.
        {
            int len = 480 * 150, at = 4800;
            var imp = new[] { new float[len], new float[len] };
            imp[0][at] = 0.5f;
            imp[1][at] = 0.5f;
            var y = engine.Render(yours with { Room = 0f, Crossover = 0f, Flags = yours.Flags & ~2u }, imp);
            var h = y[0].Skip(at).Take(65536).Select(v => v * 2f).ToArray();
            Console.WriteLine("0b. Stage alone, centred impulse, room 0, no centred bass: group delay (ms) by frequency");
            Console.WriteLine("    " + string.Concat(new[] { 60.0, 80, 100, 125, 160, 200, 250, 315, 400, 500, 1000 }.Select(f => $"{f,5:0} Hz {Baseline.GroupDelayMs(h, f),5:F2}  ")));
        }

        foreach (var (title, input) in new[] { ("test music (dynamic mix)", music), ("loud master", loud) })
        {
            Console.WriteLine();
            Console.WriteLine($"1. {title}: dB relative to Off");
            var refM = Analysis.Measure(input, kicks, 6, null);
            double refL = Baseline.Lufs(input, 6), refC = Baseline.Crest(input, 6);
            Console.WriteLine($"  {"variant",-34}{"LUFS",6}{"dBTP",7}{"crest",6}{"sub",6}{"bass",6}{"lowmid",7}{"mid",6}{"pres",6}{"air",6}{"kick",6}{"click",6}{"punch",6}{"corr",6}{"mono",6}{"makeup",7}");
            var stage = engine.Render(stageState, input);
            var rows = new List<(string, float[][], double)>
            {
                ("Off", input, 0),
                ("Fixed now (engine)", engine.Render(yours, input), double.NaN),
            };
            foreach (var v in variants) rows.Add((v.Name, Output(input, stage, v, null, out double g), g));
            foreach (var (name, y, g) in rows)
            {
                var m = Analysis.Measure(y, kicks, 6, null);
                double l = Baseline.Lufs(y, 6);
                Console.WriteLine($"  {name,-34}{l - refL,6:F1}{Baseline.TruePeakDb(y, 6),7:F2}{Baseline.Crest(y, 6) - refC,6:F1}" +
                    $"{m.Sub - refM.Sub,6:F1}{m.Bass - refM.Bass,6:F1}{m.LowMid - refM.LowMid,7:F1}{m.Mid - refM.Mid,6:F1}{m.Presence - refM.Presence,6:F1}{m.Air - refM.Air,6:F1}" +
                    $"{m.Kick - refM.Kick,6:F1}{m.Click - refM.Click,6:F1}{m.Punch - refM.Punch,6:F1}{m.Width,6:F2}{Baseline.MonoDb(y, 6, 0) - Baseline.MonoDb(input, 6, 0),6:F1}" +
                    $"{(double.IsNaN(g) ? "" : $"{g,7:F1}")}");
            }
        }

        Console.WriteLine();
        Console.WriteLine("2. Drums alone: kick and snare, direct (0-40 ms) vs tail (40-500 ms)");
        Console.WriteLine($"  {"variant",-34}{"kick 0-40 ms",13}{"kick tail",10}{"kick D/T",9}{"snare D/T",10}");
        {
            var drumRef = Analysis.Hits(drums, drumKicks, snares, 3.0);
            var stage = engine.Render(stageState, drums);
            var rows = new List<(string, float[][])> { ("Off", drums), ("Fixed now (engine)", engine.Render(yours, drums)) };
            foreach (var v in variants) rows.Add((v.Name, Output(drums, stage, v, null, out _)));
            foreach (var (name, y) in rows)
            {
                var h = Analysis.Hits(y, drumKicks, snares, 3.0);
                Console.WriteLine($"  {name,-34}{h.KickDirect - drumRef.KickDirect,13:F1}{h.KickTail - drumRef.KickTail,10:F1}{h.KickRatio,9:F1}{h.SnareRatio,10:F1}");
            }
        }

        // 3. Tone on steady pink noise, third-octave bands across the split region and octaves above.
        double[] thirds = { 31.5, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800, 1000, 2000, 4000, 8000 };
        string Header() => $"    {"variant",-34}" + string.Concat(thirds.Select(c => $"{(c >= 1000 ? $"{c / 1000:0.#}k" : $"{c:0.#}"),6}"));
        var gains = new Dictionary<string, double>();
        Console.WriteLine();
        Console.WriteLine("3. Response to steady pink noise, third-octave bands (octave bands from 2 kHz): output minus input, dB, both ears");
        foreach (var kind in new[] { "centred", "left", "side", "uncorrelated" })
        {
            var input = Baseline.Noise(kind, 8, 7, 0.25f, pink: true);
            var inBands = thirds.Select(c => Third(input, c, 4, -1)).ToArray();
            var stage = engine.Render(stageState, input);
            Console.WriteLine($"  {kind} input");
            Console.WriteLine(Header());
            var rows = new List<(string, float[][])> { ("Fixed now (engine)", engine.Render(yours, input)) };
            foreach (var v in variants)
            {
                rows.Add((v.Name, Output(input, stage, v, null, out double g)));
                if (kind == "uncorrelated") gains[v.Name] = g;
            }
            foreach (var (name, y) in rows)
            {
                Console.WriteLine($"    {name,-34}" + string.Concat(thirds.Select((c, i) => $"{Third(y, c, 4, -1) - inBands[i],6:F1}")));
            }
        }

        Console.WriteLine();
        Console.WriteLine("4. IACC for uncorrelated pink noise, octaves (Off near 0 = fully separate ears; 1 = identical ears)");
        double[] octaves = { 31.5, 63, 125, 250, 500, 1000, 2000, 4000, 8000 };
        Console.WriteLine($"    {"variant",-34}" + string.Concat(octaves.Select(c => $"{(c >= 1000 ? $"{c / 1000:0.#}k" : $"{c:0.#}"),7}")));
        {
            var input = Baseline.Noise("uncorrelated", 6, 13, 0.25f, pink: true);
            var stage = engine.Render(stageState, input);
            var rows = new List<(string, float[][])> { ("Off", input), ("Fixed now (engine)", engine.Render(yours, input)) };
            foreach (var v in variants) rows.Add((v.Name, Output(input, stage, v, null, out _)));
            foreach (var (name, y) in rows)
            {
                Console.WriteLine($"    {name,-34}" + string.Concat(octaves.Select(c => $"{Baseline.Iacc(y, c, 3),7:F2}")));
            }
        }

        Console.WriteLine();
        Console.WriteLine("5. ILD for a left-only pink source: left ear minus right ear, dB");
        Console.WriteLine($"    {"variant",-34}" + string.Concat(octaves.Select(c => $"{(c >= 1000 ? $"{c / 1000:0.#}k" : $"{c:0.#}"),7}")));
        {
            var input = Baseline.Noise("left", 6, 11, 0.25f, pink: true);
            var stage = engine.Render(stageState, input);
            var rows = new List<(string, float[][])> { ("Fixed now (engine)", engine.Render(yours, input)) };
            foreach (var v in variants) rows.Add((v.Name, Output(input, stage, v, null, out _)));
            foreach (var (name, y) in rows)
            {
                Console.WriteLine($"    {name,-34}" + string.Concat(octaves.Select(c =>
                {
                    double d = Baseline.BandDb(y, c, 3, 0) - Baseline.BandDb(y, c, 3, 1);
                    return d > 60 ? "    >60" : $"{d,7:F1}";
                })));
            }
        }

        Console.WriteLine();
        Console.WriteLine("6. Centred impulse, room 0, make-up held at the value it reached on uncorrelated pink noise: group delay, ms");
        Console.WriteLine($"    {"variant",-34}{"gd 40",8}{"gd 60",8}{"gd 125",8}{"gd 250",8}{"gd 1k",8}{"onset ms",9}");
        {
            int len = 480 * 150, at = 4800;
            var imp = new[] { new float[len], new float[len] };
            imp[0][at] = 0.5f;
            imp[1][at] = 0.5f;
            var dryState = yours with { Room = 0f };
            var stage = engine.Render(dryState with { Flags = dryState.Flags & ~2u, Crossover = 0f }, imp);
            var rows = new List<(string, float[][])>
            {
                ("Off", imp),
                ("Fixed now, room 0, no make-up", engine.Render(dryState with { Flags = dryState.Flags & ~2u }, imp)),
            };
            foreach (var v in variants) rows.Add((v.Name, Output(imp, stage, v, Math.Pow(10, gains[v.Name] / 20), out _)));
            foreach (var (name, y) in rows)
            {
                var h = y[0].Skip(at).Take(65536).Select(v => v * 2f).ToArray();
                Console.WriteLine($"    {name,-34}{Baseline.GroupDelayMs(h, 40),8:F2}{Baseline.GroupDelayMs(h, 60),8:F2}{Baseline.GroupDelayMs(h, 125),8:F2}" +
                    $"{Baseline.GroupDelayMs(h, 250),8:F2}{Baseline.GroupDelayMs(h, 1000),8:F2}{Baseline.Onset(h) * 1000.0 / Rate,9:F2}");
            }
        }
        Console.WriteLine("  Off's group delay is 0 at every frequency. The LR4 split's own all-pass delay at DC is 2*sqrt(2)/(2*pi*f).");
        // 7. The smoke test's kind of check: steady sines, room 0, output power at both ears over input power (dB),
        // second half of 1 s, the make-up replayed on the sine alone.
        Console.WriteLine();
        Console.WriteLine("7. Steady sines, room 0: output power over input power, dB (centred = both channels; one-sided = left only; side = L = -R)");
        double[] tones = { 50, 100, 160, 200, 250, 315, 400, 630, 1000, 3000 };
        foreach (var (kind, la, ra) in new[] { ("centred", 0.2f, 0.2f), ("one-sided", 0.2f, 0f), ("side", 0.2f, -0.2f) })
        {
            Console.WriteLine($"  {kind}");
            Console.WriteLine($"    {"variant",-34}" + string.Concat(tones.Select(f => $"{f,7:0}")));
            var dry = yours with { Room = 0f };
            var rows = new List<(string, Func<float[][], float[][]>)>
            {
                ("Fixed now (engine)", x => engine.Render(dry, x)),
                ("stage + make-up, no centred bass", x => Output(x, engine.Render(dry with { Flags = dry.Flags & ~2u, Crossover = 0f }, x), 0, false, null, out _)),
            };
            foreach (var v in variants) rows.Add((v.Name, x => Output(x, engine.Render(dry with { Flags = dry.Flags & ~2u, Crossover = 0f }, x), v, null, out _)));
            foreach (var (name, render) in rows)
            {
                Console.WriteLine($"    {name,-34}" + string.Concat(tones.Select(f =>
                {
                    int n = 480 * 100;
                    var x = new[] { new float[n], new float[n] };
                    for (int i = 0; i < n; i++) { double s = Math.Sin(2 * Math.PI * f * i / Rate); x[0][i] = (float)(la * s); x[1][i] = (float)(ra * s); }
                    var y = render(x);
                    double Power(float[][] b) { double e = 0; for (int c = 0; c < 2; c++) for (int i = n / 2; i < n; i++) e += (double)b[c][i] * b[c][i]; return e; }
                    return $"{10 * Math.Log10(Power(y) / Power(x)),7:F1}";
                })));
            }
        }
        Console.WriteLine("  Off is 0.0 everywhere. For one-sided input the right ear's share is in section 5 (ILD).");

        // 8. The engine smoke test's keep-bass checks, replayed: the default stage (Measured, +-30, 1 m, room 0),
        // flags match loudness only (no voice focus, no match tone, no centred bass), split 250 Hz.
        Console.WriteLine();
        Console.WriteLine("8. Smoke-test replica (default stage, room 0, match loudness only; keep = split 250 Hz)");
        {
            var plainStage = new StateRecord() with { Room = 0f, Crossover = 0f, Flags = 0 };
            var keep = new Variant("keep", 250, true);
            float[][] Sine(double f, float la, float ra)
            {
                int n = 256 * 200;
                var x = new[] { new float[n], new float[n] };
                for (int i = 0; i < n; i++) { double s = Math.Sin(2 * Math.PI * f * i / Rate); x[0][i] = (float)(la * s); x[1][i] = (float)(ra * s); }
                return x;
            }
            double Rms(float[] ch) { double e = 0; for (int i = ch.Length / 2; i < ch.Length; i++) e += (double)ch[i] * ch[i]; return Math.Sqrt(e / (ch.Length / 2)); }
            double GainDb(float[][] x, bool kept)
            {
                var y = Output(x, engine.Render(plainStage, x), kept ? keep.Split : 0, kept, null, out _);
                return 10 * Math.Log10((Rms(y[0]) * Rms(y[0]) + Rms(y[1]) * Rms(y[1])) / (Rms(x[0]) * Rms(x[0]) + Rms(x[1]) * Rms(x[1])));
            }
            double FarDb(bool kept)
            {
                var x = Sine(50, 0.2f, 0f);
                var y = Output(x, engine.Render(plainStage, x), kept ? keep.Split : 0, kept, null, out _);
                return 20 * Math.Log10(Math.Max(Rms(y[1]), 1e-12) / Math.Max(Rms(y[0]), 1e-12));
            }
            Console.WriteLine($"  side 50 Hz: stage {GainDb(Sine(50, 0.2f, -0.2f), false):F2} dB (limit < -3), keep {GainDb(Sine(50, 0.2f, -0.2f), true):F2} dB (limit |x| < 0.5)");
            Console.WriteLine($"  one-sided 50 Hz far ear: stage {FarDb(false):F2} dB (limit > -3), keep {FarDb(true):F2} dB (limit < -25)");
            double worstC = 0, worstO = 0;
            foreach (var f in new[] { 50.0, 100, 160, 200, 250, 315, 400, 630, 1000 })
            {
                worstC = Math.Max(worstC, Math.Abs(GainDb(Sine(f, 0.2f, 0.2f), true)));
                worstO = Math.Max(worstO, Math.Abs(GainDb(Sine(f, 0.2f, 0f), true)));
            }
            Console.WriteLine($"  worst across the split: centred {worstC:F2} dB (limit < 1.0), one-sided {worstO:F2} dB (limit < 1.5)");
            Console.WriteLine($"  centred 3 kHz change: {GainDb(Sine(3000, 0.2f, 0.2f), true) - GainDb(Sine(3000, 0.2f, 0.2f), false):F3} dB (limit |x| < 0.2)");
        }
    }

    // Third-octave band energy (octave bands from 2 kHz up), channel -1 = both.
    static double Third(float[][] x, double centre, double from, int channel)
    {
        double half = centre >= 2000 ? Math.Sqrt(2) : Math.Pow(2, 1.0 / 6);
        double lo = centre / half, hi = Math.Min(centre * half, 20000);
        int start = (int)(from * Rate);
        double e = 0;
        for (int c = 0; c < 2; c++)
        {
            if (channel >= 0 && c != channel) continue;
            var y = Baseline.Filter(x[c], lo, hi);
            for (int i = start; i < y.Length; i++) e += y[i] * y[i];
        }
        return 10 * Math.Log10(e + 1e-30);
    }
}
