using System;

namespace Kinesis.Core
{
    public static partial class AdaptiveCoach
    {
        // A balanced rotation covers every non-anchor trainable task, including skills
        // that have not yet produced enough data to be selected by the normal ranking.
        private static SkillId RotatingSkill(bool val, int cycle, bool mixed)
        {
            var tasks = val ? Val : Ow;
            int index = cycle % (tasks.Length - (mixed && !val ? 1 : 0));
            foreach (var id in tasks)
            {
                if (id == SkillId.VAL_FLICK_CONFIRM || id == SkillId.OW_REACTIVE_STRAFE) continue;
                if (index-- == 0) return id;
            }
            return SkillId.SHARED_ADS_PRECISION;
        }

        public static bool FeedbackMatches(SkillState state, UserSettings settings) =>
            state.feedbackVersion == 1 && state.feedbackFocus == settings.trainingFocus &&
            Math.Abs(state.feedbackSensitivity - settings.owSensitivity) < 0.001f &&
            Math.Abs(state.feedbackFov - settings.fovHorizontal) < 0.01f &&
            (state.skillId != SkillId.SHARED_ADS_PRECISION || Math.Abs(state.feedbackAds - settings.adsSensScale) < 0.001f);

        private static void EvaluateSkillCheck(UserProfile p, SkillState state, RetentionProbeRecord current)
        {
            var previous = p.retentionProbes.FindLast(x => x.skillId == current.skillId && x.role == BlockRole.SkillCheck);
            if (previous == null || previous.sessionIndex + 1 != current.sessionIndex ||
                previous.focus != current.focus || previous.checkPosition != current.checkPosition ||
                previous.trainingMinutes != current.trainingMinutes ||
                !Comparable(previous,current.sensitivity,current.fov,current.activeSeconds) ||
                (current.skillId == SkillId.SHARED_ADS_PRECISION && Math.Abs(previous.adsScale-current.adsScale) >= 0.001f) ||
                state.lastExposureSession != previous.sessionIndex || state.lastValidTicks < previous.timestampTicks)
                return;

            long last = state.lastValidTicks;
            current.openingGapHours = (float)TimeSpan.FromTicks(current.timestampTicks - previous.timestampTicks).TotalHours;
            current.gapHours = (float)TimeSpan.FromTicks(current.timestampTicks - last).TotalHours;
            current.delayed = current.timestampTicks >= ReviewFrom(previous.timestampTicks,last)
                && current.timestampTicks <= last + TimeSpan.FromHours(72).Ticks;
            current.priorOpening = previous.value;
            current.previousVaried = state.lastVariedSession == previous.sessionIndex;
            LearnFromPair(state,previous,current,current.exposureSeconds - previous.exposureSeconds);
        }

        // Store the actual exposure, not the menu preview. Only finished, single-tier
        // prescriptions can later inform tier preference. Changes in pace/accuracy and
        // missed follow-ups stay visible in history without supplying a reward.
        public static void RecordCompletedPlan(UserProfile p, SessionRecord session)
        {
            bool differentRest = session.blockResults.Exists(b => b.pausedDuringPractice ||
                (b.rest != null && b.rest.Modified));
            if (session.individualStudy) return;
            TransferStudy.Record(p,session);
            SpacingCoach.RecordPractice(p,session);
            if (!differentRest && (!session.finishedPlan || session.sensVariabilityEnabled)) return;
            for (int i=p.retentionProbes.Count-1; i>=0; i--)
            {
                var start = p.retentionProbes[i];
                if (start.sessionIndex != session.sessionIndex) break;
                if (start.role != BlockRole.DailyCalibration && start.role != BlockRole.SkillCheck) continue;
                // Preserve descriptive test data but do not credit a different rest
                // pattern to difficulty or practice duration on a later visit.
                if (start.restModified || differentRest)
                {
                    start.restModified = true;
                    start.planVerified = false;
                    continue;
                }
                ChallengeTier? tier = null;
                float seconds = 0;
                int change = 0, coreBlocks = 0;
                bool push = false, clean = true;
                foreach (var b in session.blockResults)
                {
                    if (b.skillId != start.skillId || b.blockIndex <= start.checkPosition) continue;
                    if (b.role == BlockRole.RetentionProbe) break;
                    if (!b.completedFull || b.settingsChanged || b.focusLostInterrupted || !b.kinematics.qualified ||
                        Math.Abs(b.sensMultiplier-1) > 0.001f || Math.Abs(start.sensitivity-b.sensitivity) >= 0.001f ||
                        Math.Abs(start.fov-b.fov) >= 0.01f) { clean = false; break; }
                    if (b.role == BlockRole.OverloadPush) push = true;
                    else if (b.role == BlockRole.AdaptiveCore)
                    {
                        if (tier.HasValue && tier.Value != b.challengeTier) { clean=false; break; }
                        tier=b.challengeTier;
                        change+=b.doseChangeSec;
                        coreBlocks++;
                    }
                    else { clean=false; break; }
                    seconds+=b.durationSec;
                }
                if (clean && (tier.HasValue || seconds==0))
                    SpacingCoach.VerifyVisit(p,session,start,seconds);
                if (!clean || !tier.HasValue || seconds < 30) continue;
                start.planDoseChangeSec=change;
                start.doseCoreBlocks=coreBlocks;
                start.planTier=tier.Value;
                start.planSeconds=seconds;
                start.planOverload=push;
                start.planVerified=true;
            }
        }

        private struct Evidence
        {
            public int n;
            public double sum, sumSq;
            public double Mean => sum/Math.Max(1,n);
            public double MeanVariance => Math.Max(0,sumSq-sum*Mean)/Math.Max(1,n-1)/Math.Max(1,n);
            public void Add(float gain)
            {
                n++;
                sum+=gain;
                sumSq+=gain*gain;
            }
        }

        // Descriptive within-player comparison, not a causal estimate. Control day
        // length, exercise, exposure time and overload. Keep the last 12 per tier.
        public static ChallengeTier PreferredTier(UserProfile p, SkillId id, int minutes, float seconds, bool push)
        {
            var groups = new Evidence[3];
            for (int i=p.retentionProbes.Count-1;i>=0;i--)
            {
                var h=p.retentionProbes[i];
                int t=(int)h.responseTier;
                if (!h.responseVerified || h.responseDoseChangeSec!=0 || !h.delayed || h.previousVaried || h.speedAccuracyTrade ||
                    !h.measuredPractice || h.skillId!=id || h.focus!=p.settings.trainingFocus ||
                    h.trainingMinutes!=minutes || h.responseOverload!=push || t<0 || t>2 || groups[t].n>=12 ||
                    Math.Abs(h.responseSeconds-seconds)>0.15f*seconds || h.activeSeconds<=0 ||
                    !Comparable(h,p.settings.owSensitivity,p.settings.fovHorizontal,h.activeSeconds) ||
                    (id==SkillId.SHARED_ADS_PRECISION && Math.Abs(h.adsScale-p.settings.adsSensScale)>=0.001f)) continue;
                groups[t].Add(h.gainPerMinute);
            }
            var normal=groups[0];
            if (normal.n<4) return ChallengeTier.AtLevel;
            double best=0;
            var choice=ChallengeTier.AtLevel;
            for(int i=1;i<=2;i++)
            {
                var trial=groups[i];
                if (trial.n<4 || trial.Mean<=0) continue;
                double margin=trial.Mean-normal.Mean-2*Math.Sqrt(trial.MeanVariance+normal.MeanVariance);
                if (margin>0.005 && margin>best)
                {
                    best=margin;
                    choice=(ChallengeTier)i;
                }
            }
            return choice;
        }

        private static void ApplyPersonalChallengePlan(UserProfile p, SessionPlan plan, int minutes)
        {
            // Give repeated blocks of a measured skill one tier for the whole day.
            // Vary by exposure, avoiding synchronization with the 3-session rotation.
            foreach(var test in plan.blocks)
            {
                if (test.role!=BlockRole.DailyCalibration && test.role!=BlockRole.SkillCheck) continue;
                var state=p.GetSkill(test.skillId);
                if (state.validBlocks<3) continue;
                bool push=false;
                float seconds=0;
                foreach (var b in plan.blocks)
                {
                    if (b.skillId!=test.skillId || b.isStandardizedProbe) continue;
                    if (b.role==BlockRole.OverloadPush) push=true;
                    seconds+=b.durationSec;
                }
                if (seconds<30) continue;
                // Preserve exploration. An observed preference can change just one
                // additional slot in six, never the measurement conditions.
                int phase=new Random(unchecked(plan.sessionIndex*104729 + (int)test.skillId*13007)).Next(6);
                var tier=phase==0 ? ChallengeTier.Easy : phase==1 ? ChallengeTier.Stretch : ChallengeTier.AtLevel;
                if (phase==2) tier=PreferredTier(p,test.skillId,minutes,seconds,push);
                foreach(var b in plan.blocks)
                {
                    if (b.skillId!=test.skillId || b.role!=BlockRole.AdaptiveCore) continue;
                    b.challengeTier=tier;
                    b.focusReasonPt=tier==ChallengeTier.AtLevel ? "Ritmo habitual e execução consistente" :
                        (tier==ChallengeTier.Easy ? "Consolidação" : "Desafio") +
                        (phase==2 ? " • ajuste pelo histórico entre dias" : " • variação planejada");
                    RefreshBlock(b,p);
                }
            }
        }

        public static string FeedbackSummary(UserProfile p, SkillState s)
        {
            var last = p.retentionProbes.FindLast(x => x.delayed && x.skillId == s.skillId &&
                x.focus == p.settings.trainingFocus && x.protocol == Protocol &&
                Comparable(x,p.settings.owSensitivity,p.settings.fovHorizontal,x.activeSeconds) &&
                (x.skillId != SkillId.SHARED_ADS_PRECISION || Math.Abs(x.adsScale-p.settings.adsSensScale) < 0.001f));
            if (last == null) return "";
            if (last.speedAccuracyTrade) return "   •   ritmo e precisão em conflito";
            if (!FeedbackMatches(s,p.settings) || s.retentionPairs == 0) return "";
            string rate = s.retentionPairs < 3 ? "coletando" : $"{s.retainedRate*100:+0.0;-0.0;0}%/min";
            return $"   •   {s.retentionPairs} pares   {rate}";
        }
    }
}
