using System;
using System.Collections.Generic;
using System.Globalization;

namespace Kinesis.Core
{
    /// <summary>
    /// Within-session warning for a change of execution, never a physiological diagnosis.
    /// Evaluate disjoint windows in one block, or comparable repeats of the same exercise.
    /// </summary>
    public sealed class SessionFatigueTracker
    {
        public const int MinFlicksPerRun = 8;
        public const int MinRunsForTrend = 4;
        public const float DurationWeight = 0.50f;
        public const float FullFatigueRise = 0.30f;
        public const float DecliningScore = 0.40f;
        public const float FatiguedScore = 0.80f;

        private readonly List<float> _badness = new List<float>(16);
        private readonly Dictionary<SkillId, List<float>> _byTask = new Dictionary<SkillId, List<float>>();
        private readonly Dictionary<SkillId, float> _levels = new Dictionary<SkillId, float>();
        public FatigueReport Current { get; private set; } = new FatigueReport();

        public void Reset()
        {
            _badness.Clear();
            _byTask.Clear();
            _levels.Clear();
            Current = new FatigueReport();
        }

        public FatigueReport AddBlock(BlockResult r)
        {
            Current = new FatigueReport();
            if (r == null || !r.completedFull || r.settingsChanged || r.focusLostInterrupted ||
                r.kinematics == null || !r.kinematics.qualified || r.role != BlockRole.AdaptiveCore ||
                !SkillCatalog.TimedClick(r.skillId) || Math.Abs(r.sensMultiplier - 1) > 0.001f) return Current;
            var k = r.kinematics;
            if (k.dspStationaryFlicks < MinFlicksPerRun || k.firstClickMs < 40 || k.firstClickMs >= 3000)
                return Current;
            if (!_byTask.TryGetValue(r.skillId, out var costs) || Math.Abs(r.startDifficulty - _levels[r.skillId]) > 0.035f)
            {
                costs = _byTask[r.skillId] = new List<float>();
                _levels[r.skillId] = r.startDifficulty;
            }
            costs.Add(k.dspPrimaryErrorRate + DurationWeight * k.firstClickMs / 1000f);
            var windows = k.comparableFlickCosts;
            Current = Evaluate(windows != null && windows.Count >= MinRunsForTrend ? windows : costs);
            return Current;
        }

        public FatigueReport AddMeasurement(int nFlicks, float overshootRate, float meanFlickMs)
        {
            if (nFlicks >= MinFlicksPerRun)
            {
                float badness = Math.Max(0f, overshootRate) + DurationWeight * Math.Max(0f, meanFlickMs) / 1000f;
                _badness.Add(badness);
            }
            Current = Evaluate(_badness);
            return Current;
        }

        private static FatigueReport Evaluate(List<float> _badness)
        {
            int n = _badness.Count;
            if (n < MinRunsForTrend)
                return new FatigueReport { level = "fresh", evaluatedRuns = n };

            float slope = DspSignal.TheilSenSlope(_badness);
            float scale = Math.Max(0.15f, DspSignal.Median(_badness, 0.30f));
            float relSlope = slope / scale;
            float rise = relSlope * (n - 1);
            float score = Clamp01(rise / FullFatigueRise);

            string level = "fresh";
            string reason = "";
            if (score >= FatiguedScore)
            {
                level = "fatigued";
                reason = "Execução em queda neste exercício. Se estiver cansado, faça uma pausa.";
            }
            else if (score >= DecliningScore)
            {
                level = "declining";
                reason = "Leve queda de execução. Relaxe a mão no intervalo.";
            }

            return new FatigueReport
            {
                fatigueIndex = score,
                isFatigued = score >= FatiguedScore,
                level = level,
                slopePerRun = relSlope,
                evaluatedRuns = n,
                reactionDriftPct = rise * 100f,
                reasonPt = reason
            };
        }

        public static FatigueReport EvaluateSession(IReadOnlyList<BlockResult> results)
        {
            var tracker = new SessionFatigueTracker();
            var strongest = new FatigueReport();
            if (results == null) return strongest;
            for (int i = 0; i < results.Count; i++)
            {
                var current = tracker.AddBlock(results[i]);
                if (current.fatigueIndex <= strongest.fatigueIndex) continue;
                strongest = current;
                if (!string.IsNullOrEmpty(strongest.reasonPt))
                    strongest.reasonPt = SkillCatalog.GetMeta(results[i].skillId).NamePt + " • " + strongest.reasonPt;
            }
            return strongest;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }

    public enum CheckInQuestion
    {
        Feeling = 0,
        Energy = 1
    }

    public sealed class CheckInAnswerStat
    {
        public int answer; // 1..3
        public int days;
        public int runs;
        public bool hasChange;
        public float change; // e.g. +0.05 = +5% vs +-14d usual
        public bool hasSpread;
        public float standardError;
        public bool isOutsideNoise => hasChange && hasSpread && Math.Abs(change) > standardError;
    }

    public sealed class CheckInStandout
    {
        public CheckInQuestion question;
        public int answer;
        public int days;
        public float change;
        public float standardError;
        public string summaryPt = "";
    }

    public sealed class CheckInReport
    {
        public CheckInRecord today;
        public readonly CheckInAnswerStat[] feeling = new CheckInAnswerStat[3];
        public readonly CheckInAnswerStat[] energy = new CheckInAnswerStat[3];
        public int checkedInDays;
        public CheckInStandout standout;
    }

    /// <summary>
    /// Optional 2-click energy & state check-in compared against the player's own +/-14-day rolling baseline
    /// aggregated strictly at the training-day level (never inflating N with multiple blocks on the same day).
    /// </summary>
    public static class CheckInAnalyzer
    {
        public const int UsualWindowDays = 14;
        public const int UsualMinDays = 3;
        public const int StandoutMinDays = 3;
        public const float StandoutMinChange = 0.03f;
        private const int MaxStoredCheckIns = 400;
        private const int MaxStoredDailyPerf = 1500;

        /// <summary>
        /// Training day rolls over at 04:00 local time so late-night sessions stay on the same evening.
        /// </summary>
        public static string TrainingDayKey(DateTime localTime)
        {
            return localTime.AddHours(-4).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public static CheckInRecord GetToday(UserProfile p, DateTime localNow)
        {
            if (p == null || p.checkIns == null) return null;
            string day = TrainingDayKey(localNow);
            for (int i = p.checkIns.Count - 1; i >= 0; i--)
            {
                if (string.Equals(p.checkIns[i].dayKey, day, StringComparison.Ordinal))
                    return p.checkIns[i];
            }
            return null;
        }

        public static CheckInRecord SaveCheckIn(UserProfile p, int feeling, int energy, DateTime localNow)
        {
            if (p == null) return null;
            if (p.checkIns == null) p.checkIns = new List<CheckInRecord>();
            if (p.dailyPerformance == null) p.dailyPerformance = new List<DailyPerfRecord>();

            int f = Math.Max(0, Math.Min(3, feeling));
            int e = Math.Max(0, Math.Min(3, energy));
            string day = TrainingDayKey(localNow);

            CheckInRecord latest = GetToday(p, localNow);
            CheckInRecord active;
            if (latest != null && !latest.lockedByRun)
            {
                latest.feeling = f;
                latest.energy = e;
                latest.timestampTicks = localNow.Ticks;
                active = latest;
            }
            else
            {
                active = new CheckInRecord
                {
                    timestampTicks = localNow.Ticks,
                    dayKey = day,
                    feeling = f,
                    energy = e,
                    lockedByRun = false
                };
                p.checkIns.Add(active);
                while (p.checkIns.Count > MaxStoredCheckIns)
                    p.checkIns.RemoveAt(0);
            }

            // Backfill earlier runs today that had no check-in yet so checking in mid-day still covers the day
            for (int i = 0; i < p.dailyPerformance.Count; i++)
            {
                var perf = p.dailyPerformance[i];
                if (!string.Equals(perf.dayKey, day, StringComparison.Ordinal)) continue;
                if (perf.feeling == 0 && f > 0) perf.feeling = f;
                if (perf.energy == 0 && e > 0) perf.energy = e;
            }
            return active;
        }

        public static void RecordBlockPerformance(UserProfile p, BlockResult r, DateTime localNow)
        {
            if (p == null || r == null || !r.completedFull || r.settingsChanged || r.focusLostInterrupted || r.kinematics == null || !r.kinematics.qualified)
                return;
            if (r.role == BlockRole.MotorVariability || r.role == BlockRole.OverloadPush || r.role == BlockRole.TransferCheck)
                return;

            if (p.dailyPerformance == null) p.dailyPerformance = new List<DailyPerfRecord>();
            string day = TrainingDayKey(localNow);

            CheckInRecord today = GetToday(p, localNow);
            int f = today != null ? today.feeling : 0;
            int e = today != null ? today.energy : 0;
            if (today != null) today.lockedByRun = true;

            float target = Math.Max(0.20f, SkillCatalog.GetMeta(r.skillId).TargetSuccessRate);
            float ratio = r.kinematics.successRate / target;
            if (ratio < 0.1f) ratio = 0.1f;
            else if (ratio > 2.0f) ratio = 2.0f;

            p.dailyPerformance.Add(new DailyPerfRecord
            {
                timestampTicks = localNow.Ticks,
                dayKey = day,
                feeling = f,
                energy = e,
                perfRatio = ratio
            });
            while (p.dailyPerformance.Count > MaxStoredDailyPerf)
                p.dailyPerformance.RemoveAt(0);
        }

        public static CheckInReport Analyze(UserProfile p, DateTime localNow)
        {
            var report = new CheckInReport { today = GetToday(p, localNow) };
            for (int a = 0; a < 3; a++)
            {
                report.feeling[a] = new CheckInAnswerStat { answer = a + 1 };
                report.energy[a] = new CheckInAnswerStat { answer = a + 1 };
            }
            if (p == null || p.dailyPerformance == null || p.dailyPerformance.Count == 0)
                return report;

            // 1. Aggregate all valid runs per training day (one datum per day for the +/-14d usual baseline)
            var daySums = new Dictionary<string, double>();
            var dayCounts = new Dictionary<string, int>();
            var dayDates = new Dictionary<string, DateTime>();
            var checkedInDaySet = new HashSet<string>();

            // Per (question, answer, dayKey) sums & counts
            var feelDaySums = new Dictionary<(int, string), double>();
            var feelDayCounts = new Dictionary<(int, string), int>();
            var energyDaySums = new Dictionary<(int, string), double>();
            var energyDayCounts = new Dictionary<(int, string), int>();

            for (int i = 0; i < p.dailyPerformance.Count; i++)
            {
                DailyPerfRecord rec = p.dailyPerformance[i];
                if (string.IsNullOrEmpty(rec.dayKey)) continue;
                if (!DateTime.TryParseExact(rec.dayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                    continue;

                dayDates[rec.dayKey] = dt;
                daySums[rec.dayKey] = (daySums.TryGetValue(rec.dayKey, out double s) ? s : 0.0) + rec.perfRatio;
                dayCounts[rec.dayKey] = (dayCounts.TryGetValue(rec.dayKey, out int c) ? c : 0) + 1;

                if (rec.feeling >= 1 && rec.feeling <= 3)
                {
                    checkedInDaySet.Add(rec.dayKey);
                    var key = (rec.feeling, rec.dayKey);
                    feelDaySums[key] = (feelDaySums.TryGetValue(key, out double fs) ? fs : 0.0) + rec.perfRatio;
                    feelDayCounts[key] = (feelDayCounts.TryGetValue(key, out int fc) ? fc : 0) + 1;
                }
                if (rec.energy >= 1 && rec.energy <= 3)
                {
                    checkedInDaySet.Add(rec.dayKey);
                    var key = (rec.energy, rec.dayKey);
                    energyDaySums[key] = (energyDaySums.TryGetValue(key, out double es) ? es : 0.0) + rec.perfRatio;
                    energyDayCounts[key] = (energyDayCounts.TryGetValue(key, out int ec) ? ec : 0) + 1;
                }
            }

            report.checkedInDays = checkedInDaySet.Count;

            var dayMeans = new Dictionary<string, double>(daySums.Count);
            foreach (var kv in daySums)
                dayMeans[kv.Key] = kv.Value / Math.Max(1, dayCounts[kv.Key]);

            void EvaluateQuestion(
                CheckInQuestion q,
                CheckInAnswerStat[] stats,
                Dictionary<(int, string), double> qSums,
                Dictionary<(int, string), int> qCounts)
            {
                for (int ans = 1; ans <= 3; ans++)
                {
                    var deltas = new List<float>();
                    int totalRuns = 0;

                    foreach (var kv in qSums)
                    {
                        if (kv.Key.Item1 != ans) continue;
                        string dk = kv.Key.Item2;
                        DateTime dt = dayDates[dk];
                        double ansMean = kv.Value / Math.Max(1, qCounts[kv.Key]);

                        // Compare against all OTHER training days within +/-14 days
                        double otherSum = 0.0;
                        int otherDays = 0;
                        foreach (var o in dayMeans)
                        {
                            if (string.Equals(o.Key, dk, StringComparison.Ordinal)) continue;
                            double gapDays = Math.Abs((dayDates[o.Key] - dt).TotalDays);
                            if (gapDays <= UsualWindowDays)
                            {
                                otherSum += o.Value;
                                otherDays++;
                            }
                        }

                        if (otherDays < UsualMinDays) continue;
                        double usual = otherSum / otherDays;
                        double relDelta = (ansMean - usual) / Math.Max(0.10, usual);
                        deltas.Add((float)relDelta);
                        totalRuns += qCounts[kv.Key];
                    }

                    CheckInAnswerStat st = stats[ans - 1];
                    st.days = deltas.Count;
                    st.runs = totalRuns;
                    if (deltas.Count > 0)
                    {
                        st.hasChange = true;
                        st.change = DspSignal.Mean(deltas, 0f);
                    }
                    if (deltas.Count >= 2)
                    {
                        st.hasSpread = true;
                        st.standardError = DspSignal.StdDevSample(deltas) / (float)Math.Sqrt(deltas.Count);
                    }

                    if (st.days >= StandoutMinDays && st.isOutsideNoise && Math.Abs(st.change) >= StandoutMinChange)
                    {
                        if (report.standout == null || Math.Abs(st.change) > Math.Abs(report.standout.change))
                        {
                            report.standout = new CheckInStandout
                            {
                                question = q,
                                answer = ans,
                                days = st.days,
                                change = st.change,
                                standardError = st.standardError,
                                summaryPt = $"{LabelPt(q, ans)}: {st.change * 100f:+0.0;-0.0;0.0}% ± {st.standardError * 100f:0.0}% vs. sua média (±14d, {st.days} dias)"
                            };
                        }
                    }
                }
            }

            EvaluateQuestion(CheckInQuestion.Feeling, report.feeling, feelDaySums, feelDayCounts);
            EvaluateQuestion(CheckInQuestion.Energy, report.energy, energyDaySums, energyDayCounts);

            return report;
        }

        public static string LabelPt(CheckInQuestion q, int answer)
        {
            if (q == CheckInQuestion.Energy)
            {
                return answer == 1 ? "Energia baixa" : (answer == 2 ? "Energia normal" : "Energia alta");
            }
            return answer == 1 ? "Estado cansado" : (answer == 2 ? "Estado ok" : "Estado ótimo");
        }
    }

    /// <summary>
    /// Pacote 2 honest psychometrics:
    /// 1) Detrended session-to-session measurement noise Spread (+/-1 SD = SD(first diffs) / sqrt(2)),
    ///    which stays unbiased even while the player is steadily improving.
    /// 2) Cross-session Carry-over: fraction of within-session gain (priorEnd - priorOpening)
    ///    still retained on the next eligible session later at the next opening calibration (value - priorOpening).
    /// </summary>
    public sealed class ProbeSpreadCarryOverReport
    {
        public int sampleCount;
        public bool hasSpread;
        public float spreadAbs;
        public float spreadPct;

        public int delayedPairs;
        public int gainPairs;
        public bool hasCarryOver;
        public float carryOverRatio;      // 1.0 = 100% of within-session gain carried over on the next eligible session later
        public float meanDelayedDeltaPct; // mean (value - priorOpening) / priorOpening across all delayed pairs
    }

    public static class ProbeRetentionAnalyzer
    {
        public const int MinProbesForSpread = 4;
        public const int MinGainPairsForCarryOver = 2;

        public static ProbeSpreadCarryOverReport Compute(IReadOnlyList<RetentionProbeRecord> series)
        {
            var rep = new ProbeSpreadCarryOverReport();
            if (series == null || series.Count == 0) return rep;

            rep.sampleCount = series.Count;

            // 1) Detrended noise spread: SD(y[i] - y[i-1]) / sqrt(2)
            if (series.Count >= MinProbesForSpread)
            {
                var diffs = new List<float>(series.Count - 1);
                double sumVal = 0.0;
                for (int i = 0; i < series.Count; i++)
                {
                    sumVal += series[i].value;
                    if (i > 0) diffs.Add(series[i].value - series[i - 1].value);
                }
                double meanVal = sumVal / series.Count;
                float diffSd = DspSignal.StdDevSample(diffs);
                rep.spreadAbs = (float)(diffSd / Math.Sqrt(2.0));
                rep.spreadPct = meanVal > 1e-4 ? (float)(rep.spreadAbs / meanVal) : 0f;
                rep.hasSpread = true;
            }

            // 2) Cross-session carry-over on delayed (on the next eligible session) rechecks
            double deltaPctSum = 0.0;
            double carrySum = 0.0;
            for (int i = 0; i < series.Count; i++)
            {
                RetentionProbeRecord h = series[i];
                if (!h.delayed || h.speedAccuracyTrade || h.priorOpening <= 0.01f) continue;

                rep.delayedPairs++;
                deltaPctSum += (h.value - h.priorOpening) / h.priorOpening;

                float withinGain = h.priorEnd - h.priorOpening;
                if (withinGain >= 0.005f)
                {
                    float retained = h.value - h.priorOpening;
                    float ratio = retained / withinGain;
                    if (ratio < -1.0f) ratio = -1.0f;
                    else if (ratio > 2.0f) ratio = 2.0f;
                    carrySum += ratio;
                    rep.gainPairs++;
                }
            }

            if (rep.delayedPairs > 0)
                rep.meanDelayedDeltaPct = (float)(deltaPctSum / rep.delayedPairs);

            if (rep.gainPairs >= MinGainPairsForCarryOver)
            {
                rep.hasCarryOver = true;
                rep.carryOverRatio = (float)(carrySum / rep.gainPairs);
            }

            return rep;
        }

        public static string FormatSummaryPt(IReadOnlyList<RetentionProbeRecord> series, bool isTrack)
        {
            ProbeSpreadCarryOverReport r = Compute(series);
            string spreadStr = r.hasSpread
                ? (isTrack
                    ? $"Variação ±{r.spreadAbs * 100f:0.0} p.p. (±{r.spreadPct * 100f:0.0}%)"
                    : $"Variação ±{r.spreadAbs:0.00} ac/s (±{r.spreadPct * 100f:0.0}%)")
                : $"Variação    {r.sampleCount}/{MinProbesForSpread} aberturas";

            // Ratios to a tiny within-session gain amplify noise. Report
            // the observed opening change, not a percentage "consolidated".
            string carryStr = r.delayedPairs>=3 ?
                $"Entre aberturas {r.meanDelayedDeltaPct*100f:+0.0;-0.0;0.0}% em média ({r.delayedPairs} pares)" :
                $"Mudança entre dias    {r.delayedPairs}/3 pares";

            return $"{spreadStr}    •    {carryStr}";
        }
    }
}
