using System;
using System.Globalization;

namespace Kinesis.Core
{
    // Within one ordinary block only. Do not infer a trait, a cause or learning.
    [Serializable]
    public sealed class RecoveryReading
    {
        public bool measured, decline;
        public float earlyOutput, lateOutput, earlyError, lateError;

        public string Comparison(SkillId id)
        {
            if (!measured || !decline) return "";
            string Percent(float value) => Math.Round(100 * value) + "%";
            string Rate(float value) => value.ToString("0.00",CultureInfo.InvariantCulture).Replace('.',',');
            string unit = id == SkillId.SHARED_SWITCH_BURST ? "abates/s" : "acertos/s";
            string output = SkillCatalog.IsTrack(id) ?
                $"contato {Percent(earlyOutput)} → {Percent(lateOutput)}" :
                $"{unit} {Rate(earlyOutput)} → {Rate(lateOutput)}";
            return $"Início e fim    /    {output}    •    {SkillExecution.Label(id)} {Percent(earlyError)} → {Percent(lateError)}";
        }
    }

    // Conservative envelope of the actual staircase. A late window must not be
    // harder on ANY axis than the easiest setting on that axis in the first half.
    public sealed class RecoveryDifficulty
    {
        private readonly DifficultyVector floor;
        private readonly float midpoint;
        public bool Comparable { get; private set; } = true;

        public RecoveryDifficulty(float duration, DifficultyVector start)
        {
            floor = start.Clone();
            midpoint = duration / 2;
        }

        public void Observe(float start, float end, DifficultyVector d)
        {
            if (end <= start) return;
            if (start < midpoint)
            {
                floor.sizeDiff = Math.Min(floor.sizeDiff,d.sizeDiff);
                floor.speedDiff = Math.Min(floor.speedDiff,d.speedDiff);
                floor.entropyDiff = Math.Min(floor.entropyDiff,d.entropyDiff);
            }
            if (end > midpoint)
                Comparable &= d.sizeDiff <= floor.sizeDiff + 0.0001f &&
                              d.speedDiff <= floor.speedDiff + 0.0001f &&
                              d.entropyDiff <= floor.entropyDiff + 0.0001f;
        }
    }

    public static class RecoveryCheck
    {
        public static bool Eligible(BlockSpec b) => !b.individualStudy && b.role == BlockRole.AdaptiveCore &&
            !b.isStandardizedProbe && !b.isBlindTest && b.challengeTier == ChallengeTier.AtLevel &&
            Math.Abs(b.sensMultiplier - 1) < 0.001f && b.doseChangeSec == 0 &&
            b.doseReason == DoseReason.Standard && b.durationSec >= 60 &&
            SkillExecution.Label(b.skillId).Length > 0;

        // Four fixed quarters and a single decision at the end. No rolling search
        // for the best baseline or the worst pair. Rates are correlated, not p-values.
        public static RecoveryReading Evaluate(SkillId id, float duration, KinematicSummary[] q)
        {
            var result = new RecoveryReading();
            if (q == null || q.Length != 4 || !(duration >= 60)) return result;
            bool track = SkillCatalog.IsTrack(id);
            bool switching = id == SkillId.SHARED_SWITCH_BURST;
            float seconds = duration / 4;
            var output = new float[4];
            var error = new float[4];
            var accuracy = new float[4];
            for (int i = 0; i < 4; i++)
            {
                var k = q[i];
                if (!SkillExecution.TryMeasure(id,k,out error[i])) return result;
                if (track || switching)
                {
                    if (k.eligibleSeconds < seconds * 0.80f || k.firingSeconds < 0.8f * k.eligibleSeconds)
                        return result;
                }
                else if (k.shots < 12) return result;
                output[i] = track ? k.timeOnTarget : (switching ? k.kills : k.hits) / seconds;
                bool first = !track && !switching && id != SkillId.OW_PROJECTILE_LEAD && id != SkillId.VAL_BURST_RECOIL;
                if (first && k.firstClicks < 10) return result;
                accuracy[i] = first ? k.firstAccuracy : k.accuracy;
                if (!(accuracy[i] >= 0 && accuracy[i] <= 1 && output[i] >= 0 && (!track || output[i] <= 1)))
                    return result;
            }
            float baseline = result.earlyOutput = (output[0] + output[1]) / 2;
            float initialError = result.earlyError = (error[0] + error[1]) / 2;
            result.lateOutput = (output[2] + output[3]) / 2;
            result.lateError = (error[2] + error[3]) / 2;
            result.measured = true;

            if (baseline <= 0 || Math.Abs(output[0] - output[1]) > (track ? 0.12f : 0.25f * baseline) ||
                Math.Abs(error[0] - error[1]) > 0.15f) return result;
            float precision = (accuracy[0] + accuracy[1]) / 2;
            for (int i = 2; i < 4; i++)
            {
                if (error[i] < initialError + 0.08f) return result;
                if (track)
                {
                    if (output[i] > baseline - 0.09f) return result;
                }
                else if (output[i] > 0.86f * baseline || accuracy[i] > precision - 0.03f)
                    return result;
            }
            result.decline = true;
            return result;
        }
    }

    [Serializable]
    public sealed class RestRecord
    {
        public float baselineSec, scheduledSec, elapsedSec, advancedSec, addedSec;
        public int requestedSec;
        public int sourceIndex = -1;
        public bool skipped, focusLost;
        public bool Modified => advancedSec > 0 || addedSec > 0 || focusLost || scheduledSec < baselineSec;
    }

    // Only reallocate existing seconds. A manual extension is always explicit.
    public sealed class RestSchedule
    {
        public const int ManualSeconds = 15;
        private const int Advance = 10;
        private readonly SessionPlan plan;
        private readonly bool automatic;
        private readonly float[] used;
        public RestRecord Current { get; private set; }
        public string Message { get; private set; }
        public string Insight { get; private set; }

        public RestSchedule(SessionPlan plan, UserSettings settings)
        {
            this.plan = plan;
            used = new float[plan.blocks.Count];
            automatic = !plan.individualStudy && !settings.fixedRestTimes && !settings.allowSensVariability &&
                !plan.blocks.Exists(b => b.doseChangeSec != 0 || b.doseArmSec != 0 ||
                    b.doseReason != DoseReason.Standard || b.role == BlockRole.MotorVariability || b.isBlindTest);
        }

        private static bool Practice(BlockSpec b) => !b.isStandardizedProbe && !b.isBlindTest &&
            (b.role == BlockRole.AdaptiveCore || b.role == BlockRole.OverloadPush);

        private int FindSource(int index)
        {
            if (!automatic) return -1;
            // No move across a check, from the final block, or out of a used reserve.
            for (int j = index + 1; j < used.Length - 1; j++)
            {
                if (!Practice(plan.blocks[j]) || !Practice(plan.blocks[j+1])) break;
                if (AdaptiveCoach.RestSeconds(j,used.Length) >= 30)
                    return used[j] == 0 ? j : -1;
            }
            return -1;
        }

        public RestRecord Begin(BlockResult block)
        {
            int i = block.blockIndex;
            if (Current != null || i < 0 || i >= used.Length-1) throw new InvalidOperationException();
            int normal = AdaptiveCoach.RestSeconds(i,used.Length);
            var rest = new RestRecord { baselineSec = normal, scheduledSec = normal - used[i] };
            Current = block.rest = rest;
            Insight = block.insightPt;
            Message = used[i] > 0 ? $"Pausa longa   •   {used[i]:0.#} s já usados antes" : "";
            if (block.recovery == null || !block.recovery.measured || !block.recovery.decline ||
                !block.completedFull || block.settingsChanged || block.focusLostInterrupted || block.pausedDuringPractice ||
                !block.kinematics.qualified || !RecoveryCheck.Eligible(plan.blocks[i]) ||
                block.skillId != plan.blocks[i].skillId || block.role != BlockRole.AdaptiveCore) return rest;

            Insight += "\n" + block.recovery.Comparison(block.skillId);
            if (normal < 30) rest.sourceIndex = FindSource(i);
            if (rest.sourceIndex >= 0)
            {
                rest.scheduledSec += Advance;
                Message = $"Queda repetida   •   {Advance} s adiantados da pausa após o bloco {rest.sourceIndex+1}";
            }
            else if (used[i] > 0) Message = $"Queda repetida   •   {used[i]:0.#} s desta pausa já foram usados";
            else Message = normal >= 30 ? "Queda repetida   •   Aproveite esta pausa para descansar" :
                "Queda repetida   •   Se precisar, acrescente 15 s à sessão";
            return rest;
        }

        public void Finish(float remaining)
        {
            var r = Current;
            if (r == null) return;
            float total = r.scheduledSec + r.requestedSec;
            r.elapsedSec = Math.Max(0, total - Math.Max(0,remaining));
            r.skipped = remaining > 0;
            r.addedSec = Math.Max(0, r.elapsedSec - r.scheduledSec);
            if (r.sourceIndex >= 0)
            {
                r.advancedSec = Math.Min(Advance, Math.Max(0, r.elapsedSec - r.baselineSec));
                used[r.sourceIndex] = r.advancedSec;
            }
            Current = null;
        }

        public static string Summary(SessionRecord session)
        {
            float elapsed = 0, advanced = 0, added = 0;
            int checkedBlocks = 0, drops = 0;
            foreach (var b in session.blockResults)
            {
                if (b.recovery != null && b.recovery.measured)
                {
                    checkedBlocks++;
                    if (b.recovery.decline) drops++;
                }
                if (b.rest == null) continue;
                elapsed += b.rest.elapsedSec;
                advanced += b.rest.advancedSec;
                added += b.rest.addedSec;
            }
            string line = $"Intervalos    {elapsed:0.#} s";
            if (advanced > 0) line += $"   •   {advanced:0.#} s adiantados";
            if (added > 0) line += $"   •   +{added:0.#} s manuais";
            if (checkedBlocks > 0) line += $"   •   Queda repetida em {drops}/{checkedBlocks} blocos avaliáveis";
            else line += "   •   Sem trechos comparáveis para avaliar queda";
            return line;
        }
    }
}
