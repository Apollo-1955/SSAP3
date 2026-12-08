// PunchLab: runs the real SSAP3 Spatial Engine DLL offline (private state file via
// SSAP3_SPATIAL_STATE_PATH, no audio device) on synthetic test music and measures what
// Fixed mode does to punch: low-end level and transients, reverb tail, limiter action,
// tone by band and stereo width, all relative to Off.
//
// Usage: PunchLab <SSAP3Spatializer.dll> <work folder> [tone | proto | adaptive | baseline [state file] | keepbass [state file] | quality [state file] [earlier]]
//   (no mode)  music and drum metrics for Off, Fixed and its variants (flags 14: engine 2.10.0 or later;
//              keep Off's bass, flag 16, is not set, so these are 2.10.0's numbers on either engine)
//   tone       per-octave tone for centred, one-sided and uncorrelated noise
//   baseline   the unprocessed input as the reference: bypass check, then every module alone and
//              removed, with loudness, true peak, crest, tone, transients, correlation, mono fold-down,
//              interaural cues, latency, group delay, THD+N and CPU (Baseline.cs). With a state file,
//              "your settings" are copied from it (read-only); the engine still reads only the private one.
//   proto      the fixed mid low shelf, applied ahead of the engine
//   adaptive   match tone (engine 2.10.0) prototyped ahead of a 2.9.0 render, limiter options replayed,
//              and the quantities the engine's smoke test checks
//   keepbass   keep Off's bass (engine 2.11.0) prototyped on a 2.10.0 render: the input's LR4 low band
//              plus the stage's high band with the engine's make-up replayed, against Off and the stage,
//              for several splits; ends with the quantities the engine's smoke test checks (KeepBass.cs)
//   quality    what the frequency response does not show: band energies and bass-to-vocal balance,
//              harmonic distortion, gain modulation, intermodulation, limiter activity (scale test),
//              fine response ripple, coherence, bass-burst ringing and pre-echo, the room (Quality.cs).
//              quality [state file] [earlier state file]
// The work folder gets a private state file; the live %ProgramData% record is never used.
// See tools/dev/EngineLab/README.md.
using System.Runtime.InteropServices;
using System.Security.Cryptography;

if (args.Length < 2)
{
    Console.WriteLine("Usage: PunchLab <SSAP3Spatializer.dll> <work folder> [tone | proto | adaptive | baseline [state file] | keepbass [state file] | quality [state file] [earlier state file]]");
    return;
}
string dll = args[0];
string work = args[1];
Directory.CreateDirectory(work);
string statePath = Path.Combine(work, "state.bin");
Environment.SetEnvironmentVariable("SSAP3_SPATIAL_STATE_PATH", statePath);
Console.WriteLine($"engine SHA-256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dll)))[..8]}");
var engine = new Engine(dll, statePath);

if (args.Length > 2 && args[2] == "tone")
{
    Tone.Run(engine);
    return;
}
if (args.Length > 2 && (args[2] == "baseline" || args[2] == "response"))
{
    // Optional 4th argument: a state record to copy the stage from (read-only), e.g. the saved one.
    // "response" runs only the response, interaural-cue and impulse sections.
    Baseline.Run(engine, Baseline.Settings(args.Length > 3 ? args[3] : null, out string source), source, args[2] == "response");
    return;
}
if (args.Length > 2 && args[2] == "quality")
{
    // What the frequency response does not show (Quality.cs). Optional: a second state file, measured as "earlier settings".
    var yours = Baseline.Settings(args.Length > 3 ? args[3] : null, out string source);
    StateRecord? earlier = args.Length > 4 && File.Exists(args[4]) ? Baseline.Settings(args[4], out _) : null;
    Quality.Run(engine, yours, source, earlier);
    return;
}
if (args.Length > 2 && args[2] == "fixes")
{
    // Candidate fixes for what the quality mode found, prototyped around the engine (Fixes.cs).
    var yours = Baseline.Settings(args.Length > 3 ? args[3] : null, out string source);
    StateRecord? earlier = args.Length > 4 && File.Exists(args[4]) ? Baseline.Settings(args[4], out _) : null;
    Fixes.Run(engine, yours, source, earlier);
    return;
}
if (args.Length > 2 && args[2] == "keepbass")
{
    // Keep Off's bass, prototyped: the input's own bass below a split, the stage above it (KeepBass.cs).
    KeepBass.Run(engine, Baseline.Settings(args.Length > 3 ? args[3] : null, out string source), source);
    return;
}

var music = Signals.Music(24.0, out var kicks);
if (args.Length > 2 && args[2] == "adaptive")
{
    // Prototype of match tone (engine 2.10.0): the correlation-scaled mid shelf ahead of an engine render
    // without make-up, then the output stage replayed with each limiter option, K-loudness matched to Off.
    double theta = 30 * Math.PI / 180;
    double corner = 455 / (theta + Math.Sin(theta));
    Console.WriteLine($"match tone: -3.01 dB mid low shelf at {corner:0} Hz, Q 0.65, share from a {corner:0} Hz low-pass, 100 ms average");
    var focusOnly = new StateRecord() with { Flags = 4 };
    foreach (var (title, input) in new[] { ("Dynamic mix", music), ("Loud master", Signals.Master(music, 2.8, 0.977)) })
    {
        double offLoud = Analysis.KLoudness(input, 6);
        var refM = Analysis.Measure(input, kicks, 6, null);
        var plain = engine.Render(focusOnly, input);
        var toned = engine.Render(focusOnly, Proto.MatchTone(input, corner, 0.65, 0.1, out double share));
        var fixedShelf = engine.Render(focusOnly, Proto.MidShelf(input, corner, 0.65, -3.0));
        Console.WriteLine();
        Console.WriteLine($"{title}: dB relative to Off after the make-up gain (mean bass share {share:F2})");
        Console.WriteLine($"  {"variant",-40}{"makeup",7}{"peak",7}{"sub",6}{"bass",6}{"lowmid",7}{"mid",6}{"pres",6}{"air",6}{"kick",6}{"click",6}{"punch",7}{"limGR",7}{"busy",6}");
        foreach (var (name, render, ceiling, releaseSeconds) in new[]
        {
            ("2.9.0 (-1 dBFS, 80 ms)", plain, 0.891, 0.08),
            ("fixed shelf (-1 dBFS, 80 ms)", fixedShelf, 0.891, 0.08),
            ("match tone (-1 dBFS, 80 ms)", toned, 0.891, 0.08),
            ("match tone, ceiling -0.5 dBFS", toned, 0.944, 0.08),
            ("match tone, ceiling -0.3 dBFS", toned, 0.966, 0.08),
            ("match tone, -1 dBFS, release 40 ms", toned, 0.891, 0.04),
            ("match tone, -1 dBFS, release 160 ms", toned, 0.891, 0.16),
        })
        {
            double makeup = Math.Pow(10, (offLoud - Analysis.KLoudness(render, 6)) / 20);
            var output = Proto.Limit(render, makeup, ceiling, releaseSeconds, kicks, 6, out double gr, out double busy);
            var m = Analysis.Measure(output, kicks, 6, null);
            Console.WriteLine($"  {name,-40}{20 * Math.Log10(makeup),7:F1}{m.Peak,7:F2}{m.Sub - refM.Sub,6:F1}{m.Bass - refM.Bass,6:F1}{m.LowMid - refM.LowMid,7:F1}{m.Mid - refM.Mid,6:F1}{m.Presence - refM.Presence,6:F1}{m.Air - refM.Air,6:F1}{m.Kick - refM.Kick,6:F1}{m.Click - refM.Click,6:F1}{m.Punch - refM.Punch,7:F1}{gr,7:F1}{busy,5:F0}%");
        }
    }
    Tone.Run(engine, x => Proto.MatchTone(x, corner, 0.65, 0.1, out _));
    SmokeChecks.Run(engine, x => Proto.MatchTone(x, corner, 0.65, 0.1, out _));
    return;
}
if (args.Length > 2 && args[2] == "proto")
{
    // Prototype of a mid-only correction: a -3 dB low shelf on (L+R)/2, corner 455 / (theta + sin theta),
    // applied ahead of the engine. Outputs are K-loudness-normalised to Off, as the make-up gain does.
    double theta = 30 * Math.PI / 180;
    double corner = 455 / (theta + Math.Sin(theta));
    Console.WriteLine($"mid shelf -3 dB at {corner:0} Hz, Q 0.65");
    var proto = new StateRecord() with { Flags = 6 }; // engine 2.9.0's flags
    foreach (var (title, input) in new[] { ("Dynamic mix", music), ("Loud master", Signals.Master(music, 2.8, 0.977)) })
    {
        double offLoud = Analysis.KLoudness(input, 6);
        var refM = Analysis.Measure(input, kicks, 6, null);
        Console.WriteLine();
        Console.WriteLine($"{title}: dB relative to Off, after matching K-loudness");
        Console.WriteLine($"  {"variant",-30}{"peak",7}{"sub",6}{"bass",6}{"lowmid",7}{"mid",6}{"pres",6}{"air",6}{"kick",6}{"click",6}{"punch",7}");
        foreach (var (name, state, shelf) in new[]
        {
            ("Fixed now", proto, false),
            ("Fixed + mid shelf", proto, true),
            ("Fixed + mid shelf, focus off", proto with { Flags = 2 }, true),
            ("Fixed + mid shelf, room 0", proto with { Room = 0f }, true),
        })
        {
            var fed = shelf ? Proto.MidShelf(input, corner, 0.65, -3.0) : input;
            var output = Proto.MatchLoudness(engine.Render(state, fed), offLoud, 6);
            var m = Analysis.Measure(output, kicks, 6, null);
            Console.WriteLine($"  {name,-30}{m.Peak,7:F2}{m.Sub - refM.Sub,6:F1}{m.Bass - refM.Bass,6:F1}{m.LowMid - refM.LowMid,7:F1}{m.Mid - refM.Mid,6:F1}{m.Presence - refM.Presence,6:F1}{m.Air - refM.Air,6:F1}{m.Kick - refM.Kick,6:F1}{m.Click - refM.Click,6:F1}{m.Punch - refM.Punch,7:F1}");
        }
    }
    Tone.Run(engine, x => Proto.MidShelf(x, corner, 0.65, -3.0));
    return;
}
var loud = Signals.Master(music, 2.8, 0.977);
var drums = Signals.Drums(12.0, out var drumKicks, out var snares);

var app = new StateRecord(); // the app's default stage: Measured, +-30, 1 m, 0, room 1, bass 120, flags 14
var variants = new List<(string Name, StateRecord State)>
{
    ("Off", app with { Mode = 0 }),
    ("Fixed (your settings)", app),
    ("  room 0", app with { Room = 0f }),
    ("  room 0.3", app with { Room = 0.3f }),
    ("  match loudness off", app with { Flags = app.Flags & ~2u }),
    ("  voice focus off", app with { Flags = app.Flags & ~4u }),
    ("  match tone off (=2.9.0)", app with { Flags = app.Flags & ~8u }),
    ("  all off (=2.8.0)", app with { Flags = 0 }),
    ("  bass not centred", app with { Crossover = 0f }),
    ("Original (upstream)", app with { Renderer = 1, Azimuth = 38f, Crossover = 0f, Flags = 0 }),
};

foreach (var (title, input, onsets, from) in new[]
{
    ("Dynamic mix (peaks -0.4 dBFS, no mastering limiter)", music, kicks, 6.0),
    ("Loud master (mastering-limited to -0.2 dBFS)", loud, kicks, 6.0),
})
{
    Console.WriteLine();
    Console.WriteLine(title);
    Console.WriteLine($"  input: K-loudness {Analysis.KLoudness(input, from):F1} dB, peak {Analysis.PeakDb(input, from):F2} dBFS");
    Console.WriteLine("  Values are dB relative to Off unless marked.");
    Console.WriteLine($"  {"variant",-24}{"loud",6}{"peak",7}{"sub",6}{"bass",6}{"lowmid",7}{"mid",6}{"pres",6}{"air",6}{"kick",6}{"click",6}{"punch",7}{"width",7}{"limGR",7}");
    var off = engine.Render(variants[0].State, input);
    Console.WriteLine($"  (Off through the engine vs input: max sample difference {Analysis.MaxDiff(off, input):E1})");
    var reference = Analysis.Measure(off, onsets, from, null);
    Dictionary<string, float[][]> renders = new();
    foreach (var (name, state) in variants)
    {
        renders[name] = name == "Off" ? off : engine.Render(state, input);
    }
    foreach (var (name, state) in variants)
    {
        float[][]? noMakeup = null;
        if ((state.Flags & 2) != 0)
        {
            var twin = variants.FirstOrDefault(v => v.State == (state with { Flags = state.Flags & ~2u }));
            noMakeup = twin.Name is null ? engine.Render(state with { Flags = state.Flags & ~2u }, input) : renders[twin.Name];
        }
        var m = Analysis.Measure(renders[name], onsets, from, noMakeup);
        Console.WriteLine($"  {name,-24}{m.Loud - reference.Loud,6:F1}{m.Peak,7:F2}{m.Sub - reference.Sub,6:F1}{m.Bass - reference.Bass,6:F1}{m.LowMid - reference.LowMid,7:F1}{m.Mid - reference.Mid,6:F1}{m.Presence - reference.Presence,6:F1}{m.Air - reference.Air,6:F1}{m.Kick - reference.Kick,6:F1}{m.Click - reference.Click,6:F1}{m.Punch - reference.Punch,7:F1}{m.Width,7:F2}{(noMakeup is null ? "" : $"{m.LimiterGr,5:F1}/{m.LimiterBusy,2:F0}%"),7}");
    }
}

Console.WriteLine();
Console.WriteLine("Drums alone (kick and snare hits, 1 per second each): direct vs tail");
Console.WriteLine($"  {"variant",-24}{"kick 0-40 ms",14}{"kick tail",11}{"kick D/T",10}{"snare D/T",11}");
var drumOff = engine.Render(variants[0].State, drums);
var drumRef = Analysis.Hits(drumOff, drumKicks, snares, 3.0);
foreach (var (name, state) in variants)
{
    var r = name == "Off" ? drumOff : engine.Render(state, drums);
    var h = Analysis.Hits(r, drumKicks, snares, 3.0);
    Console.WriteLine($"  {name,-24}{h.KickDirect - drumRef.KickDirect,14:F1}{h.KickTail - drumRef.KickTail,11:F1}{h.KickRatio,10:F1}{h.SnareRatio,11:F1}");
}
Console.WriteLine("  (D/T = energy in the first 40 ms over the energy 40-500 ms after the hit, dB; higher = drier, tighter)");

record StateRecord
{
    public int Mode { get; init; } = 1;
    public int Renderer { get; init; } = 0;
    public float Azimuth { get; init; } = 30f;
    public float Distance { get; init; } = 1f;
    public float Elevation { get; init; } = 0f;
    public float Room { get; init; } = 1f;
    public float Intensity { get; init; } = 1f;
    public float Crossover { get; init; } = 120f;
    // 2: match loudness, 4: voice focus (engine 2.9.0), 8: match tone (2.10.0). An engine older than a
    // flag rejects the whole record and plays Off, so measure 2.9.0 with flags 6 or less.
    public uint Flags { get; init; } = 14;

    public byte[] ToBytes()
    {
        var b = new byte[4096];
        void U32(int o, uint v) => BitConverter.TryWriteBytes(b.AsSpan(o), v);
        void I32(int o, int v) => BitConverter.TryWriteBytes(b.AsSpan(o), v);
        void F32(int o, float v) => BitConverter.TryWriteBytes(b.AsSpan(o), v);
        U32(0, 0x50483353u);
        U32(4, 2u);
        I32(8, 2); // even sequence: a complete record
        I32(12, Mode);
        I32(16, 0);
        I32(20, Renderer);
        F32(24, 1f);
        F32(52, Crossover);
        BitConverter.TryWriteBytes(b.AsSpan(56), (ulong)Environment.TickCount64);
        F32(64, Azimuth);
        F32(68, Distance);
        F32(72, Room);
        F32(76, Intensity);
        F32(80, Elevation);
        U32(84, Flags);
        return b;
    }
}

unsafe sealed class Engine
{
    const int Rate = 48000;
    const int Block = 480;
    readonly delegate* unmanaged<nint, nint> entry;
    readonly string statePath;

    public Engine(string path, string statePath)
    {
        this.statePath = statePath;
        var library = NativeLibrary.Load(path);
        entry = (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(library, "VSTPluginMain");
    }

    [UnmanagedCallersOnly]
    static nint AudioMaster(nint effect, int opcode, int index, nint value, nint ptr, float opt) => opcode == 1 ? 2400 : 0;

    public float[][] Render(StateRecord state, float[][] input)
    {
        using (var file = new FileStream(statePath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite))
        {
            file.Write(state.ToBytes());
        }
        delegate* unmanaged<nint, int, int, nint, nint, float, nint> master = &AudioMaster;
        nint effect = entry((nint)master);
        if (effect == 0 || *(int*)effect != 0x56737450) throw new InvalidOperationException("bad effect");
        var dispatcher = (delegate* unmanaged<nint, int, int, nint, nint, float, nint>)(*(nint*)(effect + 8));
        var process = (delegate* unmanaged<nint, float**, float**, int, void>)(*(nint*)(effect + 120));
        dispatcher(effect, 0, 0, 0, 0, 0f);
        dispatcher(effect, 10, 0, 0, 0, Rate);
        dispatcher(effect, 11, 0, 4096, 0, 0f);
        dispatcher(effect, 12, 0, 1, 0, 0f);
        dispatcher(effect, 71, 0, 0, 0, 0f);
        int n = input[0].Length;
        var output = new[] { new float[n], new float[n] };
        fixed (float* il = input[0], ir = input[1], ol = output[0], orr = output[1])
        {
            float** ins = stackalloc float*[2];
            float** outs = stackalloc float*[2];
            for (int offset = 0; offset + Block <= n; offset += Block)
            {
                ins[0] = il + offset; ins[1] = ir + offset;
                outs[0] = ol + offset; outs[1] = orr + offset;
                process(effect, ins, outs, Block);
            }
        }
        dispatcher(effect, 72, 0, 0, 0, 0f);
        dispatcher(effect, 12, 0, 0, 0, 0f);
        dispatcher(effect, 1, 0, 0, 0, 0f);
        return output;
    }
}

sealed class Biquad
{
    double b0, b1, b2, a1, a2, z1, z2;
    public static Biquad Make(string kind, double f, double q, double rate = 48000)
    {
        double w = 2 * Math.PI * f / rate, c = Math.Cos(w), alpha = Math.Sin(w) / (2 * q);
        double b0, b1, b2, a0 = 1 + alpha, a1 = -2 * c, a2 = 1 - alpha;
        switch (kind)
        {
            case "lp": b0 = (1 - c) / 2; b1 = 1 - c; b2 = (1 - c) / 2; break;
            case "hp": b0 = (1 + c) / 2; b1 = -(1 + c); b2 = (1 + c) / 2; break;
            default: b0 = alpha; b1 = 0; b2 = -alpha; break; // band-pass, 0 dB peak
        }
        return new Biquad { b0 = b0 / a0, b1 = b1 / a0, b2 = b2 / a0, a1 = a1 / a0, a2 = a2 / a0 };
    }
    public static Biquad Raw(double b0, double b1, double b2, double a1, double a2) => new() { b0 = b0, b1 = b1, b2 = b2, a1 = a1, a2 = a2 };
    public double Run(double x)
    {
        double y = b0 * x + z1;
        z1 = b1 * x - a1 * y + z2;
        z2 = b2 * x - a2 * y;
        return y;
    }
}

static class Signals
{
    const int Rate = 48000;

    static void Add(float[] target, int start, Func<double, double?> voice)
    {
        for (int i = start; i < target.Length; i++)
        {
            var v = voice((i - start) / (double)Rate);
            if (v is null) break;
            target[i] += (float)v.Value;
        }
    }

    static Func<double, double?> Kick(Random rng)
    {
        double phase = 0;
        var hp = Biquad.Make("hp", 2000, 0.707);
        return t =>
        {
            if (t > 0.45) return null;
            double f = 45 + 80 * Math.Exp(-t / 0.025);
            phase += 2 * Math.PI * f / Rate;
            double amp = Math.Exp(-t / 0.16) * Math.Min(1, t / 0.0005);
            double click = hp.Run(rng.NextDouble() * 2 - 1) * 0.3 * Math.Exp(-t / 0.003);
            return 0.95 * amp * Math.Sin(phase) + click;
        };
    }

    static Func<double, double?> Snare(Random rng)
    {
        var hp = Biquad.Make("hp", 1500, 0.707);
        var lp = Biquad.Make("lp", 6000, 0.707);
        return t => t > 0.35 ? null :
            0.35 * Math.Sin(2 * Math.PI * 185 * t) * Math.Exp(-t / 0.06) +
            0.45 * lp.Run(hp.Run(rng.NextDouble() * 2 - 1)) * Math.Exp(-t / 0.08);
    }

    public static float[][] Music(double seconds, out List<int> kicks)
    {
        int n = (int)(seconds * Rate);
        var l = new float[n];
        var r = new float[n];
        var rng = new Random(1234);
        kicks = new List<int>();
        double beat = 0.5;
        double[] bassNotes = { 41.2, 41.2, 49.0, 55.0 };
        for (int b = 0; b * beat < seconds - 0.5; b++)
        {
            int s = (int)(b * beat * Rate);
            kicks.Add(s);
            var kick = Kick(rng);
            Add(l, s, t => { var v = kick(t); if (v is null) return null; r[Math.Min(n - 1, s + (int)Math.Round(t * Rate))] += (float)v.Value; return v; });
            if (b % 2 == 1)
            {
                var snare = Snare(rng);
                Add(l, s, t => { var v = snare(t); if (v is null) return null; r[Math.Min(n - 1, s + (int)Math.Round(t * Rate))] += (float)v.Value; return v; });
            }
            // Hi-hat on the off-beat, panned right.
            int h = (int)((b * beat + 0.25) * Rate);
            var hp = Biquad.Make("hp", 7000, 0.707);
            for (int i = 0; i < 0.1 * Rate && h + i < n; i++)
            {
                double v = hp.Run(rng.NextDouble() * 2 - 1) * 0.12 * Math.Exp(-i / (0.025 * Rate));
                l[h + i] += (float)(0.45 * v);
                r[h + i] += (float)v;
            }
            // Bass on the off-beat, centred.
            double f = bassNotes[b % 4];
            for (int i = 0; i < 0.22 * Rate && h + i < n; i++)
            {
                double t = i / (double)Rate;
                double env = Math.Min(1, t / 0.004) * Math.Exp(-t / 0.3) * Math.Min(1, (0.22 - t) / 0.015);
                double v = 0.4 * env * (Math.Sin(2 * Math.PI * f * t) + 0.25 * Math.Sin(4 * Math.PI * f * t) + 0.1 * Math.Sin(6 * Math.PI * f * t));
                l[h + i] += (float)v;
                r[h + i] += (float)v;
            }
        }
        // Vocal, centred: a sung vowel with vibrato, one note per second.
        double[] notes = { 220, 246.9, 261.6, 196.0 };
        double vphase = 0;
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)Rate;
            int note = (int)t;
            double inNote = t - note;
            double env = inNote < 0.05 || inNote > 0.9 ? 0 : Math.Min(1, Math.Min((inNote - 0.05) / 0.04, (0.9 - inNote) / 0.04));
            double f0 = notes[note % 4] * (1 + 0.01 * Math.Sin(2 * Math.PI * 5.5 * t));
            vphase += 2 * Math.PI * f0 / Rate;
            if (env <= 0) continue;
            double v = 0;
            for (int k = 1; k <= 30 && k * f0 < 8000; k++)
            {
                double fk = k * f0;
                double formant = 0.2 + Math.Exp(-Math.Pow((fk - 700) / 150, 2)) + 0.8 * Math.Exp(-Math.Pow((fk - 1200) / 180, 2)) + 0.5 * Math.Exp(-Math.Pow((fk - 2700) / 300, 2));
                v += formant / Math.Pow(k, 0.7) * Math.Sin(k * vphase);
            }
            l[i] += (float)(0.06 * env * v);
            r[i] += (float)(0.06 * env * v);
        }
        // Arpeggio hard left, pad wide (independent noise per side).
        double[] arp = { 329.6, 392.0, 493.9, 392.0 };
        var padL = Biquad.Make("lp", 1500, 0.707);
        var padR = Biquad.Make("lp", 1500, 0.707);
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)Rate;
            int step = (int)(t / 0.125);
            double tt = t - step * 0.125;
            double f = arp[step % 4];
            double sq = 0;
            for (int k = 1; k <= 9; k += 2) sq += Math.Sin(2 * Math.PI * k * f * tt) / k;
            l[i] += (float)(0.06 * Math.Exp(-tt / 0.06) * sq);
            l[i] += (float)(0.05 * padL.Run(rng.NextDouble() * 2 - 1));
            r[i] += (float)(0.05 * padR.Run(rng.NextDouble() * 2 - 1));
        }
        Normalize(l, r, 0.95);
        return new[] { l, r };
    }

    public static float[][] Drums(double seconds, out List<int> kicks, out List<int> snares)
    {
        int n = (int)(seconds * Rate);
        var l = new float[n];
        var r = new float[n];
        var rng = new Random(99);
        kicks = new List<int>();
        snares = new List<int>();
        for (int k = 0; k + 1 < seconds; k++)
        {
            int s = (int)((k + 0.1) * Rate);
            kicks.Add(s);
            var kick = Kick(rng);
            Add(l, s, t => { var v = kick(t); if (v is null) return null; r[s + (int)Math.Round(t * Rate)] += (float)v.Value; return v; });
            int sn = (int)((k + 0.6) * Rate);
            snares.Add(sn);
            var snare = Snare(rng);
            Add(l, sn, t => { var v = snare(t); if (v is null) return null; r[sn + (int)Math.Round(t * Rate)] += (float)v.Value; return v; });
        }
        Normalize(l, r, 0.9);
        return new[] { l, r };
    }

    static void Normalize(float[] l, float[] r, double peak)
    {
        double max = 0;
        for (int i = 0; i < l.Length; i++) max = Math.Max(max, Math.Max(Math.Abs(l[i]), Math.Abs(r[i])));
        float g = (float)(peak / max);
        for (int i = 0; i < l.Length; i++) { l[i] *= g; r[i] *= g; }
    }

    // A loud modern master: gain, then a 5 ms look-ahead brick-wall limiter with 50 ms release.
    public static float[][] Master(float[][] x, double drive, double ceiling)
    {
        int n = x[0].Length;
        int la = (int)(0.005 * Rate);
        var need = new double[n];
        for (int i = 0; i < n; i++)
        {
            double p = drive * Math.Max(Math.Abs(x[0][i]), Math.Abs(x[1][i]));
            need[i] = p > ceiling ? ceiling / p : 1.0;
        }
        var mins = new double[n];
        for (int i = 0; i < n; i++)
        {
            double m = 1;
            for (int j = i; j < Math.Min(n, i + 2 * la + 1); j++) m = Math.Min(m, need[j]);
            mins[i] = m;
        }
        var g = new double[n];
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            sum += mins[i];
            if (i - la - 1 >= 0) sum -= mins[i - la - 1];
            g[i] = sum / Math.Min(i + 1, la + 1);
        }
        double rel = 1 - Math.Exp(-1 / (0.05 * Rate));
        double state = 1;
        var l = new float[n];
        var r = new float[n];
        for (int i = 0; i < n; i++)
        {
            state = Math.Min(g[i], state + (1 - state) * rel);
            double gain = Math.Min(state, need[i]);
            l[i] = (float)(drive * x[0][i] * gain);
            r[i] = (float)(drive * x[1][i] * gain);
        }
        return new[] { l, r };
    }
}

static class Tone
{
    const int Rate = 48000;
    static readonly double[] Centres = { 31.5, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 12500 };

    static float[][] Noise(string kind, double seconds, int seed)
    {
        int n = (int)(seconds * Rate);
        var rng = new Random(seed);
        var l = new float[n];
        var r = new float[n];
        for (int i = 0; i < n; i++)
        {
            float a = (float)(0.25 * (rng.NextDouble() * 2 - 1));
            float b = (float)(0.25 * (rng.NextDouble() * 2 - 1));
            (l[i], r[i]) = kind switch { "mono" => (a, a), "left" => (a, 0f), _ => (a, b) };
        }
        return new[] { l, r };
    }

    // Energy over both channels in an octave band (4th-order edges), from `from` seconds.
    static double BandDb(float[][] x, double centre, double from)
    {
        double lo = centre / Math.Sqrt(2), hi = Math.Min(centre * Math.Sqrt(2), 20000);
        double e = 0;
        int start = (int)(from * Rate);
        for (int c = 0; c < 2; c++)
        {
            var f = new[] { Biquad.Make("hp", lo, 0.5412), Biquad.Make("hp", lo, 1.3066), Biquad.Make("lp", hi, 0.5412), Biquad.Make("lp", hi, 1.3066) };
            for (int i = 0; i < x[c].Length; i++)
            {
                double v = x[c][i];
                foreach (var q in f) v = q.Run(v);
                if (i >= start) e += v * v;
            }
        }
        return 10 * Math.Log10(e + 1e-30);
    }

    public static void Run(Engine engine, Func<float[][], float[][]>? pre = null)
    {
        var app = new StateRecord();
        var variants = new (string Name, StateRecord State)[]
        {
            ("Fixed (your settings)", app),
            ("  no make-up, no focus", app with { Flags = 0 }),
            ("  no make-up, no focus, room 0", app with { Flags = 0, Room = 0f }),
        };
        if (pre is not null)
        {
            variants = new (string Name, StateRecord State)[]
            {
                ("no make-up, no focus", app with { Flags = 0 }),
                ("no make-up, focus on", app with { Flags = 4 }),
            };
        }
        foreach (var kind in new[] { "mono", "left", "uncorrelated" })
        {
            var input = Noise(kind, 10, 7);
            var inBands = Centres.Select(c => BandDb(input, c, 4)).ToArray();
            Console.WriteLine();
            Console.WriteLine($"{kind} noise: output minus input, per octave band (dB, both ears summed)");
            Console.WriteLine($"  {"variant",-32}" + string.Concat(Centres.Select(c => $"{(c >= 1000 ? $"{c / 1000:0.#}k" : $"{c:0.#}"),7}")));
            foreach (var (name, state) in variants)
            {
                foreach (var withPre in pre is null ? new[] { false } : new[] { false, true })
                {
                    var output = engine.Render(state, withPre ? pre!(input) : input);
                    var bands = Centres.Select((c, i) => BandDb(output, c, 4) - inBands[i]).ToArray();
                    Console.WriteLine($"  {(withPre ? name + " + shelf" : name),-32}" + string.Concat(bands.Select(b => $"{b,7:F1}")));
                }
            }
        }
    }
}

static class Proto
{
    public static float[][] MidShelf(float[][] x, double f0, double q, double gainDb)
    {
        double a = Math.Pow(10, gainDb / 40), w0 = 2 * Math.PI * f0 / 48000, cos = Math.Cos(w0), alpha = Math.Sin(w0) / (2 * q), root = 2 * Math.Sqrt(a) * alpha;
        double a0 = (a + 1) + (a - 1) * cos + root;
        var shelf = Biquad.Raw(a * ((a + 1) - (a - 1) * cos + root) / a0, 2 * a * ((a - 1) - (a + 1) * cos) / a0, a * ((a + 1) - (a - 1) * cos - root) / a0,
            -2 * ((a - 1) + (a + 1) * cos) / a0, ((a + 1) + (a - 1) * cos - root) / a0);
        int n = x[0].Length;
        var l = new float[n];
        var r = new float[n];
        for (int i = 0; i < n; i++)
        {
            double mid = 0.5 * (x[0][i] + x[1][i]), side = 0.5 * (x[0][i] - x[1][i]);
            double m2 = shelf.Run(mid);
            l[i] = (float)(m2 + side);
            r[i] = (float)(m2 - side);
        }
        return new[] { l, r };
    }

    public static float[][] MatchLoudness(float[][] x, double target, double from)
    {
        float g = (float)Math.Pow(10, (target - Analysis.KLoudness(x, from)) / 20);
        return x.Select(ch => ch.Select(v => v * g).ToArray()).ToArray();
    }

    public static Biquad LowShelf(double f0, double q, double gainDb)
    {
        double a = Math.Pow(10, gainDb / 40), w0 = 2 * Math.PI * f0 / 48000, cos = Math.Cos(w0), alpha = Math.Sin(w0) / (2 * q), root = 2 * Math.Sqrt(a) * alpha;
        double a0 = (a + 1) + (a - 1) * cos + root;
        return Biquad.Raw(a * ((a + 1) - (a - 1) * cos + root) / a0, 2 * a * ((a - 1) - (a + 1) * cos) / a0, a * ((a + 1) - (a - 1) * cos - root) / a0,
            -2 * ((a - 1) + (a + 1) * cos) / a0, ((a + 1) + (a - 1) * cos - root) / a0);
    }

    // The match-tone correction as engine 2.10.0 is meant to do it: the share of the bass that both channels carry,
    // s = 2<LR> / (<LL> + <RR>) of the low-passed input over `seconds`, sets how much of a -3.01 dB mid low shelf
    // is applied, so the low-frequency mid gain is 1 / sqrt(1 + s): -3 dB for centred bass, 0 dB for one-sided or
    // uncorrelated bass. Only the mid changes; both channels get the same correction.
    public static float[][] MatchTone(float[][] x, double f0, double q, double seconds, out double meanShare)
    {
        var shelf = LowShelf(f0, q, -20 * Math.Log10(Math.Sqrt(2)));
        var lowLeft = Biquad.Make("lp", f0, 0.7071);
        var lowRight = Biquad.Make("lp", f0, 0.7071);
        double k = 1 - Math.Exp(-1 / (seconds * 48000)), ll = 0, rr = 0, lr = 0, full = 1 - 1 / Math.Sqrt(2), shareSum = 0;
        int n = x[0].Length;
        var l = new float[n];
        var r = new float[n];
        for (int i = 0; i < n; i++)
        {
            double a = lowLeft.Run(x[0][i]), b = lowRight.Run(x[1][i]);
            ll += k * (a * a - ll);
            rr += k * (b * b - rr);
            lr += k * (a * b - lr);
            double total = ll + rr;
            double s = total > 1e-20 ? Math.Clamp(2 * lr / total, 0, 1) : 0;
            shareSum += s;
            double amount = (1 - 1 / Math.Sqrt(1 + s)) / full;
            double mid = 0.5 * ((double)x[0][i] + x[1][i]);
            float cut = (float)(amount * (mid - shelf.Run(mid)));
            l[i] = x[0][i] - cut;
            r[i] = x[1][i] - cut;
        }
        meanShare = shareSum / n;
        return new[] { l, r };
    }

    // The engine's output stage after the render: make-up gain, then a stereo-linked peak limiter with instant
    // attack and exponential release (engine 2.9.0: ceiling 0.891, release 80 ms). Returns the mean gain
    // reduction at the kicks (dB, first 60 ms) and the share of 5 ms windows the limiter is working in.
    public static float[][] Limit(float[][] x, double makeup, double ceiling, double releaseSeconds, List<int> kicks, double from, out double kickGr, out double busy)
    {
        int n = x[0].Length;
        var l = new float[n];
        var r = new float[n];
        var gains = new double[n];
        double release = 1 - Math.Exp(-1 / (releaseSeconds * 48000)), g = 1;
        for (int i = 0; i < n; i++)
        {
            double ol = x[0][i] * makeup, or = x[1][i] * makeup;
            double peak = Math.Max(Math.Abs(ol), Math.Abs(or));
            double limit = peak > ceiling ? ceiling / peak : 1;
            g = limit < g ? limit : g + (limit - g) * release;
            gains[i] = g;
            l[i] = (float)Math.Clamp(ol * g, -1, 1);
            r[i] = (float)Math.Clamp(or * g, -1, 1);
        }
        int start = (int)(from * 48000);
        var hits = kicks.Where(k => k >= start && k + 48000 / 10 < n).ToList();
        kickGr = hits.Average(k => Enumerable.Range(k, (int)(0.06 * 48000)).Average(i => 20 * Math.Log10(gains[i])));
        int w = 48000 / 200, windows = 0, working = 0;
        for (int s = start; s + w <= n; s += w, windows++)
        {
            double min = 1;
            for (int i = s; i < s + w; i++) min = Math.Min(min, gains[i]);
            if (min < 0.989) working++;
        }
        busy = 100.0 * working / windows;
        return new[] { l, r };
    }
}

// The match-tone measurements of spatializer_smoke.cpp, replayed with the prototype ahead of the engine
// (no voice focus, so it is the same operation), to choose the smoke test's limits before CI.
static class SmokeChecks
{
    const int Rate = 48000;

    static float[][] Impulse(Engine engine, StateRecord state, bool both, Func<float[][], float[][]>? pre)
    {
        int settle = (int)Math.Ceiling(0.4 * Rate / 256) * 256, frames = 480 * 46; // whole 480-frame blocks past settle + 2048
        var input = new[] { new float[frames], new float[frames] };
        input[0][settle] = 0.5f;
        if (both) input[1][settle] = 0.5f;
        var output = engine.Render(state with { Room = 0f }, pre is null ? input : pre(input));
        return output.Select(ch => ch.Skip(settle).Take(2048).Select(v => v * 2f).ToArray()).ToArray();
    }

    static double PowerAt(float[] x, double f)
    {
        double re = 0, im = 0, step = 2 * Math.PI * f / Rate;
        for (int i = 0; i < x.Length; i++) { re += x[i] * Math.Cos(step * i); im -= x[i] * Math.Sin(step * i); }
        return re * re + im * im;
    }

    // As StageTone in the smoke test: 1/3-octave power, relative to the 300 Hz - 3 kHz mean; mean of 40-160 Hz.
    static double BassDb(float[] a, float[]? b)
    {
        var bands = new List<(double C, double P)>();
        for (double c = 31.5; c <= 16500; c *= Math.Pow(2, 1.0 / 3))
        {
            double p = 0; int n = 0;
            for (double f = c * Math.Pow(2, -1.0 / 6); f <= c * Math.Pow(2, 1.0 / 6); f *= Math.Pow(2, 1.0 / 24)) { p += PowerAt(a, f) + (b is null ? 0 : PowerAt(b, f)); n++; }
            bands.Add((c, p / n));
        }
        double reference = bands.Where(x => x.C >= 300 && x.C <= 3000).Average(x => x.P);
        return bands.Where(x => x.C >= 39 && x.C <= 165).Average(x => 10 * Math.Log10(x.P / reference));
    }

    static double SineGainDb(Engine engine, StateRecord state, double f, float left, float right, Func<float[][], float[][]>? pre)
    {
        int frames = 480 * 107; // about the smoke test's 1.07 s, in whole blocks
        var input = new[] { new float[frames], new float[frames] };
        for (int i = 0; i < frames; i++) { double v = Math.Sin(2 * Math.PI * f * i / Rate); input[0][i] = (float)(left * v); input[1][i] = (float)(right * v); }
        var output = engine.Render(state with { Room = 0f }, pre is null ? input : pre(input));
        double Power(float[][] x) => x.Sum(ch => ch.Skip(frames / 2).Sum(v => (double)v * v));
        return 10 * Math.Log10(Power(output) / Power(input));
    }

    // MatchToneCorner of ssap3_spatializer.cpp (engine 2.10.0).
    public static double Corner(double azimuth, double elevation)
    {
        double[] corners = { 1554, 755, 436, 336, 275, 245, 218, 206, 212 };
        double lateral = Math.Asin(Math.Clamp(Math.Sin(Math.Abs(azimuth) * Math.PI / 180) * Math.Cos(elevation * Math.PI / 180), 0, 1)) * 180 / Math.PI;
        double W(double d) => d * Math.PI / 180 + Math.Sin(d * Math.PI / 180);
        if (lateral < 10) return corners[0] * W(10) / W(Math.Max(lateral, 5));
        double position = Math.Min((lateral - 10) / 10, 8);
        int index = Math.Min((int)position, 7);
        return corners[index] * Math.Pow(corners[index + 1] / corners[index], position - index);
    }

    public static void Run(Engine engine, Func<float[][], float[][]> pre)
    {
        Console.WriteLine();
        Console.WriteLine("Centred - left-only sine power gain (dB), without / with match tone, by stage:");
        foreach (var (az, el) in new[] { (30f, 0f), (60f, 20f), (10f, -30f), (90f, 0f), (20f, 10f) })
        {
            double corner = Corner(az, el);
            var st = new StateRecord() with { Crossover = 0f, Flags = 0, Azimuth = az, Elevation = el };
            Func<float[][], float[][]> tone = x => Proto.MatchTone(x, corner, 0.65, 0.1, out _);
            var line = $"  az {az,2} el {el,3}: corner {corner,5:0} Hz";
            foreach (var f in new[] { 60.0, 0.7 * corner, corner, 3000.0 })
            {
                double a = SineGainDb(engine, st, f, 0.2f, 0.2f, null) - SineGainDb(engine, st, f, 0.2f, 0f, null);
                double b = SineGainDb(engine, st, f, 0.2f, 0.2f, tone) - SineGainDb(engine, st, f, 0.2f, 0f, tone);
                line += $" | {f,5:0} Hz {a,5:F2} / {b,5:F2}";
            }
            Console.WriteLine(line);
        }
        var plain = new StateRecord() with { Crossover = 0f, Flags = 0 };
        Console.WriteLine();
        Console.WriteLine("Smoke-test quantities (room 0, bass not centred, no flags), without / with match tone:");
        var leftImpulse = Impulse(engine, plain, false, null);
        // Right-channel impulse: swap the input channels.
        var rightImpulse = Impulse(engine, plain, true, x => new[] { new float[x[0].Length], x[1] });
        double stage = BassDb(leftImpulse[0], rightImpulse[0]);
        var monoOff = Impulse(engine, plain, true, null);
        var monoOn = Impulse(engine, plain, true, pre);
        Console.WriteLine($"  uncorrelated stage bassDb {stage:F2}; centred bassDb {BassDb(monoOff[0], null):F2} / {BassDb(monoOn[0], null):F2}");
        foreach (var f in new[] { 40.0, 60.0, 120.0, 3000.0 })
        {
            double monoA = SineGainDb(engine, plain, f, 0.2f, 0.2f, null), monoB = SineGainDb(engine, plain, f, 0.2f, 0.2f, pre);
            double leftA = SineGainDb(engine, plain, f, 0.2f, 0f, null), leftB = SineGainDb(engine, plain, f, 0.2f, 0f, pre);
            Console.WriteLine($"  {f,5:0} Hz sine, both-ear power gain: centred {monoA:F2} / {monoB:F2}, left only {leftA:F2} / {leftB:F2}; centred - left {monoA - leftA:F2} / {monoB - leftB:F2}");
        }
    }
}

record Metrics(double Loud, double Peak, double Sub, double Bass, double LowMid, double Mid, double Presence, double Air,
    double Kick, double Click, double Punch, double Width, double LimiterGr, double LimiterBusy);

record HitMetrics(double KickDirect, double KickTail, double KickRatio, double SnareRatio);

static class Analysis
{
    const int Rate = 48000;

    public static double KLoudness(float[][] x, double from)
    {
        double sum = 0;
        int start = (int)(from * Rate);
        foreach (var ch in x)
        {
            var shelf = Biquad.Raw(1.53512485958697, -2.69169618940638, 1.19839281085285, -1.69065929318241, 0.73248077421585);
            var hp = Biquad.Raw(1.0, -2.0, 1.0, -1.99004745483398, 0.99007225036621);
            double e = 0;
            for (int i = 0; i < ch.Length; i++)
            {
                double y = hp.Run(shelf.Run(ch[i]));
                if (i >= start) e += y * y;
            }
            sum += e / (ch.Length - start);
        }
        return -0.691 + 10 * Math.Log10(sum);
    }

    public static double PeakDb(float[][] x, double from)
    {
        double max = 0;
        foreach (var ch in x) for (int i = (int)(from * Rate); i < ch.Length; i++) max = Math.Max(max, Math.Abs(ch[i]));
        return 20 * Math.Log10(max);
    }

    public static double MaxDiff(float[][] a, float[][] b)
    {
        double max = 0;
        for (int c = 0; c < 2; c++) for (int i = 0; i < a[c].Length; i++) max = Math.Max(max, Math.Abs(a[c][i] - b[c][i]));
        return max;
    }

    static double[][] Band(float[][] x, double lo, double hi)
    {
        var result = new double[2][];
        for (int c = 0; c < 2; c++)
        {
            var f = new List<Biquad>();
            if (lo > 0) { f.Add(Biquad.Make("hp", lo, 0.5412)); f.Add(Biquad.Make("hp", lo, 1.3066)); }
            if (hi > 0) { f.Add(Biquad.Make("lp", hi, 0.5412)); f.Add(Biquad.Make("lp", hi, 1.3066)); }
            var y = new double[x[c].Length];
            for (int i = 0; i < y.Length; i++)
            {
                double v = x[c][i];
                foreach (var q in f) v = q.Run(v);
                y[i] = v;
            }
            result[c] = y;
        }
        return result;
    }

    static double EnergyDb(double[][] y, int start, int end)
    {
        double e = 0;
        for (int c = 0; c < 2; c++) for (int i = Math.Max(0, start); i < Math.Min(y[c].Length, end); i++) e += y[c][i] * y[c][i];
        return 10 * Math.Log10(e + 1e-30);
    }

    public static Metrics Measure(float[][] x, List<int> kicks, double from, float[][]? noMakeup)
    {
        int start = (int)(from * Rate);
        int n = x[0].Length;
        double BandDb(double lo, double hi) => EnergyDb(Band(x, lo, hi), start, n);

        // Kick: peak of the 30-120 Hz band within 60 ms of each kick; click: 2-8 kHz energy in 15 ms.
        var low = Band(x, 30, 120);
        var click = Band(x, 2000, 8000);
        double kickSum = 0, clickSum = 0;
        int count = 0;
        foreach (int k in kicks.Where(k => k >= start && k + Rate / 10 < n))
        {
            double peak = 0;
            for (int i = k; i < k + (int)(0.06 * Rate); i++) for (int c = 0; c < 2; c++) peak = Math.Max(peak, Math.Abs(low[c][i]));
            kickSum += 20 * Math.Log10(peak);
            clickSum += EnergyDb(click, k, k + (int)(0.015 * Rate));
            count++;
        }

        // Punch: how far the loudest 10 ms moments stand above the average (95th percentile of 10 ms RMS minus overall RMS).
        int w = Rate / 100;
        var rms = new List<double>();
        double total = 0;
        for (int s = start; s + w <= n; s += w)
        {
            double e = 0;
            for (int i = s; i < s + w; i++) { double m = 0.5 * (x[0][i] + x[1][i]); e += m * m; }
            rms.Add(e / w);
            total += e;
        }
        rms.Sort();
        double punch = 10 * Math.Log10(rms[(int)(0.95 * (rms.Count - 1))]) - 10 * Math.Log10(total / (rms.Count * w));

        double lr = 0, ll = 0, rr = 0;
        for (int i = start; i < n; i++) { lr += x[0][i] * x[1][i]; ll += x[0][i] * x[0][i]; rr += x[1][i] * x[1][i]; }

        // Limiter: compare 5 ms window peaks with the same render without make-up. Their ratio is
        // make-up gain x limiter gain; the make-up gain is its 95th percentile (limiter idle).
        double gr = 0, busy = 0;
        if (noMakeup is not null)
        {
            int v = Rate / 200;
            var ratios = new List<double>();
            for (int s = start; s + v <= n; s += v)
            {
                double p1 = 0, p0 = 0;
                for (int i = s; i < s + v; i++)
                {
                    p1 = Math.Max(p1, Math.Max(Math.Abs(x[0][i]), Math.Abs(x[1][i])));
                    p0 = Math.Max(p0, Math.Max(Math.Abs(noMakeup[0][i]), Math.Abs(noMakeup[1][i])));
                }
                if (p0 > 1e-4) ratios.Add(p1 / p0);
            }
            var sorted = ratios.OrderBy(q => q).ToList();
            double makeup = sorted[(int)(0.95 * (sorted.Count - 1))];
            double atKicks = 0;
            int kc = 0;
            foreach (int k in kicks.Where(k => k >= start && k + Rate / 10 < n))
            {
                double p1 = 0, p0 = 0;
                for (int i = k; i < k + (int)(0.06 * Rate); i++)
                {
                    p1 = Math.Max(p1, Math.Max(Math.Abs(x[0][i]), Math.Abs(x[1][i])));
                    p0 = Math.Max(p0, Math.Max(Math.Abs(noMakeup[0][i]), Math.Abs(noMakeup[1][i])));
                }
                atKicks += 20 * Math.Log10(p1 / p0 / makeup);
                kc++;
            }
            gr = atKicks / kc;
            busy = 100.0 * ratios.Count(q => q < makeup * 0.891) / ratios.Count;
        }

        return new Metrics(KLoudness(x, from), PeakDb(x, from), BandDb(20, 60), BandDb(60, 200), BandDb(200, 800), BandDb(800, 2500),
            BandDb(2500, 6000), BandDb(6000, 16000), kickSum / count, clickSum / count, punch, lr / Math.Sqrt(ll * rr), gr, busy);
    }

    public static HitMetrics Hits(float[][] x, List<int> kicks, List<int> snares, double from)
    {
        int start = (int)(from * Rate);
        var full = new double[2][];
        for (int c = 0; c < 2; c++) full[c] = x[c].Select(v => (double)v).ToArray();
        double kd = 0, kt = 0, sr = 0;
        int nk = 0, ns = 0;
        foreach (int k in kicks.Where(k => k >= start))
        {
            double d = EnergyDb(full, k, k + (int)(0.04 * Rate));
            double t = EnergyDb(full, k + (int)(0.04 * Rate), k + (int)(0.5 * Rate));
            kd += d; kt += t; nk++;
        }
        foreach (int s in snares.Where(s => s >= start))
        {
            sr += EnergyDb(full, s, s + (int)(0.04 * Rate)) - EnergyDb(full, s + (int)(0.04 * Rate), s + (int)(0.4 * Rate));
            ns++;
        }
        return new HitMetrics(kd / nk, kt / nk, (kd - kt) / nk, sr / ns);
    }
}
