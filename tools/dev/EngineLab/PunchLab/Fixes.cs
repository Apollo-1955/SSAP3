// Fixes mode (2026-12-08): candidate fixes for what the quality mode found, prototyped in C# around the
// real engine before any C++ (the owner's rule: measure every DSP change against the baseline first).
//
// Keep Off's centre. A virtual speaker pair gives a centred source two arrivals at each ear (near and far
// speaker), so it is heard through a comb: notches near 1/(2 x ITD) and its odd multiples, peaks between.
// One arrival has no comb. Above the keep-bass split, each of three bands (250 Hz-1 kHz, 1-4 kHz, above
// 4 kHz, complementary by subtraction so they sum back exactly) is split into the part both channels
// share and the rest. The shared part is similarity^2 x the band's mid, with similarity = 2<LR>/(<LL>+<RR>)
// over 30 ms, as the engine's voice focus does. That part is played as Off plays it; only the rest goes to
// the speaker pair:
//   out = LP(x) + centre + g x HP(stage(x - centre))       (LR4 halves at 250 Hz, as engine 2.11.0)
// with g, the make-up, measured above the split on what it scales: x - centre against its stage.
// Variants: the centre with no room; the centre with the room's response to it added (scaled with the
// stage, as the room is in the engine); a 10 ms similarity detector; g chosen on the whole output above
// the split ("whole top"), unbounded or within 1.5 dB of the staged-part g; the centre through the stage
// rendered at 0 degrees (Measured). Results: docs/BASELINE_REPORT.md section 10.
//
// Limiter. The engine's: stereo-linked, instant attack, 80 ms release, ceiling -0.3 dBFS. Variants: a
// ceiling that follows Off's own recent peak (never below -0.3 dBFS, never above -0.01 dBFS), so Fixed is
// only limited where it would peak above Off; a 2 ms look-ahead whose gain ramps down over 2 ms instead of
// jumping; and both. The engine's pre-limiter output is 2 x render(x/2): everything before the limiter is
// linear or scale-invariant (the make-up is a ratio of two loudnesses).
//
// Simulated input only: these numbers describe the processing, not what anyone hears.
static class Fixes
{
    const int Rate = 48000, Block = 480, LookAhead = 96;

    public enum Limit { Engine, OffPeak, LookAhead, Both }
    public enum Centre { Stage, Off, OffWithRoom, ZeroDegrees }

    public static void Run(Engine engine, StateRecord yours, string source, StateRecord? earlier)
    {
        Console.WriteLine("FIXES: candidate fixes prototyped around the real engine, measured like the quality mode. Off is the reference.");
        Console.WriteLine($"Your settings ({source}): {(yours.Renderer == 0 ? "Measured" : "Classic")}, ±{yours.Azimuth:0}°, room {yours.Room:0.##}, flags {yours.Flags}");
        if (earlier is not null) Console.WriteLine($"Earlier settings: {(earlier.Renderer == 0 ? "Measured" : "Classic")}, ±{earlier.Azimuth:0}°, room {earlier.Room:0.##}, flags {earlier.Flags}");

        // Replay check: the engine's limiter replayed on 2 x render(x/2) must give the engine's own output.
        {
            var music = Signals.Music(24.0, out _);
            var loud = Signals.Master(music, 2.8, 0.977);
            foreach (var (name, x) in new[] { ("test music", music), ("loud master", loud) })
            {
                var real = engine.Render(yours, x);
                var replay = Make(engine, yours, Centre.Stage, Limit.Engine)(x);
                Console.WriteLine($"Replay check ({name}): max |replay - engine| = {Analysis.MaxDiff(real, replay):E1}");
            }
        }

        var procs = new List<Quality.Proc>
        {
            new("Off", x => engine.Render(yours with { Mode = 0 }, x)),
            new("your settings (engine)", x => engine.Render(yours, x)),
            new("  limiter: Off's peak", Make(engine, yours, Centre.Stage, Limit.OffPeak)),
            new("  limiter: look-ahead", Make(engine, yours, Centre.Stage, Limit.LookAhead)),
            new("  limiter: both", Make(engine, yours, Centre.Stage, Limit.Both)),
            new("  centre as Off", Make(engine, yours, Centre.Off, Limit.Engine)),
            new("  centre as Off + room", Make(engine, yours, Centre.OffWithRoom, Limit.Engine)),
            new("  centre+room, limiter both", Make(engine, yours, Centre.OffWithRoom, Limit.Both)),
            new("  same, 10 ms centre detector", Make(engine, yours, Centre.OffWithRoom, Limit.Both, 0.01)),
            new("  same, make-up on whole top", Make(engine, yours, Centre.OffWithRoom, Limit.Both, 0.01, true)),
            new("  same, whole top within 1.5 dB", Make(engine, yours, Centre.OffWithRoom, Limit.Both, 0.01, true, 1.5)),
            new("  room 0.5 (a setting)", x => engine.Render(yours with { Room = Math.Min(yours.Room, 0.5f) }, x)),
        };
        if (earlier is not null)
        {
            procs.Add(new("earlier settings (engine)", x => engine.Render(earlier, x)));
            procs.Add(new("  centre from 0°", Make(engine, earlier, Centre.ZeroDegrees, Limit.Engine)));
            procs.Add(new("  centre+room, limiter both", Make(engine, earlier, Centre.OffWithRoom, Limit.Both)));
            procs.Add(new("  same, 10 ms, whole top", Make(engine, earlier, Centre.OffWithRoom, Limit.Both, 0.01, true)));
            procs.Add(new("  same, whole top within 1.5 dB", Make(engine, earlier, Centre.OffWithRoom, Limit.Both, 0.01, true, 1.5)));
        }
        // PUNCHLAB_ONLY="a,b": measure only the variants whose names contain one of these (Off and your
        // settings always), to rerun one new variant without the whole list.
        var only = Environment.GetEnvironmentVariable("PUNCHLAB_ONLY");
        if (!string.IsNullOrWhiteSpace(only))
        {
            var keys = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            procs = procs.Where((p, i) => i < 2 || keys.Any(k => p.Name.Contains(k))).ToList();
        }
        Quality.Measure(procs);
    }

    public static Func<float[][], float[][]> Make(Engine engine, StateRecord s, Centre centre, Limit limit,
        double similaritySeconds = 0.03, bool wholeBand = false, double wholeBoundDb = 0) => x =>
    {
        float[][] pre = centre == Centre.Stage
            ? engine.Render(s, Scale(x, 0.5f)).Select(ch => ch.Select(v => v * 2f).ToArray()).ToArray()
            : KeepCentre(engine, s, x, centre, similaritySeconds, wholeBand, wholeBoundDb);
        return Limiter(pre, x, limit);
    };

    static float[][] Scale(float[][] x, float g) => x.Select(ch => ch.Select(v => v * g).ToArray()).ToArray();

    sealed class Lr4
    {
        readonly Biquad a, b;
        public Lr4(string kind, double f) { a = Biquad.Make(kind, f, Math.Sqrt(0.5)); b = Biquad.Make(kind, f, Math.Sqrt(0.5)); }
        public double Run(double v) => b.Run(a.Run(v));
    }

    sealed class KWeight
    {
        readonly Biquad shelf = Biquad.Raw(1.53512485958697, -2.69169618940638, 1.19839281085285, -1.69065929318241, 0.73248077421585);
        readonly Biquad hp = Biquad.Raw(1.0, -2.0, 1.0, -1.99004745483398, 0.99007225036621);
        public double Run(double v) => hp.Run(shelf.Run(v));
    }

    // wholeBand: g is chosen so that the whole output above the split, centre + g x stage, has the input's
    // K-weighted loudness there (the run of 2026-12-08 showed that matching only the staged part left the
    // 0.5-4 kHz band 0.8 dB below Off on the test music). The centre and the stage of the rest are not
    // independent, so E(c + gS) = Ec + 2g Ecs + g^2 Es, and g is the positive root of E(c + gS) = Ex.
    static float[][] KeepCentre(Engine engine, StateRecord s, float[][] x, Centre mode, double similaritySeconds, bool wholeBand, double wholeBoundDb)
    {
        int n = x[0].Length;
        const double split = 250;
        double[] edges = { 1000, 4000 };
        double alpha = 1 - Math.Exp(-1 / (similaritySeconds * Rate));

        // 1. The shared part of each band above the split.
        var centre = new float[n];
        var low = new[] { new Lr4("lp", split), new Lr4("lp", split) };
        var bandLow = new[] { new[] { new Lr4("lp", edges[0]), new Lr4("lp", edges[1]) }, new[] { new Lr4("lp", edges[0]), new Lr4("lp", edges[1]) } };
        var pl = new double[3]; var pr = new double[3]; var px = new double[3];
        var band = new double[2, 3];
        for (int i = 0; i < n; i++)
        {
            for (int c = 0; c < 2; c++)
            {
                double v = x[c][i];
                double rest = v - low[c].Run(v);          // above the split, complementary
                double b1 = bandLow[c][0].Run(rest);       // 250 Hz-1 kHz
                double r2 = rest - b1;
                double b2 = bandLow[c][1].Run(r2);         // 1-4 kHz
                band[c, 0] = b1; band[c, 1] = b2; band[c, 2] = r2 - b2;
            }
            double sum = 0;
            for (int b = 0; b < 3; b++)
            {
                double l = band[0, b], r = band[1, b];
                pl[b] += alpha * (l * l - pl[b]);
                pr[b] += alpha * (r * r - pr[b]);
                px[b] += alpha * (l * r - px[b]);
                double total = pl[b] + pr[b];
                double sim = total > 1e-20 ? Math.Clamp(2 * px[b] / total, 0, 1) : 0;
                sum += sim * sim * 0.5 * (l + r);
            }
            centre[i] = (float)sum;
        }
        var pair = new[] { new float[n], new float[n] };
        for (int i = 0; i < n; i++) { pair[0][i] = x[0][i] - centre[i]; pair[1][i] = x[1][i] - centre[i]; }

        // 2. The stage of the rest, without make-up, keep-bass, voice focus or centred bass (replayed here).
        var stageState = s with { Flags = s.Flags & 8u, Crossover = 0f };
        var stage = engine.Render(stageState, pair);
        float[][]? zero = null;
        var cc = new[] { centre, centre };
        if (mode == Centre.OffWithRoom)
        {
            var wet = engine.Render(stageState, cc);
            var dry = engine.Render(stageState with { Room = 0f }, cc);
            for (int c = 0; c < 2; c++) for (int i = 0; i < n; i++) stage[c][i] += wet[c][i] - dry[c][i];
        }
        if (mode == Centre.ZeroDegrees) zero = engine.Render(stageState with { Azimuth = 0f }, cc);

        // 3. LP(x) + centre + g x HP(stage), g replayed as the engine computes its make-up.
        var y = new[] { new float[n], new float[n] };
        var lpx = new[] { new Lr4("lp", split), new Lr4("lp", split) };
        var hps = new[] { new Lr4("hp", split), new Lr4("hp", split) };
        var hpp = new[] { new Lr4("hp", split), new Lr4("hp", split) };
        var hpz = new[] { new Lr4("hp", split), new Lr4("hp", split) };
        var kp = new[] { new KWeight(), new KWeight() };
        var ks = new[] { new KWeight(), new KWeight() };
        var kc = new[] { new KWeight(), new KWeight() };
        var kz = new[] { new KWeight(), new KWeight() };
        // The centre is "x minus its LR4 low-pass": below the split it still holds a phase-rotated part
        // of the bass, which cancels against LP(x) when the centre is played as Off. Its make-up against
        // the 0° render (which is high-passed) is therefore measured on its high-passed copy too.
        var hpc = new[] { new Lr4("hp", split), new Lr4("hp", split) };
        var hpcW = new[] { new Lr4("hp", split), new Lr4("hp", split) };
        var hpxW = new[] { new Lr4("hp", split), new Lr4("hp", split) };
        var kcW = new[] { new KWeight(), new KWeight() };
        var kxW = new[] { new KWeight(), new KWeight() };
        double glide = 1 - Math.Exp(-1 / (0.15 * Rate));
        double target = 1, gain = 1, ep = 0, es = 0, seconds = 0;
        double targetZ = 1, gainZ = 1, ec = 0, ez = 0;
        double ex = 0, ecw = 0, ecs = 0;
        for (int start = 0; start + Block <= n; start += Block)
        {
            double bp = 0, bs = 0, bc = 0, bz = 0, bx = 0, bcw = 0, bcs = 0;
            for (int i = start; i < start + Block; i++)
            {
                gain += glide * (target - gain);
                gainZ += glide * (targetZ - gainZ);
                for (int c = 0; c < 2; c++)
                {
                    double l = lpx[c].Run(x[c][i]);
                    double h = hps[c].Run(stage[c][i]);
                    double a = kp[c].Run(hpp[c].Run(pair[c][i])), b = ks[c].Run(h);
                    bp += a * a; bs += b * b;
                    double mid = centre[i];
                    if (zero is not null)
                    {
                        double z = hpz[c].Run(zero[c][i]);
                        double kcv = kc[c].Run(hpc[c].Run(centre[i])), kzv = kz[c].Run(z);
                        bc += kcv * kcv; bz += kzv * kzv;
                        mid = z * gainZ;
                    }
                    if (wholeBand && zero is null)
                    {
                        double cv = kcW[c].Run(hpcW[c].Run(centre[i])), xv = kxW[c].Run(hpxW[c].Run(x[c][i]));
                        bcw += cv * cv; bx += xv * xv; bcs += cv * b;
                    }
                    y[c][i] = (float)(l + mid + h * gain);
                }
            }
            double sec = Block / (double)Rate;
            if (bp / Block > 1e-10 && bs > 0)
            {
                seconds += sec;
                double w = sec / Math.Max(sec, Math.Min(3.0, seconds));
                ep += w * (bp / Block - ep);
                es += w * (bs / Block - es);
                if (ep > 0 && es > 0) target = Math.Clamp(Math.Sqrt(ep / es), 0.5, 4.0);
                if (wholeBand && zero is null)
                {
                    ex += w * (bx / Block - ex);
                    ecw += w * (bcw / Block - ecw);
                    ecs += w * (bcs / Block - ecs);
                    double disc = ecs * ecs - es * (ecw - ex);
                    double rest = target;
                    if (es > 0 && disc >= 0) target = Math.Clamp((-ecs + Math.Sqrt(disc)) / es, 0.5, 4.0);
                    // Unbounded, a purely centred input leaves almost nothing to scale, and g runs to its
                    // clamp, raising the centre's room by up to 12 dB (the run of 2026-12-08). Bounded, g
                    // stays within wholeBoundDb of the staged-part make-up.
                    if (wholeBoundDb > 0)
                    {
                        double bound = Math.Pow(10, wholeBoundDb / 20);
                        target = Math.Clamp(target, rest / bound, rest * bound);
                    }
                }
            }
            if (zero is not null && bc / Block > 1e-10 && bz > 0)
            {
                double w = sec / Math.Max(sec, Math.Min(3.0, Math.Max(seconds, sec)));
                ec += w * (bc / Block - ec);
                ez += w * (bz / Block - ez);
                if (ec > 0 && ez > 0) targetZ = Math.Clamp(Math.Sqrt(ec / ez), 0.5, 4.0);
            }
        }
        return y;
    }

    // Stereo-linked limiter variants on a pre-limiter signal; `input` is Off's output (the input itself).
    static float[][] Limiter(float[][] pre, float[][] input, Limit mode)
    {
        int n = pre[0].Length;
        double release = 1 - Math.Exp(-1 / (0.08 * Rate));
        bool followOff = mode is Limit.OffPeak or Limit.Both;
        bool ahead = mode is Limit.LookAhead or Limit.Both;
        var need = new double[n];
        // Off's recent peak: the input's largest sample over the last 5 ms (and the look-ahead, if any).
        var inPeak = new double[n];
        if (followOff)
        {
            var abs = new double[n];
            for (int i = 0; i < n; i++) abs[i] = Math.Max(Math.Abs(input[0][i]), Math.Abs(input[1][i]));
            int back = Rate / 200, fwd = ahead ? LookAhead : 0;
            var dq = new LinkedList<int>();
            // Sliding maximum over [i - back, i + fwd].
            int next = 0;
            for (int i = 0; i < n; i++)
            {
                while (next < n && next <= i + fwd)
                {
                    while (dq.Count > 0 && abs[dq.Last!.Value] <= abs[next]) dq.RemoveLast();
                    dq.AddLast(next);
                    next++;
                }
                while (dq.First!.Value < i - back) dq.RemoveFirst();
                inPeak[i] = abs[dq.First.Value];
            }
        }
        for (int i = 0; i < n; i++)
        {
            double peak = Math.Max(Math.Abs(pre[0][i]), Math.Abs(pre[1][i]));
            double ceiling = followOff ? Math.Clamp(inPeak[i], 0.966, 0.9988) : 0.966;
            need[i] = peak > ceiling ? ceiling / peak : 1.0;
        }
        var gainAt = new double[n];
        if (!ahead)
        {
            double g = 1;
            for (int i = 0; i < n; i++)
            {
                g = need[i] < g ? need[i] : g + (need[i] - g) * release;
                if (!(g < 0.999999)) g = 1;
                gainAt[i] = g;
            }
        }
        else
        {
            // Hold the smallest need over the next LookAhead samples, then average over LookAhead samples:
            // the gain ramps down over 2 ms and is never above what any sample needs.
            var hold = new double[n];
            var dq = new LinkedList<int>();
            int next = 0;
            for (int i = 0; i < n; i++)
            {
                while (next < n && next <= i + LookAhead)
                {
                    while (dq.Count > 0 && need[dq.Last!.Value] >= need[next]) dq.RemoveLast();
                    dq.AddLast(next);
                    next++;
                }
                while (dq.First!.Value < i) dq.RemoveFirst();
                hold[i] = need[dq.First.Value];
            }
            double acc = 0, g = 1;
            for (int i = 0; i < n; i++)
            {
                acc += hold[i];
                if (i >= LookAhead) acc -= hold[i - LookAhead];
                double avg = i >= LookAhead - 1 ? acc / LookAhead : Math.Min(1.0, acc / (i + 1));
                avg = Math.Min(avg, need[i]);
                g = avg < g ? avg : g + (avg - g) * release;
                if (!(g < 0.999999)) g = 1;
                gainAt[i] = g;
            }
        }
        var y = new[] { new float[n], new float[n] };
        for (int c = 0; c < 2; c++)
            for (int i = 0; i < n; i++) y[c][i] = (float)Math.Clamp(pre[c][i] * gainAt[i], -1.0, 1.0);
        return y;
    }
}
