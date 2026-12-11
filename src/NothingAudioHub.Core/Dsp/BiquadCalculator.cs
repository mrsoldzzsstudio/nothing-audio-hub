using NothingAudioHub.Core.Models;

namespace NothingAudioHub.Core.Dsp;

public sealed record FrequencyCurveSample(
    double FrequencyHz,
    double StockDb,
    double EqDeltaDb,
    double CorrectedDb);

/// <summary>
/// Robert Bristow-Johnson (RBJ) Audio EQ Cookbook digital biquad transfer function engine.
/// Evaluates peaking (PK), low-shelf (LS), and high-shelf (HS) filters at 48 kHz
/// and computes clip-free preamp headroom across 20 Hz - 20 kHz.
/// </summary>
public static class BiquadCalculator
{
    public const double DefaultSampleRateHz = 48000.0;
    public const double MinFrequencyHz = 20.0;
    public const double MaxFrequencyHz = 20000.0;

    /// <summary>
    /// Generates a logarithmically spaced frequency axis between 20 Hz and 20 kHz.
    /// </summary>
    public static double[] GenerateLogFrequencyGrid(int count = 241, double minHz = MinFrequencyHz, double maxHz = MaxFrequencyHz)
    {
        if (count < 2)
            throw new ArgumentOutOfRangeException(nameof(count), "Grid requires at least 2 frequency points.");

        var grid = new double[count];
        double ratio = maxHz / minHz;
        for (int i = 0; i < count; i++)
        {
            double t = (double)i / (count - 1);
            grid[i] = minHz * Math.Pow(ratio, t);
        }

        return grid;
    }

    /// <summary>
    /// Computes the exact magnitude response (in dB) of a single RBJ biquad filter at a given frequency.
    /// </summary>
    public static double EvaluateBandMagnitudeDb(PeqBand band, double frequencyHz, double sampleRateHz = DefaultSampleRateHz)
    {
        if (band is null) throw new ArgumentNullException(nameof(band));
        if (Math.Abs(band.GainDb) < 1e-9) return 0.0;

        double fc = Math.Clamp(band.FrequencyHz, 10.0, (sampleRateHz * 0.49));
        double q = Math.Clamp(band.Q, 0.1, 20.0);
        double aAmp = Math.Pow(10.0, band.GainDb / 40.0);
        double w0 = 2.0 * Math.PI * fc / sampleRateHz;
        double cosW0 = Math.Cos(w0);
        double sinW0 = Math.Sin(w0);
        double alpha = sinW0 / (2.0 * q);

        double b0, b1, b2, a0, a1, a2;

        switch (band.FilterType)
        {
            case PeqFilterType.PK:
                b0 = 1.0 + alpha * aAmp;
                b1 = -2.0 * cosW0;
                b2 = 1.0 - alpha * aAmp;
                a0 = 1.0 + alpha / aAmp;
                a1 = -2.0 * cosW0;
                a2 = 1.0 - alpha / aAmp;
                break;

            case PeqFilterType.LS:
            {
                double sqA = Math.Sqrt(aAmp);
                double twoSqAAlpha = 2.0 * sqA * alpha;
                b0 = aAmp * ((aAmp + 1.0) - (aAmp - 1.0) * cosW0 + twoSqAAlpha);
                b1 = 2.0 * aAmp * ((aAmp - 1.0) - (aAmp + 1.0) * cosW0);
                b2 = aAmp * ((aAmp + 1.0) - (aAmp - 1.0) * cosW0 - twoSqAAlpha);
                a0 = (aAmp + 1.0) + (aAmp - 1.0) * cosW0 + twoSqAAlpha;
                a1 = -2.0 * ((aAmp - 1.0) + (aAmp + 1.0) * cosW0);
                a2 = (aAmp + 1.0) + (aAmp - 1.0) * cosW0 - twoSqAAlpha;
                break;
            }

            case PeqFilterType.HS:
            {
                double sqA = Math.Sqrt(aAmp);
                double twoSqAAlpha = 2.0 * sqA * alpha;
                b0 = aAmp * ((aAmp + 1.0) + (aAmp - 1.0) * cosW0 + twoSqAAlpha);
                b1 = -2.0 * aAmp * ((aAmp - 1.0) + (aAmp + 1.0) * cosW0);
                b2 = aAmp * ((aAmp + 1.0) + (aAmp - 1.0) * cosW0 - twoSqAAlpha);
                a0 = (aAmp + 1.0) - (aAmp - 1.0) * cosW0 + twoSqAAlpha;
                a1 = 2.0 * ((aAmp - 1.0) - (aAmp + 1.0) * cosW0);
                a2 = (aAmp + 1.0) - (aAmp - 1.0) * cosW0 - twoSqAAlpha;
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(band.FilterType), band.FilterType, "Unsupported filter type.");
        }

        double b0n = b0 / a0;
        double b1n = b1 / a0;
        double b2n = b2 / a0;
        double a1n = a1 / a0;
        double a2n = a2 / a0;

        double w = 2.0 * Math.PI * frequencyHz / sampleRateHz;
        double cosW = Math.Cos(w);
        double sinW = Math.Sin(w);
        double cos2W = Math.Cos(2.0 * w);
        double sin2W = Math.Sin(2.0 * w);

        double numRe = b0n + b1n * cosW + b2n * cos2W;
        double numIm = -b1n * sinW - b2n * sin2W;
        double denRe = 1.0 + a1n * cosW + a2n * cos2W;
        double denIm = -a1n * sinW - a2n * sin2W;

        double magSquared = (numRe * numRe + numIm * numIm) / Math.Max(denRe * denRe + denIm * denIm, 1e-20);
        return 10.0 * Math.Log10(Math.Max(magSquared, 1e-20));
    }

    /// <summary>
    /// Computes the composite magnitude response (in dB) of all PEQ bands in series at a given frequency.
    /// </summary>
    public static double EvaluateCompositeEqDb(IEnumerable<PeqBand> bands, double frequencyHz, double sampleRateHz = DefaultSampleRateHz)
    {
        double sum = 0.0;
        foreach (var band in bands)
        {
            sum += EvaluateBandMagnitudeDb(band, frequencyHz, sampleRateHz);
        }
        return sum;
    }

    /// <summary>
    /// Computes the peak positive composite EQ boost (in dB, >= 0.0) across 20 Hz - 20 kHz.
    /// </summary>
    public static double ComputePeakPositiveGainDb(
        IEnumerable<PeqBand> bands,
        double sampleRateHz = DefaultSampleRateHz)
    {
        var bandList = bands as IReadOnlyList<PeqBand> ?? bands.ToList();
        if (bandList.Count == 0) return 0.0;

        var grid = GenerateLogFrequencyGrid(481, MinFrequencyHz, MaxFrequencyHz);
        double maxPositiveGain = 0.0;

        foreach (double hz in grid)
        {
            double gain = EvaluateCompositeEqDb(bandList, hz, sampleRateHz);
            if (gain > maxPositiveGain)
                maxPositiveGain = gain;
        }

        return maxPositiveGain <= 0.02 ? 0.0 : maxPositiveGain;
    }

    /// <summary>
    /// Computes the negative preamp attenuation (in dB, <= 0.0) required to prevent digital clipping
    /// across the audible 20 Hz - 20 kHz band, including a configurable safety margin (default 0.2 dB).
    /// </summary>
    public static double ComputeRequiredPreampDb(
        IEnumerable<PeqBand> bands,
        double safetyMarginDb = 0.2,
        double sampleRateHz = DefaultSampleRateHz)
    {
        double maxPositiveGain = ComputePeakPositiveGainDb(bands, sampleRateHz);
        if (maxPositiveGain <= 0.02)
            return 0.0;

        double attenuation = Math.Ceiling((maxPositiveGain + safetyMarginDb) * 10.0) / 10.0;
        return -attenuation;
    }

    /// <summary>
    /// Formats the Headroom Guard telemetry line strictly with InvariantCulture F1 decimals.
    /// </summary>
    public static string FormatHeadroomGuardSummary(double preampDb, double peakBoostDb) =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"PREAMP {preampDb:F1} dB · PEAK +{Math.Max(0.0, peakBoostDb):F1} dB · CLIP-FREE");

    /// <summary>
    /// Interpolates a measured B&amp;K 5128 frequency response table cleanly in log-frequency space.
    /// </summary>
    public static double InterpolateStockDb(IReadOnlyList<AcousticPoint> stockPoints, double frequencyHz)
    {
        if (stockPoints.Count == 0) return 0.0;
        if (frequencyHz <= stockPoints[0].Hz) return stockPoints[0].Db;
        if (frequencyHz >= stockPoints[^1].Hz) return stockPoints[^1].Db;

        double logTarget = Math.Log10(frequencyHz);
        for (int i = 0; i < stockPoints.Count - 1; i++)
        {
            var p0 = stockPoints[i];
            var p1 = stockPoints[i + 1];
            if (frequencyHz >= p0.Hz && frequencyHz <= p1.Hz)
            {
                double log0 = Math.Log10(p0.Hz);
                double log1 = Math.Log10(p1.Hz);
                double t = (logTarget - log0) / Math.Max(log1 - log0, 1e-12);
                return p0.Db + t * (p1.Db - p0.Db);
            }
        }

        return stockPoints[^1].Db;
    }

    /// <summary>
    /// Computes both the interpolated stock B&amp;K 5128 baseline and the corrected output curve
    /// across a logarithmic frequency axis for live visualization.
    /// </summary>
    public static IReadOnlyList<FrequencyCurveSample> ComputeCurves(
        IReadOnlyList<AcousticPoint> stockPoints,
        IReadOnlyList<PeqBand> bands,
        int gridPoints = 200,
        double sampleRateHz = DefaultSampleRateHz)
    {
        var freqs = GenerateLogFrequencyGrid(gridPoints, MinFrequencyHz, MaxFrequencyHz);
        var samples = new FrequencyCurveSample[freqs.Length];

        for (int i = 0; i < freqs.Length; i++)
        {
            double hz = freqs[i];
            double stockDb = InterpolateStockDb(stockPoints, hz);
            double eqDeltaDb = EvaluateCompositeEqDb(bands, hz, sampleRateHz);
            samples[i] = new FrequencyCurveSample(hz, stockDb, eqDeltaDb, stockDb + eqDeltaDb);
        }

        return samples;
    }
}
