// Quality mode (2026-12-08): what the owner's brief "Match Off Mode's Loudness and Bass While
// Improving Audio Quality" asks to measure apart from the frequency response. Off is the reference.
//   Q1 loudness and bass quantity by band, and the bass-to-vocal balance;
//   Q2 harmonic distortion of steady sines, and gain modulation (slow drift, block-rate steps, noise);
//   Q3 intermodulation (SMPTE, twin tone, the test music's bass notes);
//   Q4 limiter activity, by a scale test that needs no limiter-free render;
//   Q5 the linear response at fine resolution (comb filtering), its irregularity, and coherence
//      (how much of the output is not a linear copy of the input);
//   Q6 bass tone bursts: level, decay (ringing), pre-echo and late energy;
//   Q7 the room: direct-to-room ratio, decay time and the strongest early reflections.
// Simulated input only: these numbers describe the engine, not what anyone hears.
static class Quality
{
    const int Rate = 48000;
    const int N = 131072; // steady-tone analysis length: 2.73 s, 0.366 Hz bins

    public static void Run(Engine engine, StateRecord yours, string source, StateRecord? earlier)
    {
        Console.WriteLine("QUALITY: what the frequency response does not show. Off is the reference. 48 kHz, 32-bit float, 480-frame blocks.");
        Console.WriteLine($"Your settings ({source}): {Describe(yours)}");
        if (earlier is not null) Console.WriteLine($"Earlier settings: {Describe(earlier)}");
        var off = yours with { Mode = 0 };
        var configs = new List<(string Name, StateRecord State)>
        {
            ("Off", off),
            ("your settings", yours),
            ("  - room", yours with { Room = 0f }),
            ("  - keep Off's bass", yours with { Flags = yours.Flags & ~16u }),
            ("  - match loudness", yours with { Flags = yours.Flags & ~2u }),
            (yours.Renderer == 0 ? "  Classic instead" : "  Measured instead", yours with { Renderer = 1 - yours.Renderer }),
        };
        if (earlier is not null) configs.Add(("earlier settings", earlier));
        Console.WriteLine("  (- match loudness also removes keep Off's bass: the engine needs the make-up for it. Voice focus and match tone act only with Measured.)");

        Measure(configs.Select(c => new Proc(c.Name, x => engine.Render(c.State, x))).ToList());
        Room(engine, yours);
    }

    // A variant is anything that turns a stereo input into a stereo output: the real engine with some
    // settings, or a prototype built around it (Fixes.cs).
    public sealed record Proc(string Name, Func<float[][], float[][]> Process);

    public static void Measure(List<Proc> procs)
    {
        Balance(procs);
        Harmonics(procs);
        Intermodulation(procs);
        LimiterActivity(procs);
        Transfer(procs);
        Bursts(procs);
    }

    static string Describe(StateRecord s) =>
        $"{(s.Renderer == 0 ? "Measured" : "Classic")}, ±{s.Azimuth:0}°, {s.Distance:0.##} m, elevation {s.Elevation:0}°, room {s.Room:0.##}, " +
        $"intensity {s.Intensity:0.##}, centred bass {(s.Crossover > 0 ? $"below {s.Crossover:0} Hz" : "off")}, flags {s.Flags} ({FlagNames(s.Flags)})";

    static string FlagNames(uint f)
    {
        var n = new List<string>();
        if ((f & 2) != 0) n.Add("match loudness");
        if ((f & 4) != 0) n.Add("voice focus");
        if ((f & 8) != 0) n.Add("match tone");
        if ((f & 16) != 0) n.Add("keep Off's bass");
        return n.Count == 0 ? "none" : string.Join(", ", n);
    }

    static string Label(double f) => f >= 1000 ? $"{f / 1000:0.##}k" : $"{f:0.#}";
    static double Db(double e) => 10 * Math.Log10(e + 1e-300);

    // ---------- Q1 ----------
    static readonly (string Name, double Lo, double Hi)[] Bands =
    {
        ("sub 20-60", 20, 60), ("bass 60-250", 60, 250), ("lowmid 250-500", 250, 500), ("vocal 0.5-4k", 500, 4000), ("top 4-16k", 4000, 16000),
    };

    static double Energy(float[][] x, double lo, double hi, double from)
    {
        int start = (int)(from * Rate);
        double e = 0;
        foreach (var ch in x)
        {
            var y = Baseline.Filter(ch, lo, hi);
            for (int i = start; i < y.Length; i++) e += y[i] * y[i];
        }
        return e;
    }

    static void Balance(List<Proc> configs)
    {
        Console.WriteLine();
        Console.WriteLine("Q1. Loudness (BS.1770), energy by band and transients, dB relative to Off");
        var music = Signals.Music(24.0, out var kicks);
        var loud = Signals.Master(music, 2.8, 0.977);
        foreach (var (title, input) in new[] { ("test music", music), ("loud master", loud) })
        {
            Console.WriteLine($"  {title}");
            Console.WriteLine($"    {"variant",-30}{"LUFS",6}" + string.Concat(Bands.Select(b => $"{b.Name,15}")) + $"{"bass-vocal",11}{"crest",6}{"click",6}{"punch",6}{"dBTP",7}");
            double refL = Baseline.Lufs(input, 6), refC = Baseline.Crest(input, 6);
            var refM = Analysis.Measure(input, kicks, 6, null);
            var refB = Bands.Select(b => Energy(input, b.Lo, b.Hi, 6)).ToArray();
            foreach (var (name, process) in configs)
            {
                var y = process(input);
                var e = Bands.Select(b => Energy(y, b.Lo, b.Hi, 6)).ToArray();
                var m = Analysis.Measure(y, kicks, 6, null);
                double bass = Db(e[0] + e[1]) - Db(refB[0] + refB[1]);
                double vocal = Db(e[3]) - Db(refB[3]);
                Console.WriteLine($"    {name,-30}{Baseline.Lufs(y, 6) - refL,6:F1}" + string.Concat(e.Select((v, i) => $"{Db(v) - Db(refB[i]),15:F1}")) +
                    $"{bass - vocal,11:F1}{Baseline.Crest(y, 6) - refC,6:F1}{m.Click - refM.Click,6:F1}{m.Punch - refM.Punch,6:F1}{Baseline.TruePeakDb(y, 6),7:F2}");
            }
        }
        Console.WriteLine("  bass-vocal = change of sub + bass minus change of the vocal band: 0 keeps Off's balance, above 0 is more bass against the vocals.");
        Console.WriteLine("  crest, click (2-8 kHz in the first 15 ms of each kick) and punch: change from Off; dBTP: the output's true peak (absolute).");
    }

    // ---------- Q2 ----------
    record ToneResult(double Thd, double H2, double H3, double Near, double Block, double Rest, double LevelDb);

    static void Harmonics(List<Proc> configs)
    {
        Console.WriteLine();
        Console.WriteLine("Q2. Steady centred sines: 12 s each, the last 2.73 s analysed (Blackman-Harris, 0.37 Hz bins), both ears, dB relative to the fundamental");
        var tests = new (double F, double Db)[] { (50, -12), (50, -1), (100, -12), (400, -12), (1000, -12), (1000, -1), (3000, -12) };
        var results = new ToneResult[configs.Count, tests.Length];
        for (int c = 0; c < configs.Count; c++)
            for (int t = 0; t < tests.Length; t++)
                results[c, t] = Tone(configs[c].Process, tests[t].F, tests[t].Db);

        string Head() => $"    {"variant",-30}" + string.Concat(tests.Select(t => $"{Label(t.F) + " " + t.Db.ToString("0"),11}"));
        void Table(string title, Func<ToneResult, double> pick, string format = "F1")
        {
            Console.WriteLine($"  {title}");
            Console.WriteLine(Head());
            for (int c = 0; c < configs.Count; c++)
                Console.WriteLine($"    {configs[c].Name,-30}" + string.Concat(Enumerable.Range(0, tests.Length).Select(t => $"{pick(results[c, t]).ToString(format),11}")));
        }
        Table("level of the fundamental, output minus input (dB)", r => r.LevelDb);
        Table("THD, harmonics 2-10", r => r.Thd);
        Table("second harmonic", r => r.H2);
        Table("third harmonic", r => r.H3);
        Table("gain modulation: energy 2-20 Hz either side of the tone (a drifting gain)", r => r.Near);
        Table("block-rate modulation: energy at the tone ± 100, 200 ... 500 Hz (gain steps every 10 ms)", r => r.Block);
        Table("everything else (noise, other products)", r => r.Rest);
        Console.WriteLine("  The input level is the peak per channel, dBFS. A float32 path has a floor near -140 dB here.");
    }

    static ToneResult Tone(Func<float[][], float[][]> process, double f, double levelDb)
    {
        int n = 480 * 1200;
        int k0 = (int)Math.Round(f * N / Rate);
        double a = Math.Pow(10, levelDb / 20);
        var x = new[] { new float[n], new float[n] };
        for (int i = 0; i < n; i++) { float v = (float)(a * Math.Sin(2 * Math.PI * k0 * (double)i / N)); x[0][i] = v; x[1][i] = v; }
        var y = process(x);
        var p = Power(y, n - N);
        var pin = Power(x, n - N);
        const int w = 6;
        var used = new bool[N / 2];
        double Take(int lo, int hi)
        {
            double s = 0;
            for (int k = Math.Max(lo, 0); k <= Math.Min(hi, N / 2 - 1); k++) if (!used[k]) { s += p[k]; used[k] = true; }
            return s;
        }
        Take(0, 10); // DC
        double fund = Take(k0 - w, k0 + w);
        double inFund = 0;
        for (int k = k0 - w; k <= k0 + w; k++) inFund += pin[k];
        double harm = 0, h2 = 0, h3 = 0;
        for (int h = 2; h <= 10 && h * k0 < N / 2; h++)
        {
            double e = Take(h * k0 - w, h * k0 + w);
            harm += e;
            if (h == 2) h2 = e;
            if (h == 3) h3 = e;
        }
        double near = Take(k0 - 55, k0 + 55);
        double block = 0, kb = 100.0 * N / Rate;
        for (int m = 1; m <= 5; m++)
            foreach (int s in new[] { -1, 1 })
            {
                int c = (int)Math.Round(k0 + s * m * kb);
                block += Take(c - w, c + w);
            }
        double rest = Take(0, N / 2 - 1);
        double R(double e) => Db(e) - Db(fund);
        return new ToneResult(R(harm), R(h2), R(h3), R(near), R(block), R(rest), Db(fund) - Db(inFund));
    }

    // Both channels: Blackman-Harris (periodic) window, power spectrum summed. A sine on a bin then
    // occupies exactly the bins k0 ± 3, so everything else is something the engine added.
    static double[] Power(float[][] y, int start)
    {
        var p = new double[N / 2];
        var re = new double[N];
        var im = new double[N];
        foreach (var ch in y)
        {
            for (int i = 0; i < N; i++)
            {
                double t = 2 * Math.PI * i / N;
                double w = 0.35875 - 0.48829 * Math.Cos(t) + 0.14128 * Math.Cos(2 * t) - 0.01168 * Math.Cos(3 * t);
                re[i] = ch[start + i] * w;
                im[i] = 0;
            }
            Fft(re, im);
            for (int k = 0; k < N / 2; k++) p[k] += re[k] * re[k] + im[k] * im[k];
        }
        return p;
    }

    // ---------- Q3 ----------
    static void Intermodulation(List<Proc> configs)
    {
        Console.WriteLine();
        Console.WriteLine("Q3. Intermodulation, centred, dB relative to the tones (the engine is linear apart from its make-up gain and limiter)");
        var levels = new[] { -12.0, -1.0 };
        Console.WriteLine($"    {"variant",-30}{"SMPTE -12",11}{"SMPTE -1",11}{"twin -12",11}{"twin -1",11}{"bass -12",11}{"bass -1",11}");
        int s1 = Bin(60), s2 = Bin(7000), t1 = Bin(9000), t2 = Bin(10000), b1 = Bin(41.2), b2 = Bin(55.0);
        foreach (var (name, process) in configs)
        {
            var line = $"    {name,-30}";
            foreach (double level in levels)
            {
                var p = TwoTone(process, s1, 0.8, s2, 0.2, level);
                double side = 0;
                for (int m = 1; m <= 4; m++) side += Sum(p, s2 - m * s1) + Sum(p, s2 + m * s1);
                line += $"{Db(side) - Db(Sum(p, s2)),11:F1}";
            }
            foreach (double level in levels)
            {
                var p = TwoTone(process, t1, 0.5, t2, 0.5, level);
                double products = Sum(p, t2 - t1) + Sum(p, 2 * t1 - t2) + Sum(p, 2 * t2 - t1);
                line += $"{Db(products) - Db(Sum(p, t1) + Sum(p, t2)),11:F1}";
            }
            foreach (double level in levels)
            {
                var p = TwoTone(process, b1, 0.5, b2, 0.5, level);
                double other = 0;
                for (int k = Bin(5); k <= Bin(500); k++) if (Math.Abs(k - b1) > 6 && Math.Abs(k - b2) > 6) other += p[k];
                line += $"{Db(other) - Db(Sum(p, b1) + Sum(p, b2)),11:F1}";
            }
            Console.WriteLine(line);
        }
        Console.WriteLine("  SMPTE: 60 Hz + 7 kHz at 4:1, sidebands 7 kHz ± 60 Hz × 1-4. twin: 9 + 10 kHz at 1:1, products at 1, 8 and 11 kHz.");
        Console.WriteLine("  bass: 41.2 + 55 Hz at 1:1 (the test music's bass notes), all other energy from 5 to 500 Hz. Levels: the peak of the sum per channel, dBFS.");
    }

    static int Bin(double f) => (int)Math.Round(f * N / Rate);

    static double Sum(double[] p, int k)
    {
        double s = 0;
        for (int i = Math.Max(0, k - 6); i <= Math.Min(p.Length - 1, k + 6); i++) s += p[i];
        return s;
    }

    static double[] TwoTone(Func<float[][], float[][]> process, int k1, double r1, int k2, double r2, double peakDb)
    {
        int n = 480 * 1200;
        double peak = Math.Pow(10, peakDb / 20), a1 = peak * r1 / (r1 + r2), a2 = peak * r2 / (r1 + r2);
        var x = new[] { new float[n], new float[n] };
        for (int i = 0; i < n; i++)
        {
            float v = (float)(a1 * Math.Sin(2 * Math.PI * k1 * (double)i / N) + a2 * Math.Sin(2 * Math.PI * k2 * (double)i / N));
            x[0][i] = v;
            x[1][i] = v;
        }
        return Power(process(x), n - N);
    }

    // ---------- Q4 ----------
    static void LimiterActivity(List<Proc> configs)
    {
        Console.WriteLine();
        Console.WriteLine("Q4. Limiter activity by a scale test. Apart from its limiter the engine is linear, and its make-up gain is a ratio of two");
        Console.WriteLine("    loudnesses, so render(x) - 2 × render(x/2) is what the limiter did. GR = 2 ms RMS of 2 × render(x/2) over render(x).");
        var music = Signals.Music(24.0, out var kicks);
        var loud = Signals.Master(music, 2.8, 0.977);
        var drums = Signals.Drums(12.0, out var drumKicks, out _);
        Console.WriteLine($"    {"variant",-30}{"music: residue",15}{"max GR",8}{"% > 0.1",9}{"kick GR",9}{"master: residue",16}{"max GR",8}{"% > 0.1",9}{"kick GR",9}{"drums: max GR",14}");
        foreach (var (name, process) in configs)
        {
            var line = $"    {name,-30}";
            foreach (var (input, hits, full) in new[] { (music, kicks, true), (loud, kicks, true), (drums, drumKicks, false) })
            {
                var a = process(input);
                var half = input.Select(ch => ch.Select(v => v * 0.5f).ToArray()).ToArray();
                var b = process(half).Select(ch => ch.Select(v => v * 2f).ToArray()).ToArray();
                int start = 6 * Rate, win = Rate / 500;
                double diff = 0, total = 0;
                for (int c = 0; c < 2; c++)
                    for (int i = start; i < a[c].Length; i++) { double d = a[c][i] - b[c][i]; diff += d * d; total += (double)b[c][i] * b[c][i]; }
                var gr = new List<double>();
                for (int s = start; s + win <= a[0].Length; s += win)
                {
                    double ea = 0, eb = 0;
                    for (int c = 0; c < 2; c++) for (int i = s; i < s + win; i++) { ea += (double)a[c][i] * a[c][i]; eb += (double)b[c][i] * b[c][i]; }
                    gr.Add(eb > 1e-12 ? Math.Max(0, 10 * Math.Log10(eb / Math.Max(ea, 1e-30))) : 0);
                }
                double kickGr = 0;
                int kickCount = 0;
                foreach (int k in hits.Where(k => k >= start))
                    for (int s = k; s < k + Rate * 6 / 100 && s + win <= a[0].Length; s += win) { kickGr += gr[(s - start) / win]; kickCount++; }
                double max = gr.Count > 0 ? gr.Max() : 0, share = gr.Count(g => g > 0.1) * 100.0 / Math.Max(1, gr.Count);
                string residue = diff <= 0 ? "-" : $"{Db(diff) - Db(total):F1}";
                if (full)
                    line += (input == music ? residue.PadLeft(15) : residue.PadLeft(16)) + $"{max,8:F1}{share,9:F1}{(kickCount > 0 ? kickGr / kickCount : 0),9:F2}";
                else
                    line += $"{max,14:F1}";
            }
            Console.WriteLine(line);
        }
        Console.WriteLine("  residue = energy of the limiter's change relative to the output, dB ('-' = none); % > 0.1 = share of 2 ms windows with more than");
        Console.WriteLine("  0.1 dB of gain reduction; kick GR = mean reduction in the first 60 ms of each kick. The input's true peak: music -0.24, master +0.38 dBTP.");
    }

    // ---------- Q5 ----------
    static readonly double[] Thirds = { 100, 125, 160, 200, 250, 315, 400, 500, 630, 800, 1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500, 16000 };
    const int Seg = 16384;

    sealed class Spectra
    {
        public readonly double[] Sxx = new double[Seg / 2];
        public readonly double[][] SxyRe = { new double[Seg / 2], new double[Seg / 2] };
        public readonly double[][] SxyIm = { new double[Seg / 2], new double[Seg / 2] };
        public readonly double[][] Syy = { new double[Seg / 2], new double[Seg / 2] };
    }

    static Spectra Welch(float[] x, float[][] y, double from)
    {
        var s = new Spectra();
        var w = new double[Seg];
        for (int i = 0; i < Seg; i++) w[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Seg);
        var xr = new double[Seg]; var xi = new double[Seg];
        var yr = new double[Seg]; var yi = new double[Seg];
        for (int start = (int)(from * Rate); start + Seg <= x.Length; start += Seg / 2)
        {
            for (int i = 0; i < Seg; i++) { xr[i] = x[start + i] * w[i]; xi[i] = 0; }
            Fft(xr, xi);
            for (int k = 0; k < Seg / 2; k++) s.Sxx[k] += xr[k] * xr[k] + xi[k] * xi[k];
            for (int e = 0; e < 2; e++)
            {
                for (int i = 0; i < Seg; i++) { yr[i] = y[e][start + i] * w[i]; yi[i] = 0; }
                Fft(yr, yi);
                for (int k = 0; k < Seg / 2; k++)
                {
                    // conj(X) * Y
                    s.SxyRe[e][k] += xr[k] * yr[k] + xi[k] * yi[k];
                    s.SxyIm[e][k] += xr[k] * yi[k] - xi[k] * yr[k];
                    s.Syy[e][k] += yr[k] * yr[k] + yi[k] * yi[k];
                }
            }
        }
        return s;
    }

    static void Transfer(List<Proc> configs)
    {
        Console.WriteLine();
        Console.WriteLine("Q5. Linear response (H1 = cross-spectrum over input spectrum, 20 s of pink noise, 16384-point Hann segments), both ears,");
        Console.WriteLine("    in 1/6-octave bands at the third-octave centres, dB relative to the input. Off is 0.0 everywhere.");
        var coherence = new List<(string Name, double[] Bands)>();
        double[] cohBands = { 125, 250, 500, 1000, 2000, 4000, 8000 };
        foreach (var kind in new[] { "centred", "left", "side" })
        {
            var x = Baseline.Noise(kind, 20, 21, 0.25f, pink: true);
            double inputChannels = kind == "left" ? 1 : 2;
            Console.WriteLine($"  {kind} input{(kind == "side" ? " (L = -R)" : "")}");
            Console.WriteLine($"    {"variant",-30}" + string.Concat(Thirds.Select(f => $"{Label(f),6}")) + $"{"p-p",6}{"rms",6}");
            foreach (var (name, process) in configs)
            {
                var y = process(x);
                var s = Welch(x[0], y, 4);
                var h = new double[Seg / 2];
                var coherent = new double[Seg / 2];
                var total = new double[Seg / 2];
                for (int k = 1; k < Seg / 2; k++)
                {
                    double sxx = s.Sxx[k];
                    for (int e = 0; e < 2; e++)
                    {
                        double c2 = s.SxyRe[e][k] * s.SxyRe[e][k] + s.SxyIm[e][k] * s.SxyIm[e][k];
                        h[k] += c2 / (sxx * sxx);
                        coherent[k] += c2 / sxx;
                        total[k] += s.Syy[e][k];
                    }
                    h[k] /= inputChannels;
                }
                double Smooth(double fc, double octaves)
                {
                    int lo = (int)Math.Ceiling(fc * Math.Pow(2, -octaves / 2) * Seg / Rate), hi = (int)Math.Floor(fc * Math.Pow(2, octaves / 2) * Seg / Rate);
                    if (hi < lo) hi = lo;
                    double sum = 0;
                    for (int k = lo; k <= hi; k++) sum += h[k];
                    return sum / (hi - lo + 1);
                }
                // Irregularity from 200 Hz to 10 kHz at 1/24-octave resolution, about its own mean.
                var fine = new List<double>();
                for (double f = 200; f <= 10000; f *= Math.Pow(2, 1.0 / 48)) fine.Add(Db(Smooth(f, 1.0 / 24)));
                double mean = fine.Average();
                double rms = Math.Sqrt(fine.Average(v => (v - mean) * (v - mean)));
                Console.WriteLine($"    {name,-30}" + string.Concat(Thirds.Select(f => $"{Db(Smooth(f, 1.0 / 6)),6:F1}")) + $"{fine.Max() - fine.Min(),6:F1}{rms,6:F1}");
                if (kind == "centred")
                {
                    coherence.Add((name, cohBands.Select(fc =>
                    {
                        int lo = (int)(fc / Math.Sqrt(2) * Seg / Rate), hi = (int)(fc * Math.Sqrt(2) * Seg / Rate);
                        double c = 0, t = 0;
                        for (int k = lo; k <= hi; k++) { c += coherent[k]; t += total[k]; }
                        return Db(Math.Max(1e-9, 1 - c / t));
                    }).ToArray()));
                }
            }
        }
        Console.WriteLine("  p-p / rms = peak-to-peak and RMS deviation of the 1/24-octave response from 200 Hz to 10 kHz about its mean (comb filtering, ripple).");
        Console.WriteLine();
        Console.WriteLine("  Non-coherent share of the output, centred pink noise, per octave: 10·log10(1 - coherence), dB. -90 = all of it is a linear copy");
        Console.WriteLine("  of the input. A reverb tail longer than the 0.34 s segment also counts as non-coherent, so compare with '- room'.");
        Console.WriteLine($"    {"variant",-30}" + string.Concat(cohBands.Select(f => $"{Label(f),8}")));
        foreach (var (name, bands) in coherence) Console.WriteLine($"    {name,-30}" + string.Concat(bands.Select(v => $"{v,8:F1}")));
    }

    // ---------- Q6 ----------
    static void Bursts(List<Proc> configs)
    {
        Console.WriteLine();
        Console.WriteLine("Q6. Bass tone bursts, centred: 4 cycles, Hann, 0.25 peak, every 0.5 s for 10 s; the bursts after 5 s averaged; octave band around the tone, both ears");
        double[] freqs = { 50, 80, 125, 200, 315 };
        var level = new double[configs.Count, freqs.Length];
        var decay = new double[configs.Count, freqs.Length];
        var pre = new double[configs.Count, freqs.Length];
        var tail = new double[configs.Count, freqs.Length];
        for (int f = 0; f < freqs.Length; f++)
        {
            double freq = freqs[f];
            int n = 480 * 1000, period = Rate / 2, len = (int)(4 / freq * Rate), before = Rate / 50, after = Rate * 4 / 10;
            var x = new[] { new float[n], new float[n] };
            var starts = new List<int>();
            for (int s = Rate / 10; s + len < n; s += period)
            {
                starts.Add(s);
                for (int i = 0; i < len; i++)
                {
                    double v = 0.25 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / len)) * Math.Sin(2 * Math.PI * freq * i / Rate);
                    x[0][s + i] = (float)v;
                    x[1][s + i] = (float)v;
                }
            }
            double[]? offEnv = null;
            int offEnd = 0;
            for (int c = 0; c < configs.Count; c++)
            {
                var y = configs[c].Process(x);
                var env = new double[before + after];
                foreach (var ch in y)
                {
                    var band = Baseline.Filter(ch, freq / Math.Sqrt(2), freq * Math.Sqrt(2));
                    foreach (int s in starts.Where(s => s >= 5 * Rate && s + after < n))
                        for (int i = 0; i < before + after; i++) env[i] += band[s - before + i] * band[s - before + i];
                }
                // 1 ms moving average.
                var smooth = new double[env.Length];
                int m = Rate / 1000;
                double acc = 0;
                for (int i = 0; i < env.Length; i++) { acc += env[i]; if (i >= m) acc -= env[i - m]; smooth[i] = acc / m; }
                int peakAt = 0;
                for (int i = 1; i < smooth.Length; i++) if (smooth[i] > smooth[peakAt]) peakAt = i;
                double peak = smooth[peakAt];
                int end = peakAt;
                while (end < smooth.Length - 1 && smooth[end] > peak * 1e-3) end++;
                if (c == 0) { offEnv = smooth; offEnd = end; }
                level[c, f] = Db(peak) - Db(offEnv!.Max());
                decay[c, f] = (end - peakAt) * 1000.0 / Rate;
                double preMax = 0;
                for (int i = 0; i < before - 2 * m; i++) preMax = Math.Max(preMax, smooth[i]);
                pre[c, f] = Db(preMax) - Db(peak);
                double late = 0, sum = 0;
                for (int i = 0; i < smooth.Length; i++) { sum += smooth[i]; if (i > offEnd) late += smooth[i]; }
                tail[c, f] = Db(late) - Db(sum);
            }
        }
        void Table(string title, double[,] v, string format)
        {
            Console.WriteLine($"  {title}");
            Console.WriteLine($"    {"variant",-30}" + string.Concat(freqs.Select(f => $"{Label(f) + " Hz",9}")));
            for (int c = 0; c < configs.Count; c++)
                Console.WriteLine($"    {configs[c].Name,-30}" + string.Concat(Enumerable.Range(0, freqs.Length).Select(f => $"{v[c, f].ToString(format),9}")));
        }
        Table("burst peak level, dB relative to Off", level, "F1");
        Table("decay from the peak to -30 dB, ms (the octave filter's own ringing is in Off's value)", decay, "F0");
        Table("late energy: after Off's -30 dB point, dB of the burst's total (ringing, smear, room)", tail, "F1");
        Table("pre-echo: most energy 2-20 ms before the burst starts, dB below the peak", pre, "F1");
    }

    // ---------- Q7 ----------
    static void Room(Engine engine, StateRecord yours)
    {
        Console.WriteLine();
        float roomMix = yours.Room > 0 ? yours.Room : 1f;
        Console.WriteLine($"Q7. The room (mix {roomMix:0.##}): centred impulse, your stage without make-up, room on minus room off, both ears");
        var dry = Impulse(engine, yours with { Flags = 0, Room = 0f });
        var wet = Impulse(engine, yours with { Flags = 0, Room = roomMix });
        int len = dry[0].Length;
        var direct = new double[len];
        var room = new double[len];
        for (int i = 0; i < len; i++)
            for (int c = 0; c < 2; c++) { direct[i] += dry[c][i] * dry[c][i]; double r = wet[c][i] - dry[c][i]; room[i] += r * r; }
        Console.WriteLine($"  direct-to-room energy ratio: {Db(direct.Sum()) - Db(room.Sum()):F1} dB (all frequencies)");
        foreach (var (lo, hi, label) in new[] { (0.0, 250.0, "below 250 Hz"), (250.0, 2000.0, "250 Hz-2 kHz"), (2000.0, 0.0, "above 2 kHz") })
        {
            double d = 0, r = 0;
            for (int c = 0; c < 2; c++)
            {
                var a = Baseline.Filter(dry[c], lo, hi);
                var roomPart = Baseline.Filter(dry[c].Select((v, i) => wet[c][i] - v).ToArray(), lo, hi);
                d += a.Sum(v => v * v);
                r += roomPart.Sum(v => v * v);
            }
            Console.WriteLine($"    {label,-14} {Db(d) - Db(r),6:F1} dB");
        }
        // Schroeder decay of the room part: T20 extrapolated to 60 dB.
        var schroeder = new double[len];
        double acc = 0;
        for (int i = len - 1; i >= 0; i--) { acc += room[i]; schroeder[i] = acc; }
        int t5 = Array.FindIndex(schroeder, v => v < schroeder[0] * Math.Pow(10, -0.5));
        int t25 = Array.FindIndex(schroeder, v => v < schroeder[0] * Math.Pow(10, -2.5));
        if (t5 > 0 && t25 > t5) Console.WriteLine($"  room decay: T20 x 3 = {(t25 - t5) * 3.0 * 1000 / Rate:F0} ms");
        // The strongest early reflections, relative to the direct sound's peak.
        int onset = Baseline.Onset(dry[0]);
        double directPeak = direct.Max();
        var peaks = new List<(int At, double Level)>();
        for (int i = onset + Rate / 2000; i < Math.Min(len - 1, onset + Rate * 8 / 100); i++)
            if (room[i] > room[i - 1] && room[i] >= room[i + 1]) peaks.Add((i, room[i]));
        Console.WriteLine("  strongest room arrivals in the first 80 ms (delay after the direct sound, level relative to its peak):");
        Console.WriteLine("    " + string.Join("  ", peaks.OrderByDescending(p => p.Level).Take(8).OrderBy(p => p.At)
            .Select(p => $"{(p.At - onset) * 1000.0 / Rate:F1} ms {Db(p.Level) - Db(directPeak):F1} dB")));
        Console.WriteLine("  One copy at delay t and relative level g makes ripple of +20·log10(1 + g) / +20·log10(1 - g) dB with notches every 1/t Hz.");
    }

    static float[][] Impulse(Engine engine, StateRecord state)
    {
        int n = 480 * 150, at = 4800;
        var input = new[] { new float[n], new float[n] };
        input[0][at] = 0.5f;
        input[1][at] = 0.5f;
        var y = engine.Render(state, input);
        return y.Select(ch => ch.Skip(at).Take(32768).Select(v => v * 2f).ToArray()).ToArray();
    }

    // ---------- FFT ----------
    static readonly Dictionary<int, (double[] Cos, double[] Sin, int[] Rev)> Plans = new();

    static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        if (!Plans.TryGetValue(n, out var plan))
        {
            int bits = (int)Math.Round(Math.Log2(n));
            var rev = new int[n];
            for (int i = 0; i < n; i++)
            {
                int r = 0;
                for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b);
                rev[i] = r;
            }
            var cos = new double[n / 2];
            var sin = new double[n / 2];
            for (int i = 0; i < n / 2; i++) { cos[i] = Math.Cos(2 * Math.PI * i / n); sin[i] = -Math.Sin(2 * Math.PI * i / n); }
            plan = (cos, sin, rev);
            Plans[n] = plan;
        }
        for (int i = 0; i < n; i++)
        {
            int j = plan.Rev[i];
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            int half = len >> 1, step = n / len;
            for (int i = 0; i < n; i += len)
                for (int k = 0; k < half; k++)
                {
                    double wr = plan.Cos[k * step], wi = plan.Sin[k * step];
                    int a = i + k, b = a + half;
                    double tr = re[b] * wr - im[b] * wi, ti = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
        }
    }
}
