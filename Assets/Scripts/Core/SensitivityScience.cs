using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public enum GainVerdict
    {
        InsufficientData = 0,
        Calibrated = 1,
        Overshooting = 2,
        Undershooting = 3,
        Inconclusive = 4
    }

    public enum SensAdviceStatus
    {
        WaitingData = 0,
        KeepCurrent = 1,
        LowerSens = 2,
        RaiseSens = 3,
        Inconclusive = 4
    }

    public enum BlindSensMode
    {
        CompareTwo = 0,
        BracketFinder = 1
    }

    public sealed class WelchTestResult
    {
        public bool valid;
        public int nA;
        public int nB;
        public float meanA;
        public float meanB;
        public float sdA;
        public float sdB;
        public float diffMean;     // meanA - meanB
        public float seDiff;
        public float tStat;
        public float df;           // Welch-Satterthwaite degrees of freedom
        public float pValue;       // exact two-tailed p-value
        public float ci95Low;
        public float ci95High;
        public float hedgesG;
        public bool significant;   // p < 0.05
        public int winner;         // +1 = A better, -1 = B better, 0 = inconclusive
    }

    public sealed class GainRegressionResult
    {
        public int sampleCount;
        public float gain;         // OLS slope g in primaryDisp = g * amplitude
        public float standardError;
        public float ci95Low;
        public float ci95High;
        public float rSquared;
        public GainVerdict verdict = GainVerdict.InsufficientData;
        public string summaryPt = "";
    }

    public sealed class SensHypothesis
    {
        public string code = "";   // H1..H5
        public int direction;      // -1 lower sens, +1 raise sens, 0 neutral
        public float weight;
        public bool triggered;
        public string detailPt = "";
    }

    public sealed class SensAdvisorReport
    {
        public SensAdviceStatus status = SensAdviceStatus.WaitingData;
        public float currentOwSens;
        public float currentValSens;
        public float effectiveDpi;
        public float currentCm360;
        public float recommendedOwSens;
        public float recommendedValSens;
        public float recommendedCm360;
        public int sessionsCompleted;
        public int measuredDspFlicks;
        public GainRegressionResult gainRegression = new GainRegressionResult();
        public readonly List<SensHypothesis> hypotheses = new List<SensHypothesis>(5);
        public string headlinePt = "";
        public string detailPt = "";
    }

    public sealed class DpiSweepResult
    {
        public bool valid;
        public bool tooShort;
        public bool skewed;
        public int sumDx;
        public int sumDy;
        public float totalCounts;
        public float distanceCm;
        public float measuredDpi;
        public float verticalSkewRatio;
        public string messagePt = "";
    }

    /// <summary>
    /// Pure-C# scientific sensitivity & hardware calibration engine (Pacote 3A):
    /// - Exact Student-t distribution via regularized incomplete beta function (Lentz CF + Lanczos log-gamma).
    /// - Exact Welch two-sample t-test with Satterthwaite df, 95% CI, and Hedges' g.
    /// - No-intercept OLS primary ballistic gain regression (primaryDisp = g * A) with 95% CI and transient trimming.
    /// - Multi-signal SensAdvisor (H1-H5) with strict scientific guardrails (>=5 sessions, >=40 flicks, 20-80 cm/360).
    /// - Quantized Overwatch <-> Valorant <-> cm/360 sensitivity converter.
    /// - Blind ABBA/BAAB Compare-2-Sens and 3-round Bracket Sens Finder protocols.
    /// - True Mousepad DPI calibrator from raw 1:1 sensor counts.
    /// </summary>
    public static class SensitivityScience
    {
        public const double OwYawDegPerCount = 0.0066;
        public const double ValYawDegPerCount = 0.07;
        public const double OwToValRatio = OwYawDegPerCount / ValYawDegPerCount; // 0.09428571428571429
        public const float SafeCm360Min = 20.0f;
        public const float SafeCm360Max = 80.0f;
        public const int MinSessionsForAdvice = 5;
        public const int MinDspFlicksForAdvice = 40;
        public const int TransientFlicksToSkip = 6;

        // ==================== QUANTIZED SENSITIVITY CONVERTER ====================

        public static float OwToVal(float owSens) => (float)(Math.Max(0.05, owSens) * OwToValRatio);

        public static float ValToOw(float valSens) => (float)(Math.Max(0.005, valSens) / OwToValRatio);

        public static float QuantizeOw(float owSens) =>
            (float)Math.Round(Clamp(owSens, 0.15f, 25.0f) * 100.0) / 100.0f;

        public static float QuantizeVal(float valSens) =>
            (float)Math.Round(Clamp(valSens, 0.014f, 2.357f) * 1000.0) / 1000.0f;

        public static float ComputeCm360(float owSens, float dpi)
        {
            double s = Math.Max(0.05, owSens);
            double d = Math.Max(100.0, dpi);
            return (float)(360.0 * 2.54 / (s * OwYawDegPerCount * d));
        }

        public static float OwSensFromCm360(float cm360, float dpi)
        {
            double c = Math.Max(5.0, cm360);
            double d = Math.Max(100.0, dpi);
            return (float)(360.0 * 2.54 / (c * OwYawDegPerCount * d));
        }

        // ==================== EXACT STUDENT-T & INCOMPLETE BETA ====================

        private static readonly double[] LanczosCoeff =
        {
            0.99999999999980993,
            676.5203681218851,
            -1259.1392167224028,
            771.32342877765313,
            -176.61502916214059,
            12.507343278686905,
            -0.13857109526572012,
            9.9843695780195716e-6,
            1.5056327351493116e-7
        };

        public static double LogGamma(double z)
        {
            if (z < 0.5)
                return Math.Log(Math.PI / Math.Sin(Math.PI * z)) - LogGamma(1.0 - z);

            z -= 1.0;
            double x = LanczosCoeff[0];
            for (int i = 1; i < LanczosCoeff.Length; i++)
                x += LanczosCoeff[i] / (z + i);

            double t = z + 7.5;
            return 0.5 * Math.Log(2.0 * Math.PI) + (z + 0.5) * Math.Log(t) - t + Math.Log(x);
        }

        private static double BetaContinuedFraction(double a, double b, double x)
        {
            const int maxIter = 200;
            const double eps = 3.0e-12;
            const double fpMin = 1.0e-30;

            double qab = a + b;
            double qap = a + 1.0;
            double qam = a - 1.0;
            double c = 1.0;
            double d = 1.0 - qab * x / qap;
            if (Math.Abs(d) < fpMin) d = fpMin;
            d = 1.0 / d;
            double h = d;

            for (int m = 1; m <= maxIter; m++)
            {
                int m2 = 2 * m;
                double aa = m * (b - m) * x / ((qam + m2) * (a + m2));
                d = 1.0 + aa * d;
                if (Math.Abs(d) < fpMin) d = fpMin;
                c = 1.0 + aa / c;
                if (Math.Abs(c) < fpMin) c = fpMin;
                d = 1.0 / d;
                h *= d * c;

                aa = -(a + m) * (qab + m) * x / ((a + m2) * (qap + m2));
                d = 1.0 + aa * d;
                if (Math.Abs(d) < fpMin) d = fpMin;
                c = 1.0 + aa / c;
                if (Math.Abs(c) < fpMin) c = fpMin;
                d = 1.0 / d;
                double del = d * c;
                h *= del;
                if (Math.Abs(del - 1.0) < eps) break;
            }
            return h;
        }

        /// <summary>
        /// Regularized incomplete beta function I_x(a, b) for x in [0, 1], a > 0, b > 0.
        /// </summary>
        public static double RegularizedIncompleteBeta(double x, double a, double b)
        {
            if (x <= 0.0) return 0.0;
            if (x >= 1.0) return 1.0;

            double logBt = LogGamma(a + b) - LogGamma(a) - LogGamma(b)
                           + a * Math.Log(x) + b * Math.Log(1.0 - x);
            double bt = Math.Exp(logBt);

            if (x < (a + 1.0) / (a + b + 2.0))
                return bt * BetaContinuedFraction(a, b, x) / a;

            return 1.0 - bt * BetaContinuedFraction(b, a, 1.0 - x) / b;
        }

        /// <summary>
        /// Exact two-tailed p-value P(|T_df| >= |t|) for Student's t-distribution with continuous df >= 1.
        /// </summary>
        public static double StudentTTwoTailedP(double absT, double df)
        {
            double t = Math.Abs(absT);
            double v = Math.Max(1.0, df);
            if (double.IsNaN(t)) return 1.0;
            if (double.IsInfinity(t)) return 0.0;
            if (t == 0.0) return 1.0;
            double x = v / (v + t * t);
            double p = RegularizedIncompleteBeta(x, 0.5 * v, 0.5);
            return p < 0.0 ? 0.0 : (p > 1.0 ? 1.0 : p);
        }

        /// <summary>
        /// Exact two-tailed critical t-value t_{1 - alpha/2, df} (default alpha = 0.05 -> 95% CI).
        /// </summary>
        public static double StudentTCritical(double df, double twoTailedAlpha = 0.05)
        {
            double v = Math.Max(1.0, df);
            double alpha = Math.Max(1e-6, Math.Min(0.99, twoTailedAlpha));
            double lo = 0.0;
            double hi = 2.0;
            while (StudentTTwoTailedP(hi, v) > alpha && hi < 1e6)
                hi *= 2.0;

            for (int iter = 0; iter < 64; iter++)
            {
                double mid = 0.5 * (lo + hi);
                if (StudentTTwoTailedP(mid, v) > alpha) lo = mid;
                else hi = mid;
            }
            return 0.5 * (lo + hi);
        }

        // ==================== WELCH TWO-SAMPLE T-TEST ====================

        public static WelchTestResult WelchTTest(IReadOnlyList<float> sampleA, IReadOnlyList<float> sampleB, double alpha = 0.05)
        {
            var res = new WelchTestResult();
            var a = ExtractFinite(sampleA);
            var b = ExtractFinite(sampleB);
            res.nA = a.Count;
            res.nB = b.Count;
            if (a.Count < 2 || b.Count < 2)
                return res;

            ComputeMeanVar(a, out double mA, out double varA);
            ComputeMeanVar(b, out double mB, out double varB);

            double diff = mA - mB;
            double vA = varA / a.Count;
            double vB = varB / b.Count;
            double se2 = vA + vB;
            double se = Math.Sqrt(Math.Max(0.0, se2));

            res.valid = true;
            res.meanA = (float)mA;
            res.meanB = (float)mB;
            res.sdA = (float)Math.Sqrt(Math.Max(0.0, varA));
            res.sdB = (float)Math.Sqrt(Math.Max(0.0, varB));
            res.diffMean = (float)diff;
            res.seDiff = (float)se;

            double dfTotal = a.Count + b.Count - 2;
            double pooledVar = ((a.Count - 1) * varA + (b.Count - 1) * varB) / Math.Max(1.0, dfTotal);
            double pooledSd = Math.Sqrt(Math.Max(0.0, pooledVar));
            if (pooledSd > 1e-9)
            {
                double jCorr = 1.0 - 3.0 / Math.Max(1.0, 4.0 * dfTotal - 1.0);
                res.hedgesG = (float)(jCorr * diff / pooledSd);
            }

            if (se <= 1e-12)
            {
                res.df = (float)dfTotal;
                if (Math.Abs(diff) <= 1e-12)
                {
                    res.tStat = 0f;
                    res.pValue = 1f;
                    res.ci95Low = 0f;
                    res.ci95High = 0f;
                    res.significant = false;
                    res.winner = 0;
                }
                else
                {
                    res.tStat = diff > 0 ? 1e6f : -1e6f;
                    res.pValue = 0f;
                    res.ci95Low = (float)diff;
                    res.ci95High = (float)diff;
                    res.significant = true;
                    res.winner = diff > 0 ? 1 : -1;
                }
                return res;
            }

            double t = diff / se;
            double denomDf = (vA * vA) / (a.Count - 1) + (vB * vB) / (b.Count - 1);
            double df = denomDf > 1e-18 ? (se2 * se2) / denomDf : dfTotal;
            if (df < 1.0) df = 1.0;

            double p = StudentTTwoTailedP(Math.Abs(t), df);
            double tCrit = StudentTCritical(df, alpha);

            res.tStat = (float)t;
            res.df = (float)df;
            res.pValue = (float)p;
            res.ci95Low = (float)(diff - tCrit * se);
            res.ci95High = (float)(diff + tCrit * se);
            res.significant = p < alpha;
            res.winner = res.significant ? (diff > 0 ? 1 : -1) : 0;
            return res;
        }

        // ==================== NO-INTERCEPT OLS GAIN REGRESSION ====================

        public static GainRegressionResult FitPrimaryGainRegression(IReadOnlyList<GainSampleRecord> samples)
        {
            var res = new GainRegressionResult();
            if (samples == null || samples.Count < 2)
            {
                res.sampleCount = samples != null ? samples.Count : 0;
                res.summaryPt = $"Ganho primário: {res.sampleCount}/15 flicks estacionários";
                return res;
            }

            double sxx = 0.0;
            double sxy = 0.0;
            double sumY = 0.0;
            int n = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                double x = samples[i].amplitudeDeg;
                double y = samples[i].primaryDispDeg;
                if (x < 1.5 || double.IsNaN(x) || double.IsNaN(y) || double.IsInfinity(x) || double.IsInfinity(y))
                    continue;
                sxx += x * x;
                sxy += x * y;
                sumY += y;
                n++;
            }

            res.sampleCount = n;
            if (n < 2 || sxx <= 1e-6)
            {
                res.summaryPt = $"Ganho primário: {n}/15 flicks estacionários";
                return res;
            }

            double g = sxy / sxx;
            double meanY = sumY / n;
            double rss = 0.0;
            double tss = 0.0;
            for (int i = 0; i < samples.Count; i++)
            {
                double x = samples[i].amplitudeDeg;
                double y = samples[i].primaryDispDeg;
                if (x < 1.5 || double.IsNaN(x) || double.IsNaN(y) || double.IsInfinity(x) || double.IsInfinity(y))
                    continue;
                double e = y - g * x;
                rss += e * e;
                double dy = y - meanY;
                tss += dy * dy;
            }

            double sigma2 = rss / (n - 1);
            double se = Math.Sqrt(Math.Max(0.0, sigma2 / sxx));
            double tCrit = StudentTCritical(n - 1, 0.05);

            res.gain = (float)g;
            res.standardError = (float)se;
            res.ci95Low = (float)(g - tCrit * se);
            res.ci95High = (float)(g + tCrit * se);
            res.rSquared = tss > 1e-6 ? (float)Math.Max(0.0, Math.Min(1.0, 1.0 - rss / tss)) : 0f;

            if (n < 15)
            {
                res.verdict = GainVerdict.InsufficientData;
                res.summaryPt = $"Ganho primário: {n}/15 flicks estacionários (g = {res.gain:0.00})";
            }
            else if (res.ci95Low > 1.03f)
            {
                res.verdict = GainVerdict.Overshooting;
                res.summaryPt = $"Ganho g = {res.gain:0.00} (IC 95% [{res.ci95Low:0.00}; {res.ci95High:0.00}], n={n}) — passando do alvo sistematicamente";
            }
            else if (res.ci95High < 0.97f)
            {
                res.verdict = GainVerdict.Undershooting;
                res.summaryPt = $"Ganho g = {res.gain:0.00} (IC 95% [{res.ci95Low:0.00}; {res.ci95High:0.00}], n={n}) — parando antes do alvo sistematicamente";
            }
            else if (res.ci95High - res.ci95Low > 0.14f)
            {
                res.verdict = GainVerdict.Inconclusive;
                res.summaryPt = $"Ganho g = {res.gain:0.00} (IC 95% [{res.ci95Low:0.00}; {res.ci95High:0.00}], n={n}) — inconclusivo (dispersão alta)";
            }
            else
            {
                res.verdict = GainVerdict.Calibrated;
                res.summaryPt = $"Ganho g = {res.gain:0.00} (IC 95% [{res.ci95Low:0.00}; {res.ci95High:0.00}], n={n}) — calibrado próximo de 1,00";
            }
            return res;
        }

        public static GainRegressionResult FitProfileGainForCurrentSetup(UserProfile p)
        {
            if (p == null || p.gainSamples == null || p.gainSamples.Count == 0)
                return FitPrimaryGainRegression(null);

            float sens = p.settings.owSensitivity;
            float fov = p.settings.fovHorizontal;
            var filtered = new List<GainSampleRecord>(p.gainSamples.Count);
            for (int i = 0; i < p.gainSamples.Count; i++)
            {
                var s = p.gainSamples[i];
                if (Math.Abs(s.sensitivity - sens) <= 0.005f && Math.Abs(s.fov - fov) <= 0.5f)
                    filtered.Add(s);
            }
            return FitPrimaryGainRegression(filtered);
        }

        // ==================== MULTI-SIGNAL SENS ADVISOR (H1-H5 + GUARDRAILS) ====================

        public static SensAdvisorReport EvaluateSensAdvisor(UserProfile p)
        {
            var rep = new SensAdvisorReport();
            if (p == null) return rep;

            float ow = p.settings.owSensitivity;
            float dpi = p.settings.effectiveDpi >= 100 ? p.settings.effectiveDpi : 800f;
            float cm360 = ComputeCm360(ow, dpi);

            rep.currentOwSens = ow;
            rep.currentValSens = OwToVal(ow);
            rep.effectiveDpi = dpi;
            rep.currentCm360 = cm360;
            rep.recommendedOwSens = ow;
            rep.recommendedValSens = rep.currentValSens;
            rep.recommendedCm360 = cm360;
            rep.sessionsCompleted = p.totalSessionsCompleted;

            // Aggregate stationary flick & tracking DSP telemetry across profile skills
            int totalDspFlicks = 0;
            double overWeighted = 0, underWeighted = 0, ncWeighted = 0, tcWeighted = 0;
            int totalLegacyFlicks = 0;
            double trackSecTotal = 0, jitterWeighted = 0, speedMatchWeighted = 0;

            for (int i = 0; i < p.skills.Count; i++)
            {
                SkillState s = p.skills[i];
                if (s.measuredDspFlicks > 0)
                {
                    totalDspFlicks += s.measuredDspFlicks;
                    ncWeighted += s.emaDspCorrectionsNc * s.measuredDspFlicks;
                }
                if (s.measuredFlicks > 0)
                {
                    totalLegacyFlicks += s.measuredFlicks;
                    overWeighted += s.emaOvershootRate * s.measuredFlicks;
                    underWeighted += s.emaUndershootRate * s.measuredFlicks;
                    tcWeighted += s.emaMicroCorrectionMs * s.measuredFlicks;
                }
                if (s.trackingDspSecTotal > 0.1f)
                {
                    trackSecTotal += s.trackingDspSecTotal;
                    jitterWeighted += s.emaTrackingJitter * s.trackingDspSecTotal;
                    speedMatchWeighted += s.emaSpeedMatchShare * s.trackingDspSecTotal;
                }
            }

            rep.measuredDspFlicks = totalDspFlicks;
            rep.gainRegression = FitProfileGainForCurrentSetup(p);

            float meanOver = totalLegacyFlicks > 0 ? (float)(overWeighted / totalLegacyFlicks) : 0f;
            float meanUnder = totalLegacyFlicks > 0 ? (float)(underWeighted / totalLegacyFlicks) : 0f;
            float meanNc = totalDspFlicks > 0 ? (float)(ncWeighted / totalDspFlicks) : 0f;
            float meanTc = totalLegacyFlicks > 0 ? (float)(tcWeighted / totalLegacyFlicks) : 0f;
            float meanJitter = trackSecTotal > 0.1 ? (float)(jitterWeighted / trackSecTotal) : 0f;
            float meanSpeedMatch = trackSecTotal > 0.1 ? (float)(speedMatchWeighted / trackSecTotal) : 0f;

            // H1: Primary Ballistic Gain OLS regression with 95% CI
            int h1Dir = rep.gainRegression.verdict == GainVerdict.Overshooting ? -1
                      : (rep.gainRegression.verdict == GainVerdict.Undershooting ? 1 : 0);
            rep.hypotheses.Add(new SensHypothesis
            {
                code = "H1",
                direction = h1Dir,
                weight = 2.0f,
                triggered = h1Dir != 0,
                detailPt = "H1 (Ganho OLS IC 95%): " + rep.gainRegression.summaryPt
            });

            // H2: Overshoot vs Undershoot balance (>= 30 flicks)
            int h2Dir = 0;
            if (totalLegacyFlicks >= 30)
            {
                float diffOU = meanOver - meanUnder;
                if (diffOU >= 0.14f) h2Dir = -1;
                else if (diffOU <= -0.14f) h2Dir = 1;
            }
            rep.hypotheses.Add(new SensHypothesis
            {
                code = "H2",
                direction = h2Dir,
                weight = 1.0f,
                triggered = h2Dir != 0,
                detailPt = totalLegacyFlicks >= 30
                    ? $"H2 (Overshoot vs Undershoot): {meanOver:P0} além vs {meanUnder:P0} antes (n={totalLegacyFlicks})"
                    : $"H2 (Overshoot vs Undershoot): aguardando 30 flicks ({totalLegacyFlicks}/30)"
            });

            // H3: Tracking 4-22 Hz spectral jitter & speed-matching
            int h3Dir = 0;
            if (trackSecTotal >= 15.0)
            {
                if (meanJitter >= 0.30f) h3Dir = -1;
                else if (meanJitter <= 0.14f && meanSpeedMatch > 0f && meanSpeedMatch < 0.62f) h3Dir = 1;
            }
            rep.hypotheses.Add(new SensHypothesis
            {
                code = "H3",
                direction = h3Dir,
                weight = 1.0f,
                triggered = h3Dir != 0,
                detailPt = trackSecTotal >= 15.0
                    ? $"H3 (Tracking 240 Hz): jitter {meanJitter:0.00} • vel. casada {meanSpeedMatch:P0}"
                    : $"H3 (Tracking 240 Hz): aguardando 15 s de tracking ({trackSecTotal:0}s/15s)"
            });

            // H4: Corrective burden (N_c / T_c) reinforces H1/H2 direction only
            int baseDir = h1Dir != 0 ? h1Dir : h2Dir;
            bool highBurden = (totalDspFlicks >= 20 && meanNc >= 1.35f) || (totalLegacyFlicks >= 30 && meanTc >= 165f);
            int h4Dir = (highBurden && baseDir != 0) ? baseDir : 0;
            rep.hypotheses.Add(new SensHypothesis
            {
                code = "H4",
                direction = h4Dir,
                weight = 0.5f,
                triggered = h4Dir != 0,
                detailPt = totalDspFlicks >= 20
                    ? $"H4 (Carga corretiva): N_c médio {meanNc:0.00} • microajuste {meanTc:0} ms"
                    : "H4 (Carga corretiva): aguardando 20 flicks estacionários"
            });

            // H5: Biomechanical ergonomic range (20-80 cm/360)
            int h5Dir = cm360 < SafeCm360Min ? -1 : (cm360 > SafeCm360Max ? 1 : 0);
            rep.hypotheses.Add(new SensHypothesis
            {
                code = "H5",
                direction = h5Dir,
                weight = 1.5f,
                triggered = h5Dir != 0,
                detailPt = h5Dir == -1
                    ? $"H5 (Faixa 20–80 cm/360): {cm360:0.0} cm/360 muito rápida (< 20 cm)"
                    : h5Dir == 1
                        ? $"H5 (Faixa 20–80 cm/360): {cm360:0.0} cm/360 muito lenta (> 80 cm)"
                        : $"H5 (Faixa 20–80 cm/360): {cm360:0.0} cm/360 dentro da janela biomecânica"
            });

            // Guardrail gate: minimum 5 completed sessions and 40 stationary flicks
            if (p.totalSessionsCompleted < MinSessionsForAdvice || totalDspFlicks < MinDspFlicksForAdvice)
            {
                rep.status = SensAdviceStatus.WaitingData;
                rep.headlinePt = $"Coletando base ({p.totalSessionsCompleted}/{MinSessionsForAdvice} sessões • {totalDspFlicks}/{MinDspFlicksForAdvice} flicks)";
                rep.detailPt = "Por segurança científica, o SensAdvisor só recomenda ajustes após 5 sessões completas e 40 flicks estacionários na sensibilidade atual. Você pode usar o Teste Cego ABBA/BAAB ou o Medidor de DPI a qualquer momento.";
                return rep;
            }

            float lowerScore = 0f, raiseScore = 0f;
            for (int i = 0; i < rep.hypotheses.Count; i++)
            {
                if (rep.hypotheses[i].direction < 0) lowerScore += rep.hypotheses[i].weight;
                else if (rep.hypotheses[i].direction > 0) raiseScore += rep.hypotheses[i].weight;
            }

            if (lowerScore >= 1.0f && raiseScore >= 1.0f)
            {
                rep.status = SensAdviceStatus.Inconclusive;
                rep.headlinePt = "Sinais conflitantes — manter sensibilidade atual (inconclusivo)";
                rep.detailPt = "Parte das métricas aponta sensibilidade rápida e outra parte aponta lenta. Não mude agora; se quiser testar uma alternativa, rode o Teste Cego ABBA/BAAB.";
                return rep;
            }

            if (lowerScore >= 2.0f)
            {
                float stepFrac = 0.06f;
                if (rep.gainRegression.verdict == GainVerdict.Overshooting && rep.gainRegression.gain > 1.02f)
                    stepFrac = Clamp(0.5f * (1.0f - 1.0f / rep.gainRegression.gain), 0.04f, 0.10f);
                else
                    stepFrac = Clamp(0.05f + 0.02f * (lowerScore - 2.0f), 0.04f, 0.10f);

                float candidate = QuantizeOw(ow * (1.0f - stepFrac));
                float candCm = ComputeCm360(candidate, dpi);
                if (cm360 <= SafeCm360Max && candCm > SafeCm360Max)
                    candidate = QuantizeOw(OwSensFromCm360(SafeCm360Max, dpi));

                rep.status = SensAdviceStatus.LowerSens;
                rep.recommendedOwSens = candidate;
                rep.recommendedValSens = QuantizeVal(OwToVal(candidate));
                rep.recommendedCm360 = ComputeCm360(candidate, dpi);
                rep.headlinePt = $"Sugestão: reduzir sensibilidade para {candidate:0.00} OW ({rep.recommendedValSens:0.000} Val • {rep.recommendedCm360:0.0} cm/360)";
                rep.detailPt = "Evidência convergente de overshoot/instabilidade acima da margem de ruído. Ajuste conservador (≤10%) dentro da janela de 20–80 cm/360.";
                return rep;
            }

            if (raiseScore >= 2.0f)
            {
                float stepFrac = 0.06f;
                if (rep.gainRegression.verdict == GainVerdict.Undershooting && rep.gainRegression.gain > 0.50f && rep.gainRegression.gain < 0.98f)
                    stepFrac = Clamp(0.5f * (1.0f / rep.gainRegression.gain - 1.0f), 0.04f, 0.10f);
                else
                    stepFrac = Clamp(0.05f + 0.02f * (raiseScore - 2.0f), 0.04f, 0.10f);

                float candidate = QuantizeOw(ow * (1.0f + stepFrac));
                float candCm = ComputeCm360(candidate, dpi);
                if (cm360 >= SafeCm360Min && candCm < SafeCm360Min)
                    candidate = QuantizeOw(OwSensFromCm360(SafeCm360Min, dpi));

                rep.status = SensAdviceStatus.RaiseSens;
                rep.recommendedOwSens = candidate;
                rep.recommendedValSens = QuantizeVal(OwToVal(candidate));
                rep.recommendedCm360 = ComputeCm360(candidate, dpi);
                rep.headlinePt = $"Sugestão: aumentar sensibilidade para {candidate:0.00} OW ({rep.recommendedValSens:0.000} Val • {rep.recommendedCm360:0.0} cm/360)";
                rep.detailPt = "Evidência convergente de undershoot consistente acima da margem de ruído. Ajuste conservador (≤10%) dentro da janela de 20–80 cm/360.";
                return rep;
            }

            rep.status = SensAdviceStatus.KeepCurrent;
            rep.headlinePt = $"Sensibilidade atual bem calibrada ({ow:0.00} OW • {QuantizeVal(OwToVal(ow)):0.000} Val • {cm360:0.0} cm/360)";
            rep.detailPt = "Nenhum desvio sistemático acima do ruído nas hipóteses H1–H5. Continue consolidando consistência motora.";
            return rep;
        }

        // ==================== BLIND ABBA/BAAB PROTOCOL ====================

        /// <summary>
        /// Extracts post-transient trial-level Fitts effective throughput scores (bits/s, 0 on miss/timeout)
        /// from a completed mini-block summary for Welch statistical testing.
        /// </summary>
        public static List<float> ExtractTrialScores(KinematicSummary k, int skipFirst = 4)
        {
            var scores = new List<float>();
            if (k == null || k.attempts == null) return scores;
            int validSeen = 0;
            for (int i = 0; i < k.attempts.Count; i++)
            {
                Attempt a = k.attempts[i];
                if (a.invalid || a.premature) continue;
                validSeen++;
                if (validSeen <= skipFirst) continue;
                if (!a.hit || a.timeout)
                {
                    scores.Add(0f);
                }
                else
                {
                    float dist = Math.Max(1.0f, a.distanceDeg);
                    float width = Math.Max(0.25f, a.widthDeg);
                    float id = (float)Math.Log(dist / width + 1.0, 2.0);
                    float mtSec = Math.Max(0.12f, a.latencyMs / 1000f);
                    scores.Add(id / mtSec);
                }
            }
            return scores;
        }

        private static List<double> ExtractFinite(IReadOnlyList<float> src)
        {
            var list = new List<double>(src != null ? src.Count : 0);
            if (src == null) return list;
            for (int i = 0; i < src.Count; i++)
            {
                float v = src[i];
                if (!float.IsNaN(v) && !float.IsInfinity(v))
                    list.Add(v);
            }
            return list;
        }

        private static void ComputeMeanVar(List<double> vals, out double mean, out double sampleVar)
        {
            double sum = 0.0;
            for (int i = 0; i < vals.Count; i++) sum += vals[i];
            mean = sum / vals.Count;
            double sq = 0.0;
            for (int i = 0; i < vals.Count; i++)
            {
                double d = vals[i] - mean;
                sq += d * d;
            }
            sampleVar = vals.Count > 1 ? sq / (vals.Count - 1) : 0.0;
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }

    /// <summary>
    /// Stateful blind ABBA / BAAB sensitivity comparison & 3-round bracket finder controller.
    /// Completely isolated from the player's training profile and standardized retention probes.
    /// </summary>
    public sealed class BlindSensProtocol
    {
        public const float MiniBlockDurationSec = 18.0f;
        public const int BlocksPerRound = 4; // ABBA or BAAB

        public BlindSensMode Mode { get; private set; }
        public int RoundIndex { get; private set; }
        public int TotalRounds { get; private set; }
        public int StepInRound { get; private set; } // 0..3
        public float SensA { get; private set; }
        public float SensB { get; private set; }
        public bool IsFinished { get; private set; }
        public bool IsRoundComplete => StepInRound >= BlocksPerRound;
        public WelchTestResult LastRoundTest { get; private set; }
        public float RecommendedOwSens { get; private set; }
        public string LastRoundSummaryPt { get; private set; } = "";

        private readonly int[] _schedule = new int[BlocksPerRound]; // 0 = A, 1 = B
        private readonly List<float> _scoresA = new List<float>(64);
        private readonly List<float> _scoresB = new List<float>(64);
        private float _pair1Diff;
        private float _pair2Diff;
        private int _labelFlip; // hides whether X is A or B
        private float _bracketLow;
        private float _bracketHigh;
        private readonly Random _rng;

        public BlindSensProtocol(int seed = 0)
        {
            _rng = seed != 0 ? new Random(seed) : new Random(Environment.TickCount ^ 0x5A3C);
        }

        public void StartCompareTwo(float sensA, float sensB)
        {
            Mode = BlindSensMode.CompareTwo;
            TotalRounds = 1;
            RoundIndex = 0;
            IsFinished = false;
            SensA = SensitivityScience.QuantizeOw(sensA);
            SensB = SensitivityScience.QuantizeOw(sensB);
            if (Math.Abs(SensA - SensB) < 0.02f)
                SensB = SensitivityScience.QuantizeOw(SensA * 1.15f);
            RecommendedOwSens = SensA;
            SetupRoundSchedule();
        }

        public void StartBracketFinder(float baseOwSens, float dpi)
        {
            Mode = BlindSensMode.BracketFinder;
            TotalRounds = 3;
            RoundIndex = 0;
            IsFinished = false;

            float minSens = SensitivityScience.OwSensFromCm360(SensitivityScience.SafeCm360Max, dpi);
            float maxSens = SensitivityScience.OwSensFromCm360(SensitivityScience.SafeCm360Min, dpi);
            _bracketLow = SensitivityScience.QuantizeOw(Math.Max(minSens, baseOwSens * 0.78f));
            _bracketHigh = SensitivityScience.QuantizeOw(Math.Min(maxSens, baseOwSens * 1.28f));
            if (_bracketHigh - _bracketLow < 0.16f)
            {
                _bracketLow = SensitivityScience.QuantizeOw(Math.Max(0.20f, baseOwSens * 0.85f));
                _bracketHigh = SensitivityScience.QuantizeOw(Math.Min(25.0f, baseOwSens * 1.15f));
            }
            SensA = _bracketLow;
            SensB = _bracketHigh;
            RecommendedOwSens = baseOwSens;
            SetupRoundSchedule();
        }

        private void SetupRoundSchedule()
        {
            StepInRound = 0;
            _scoresA.Clear();
            _scoresB.Clear();
            _pair1Diff = 0f;
            _pair2Diff = 0f;
            LastRoundTest = null;
            LastRoundSummaryPt = "";

            bool startWithA = _rng.NextDouble() < 0.5;
            _labelFlip = _rng.NextDouble() < 0.5 ? 0 : 1;
            // Balanced ABBA or BAAB cancels linear warmup & fatigue drift
            _schedule[0] = startWithA ? 0 : 1;
            _schedule[1] = startWithA ? 1 : 0;
            _schedule[2] = startWithA ? 1 : 0;
            _schedule[3] = startWithA ? 0 : 1;
        }

        public int CurrentConditionIndex => StepInRound < BlocksPerRound ? _schedule[StepInRound] : 0;

        public float CurrentOwSensitivity => CurrentConditionIndex == 0 ? SensA : SensB;

        public string CurrentBlindLabel => ((CurrentConditionIndex ^ _labelFlip) == 0) ? "CONDIÇÃO X" : "CONDIÇÃO Y";

        public BlockSpec BuildCurrentBlockSpec(UserProfile p)
        {
            float baseSens = p != null ? Math.Max(0.15f, p.settings.owSensitivity) : 1.6f;
            float mult = CurrentOwSensitivity / baseSens;
            int pairIdx = StepInRound < 2 ? 0 : 1;
            int seed = 9100 + RoundIndex * 100 + pairIdx * 17; // matched geometry per AB / BA pair!

            var dv = new DifficultyVector();
            dv.SetUniform(0.50f);

            var spec = new BlockSpec
            {
                blockIndex = StepInRound,
                totalBlocks = BlocksPerRound,
                skillId = SkillId.VAL_FLICK_CONFIRM,
                gameAxis = GameAxis.Valorant,
                role = BlockRole.DailyCalibration,
                mode = ExerciseMode.PrecisionClick,
                durationSec = MiniBlockDurationSec,
                initialDifficulty = 0.50f,
                initialDiffVec = dv,
                sensMultiplier = mult,
                isStandardizedProbe = true, // fixed deterministic spawn geometry so A & B face identical difficulty!
                isBlindTest = true,
                deterministicSeed = seed,
                deadlineMs = 1500f,
                focusReasonPt = $"Teste Cego (Rodada {RoundIndex + 1}/{TotalRounds}) • {CurrentBlindLabel}",
                botParams = SkillCatalog.BuildBotParams(SkillId.VAL_FLICK_CONFIRM, dv, null, true, seed)
            };
            return spec;
        }

        public void RecordMiniBlockResult(KinematicSummary k)
        {
            if (IsFinished || StepInRound >= BlocksPerRound) return;

            int cond = _schedule[StepInRound];
            List<float> trialScores = SensitivityScience.ExtractTrialScores(k, skipFirst: 4);
            float blockMean = DspSignal.Mean(trialScores, 0f);

            if (cond == 0) _scoresA.AddRange(trialScores);
            else _scoresB.AddRange(trialScores);

            if (StepInRound < 2) _pair1Diff += (cond == 0 ? blockMean : -blockMean);
            else _pair2Diff += (cond == 0 ? blockMean : -blockMean);

            StepInRound++;
            if (StepInRound >= BlocksPerRound)
                FinalizeRound();
        }

        private void FinalizeRound()
        {
            WelchTestResult w = SensitivityScience.WelchTTest(_scoresA, _scoresB, alpha: 0.05);
            LastRoundTest = w;

            bool consistentPairs = (_pair1Diff * _pair2Diff) > 0f;
            string pStr = w.valid ? $"p = {w.pValue:0.000}" : "amostra insuficiente";
            string ciStr = w.valid ? $"IC 95% [{w.ci95Low:+0.00;-0.00;0.00}; {w.ci95High:+0.00;-0.00;0.00}]" : "";
            string valA = SensitivityScience.QuantizeVal(SensitivityScience.OwToVal(SensA)).ToString("0.000");
            string valB = SensitivityScience.QuantizeVal(SensitivityScience.OwToVal(SensB)).ToString("0.000");

            if (w.valid && w.significant)
            {
                float winSens = w.winner > 0 ? SensA : SensB;
                string winVal = SensitivityScience.QuantizeVal(SensitivityScience.OwToVal(winSens)).ToString("0.000");
                RecommendedOwSens = winSens;
                string pairNote = consistentPairs ? "venceu em ambas as metades (AB e BA)" : "com variação entre metades";
                LastRoundSummaryPt =
                    $"Rodada {RoundIndex + 1}/{TotalRounds} (ABBA/BAAB) — Vencedora estatística: {winSens:0.00} OW ({winVal} Val)\n"
                  + $"A ({SensA:0.00} OW / {valA} Val): {w.meanA:0.00} bits/s (n={w.nA})   vs   B ({SensB:0.00} OW / {valB} Val): {w.meanB:0.00} bits/s (n={w.nB})\n"
                  + $"Welch t({w.df:0.0}) = {w.tStat:+0.00;-0.00;0.00}, {pStr}, {ciStr}, g = {w.hedgesG:+0.00;-0.00;0.00} ({pairNote}).";
            }
            else
            {
                float mid = SensitivityScience.QuantizeOw(0.5f * (SensA + SensB));
                RecommendedOwSens = Mode == BlindSensMode.BracketFinder ? mid : SensA;
                LastRoundSummaryPt =
                    $"Rodada {RoundIndex + 1}/{TotalRounds} (ABBA/BAAB) — Resultado INCONCLUSIVO ({pStr})\n"
                  + $"A ({SensA:0.00} OW / {valA} Val): {w.meanA:0.00} bits/s (n={w.nA})   vs   B ({SensB:0.00} OW / {valB} Val): {w.meanB:0.00} bits/s (n={w.nB})\n"
                  + (w.valid ? $"Welch t({w.df:0.0}) = {w.tStat:+0.00;-0.00;0.00}, {ciStr} — diferença dentro da margem de ruído." : "Poucos flicks válidos após descartar os 4 transientes iniciais.");
            }

            if (Mode == BlindSensMode.CompareTwo || RoundIndex + 1 >= TotalRounds)
            {
                IsFinished = true;
            }
        }

        public bool AdvanceToNextBracketRound()
        {
            if (Mode != BlindSensMode.BracketFinder || IsFinished || !IsRoundComplete)
                return false;

            float span = Math.Max(0.08f, _bracketHigh - _bracketLow);
            if (LastRoundTest != null && LastRoundTest.significant)
            {
                if (LastRoundTest.winner > 0)
                    _bracketHigh = SensitivityScience.QuantizeOw(_bracketLow + span * 0.62f);
                else
                    _bracketLow = SensitivityScience.QuantizeOw(_bracketHigh - span * 0.62f);
            }
            else
            {
                // Inconclusive round -> narrow symmetrically around midpoint
                float mid = 0.5f * (_bracketLow + _bracketHigh);
                _bracketLow = SensitivityScience.QuantizeOw(mid - span * 0.32f);
                _bracketHigh = SensitivityScience.QuantizeOw(mid + span * 0.32f);
            }

            if (_bracketHigh - _bracketLow < 0.06f)
            {
                float mid = 0.5f * (_bracketLow + _bracketHigh);
                _bracketLow = SensitivityScience.QuantizeOw(Math.Max(0.15f, mid - 0.03f));
                _bracketHigh = SensitivityScience.QuantizeOw(Math.Min(25.0f, mid + 0.03f));
            }

            RoundIndex++;
            SensA = _bracketLow;
            SensB = _bracketHigh;
            SetupRoundSchedule();
            return true;
        }
    }

    /// <summary>
    /// True mousepad DPI calibrator from raw 1:1 sensor counts over a physical ruler distance (cm).
    /// </summary>
    public sealed class DpiCalibrator
    {
        public bool IsRecording { get; private set; }
        public float TargetDistanceCm { get; private set; } = 10.0f;
        public int LiveSumDx { get; private set; }
        public int LiveSumDy { get; private set; }
        public float LiveCounts => (float)Math.Sqrt((double)LiveSumDx * LiveSumDx + (double)LiveSumDy * LiveSumDy);
        public IReadOnlyList<DpiSweepResult> Sweeps => _sweeps;

        private readonly List<DpiSweepResult> _sweeps = new List<DpiSweepResult>(8);

        public void CancelSweep()
        {
            IsRecording = false;
            LiveSumDx = 0;
            LiveSumDy = 0;
        }

        public void ResetAll()
        {
            CancelSweep();
            _sweeps.Clear();
        }

        public void BeginSweep(float distanceCm)
        {
            TargetDistanceCm = Math.Max(3.0f, Math.Min(60.0f, distanceCm));
            LiveSumDx = 0;
            LiveSumDy = 0;
            IsRecording = true;
        }

        public void AddRawDelta(int dx, int dy)
        {
            if (!IsRecording) return;
            LiveSumDx += dx;
            LiveSumDy += dy;
        }

        public DpiSweepResult FinishSweep()
        {
            IsRecording = false;
            double total = Math.Sqrt((double)LiveSumDx * LiveSumDx + (double)LiveSumDy * LiveSumDy);
            double inches = TargetDistanceCm / 2.54;
            float dpi = inches > 0.01 ? (float)(total / inches) : 0f;
            float skew = Math.Abs(LiveSumDx) > 0 ? (float)Math.Abs(LiveSumDy) / Math.Abs(LiveSumDx) : 99f;

            var res = new DpiSweepResult
            {
                sumDx = LiveSumDx,
                sumDy = LiveSumDy,
                totalCounts = (float)total,
                distanceCm = TargetDistanceCm,
                measuredDpi = dpi,
                verticalSkewRatio = skew
            };

            if (total < 100.0)
            {
                res.valid = false;
                res.tooShort = true;
                res.messagePt = $"Movimento muito curto ({total:0} counts). Deslize o mouse por toda a distância ({TargetDistanceCm:0.#} cm).";
                return res;
            }

            if (skew > 0.25f)
            {
                res.valid = false;
                res.skewed = true;
                res.messagePt = $"Desvio vertical alto ({skew:P0}). Mantenha o mouse alinhado horizontalmente na régua e repita.";
                return res;
            }

            res.valid = true;
            res.messagePt = $"Leitura válida: {dpi:0} DPI reais ({total:0} counts em {TargetDistanceCm:0.#} cm).";
            _sweeps.Add(res);
            return res;
        }

        public float MeanMeasuredDpi
        {
            get
            {
                if (_sweeps.Count == 0) return 0f;
                double sum = 0.0;
                for (int i = 0; i < _sweeps.Count; i++) sum += _sweeps[i].measuredDpi;
                return (float)(sum / _sweeps.Count);
            }
        }

        public float RepeatabilityCvPct
        {
            get
            {
                if (_sweeps.Count < 2) return 0f;
                var vals = new List<float>(_sweeps.Count);
                for (int i = 0; i < _sweeps.Count; i++) vals.Add(_sweeps[i].measuredDpi);
                float mean = MeanMeasuredDpi;
                return mean > 1f ? (DspSignal.StdDevSample(vals) / mean) * 100f : 0f;
            }
        }
    }
}
