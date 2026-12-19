using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public static partial class AdaptiveCoach
    {
        public const int FirstDoseLook = DoseStudy.FirstLook;
        public const int BatchTrials = DoseStudy.LastLook;
        private const int PreferenceDays = 28;
        private const int StudyDays = 180;

        public static List<SkillId> DoseFocusChoices(TrainingFocus focus)
        {
            bool mixed=focus==TrainingFocus.Mixed;
            var choices=new List<SkillId>();
            if (focus!=TrainingFocus.Overwatch)
                for (int i=0;i<Val.Length;i++) choices.Add(RotatingSkill(true,i,mixed));
            if (focus!=TrainingFocus.Valorant)
                for (int i=0;i<Ow.Length-(mixed ? 1 : 0);i++) choices.Add(RotatingSkill(false,i,mixed));
            return choices;
        }

        // A sparse rotating check can take over a year to supply a single study.
        // Only concentrate it when requested. Keep one pair in three for the rest
        // of the rotation and finish the previous pair if settings changed.
        private static SkillId ScheduledSkill(UserProfile p, bool val, int cycle, bool mixed, bool baseline, int index)
        {
            if (!baseline)
            {
                int position = mixed ? (val ? 2 : 3) : 1;
                var prior=p.retentionProbes.FindLast(h => h.role==BlockRole.SkillCheck && h.sessionIndex==index-1 &&
                    h.focus==p.settings.trainingFocus && h.checkPosition==position && h.protocol==Protocol);
                if (prior!=null) return prior.skillId;
            }
            int choice=p.settings.doseFocusSkill;
            if (choice>0 && !p.settings.fixedPracticeTime)
            {
                var skills=new List<SkillId>();
                for (int i=0;i<(val ? Val.Length : Ow.Length-(mixed ? 1 : 0));i++)
                    skills.Add(RotatingSkill(val,i,mixed));
                var focus=(SkillId)(choice-1);
                if (skills.Remove(focus))
                    return cycle%3==2 ? skills[(cycle/3)%skills.Count] : focus;
            }
            return RotatingSkill(val,cycle,mixed);
        }

        private static void ApplyDosePlan(UserProfile p, SessionPlan plan, int minutes)
        {
            bool mixed = p.settings.trainingFocus == TrainingFocus.Mixed;
            bool baseline = mixed ? plan.sessionIndex % 3 == 2 : plan.sessionIndex % 2 == 1;
            var tested = new HashSet<SkillId>();
            foreach (var b in plan.blocks)
                if (b.isStandardizedProbe) tested.Add(b.skillId);

            // Reserve both sides of the exchange in the same game. Shared skills
            // follow their scheduled lane. Prefer unmeasured practice as reserve.
            for (int lane = 0; lane < (mixed ? 2 : 1); lane++)
            {
                var donors = new List<BlockSpec>();
                foreach (var b in plan.blocks)
                    if (b.role == BlockRole.AdaptiveCore && !tested.Contains(b.skillId) &&
                        b.challengeTier == ChallengeTier.AtLevel && (!mixed || b.blockIndex % 2 == lane))
                        donors.Add(b);
                // Only in an explicitly focused rotation, an ordinary practice
                // block of the daily reference may balance the exchange. Its
                // assessment is untouched and its changed dose is not evidence.
                bool referenceBalance=false;
                if (donors.Count==0 && baseline && p.settings.doseFocusSkill>0)
                {
                    var daily=plan.blocks[lane].skillId;
                    foreach (var b in plan.blocks)
                        if (b.role==BlockRole.AdaptiveCore && b.skillId==daily &&
                            b.challengeTier==ChallengeTier.AtLevel && (!mixed || b.blockIndex%2==lane))
                            donors.Add(b);
                    referenceBalance=true;
                }
                if (donors.Count == 0) continue;
                // A rotating skill has a guaranteed recheck only on its first day.
                for (int i = plan.blocks.Count - 1; i >= 0; i--)
                {
                    var test = plan.blocks[i];
                    if (test.role != BlockRole.DailyCalibration && !(baseline && test.role == BlockRole.SkillCheck)) continue;
                    if (test.role==BlockRole.SkillCheck && p.settings.doseFocusSkill!=(int)test.skillId+1) continue;
                    if (referenceBalance && test.role==BlockRole.DailyCalibration) continue;
                    if (mixed && test.blockIndex % 2 != lane) continue;
                    if (p.GetSkill(test.skillId).validBlocks < 3) continue;
                    if (TryScheduleDose(p, plan, test, donors, minutes, mixed)) break;
                }
            }
        }

        private static bool TryScheduleDose(UserProfile p, SessionPlan plan, BlockSpec test,
            List<BlockSpec> donors, int minutes, bool mixed)
        {
            var target = new List<BlockSpec>();
            float seconds = 0;
            bool push = false;
            foreach (var b in plan.blocks)
            {
                if (b.skillId != test.skillId || b.isStandardizedProbe) continue;
                if (mixed && b.blockIndex % 2 != test.blockIndex % 2) return false;
                if (b.role == BlockRole.OverloadPush) push = true;
                else if (b.role == BlockRole.AdaptiveCore && b.challengeTier == ChallengeTier.AtLevel) target.Add(b);
                else return false;
                seconds += b.durationSec;
            }
            if (target.Count == 0) return false;

            // All ordinary blocks initially share a duration. Check both directions
            // BEFORE assigning a sign, so spare capacity cannot select the winner.
            float duration = target[0].durationSec;
            int room = (int)Math.Floor(Math.Min(duration * 0.15f, Math.Min(duration - 60, 180 - duration)));
            // One fixed exchange per skill, irrespective of donor count. The
            // different normal layouts are controlled within each group of eight.
            int amount = Math.Min(14, room);
            if (amount < 8) return false;
            // Versioned series. Never reinterpret a v15 paired order under the
            // new randomization scheme. Check layout overlap before exploitation.
            int series = 16000000 + minutes*100 + amount;
            var trials = DoseHistory(p,test,series,plan);
            int n=trials.Count;
            if (n>0 && trials[n-1].start.sessionIndex>=plan.sessionIndex-1) return false;
            if (n>=2 && !HasReturn(trials[n-1]) && !HasReturn(trials[n-2]) &&
                plan.createdTicks-trials[n-1].start.timestampTicks<TimeSpan.FromDays(14).Ticks) return false;

            int direction=0;
            if (n==FirstDoseLook || n==BatchTrials)
            {
                var samples=new DoseObservation[n];
                for (int j=0;j<n;j++) samples[j]=Observe(trials[j]);
                direction=DoseStudy.Decide(samples);
                if (direction!=0 || n==BatchTrials)
                {
                    if (plan.createdTicks-trials[n-1].start.timestampTicks>TimeSpan.FromDays(PreferenceDays).Ticks)
                    {
                        n=0;
                        direction=0;
                    }
                    else
                    {
                        if (direction==0) return false;
                        if (!DoseStudy.SupportsLayout(samples,Layout(target.Count,push),direction)) return false;
                    }
                }
            }
            bool trial=direction==0;
            if (trial)
            {
                if (p.retentionProbes.Exists(h => h.skillId==test.skillId && h.doseArmSec!=0 &&
                    h.sessionIndex>=plan.sessionIndex-1)) return false;
                int first=n==0 ? plan.sessionIndex : trials[0].start.sessionIndex;
                int seed=unchecked((int)p.createdTicks ^ (int)(p.createdTicks >> 32) ^
                    (first*73856093) ^ (series*19349663) ^ ((int)test.skillId*83492791));
                direction=DoseStudy.Allocation(seed,n);
                test.doseTrialNumber=n+1;
                test.doseSeries=series;
                test.doseArmSec=direction*amount;
                test.doseBaseSeconds=seconds;
            }
            // Evidence changes at most seven seconds. Never recycle these outcomes.
            int shift=direction*(trial ? amount : amount/2);
            Distribute(target, shift, trial ? DoseReason.Trial : DoseReason.Confirmed);
            Distribute(donors, -shift, DoseReason.Balance);
            return true;
        }

        private static void Distribute(List<BlockSpec> blocks, int total, DoseReason reason)
        {
            for (int i = 0; i < blocks.Count; i++)
            {
                int change = total / blocks.Count + (i < Math.Abs(total % blocks.Count) ? Math.Sign(total) : 0);
                if (change == 0) continue;
                var b = blocks[i];
                b.doseChangeSec = change;
                b.doseReason = reason;
                b.durationSec += change;
                string label = reason == DoseReason.Trial ? "Comparação de duração" :
                    reason == DoseReason.Confirmed ? "Duração temporária por retenção" : "Redistribuição de tempo";
                b.focusReasonPt = $"{label}  •  {change:+0;-0}s";
            }
        }

        private struct Trial
        {
            public RetentionProbeRecord start, follow;
        }

        private static List<Trial> DoseHistory(UserProfile p, BlockSpec test, int series, SessionPlan plan)
        {
            var trials = new List<Trial>();
            RetentionProbeRecord next = null;
            long newer = plan.createdTicks;
            for (int i = p.retentionProbes.Count-1; i >= 0; i--)
            {
                var h = p.retentionProbes[i];
                if (h.skillId != test.skillId || h.role != test.role) continue;
                if (h.doseSeries == series && h.doseArmSec != 0 && h.checkPosition == test.blockIndex &&
                    h.focus == p.settings.trainingFocus && Comparable(h, p.settings.owSensitivity, p.settings.fovHorizontal, test.durationSec) &&
                    (h.skillId != SkillId.SHARED_ADS_PRECISION || Math.Abs(h.adsScale-p.settings.adsSensScale) < 0.001f))
                {
                    if (newer < h.timestampTicks || newer-h.timestampTicks>TimeSpan.FromDays(60).Ticks ||
                        h.doseTrialNumber<1 || h.doseTrialNumber>BatchTrials ||
                        (trials.Count>0 && trials[trials.Count-1].start.doseTrialNumber!=h.doseTrialNumber+1)) break;
                    trials.Add(new Trial { start=h, follow=next });
                    newer=h.timestampTicks;
                    if (h.doseTrialNumber==1) break;
                }
                next = h;
            }
            if (trials.Count>0 && (trials[0].start.doseTrialNumber!=trials.Count ||
                plan.createdTicks-newer>TimeSpan.FromDays(StudyDays).Ticks)) trials.Clear();
            trials.Reverse();
            return trials;
        }

        private static bool HasReturn(Trial t) => t.follow != null && t.follow.delayed &&
            t.follow.sessionIndex == t.start.sessionIndex+1;

        private static bool Usable(Trial t)
        {
            var a = t.start;
            var b = t.follow;
            return a.planVerified && a.doseCoreBlocks>0 && a.planTier == ChallengeTier.AtLevel && !a.varied &&
                a.planDoseChangeSec == a.doseArmSec && Math.Abs(a.planSeconds-a.doseBaseSeconds-a.doseArmSec) < 0.5f &&
                b != null && b.sessionIndex == a.sessionIndex+1 && b.checkPosition == a.checkPosition &&
                b.doseArmSec == 0 && b.focus == a.focus && Comparable(b,a.sensitivity,a.fov,a.activeSeconds) &&
                (a.skillId != SkillId.SHARED_ADS_PRECISION || Math.Abs(a.adsScale-b.adsScale) < 0.001f) &&
                b.responseVerified && b.measuredPractice && b.delayed && !b.varied && !b.previousVaried && !b.speedAccuracyTrade &&
                b.responseTier == a.planTier && b.responseOverload == a.planOverload &&
                b.responseDoseChangeSec == a.doseArmSec && Math.Abs(b.responseSeconds-a.planSeconds) < 0.5f &&
                b.gapHours >= 22 && b.gapHours <= 72 && b.timestampTicks > a.timestampTicks &&
                a.value > 0.01f && Math.Abs(b.priorOpening-a.value) < 0.0001f &&
                Math.Abs(b.value/a.value-1) <= 0.30f && a.accuracy >= 0 && a.accuracy <= 1 &&
                b.accuracy >= 0 && b.accuracy <= 1 &&
                (SkillCatalog.IsTrack(a.skillId) || b.accuracy-a.accuracy > -0.029999f);
        }

        private static int Layout(int coreBlocks, bool push) => coreBlocks*2 + (push ? 1 : 0);

        private static DoseObservation Observe(Trial trial)
        {
            var a=trial.start;
            var b=trial.follow;
            var sample=new DoseObservation { longer=a.doseArmSec>0, usable=Usable(trial) };
            if (!sample.usable) return sample;
            sample.layout=Layout(a.doseCoreBlocks,a.planOverload);
            sample.start=a.value;
            sample.gain=b.value/a.value-1;
            // For continuous tracking the outcome IS time on target. Do not
            // censor its negative tail or use it twice as an accuracy safeguard.
            sample.accuracyChange=SkillCatalog.IsTrack(a.skillId) ? 0 : b.accuracy-a.accuracy;
            sample.hasSkillError=a.hasSkillError && b.hasSkillError && a.skillErrorRate>=0 &&
                a.skillErrorRate<=1 && b.skillErrorRate>=0 && b.skillErrorRate<=1;
            if (sample.hasSkillError) sample.errorChange=b.skillErrorRate-a.skillErrorRate;
            sample.hours=b.gapHours;
            return sample;
        }
    }
}
