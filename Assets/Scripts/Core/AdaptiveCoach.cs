using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public static partial class AdaptiveCoach
    {
        // Standard controls shared across sessions. A separate pair tests contextual skills.
        public const int Protocol = 5;
        private static readonly SkillId[] Val = { SkillId.VAL_MICRO_HEAD, SkillId.VAL_COUNTER_STRAFE, SkillId.VAL_ANGLE_PEEK,
            SkillId.VAL_FLICK_CONFIRM, SkillId.SHARED_DYNAMIC_CLICK, SkillId.VAL_BURST_RECOIL };
        private static readonly SkillId[] Ow = { SkillId.OW_REACTIVE_STRAFE, SkillId.OW_DODGE_DUEL, SkillId.OW_SMOOTH_CONTROL,
            SkillId.OW_VERTICAL_AERIAL, SkillId.OW_PROJECTILE_LEAD, SkillId.SHARED_SWITCH_BURST };

        // Legacy compatibility only. This uncalibrated curve is never used by the planner.
        public static float ComputeRetrievability(SkillState s, DateTime utcNow)
        {
            if (s == null || s.lastPracticedTicks <= 0)
                return 0.5f;

            double daysSince = Math.Max(0.0, (utcNow - new DateTime(s.lastPracticedTicks, DateTimeKind.Utc)).TotalDays);
            double stability = Math.Max(1.0, s.memoryStabilityDays);
            return (float)Math.Exp(-daysSince / stability);
        }

        // Rank separately by game. Avoid a round robin over every skill.
        private static List<SkillId> Rank(UserProfile p, DateTime now, bool val, int index, Dictionary<SkillId,long> reviews, bool rotatingReviews,bool study)
        {
            var pool = new List<SkillId>(val ? Val : Ow);
            if (p.settings.trainingFocus != TrainingFocus.Mixed || val == (index % 2 == 1)) pool.Add(SkillId.SHARED_ADS_PRECISION);
            var priorities = new Dictionary<SkillId, float>();
            for (int i = 0; i < pool.Count; i++)
            {
                SkillState s = p.GetSkill(pool[i]);
                float days = s.lastValidTicks <= 0 ? 4 : (float)(now - new DateTime(s.lastValidTicks, DateTimeKind.Utc)).TotalDays;
                float need = 0.52f * (65 - s.ratingMu);
                float review = Clamp(days, 0, 10) * 2.4f;
                float acquisition = 12f / (1 + s.validBlocks);
                // A drop calls for a review. Never bury a struggling skill just because its
                // last few delayed results were poor. Limit the influence of sparse data.
                float response = FeedbackMatches(s,p.settings) && s.retentionPairs >= 3
                    ? Clamp(-s.retainedRate * 40f, -2f, 4f) * Math.Min(1f, s.retentionPairs / 6f) : 0;
                if (!study && (rotatingReviews || SpacingCoach.IsAnchor(s.skillId)) &&
                    response<4f && !p.settings.disableSpacingPriority && !p.settings.allowSensVariability &&
                    p.retentionProbes.Count>=4*SpacingCoach.EarlyRequired)
                {
                    var spacing=SpacingCoach.Describe(p,s.skillId,now);
                    if (spacing.due)
                    {
                        // The provisional ranking weight is half the usual one-day bonus.
                        response = Math.Min(4f,response+spacing.Bonus);
                        reviews[s.skillId]=spacing.signalTicks;
                    }
                }
                float diagnostic = s.measuredFlicks >= 20 ? Math.Max(0f, Math.Max(s.emaOvershootRate, s.emaUndershootRate) - 0.30f) * 15 : 0;
                priorities[pool[i]] = need + review + acquisition + response + diagnostic - i * 0.01f;
            }
            pool.Sort((a,b) => priorities[b].CompareTo(priorities[a]));
            return pool;
        }

        public static SessionPlan BuildSessionPlan(UserProfile p, DateTime now)
        {
            var plan=Assemble(p,now,true,out var reviews);
            SessionPlan ordinary=null;
            foreach (var pair in reviews)
            {
                if (SpacingCoach.IsAnchor(pair.Key)) continue;
                if (ordinary==null) ordinary=Assemble(p,now,false,out _);
                if (!SpacingCoach.ProtectSchedule(pair.Key,ordinary,plan)) return ordinary;
            }
            return plan;
        }

        internal static int PracticePairs(int minutes) =>
            minutes<10 ? (minutes<=6?2:3) : minutes==30?7:minutes==20?5:
                Math.Max(2,(int)Math.Round((minutes*60-244)/180.0));

        private static SessionPlan Assemble(UserProfile p, DateTime now, bool rotatingReviews,
            out Dictionary<SkillId,long> reviews)
        {
            int index = Math.Max(p.sessionsStarted, p.totalSessionsCompleted) + 1;
            int minutes = p.settings.useCustomDuration ? Math.Max(5, Math.Min(90, p.settings.customDurationMinutes))
                : p.settings.sessionDurationMinutes <= 24 ? 20 : 30;
            var plan = new SessionPlan { sessionIndex = index, createdTicks = now.Ticks, readinessMultiplier = 1 };
            var experiment=IndividualStudy.Planned(p,now);
            plan.individualStudy=experiment!=null;
            if (experiment!=null) plan.studyTarget=experiment.target;
            reviews = new Dictionary<SkillId,long>();
            var v = Rank(p,now,true,index,reviews,rotatingReviews,plan.individualStudy);
            var o = Rank(p,now,false,index,reviews,rotatingReviews,plan.individualStudy);
            bool controls = minutes >= 10;
            int pairs = PracticePairs(minutes);
            var focus = p.settings.trainingFocus;
            bool mixed = focus == TrainingFocus.Mixed;
            bool valorant = focus == TrainingFocus.Valorant;
            var primary = valorant ? v : o;
            var anchor = valorant ? SkillId.VAL_FLICK_CONFIRM : SkillId.OW_REACTIVE_STRAFE;
            int anchors = !controls ? 0 : mixed ? 2 : 1;
            int count = pairs * 2 + 2 * anchors;
            int controlSeconds = minutes >= 20 ? 65 : 45;
            bool challenge = pairs >= 5;
            bool context = controls && pairs >= 3;
            // Keep the sensitivity experiment on its own schedule. Otherwise reuse context
            // slots for short, matched assessments without adding time to the session.
            bool rotate = minutes >= 15 && context && !p.settings.allowSensVariability &&
                (!mixed || index % 3 != 1);
            int brief = !rotate ? 0 : mixed ? 2 : 1;
            int contexts = !context ? 0 : mixed ? (rotate ? 0 : 2) : 1;
            int practice = 2 * pairs - brief - contexts;
            int rest = 0;
            for (int i = 0; i < count-1; i++) rest += RestSeconds(i, count);
            const int checkSeconds = 45;
            int contextSeconds = minutes >= 20 ? 65 : 45;
            float duration = (minutes * 60f - rest - 2 * anchors * controlSeconds
                - brief * checkSeconds - contexts * contextSeconds - (challenge ? 110 : 0))
                / (practice - (challenge ? 2 : 0));
            bool variation = p.settings.allowSensVariability && challenge && (index % 4 == 1 || index % 4 == 0);

            void Add(SkillId id, BlockRole role, float seconds, float mult = 1)
            {
                int i = plan.blocks.Count;
                bool test = role == BlockRole.DailyCalibration || role == BlockRole.RetentionProbe || role == BlockRole.TransferCheck || role == BlockRole.SkillCheck;
                SkillState st = p.GetSkill(id);
                ChallengeTier tier = AssignChallengeTier(role, test, index, i, st.validBlocks);
                string reason = role == BlockRole.DailyCalibration ? "Referência inicial • ritmo natural"
                    : role == BlockRole.RetentionProbe ? "Repetição final • compare com a abertura"
                    : role == BlockRole.TransferCheck ? "Aplicação em contexto • sequência inédita"
                    : role == BlockRole.SkillCheck ? "Teste rotativo • condições fixas"
                    : role == BlockRole.MotorVariability ? "Variação experimental • fora da estimativa de nível"
                    : role == BlockRole.OverloadPush ? "Ritmo mais exigente • sem alterar o nível de base"
                    : st.validBlocks < 2 ? "Coleta de referência individual"
                    : tier == ChallengeTier.Stretch ? "Desafio • dificuldade temporariamente maior"
                    : tier == ChallengeTier.Easy ? "Consolidação • foco em execução limpa e controle"
                    : "Prioridade por desempenho e intervalo entre práticas";
                int seed = test ? 1901 + (int)id * 101 + ((index-1) % 4)*421 + (role == BlockRole.RetentionProbe ? 27 : 0) : index * 100 + i;
                // Context and rotating checks draw fresh sequences even when a skill
                // is revisited at a multiple of the four-session anchor cycle.
                if (role == BlockRole.SkillCheck)
                    seed = unchecked(1700003 + index*8191 + (int)id*101 + (int)role);
                if (role==BlockRole.TransferCheck)
                {
                    plan.transferSerial=Math.Max(index,p.transferSerial+1);
                    seed=TransferForm.Seed(plan.transferSerial,id);
                }
                if (experiment!=null && experiment.target==id && role==BlockRole.AdaptiveCore)
                {
                    tier=ChallengeTier.AtLevel;
                    reason="Estudo individual • pratique no ritmo habitual";
                }
                var b = CreateBlock(i, count, id, role, seconds, st, mult, test, seed, reason, tier);
                b.individualStudy=plan.individualStudy;
                RefreshBlock(b,p);
                plan.blocks.Add(b);
            }
            void Anchors(BlockRole role)
            {
                if (!controls) return;
                if (mixed || valorant) Add(SkillId.VAL_FLICK_CONFIRM,role,controlSeconds);
                if (mixed || !valorant) Add(SkillId.OW_REACTIVE_STRAFE,role,controlSeconds);
            }
            Anchors(BlockRole.DailyCalibration);
            if (rotate)
            {
                // Two consecutive starts test the same skills before practice. The first
                // session supplies a full practice block for each skill about to be retested.
                int cycle = mixed ? (index-2)/3 : (index-1)/2;
                bool baseline = mixed ? index % 3 == 2 : index % 2 == 1;
                void ScheduleCheck(bool val, List<SkillId> pool)
                {
                    var selection = ScheduledSkill(p, val, cycle, mixed, baseline, index);
                    Add(selection, BlockRole.SkillCheck,checkSeconds);
                    if (!baseline) return;
                    if (selection == SkillId.SHARED_ADS_PRECISION && mixed)
                        (val ? o : v).Remove(selection);
                    pool.Remove(selection);
                    pool.Insert(0,selection);
                }
                if (mixed || valorant) ScheduleCheck(true,v);
                if (mixed || !valorant) ScheduleCheck(false,o);
            }
            if (experiment!=null)
            {
                // Reserve an ordinary practice slot in both policies. The first
                // slot remains available for the scheduled rotating recheck.
                var pool=experiment.target==SkillId.VAL_FLICK_CONFIRM?v:o;
                pool.Remove(experiment.target);
                pool.Insert(mixed?1:2,experiment.target);
            }
            SkillId Pick(List<SkillId> pool,int slot,bool avoidAnchor)
            {
                for (int j = 0; j < pool.Count; j++)
                {
                    var id = pool[(slot+j)%pool.Count];
                    if (avoidAnchor && id == anchor) continue;
                    if (plan.blocks.Count == 0 || plan.blocks[plan.blocks.Count-1].skillId != id) return id;
                }
                throw new InvalidOperationException("Sem exercício elegível.");
            }
            string first = "", second = "";
            for (int i = 0; i < practice; i++)
            {
                int pair = i/2;
                bool push = challenge && pair == 2;
                bool vary = variation && pair == 1;
                int slot = pair == 0 || pair == 2 || pair == 5 ? 0 : pair == 1 || pair == 4 ? 1 : 2;
                if (pair >= 6) slot = (pair - 6) % 4;
                var pool = mixed ? (i%2==0 ? v : o) : primary;
                if (!mixed) slot = (slot*2 + i%2) % pool.Count;
                // In a dedicated session the first task follows its own check. Place
                // the checked skill second to keep adjacent exercises distinct.
                if (!mixed && rotate && pair == 0 && pool[0]==plan.blocks[1].skillId)
                    slot = 1-i;
                var id = Pick(pool,slot, !mixed && controls && contexts == 0 && i == practice-1);
                if (i==0) first = SkillCatalog.GetMeta(id).NamePt;
                if (i==1) second = SkillCatalog.GetMeta(id).NamePt;
                var role = push ? BlockRole.OverloadPush : vary ? BlockRole.MotorVariability : BlockRole.AdaptiveCore;
                int sign = (index%2 == 0 ? -1 : 1) * (i%2 == 0 ? 1 : -1);
                Add(id,role,push ? 55 : duration, vary ? 1 + sign * 0.08f : 1);
            }
            if (contexts > 0)
            {
                if (mixed || valorant) Add(SkillId.VAL_REVEAL,BlockRole.TransferCheck,contextSeconds);
                if (mixed || !valorant) Add(SkillId.OW_REACQUIRE,BlockRole.TransferCheck,contextSeconds);
            }
            Anchors(BlockRole.RetentionProbe);
            if (experiment==null && controls && !p.settings.allowSensVariability)
                ApplyPersonalChallengePlan(p, plan, minutes);
            if (experiment==null && minutes >= 15 && !p.settings.allowSensVariability && !p.settings.fixedPracticeTime)
                ApplyDosePlan(p, plan, minutes);
            foreach (var b in plan.blocks)
                if (reviews.TryGetValue(b.skillId,out long signal) &&
                    (b.role==BlockRole.AdaptiveCore || b.role==BlockRole.OverloadPush))
                {
                    b.spacingSignalTicks=signal;
                    if (b.role==BlockRole.AdaptiveCore && b.doseReason==DoseReason.Standard && b.challengeTier==ChallengeTier.AtLevel)
                        b.focusReasonPt=signal>0 ? "Revisão leve • sinal inicial após pausas semelhantes" :
                            "Revisão • queda repetida após intervalos semelhantes";
                }
            plan.sessionRationalePt = first + "   /   " + second;
            return plan;
        }

        public static ChallengeTier AssignChallengeTier(BlockRole role, bool isProbe, int sessionIndex, int blockIndex, int validBlocks)
        {
            if (isProbe || role != BlockRole.AdaptiveCore || validBlocks < 3)
                return ChallengeTier.AtLevel;

            int phase = Math.Abs(sessionIndex * 7 + blockIndex) % 6;
            if (phase == 2) return ChallengeTier.Stretch; // ~17% stretch (+5%)
            if (phase == 5) return ChallengeTier.Easy;    // ~17% consolidation (-5%)
            return ChallengeTier.AtLevel;                 // ~66% at-level
        }

        public static int RestSeconds(int index, int count) =>
            count >= 10 && (index + 1) % 6 == 0 ? 30 : 6;

        public static void RefreshBlock(BlockSpec b, UserProfile p)
        {
            var state = p.GetSkill(b.skillId);
            if (!b.isStandardizedProbe)
            {
                b.initialDiffVec = state.diffVec.Clone();
                if (b.role == BlockRole.OverloadPush && !SkillCatalog.TimedClick(b.skillId))
                    b.initialDiffVec.speedDiff = Clamp(b.initialDiffVec.speedDiff + 0.08f,0.05f,0.98f);
                else if (b.role == BlockRole.AdaptiveCore && b.challengeTier != ChallengeTier.AtLevel)
                {
                    float delta = b.challengeTier == ChallengeTier.Stretch ? 0.05f : -0.05f;
                    b.initialDiffVec.sizeDiff = Clamp(b.initialDiffVec.sizeDiff + delta, 0.05f, 0.98f);
                    b.initialDiffVec.speedDiff = Clamp(b.initialDiffVec.speedDiff + delta, 0.05f, 0.98f);
                    b.initialDiffVec.entropyDiff = Clamp(b.initialDiffVec.entropyDiff + delta, 0.05f, 0.98f);
                }
                b.initialDifficulty = b.initialDiffVec.Composite;
                b.botParams = SkillCatalog.BuildBotParams(b.skillId, b.initialDiffVec, state, false, b.deterministicSeed);
                if (b.role == BlockRole.AdaptiveCore) ApplyBlockTiming(b.botParams, state);
            }
            if (SkillCatalog.TimedClick(b.skillId))
            {
                float usual = state.paceMs > 0 ? state.paceMs : 650;
                b.deadlineMs = b.isStandardizedProbe ? 1500 : b.role == BlockRole.OverloadPush ?
                    Clamp(usual * 0.97f,230,1350) : Clamp(usual * 1.65f,450,2000);
            }
        }

        // Apply once to freshly built parameters. In the study the same timing
        // modulation must survive each Live rebuild, as it does throughout Stable.
        public static void ApplyBlockTiming(BotPatternParams parameters, SkillState state)
        {
            float factor = SpatialAdaptiveDirector.OuTimingMultiplier(state.ouState, false);
            parameters.reversalIntervalMin = Math.Max(0.14f, parameters.reversalIntervalMin * factor);
            parameters.reversalIntervalMax = Math.Max(parameters.reversalIntervalMin + 0.06f, parameters.reversalIntervalMax * factor);
        }

        private static BlockSpec CreateBlock(
            int index,
            int total,
            SkillId id,
            BlockRole role,
            float durationSec,
            SkillState state,
            float sensMultiplier,
            bool isProbe,
            int seed,
            string reasonPt,
            ChallengeTier challengeTier = ChallengeTier.AtLevel)
        {
            SkillMetadata meta = SkillCatalog.GetMeta(id);
            DifficultyVector dv;
            if (isProbe)
            {
                dv = new DifficultyVector();
                dv.SetUniform(0.55f);
            }
            else if (state != null && state.diffVec != null && state.diffVec.IsInitialized())
            {
                dv = state.diffVec.Clone();
            }
            else
            {
                dv = new DifficultyVector();
                dv.SetUniform(state != null ? state.difficultyLevel : 0.45f);
            }

            return new BlockSpec
            {
                blockIndex = index,
                totalBlocks = total,
                skillId = id,
                gameAxis = meta.Axis,
                role = role,
                mode = meta.Mode,
                durationSec = durationSec,
                initialDifficulty = dv.Composite,
                initialDiffVec = dv,
                sensMultiplier = sensMultiplier,
                isStandardizedProbe = isProbe,
                deterministicSeed = seed,
                challengeTier = isProbe ? ChallengeTier.AtLevel : challengeTier,
                focusReasonPt = reasonPt,
                botParams = SkillCatalog.BuildBotParams(id, dv, state, isProbe, seed)
            };
        }

        public static float ComputeOnlineDifficultyAdjustment(
            SkillId id,
            float currentDiff,
            float windowSuccessRate,
            float windowThroughputRatio = 1.0f)
        {
            SkillMetadata meta = SkillCatalog.GetMeta(id);
            float target = meta.TargetSuccessRate;
            float error = windowSuccessRate - target;

            if (Math.Abs(error) < 0.035f)
                return Clamp(currentDiff, 0.05f, 0.98f);

            float step = Clamp(error * 0.22f, -0.055f, 0.055f);
            if (Math.Abs(step) < 0.020f)
                step = error > 0 ? 0.025f : -0.025f;

            if (error > 0.05f && windowThroughputRatio > 1.08f)
                step += 0.01f;

            return Clamp(currentDiff + step, 0.05f, 0.98f);
        }

        public static void GetSkillAxisWeights(SkillId id, out float wSize, out float wSpeed, out float wEntropy)
        {
            switch (id)
            {
                case SkillId.VAL_MICRO_HEAD:
                    wSize = 1.35f; wSpeed = 0.75f; wEntropy = 0.80f; return;
                case SkillId.VAL_FLICK_CONFIRM:
                    wSize = 1.15f; wSpeed = 1.15f; wEntropy = 0.70f; return;
                case SkillId.VAL_ANGLE_PEEK:
                    wSize = 0.90f; wSpeed = 1.25f; wEntropy = 1.15f; return;
                case SkillId.VAL_COUNTER_STRAFE:
                case SkillId.VAL_BURST_RECOIL:
                    wSize = 1.00f; wSpeed = 0.85f; wEntropy = 1.30f; return;
                case SkillId.OW_SMOOTH_CONTROL:
                    wSize = 1.25f; wSpeed = 1.20f; wEntropy = 0.65f; return;
                case SkillId.OW_REACTIVE_STRAFE:
                case SkillId.OW_DODGE_DUEL:
                    wSize = 0.80f; wSpeed = 1.15f; wEntropy = 1.35f; return;
                case SkillId.OW_VERTICAL_AERIAL:
                case SkillId.OW_PROJECTILE_LEAD:
                    wSize = 0.85f; wSpeed = 1.15f; wEntropy = 1.30f; return;
                case SkillId.SHARED_ADS_PRECISION:
                    wSize = 1.30f; wSpeed = 1.00f; wEntropy = 0.80f; return;
                case SkillId.SHARED_SWITCH_BURST:
                    wSize = 1.00f; wSpeed = 1.25f; wEntropy = 0.90f; return;
                default: // SHARED_DYNAMIC_CLICK
                    wSize = 1.10f; wSpeed = 1.10f; wEntropy = 1.00f; return;
            }
        }

        public static DifficultyVector ComputeMultidimensionalAdjustment(
            SkillId id,
            DifficultyVector current,
            KinematicSummary metrics,
            float windowSuccessRate)
        {
            DifficultyVector next = current != null && current.IsInitialized()
                ? current.Clone()
                : new DifficultyVector();

            SkillMetadata meta = SkillCatalog.GetMeta(id);
            float error = windowSuccessRate - meta.TargetSuccessRate;

            if (Math.Abs(error) < 0.035f)
                return next;

            GetSkillAxisWeights(id, out float wSize, out float wSpeed, out float wEntropy);
            bool increase = error > 0f;
            float mag = Clamp(Math.Abs(error) * 0.25f, 0.025f, 0.065f);
            bool isTracking = meta.UsesContinuousBeam && meta.Mode != ExerciseMode.TargetSwitch;

            if (increase)
            {
                // Score each axis by skill-specific progression weight * remaining headroom + kinematic readiness bonus
                float sizeScore = wSize * (1.05f - next.sizeDiff);
                float speedScore = wSpeed * (1.05f - next.speedDiff);
                float entropyScore = wEntropy * (1.05f - next.entropyDiff);

                if (metrics != null)
                {
                    if (isTracking)
                    {
                        if (metrics.lagCount >= 5 && metrics.reversalLagMs > 0 && metrics.reversalLagMs < 215f) entropyScore += 0.25f * wEntropy;
                        if (metrics.meanAngularErrorDeg < 1.6f) sizeScore += 0.22f * wSize;
                    }
                    else
                    {
                        if (metrics.validFlicks >= 10 && metrics.overshootRate < 0.22f && metrics.undershootRate < 0.22f) sizeScore += 0.28f * wSize;
                        if (metrics.reactionCount >= 8 && metrics.reactionMs > 0 && metrics.reactionMs < 245f) speedScore += 0.18f * wSpeed;
                    }
                }

                const float ceiling = 0.98f - 1e-4f;
                bool sizeCapped = next.sizeDiff >= ceiling;
                bool speedCapped = next.speedDiff >= ceiling;
                bool entropyCapped = next.entropyDiff >= ceiling;
                if (sizeCapped && speedCapped && entropyCapped)
                    return next;

                if (sizeCapped) sizeScore = float.NegativeInfinity;
                if (speedCapped) speedScore = float.NegativeInfinity;
                if (entropyCapped) entropyScore = float.NegativeInfinity;

                if (sizeScore >= speedScore && sizeScore >= entropyScore)
                {
                    float s = Clamp(Math.Min(mag * wSize, Math.Max(0.020f, next.sizeSigma * 0.30f)), 0.020f, 0.070f);
                    next.sizeDiff = Clamp(next.sizeDiff + s, 0.05f, 0.98f);
                    next.sizeSigma = Math.Max(0.06f, next.sizeSigma * 0.96f);
                }
                else if (entropyScore >= speedScore)
                {
                    float s = Clamp(Math.Min(mag * wEntropy, Math.Max(0.020f, next.entropySigma * 0.30f)), 0.020f, 0.070f);
                    next.entropyDiff = Clamp(next.entropyDiff + s, 0.05f, 0.98f);
                    next.entropySigma = Math.Max(0.06f, next.entropySigma * 0.96f);
                }
                else
                {
                    float s = Clamp(Math.Min(mag * wSpeed, Math.Max(0.020f, next.speedSigma * 0.30f)), 0.020f, 0.070f);
                    next.speedDiff = Clamp(next.speedDiff + s, 0.05f, 0.98f);
                    next.speedSigma = Math.Max(0.06f, next.speedSigma * 0.96f);
                }
            }
            else if (isTracking)
            {
                if (metrics != null && metrics.lagCount >= 5 && metrics.reversalLagMs > 235f)
                {
                    float s = Clamp(mag * wEntropy, 0.020f, 0.070f);
                    next.entropyDiff = Clamp(next.entropyDiff - s, 0.05f, 0.98f);
                    next.entropySigma = Math.Max(0.06f, next.entropySigma * 0.97f);
                }
                else if (metrics != null && metrics.meanAngularErrorDeg > 2.2f)
                {
                    float s = Clamp(mag * wSize, 0.020f, 0.070f);
                    next.sizeDiff = Clamp(next.sizeDiff - s, 0.05f, 0.98f);
                    next.sizeSigma = Math.Max(0.06f, next.sizeSigma * 0.97f);
                }
                else
                {
                    float s = Clamp(mag * wSpeed, 0.020f, 0.070f);
                    next.speedDiff = Clamp(next.speedDiff - s, 0.05f, 0.98f);
                    next.speedSigma = Math.Max(0.06f, next.speedSigma * 0.97f);
                }
            }
            else
            {
                if (metrics != null && (metrics.recoilViolationRate > 0.20f || metrics.movingShotRate > 0.20f))
                {
                    float s = Clamp(mag * wEntropy, 0.020f, 0.070f);
                    next.entropyDiff = Clamp(next.entropyDiff - s, 0.05f, 0.98f);
                    next.entropySigma = Math.Max(0.06f, next.entropySigma * 0.97f);
                }
                else if (metrics != null && metrics.validFlicks >= 10 && (metrics.overshootRate > 0.28f || metrics.undershootRate > 0.28f))
                {
                    float s = Clamp(mag * wSize, 0.020f, 0.070f);
                    next.sizeDiff = Clamp(next.sizeDiff - s, 0.05f, 0.98f);
                    next.sizeSigma = Math.Max(0.06f, next.sizeSigma * 0.97f);
                }
                else
                {
                    float s = Clamp(mag * wSpeed, 0.020f, 0.070f);
                    next.speedDiff = Clamp(next.speedDiff - s, 0.05f, 0.98f);
                    next.speedSigma = Math.Max(0.06f, next.speedSigma * 0.97f);
                }
            }

            return next;
        }

        // Only change a single axis on enough evidence. Tracking is measured in seconds, not frames.
        public static bool CanAdjust(SkillId id, KinematicSummary k, float seconds)
        {
            if (!k.qualified) return false;
            if (SkillCatalog.IsTrack(id))
                return seconds >= 16 && k.eligibleSeconds >= 14 && (id != SkillId.OW_REACTIVE_STRAFE || k.validReversals >= 6);
            if (id == SkillId.SHARED_SWITCH_BURST) return k.kills >= 6 && seconds >= 12;
            return k.shots >= 24;
        }

        public static float AdjustmentRate(SkillId id, KinematicSummary k, SkillState state)
        {
            float goal = SkillCatalog.GetMeta(id).TargetSuccessRate;
            float delta = k.successRate - goal;
            if (!SkillCatalog.IsTrack(id) && id != SkillId.SHARED_SWITCH_BURST)
            {
                float band = Math.Max(0.04f, (float)Math.Sqrt(goal * (1-goal) / Math.Max(1,k.shots)));
                if (Math.Abs(delta) < band) return goal;
                if (delta > 0 && state.paceMs > 0 && k.firstClickMs > state.paceMs * 1.12f) return goal;
            }
            return k.successRate;
        }

        private static bool IsStudyExperimentalBlock(BlockResult r) =>
            r != null &&
            r.individualStudy &&
            (r.studyArm == StudyArm.Live || r.studyArm == StudyArm.Stable) &&
            r.role == BlockRole.AdaptiveCore &&
            (r.skillId == SkillId.VAL_FLICK_CONFIRM || r.skillId == SkillId.OW_REACTIVE_STRAFE) &&
            Math.Abs(r.sensMultiplier - 1f) < 0.001f;

        private static bool IsEligibleForStudyRecalibration(BlockResult r)
        {
            if (!IsStudyExperimentalBlock(r)) return false;
            if (!IsValidDiffVec(r.startDiffVec) || r.liveChanges < 0 ||
                (r.studyArm == StudyArm.Stable && r.liveChanges != 0)) return false;
            if (!r.completedFull || r.settingsChanged || r.focusLostInterrupted ||
                r.pausedDuringPractice || r.restBeforeModified || r.variedSession) return false;
            if (r.challengeTier != ChallengeTier.AtLevel || r.doseChangeSec != 0 || r.doseArmSec != 0) return false;
            if (r.kinematics == null || !r.kinematics.qualified) return false;
            if (!IsFinite(r.durationSec) || r.durationSec <= 0f || !IsFinite(r.fatigueIndex)) return false;
            var k = r.kinematics;
            if (!IsFinite(k.successRate) || k.successRate < 0f || k.successRate > 1f) return false;
            if (!IsFinite(k.eligibleSeconds) || !IsFinite(k.firstClickMs)) return false;
            if (!IsFinite(k.meanAngularErrorDeg) || !IsFinite(k.reversalLagMs)) return false;
            if (!IsFinite(k.overshootRate) || !IsFinite(k.undershootRate)) return false;
            if (!IsFinite(k.recoilViolationRate) || !IsFinite(k.movingShotRate) || !IsFinite(k.reactionMs)) return false;
            return true;
        }

        // Common end-of-block persistent recalibration for both arms of the individual study.
        // Always starts from an independent copy of the block's initial vector, never from
        // temporary intra-block adaptations in endDiffVec.
        private static DifficultyVector ComputeStudyPersistentDifficulty(BlockResult r, SkillState state)
        {
            DifficultyVector baseVec = r.startDiffVec;
            var k = r.kinematics;
            if (!CanAdjust(r.skillId, k, r.durationSec))
                return baseVec.Clone();

            float effectiveRate = AdjustmentRate(r.skillId, k, state);
            DifficultyVector candidate = ComputeMultidimensionalAdjustment(
                r.skillId,
                baseVec,
                k,
                effectiveRate);

            if (r.fatigueIndex >= SessionFatigueTracker.FatiguedScore &&
                candidate.Composite < baseVec.Composite)
            {
                return baseVec.Clone();
            }

            return candidate;
        }

        private static bool IsValidDiffVec(DifficultyVector v) =>
            v != null && v.IsInitialized() &&
            v.sizeDiff >= 0 && v.sizeDiff <= 1 && v.speedDiff >= 0 && v.speedDiff <= 1 &&
            v.entropyDiff >= 0 && v.entropyDiff <= 1 &&
            IsFinite(v.sizeSigma) && IsFinite(v.speedSigma) && IsFinite(v.entropySigma);

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        // Accept a daily routine even when the previous practice ended after today's
        // start time. Require at least 22 hours off and allow 15 min scheduling jitter.
        public static long ReviewFrom(long opening, long end) =>
            Math.Min(end + TimeSpan.FromHours(24).Ticks,
                Math.Max(end + TimeSpan.FromHours(22).Ticks, opening + TimeSpan.FromMinutes(1425).Ticks));

        public static bool SpeedAccuracyTrade(float before, float after, float accuracyBefore, float accuracyAfter)
        {
            float accuracyChange = accuracyAfter - accuracyBefore;
            return (after - before) * accuracyChange < 0f && Math.Abs(accuracyChange) >= 0.029999f;
        }

        private static void LearnFromPair(SkillState s, RetentionProbeRecord opening, RetentionProbeRecord current, float seconds)
        {
            if (opening.individualStudy || current.individualStudy) return;
            current.priorAccuracy = opening.accuracy;
            current.speedAccuracyTrade = !SkillCatalog.IsTrack(current.skillId) &&
                SpeedAccuracyTrade(opening.value, current.value, opening.accuracy, current.accuracy);
            if (opening.restModified || current.restModified || !current.delayed || current.previousVaried || current.speedAccuracyTrade || seconds < 30 ||
                opening.value <= 0.01f) return;
            current.measuredPractice = true;
            if (s.feedbackVersion != 1 || s.feedbackFocus != current.focus ||
                Math.Abs(s.feedbackSensitivity-current.sensitivity) >= 0.001f || Math.Abs(s.feedbackFov-current.fov) >= 0.01f ||
                (s.skillId == SkillId.SHARED_ADS_PRECISION && Math.Abs(s.feedbackAds-current.adsScale) >= 0.001f))
            {
                s.feedbackFocus = current.focus;
                s.feedbackSensitivity = current.sensitivity;
                s.feedbackFov = current.fov;
                s.feedbackAds = current.adsScale;
                s.retainedRate = 0;
                s.retentionPairs = 0;
                s.feedbackVersion = 1;
            }
            float gain = (current.value / opening.value - 1) * 60 / seconds;
            current.gainPerMinute = Clamp(gain,-0.25f,0.25f);
            current.responseVerified = opening.planVerified && Math.Abs(opening.planSeconds-seconds) < 0.5f;
            current.responseTier = opening.planTier;
            current.responseSeconds = seconds;
            current.responseOverload = opening.planOverload;
            current.responseDoseChangeSec = opening.planDoseChangeSec;
            // A shorter experimental exposure mechanically inflates gain per minute.
            // Exclude it from the default ranking as well as the tier learner.
            if (opening.doseArmSec != 0 || opening.planDoseChangeSec != 0) return;
            s.retentionPairs++;
            s.retainedRate = Lerp(s.retainedRate, current.gainPerMinute, 1f / Math.Min(s.retentionPairs, 6));
        }

        // Called only for normal AtLevel persistence, after incrementing the skill counters.
        private static DifficultyVector InitialPlacement(UserProfile p, SkillState s, BlockResult r)
        {
            var k = r.kinematics;
            if (!r.placementSessionEligible || r.individualStudy || r.variedSession ||
                p.settings.allowSensVariability || (uint)r.skillId > 12 || r.pausedDuringPractice ||
                r.challengeTier != ChallengeTier.AtLevel || s.validBlocks > 4 || s.practiceCount > 12 ||
                !(s.uncertaintySigma > 10f) || !IsValidDiffVec(s.diffVec) || !IsValidDiffVec(r.endDiffVec) ||
                !IsFinite(k.successRate) || k.successRate < 0f || k.successRate > 1f ||
                !CanAdjust(r.skillId, k, r.durationSec))
                return r.endDiffVec.Clone();

            float target = SkillCatalog.GetMeta(r.skillId).TargetSuccessRate;
            if (Math.Abs(k.successRate - target) < 0.035f)
            {
                // Existing per-skill uncertainty persists across reloads, including a first-block match.
                s.uncertaintySigma = 10f;
                return r.endDiffVec.Clone();
            }

            float error = AdjustmentRate(r.skillId, k, s) - target;
            if (error == 0f || (error < 0f && r.fatigueIndex >= SessionFatigueTracker.FatiguedScore))
                return r.endDiffVec.Clone();

            // Use the pre-block vector so the live window adjustments aren't counted twice.
            var next = s.diffVec.Clone();
            float step = Clamp(error, -0.14f, 0.14f);
            next.sizeDiff = Clamp(next.sizeDiff + step, 0.05f, 0.98f);
            next.speedDiff = Clamp(next.speedDiff + step, 0.05f, 0.98f);
            next.entropyDiff = Clamp(next.entropyDiff + step, 0.05f, 0.98f);
            return next;
        }

        public static void UpdateProfileAfterBlock(UserProfile p, BlockResult r, DateTime now)
        {
            if (r == null || p == null || !r.completedFull || r.settingsChanged || r.focusLostInterrupted || r.kinematics == null || !r.kinematics.qualified) return;
            // Validate before touching counters, pace, ratings or the timing state.
            // A stale or malformed assignment must never fall through to normal training.
            StudyDay assigned = null;
            var run = r.individualStudy ? IndividualStudy.Latest(p) : null;
            bool expected = r.role == BlockRole.AdaptiveCore && run?.target == r.skillId &&
                run.Last?.session == r.sessionIndex && run.Last.outcome == StudyOutcome.Started;
            if (r.studyArm != StudyArm.None || expected)
            {
                assigned = run?.Last;
                if (r.studyRecalibrationApplied || assigned == null || run.status != StudyStatus.Active ||
                    !IndividualStudy.Matches(run, p.settings) || run.target != r.skillId ||
                    assigned.outcome != StudyOutcome.Started || assigned.visit != run.visits ||
                    assigned.session != r.sessionIndex || assigned.arm != r.studyArm ||
                    r.blockIndex < assigned.nextBlockIndex || !IsEligibleForStudyRecalibration(r)) return;
            }
            var k = r.kinematics;
            var s = p.GetSkill(r.skillId);
            if (r.spacingSignalTicks>0 && r.spacingSignalTicks<now.Ticks &&
                (r.role==BlockRole.AdaptiveCore || r.role==BlockRole.OverloadPush))
                s.spacingSignalUsed=Math.Max(s.spacingSignalUsed,r.spacingSignalTicks);
            s.practiceCount++;
            s.lastPracticedTicks = now.Ticks;
            CheckInAnalyzer.RecordBlockPerformance(p, r, now.ToLocalTime());
            bool probe = r.role == BlockRole.RetentionProbe || r.role == BlockRole.DailyCalibration || r.role == BlockRole.TransferCheck || r.role == BlockRole.SkillCheck;
            if (probe)
            {
                bool tracking = SkillCatalog.IsTrack(r.skillId);
                bool switching = r.skillId == SkillId.SHARED_SWITCH_BURST;
                bool projectile = r.skillId == SkillId.OW_PROJECTILE_LEAD;
                int observations = tracking ? k.validReversals : switching ? k.kills : projectile ? k.shots : k.firstClicks;
                if (tracking ? k.eligibleSeconds < 20 : observations < (switching ? 6 : 12)) return;
                var record = new RetentionProbeRecord {
                    restModified = r.restBeforeModified || r.pausedDuringPractice,
                    doseSeries = r.doseSeries, doseArmSec = r.doseArmSec, doseBaseSeconds = r.doseBaseSeconds,
                    doseTrialNumber = r.doseTrialNumber,
                    exposureSeconds = s.exposureSeconds,
                    focus = p.settings.trainingFocus, adsScale = p.settings.adsSensScale, checkPosition = r.blockIndex,
                    individualStudy=r.individualStudy, transferVersion=r.transfer?.version ?? 0,
                    protocol = Protocol, timestampTicks = now.Ticks, sessionIndex = r.sessionIndex,
                    gameAxis = r.gameAxis, skillId = r.skillId, role = r.role, sensitivity = r.sensitivity, fov = r.fov,
                    value = tracking ? k.timeOnTarget : switching ? k.kills / Math.Max(1f,r.durationSec) : k.hitsPerSec,
                    accuracy = tracking ? k.timeOnTarget : (switching || projectile) ? k.accuracy : k.firstAccuracy,
                    observations = observations, speedMs = k.firstClickMs,
                    fittsThroughput = k.fittsThroughputBitsPerSec, meanAngularErrorDeg = k.meanAngularErrorDeg,
                    reactionMs = k.reactionMs, reversalLagMs = k.reversalLagMs, overshootRate = k.overshootRate,
                    recoveryMs = k.recoveryMs, recoveries = k.recoveries, preAimDeg = k.preAimDeg, falseStarts = k.falseStarts,
                    trainingMinutes = r.trainingMinutes, activeSeconds = r.durationSec, practicedSeconds = s.practiceSeconds, varied = r.variedSession
                };
                record.hasSkillError=SkillExecution.TryMeasure(r.skillId,k,out record.skillErrorRate);
                foreach (var a in k.attempts)
                {
                    int bin = a.timeout ? 4 : a.latencyMs < 300 ? 0 : a.latencyMs < 400 ? 1 : a.latencyMs < 500 ? 2 : a.latencyMs < 650 ? 3 : 4;
                    record.timedCount[bin]++;
                    if (a.hit) record.timedHit[bin]++;
                }
                if (r.role == BlockRole.SkillCheck)
                    EvaluateSkillCheck(p,s,record);
                else if (r.role == BlockRole.DailyCalibration)
                {
                    RetentionProbeRecord previous = null, end = null;
                    for (int i = p.retentionProbes.Count - 1; i >= 0; i--)
                    {
                        var h = p.retentionProbes[i];
                        if (h.protocol != Protocol || h.skillId != r.skillId) continue;
                        if (h.focus != record.focus || !Comparable(h, record.sensitivity,record.fov, record.activeSeconds)) break;
                        if (h.role == BlockRole.RetentionProbe && end == null) end = h;
                        if (h.role == BlockRole.DailyCalibration) { previous = h; break; }
                    }
                    if (end != null && previous != null && previous.sessionIndex == end.sessionIndex)
                    {
                        record.gapHours = (float)TimeSpan.FromTicks(record.timestampTicks - end.timestampTicks).TotalHours;
                        record.openingGapHours = (float)TimeSpan.FromTicks(record.timestampTicks - previous.timestampTicks).TotalHours;
                        record.delayed = record.timestampTicks >= ReviewFrom(previous.timestampTicks, end.timestampTicks) &&
                            record.timestampTicks <= end.timestampTicks + TimeSpan.FromHours(72).Ticks &&
                            s.lastValidTicks <= end.timestampTicks && (end.sessionIndex + 1 == r.sessionIndex);
                        record.priorOpening = previous.value;
                        record.priorEnd = end.value;
                        record.previousVaried = end.varied;
                        record.trainingMinutes = end.trainingMinutes;
                        LearnFromPair(s, previous, record, end.exposureSeconds - previous.exposureSeconds);
                    }
                }
                p.retentionProbes.Add(record);
            }
            if (!probe && Math.Abs(r.sensMultiplier - 1) <= 0.001f)
            {
                s.exposureSeconds += r.durationSec;
                s.lastExposureSession = r.sessionIndex;
            }
            else if (!probe) s.lastVariedSession = r.sessionIndex;
            if (r.role != BlockRole.AdaptiveCore || Math.Abs(r.sensMultiplier - 1) > 0.001f)
            {
                if (!probe) s.lastValidTicks = now.Ticks;
                return;
            }
            s.lastValidTicks = now.Ticks;
            s.practiceSeconds += r.durationSec;
            s.validBlocks++;
            s.measuredShots += k.shots;
            if (assigned != null)
            {
                var persistent = ComputeStudyPersistentDifficulty(r, s);
                s.diffVec = persistent;
                r.persistentDiffVec = persistent.Clone();
                r.persistentDifficulty = persistent.Composite;
                r.studyRecalibrationApplied = true;
                assigned.nextBlockIndex = r.blockIndex + 1;
            }
            else
            {
                bool fatigueProtectedDrop = r.fatigueIndex >= SessionFatigueTracker.FatiguedScore
                    && r.endDiffVec != null && r.endDiffVec.IsInitialized()
                    && s.diffVec != null && s.diffVec.IsInitialized()
                    && r.endDiffVec.Composite < s.diffVec.Composite;
                if (r.endDiffVec != null && r.endDiffVec.IsInitialized() && !fatigueProtectedDrop)
                {
                    if (r.challengeTier == ChallengeTier.Stretch)
                    {
                        // The temporary offset is never evidence of improvement. Only bank
                        // measured progress beyond the raised start, with sufficient samples.
                        if (r.endDiffVec.Composite > r.startDifficulty + 0.0001f &&
                            CanAdjust(r.skillId,k,r.durationSec) &&
                            AdjustmentRate(r.skillId,k,s) > SkillCatalog.GetMeta(r.skillId).TargetSuccessRate + 0.035f)
                        {
                            float Earned(float baseline, float final) =>
                                Clamp(baseline + Math.Max(0f, final - Math.Min(0.98f, baseline + 0.05f)),0.05f,0.98f);
                            s.diffVec.sizeDiff = Earned(s.diffVec.sizeDiff,r.endDiffVec.sizeDiff);
                            s.diffVec.speedDiff = Earned(s.diffVec.speedDiff,r.endDiffVec.speedDiff);
                            s.diffVec.entropyDiff = Earned(s.diffVec.entropyDiff,r.endDiffVec.entropyDiff);
                        }
                    }
                    else if (r.challengeTier == ChallengeTier.Easy)
                    {
                        // Easy blocks started -0.05 below baseline: apply only a gentle damped delta relative to startDifficulty
                        float delta = (r.endDiffVec.Composite - r.startDifficulty) * 0.35f;
                        s.diffVec.sizeDiff = Clamp(s.diffVec.sizeDiff + delta, 0.05f, 0.98f);
                        s.diffVec.speedDiff = Clamp(s.diffVec.speedDiff + delta, 0.05f, 0.98f);
                        s.diffVec.entropyDiff = Clamp(s.diffVec.entropyDiff + delta, 0.05f, 0.98f);
                    }
                    else
                    {
                        s.diffVec = InitialPlacement(p, s, r);
                    }
                }
            }
            s.difficultyLevel = s.diffVec.Composite;
            float weight = s.validBlocks == 1 ? 1f : 0.28f;
            if (k.validFlicks >= 10)
            {
                float fw = s.measuredFlicks == 0 ? 1 : weight;
                s.measuredFlicks += k.validFlicks;
                s.emaOvershootRate = Lerp(s.emaOvershootRate,k.overshootRate,fw);
                s.emaUndershootRate = Lerp(s.emaUndershootRate,k.undershootRate,fw);
                s.emaMicroCorrectionMs = Lerp(s.emaMicroCorrectionMs,k.microCorrectionMs,fw);
                if (k.reactionCount >= 8) s.emaReactionMs = Lerp(s.emaReactionMs,k.reactionMs,fw);
                if (k.fittsThroughputBitsPerSec > 0) s.emaFittsThroughput = Lerp(s.emaFittsThroughput,k.fittsThroughputBitsPerSec,fw);
                foreach (var trace in k.capturedFlicks) p.recentFlickTraces.Add(trace);
                while (p.recentFlickTraces.Count > 12) p.recentFlickTraces.RemoveAt(0);
            }
            if (k.dspStationaryFlicks >= 6)
            {
                float dw = s.measuredDspFlicks == 0 ? 1f : weight;
                s.measuredDspFlicks += k.dspStationaryFlicks;
                s.emaPrimaryGain = Lerp(s.emaPrimaryGain, k.dspPrimaryGain, dw);
                s.emaDspCorrectionsNc = Lerp(s.emaDspCorrectionsNc, k.dspMeanCorrectionsNc, dw);
                if (k.dspMedianDwellMs > 0f)
                    s.emaDwellMs = s.emaDwellMs <= 0f ? k.dspMedianDwellMs : Lerp(s.emaDwellMs, k.dspMedianDwellMs, dw);
                s.emaPrematureClickRate = Lerp(s.emaPrematureClickRate, k.dspPrematureClickRate, dw);
                s.emaSnapShotMissRate = Lerp(s.emaSnapShotMissRate, k.dspSnapShotMissRate, dw);
                s.emaLeftRightAsymmetryDeg = Lerp(s.emaLeftRightAsymmetryDeg, k.leftRightAsymmetryDeg, dw);
                SpatialAdaptiveDirector.UpdateSpatialBandit(s, k);
            }
            if (k.gainSamples != null && k.gainSamples.Count > 0)
            {
                if (p.gainSamples == null) p.gainSamples = new List<GainSampleRecord>();
                for (int gi = 0; gi < k.gainSamples.Count; gi++)
                {
                    var gs = k.gainSamples[gi];
                    p.gainSamples.Add(new GainSampleRecord
                    {
                        amplitudeDeg = gs.amplitudeDeg,
                        primaryDispDeg = gs.primaryDispDeg,
                        sensitivity = r.sensitivity,
                        fov = r.fov
                    });
                }
                while (p.gainSamples.Count > 240)
                    p.gainSamples.RemoveAt(0);
            }
            if (k.directionalBiasValid)
            {
                float bw = s.directionalBiasBlocks == 0 ? 1f : 0.30f;
                s.directionalBiasBlocks++;
                s.emaDirectionalBias = Lerp(s.emaDirectionalBias, k.directionalBias, bw);
            }
            if (k.isoConditionCount > 0 && k.isoThroughputBps > 0f)
            {
                float iw = s.measuredIsoBlocks == 0 ? 1f : weight;
                s.measuredIsoBlocks++;
                s.emaIsoThroughputBps = Lerp(s.emaIsoThroughputBps, k.isoThroughputBps, iw);
            }
            if (k.trackingDspSeconds >= 3.0f)
            {
                float tw = s.trackingDspSecTotal < 0.1f ? 1f : weight;
                s.trackingDspSecTotal += k.trackingDspSeconds;
                if (k.trackingJitter > 0f) s.emaTrackingJitter = Lerp(s.emaTrackingJitter, k.trackingJitter, tw);
                if (k.trackingCrossCorrLagMs > 0f)
                    s.emaTrackingLagTauMs = s.emaTrackingLagTauMs <= 0f ? k.trackingCrossCorrLagMs : Lerp(s.emaTrackingLagTauMs, k.trackingCrossCorrLagMs, tw);
                if (k.trackingSpeedMatchShare > 0f || k.trackingSpeedUnderShare > 0f || k.trackingSpeedOverShare > 0f)
                    s.emaSpeedMatchShare = Lerp(s.emaSpeedMatchShare, k.trackingSpeedMatchShare, tw);
                if (k.trackingCenteringNorm > 0f)
                {
                    s.emaTrackingCenteringNorm = Lerp(s.emaTrackingCenteringNorm, k.trackingCenteringNorm, tw);
                    s.emaTrackingEdgeShare = Lerp(s.emaTrackingEdgeShare, k.trackingEdgeShare, tw);
                }
            }
            s.ouState = SpatialAdaptiveDirector.StepOrnsteinUhlenbeck(
                s.ouState,
                new Random(r.seed ^ (s.validBlocks * 9973) ^ ((int)r.skillId * 313)));
            if (k.firstClicks >= 12 && k.firstClickMs > 0)
                s.paceMs = s.paceMs == 0 ? k.firstClickMs : Lerp(s.paceMs,k.firstClickMs,0.3f);
            if (k.lagCount >= 5)
            {
                float rw = s.measuredReversals == 0 ? 1 : weight;
                s.measuredReversals += k.lagCount;
                s.emaReversalLagMs = Lerp(s.emaReversalLagMs,k.reversalLagMs,rw);
                s.emaPredictionBias = Lerp(s.emaPredictionBias,k.predictionBiasRate,rw);
            }
            if (k.postReversalSeconds >= 1.5f)
            {
                float w = s.postReversalSecTotal < 0.1f ? 1f : weight;
                s.postReversalSecTotal += k.postReversalSeconds;
                s.emaPostReversalAcc = Lerp(s.emaPostReversalAcc, k.postReversalAccuracy, w);
            }
            if (k.sustainedStrafeSeconds >= 2.0f)
            {
                float w = s.sustainedStrafeSecTotal < 0.1f ? 1f : weight;
                s.sustainedStrafeSecTotal += k.sustainedStrafeSeconds;
                s.emaSustainedStrafeAcc = Lerp(s.emaSustainedStrafeAcc, k.sustainedStrafeAccuracy, w);
            }
            if (k.mirrorSeconds >= 1.5f)
            {
                float w = s.mirrorSecTotal < 0.1f ? 1f : weight;
                s.mirrorSecTotal += k.mirrorSeconds;
                s.emaMirrorAcc = Lerp(s.emaMirrorAcc, k.mirrorAccuracy, w);
            }
            if (k.antiMirrorSeconds >= 1.5f)
            {
                float w = s.antiMirrorSecTotal < 0.1f ? 1f : weight;
                s.antiMirrorSecTotal += k.antiMirrorSeconds;
                s.emaAntiMirrorAcc = Lerp(s.emaAntiMirrorAcc, k.antiMirrorAccuracy, w);
            }
            if (k.beamBreaks >= 3 && k.beamReconnectMs > 0f)
            {
                float w = s.measuredBeamBreaks == 0 ? 1f : weight;
                s.measuredBeamBreaks += k.beamBreaks;
                s.emaBeamReconnectMs = Lerp(s.emaBeamReconnectMs, k.beamReconnectMs, w);
            }
            if (k.evaluatedStrafeSegments >= 4)
            {
                float w = s.measuredStrafeSegments == 0 ? 1f : weight;
                s.measuredStrafeSegments += k.evaluatedStrafeSegments;
                s.emaAdSpamRate = Lerp(s.emaAdSpamRate, k.adSpamRate, w);
                s.emaStrafePredictability = Lerp(s.emaStrafePredictability, k.strafeRhythmPredictability, w);
            }
            s.emaMeanErrorDeg = Lerp(s.emaMeanErrorDeg,k.meanAngularErrorDeg,weight);
            s.emaMovingShotRate = Lerp(s.emaMovingShotRate,k.movingShotRate,weight);
            s.emaRecoilViolationRate = Lerp(s.emaRecoilViolationRate,k.recoilViolationRate,weight);
            s.emaProjectileLeadErrorDeg = Lerp(s.emaProjectileLeadErrorDeg,k.projectileLeadErrorDeg,weight);
            float gap = k.successRate - SkillCatalog.GetMeta(r.skillId).TargetSuccessRate;
            float level = 55 + (s.difficultyLevel - 0.5f)*38 + gap*45;
            s.ratingMu = Lerp(s.ratingMu,Clamp(level,15,95),0.32f);
        }

        private static bool Comparable(RetentionProbeRecord h, float sensitivity, float fov, float duration) =>
            h.protocol == Protocol && Math.Abs(h.sensitivity-sensitivity) < 0.001f &&
            Math.Abs(h.fov-fov) < 0.01f && Math.Abs(h.activeSeconds-duration) < 0.2f;

        public static List<RetentionProbeRecord> History(UserProfile p, SkillId id, BlockRole role)
        {
            var list = new List<RetentionProbeRecord>();
            float seconds = 0;
            for (int i = p.retentionProbes.Count - 1; i >= 0; i--)
            {
                var h = p.retentionProbes[i];
                if (h.skillId != id || h.role != role || h.protocol != Protocol || h.focus != p.settings.trainingFocus ||
                    (id==SkillId.SHARED_ADS_PRECISION && Math.Abs(h.adsScale-p.settings.adsSensScale) >= 0.001f)) continue;
                if (h.activeSeconds <= 0 || !Comparable(h,p.settings.owSensitivity,p.settings.fovHorizontal,
                    seconds == 0 ? h.activeSeconds : seconds)) continue;
                if (seconds == 0) seconds = h.activeSeconds;
                list.Add(h);
            }
            list.Reverse();
            return list;
        }

        public static string ContextSummary(UserProfile p, SkillId id)
        {
            var series = History(p,id,BlockRole.TransferCheck);
            if (series.Count == 0) return "aguardando teste em contexto";
            var r = series[series.Count-1];
            string note=r.transferVersion==0 ? "histórico anterior" : "veja Contextos";
            if (id == SkillId.VAL_REVEAL)
                return $"{r.accuracy:P0} no primeiro clique   •   {r.preAimDeg:0.00}° iniciais   •   {r.falseStarts} antecipações   /   {note}";
            var time = r.recoveries > 0 ? $"{r.recoveryMs:0} ms em {r.recoveries} retornos" : "tempo ainda indisponível";
            return $"{r.value:P0} em contato   •   {time}   /   {note}";
        }

        public static string DelayedComparison(List<RetentionProbeRecord> series, bool track)
        {
            var last = series.FindLast(x => x.delayed);
            if (last == null) return "Aguardando reavaliação";
            string Format(float v) => track ? v.ToString("P1") : v.ToString("0.00");
            return $"{Format(last.priorOpening)}   →   {Format(last.priorEnd)}   →   {Format(last.value)}    ({last.gapHours:0.0} h)" + (last.speedAccuracyTrade ? "   •   troca entre ritmo e precisão" : "");
        }

        public static string VariationComparison(List<RetentionProbeRecord> series, int minutes)
        {
            float baseline=0, variable=0;
            int n=0,m=0;
            foreach (var h in series)
            {
                if (!h.delayed || h.speedAccuracyTrade || h.trainingMinutes != minutes || h.priorOpening <= 0.01f) continue;
                float change=100f*(h.value/h.priorOpening-1);
                if(h.previousVaried) { variable+=change; m++; }
                else { baseline+=change; n++; }
            }
            return n<4 || m<4 ? $"Referência {n}   /   Variação {m}   •   mínimo de 4 pares por condição" :
                $"Média retida    •    fixa {baseline/n:+0.0;-0.0;0}% (n={n})   /   variável {variable/m:+0.0;-0.0;0}% (n={m})";
        }

        // Descriptive match logs. Never treat an unreported percentage as a zero.
        public static string MatchSummary(List<ExternalMatchRecord> logs, GameAxis game)
        {
            if (logs == null) return $"{game}    /    sem partidas";
            var last = logs.FindLast(m => m.gameAxis == game);
            if (last == null) return $"{game}    /    sem partidas";
            string context = (last.context ?? "").Trim();
            var precision = new List<float>();
            var critical = new List<float>();
            for (int i=logs.Count-1; i>=0 && (precision.Count<10 || critical.Count<10); i--)
            {
                var m=logs[i];
                if (m.gameAxis != game || !string.Equals((m.context ?? "").Trim(),context,StringComparison.OrdinalIgnoreCase)) continue;
                if (!m.noAccuracy && precision.Count < 10) precision.Add(m.accuracyPct);
                if (!m.noCritical && critical.Count < 10) critical.Add(m.headshotPct);
            }
            string Metric(string name,List<float> values)
            {
                if (values.Count == 0) return name + " sem dados";
                int n = values.Count == 10 ? 5 : values.Count;
                float current=0, previous=0;
                for (int i=0; i<values.Count; i++)
                    if (i<n) current+=values[i]/n; else previous+=values[i]/n;
                return values.Count == 10 ? $"{name} {previous:0.0}% → {current:0.0}%" : $"{name} {current:0.0}% (n={n})";
            }
            return $"{game}    /    {(context.Length>0 ? context : "geral")}    •    {Metric("precisão",precision)}    •    {Metric("críticos",critical)}";
        }

        public static string Trend(List<RetentionProbeRecord> series)
        {
            if (series.Count < 6) return $"{series.Count}/6 medições para comparar";
            int n = Math.Min(7, series.Count / 2);
            float early = 0, recent = 0, denominator = 0, accuracyChange = 0;
            for (int i = 0; i < n; i++)
            {
                early += series[i].value / n;
                recent += series[series.Count - n + i].value / n;
                accuracyChange += (series[series.Count - n + i].accuracy - series[i].accuracy) / n;
            }
            for (int i = 0; i < n; i++)
            {
                float a = series[i].value - early, b = series[series.Count - n + i].value - recent;
                denominator += a*a + b*b;
            }
            float diff = recent - early;
            if (early < 0.001f) return "Base inicial insuficiente";
            float pct = 100 * diff / early;
            bool noisy = Math.Abs(diff) <= Math.Max(0.03f*early, 2f*(float)Math.Sqrt(denominator/(n*(n-1))));
            if (!noisy && !SkillCatalog.IsTrack(series[0].skillId) && Math.Abs(accuracyChange) >= 0.03f && accuracyChange * diff < 0)
                return $"Ritmo {pct:+0.0;-0.0;0}%   •   precisão {100*accuracyChange:+0.0;-0.0;0} p.p.";
            return $"{(noisy ? "Inconclusivo" : diff > 0 ? "Tendência de alta" : "Tendência de queda")}  {pct:+0.0;-0.0;0}%";
        }

        public static string NextReview(UserProfile p, DateTime utcNow)
        {
            // Next opening measurements are made about a minute into each task.
            int minutes = p.settings.useCustomDuration ? p.settings.customDurationMinutes : p.settings.sessionDurationMinutes;
            if (minutes<10) return "Treino curto sem testes de referência";
            int duration=minutes>=20 ? 65:45;
            long from=0, until=long.MaxValue;
            int paired=0;
            foreach (var id in new[]{SkillId.VAL_FLICK_CONFIRM,SkillId.OW_REACTIVE_STRAFE})
            {
                var last = p.retentionProbes.FindLast(h=>h.skillId==id && h.protocol==Protocol);
                if (last==null || last.focus!=p.settings.trainingFocus || last.role!=BlockRole.RetentionProbe || last.sessionIndex!=p.sessionsStarted ||
                    !Comparable(last,p.settings.owSensitivity,p.settings.fovHorizontal,duration)) continue;
                var start = p.retentionProbes.FindLast(h=>h.skillId==id && h.protocol==Protocol &&
                    h.role==BlockRole.DailyCalibration && h.sessionIndex==last.sessionIndex);
                if (start==null || !Comparable(start,last.sensitivity,last.fov,duration)) continue;
                paired++;
                from=Math.Max(from,ReviewFrom(start.timestampTicks,last.timestampTicks));
                until=Math.Min(until,last.timestampTicks+TimeSpan.FromHours(72).Ticks);
            }
            if (paired == 0) return "O início do treino mede sua referência.";
            if (utcNow.Ticks>until || from>until) return "Hoje começa uma nova referência de retenção.";
            string Local(long ticks) => new DateTime(ticks,DateTimeKind.Utc).ToLocalTime().ToString("dd/MM HH:mm");
            return utcNow.Ticks>=from ? $"Reavaliação disponível até {Local(until)}" :
                $"Reavaliação    {Local(from)} a {Local(until)}";
        }

        public static HonestProgressReport ComputeHonestProgressReport(UserProfile p)
        {
            var val = History(p, SkillId.VAL_FLICK_CONFIRM, BlockRole.DailyCalibration);
            var ow = History(p, SkillId.OW_REACTIVE_STRAFE, BlockRole.DailyCalibration);
            int delayed = val.FindAll(x => x.delayed).Count + ow.FindAll(x => x.delayed).Count;
            var result = new HonestProgressReport {
                retentionProbeCount = val.Count + ow.Count, delayedCount = delayed, sessionsCompleted = p.totalSessionsCompleted,
                confidenceLabelPt = delayed > 0 ? $"{delayed} reavaliações em dias distintos" : "Construindo a referência inicial",
                summaryPt = $"Flick    {Trend(val)}\nTracking    {Trend(ow)}"
            };
            return result;
        }

        public static string BuildAttentionalFocusCuePt(BlockSpec b, SkillState state)
        {
            if (b == null) return "";
            if (b.skillId == SkillId.VAL_REVEAL) return "Saia pelo lado indicado, pare e clique na cabeça. Com PAUSA, espere. Recuar sem clicar conta como erro.";
            if (b.skillId == SkillId.OW_REACQUIRE) return "Segure o botão esquerdo. O alvo continua em movimento enquanto está oculto. Retome o contato quando voltar.";
            if (b.isStandardizedProbe && b.role != BlockRole.SkillCheck) return SkillCatalog.IsTrack(b.skillId) ?
                "Segure o botão esquerdo e acompanhe o alvo no seu ritmo habitual." : "Um clique por alvo. Mantenha seu ritmo habitual.";
            if (b.skillId == SkillId.VAL_COUNTER_STRAFE) return "Use A ou D a cada tentativa. Pare antes de clicar.";
            if (b.skillId == SkillId.VAL_BURST_RECOIL) return "Desloque-se, pare e confirme em até dois cliques. Aguarde a barra.";
            if (b.skillId == SkillId.OW_DODGE_DUEL) return "Segure o botão esquerdo e alterne A e D enquanto acompanha.";
            if (b.skillId == SkillId.OW_PROJECTILE_LEAD) return "Observe o deslocamento durante o tempo de voo.";
            if (b.skillId == SkillId.SHARED_ADS_PRECISION) return "Segure o botão direito antes de clicar.";
            if (b.skillId == SkillId.SHARED_SWITCH_BURST) return "Segure o botão esquerdo e troque de alvo após cada confirmação.";
            if (b.skillId == SkillId.VAL_MICRO_HEAD) return "Somente a cabeça conta. Ajuste até o centro antes de clicar.";
            if (b.skillId == SkillId.VAL_ANGLE_PEEK) return "Espere aparecer e confirme o primeiro clique.";
            if (SkillCatalog.IsTrack(b.skillId)) return "Segure o botão esquerdo e siga as mudanças de direção.";
            if (b.role == BlockRole.OverloadPush) return "Ritmo rápido • tente acertar antes de o alvo desaparecer.";
            if (b.isStandardizedProbe) return "Um clique por alvo. Mantenha seu ritmo habitual.";
            if (state != null && state.measuredFlicks >= 20 && state.emaOvershootRate > 0.32f) return "Você passou do centro com frequência. Tente encerrar o movimento sobre o alvo.";
            if (state != null && state.measuredFlicks >= 20 && state.emaUndershootRate > 0.32f) return "Você parou antes do centro com frequência. Observe onde termina o primeiro movimento.";
            return "Um clique por alvo. Equilibre precisão e ritmo.";
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;
        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    }
}
