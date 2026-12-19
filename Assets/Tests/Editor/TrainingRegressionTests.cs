using System;
using System.IO;
using System.Collections.Generic;
using Kinesis.Core;
using NUnit.Framework;
using UnityEngine;

namespace Kinesis.Tests
{
    public class TrainingRegressionTests
    {
        private static KinematicSummary FlickSeries(int firstStart, bool misses)
        {
            var a = new KinematicAnalyzer();
            a.BeginBlock(SkillId.VAL_FLICK_CONFIRM);
            a.RecordTargetSpawn(0,10,1);
            for (int i=0;i<=1000;i++)
            {
                int n = i == 0 ? 0 : (i-1)/100;
                int frame = i-100*n;
                float start = n == 0 ? firstStart : 40;
                int side = n%2 == 0 ? 1 : -1;
                float end = misses && n % 2 == 0 ? 8f : 10f;
                float yaw = side * (-5f + end * Mathf.Clamp01((frame-start)/(100-start)));
                float t = i/200f;
                a.RecordSample(new FrameSample { time=t, targetYawDeg=side*5, yawDeg=yaw });
                if (frame != 100) continue;
                a.RecordShot(t,end==10,0,10-end);
                a.RecordTargetSpawn(t,10,1);
            }
            return a.Analyze();
        }

        [TestCase(20)]
        [TestCase(60)]
        public void RespawnOnSameFrameDoesNotReuseHit(int first)
        {
            var k = FlickSeries(first,false);
            Assert.AreEqual(10,k.validFlicks);
            Assert.AreEqual(10,k.firstHits);
            Assert.AreEqual(6,k.capturedFlicks.Count);
            Assert.AreEqual(500,k.timeToFirstDamageMs,0.1f);
            Assert.AreEqual(200,k.reactionMs,10);
        }

        [Test]
        public void MissedAttemptsStillContribute()
        {
            var k = FlickSeries(40,true);
            Assert.AreEqual(10,k.validFlicks);
            Assert.AreEqual(0.5f,k.firstAccuracy);
            Assert.GreaterOrEqual(k.undershootRate,0.5f);
        }

        [Test]
        public void MissingEventsDoNotBecomeMeasurements()
        {
            foreach(SkillId id in SkillCatalog.AllSkills)
            {
                var a = new KinematicAnalyzer();
                a.BeginBlock(id);
                for (int i=0;i<1000;i++) a.RecordSample(new FrameSample {time=i/100f});
                var k=a.Analyze();
                Assert.AreEqual(0,k.reactionMs+k.timeToFirstDamageMs+k.microCorrectionMs+k.fittsThroughputBitsPerSec+k.reversalLagMs);
                Assert.IsFalse(k.qualified);
            }
        }

        [Test]
        public void SemanticHitsRequireTheRequestedAction()
        {
            Assert.IsFalse(SkillCatalog.CountsHit(SkillId.VAL_MICRO_HEAD,false,true,true,true));
            Assert.IsTrue(SkillCatalog.CountsHit(SkillId.VAL_MICRO_HEAD,true,false,true,false));
            Assert.IsFalse(SkillCatalog.CountsHit(SkillId.VAL_COUNTER_STRAFE,true,false,true,false));
            Assert.IsFalse(SkillCatalog.CountsHit(SkillId.VAL_COUNTER_STRAFE,true,true,false,false));
            Assert.IsTrue(SkillCatalog.CountsHit(SkillId.VAL_COUNTER_STRAFE,true,true,true,false));
            Assert.IsFalse(SkillCatalog.CountsHit(SkillId.SHARED_ADS_PRECISION,true,false,true,false));
        }

        [Test]
        public void SignedStrafeAndTimeWeightedTracking()
        {
            var a = new KinematicAnalyzer();
            a.BeginBlock(SkillId.OW_DODGE_DUEL);
            for(int i=1;i<=400;i++)
            {
                float t=i<=100?i/100f:1+(i-100)/300f;
                a.RecordSample(new FrameSample {time=t, lateralSpeed=t<1?4:-4, playerHorizSpeed=4, isOnTarget=t<=1,
                    angularErrorDeg=t>=1 && t<=1.22f ? 3:1 });
            }
            var k=a.Analyze();
            Assert.AreEqual(1,k.movementChanges);
            Assert.AreEqual(2,k.selfStrafeCouplingError,0.05);
            Assert.AreEqual(0.5f,k.timeOnTarget,0.001f);
        }

        [Test]
        public void OcclusionsExcludedAndReacquisitionMeasured()
        {
            var a = new KinematicAnalyzer();
            a.BeginBlock(SkillId.OW_REACQUIRE);
            a.RecordReturn(1);
            for(int i=1;i<=300;i++)
                a.RecordSample(new FrameSample { time=i/100f,hidden=i<=100,isOnTarget=i>=120 });
            var k=a.Analyze();
            Assert.AreEqual(200,k.recoveryMs,1);
            Assert.AreEqual(2,k.eligibleSeconds,0.01);
            Assert.AreEqual(0.905,k.timeOnTarget,0.001);
        }

        private static BlockResult Block(BlockRole role, int index=1) => new BlockResult {
            role=role, sessionIndex=index, skillId=SkillId.VAL_FLICK_CONFIRM, sensitivity=1.6f, fov=103, durationSec=65,
            kinematics=new KinematicSummary { qualified=true, firstClicks=70, successRate=0.92f, firstAccuracy=0.92f, hitsPerSec=2 } };

        [TestCase(23,false)]
        [TestCase(24,true)]
        [TestCase(72,true)]
        [TestCase(73,false)]
        public void OnlyDelayedRechecksCount(int hours,bool expected)
        {
            var p=new UserProfile();
            var now=DateTime.UtcNow;
            AdaptiveCoach.UpdateProfileAfterBlock(p,Block(BlockRole.DailyCalibration),now.AddMinutes(-10));
            AdaptiveCoach.UpdateProfileAfterBlock(p,Block(BlockRole.AdaptiveCore),now.AddMinutes(-5));
            AdaptiveCoach.UpdateProfileAfterBlock(p,Block(BlockRole.RetentionProbe),now);
            AdaptiveCoach.UpdateProfileAfterBlock(p,Block(BlockRole.DailyCalibration,2),now.AddHours(hours));
            Assert.AreEqual(expected,p.retentionProbes[2].delayed);
            Assert.AreEqual(expected?1:0,p.GetSkill(SkillId.VAL_FLICK_CONFIRM).retentionPairs);
        }

        [Test]
        public void IncomparableOrSkippedTrialsCannotChangeLevel()
        {
            var p=new UserProfile();
            foreach (var role in new[]{BlockRole.AdaptiveCore,BlockRole.OverloadPush,BlockRole.MotorVariability,BlockRole.RetentionProbe})
            {
                var b=Block(role);
                if(role==BlockRole.AdaptiveCore) b.completedFull=false;
                if(role==BlockRole.RetentionProbe) b.settingsChanged=true;
                b.endDiffVec.SetUniform(0.91f);
                AdaptiveCoach.UpdateProfileAfterBlock(p,b,DateTime.UtcNow);
            }
            var s=p.GetSkill(SkillId.VAL_FLICK_CONFIRM);
            Assert.AreEqual(0,s.validBlocks);
            Assert.AreEqual(0.45f,s.difficultyLevel,0.001);
            Assert.AreEqual(0,p.retentionProbes.Count);
        }

        [Test]
        public void RegressionMustNotBecomeConfirmedImprovement()
        {
            var p=new UserProfile { totalSessionsCompleted=12 };
            for (int i=0;i<12;i++)
            {
                var b=Block(BlockRole.DailyCalibration,i+1);
                b.kinematics.hitsPerSec=i<6 ? 2:1;
                AdaptiveCoach.UpdateProfileAfterBlock(p,b,DateTime.UtcNow.AddDays(i));
            }
            var report=AdaptiveCoach.ComputeHonestProgressReport(p);
            StringAssert.Contains("queda",report.summaryPt);
            StringAssert.DoesNotContain("confirmada",report.confidenceLabelPt);
            p.settings.owSensitivity=2;
            Assert.AreEqual(0,AdaptiveCoach.ComputeHonestProgressReport(p).retentionProbeCount);
        }

        [Test]
        public void EveryDurationAndControlPair()
        {
            var p=new UserProfile();
            p.settings.useCustomDuration=true;
            for(int minutes=5;minutes<=90;minutes++)
            {
                p.settings.customDurationMinutes=minutes;
                var plan=AdaptiveCoach.BuildSessionPlan(p,DateTime.UtcNow);
                float seconds=0;
                foreach(var b in plan.blocks)
                {
                    Assert.Greater(b.durationSec,30);
                    Assert.AreEqual(1,b.sensMultiplier);
                    seconds+=b.durationSec;
                    if(b.blockIndex<plan.blocks.Count-1) seconds+=AdaptiveCoach.RestSeconds(b.blockIndex,plan.blocks.Count);
                }
                Assert.AreEqual(minutes*60,seconds,0.02);
                if(minutes<10) continue;
                for(int i=0;i<2;i++)
                {
                    var a=plan.blocks[i]; var b=plan.blocks[plan.blocks.Count-2+i];
                    Assert.IsTrue(a.isStandardizedProbe && b.isStandardizedProbe);
                    Assert.AreEqual(a.skillId,b.skillId);
                    Assert.AreEqual(a.durationSec,b.durationSec);
                    Assert.AreEqual(a.initialDifficulty,b.initialDifficulty);
                }
            }
        }

        [Test]
        public void NewTargetUsesItsOwnEntryGeometryAndUnclampedOffset()
        {
            var a = new KinematicAnalyzer();
            a.BeginBlock(SkillId.VAL_FLICK_CONFIRM);
            a.RecordTargetSpawn(0,0.1f,1,new FrameSample{time=0,isOnTarget=true});
            for (int i=1;i<=50;i++) a.RecordSample(new FrameSample{time=i/100f,isOnTarget=true});
            a.RecordShot(.5f,true,0,0);
            a.RecordTargetSpawn(.5f,0.3f,0.4f,new FrameSample{time=.5f,isOnTarget=false});
            for (int i=51;i<=100;i++) a.RecordSample(new FrameSample{time=i/100f,isOnTarget=i>=80});
            a.RecordShot(1,true,0,0);
            var k=a.Analyze();
            Assert.AreEqual(300,k.attempts[1].entryMs,.01);
            Assert.AreEqual(.2f,k.preAimDeg,.001);
            Assert.AreEqual(1f,k.eligibleSeconds,.001);
        }

        [Test]
        public void SpeedGainWithAccuracyLossIsReportedAsTradeoff()
        {
            var series = new List<RetentionProbeRecord>();
            for (int i=0;i<8;i++)
                series.Add(new RetentionProbeRecord { skillId=SkillId.VAL_FLICK_CONFIRM, accuracy=i<4?.95f:.78f, value=i<4?2:2.4f });
            var line=AdaptiveCoach.Trend(series);
            StringAssert.Contains("precisão",line);
            StringAssert.DoesNotContain("Tendência de alta",line);
        }

        [Test]
        public void ReviewWindowRequiresBothMatchedTestsAndCurrentSettings()
        {
            var p=new UserProfile{sessionsStarted=1};
            var now=DateTime.UtcNow;
            AdaptiveCoach.UpdateProfileAfterBlock(p,Block(BlockRole.DailyCalibration),now.AddMinutes(-15));
            StringAssert.DoesNotContain("disponível",AdaptiveCoach.NextReview(p,now.AddHours(25)));
            AdaptiveCoach.UpdateProfileAfterBlock(p,Block(BlockRole.RetentionProbe),now);
            StringAssert.Contains("disponível",AdaptiveCoach.NextReview(p,now.AddHours(25)));
            StringAssert.DoesNotContain("disponível",AdaptiveCoach.NextReview(p,now.AddHours(73)));
            p.settings.owSensitivity=2;
            StringAssert.DoesNotContain("disponível",AdaptiveCoach.NextReview(p,now.AddHours(25)));
        }

        [Test]
        public void HiddenPeekClicksCannotAdvanceSkill()
        {
            var k=new KinematicSummary{shots=30, sampleCount=800,invalidActions=29};
            Assert.IsNotEmpty(KinematicAnalyzer.QualityIssue(SkillId.VAL_ANGLE_PEEK,k,20));
        }

        [Test]
        public void MatchStatsRespectGameContextAndMissingData()
        {
            var sample=new List<ExternalMatchRecord>();
            for(int i=0;i<10;i++)
                sample.Add(new ExternalMatchRecord {gameAxis=GameAxis.Overwatch,context="Treino",accuracyPct=i<5?20:40,noCritical=true});
            sample.Add(new ExternalMatchRecord {gameAxis=GameAxis.Valorant,context="Treino",accuracyPct=99});
            sample.Add(new ExternalMatchRecord {gameAxis=GameAxis.Overwatch,context="Outro",accuracyPct=99});
            sample.Add(new ExternalMatchRecord {gameAxis=GameAxis.Overwatch,context=" treino ",noAccuracy=true,headshotPct=0});
            var line=AdaptiveCoach.MatchSummary(sample,GameAxis.Overwatch).Replace(',','.');
            StringAssert.Contains("20.0% → 40.0%",line);
            StringAssert.Contains("0.0% (n=1)",line);
            StringAssert.DoesNotContain("99",line);
        }

        [Test]
        public void BrokenJsonUsesBackupAndPreservesBothInputs()
        {
            var dir = Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            var repo = new ProfileRepository(dir);
            try
            {
                var p = repo.LoadOrCreate();
                p.settings.owSensitivity=3.4f;
                repo.SaveProfile(p);
                repo.SaveProfile(p);
                File.WriteAllText(repo.ProfilePath,"{");
                Assert.AreEqual(3.4f,repo.LoadOrCreate().settings.owSensitivity);
                Assert.AreEqual("{",File.ReadAllText(Directory.GetFiles(dir,"*.invalid-*")[0]));
                Assert.AreEqual(3.4f,JsonUtility.FromJson<UserProfile>(File.ReadAllText(repo.ProfilePath+".bak")).settings.owSensitivity);
                Assert.AreEqual(3.4f,repo.LoadOrCreate().settings.owSensitivity);
            }
            finally {Directory.Delete(dir,true);}
        }

        [TestCase(1,false)]
        [TestCase(9,true)]
        public void ContinuousTasksRequireSustainedInput(int seconds, bool expected)
        {
            var a=new KinematicAnalyzer();
            a.BeginBlock(SkillId.OW_REACTIVE_STRAFE);
            for(int i=1;i<=1000;i++)
            {
                bool held=i<=seconds*100;
                a.RecordSample(new FrameSample{time=i/100f,isOnTarget=true,isFiring=held});
                if(held && i%5==0) a.RecordShot(i/100f,true,0,0);
            }
            var k=a.Analyze();
            Assert.AreEqual(seconds,k.firingSeconds,0.01);
            Assert.AreEqual(1,k.timeOnTarget,0.01);
            Assert.AreEqual(expected,k.qualified);
        }

        [Test]
        public void DifferentSetupDoesNotHideEarlierMatchingSeries()
        {
            var p=new UserProfile();
            var now=DateTime.UtcNow;
            AdaptiveCoach.UpdateProfileAfterBlock(p,Block(BlockRole.DailyCalibration),now);
            var alt=Block(BlockRole.DailyCalibration,2);
            alt.durationSec=45;
            alt.sensitivity=2;
            AdaptiveCoach.UpdateProfileAfterBlock(p,alt,now.AddDays(1));
            Assert.AreEqual(1,AdaptiveCoach.History(p,alt.skillId,alt.role).Count);
            p.settings.owSensitivity=2;
            Assert.AreEqual(45,AdaptiveCoach.History(p,alt.skillId,alt.role)[0].activeSeconds);
            p.settings.fovHorizontal=90;
            Assert.AreEqual(0,AdaptiveCoach.History(p,alt.skillId,alt.role).Count);
        }

        [Test]
        public void OptionalVariationBalancedAcrossBothGamesAndExcludedFromLevel()
        {
            var p=new UserProfile();
            p.settings.allowSensVariability=true;
            p.settings.sessionDurationMinutes=30;
            float net=0;
            for(int i=0;i<4;i++)
            {
                p.sessionsStarted=i;
                int varied=0;
                foreach(var b in AdaptiveCoach.BuildSessionPlan(p,DateTime.UtcNow).blocks)
                {
                    if (b.role==BlockRole.MotorVariability)
                    {
                        varied++;
                        Assert.IsFalse(b.isStandardizedProbe);
                        net+=b.sensMultiplier-1;
                    }
                    else Assert.AreEqual(1,b.sensMultiplier);
                }
                Assert.AreEqual(i==0 || i==3 ? 2:0,varied);
            }
            Assert.AreEqual(0,net,0.0001);
            var start=DateTime.UtcNow;
            var last=Block(BlockRole.RetentionProbe);
            last.variedSession=true;
            last.trainingMinutes=30;
            AdaptiveCoach.UpdateProfileAfterBlock(p,Block(BlockRole.DailyCalibration),start);
            AdaptiveCoach.UpdateProfileAfterBlock(p,Block(BlockRole.AdaptiveCore),start.AddMinutes(4));
            AdaptiveCoach.UpdateProfileAfterBlock(p,last,start.AddMinutes(15));
            AdaptiveCoach.UpdateProfileAfterBlock(p,Block(BlockRole.DailyCalibration,2),start.AddHours(26));
            Assert.IsTrue(p.retentionProbes[2].previousVaried && p.retentionProbes[2].delayed);
            Assert.AreEqual(0,p.GetSkill(last.skillId).retentionPairs);
            Assert.AreEqual(30,p.retentionProbes[2].trainingMinutes);
        }

        [Test]
        public void DirectionFeedbackNeedsRepeatedValidMisses()
        {
            var k = new KinematicSummary();
            for(int i=0;i<9;i++) k.attempts.Add(new Attempt{widthDeg=2,errorY=-1});
            k.attempts.Add(new Attempt{widthDeg=2,errorY=-1,invalid=true});
            Assert.IsEmpty(KinematicAnalyzer.DirectionalHint(k));
            k.attempts.Add(new Attempt{widthDeg=2,errorX=1});
            StringAssert.Contains("9 de 10 erros ficaram abaixo",KinematicAnalyzer.DirectionalHint(k));
            for(int i=0;i<4;i++) k.attempts.Add(new Attempt{widthDeg=2,errorX=1});
            Assert.IsEmpty(KinematicAnalyzer.DirectionalHint(k));
        }

        [Test]
        public void VersionThreeBackupKeepsPreferencesAndRawHistory()
        {
            var dir = Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            var repo = new ProfileRepository(dir);
            try
            {
                var p=new UserProfile {version=3};
                p.settings.owSensitivity=1.6f;
                p.settings.allowSensVariability=true;
                p.GetSkill(SkillId.VAL_FLICK_CONFIRM).emaUndershootRate=0.4096f;
                p.matchLogs.Add(new ExternalMatchRecord());
                var original=JsonUtility.ToJson(p);
                File.WriteAllText(repo.ProfilePath,original);
                var loaded=repo.LoadOrCreate();
                Assert.AreEqual(original,File.ReadAllText(repo.ProfilePath+".pre-v4"));
                Assert.AreEqual(4,loaded.version);
                Assert.IsFalse(loaded.settings.allowSensVariability);
                Assert.AreEqual(1,loaded.matchLogs.Count);
                Assert.AreEqual(1.6f,loaded.settings.owSensitivity);
                Assert.AreEqual(0,loaded.GetSkill(SkillId.VAL_FLICK_CONFIRM).measuredFlicks);
                repo.SaveProfile(loaded);
                Assert.AreEqual(4,repo.LoadOrCreate().version);
            }
            finally {Directory.Delete(dir,true);}
        }

        [Test]
        public void UtilityCurves_CompensationPreservesZeroVetoAndCompensatesMultiFactor()
        {
            Assert.AreEqual(0f, UtilityCurves.Compensate(0f, 4), 0.0001f);
            float raw3 = 0.8f * 0.8f * 0.8f; // 0.512
            float comp3 = UtilityCurves.Compensate(raw3, 3);
            Assert.Greater(comp3, raw3);
            Assert.LessOrEqual(comp3, 1f);
            Assert.AreEqual(0.5f, UtilityCurves.InverseLerp01(10f, 5f, 15f), 0.0001f);
        }

        [Test]
        public void BotTacticalBrain_ProbeIsDeterministicAndInvariantToPlayerAimAndMovement()
        {
            var profile = BotArchetypeProfile.Get(BotArchetypeId.BenchmarkNeutral);
            var a = new BotTacticalBrain();
            var b = new BotTacticalBrain();
            var rngA = new System.Random(1901);
            var rngB = new System.Random(1901);

            a.Configure(profile, isProbe: true, allowPause: false, allowDepth: true, maxOffsetX: 5.2f, depthSpanZ: 1.5f, anchorX: 0f, anchorZ: 14f, rngA);
            b.Configure(profile, isProbe: true, allowPause: false, allowDepth: true, maxOffsetX: 5.2f, depthSpanZ: 1.5f, anchorX: 0f, anchorZ: 14f, rngB);

            float posA = 0f, posB = 0f;
            for (int step = 0; step < 1200; step++) // 20s @ 60 Hz
            {
                float dt = 1f / 60f;
                a.SyncKinematics(posA, 0f, 14f, a.DesiredHorizSign * 5f, 0f, 0f, true);
                b.SyncKinematics(posB, 0f, 14f, b.DesiredHorizSign * 5f, 0f, 0f, true);

                // Brain A suffers constant crosshair lock + player mirror strafing + damage; Brain B is untouched
                a.UpdatePerception(dt, crosshairErrorDeg: 0.25f, playerLatSpeed: 4.5f, rngA);
                if (step % 45 == 0) a.NotifyDamage(rngA);
                b.UpdatePerception(dt, crosshairErrorDeg: 35f, playerLatSpeed: 0f, rngB);

                a.TickDecision(dt, 0.25f, 0.75f, rngA, out bool revA);
                b.TickDecision(dt, 0.25f, 0.75f, rngB, out bool revB);

                posA += a.DesiredHorizSign * 5f * dt;
                posB += b.DesiredHorizSign * 5f * dt;

                Assert.AreEqual(revA, revB);
                Assert.AreEqual(a.DesiredHorizSign, b.DesiredHorizSign);
                Assert.AreEqual(a.DesiredDepthSign, b.DesiredDepthSign);
                Assert.AreEqual(a.CurrentIntent, b.CurrentIntent);
            }
        }

        [Test]
        public void BotTacticalBrain_TrainingProducesInterleavedShortAndLongStrafesWithoutFlicker()
        {
            var profile = BotArchetypeProfile.Get(BotArchetypeId.OwFlanker);
            var brain = new BotTacticalBrain();
            var rng = new System.Random(4242);
            brain.Configure(profile, isProbe: false, allowPause: false, allowDepth: true, maxOffsetX: 5.2f, depthSpanZ: 2.0f, anchorX: 0f, anchorZ: 13f, rng);

            float posX = 0f;
            float runSec = 0f;
            int shortRuns = 0;
            int longRuns = 0;

            for (int step = 0; step < 1800; step++) // 30s @ 60 Hz
            {
                float dt = 1f / 60f;
                float vx = brain.DesiredHorizSign * 6.2f * brain.TargetSpeedFactor;
                posX = Mathf.Clamp(posX + vx * dt, -5.7f, 5.7f);
                brain.SyncKinematics(posX, 0f, 13f, vx, 0f, 0f, true);
                brain.UpdatePerception(dt, crosshairErrorDeg: (step % 150 < 40) ? 1.2f : 8f, playerLatSpeed: 2.5f, rng);
                brain.TickDecision(dt, 0.22f, 0.78f, rng, out bool rev);
                if (rev)
                {
                    if (runSec < 0.38f) shortRuns++;
                    if (runSec > 0.50f) longRuns++;
                    runSec = 0f;
                }
                else
                {
                    runSec += dt;
                }
            }

            Assert.Greater(shortRuns, 2, "Expected short tactical micro-strafe segments");
            Assert.Greater(longRuns, 2, "Expected committed longer strafe segments");
            Assert.Less(brain.TransitionCount / 30f, 2.5f, "Hysteresis should prevent state flicker above 2.5 transitions/sec");
        }

        [Test]
        public void BotTacticalBrain_ReactsToCrosshairPressureOnlyAfterHumanDelay()
        {
            var profile = BotArchetypeProfile.Get(BotArchetypeId.OwFlanker);
            var brain = new BotTacticalBrain();
            var rng = new System.Random(777);
            brain.Configure(profile, isProbe: false, allowPause: false, allowDepth: false, maxOffsetX: 5.2f, depthSpanZ: 0f, anchorX: 0f, anchorZ: 12f, rng);

            brain.SyncKinematics(0f, 0f, 12f, 5f, 0f, 0f, true);
            brain.NotifyDamage(rng);
            brain.UpdatePerception(0.05f, crosshairErrorDeg: 0.4f, playerLatSpeed: 0f, rng);
            Assert.Less(brain.BB.perceivedThreat01, 0.2f, "AI must not react instantaneously before human reaction latency");

            for (int i = 0; i < 16; i++) // advance ~0.26s past reaction delay
                brain.UpdatePerception(1f / 60f, crosshairErrorDeg: 0.4f, playerLatSpeed: 0f, rng);

            Assert.Greater(brain.BB.perceivedThreat01, 0.5f, "Perceived threat should rise after human delay elapses");
        }

        [Test]
        public void TacticalPeekPlanner_ProducesAllFourValorantPeekStylesInsideCoverGap()
        {
            var profile = BotArchetypeProfile.Get(BotArchetypeId.ValSkirmisher);
            var p = new BotPatternParams { peekDuration = 0.65f, jigglePeekRate = 0.35f, crouchSpamRate = 0.30f };
            var planner = new TacticalPeekPlanner();
            var rng = new System.Random(9001);
            var seen = new HashSet<PeekStyle>();

            for (int i = 0; i < 60; i++)
            {
                PeekPlan plan = planner.NextPeek(profile, p, rng);
                seen.Add(plan.style);
                Assert.Less(Mathf.Abs(plan.exposeX), 1.19f, "Peek exposeX must stay inside pillar gap (-1.2..+1.2)");
            }

            Assert.AreEqual(4, seen.Count, "Expected Jiggle, Tight, WideSwing, and CrouchPeek variations");
        }

        [Test]
        public void PlayerMovementModel_ValorantCounterStrafeStopsFasterThanPassiveReleaseAndDiffersFromOverwatch()
        {
            Vector3 startVel = new Vector3(5.4f, 0f, 0f);
            float dt = 1f / 120f;

            // Valorant passive release vs active opposite-key ('A' while moving right) counter-strafe
            Vector3 vPassive = startVel;
            Vector3 vCounter = startVel;
            int stepsPassiveStop = 0, stepsCounterStop = 0;
            for (int i = 1; i <= 60; i++)
            {
                vPassive = PlayerMovementModel.StepHorizontalVelocity(vPassive, Vector3.zero, false, false, true, MovementTuning.Valorant, dt);
                vCounter = PlayerMovementModel.StepHorizontalVelocity(vCounter, Vector3.left, false, false, true, MovementTuning.Valorant, dt);
                if (stepsPassiveStop == 0 && vPassive.magnitude <= 0.45f) stepsPassiveStop = i;
                if (stepsCounterStop == 0 && vCounter.x <= 0.45f) stepsCounterStop = i;
            }
            Assert.Greater(stepsPassiveStop, 0);
            Assert.Greater(stepsCounterStop, 0);
            Assert.Less(stepsCounterStop, stepsPassiveStop * 0.6f, "Active opposite-key counter-strafe in Valorant must brake substantially faster than passive release");

            // Overwatch instant directional responsiveness vs Valorant
            Vector3 owVel = new Vector3(5.4f, 0f, 0f);
            Vector3 valVel = new Vector3(5.4f, 0f, 0f);
            for (int i = 0; i < 10; i++) // ~83ms
            {
                owVel = PlayerMovementModel.StepHorizontalVelocity(owVel, Vector3.left, false, false, true, MovementTuning.Overwatch, dt);
                valVel = PlayerMovementModel.StepHorizontalVelocity(valVel, Vector3.left, false, false, true, MovementTuning.Valorant, dt);
            }
            Assert.Less(owVel.x, valVel.x, "Overwatch should accelerate faster into an opposite strafe than Valorant");
        }
    }
}
