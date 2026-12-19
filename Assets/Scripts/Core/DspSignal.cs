using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    /// <summary>
    /// Pure-C# 240 Hz biomechanical signal-processing and robust statistics toolkit.
    /// Zero UnityEngine dependency for deterministic EditMode testing.
    /// Implements uniform resampling, odd-reflection zero-phase Butterworth filters
    /// (cascaded Direct Form II Transposed biquads with bilinear pre-warping),
    /// central-difference derivatives, and Theil-Sen robust slope estimation.
    /// </summary>
    public static class DspSignal
    {
        public const double Fs = 240.0;
        public const double Dt = 1.0 / Fs;

        private readonly struct BiquadSection
        {
            public readonly double B0, B1, B2, A1, A2;
            public BiquadSection(double b0, double b1, double b2, double a1, double a2)
            {
                B0 = b0;
                B1 = b1;
                B2 = b2;
                A1 = a1;
                A2 = a2;
            }
        }

        private static readonly object CacheLock = new object();
        private static readonly Dictionary<long, BiquadSection[]> LowPassCache = new Dictionary<long, BiquadSection[]>();

        private static BiquadSection[] GetButterworthLowPass(int order, double fcHz)
        {
            int clampedOrder = Math.Max(1, Math.Min(8, order));
            double clampedFc = Math.Max(0.25, Math.Min(fcHz, Fs * 0.45));
            long key = ((long)clampedOrder << 32) ^ (long)Math.Round(clampedFc * 10000.0);

            lock (CacheLock)
            {
                if (LowPassCache.TryGetValue(key, out var cached))
                    return cached;

                double k = Math.Tan(Math.PI * clampedFc / Fs);
                double k2 = k * k;
                var sections = new List<BiquadSection>(clampedOrder / 2 + 1);

                for (int i = 0; i < clampedOrder / 2; i++)
                {
                    double q = 1.0 / (2.0 * Math.Sin(Math.PI * (2 * i + 1) / (2.0 * clampedOrder)));
                    double norm = 1.0 / (1.0 + k / q + k2);
                    double b0 = k2 * norm;
                    sections.Add(new BiquadSection(
                        b0,
                        2.0 * b0,
                        b0,
                        2.0 * (k2 - 1.0) * norm,
                        (1.0 - k / q + k2) * norm));
                }

                if (clampedOrder % 2 == 1)
                {
                    double b = k / (1.0 + k);
                    sections.Add(new BiquadSection(b, b, 0.0, (k - 1.0) / (k + 1.0), 0.0));
                }

                var arr = sections.ToArray();
                LowPassCache[key] = arr;
                return arr;
            }
        }

        private static void FilterPass(double[] w, BiquadSection[] sections)
        {
            for (int s = 0; s < sections.Length; s++)
            {
                BiquadSection c = sections[s];
                // Direct Form II Transposed initialized to DC steady state of w[0] (DC gain = 1)
                double u = w[0];
                double z1 = u - c.B0 * u;
                double z2 = c.B2 * u - c.A2 * u;

                for (int i = 0; i < w.Length; i++)
                {
                    double xi = w[i];
                    double y = c.B0 * xi + z1;
                    z1 = c.B1 * xi - c.A1 * y + z2;
                    z2 = c.B2 * xi - c.A2 * y;
                    w[i] = y;
                }
            }
        }

        /// <summary>
        /// Zero-phase Butterworth low-pass filter (forward + backward pass) with odd-reflection padding
        /// so linear ramps and DC offsets suffer no edge distortion or phase delay.
        /// </summary>
        public static float[] LowPassZeroPhase(float[] x, double fcHz, int order = 5)
        {
            if (x == null) return Array.Empty<float>();
            int n = x.Length;
            if (n < 4)
            {
                var copy = new float[n];
                Array.Copy(x, copy, n);
                return copy;
            }

            double clampedFc = Math.Max(0.25, Math.Min(fcHz, Fs * 0.45));
            BiquadSection[] sections = GetButterworthLowPass(order, clampedFc);
            int pad = Math.Min(n - 1, Math.Max(4, (int)(3.0 * Fs / clampedFc)));

            var w = new double[n + 2 * pad];
            for (int i = 0; i < pad; i++)
                w[i] = 2.0 * x[0] - x[pad - i];
            for (int i = 0; i < n; i++)
                w[pad + i] = x[i];
            for (int i = 0; i < pad; i++)
                w[pad + n + i] = 2.0 * x[n - 1] - x[n - 2 - i];

            FilterPass(w, sections);
            Array.Reverse(w);
            FilterPass(w, sections);
            Array.Reverse(w);

            var result = new float[n];
            for (int i = 0; i < n; i++)
                result[i] = (float)w[pad + i];
            return result;
        }

        /// <summary>
        /// Zero-phase high-pass complement: x - LowPassZeroPhase(x, fcHz, order).
        /// Attenuates DC and slow voluntary tracking below fcHz while preserving hand tremor above fcHz.
        /// </summary>
        public static float[] HighPassZeroPhase(float[] x, double fcHz, int order = 4)
        {
            if (x == null) return Array.Empty<float>();
            int n = x.Length;
            if (n < 4) return new float[n];

            float[] lp = LowPassZeroPhase(x, fcHz, order);
            var hp = new float[n];
            for (int i = 0; i < n; i++)
                hp[i] = x[i] - lp[i];
            return hp;
        }

        /// <summary>
        /// Central-difference derivative of a uniformly 240 Hz sampled signal (units per second).
        /// </summary>
        public static float[] Derivative(float[] x)
        {
            if (x == null) return Array.Empty<float>();
            int n = x.Length;
            var d = new float[n];
            if (n < 2) return d;

            double halfFs = Fs * 0.5;
            for (int i = 1; i < n - 1; i++)
                d[i] = (float)((x[i + 1] - x[i - 1]) * halfFs);
            d[0] = (float)((x[1] - x[0]) * Fs);
            d[n - 1] = (float)((x[n - 1] - x[n - 2]) * Fs);
            return d;
        }

        /// <summary>
        /// Unwraps a degree sequence across the +/-180 degree boundary so resampling and differentiation
        /// never see artificial 360-degree discontinuities.
        /// </summary>
        public static float[] UnwrapAnglesDeg(float[] anglesDeg)
        {
            if (anglesDeg == null) return Array.Empty<float>();
            int n = anglesDeg.Length;
            var unwrapped = new float[n];
            if (n == 0) return unwrapped;

            unwrapped[0] = anglesDeg[0];
            for (int i = 1; i < n; i++)
            {
                float d = (anglesDeg[i] - anglesDeg[i - 1]) % 360f;
                if (d > 180f) d -= 360f;
                if (d < -180f) d += 360f;
                unwrapped[i] = unwrapped[i - 1] + d;
            }
            return unwrapped;
        }

        /// <summary>
        /// Linearly resamples ascending (t, x) onto the uniform 240 Hz grid t0 + i * Dt for i in [0, n).
        /// </summary>
        public static float[] Resample(float[] t, float[] x, double t0, int n)
        {
            if (t == null || x == null || t.Length == 0 || x.Length == 0 || n <= 0)
                return Array.Empty<float>();

            int srcLen = Math.Min(t.Length, x.Length);
            var r = new float[n];
            if (srcLen == 1)
            {
                for (int i = 0; i < n; i++) r[i] = x[0];
                return r;
            }

            int j = 0;
            for (int i = 0; i < n; i++)
            {
                double tg = t0 + i * Dt;
                while (j < srcLen - 2 && t[j + 1] < tg)
                    j++;
                double ta = t[j];
                double tb = t[j + 1];
                double f = tb > ta ? (tg - ta) / (tb - ta) : 0.0;
                if (f < 0.0) f = 0.0;
                else if (f > 1.0) f = 1.0;
                r[i] = (float)(x[j] + (x[j + 1] - x[j]) * f);
            }
            return r;
        }

        public static float Mean(IReadOnlyList<float> values, float fallback = 0f)
        {
            if (values == null || values.Count == 0) return fallback;
            double sum = 0.0;
            int count = 0;
            for (int i = 0; i < values.Count; i++)
            {
                float v = values[i];
                if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                sum += v;
                count++;
            }
            return count > 0 ? (float)(sum / count) : fallback;
        }

        public static float Median(IReadOnlyList<float> values, float fallback = 0f)
        {
            if (values == null || values.Count == 0) return fallback;
            var clean = new List<float>(values.Count);
            for (int i = 0; i < values.Count; i++)
            {
                float v = values[i];
                if (!float.IsNaN(v) && !float.IsInfinity(v))
                    clean.Add(v);
            }
            if (clean.Count == 0) return fallback;
            clean.Sort();
            int mid = clean.Count / 2;
            return (clean.Count % 2 == 1) ? clean[mid] : 0.5f * (clean[mid - 1] + clean[mid]);
        }

        public static float Percentile(IReadOnlyList<float> values, float p01, float fallback = 0f)
        {
            if (values == null || values.Count == 0) return fallback;
            var clean = new List<float>(values.Count);
            for (int i = 0; i < values.Count; i++)
            {
                float v = values[i];
                if (!float.IsNaN(v) && !float.IsInfinity(v))
                    clean.Add(v);
            }
            if (clean.Count == 0) return fallback;
            clean.Sort();
            float clamped = p01 < 0f ? 0f : (p01 > 1f ? 1f : p01);
            float pos = clamped * (clean.Count - 1);
            int lo = (int)Math.Floor(pos);
            int hi = Math.Min(clean.Count - 1, lo + 1);
            float frac = pos - lo;
            return clean[lo] + (clean[hi] - clean[lo]) * frac;
        }

        /// <summary>
        /// Sample standard deviation (denominator n - 1). Returns 0 if fewer than 2 finite samples.
        /// </summary>
        public static float StdDevSample(IReadOnlyList<float> values)
        {
            if (values == null || values.Count < 2) return 0f;
            var clean = new List<double>(values.Count);
            double sum = 0.0;
            for (int i = 0; i < values.Count; i++)
            {
                float v = values[i];
                if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                clean.Add(v);
                sum += v;
            }
            if (clean.Count < 2) return 0f;
            double mean = sum / clean.Count;
            double sq = 0.0;
            for (int i = 0; i < clean.Count; i++)
            {
                double d = clean[i] - mean;
                sq += d * d;
            }
            return (float)Math.Sqrt(sq / (clean.Count - 1));
        }

        /// <summary>
        /// Exact Theil-Sen robust slope estimator: median of all pairwise slopes (y[j] - y[i]) / (j - i)
        /// for 0 <= i < j < n. Immune to single-run outlier spikes.
        /// </summary>
        public static float TheilSenSlope(IReadOnlyList<float> y)
        {
            if (y == null || y.Count < 2) return 0f;
            int n = y.Count;
            var slopes = new List<float>(n * (n - 1) / 2);
            for (int i = 0; i < n; i++)
            {
                if (float.IsNaN(y[i]) || float.IsInfinity(y[i])) continue;
                for (int j = i + 1; j < n; j++)
                {
                    if (float.IsNaN(y[j]) || float.IsInfinity(y[j])) continue;
                    slopes.Add((y[j] - y[i]) / (j - i));
                }
            }
            return Median(slopes, 0f);
        }
    }
}
