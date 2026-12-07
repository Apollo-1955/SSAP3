/// <summary>
/// Fits short chains of biquads to smoothed power responses of the virtual
/// speakers. Fully deterministic: a greedy placement followed by coordinate
/// descent.
/// <list type="bullet">
/// <item><see cref="Fit"/>: the stage timbre correction (one low shelf, then
/// peaking filters) that flattens the power response of the +-30 degree pair.</item>
/// <item><see cref="FitCentre"/> (engine 2.9.0, voice focus): peaking filters
/// for the 0-degree centre speaker only, so that its power response equals the
/// pair's. The stage correction then flattens both alike.</item>
/// </list>
/// </summary>
internal static class StageEq
{
    public const double FitRate = 48000;     // the usual AirPods endpoint rate; the engine redesigns per rate
    public const double MinCorrectionDb = -6;
    public const double MaxCorrectionDb = 9;      // bass: restores the measurement loss
    public const double MaxTrebleBoostDb = 6;     // above 300 Hz: notches move with direction, so fill them only partly
    private const double TrebleFromHz = 300;
    public const double FadeStartHz = 14000;
    public const double FadeEndHz = 16000;
    private const int MaxPeaks = 7;
    private const double GoodEnoughDb = 0.6;

    // Centre speaker: voice focus moves the centred part of the mix above
    // about 700 Hz to it, so the fit starts at 500 Hz.
    public const double CentreFitFromHz = 500;
    public const double CentreMinCorrectionDb = -9;
    public const double CentreMaxCorrectionDb = 6;
    private const int MaxCentrePeaks = 6;
    private const double CentreGoodEnoughDb = 0.5;

    public sealed record Filter(int Type, double Frequency, double Q, double GainDb);

    public sealed record Result(List<Filter> Filters, double ResidualDb, double[] Frequencies, double[] Before, double[] Target);

    public static Result Fit(double[] near, double[] far, int sourceRate)
    {
        var frequencies = Grid();
        var power = frequencies.Select(f => (Power(near, f, sourceRate) + Power(far, f, sourceRate)) / 2).ToArray();
        var smooth = Smooth(frequencies, power);

        var reference = Enumerable.Range(0, frequencies.Length).Where(i => frequencies[i] >= 200 && frequencies[i] <= 8000).Average(i => smooth[i]);
        var before = smooth.Select(p => 10 * Math.Log10(p / reference)).ToArray();
        var hold = Array.FindIndex(frequencies, f => f >= 30);
        var target = new double[frequencies.Length];
        for (var i = 0; i < frequencies.Length; i++)
        {
            var correction = Math.Clamp(-before[Math.Max(i, hold)], MinCorrectionDb,
                frequencies[i] < TrebleFromHz ? MaxCorrectionDb : MaxTrebleBoostDb);
            if (frequencies[i] >= FadeEndHz)
            {
                correction = 0;
            }
            else if (frequencies[i] > FadeStartHz)
            {
                correction *= (FadeEndHz - frequencies[i]) / (FadeEndHz - FadeStartHz);
            }

            target[i] = correction;
        }

        var fitBand = Enumerable.Range(0, frequencies.Length).Where(i => frequencies[i] >= 25 && frequencies[i] <= FadeEndHz).ToArray();
        var filters = new List<Filter> { new(0, 150, 0.707, target[Array.FindIndex(frequencies, f => f >= 40)]) };
        Optimize(filters, frequencies, target, fitBand, Clamp);
        while (filters.Count <= MaxPeaks && Rms(filters, frequencies, target, fitBand) > GoodEnoughDb)
        {
            var worst = fitBand.Where(i => frequencies[i] >= 40 && frequencies[i] <= FadeStartHz)
                .OrderByDescending(i => Math.Abs(target[i] - ResponseDb(filters, frequencies[i])))
                .First();
            filters.Add(new Filter(1, frequencies[worst], 1.4, target[worst] - ResponseDb(filters, frequencies[worst])));
            Optimize(filters, frequencies, target, fitBand, Clamp);
        }

        return new Result(filters, Rms(filters, frequencies, target, fitBand), frequencies, before, target);
    }

    /// <summary>
    /// Correction for the voice-focus centre speaker. <paramref name="near"/>
    /// and <paramref name="far"/> are one ear's responses from the pair,
    /// <paramref name="front"/> the same ear's response from straight ahead.
    /// The centre is first level-matched to the pair by broadband energy (the
    /// engine's CentreGain does the same at run time), then the remaining
    /// difference of the 1/3-octave smoothed power responses is fitted with
    /// peaking filters from 500 Hz to 16 kHz. <see cref="Result.Before"/> is
    /// the centre relative to the pair, in dB.
    /// </summary>
    public static Result FitCentre(double[] near, double[] far, double[] front, int sourceRate)
    {
        var frequencies = Grid();
        var level = (Energy(near) + Energy(far)) / Energy(front);
        var pair = Smooth(frequencies, frequencies.Select(f => Power(near, f, sourceRate) + Power(far, f, sourceRate)).ToArray());
        var centre = Smooth(frequencies, frequencies.Select(f => level * Power(front, f, sourceRate)).ToArray());
        var before = centre.Select((p, i) => 10 * Math.Log10(p / pair[i])).ToArray();
        var target = new double[frequencies.Length];
        for (var i = 0; i < frequencies.Length; i++)
        {
            var correction = Math.Clamp(-before[i], CentreMinCorrectionDb, CentreMaxCorrectionDb);
            if (frequencies[i] >= FadeEndHz || frequencies[i] < CentreFitFromHz / 2)
            {
                correction = 0;
            }
            else if (frequencies[i] > FadeStartHz)
            {
                correction *= (FadeEndHz - frequencies[i]) / (FadeEndHz - FadeStartHz);
            }

            target[i] = correction;
        }

        var fitBand = Enumerable.Range(0, frequencies.Length).Where(i => frequencies[i] >= CentreFitFromHz && frequencies[i] <= FadeEndHz).ToArray();
        var filters = new List<Filter>();
        while (filters.Count < MaxCentrePeaks && Rms(filters, frequencies, target, fitBand) > CentreGoodEnoughDb)
        {
            var worst = fitBand.Where(i => frequencies[i] <= FadeStartHz)
                .OrderByDescending(i => Math.Abs(target[i] - ResponseDb(filters, frequencies[i])))
                .First();
            filters.Add(new Filter(1, frequencies[worst], 1.4, target[worst] - ResponseDb(filters, frequencies[worst])));
            Optimize(filters, frequencies, target, fitBand, ClampCentre);
        }

        return new Result(filters, Rms(filters, frequencies, target, fitBand), frequencies, before, target);
    }

    public static double ResponseDb(IEnumerable<Filter> filters, double frequency) =>
        filters.Sum(filter => FilterDb(filter, frequency));

    private static double[] Grid()
    {
        var grid = new List<double>();
        for (var value = 20.0; value <= 20000.0; value *= Math.Pow(2, 1.0 / 24))
        {
            grid.Add(value);
        }

        return grid.ToArray();
    }

    // 1/3-octave smoothing: the mean over +-1/6 octave around each point.
    private static double[] Smooth(double[] frequencies, double[] power)
    {
        var smooth = new double[frequencies.Length];
        for (var i = 0; i < frequencies.Length; i++)
        {
            var band = Enumerable.Range(0, frequencies.Length).Where(j => Math.Abs(Math.Log2(frequencies[j] / frequencies[i])) <= 1.0 / 6).ToArray();
            smooth[i] = band.Average(j => power[j]);
        }

        return smooth;
    }

    private static double Energy(double[] response) => response.Sum(value => value * value);

    private static double FilterDb(Filter filter, double frequency) => FilterDb(Coefficients(filter, FitRate), frequency);

    private static double FilterDb((double B0, double B1, double B2, double A0, double A1, double A2) c, double frequency)
    {
        var w = 2 * Math.PI * frequency / FitRate;
        var z1 = System.Numerics.Complex.FromPolarCoordinates(1, -w);
        var z2 = z1 * z1;
        var response = (c.B0 + (c.B1 * z1) + (c.B2 * z2)) / (c.A0 + (c.A1 * z1) + (c.A2 * z2));
        return 20 * Math.Log10(response.Magnitude);
    }

    private static double[] FilterCurve(Filter filter, double[] frequencies, int[] band)
    {
        var coefficients = Coefficients(filter, FitRate);
        var curve = new double[frequencies.Length];
        foreach (var i in band)
        {
            curve[i] = FilterDb(coefficients, frequencies[i]);
        }

        return curve;
    }

    // RBJ Audio EQ Cookbook. The engine uses the same formulas.
    public static (double B0, double B1, double B2, double A0, double A1, double A2) Coefficients(Filter filter, double rate)
    {
        var a = Math.Pow(10, filter.GainDb / 40);
        var w0 = 2 * Math.PI * filter.Frequency / rate;
        var cos = Math.Cos(w0);
        var alpha = Math.Sin(w0) / (2 * filter.Q);
        if (filter.Type == 0)
        {
            var root = 2 * Math.Sqrt(a) * alpha;
            return (
                a * ((a + 1) - ((a - 1) * cos) + root),
                2 * a * ((a - 1) - ((a + 1) * cos)),
                a * ((a + 1) - ((a - 1) * cos) - root),
                (a + 1) + ((a - 1) * cos) + root,
                -2 * ((a - 1) + ((a + 1) * cos)),
                (a + 1) + ((a - 1) * cos) - root);
        }

        return (1 + (alpha * a), -2 * cos, 1 - (alpha * a), 1 + (alpha / a), -2 * cos, 1 - (alpha / a));
    }

    private static double Power(double[] response, double frequency, int rate)
    {
        double real = 0, imaginary = 0;
        for (var k = 0; k < response.Length; k++)
        {
            var phase = 2 * Math.PI * frequency * k / rate;
            real += response[k] * Math.Cos(phase);
            imaginary -= response[k] * Math.Sin(phase);
        }

        return (real * real) + (imaginary * imaginary);
    }

    private static double Rms(List<Filter> filters, double[] frequencies, double[] target, int[] band) =>
        Math.Sqrt(band.Average(i => Math.Pow(target[i] - ResponseDb(filters, frequencies[i]), 2)));

    private static Filter Clamp(Filter filter) => filter with
    {
        Frequency = Math.Clamp(filter.Frequency, 20, FadeStartHz),
        Q = filter.Type == 0 ? Math.Clamp(filter.Q, 0.5, 1.0) : Math.Clamp(filter.Q, 0.4, 4.0),
        GainDb = filter.Type == 0
            ? Math.Clamp(filter.GainDb, 0, 12)
            : Math.Clamp(filter.GainDb, -9, filter.Frequency < TrebleFromHz ? MaxCorrectionDb : MaxTrebleBoostDb),
    };

    private static Filter ClampCentre(Filter filter) => filter with
    {
        Frequency = Math.Clamp(filter.Frequency, CentreFitFromHz, FadeStartHz),
        Q = Math.Clamp(filter.Q, 0.4, 4.0),
        GainDb = Math.Clamp(filter.GainDb, CentreMinCorrectionDb, CentreMaxCorrectionDb),
    };

    private static void Optimize(List<Filter> filters, double[] frequencies, double[] target, int[] band, Func<Filter, Filter> clamp)
    {
        // Each filter's curve is cached; a trial step recomputes only that filter.
        var curves = filters.Select(filter => FilterCurve(filter, frequencies, band)).ToList();
        var sum = new double[frequencies.Length];
        foreach (var curve in curves)
        {
            foreach (var i in band)
            {
                sum[i] += curve[i];
            }
        }

        double Error(double[] total) => Math.Sqrt(band.Average(i => Math.Pow(target[i] - total[i], 2)));

        var steps = new[] { 0.1, 0.1, 0.5 }; // octaves of frequency, log2 of Q, dB of gain
        var best = Error(sum);
        var trial = new double[frequencies.Length];
        for (var round = 0; round < 400 && steps[2] > 0.01; round++)
        {
            var improved = false;
            for (var index = 0; index < filters.Count; index++)
            {
                for (var parameter = 0; parameter < 3; parameter++)
                {
                    foreach (var direction in new[] { 1.0, -1.0 })
                    {
                        var current = filters[index];
                        var step = steps[parameter] * direction;
                        var candidate = clamp(parameter switch
                        {
                            0 => current with { Frequency = current.Frequency * Math.Pow(2, step) },
                            1 => current with { Q = current.Q * Math.Pow(2, step) },
                            _ => current with { GainDb = current.GainDb + step },
                        });
                        var candidateCurve = FilterCurve(candidate, frequencies, band);
                        foreach (var i in band)
                        {
                            trial[i] = sum[i] - curves[index][i] + candidateCurve[i];
                        }

                        var error = Error(trial);
                        if (error < best - 1e-9)
                        {
                            best = error;
                            improved = true;
                            filters[index] = candidate;
                            curves[index] = candidateCurve;
                            foreach (var i in band)
                            {
                                sum[i] = trial[i];
                            }
                        }
                    }
                }
            }

            if (!improved)
            {
                for (var s = 0; s < steps.Length; s++)
                {
                    steps[s] /= 2;
                }
            }
        }
    }
}
