using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

// How much louder a centred (L = R) source is than a one-sided or wide one through the
// virtual speaker pair, per frequency, from the HRIR table in ssap3_hrir_data.h:
// T(f) = 10 log10((|Hn|^2 + |Hf|^2) / |Hn + Hf|^2), 1/3-octave smoothed. The stage EQ
// is the same for both and cancels. Then a low-shelf fit of T per speaker azimuth.
// Usage: midmodel <ssap3_hrir_data.h> [azimuths, e.g. 10,30,90] [elevations, e.g. -30,0,30]
var inv = CultureInfo.InvariantCulture;
var header = File.ReadAllText(args[0]);
const double SourceRate = 44100.0;
const double Rate = 48000.0;
var scale = double.Parse(Regex.Match(header, @"kScale = ([0-9.E+-]+)f;").Groups[1].Value, inv);
var onsetText = Regex.Match(header, @"kOnset\[kEntryCount\]\[2\] = \{(.*)\};").Groups[1].Value;
var onsets = Regex.Matches(onsetText, @"\{(\d+), (\d+)\}").Select(m => (L: int.Parse(m.Groups[1].Value), R: int.Parse(m.Groups[2].Value))).ToArray();
var entries = new List<(int El, int Az, double[] L, double[] R)>();
foreach (Match m in Regex.Matches(header, @"^\s*\{\{([-0-9,]+)\},\{([-0-9,]+)\}\}, // (-?\d+) (\d+)", RegexOptions.Multiline))
{
    entries.Add((int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value),
        m.Groups[1].Value.Split(',').Select(v => double.Parse(v, inv) * scale).ToArray(),
        m.Groups[2].Value.Split(',').Select(v => double.Parse(v, inv) * scale).ToArray()));
}

const int N = 4096;
double[] Place(double[] taps, int onset)
{
    var output = new double[N];
    var ratio = Rate / SourceRate;
    for (var n = 0; n < 1024; n++)
    {
        var t = n / ratio;
        double sum = 0;
        for (var k = 0; k < taps.Length; k++)
        {
            var x = t - (k + onset);
            if (Math.Abs(x) > 16) continue;
            var sinc = Math.Abs(x) < 1e-12 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);
            sum += taps[k] * sinc * (0.5 + 0.5 * Math.Cos(Math.PI * x / 16));
        }
        output[n] = sum;
    }
    return output;
}

Complex At(double[] x, double f)
{
    var acc = Complex.Zero;
    var w = 2 * Math.PI * f / Rate;
    for (var n = 0; n < 1024; n++) if (x[n] != 0) acc += x[n] * Complex.FromPolarCoordinates(1, -w * n);
    return acc;
}

var grid = new List<double>();
for (var f = 20.0; f <= 20000; f *= Math.Pow(2, 1.0 / 24)) grid.Add(f);
var freqs = grid.ToArray();
double[] Smooth(double[] p, double width) => freqs.Select((_, i) => Enumerable.Range(0, freqs.Length)
    .Where(j => Math.Abs(Math.Log2(freqs[j] / freqs[i])) <= width / 2).Average(j => p[j])).ToArray();

int[] azimuths = args.Length > 1 ? args[1].Split(',').Select(int.Parse).ToArray() : new[] { 10, 20, 30, 40, 50, 60, 80, 90 };
Console.WriteLine($"{entries.Count} entries. T(f) = power sum over coherent sum, dB (negative: centred sound is louder)");
var show = new[] { 31.5, 63, 125, 250, 400, 630, 800, 1000, 1250, 1600, 2000, 3150, 5000, 8000 };
Console.WriteLine(" el  az  " + string.Concat(show.Select(c => $"{(c >= 1000 ? $"{c / 1000:0.##}k" : $"{c:0.#}"),7}")) + "   shelf fit (f, Q, dB, rms)");
int[] elevations = args.Length > 2 ? args[2].Split(',').Select(int.Parse).ToArray() : new[] { 0 };
foreach (var el in elevations)
foreach (var az in azimuths)
{
    var index = entries.FindIndex(e => e.El == el && e.Az == az);
    if (index < 0) { Console.WriteLine($"{el,3} {az,2}: no entry"); continue; }
    var near = Place(entries[index].R, onsets[index].R); // left ear from -az = right ear from +az
    var far = Place(entries[index].L, onsets[index].L);  // left ear from +az
    var power = freqs.Select(f => At(near, f).Magnitude * At(near, f).Magnitude + At(far, f).Magnitude * At(far, f).Magnitude).ToArray();
    var coherent = freqs.Select(f => { var s = At(near, f) + At(far, f); return s.Magnitude * s.Magnitude; }).ToArray();
    var ps = Smooth(power, 1.0 / 3);
    var cs = Smooth(coherent, 1.0 / 3);
    var t = freqs.Select((_, i) => 10 * Math.Log10(ps[i] / cs[i])).ToArray();
    double TAt(double c) { int i = Array.FindIndex(freqs, f => f >= c); return t[i]; }

    // Fit a -3 dB low shelf (RBJ) to T over its low region: 25 Hz up to where T first reaches 0.
    int top = Array.FindIndex(freqs, f => f > 100 && t[Array.IndexOf(freqs, f)] >= 0);
    var band = Enumerable.Range(0, top).Where(i => freqs[i] >= 25).ToArray();
    double best = double.MaxValue; (double F, double Q) fit = (500, 0.7);
    foreach (var f0 in Enumerable.Range(0, 96).Select(k => 100 * Math.Pow(2, k / 24.0)))
        foreach (var q in Enumerable.Range(0, 30).Select(k => 0.35 + 0.05 * k))
        {
            var err = Math.Sqrt(band.Average(i => Math.Pow(t[i] - ShelfDb(f0, q, -3.0, freqs[i]), 2)));
            if (err < best) { best = err; fit = (f0, q); }
        }
    // Lateral angle: the angle from the median plane, which sets the interaural delay.
    double lateral = Math.Asin(Math.Sin(az * Math.PI / 180) * Math.Cos(el * Math.PI / 180));
    double woodworth = lateral + Math.Sin(lateral);
    Console.WriteLine($"{el,3} {az,2}  " + string.Concat(show.Select(c => $"{TAt(c),7:F1}")) + string.Format(inv, "   {0,6:0} Hz Q {1:0.00} rms {2:0.00} to {3:0} Hz; f x (th + sin th) = {4:0}", fit.F, fit.Q, best, freqs[top], fit.F * woodworth));
}

static double ShelfDb(double f0, double q, double gainDb, double f)
{
    double a = Math.Pow(10, gainDb / 40), w0 = 2 * Math.PI * f0 / 48000, cos = Math.Cos(w0), alpha = Math.Sin(w0) / (2 * q), root = 2 * Math.Sqrt(a) * alpha;
    double b0 = a * ((a + 1) - (a - 1) * cos + root), b1 = 2 * a * ((a - 1) - (a + 1) * cos), b2 = a * ((a + 1) - (a - 1) * cos - root);
    double a0 = (a + 1) + (a - 1) * cos + root, a1 = -2 * ((a - 1) + (a + 1) * cos), a2 = (a + 1) + (a - 1) * cos - root;
    var z1 = Complex.FromPolarCoordinates(1, -2 * Math.PI * f / 48000);
    var h = (b0 + b1 * z1 + b2 * z1 * z1) / (a0 + a1 * z1 + a2 * z1 * z1);
    return 20 * Math.Log10(h.Magnitude);
}
