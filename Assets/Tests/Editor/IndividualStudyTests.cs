using System;
using System.Linq;
using Kinesis.Core;
using NUnit.Framework;
using UnityEngine;

namespace Kinesis.Tests
{
    public class IndividualStudyTests
    {
        const SkillId Flick=SkillId.VAL_FLICK_CONFIRM, Track=SkillId.OW_REACTIVE_STRAFE;
        static readonly DateTime Epoch=new DateTime(2026,1,1,13,0,0,DateTimeKind.Utc);
        static UserProfile Make(SkillId target=Flick,TrainingFocus focus=TrainingFocus.Mixed,int minutes=20)
        {
            var p=new UserProfile();
            p.settings.trainingFocus=focus;
            p.settings.sessionDurationMinutes=minutes;
            Assert.True(IndividualStudy.Enroll(p,target,Epoch));
            return p;
        }
        static IndividualRun Run(UserProfile p)=>IndividualStudy.Latest(p);

        [Test]
        public void ExplicitConsentAndNoPreviewAssignments()
        {
            var p=new UserProfile();
            Assert.False(AdaptiveCoach.BuildSessionPlan(p,Epoch).individualStudy);
            Assert.False(IndividualStudy.Enroll(p,SkillId.VAL_REVEAL,Epoch));
            p.settings.allowSensVariability=true;
            Assert.False(IndividualStudy.Enroll(p,Flick,Epoch));
            p.settings.allowSensVariability=false;
            Assert.True(IndividualStudy.Enroll(p,Flick,Epoch));
            Assert.False(IndividualStudy.Enroll(p,Track,Epoch));
            for(int i=0;i<4;i++) Assert.True(AdaptiveCoach.BuildSessionPlan(p,Epoch).individualStudy);
            Assert.IsEmpty(Run(p).days);
            Assert.AreEqual(0,Run(p).visits);
            IndividualStudy.Interrupt(p,Epoch,StudyOutcome.Stopped);
            Assert.False(AdaptiveCoach.BuildSessionPlan(p,Epoch).individualStudy);
            Assert.True(IndividualStudy.Enroll(p,Track,Epoch));
            Assert.AreEqual(2,p.individualRuns.Count);
        }

        [TestCase(TrainingFocus.Mixed,Flick)]
        [TestCase(TrainingFocus.Mixed,Track)]
        [TestCase(TrainingFocus.Valorant,Flick)]
        [TestCase(TrainingFocus.Overwatch,Track)]
        public void ProtectScheduledChecksAndGuaranteePractice(TrainingFocus focus,SkillId id)
        {
            foreach(int minutes in new[]{20,30})
            {
                var p=Make(id,focus,minutes);
                p.settings.doseFocusSkill=focus==TrainingFocus.Overwatch?8:1;
                foreach(var skill in SkillCatalog.AllSkills) p.GetSkill(skill).validBlocks=9;
                for(int i=0;i<36;i++)
                {
                    p.sessionsStarted=i;
                    foreach(var s in p.skills) s.ratingMu=(i*17+13*(int)s.skillId)%100;
                    Run(p).status=StudyStatus.Stopped;
                    var normal=AdaptiveCoach.BuildSessionPlan(p,Epoch);
                    Run(p).status=StudyStatus.Active;
                    var plan=AdaptiveCoach.BuildSessionPlan(p,Epoch);
                    Assert.True(plan.individualStudy);
                    Assert.True(plan.blocks.Any(b=>b.skillId==id && b.role==BlockRole.AdaptiveCore));
                    Assert.False(plan.blocks.Any(b=>b.doseChangeSec!=0 || b.doseArmSec!=0 || !b.individualStudy ||
                        b.skillId==id && b.role==BlockRole.AdaptiveCore && b.challengeTier!=ChallengeTier.AtLevel));
                    Assert.AreEqual(normal.blocks.Sum(b=>b.durationSec),plan.blocks.Sum(b=>b.durationSec),.01);
                    for(int j=0;j<plan.blocks.Count;j++)
                    {
                        var a=plan.blocks[j]; var b=normal.blocks[j];
                        Assert.AreEqual(b.role,a.role);
                        if(a.isStandardizedProbe)
                        {
                            Assert.AreEqual(b.skillId,a.skillId);
                            Assert.AreEqual(b.deterministicSeed,a.deterministicSeed);
                            Assert.AreEqual(b.durationSec,a.durationSec);
                        }
                    }
                }
            }
        }

        static void Day(UserProfile p,DateTime start,bool live,string issue="")
        {
            var plan=AdaptiveCoach.BuildSessionPlan(p,start);
            var s=new SessionRecord{sessionIndex=plan.sessionIndex,trainingFocus=p.settings.trainingFocus,
                finishedPlan=issue!="partial",sensVariabilityEnabled=false};
            p.sessionsStarted=s.sessionIndex;
            IndividualStudy.Begin(p,plan,s,start);
            int drawn=0;
            foreach(var b in plan.blocks)
            {
                var result=new BlockResult{sessionIndex=s.sessionIndex,skillId=b.skillId,role=b.role,
                    seed=b.deterministicSeed,individualStudy=b.individualStudy,blockIndex=b.blockIndex,studyArm=b.studyArm,
                    liveChanges=b.studyArm==StudyArm.Live?3:0,challengeTier=b.challengeTier,durationSec=b.durationSec,
                    startDiffVec=b.initialDiffVec.Clone(),startDifficulty=b.initialDifficulty,
                    timestampTicks=start.AddMinutes(b.blockIndex+1).Ticks,trainingMinutes=p.settings.sessionDurationMinutes,
                    sensitivity=p.settings.owSensitivity,fov=p.settings.fovHorizontal,doseArmSec=b.doseArmSec,
                    kinematics=new KinematicSummary{qualified=true,hitsPerSec=1.5f,firstClicks=50,firstAccuracy=.8f,
                        timeOnTarget=.7f,eligibleSeconds=63,firingSeconds=60,shots=90,successRate=.7f}};
                if(b.skillId==Run(p).target && b.role==BlockRole.DailyCalibration)
                {
                    if(issue=="seed") result.seed++;
                    if(issue=="few") result.kinematics.firstClicks=2;
                    if(issue=="focus") result.focusLostInterrupted=true;
                }
                if(b.studyArm!=StudyArm.None)
                {
                    Assert.AreEqual(live?StudyArm.Live:StudyArm.Stable,b.studyArm);
                    if(issue=="pause") result.pausedDuringPractice=true;
                    if(issue=="noStart") result.startDiffVec=null;
                    if(issue=="dose") result.doseChangeSec=10;
                    if(issue=="live") result.liveChanges=2;
                }
                s.blockResults.Add(result);
                IndividualStudy.Opening(p,plan,s,result,()=>{ drawn++;return live; });
                AdaptiveCoach.UpdateProfileAfterBlock(p,result,new DateTime(result.timestampTicks,DateTimeKind.Utc));
            }
            Assert.LessOrEqual(drawn,1);
            IndividualStudy.Finish(p,s,start.AddMinutes(30));
            AdaptiveCoach.RecordCompletedPlan(p,s);
            if(s.individualStudy)
            {
                Assert.False(p.retentionProbes.Any(h=>h.sessionIndex==s.sessionIndex &&
                    (h.spacingVersion!=0 || h.planVerified || h.responseVerified)));
            }
        }

        [TestCase(Flick)]
        [TestCase(Track)]
        public void NextOpeningClosesThePriorDayEvenAcrossSaves(SkillId id)
        {
            var p=Make(id);
            Day(p,Epoch,true);
            Assert.AreEqual(StudyOutcome.Awaiting,Run(p).Last.outcome);
            p=JsonUtility.FromJson<UserProfile>(JsonUtility.ToJson(p));
            Day(p,Epoch.AddDays(1),false);
            Assert.AreEqual(StudyOutcome.Measured,Run(p).days[0].outcome);
            Assert.AreEqual(StudyArm.Stable,Run(p).Last.arm);
            for(int i=2;i<32;i++) Day(p,Epoch.AddDays(i),i%4<2);
            Assert.False(IndividualAnalysis.Describe(Run(p)).evaluated);
            Day(p,Epoch.AddDays(32),true);
            Assert.AreEqual(32,Run(p).days.Count);
            Assert.AreEqual(32,IndividualAnalysis.Describe(Run(p)).measured);
            Assert.AreEqual(StudyStatus.Closed,Run(p).status);
            Assert.AreEqual(StudyArm.None,IndividualAnalysis.Describe(Run(p)).favored);
            Assert.AreEqual(0,p.GetSkill(id).retentionPairs);
        }

        [TestCase("pause")]
        [TestCase("partial")]
        [TestCase("noStart")]
        [TestCase("dose")]
        [TestCase("live")]
        public void AssignedDayCannotBeSilentlyReplaced(string issue)
        {
            var p=Make();
            Day(p,Epoch,false,issue);
            Assert.AreEqual(StudyOutcome.Incomplete,Run(p).Last.outcome);
            Assert.False(AdaptiveCoach.BuildSessionPlan(p,Epoch.AddHours(1)).individualStudy);
            Day(p,Epoch.AddDays(1),true);
            Assert.AreEqual(2,Run(p).days.Count);
        }

        [TestCase("seed")]
        [TestCase("few")]
        [TestCase("focus")]
        public void BadOpeningBlocksNewAssignmentAndCannotBeRetried(string issue)
        {
            var p=Make();
            Day(p,Epoch,true);
            Day(p,Epoch.AddDays(1),false,issue);
            Assert.AreEqual(1,Run(p).days.Count);
            Assert.AreEqual(StudyOutcome.InvalidOpening,Run(p).Last.outcome);
        }

        [TestCase(10,StudyOutcome.OutsideWindow)]
        [TestCase(24,StudyOutcome.Measured)]
        [TestCase(48,StudyOutcome.Measured)]
        [TestCase(72,StudyOutcome.Measured)]
        [TestCase(75,StudyOutcome.OutsideWindow)]
        public void ReturnWindow(double hours,StudyOutcome expected)
        {
            var p=Make();
            Day(p,Epoch,true);
            Day(p,Epoch.AddHours(hours),false);
            Assert.AreEqual(expected,Run(p).days[0].outcome);
        }

        [Test]
        public void SettingChangeInterruptsAndNoLateWinner()
        {
            var p=Make();
            Day(p,Epoch,true);
            p.settings.owSensitivity+=.1f;
            Day(p,Epoch.AddDays(1),false);
            Assert.AreEqual(StudyOutcome.Settings,Run(p).Last.outcome);
            IndividualStudy.Refresh(p,Epoch.AddDays(121));
            Assert.AreEqual(StudyStatus.Expired,Run(p).status);
            Assert.False(IndividualAnalysis.Describe(Run(p)).evaluated);
        }

        [Test]
        public void ExactRandomizationIncludesTiesAndBothDirections()
        {
            var scores=new[]{-7,4,0,4,8,-3,1,2};
            for(int goal=-5;goal<=13;goal++)
            {
                int successes=0;
                for(int i=0;i<8;i++)
                for(int j=0;j<i;j++)
                for(int k=0;k<j;k++)
                    if(scores[i]+scores[j]+scores[k]>=goal) successes++;
                Assert.AreEqual(Math.Min(1,2.0*successes/56),IndividualAnalysis.TailBound(scores,3,goal),.00000001);
            }
        }

        [TestCase("live",StudyArm.Live)]
        [TestCase("stable",StudyArm.Stable)]
        [TestCase("trade",StudyArm.None)]
        [TestCase("attrition",StudyArm.None)]
        [TestCase("single",StudyArm.None)]
        [TestCase("opposite",StudyArm.None)]
        [TestCase("phase",StudyArm.None)]
        [TestCase("nochange",StudyArm.None)]
        [TestCase("early",StudyArm.None)]
        public void OnlyConsistentEffectsSurviveGuards(string mode,StudyArm expected)
        {
            var p=Make();
            var r=Run(p);
            for(int i=0;i<32;i++)
            {
                bool live=i%2==0 ^ (i/4%2==0);
                bool improved=live ^ (mode=="stable" || mode=="opposite" && i>=16);
                if(mode=="single") improved=i==2;
                r.days.Add(new StudyDay {arm=live?StudyArm.Live:StudyArm.Stable,phase=mode=="phase"?i%2:i%4,
                    visit=i+1,openTicks=Epoch.AddDays(i).Ticks,closeTicks=Epoch.AddDays(i).AddMinutes(15).Ticks,
                    returnTicks=Epoch.AddDays(i+1).Ticks,baseline=1,follow=improved?1.10f:1,
                    accuracy=.8f,followAccuracy=live && mode=="trade"?.7f:.8f,
                    planned=100,practice=100,changes=live && mode!="nochange"?2:0,
                    outcome=mode=="attrition" && i<4 ? StudyOutcome.Interrupted:StudyOutcome.Measured});
            }
            if(mode!="early") r.status=StudyStatus.Closed;
            var t=IndividualAnalysis.Describe(r);
            Assert.AreEqual(expected,t.favored,t.reason);
            if(mode=="early") Assert.False(t.evaluated);
        }

        // --- Bloco 13.1: Isolamento experimental da adaptação intrabloco ---

        static DifficultyVector MakeVec(float size, float speed, float entropy,
            float sizeSigma = 0.20f, float speedSigma = 0.20f, float entropySigma = 0.20f) =>
            new DifficultyVector
            {
                sizeDiff = size,
                speedDiff = speed,
                entropyDiff = entropy,
                sizeSigma = sizeSigma,
                speedSigma = speedSigma,
                entropySigma = entropySigma
            };

        static void AssertVecEqual(DifficultyVector expected, DifficultyVector actual, float tol = 1e-5f, string msg = "")
        {
            Assert.IsNotNull(expected, msg + " expected null");
            Assert.IsNotNull(actual, msg + " actual null");
            Assert.AreEqual(expected.sizeDiff, actual.sizeDiff, tol, msg + " sizeDiff");
            Assert.AreEqual(expected.speedDiff, actual.speedDiff, tol, msg + " speedDiff");
            Assert.AreEqual(expected.entropyDiff, actual.entropyDiff, tol, msg + " entropyDiff");
            Assert.AreEqual(expected.sizeSigma, actual.sizeSigma, tol, msg + " sizeSigma");
            Assert.AreEqual(expected.speedSigma, actual.speedSigma, tol, msg + " speedSigma");
            Assert.AreEqual(expected.entropySigma, actual.entropySigma, tol, msg + " entropySigma");
        }

        static KinematicSummary MakePerformance(SkillId id, bool high)
        {
            if (id == Flick)
            {
                return high
                    ? new KinematicSummary
                    {
                        qualified = true,
                        shots = 64,
                        hits = 61,
                        firstClicks = 60,
                        firstHits = 57,
                        firstAccuracy = 0.95f,
                        firstClickMs = 340f,
                        successRate = 0.95f,
                        validFlicks = 40,
                        overshootRate = 0.10f,
                        undershootRate = 0.10f,
                        reactionCount = 32,
                        reactionMs = 210f,
                        hitsPerSec = 1.9f
                    }
                    : new KinematicSummary
                    {
                        qualified = true,
                        shots = 64,
                        hits = 40,
                        firstClicks = 60,
                        firstHits = 37,
                        firstAccuracy = 0.62f,
                        firstClickMs = 360f,
                        successRate = 0.625f,
                        validFlicks = 40,
                        overshootRate = 0.35f,
                        undershootRate = 0.15f,
                        reactionCount = 32,
                        reactionMs = 275f,
                        hitsPerSec = 1.1f
                    };
            }
            return high
                ? new KinematicSummary
                {
                    qualified = true,
                    shots = 1200,
                    hits = 936,
                    eligibleSeconds = 66f,
                    firingSeconds = 64f,
                    validReversals = 18,
                    lagCount = 12,
                    reversalLagMs = 185f,
                    meanAngularErrorDeg = 1.3f,
                    timeOnTarget = 0.78f,
                    successRate = 0.78f
                }
                : new KinematicSummary
                {
                    qualified = true,
                    shots = 1200,
                    hits = 480,
                    eligibleSeconds = 66f,
                    firingSeconds = 64f,
                    validReversals = 18,
                    lagCount = 12,
                    reversalLagMs = 265f,
                    meanAngularErrorDeg = 2.0f,
                    timeOnTarget = 0.40f,
                    successRate = 0.40f
                };
        }

        static void RecordDraw(UserProfile p, StudyArm arm, int session)
        {
            var run = Run(p);
            run.visits = 1;
            run.days.Add(new StudyDay { session=session, visit=1, arm=arm, openTicks=Epoch.Ticks });
        }

        static UserProfile Assigned(SkillId id, StudyArm arm)
        {
            var p = Make(id);
            RecordDraw(p, arm, 1);
            return p;
        }

        static BlockResult MakeStudyBlockResult(
            SkillId id,
            StudyArm arm,
            DifficultyVector start,
            DifficultyVector end,
            KinematicSummary k,
            int liveChanges = 0,
            float durationSec = 70f,
            float fatigueIndex = 0.10f)
        {
            return new BlockResult
            {
                individualStudy = true,
                studyArm = arm,
                liveChanges = liveChanges,
                blockIndex = 3,
                sessionIndex = 1,
                skillId = id,
                gameAxis = SkillCatalog.GetMeta(id).Axis,
                role = BlockRole.AdaptiveCore,
                durationSec = durationSec,
                startDifficulty = start.Composite,
                startDiffVec = start.Clone(),
                endDifficulty = end != null ? end.Composite : 0f,
                endDiffVec = end != null ? end.Clone() : null,
                fatigueIndex = fatigueIndex,
                sensMultiplier = 1f,
                completedFull = true,
                challengeTier = ChallengeTier.AtLevel,
                timestampTicks = Epoch.AddMinutes(5).Ticks,
                kinematics = k
            };
        }

        [TestCase(Flick, true)]
        [TestCase(Flick, false)]
        [TestCase(Track, true)]
        [TestCase(Track, false)]
        public void StudyPersistentRecommendationMatchesAcrossLiveAndStable(SkillId id, bool highPerf)
        {
            var initial = MakeVec(0.52f, 0.48f, 0.56f, 0.19f, 0.18f, 0.17f);
            var pLive = Assigned(id, StudyArm.Live);
            var pStable = Assigned(id, StudyArm.Stable);
            pLive.GetSkill(id).diffVec = initial.Clone();
            pLive.GetSkill(id).difficultyLevel = initial.Composite;
            pLive.GetSkill(id).paceMs = 350f;
            pStable.GetSkill(id).diffVec = initial.Clone();
            pStable.GetSkill(id).difficultyLevel = initial.Composite;
            pStable.GetSkill(id).paceMs = 350f;

            var liveEnd = MakeVec(0.79f, 0.74f, 0.71f, 0.14f, 0.15f, 0.16f);
            var rLive = MakeStudyBlockResult(id, StudyArm.Live, initial, liveEnd, MakePerformance(id, highPerf), liveChanges: 4);
            var rStable = MakeStudyBlockResult(id, StudyArm.Stable, initial, initial, MakePerformance(id, highPerf), liveChanges: 0);

            AdaptiveCoach.UpdateProfileAfterBlock(pLive, rLive, Epoch.AddMinutes(5));
            AdaptiveCoach.UpdateProfileAfterBlock(pStable, rStable, Epoch.AddMinutes(5));

            Assert.IsTrue(rLive.studyRecalibrationApplied);
            Assert.IsTrue(rStable.studyRecalibrationApplied);
            AssertVecEqual(pStable.GetSkill(id).diffVec, pLive.GetSkill(id).diffVec, msg: "SkillState.diffVec");
            AssertVecEqual(rStable.persistentDiffVec, rLive.persistentDiffVec, msg: "BlockResult.persistentDiffVec");
            Assert.AreEqual(pStable.GetSkill(id).difficultyLevel, pLive.GetSkill(id).difficultyLevel, 1e-5f);
            Assert.AreEqual(rStable.persistentDifficulty, rLive.persistentDifficulty, 1e-5f);
        }

        [TestCase(Flick)]
        [TestCase(Track)]
        public void LivePersistentRecommendationIsIndependentOfTemporaryEndDiffVec(SkillId id)
        {
            var initial = MakeVec(0.50f, 0.50f, 0.50f);
            var endVectors = new[]
            {
                MakeVec(0.15f, 0.15f, 0.15f),
                MakeVec(0.50f, 0.50f, 0.50f),
                MakeVec(0.92f, 0.89f, 0.91f),
                null
            };

            DifficultyVector baselinePersistent = null;
            for (int i = 0; i < endVectors.Length; i++)
            {
                var p = Assigned(id, StudyArm.Live);
                p.GetSkill(id).diffVec = initial.Clone();
                p.GetSkill(id).difficultyLevel = initial.Composite;
                var r = MakeStudyBlockResult(id, StudyArm.Live, initial, endVectors[i], MakePerformance(id, true), liveChanges: i + 1);
                AdaptiveCoach.UpdateProfileAfterBlock(p, r, Epoch.AddMinutes(5));

                if (baselinePersistent == null)
                    baselinePersistent = p.GetSkill(id).diffVec.Clone();
                else
                    AssertVecEqual(baselinePersistent, p.GetSkill(id).diffVec, msg: "variant " + i);
            }
            Assert.Greater(baselinePersistent.Composite, initial.Composite);
            Assert.Less(baselinePersistent.Composite, 0.60f, "Must apply a single between-block step, not accumulate endDiffVec");
        }

        [TestCase(Flick)]
        [TestCase(Track)]
        public void StableCanProgressBetweenBlocks(SkillId id)
        {
            var initial = MakeVec(0.50f, 0.50f, 0.50f);
            var p = Assigned(id, StudyArm.Stable);
            p.GetSkill(id).diffVec = initial.Clone();
            p.GetSkill(id).difficultyLevel = initial.Composite;

            var r = MakeStudyBlockResult(id, StudyArm.Stable, initial, initial, MakePerformance(id, true), liveChanges: 0);
            AdaptiveCoach.UpdateProfileAfterBlock(p, r, Epoch.AddMinutes(5));

            Assert.Greater(p.GetSkill(id).diffVec.Composite, initial.Composite);
            Assert.Greater(r.persistentDiffVec.Composite, initial.Composite);
            AssertVecEqual(initial, r.endDiffVec, msg: "Stable telemetry must remain constant during the block");
            Assert.AreEqual(0, r.liveChanges);
        }

        [TestCase(Flick)]
        [TestCase(Track)]
        public void StableCanReduceDifficultyBetweenBlocksWhenJustified(SkillId id)
        {
            var initial = MakeVec(0.60f, 0.60f, 0.60f);
            var p = Assigned(id, StudyArm.Stable);
            p.GetSkill(id).diffVec = initial.Clone();
            p.GetSkill(id).difficultyLevel = initial.Composite;

            var r = MakeStudyBlockResult(id, StudyArm.Stable, initial, initial, MakePerformance(id, false), liveChanges: 0, fatigueIndex: 0.15f);
            AdaptiveCoach.UpdateProfileAfterBlock(p, r, Epoch.AddMinutes(5));

            Assert.Less(p.GetSkill(id).diffVec.Composite, initial.Composite);
            Assert.Less(r.persistentDiffVec.Composite, initial.Composite);
            AssertVecEqual(initial, r.endDiffVec, msg: "Stable telemetry must remain constant during the block");
            Assert.AreEqual(0, r.liveChanges);
        }

        [TestCase(Flick, StudyArm.Live)]
        [TestCase(Flick, StudyArm.Stable)]
        [TestCase(Track, StudyArm.Live)]
        [TestCase(Track, StudyArm.Stable)]
        public void StudyRecalibrationPreservesFatigueProtection(SkillId id, StudyArm arm)
        {
            var initial = MakeVec(0.62f, 0.62f, 0.62f);
            var end = arm == StudyArm.Live ? MakeVec(0.45f, 0.45f, 0.45f) : initial.Clone();

            var pFatigued = Assigned(id, arm);
            pFatigued.GetSkill(id).diffVec = initial.Clone();
            pFatigued.GetSkill(id).difficultyLevel = initial.Composite;
            var rFatigued = MakeStudyBlockResult(id, arm, initial, end, MakePerformance(id, false),
                liveChanges: arm == StudyArm.Live ? 3 : 0, fatigueIndex: SessionFatigueTracker.FatiguedScore);
            AdaptiveCoach.UpdateProfileAfterBlock(pFatigued, rFatigued, Epoch.AddMinutes(5));

            AssertVecEqual(initial, pFatigued.GetSkill(id).diffVec, msg: "Fatigued downward drop must be blocked");
            AssertVecEqual(initial, rFatigued.persistentDiffVec, msg: "Persistent recommendation must stay at baseline when fatigued");

            var pFresh = Assigned(id, arm);
            pFresh.GetSkill(id).diffVec = initial.Clone();
            pFresh.GetSkill(id).difficultyLevel = initial.Composite;
            var rFresh = MakeStudyBlockResult(id, arm, initial, end, MakePerformance(id, false),
                liveChanges: arm == StudyArm.Live ? 3 : 0, fatigueIndex: 0.20f);
            AdaptiveCoach.UpdateProfileAfterBlock(pFresh, rFresh, Epoch.AddMinutes(5));

            Assert.Less(pFresh.GetSkill(id).diffVec.Composite, initial.Composite, "Fresh control should reduce difficulty");
        }

        [TestCase(StudyArm.Live)]
        [TestCase(StudyArm.Stable)]
        public void StudyRecalibrationPreservesSampleSufficiencyGuards(StudyArm arm)
        {
            var initial = MakeVec(0.50f, 0.50f, 0.50f);
            var raisedEnd = arm == StudyArm.Live ? MakeVec(0.70f, 0.70f, 0.70f) : initial.Clone();

            // Flick: fewer than 24 shots
            var pFlick = Assigned(Flick, arm);
            pFlick.GetSkill(Flick).diffVec = initial.Clone();
            var lowFlick = MakePerformance(Flick, true);
            lowFlick.shots = 20;
            var rFlick = MakeStudyBlockResult(Flick, arm, initial, raisedEnd, lowFlick, liveChanges: arm == StudyArm.Live ? 2 : 0);
            AdaptiveCoach.UpdateProfileAfterBlock(pFlick, rFlick, Epoch.AddMinutes(5));
            AssertVecEqual(initial, pFlick.GetSkill(Flick).diffVec, msg: "Flick with <24 shots must not adjust");

            // Flick: slowed pace guard (firstClickMs > paceMs * 1.12)
            var pPace = Assigned(Flick, arm);
            pPace.GetSkill(Flick).diffVec = initial.Clone();
            pPace.GetSkill(Flick).paceMs = 300f;
            var slowFlick = MakePerformance(Flick, true);
            slowFlick.firstClickMs = 360f;
            var rPace = MakeStudyBlockResult(Flick, arm, initial, raisedEnd, slowFlick, liveChanges: arm == StudyArm.Live ? 2 : 0);
            AdaptiveCoach.UpdateProfileAfterBlock(pPace, rPace, Epoch.AddMinutes(5));
            AssertVecEqual(initial, pPace.GetSkill(Flick).diffVec, msg: "Slowed Flick pace must not progress");

            // Tracking: insufficient reversals (< 6)
            var pRev = Assigned(Track, arm);
            pRev.GetSkill(Track).diffVec = initial.Clone();
            var lowRev = MakePerformance(Track, true);
            lowRev.validReversals = 4;
            var rRev = MakeStudyBlockResult(Track, arm, initial, raisedEnd, lowRev, liveChanges: arm == StudyArm.Live ? 2 : 0);
            AdaptiveCoach.UpdateProfileAfterBlock(pRev, rRev, Epoch.AddMinutes(5));
            AssertVecEqual(initial, pRev.GetSkill(Track).diffVec, msg: "Tracking with <6 reversals must not adjust");

            // Tracking: insufficient eligible seconds (< 14)
            var pSec = Assigned(Track, arm);
            pSec.GetSkill(Track).diffVec = initial.Clone();
            var lowSec = MakePerformance(Track, true);
            lowSec.eligibleSeconds = 12f;
            var rSec = MakeStudyBlockResult(Track, arm, initial, raisedEnd, lowSec, liveChanges: arm == StudyArm.Live ? 2 : 0);
            AdaptiveCoach.UpdateProfileAfterBlock(pSec, rSec, Epoch.AddMinutes(5));
            AssertVecEqual(initial, pSec.GetSkill(Track).diffVec, msg: "Tracking with <14s eligible must not adjust");

            // Tracking: short block duration (< 16s)
            var pDur = Assigned(Track, arm);
            pDur.GetSkill(Track).diffVec = initial.Clone();
            var rDur = MakeStudyBlockResult(Track, arm, initial, raisedEnd, MakePerformance(Track, true),
                liveChanges: arm == StudyArm.Live ? 2 : 0, durationSec: 15f);
            AdaptiveCoach.UpdateProfileAfterBlock(pDur, rDur, Epoch.AddMinutes(5));
            AssertVecEqual(initial, pDur.GetSkill(Track).diffVec, msg: "Tracking with <16s duration must not adjust");
        }

        [TestCase("incomplete", StudyArm.Live)]
        [TestCase("incomplete", StudyArm.Stable)]
        [TestCase("settings", StudyArm.Live)]
        [TestCase("focus", StudyArm.Live)]
        [TestCase("unqualified", StudyArm.Stable)]
        [TestCase("nullKinematics", StudyArm.Live)]
        [TestCase("paused", StudyArm.Live)]
        [TestCase("paused", StudyArm.Stable)]
        [TestCase("restModified", StudyArm.Live)]
        [TestCase("sensMult", StudyArm.Live)]
        [TestCase("stretch", StudyArm.Live)]
        [TestCase("dose", StudyArm.Live)]
        [TestCase("zeroDuration", StudyArm.Stable)]
        [TestCase("nanRate", StudyArm.Live)]
        [TestCase("outOfRangeRate", StudyArm.Stable)]
        public void InvalidStudyBlocksDoNotUpdatePersistentDifficulty(string mode, StudyArm arm)
        {
            var initial = MakeVec(0.55f, 0.55f, 0.55f);
            var end = arm == StudyArm.Live ? MakeVec(0.82f, 0.80f, 0.78f) : initial.Clone();
            var p = Assigned(Flick, arm);
            p.GetSkill(Flick).diffVec = initial.Clone();
            p.GetSkill(Flick).difficultyLevel = initial.Composite;

            var r = MakeStudyBlockResult(Flick, arm, initial, end, MakePerformance(Flick, true), liveChanges: arm == StudyArm.Live ? 4 : 0);
            switch (mode)
            {
                case "incomplete": r.completedFull = false; break;
                case "settings": r.settingsChanged = true; break;
                case "focus": r.focusLostInterrupted = true; break;
                case "unqualified": r.kinematics.qualified = false; break;
                case "nullKinematics": r.kinematics = null; break;
                case "paused": r.pausedDuringPractice = true; break;
                case "restModified": r.restBeforeModified = true; break;
                case "sensMult": r.sensMultiplier = 1.08f; break;
                case "stretch": r.challengeTier = ChallengeTier.Stretch; break;
                case "dose": r.doseChangeSec = 15; break;
                case "zeroDuration": r.durationSec = 0f; break;
                case "nanRate": r.kinematics.successRate = float.NaN; break;
                case "outOfRangeRate": r.kinematics.successRate = 1.25f; break;
            }

            AdaptiveCoach.UpdateProfileAfterBlock(p, r, Epoch.AddMinutes(5));

            AssertVecEqual(initial, p.GetSkill(Flick).diffVec, msg: "Invalid block mode=" + mode);
            Assert.IsFalse(r.studyRecalibrationApplied, "Invalid block must not mark recalibration applied: " + mode);
            Assert.IsNull(r.persistentDiffVec, "Invalid block must not emit persistentDiffVec: " + mode);
        }

        [TestCase(Flick, StudyArm.Live, true)]
        [TestCase(Flick, StudyArm.Stable, true)]
        [TestCase(Track, StudyArm.Live, false)]
        [TestCase(Track, StudyArm.Stable, false)]
        public void StudyRecalibrationIsNeverAppliedTwice(SkillId id, StudyArm arm, bool explicitStartVec)
        {
            var initial = MakeVec(0.50f, 0.50f, 0.50f);
            var end = arm == StudyArm.Live ? MakeVec(0.85f, 0.85f, 0.85f) : initial.Clone();
            var p = Assigned(id, arm);
            p.GetSkill(id).diffVec = initial.Clone();
            p.GetSkill(id).difficultyLevel = initial.Composite;

            var r = MakeStudyBlockResult(id, arm, initial, end, MakePerformance(id, true), liveChanges: arm == StudyArm.Live ? 5 : 0);
            AdaptiveCoach.UpdateProfileAfterBlock(p, r, Epoch.AddMinutes(5));
            var afterFirst = p.GetSkill(id).diffVec.Clone();
            var firstPersistent = r.persistentDiffVec.Clone();
            Assert.Greater(afterFirst.Composite, initial.Composite);

            // Second invocation with same BlockResult must NOT re-apply recalibration
            if (!explicitStartVec) r.startDiffVec = null;
            AdaptiveCoach.UpdateProfileAfterBlock(p, r, Epoch.AddMinutes(6));
            AssertVecEqual(afterFirst, p.GetSkill(id).diffVec, msg: "Second call must not double-step");
            AssertVecEqual(firstPersistent, r.persistentDiffVec, msg: "persistentDiffVec must remain stable");

            // Even after JSON round-trip, the applied flag prevents duplicate recalibration
            var reloadedResult = JsonUtility.FromJson<BlockResult>(JsonUtility.ToJson(r));
            AdaptiveCoach.UpdateProfileAfterBlock(p, reloadedResult, Epoch.AddMinutes(7));
            AssertVecEqual(afterFirst, p.GetSkill(id).diffVec, msg: "Reloaded result must not double-step");
        }

        [Test]
        public void NonStudyTrainingAndNonStudiedSkillsPreserveOriginalBehavior()
        {
            // 1. Normal training (outside study) continues to persist endDiffVec directly on AtLevel
            var pNormal = new UserProfile();
            pNormal.GetSkill(Flick).diffVec = MakeVec(0.50f, 0.50f, 0.50f);
            var normalEnd = MakeVec(0.68f, 0.64f, 0.62f);
            var rNormal = new BlockResult
            {
                individualStudy = false,
                studyArm = StudyArm.None,
                skillId = Flick,
                role = BlockRole.AdaptiveCore,
                durationSec = 70f,
                startDifficulty = 0.50f,
                startDiffVec = MakeVec(0.50f, 0.50f, 0.50f),
                endDifficulty = normalEnd.Composite,
                endDiffVec = normalEnd.Clone(),
                completedFull = true,
                sensMultiplier = 1f,
                challengeTier = ChallengeTier.AtLevel,
                kinematics = MakePerformance(Flick, false) // low aggregate would drop under study rule, but normal uses endDiffVec
            };
            AdaptiveCoach.UpdateProfileAfterBlock(pNormal, rNormal, Epoch);
            AssertVecEqual(normalEnd, pNormal.GetSkill(Flick).diffVec, msg: "Normal AtLevel must preserve endDiffVec");
            Assert.IsFalse(rNormal.studyRecalibrationApplied);
            Assert.IsNull(rNormal.persistentDiffVec);

            // 2. Non-studied skill inside an active study session (studyArm == None) also preserves normal behavior
            var pStudy = Make(Flick, TrainingFocus.Mixed, 20);
            pStudy.GetSkill(Track).diffVec = MakeVec(0.50f, 0.50f, 0.50f);
            var otherEnd = MakeVec(0.66f, 0.63f, 0.61f);
            var rOther = new BlockResult
            {
                individualStudy = true,
                studyArm = StudyArm.None,
                skillId = Track,
                role = BlockRole.AdaptiveCore,
                durationSec = 70f,
                startDifficulty = 0.50f,
                startDiffVec = MakeVec(0.50f, 0.50f, 0.50f),
                endDifficulty = otherEnd.Composite,
                endDiffVec = otherEnd.Clone(),
                completedFull = true,
                sensMultiplier = 1f,
                challengeTier = ChallengeTier.AtLevel,
                kinematics = MakePerformance(Track, false)
            };
            AdaptiveCoach.UpdateProfileAfterBlock(pStudy, rOther, Epoch);
            AssertVecEqual(otherEnd, pStudy.GetSkill(Track).diffVec, msg: "Non-studied skill in study session must keep normal rule");
            Assert.IsFalse(rOther.studyRecalibrationApplied);
            Assert.IsNull(rOther.persistentDiffVec);
        }

        [TestCase(Flick)]
        [TestCase(Track)]
        public void StandardizedOpeningAndClosingProbesRemainInvariant(SkillId id)
        {
            var p = Make(id, TrainingFocus.Mixed, 20);
            p.GetSkill(id).diffVec = MakeVec(0.72f, 0.68f, 0.75f);
            p.GetSkill(id).difficultyLevel = p.GetSkill(id).diffVec.Composite;

            var plan = AdaptiveCoach.BuildSessionPlan(p, Epoch);
            var opening = plan.blocks.First(b => b.skillId == id && b.role == BlockRole.DailyCalibration);
            var closing = plan.blocks.First(b => b.skillId == id && b.role == BlockRole.RetentionProbe);

            Assert.IsTrue(opening.isStandardizedProbe);
            Assert.IsTrue(closing.isStandardizedProbe);
            Assert.AreEqual(StudyArm.None, opening.studyArm);
            Assert.AreEqual(StudyArm.None, closing.studyArm);
            Assert.AreEqual(0.55f, opening.initialDifficulty, 1e-5f);
            Assert.AreEqual(0.55f, closing.initialDifficulty, 1e-5f);

            var beforeSkill = p.GetSkill(id).diffVec.Clone();
            var probeResult = new BlockResult
            {
                individualStudy = true,
                studyArm = StudyArm.None,
                blockIndex = opening.blockIndex,
                sessionIndex = plan.sessionIndex,
                skillId = id,
                role = BlockRole.DailyCalibration,
                durationSec = opening.durationSec,
                startDifficulty = 0.55f,
                startDiffVec = MakeVec(0.55f, 0.55f, 0.55f),
                endDifficulty = 0.55f,
                endDiffVec = MakeVec(0.55f, 0.55f, 0.55f),
                completedFull = true,
                sensMultiplier = 1f,
                seed = opening.deterministicSeed,
                timestampTicks = Epoch.AddMinutes(1).Ticks,
                kinematics = MakePerformance(id, true)
            };
            AdaptiveCoach.UpdateProfileAfterBlock(p, probeResult, Epoch.AddMinutes(1));
            AssertVecEqual(beforeSkill, p.GetSkill(id).diffVec, msg: "Opening probe must not modify persistent diffVec");
            Assert.IsFalse(probeResult.studyRecalibrationApplied);

            // Even after a study practice block changes SkillState.diffVec, RefreshBlock on closing probe stays 0.55
            RecordDraw(p, StudyArm.Stable, plan.sessionIndex);
            var practiceResult = MakeStudyBlockResult(id, StudyArm.Stable, beforeSkill, beforeSkill, MakePerformance(id, true));
            practiceResult.sessionIndex = plan.sessionIndex;
            AdaptiveCoach.UpdateProfileAfterBlock(p, practiceResult, Epoch.AddMinutes(5));
            Assert.Greater(p.GetSkill(id).diffVec.Composite, beforeSkill.Composite);

            AdaptiveCoach.RefreshBlock(closing, p);
            Assert.AreEqual(0.55f, closing.initialDifficulty, 1e-5f);
            AssertVecEqual(MakeVec(0.55f, 0.55f, 0.55f), closing.initialDiffVec, msg: "Closing probe must stay fixed at 0.55");
        }

        [Test]
        public void FlickAndReactiveTrackingUseSkillSpecificMultidimensionalRules()
        {
            var initial = MakeVec(0.55f, 0.55f, 0.55f);

            // Flick: clean high accuracy -> tightens sizeDiff; low accuracy with high overshoot -> eases sizeDiff
            var pFlickUp = Assigned(Flick, StudyArm.Stable);
            pFlickUp.GetSkill(Flick).diffVec = initial.Clone();
            AdaptiveCoach.UpdateProfileAfterBlock(pFlickUp,
                MakeStudyBlockResult(Flick, StudyArm.Stable, initial, initial, MakePerformance(Flick, true)), Epoch);
            Assert.Greater(pFlickUp.GetSkill(Flick).diffVec.sizeDiff, initial.sizeDiff);
            Assert.AreEqual(initial.speedDiff, pFlickUp.GetSkill(Flick).diffVec.speedDiff, 1e-5f);
            Assert.AreEqual(initial.entropyDiff, pFlickUp.GetSkill(Flick).diffVec.entropyDiff, 1e-5f);

            var pFlickDown = Assigned(Flick, StudyArm.Stable);
            pFlickDown.GetSkill(Flick).diffVec = initial.Clone();
            AdaptiveCoach.UpdateProfileAfterBlock(pFlickDown,
                MakeStudyBlockResult(Flick, StudyArm.Stable, initial, initial, MakePerformance(Flick, false)), Epoch);
            Assert.Less(pFlickDown.GetSkill(Flick).diffVec.sizeDiff, initial.sizeDiff);
            Assert.AreEqual(initial.entropyDiff, pFlickDown.GetSkill(Flick).diffVec.entropyDiff, 1e-5f);

            // Reactive Tracking: clean high contact + fast reversal lag -> escalates entropyDiff;
            // low contact + slow reversal lag -> eases entropyDiff
            var pTrackUp = Assigned(Track, StudyArm.Stable);
            pTrackUp.GetSkill(Track).diffVec = initial.Clone();
            AdaptiveCoach.UpdateProfileAfterBlock(pTrackUp,
                MakeStudyBlockResult(Track, StudyArm.Stable, initial, initial, MakePerformance(Track, true)), Epoch);
            Assert.Greater(pTrackUp.GetSkill(Track).diffVec.entropyDiff, initial.entropyDiff);
            Assert.AreEqual(initial.sizeDiff, pTrackUp.GetSkill(Track).diffVec.sizeDiff, 1e-5f);

            var pTrackDown = Assigned(Track, StudyArm.Stable);
            pTrackDown.GetSkill(Track).diffVec = initial.Clone();
            AdaptiveCoach.UpdateProfileAfterBlock(pTrackDown,
                MakeStudyBlockResult(Track, StudyArm.Stable, initial, initial, MakePerformance(Track, false)), Epoch);
            Assert.Less(pTrackDown.GetSkill(Track).diffVec.entropyDiff, initial.entropyDiff);
            Assert.AreEqual(initial.sizeDiff, pTrackDown.GetSkill(Track).diffVec.sizeDiff, 1e-5f);

            // Different performances legitimately produce different recommendations
            Assert.AreNotEqual(pTrackUp.GetSkill(Track).diffVec.Composite, pTrackDown.GetSkill(Track).diffVec.Composite);
        }

        [TestCase(Flick, StudyArm.Live)]
        [TestCase(Track, StudyArm.Stable)]
        public void DifficultyVectorReferencesAreIndependentWithoutSharedMutations(SkillId id, StudyArm arm)
        {
            var p = Assigned(id, arm);
            p.GetSkill(id).diffVec = MakeVec(0.50f, 0.52f, 0.54f);
            p.GetSkill(id).difficultyLevel = p.GetSkill(id).diffVec.Composite;

            var spec1 = new BlockSpec { skillId = id, role = BlockRole.AdaptiveCore, individualStudy = true, studyArm = arm };
            AdaptiveCoach.RefreshBlock(spec1, p);
            var startCopy = spec1.initialDiffVec.Clone();
            var endCopy = arm == StudyArm.Live ? MakeVec(0.75f, 0.72f, 0.70f) : spec1.initialDiffVec.Clone();

            var result = MakeStudyBlockResult(id, arm, startCopy, endCopy, MakePerformance(id, true), liveChanges: arm == StudyArm.Live ? 3 : 0);
            AdaptiveCoach.UpdateProfileAfterBlock(p, result, Epoch.AddMinutes(5));

            var spec2 = new BlockSpec { skillId = id, role = BlockRole.AdaptiveCore, individualStudy = true, studyArm = arm };
            AdaptiveCoach.RefreshBlock(spec2, p);

            var stateVec = p.GetSkill(id).diffVec;
            Assert.AreNotSame(spec1.initialDiffVec, stateVec);
            Assert.AreNotSame(result.startDiffVec, result.endDiffVec);
            Assert.AreNotSame(result.startDiffVec, result.persistentDiffVec);
            Assert.AreNotSame(result.endDiffVec, result.persistentDiffVec);
            Assert.AreNotSame(result.persistentDiffVec, stateVec);
            Assert.AreNotSame(spec2.initialDiffVec, stateVec);
            Assert.AreNotSame(spec2.initialDiffVec, result.persistentDiffVec);

            var expectedPersistent = result.persistentDiffVec.Clone();
            var expectedEnd = result.endDiffVec.Clone();
            var expectedStart = result.startDiffVec.Clone();

            // Mutate each vector and confirm zero spillover
            spec1.initialDiffVec.sizeDiff = 0.11f;
            result.startDiffVec.speedDiff = 0.12f;
            result.endDiffVec.entropyDiff = 0.13f;
            result.persistentDiffVec.sizeDiff = 0.14f;
            spec2.initialDiffVec.speedDiff = 0.15f;

            AssertVecEqual(expectedPersistent, stateVec, msg: "SkillState.diffVec must be unaffected by external mutations");
            Assert.AreEqual(expectedStart.sizeDiff, result.startDiffVec.sizeDiff, 1e-5f);
            Assert.AreEqual(expectedEnd.sizeDiff, result.endDiffVec.sizeDiff, 1e-5f);
        }

        [TestCase(Flick)]
        [TestCase(Track)]
        public void TelemetryPreservesActualExperiencedDifficultySeparatelyFromPersistentRecommendation(SkillId id)
        {
            var initial = MakeVec(0.50f, 0.50f, 0.50f);

            // Live: experienced endDiffVec moved far away (0.82), while aggregate performance yields lower persistent step
            var liveEnd = MakeVec(0.84f, 0.80f, 0.82f);
            var pLive = Assigned(id, StudyArm.Live);
            pLive.GetSkill(id).diffVec = initial.Clone();
            var rLive = MakeStudyBlockResult(id, StudyArm.Live, initial, liveEnd, MakePerformance(id, false), liveChanges: 5);
            AdaptiveCoach.UpdateProfileAfterBlock(pLive, rLive, Epoch.AddMinutes(5));

            AssertVecEqual(initial, rLive.startDiffVec, msg: "Live startDiffVec preserved");
            AssertVecEqual(liveEnd, rLive.endDiffVec, msg: "Live experienced endDiffVec must not be falsified");
            Assert.AreEqual(liveEnd.Composite, rLive.endDifficulty, 1e-5f);
            Assert.AreEqual(5, rLive.liveChanges);
            Assert.Less(rLive.persistentDiffVec.Composite, initial.Composite);
            Assert.AreNotEqual(rLive.endDiffVec.Composite, rLive.persistentDiffVec.Composite);

            // Stable: experienced endDiffVec stayed at initial (0.50, 0 live changes), while persistent progressed
            var pStable = Assigned(id, StudyArm.Stable);
            pStable.GetSkill(id).diffVec = initial.Clone();
            var rStable = MakeStudyBlockResult(id, StudyArm.Stable, initial, initial, MakePerformance(id, true), liveChanges: 0);
            AdaptiveCoach.UpdateProfileAfterBlock(pStable, rStable, Epoch.AddMinutes(5));

            AssertVecEqual(initial, rStable.startDiffVec, msg: "Stable startDiffVec preserved");
            AssertVecEqual(initial, rStable.endDiffVec, msg: "Stable experienced endDiffVec must remain initial");
            Assert.AreEqual(initial.Composite, rStable.endDifficulty, 1e-5f);
            Assert.AreEqual(0, rStable.liveChanges);
            Assert.Greater(rStable.persistentDiffVec.Composite, initial.Composite);
        }

        [TestCase(Flick, StudyArm.Stable)]
        [TestCase(Flick, StudyArm.Live)]
        [TestCase(Track, StudyArm.Stable)]
        [TestCase(Track, StudyArm.Live)]
        public void NextBlockWithinAndAcrossSessionsUsesPersistentRecommendation(SkillId id, StudyArm arm)
        {
            var initial = MakeVec(0.50f, 0.50f, 0.50f);
            var p = Make(id, TrainingFocus.Mixed, 30);
            p.GetSkill(id).diffVec = initial.Clone();
            p.GetSkill(id).difficultyLevel = initial.Composite;

            // Session 1 (30-min Mixed contains at least 2 AdaptiveCore blocks of the studied skill)
            var plan1 = AdaptiveCoach.BuildSessionPlan(p, Epoch);
            var s1 = new SessionRecord
            {
                sessionIndex = plan1.sessionIndex,
                trainingFocus = p.settings.trainingFocus,
                finishedPlan = true,
                sensVariabilityEnabled = false
            };
            p.sessionsStarted = s1.sessionIndex;
            IndividualStudy.Begin(p, plan1, s1, Epoch);

            DifficultyVector firstPersistent = null;
            int studyCoreSeen = 0;
            foreach (var b in plan1.blocks)
            {
                AdaptiveCoach.RefreshBlock(b, p);
                if (b.skillId == id && b.role == BlockRole.AdaptiveCore && b.studyArm == arm)
                {
                    studyCoreSeen++;
                    if (studyCoreSeen == 1)
                    {
                        AssertVecEqual(initial, b.initialDiffVec, msg: "Block 1 must start at initial");
                    }
                    else
                    {
                        AssertVecEqual(firstPersistent, b.initialDiffVec, msg: "Subsequent block in same session must start at persistent recommendation");
                        var expectedParams = SkillCatalog.BuildBotParams(id, firstPersistent, p.GetSkill(id), false, b.deterministicSeed);
                        Assert.AreEqual(expectedParams.targetRadius, b.botParams.targetRadius, 1e-5f);
                        Assert.AreEqual(expectedParams.moveSpeedMax, b.botParams.moveSpeedMax, 1e-5f);
                    }
                }

                DifficultyVector endVec = (b.studyArm == StudyArm.Live)
                    ? MakeVec(0.88f, 0.86f, 0.84f)
                    : b.initialDiffVec.Clone();

                var res = new BlockResult
                {
                    sessionIndex = s1.sessionIndex,
                    skillId = b.skillId,
                    role = b.role,
                    seed = b.deterministicSeed,
                    individualStudy = b.individualStudy,
                    blockIndex = b.blockIndex,
                    studyArm = b.studyArm,
                    liveChanges = b.studyArm == StudyArm.Live ? 4 : 0,
                    challengeTier = b.challengeTier,
                    durationSec = b.durationSec,
                    startDifficulty = b.initialDiffVec.Composite,
                    startDiffVec = b.initialDiffVec.Clone(),
                    endDifficulty = endVec.Composite,
                    endDiffVec = endVec.Clone(),
                    timestampTicks = Epoch.AddMinutes(b.blockIndex + 1).Ticks,
                    trainingMinutes = p.settings.sessionDurationMinutes,
                    sensitivity = p.settings.owSensitivity,
                    fov = p.settings.fovHorizontal,
                    doseArmSec = b.doseArmSec,
                    completedFull = true,
                    sensMultiplier = 1f,
                    kinematics = MakePerformance(b.skillId == Track ? Track : Flick, true)
                };
                if (b.skillId != Flick && b.skillId != Track)
                    res.kinematics = new KinematicSummary { qualified = true, shots = 50, hits = 42, firstClicks = 45, firstAccuracy = 0.84f, timeOnTarget = 0.65f, eligibleSeconds = 55f, firingSeconds = 50f, successRate = 0.70f, validReversals = 12 };

                s1.blockResults.Add(res);
                IndividualStudy.Opening(p, plan1, s1, res, () => arm == StudyArm.Live);
                AdaptiveCoach.UpdateProfileAfterBlock(p, res, new DateTime(res.timestampTicks, DateTimeKind.Utc));

                if (b.skillId == id && b.role == BlockRole.AdaptiveCore && b.studyArm == arm && studyCoreSeen == 1)
                {
                    firstPersistent = res.persistentDiffVec.Clone();
                    Assert.Greater(firstPersistent.Composite, initial.Composite);
                    if (arm == StudyArm.Live)
                        Assert.AreNotEqual(endVec.Composite, firstPersistent.Composite);
                }
            }

            Assert.GreaterOrEqual(studyCoreSeen, 2, "Expected at least 2 study AdaptiveCore blocks in 30-min Mixed plan");
            IndividualStudy.Finish(p, s1, Epoch.AddMinutes(35));
            Assert.AreEqual(StudyOutcome.Awaiting, Run(p).Last.outcome);
            if (arm == StudyArm.Stable) Assert.AreEqual(0, Run(p).Last.changes);

            var endOfSession1Persistent = p.GetSkill(id).diffVec.Clone();
            Assert.Greater(endOfSession1Persistent.Composite, initial.Composite);

            // Persist & reload profile, then verify Session 2 uses end-of-Session-1 persistent recommendation
            var reloaded = JsonUtility.FromJson<UserProfile>(JsonUtility.ToJson(p));
            var plan2 = AdaptiveCoach.BuildSessionPlan(reloaded, Epoch.AddDays(1));
            var nextDayCore = plan2.blocks.First(b => b.skillId == id && b.role == BlockRole.AdaptiveCore);
            AdaptiveCoach.RefreshBlock(nextDayCore, reloaded);
            AssertVecEqual(endOfSession1Persistent, nextDayCore.initialDiffVec, msg: "Next session must start from persistent diffVec");
        }

        [TestCase(StudyArm.Live)]
        [TestCase(StudyArm.Stable)]
        public void AuditStudyReplayDoesNotCountPracticeTwice(StudyArm arm)
        {
            var p = Assigned(Flick, arm);
            var initial = p.GetSkill(Flick).diffVec.Clone();
            var r = MakeStudyBlockResult(Flick, arm, initial, initial, MakePerformance(Flick, true));
            string original = JsonUtility.ToJson(r);
            AdaptiveCoach.UpdateProfileAfterBlock(p, r, Epoch);
            Assert.AreEqual(1, p.GetSkill(Flick).validBlocks);
            string after = JsonUtility.ToJson(p);
            var replay = JsonUtility.FromJson<BlockResult>(JsonUtility.ToJson(r));
            AdaptiveCoach.UpdateProfileAfterBlock(p, replay, Epoch.AddMinutes(1));
            AdaptiveCoach.UpdateProfileAfterBlock(p, JsonUtility.FromJson<BlockResult>(original), Epoch.AddMinutes(2));
            Assert.AreEqual(1, p.GetSkill(Flick).validBlocks);
            Assert.AreEqual(after, JsonUtility.ToJson(p));
        }

        [TestCase("rate")]
        [TestCase("sensitivity")]
        [TestCase("sigma")]
        [TestCase("oldVersion")]
        [TestCase("stopped")]
        [TestCase("wrongTarget")]
        [TestCase("missingStart")]
        [TestCase("wrongSession")]
        [TestCase("wrongArm")]
        [TestCase("missingArm")]
        [TestCase("noDraw")]
        public void AuditStudyInvalidInputCannotChangeProfile(string issue)
        {
            var p = Assigned(Flick, StudyArm.Live);
            var initial = p.GetSkill(Flick).diffVec.Clone();
            var r = MakeStudyBlockResult(Flick, StudyArm.Live, initial, MakeVec(.9f,.9f,.9f), MakePerformance(Flick,true));
            switch (issue)
            {
                case "rate": r.kinematics.successRate = float.NaN; break;
                case "sensitivity": r.sensMultiplier = float.NaN; break;
                case "sigma": r.startDiffVec.speedSigma = float.NaN; break;
                case "oldVersion": Run(p).version--; break;
                case "stopped": Run(p).status = StudyStatus.Stopped; break;
                case "wrongTarget": Run(p).target = Track; break;
                case "missingStart": r.startDiffVec = null; break;
                case "wrongSession": r.sessionIndex++; break;
                case "wrongArm": Run(p).Last.arm = StudyArm.Stable; break;
                case "missingArm": r.studyArm = StudyArm.None; break;
                case "noDraw": Run(p).days.Clear(); break;
            }
            string before = JsonUtility.ToJson(p);
            AdaptiveCoach.UpdateProfileAfterBlock(p, r, Epoch);
            Assert.IsFalse(r.studyRecalibrationApplied);
            Assert.IsFalse(float.IsNaN(p.GetSkill(Flick).ratingMu));
            AssertVecEqual(initial, p.GetSkill(Flick).diffVec);
            Assert.AreEqual(before, JsonUtility.ToJson(p));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AuditStudyLiveTrackingKeepsTimingPolicy(bool study)
        {
            // Exercise the runtime controller from EditMode without a scene or real input.
            var p = study ? Make(Track) : new UserProfile();
            var state = p.GetSkill(Track);
            state.ouState = 1f;
            var b = new BlockSpec { skillId = Track, role = BlockRole.AdaptiveCore, individualStudy = study,
                studyArm = study ? StudyArm.Live : StudyArm.None, challengeTier = ChallengeTier.AtLevel };
            AdaptiveCoach.RefreshBlock(b, p);
            var type = Type.GetType("Kinesis.Gameplay.DrillController, Assembly-CSharp", true);
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var host = new GameObject("Study timing test");
            try
            {
                var controller = host.AddComponent(type);
                type.GetProperty("ActiveSpec").SetValue(controller, b);
                type.GetProperty("CurrentDiffVec").SetValue(controller, b.initialDiffVec.Clone());
                type.GetProperty("ElapsedSec").SetValue(controller, 20f);
                type.GetField("_profile", hidden).SetValue(controller, p);
                var analyzer = (KinematicAnalyzer)type.GetField("_analyzer", hidden).GetValue(controller);
                analyzer.BeginBlock(Track);
                for (int i=0; i<=1200; ++i)
                {
                    float t = i / 60f;
                    analyzer.RecordSample(new FrameSample { time=t, isFiring=true, isOnTarget=true, targetRadiusDeg=1 });
                    if (i%6==0) analyzer.RecordShot(t,true,0,0);
                    if (i%60==0) analyzer.RecordTargetReversal(t,i%120==0 ? 1 : -1);
                }
                type.GetMethod("ApplyOnlineDifficultyStep", hidden).Invoke(controller, new object[]{SkillCatalog.GetMeta(Track)});
                Assert.AreEqual(1, type.GetField("_liveChanges",hidden).GetValue(controller));
                var next = (DifficultyVector)type.GetProperty("CurrentDiffVec").GetValue(controller);
                var expected = SkillCatalog.BuildBotParams(Track, next, state, false, b.deterministicSeed);
                float factor = study ? SpatialAdaptiveDirector.OuTimingMultiplier(state.ouState,false) : 1f;
                Assert.AreEqual(expected.reversalIntervalMin * factor, b.botParams.reversalIntervalMin, 1e-6f);
                Assert.AreEqual(expected.reversalIntervalMax * factor, b.botParams.reversalIntervalMax, 1e-6f);
            }
            finally { UnityEngine.Object.DestroyImmediate(host); }
        }

        [Test]
        public void LegacyProtocolVersionCannotMixWithCurrentStudyProtocol()
        {
            var p = Make(Flick);
            var legacy = Run(p);
            legacy.version = 1;

            Assert.IsFalse(IndividualStudy.Matches(legacy, p.settings));
            Assert.IsNull(IndividualStudy.Planned(p, Epoch.AddDays(1)));

            for (int i = 0; i < IndividualStudy.Limit; i++)
            {
                legacy.days.Add(new StudyDay
                {
                    arm = i % 2 == 0 ? StudyArm.Live : StudyArm.Stable,
                    phase = i % 4,
                    visit = i + 1,
                    openTicks = Epoch.AddDays(i).Ticks,
                    closeTicks = Epoch.AddDays(i).AddMinutes(15).Ticks,
                    returnTicks = Epoch.AddDays(i + 1).Ticks,
                    baseline = 1f,
                    follow = 1.1f,
                    accuracy = 0.8f,
                    followAccuracy = 0.8f,
                    planned = 100f,
                    practice = 100f,
                    changes = i % 2 == 0 ? 3 : 0,
                    outcome = StudyOutcome.Measured
                });
            }
            legacy.status = StudyStatus.Closed;
            var desc = IndividualAnalysis.Describe(legacy);
            Assert.IsFalse(desc.evaluated);
            Assert.AreEqual(StudyArm.None, desc.favored);
            Assert.AreEqual("Protocolo diferente da versão atual.", desc.reason);
        }
    }
}
