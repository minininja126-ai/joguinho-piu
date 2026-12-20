using System;
using System.IO;
using System.Threading;
using Kinesis.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Networking;

namespace Kinesis.Tests
{
    public class KinesisCoreTests
    {
        [Test]
        public void Import_AdvancedScenarioNamesCannotAssignRank()
        {
            string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                for(int i=0;i<12;i++)
                    File.WriteAllText(Path.Combine(dir,i+".csv"),"Scenario:,Advanced Jade 1w3ts\nSens Scale:,Overwatch\nHoriz Sens:,1.60\nHit Count:,1\nMiss Count:,99\n");
                var profile = new UserProfile();
                var result = KovaaksImporter.ImportIntoProfile(profile, dir);
                Assert.IsTrue(result.succeeded);
                Assert.AreEqual(12,result.scenariosMapped);
                Assert.AreEqual(1.6f,result.detectedOwSens,0.001f);
                Assert.Less(profile.GetSkill(SkillId.VAL_FLICK_CONFIRM).ratingMu,50);
                StringAssert.DoesNotContain("Jade",result.detectedTierLabel);
            }
            finally { Directory.Delete(dir,true); }
        }

        [Test]
        public void KinematicAnalyzer_DetectsOvershootAndUndershootAndMovingShots()
        {
            // 1. Overshoot synthetic flick: target at +20 deg yaw; flick peaks past +24 deg then settles at +20 deg
            var analyzerOver = new KinematicAnalyzer();
            analyzerOver.BeginBlock(SkillId.VAL_COUNTER_STRAFE, 0.45f);
            analyzerOver.RecordTargetSpawn(0.0f, 20f, 1.0f);

            for (int i = 0; i <= 40; i++)
            {
                float t = i * 0.01f;
                float yaw;
                if (t < 0.12f) yaw = 0f; // 120ms reaction
                else if (t < 0.24f) yaw = 24f * ((t - 0.12f) / 0.12f); // fast ballistic impulse overshoots to 24 deg
                else if (t < 0.30f) yaw = 24f; // brief stop trough at +24 deg
                else yaw = 24f - 4f * ((t - 0.30f) / 0.10f); // micro-correction back to 20 deg

                analyzerOver.RecordSample(new FrameSample
                {
                    time = t,
                    yawDeg = yaw,
                    pitchDeg = 0f,
                    angularErrorDeg = Math.Abs(20f - yaw),
                    targetYawDeg = 20f,
                    targetPitchDeg = 0f,
                    targetRadiusDeg = 0.5f,
                    playerHorizSpeed = 2.0f,
                    isOnTarget = Math.Abs(20f - yaw) < 0.6f
                });
            }
            analyzerOver.RecordShot(0.40f, true, 2.0f, 0.1f);
            KinematicSummary kOver = analyzerOver.Analyze();

            Assert.Greater(kOver.overshootRate, 0.5f, "Should detect overshoot past +20 deg");
            Assert.Greater(kOver.reactionMs, 80f);
            Assert.Greater(kOver.fittsThroughputBitsPerSec, 1.0f);
            Assert.AreEqual(1.0f, kOver.movingShotRate, 0.01f, "Should flag shot fired while moving > 0.45");

            // 2. Undershoot synthetic flick: primary impulse stops at +14 deg, then micro-corrects to +20 deg
            var analyzerUnder = new KinematicAnalyzer();
            analyzerUnder.BeginBlock(SkillId.VAL_FLICK_CONFIRM, 0.45f);
            analyzerUnder.RecordTargetSpawn(0.0f, 20f, 1.0f);
            for (int i = 0; i <= 40; i++)
            {
                float t = i * 0.01f;
                float yaw;
                if (t < 0.10f) yaw = 0f;
                else if (t < 0.22f) yaw = 14f * ((t - 0.10f) / 0.12f);
                else if (t < 0.28f) yaw = 14f;
                else yaw = 14f + 6f * ((t - 0.28f) / 0.12f);

                analyzerUnder.RecordSample(new FrameSample
                {
                    time = t,
                    yawDeg = yaw,
                    pitchDeg = 0f,
                    angularErrorDeg = Math.Abs(20f - yaw),
                    targetYawDeg = 20f,
                    targetPitchDeg = 0f,
                    targetRadiusDeg = 0.5f,
                    isOnTarget = Math.Abs(20f - yaw) < 0.6f
                });
            }
            analyzerUnder.RecordShot(0.40f, true, 0f, 0.1f);
            KinematicSummary kUnder = analyzerUnder.Analyze();

            Assert.Greater(kUnder.undershootRate, 0.5f, "Should detect undershoot stopping short at +14 deg");
            Assert.AreEqual(0f, kUnder.overshootRate, 0.01f);
        }

        [Test]
        public void KinematicAnalyzer_DetectsReversalLagAndPredictionBias()
        {
            var analyzer = new KinematicAnalyzer();
            analyzer.BeginBlock(SkillId.OW_REACTIVE_STRAFE, 0.45f);

            // Reversal 1 at t=0.50 to -1, player reverses 180ms later at t=0.68
            // Reversal 2 at t=1.20 to +1, player predicts early at t=1.15 (-50ms)
            analyzer.RecordTargetReversal(0.50f, -1);
            analyzer.RecordTargetReversal(1.20f, +1);

            float yaw = 0f;
            for (int i = 0; i <= 160; i++)
            {
                float t = i * 0.01f;
                float vel = 20f;
                if (t >= 0.68f && t < 1.15f) vel = -20f;
                else if (t >= 1.15f) vel = +20f;
                yaw += vel * 0.01f;

                analyzer.RecordSample(new FrameSample
                {
                    time = t,
                    yawDeg = yaw,
                    pitchDeg = 0f,
                    angularErrorDeg = 0.8f,
                    targetYawDeg = yaw,
                    targetPitchDeg = 0f,
                    targetRadiusDeg = 1.2f,
                    isOnTarget = true
                });
            }

            KinematicSummary k = analyzer.Analyze();
            Assert.Greater(k.reversalLagMs, 100f);
            Assert.Greater(k.predictionBiasRate, 0.3f, "Should detect early reversal prediction bias");
        }

        [Test]
        public void AdaptiveCoach_EnforcesScientificSessionInvariants()
        {
            var profile = new UserProfile();
            foreach (SkillId id in SkillCatalog.AllSkills) profile.GetSkill(id);
            profile.settings.allowSensVariability = true;
            profile.settings.sessionDurationMinutes = 20;

            SessionPlan plan = AdaptiveCoach.BuildSessionPlan(profile, DateTime.UtcNow);

            Assert.AreEqual(14, plan.blocks.Count, "20-min session should have 14 structured blocks");
            Assert.AreEqual(BlockRole.DailyCalibration, plan.blocks[0].role);
            Assert.AreEqual(BlockRole.DailyCalibration, plan.blocks[1].role);
            Assert.AreEqual(BlockRole.RetentionProbe, plan.blocks[12].role);
            Assert.AreEqual(BlockRole.RetentionProbe, plan.blocks[13].role);

            int varCount = 0;
            int valWeighted = 0;
            int owWeighted = 0;

            for (int i = 0; i < plan.blocks.Count; i++)
            {
                BlockSpec b = plan.blocks[i];
                if (i > 0)
                    Assert.AreNotEqual(plan.blocks[i - 1].skillId, b.skillId, "Contextual interference: never repeat identical skill consecutively");

                if (b.role == BlockRole.DailyCalibration || b.role == BlockRole.RetentionProbe)
                    Assert.AreEqual(1.0f, b.sensMultiplier, 0.0001f, "Calibration & Probes must strictly use 1.0x sens");

                if (b.role == BlockRole.MotorVariability)
                {
                    varCount++;
                    Assert.GreaterOrEqual(b.sensMultiplier, 0.82f);
                    Assert.LessOrEqual(b.sensMultiplier, 1.20f);
                    Assert.AreNotEqual(1.0f, b.sensMultiplier);
                }

                if (i >= 2 && i <= 11)
                {
                    if (b.gameAxis == GameAxis.Valorant || b.skillId == SkillId.SHARED_DYNAMIC_CLICK
                        || (b.skillId == SkillId.SHARED_ADS_PRECISION && plan.sessionIndex % 2 == 1)) valWeighted++;
                    else owWeighted++;
                }
            }

            Assert.AreEqual(2, varCount, "Should schedule 2 motor variability blocks when enabled");
            Assert.AreEqual(5, valWeighted, "Core blocks must maintain 50/50 Valorant balance");
            Assert.AreEqual(5, owWeighted, "Core blocks must maintain 50/50 Overwatch balance");

            // Online staircasing directionality
            float up = AdaptiveCoach.ComputeOnlineDifficultyAdjustment(SkillId.VAL_FLICK_CONFIRM, 0.50f, 0.96f);
            float down = AdaptiveCoach.ComputeOnlineDifficultyAdjustment(SkillId.VAL_FLICK_CONFIRM, 0.50f, 0.62f);
            Assert.AreEqual(0.74f, SkillCatalog.GetMeta(SkillId.SHARED_DYNAMIC_CLICK).TargetSuccessRate);
            Assert.AreEqual(0.90f, SkillCatalog.GetMeta(SkillId.VAL_MICRO_HEAD).TargetSuccessRate);
            Assert.AreEqual(0.90f, SkillCatalog.GetMeta(SkillId.VAL_FLICK_CONFIRM).TargetSuccessRate);
            float hold = AdaptiveCoach.ComputeOnlineDifficultyAdjustment(SkillId.VAL_FLICK_CONFIRM, 0.50f, 0.90f);
            Assert.Greater(up, 0.50f);
            Assert.Less(down, 0.50f);
            Assert.AreEqual(0.50f, hold, 0.0001f);

            // Ebbinghaus forgetting decay
            var st = new SkillState(SkillId.VAL_MICRO_HEAD)
            {
                memoryStabilityDays = 2.0f,
                lastPracticedTicks = DateTime.UtcNow.AddDays(-4).Ticks
            };
            float r4 = AdaptiveCoach.ComputeRetrievability(st, DateTime.UtcNow);
            Assert.Less(r4, 0.25f);
            Assert.Greater(r4, 0.05f);
        }

        [Test]
        public void ProfileRepository_RoundTripPersistence()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "KinesisTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var repo = new ProfileRepository(tempDir);
                UserProfile p = repo.LoadOrCreate();
                p.settings.owSensitivity = 2.15f;
                p.GetSkill(SkillId.OW_REACTIVE_STRAFE).ratingMu = 68.5f;
                repo.SaveProfile(p);

                var repo2 = new ProfileRepository(tempDir);
                UserProfile loaded = repo2.LoadOrCreate();
                Assert.AreEqual(2.15f, loaded.settings.owSensitivity, 0.001f);
                Assert.AreEqual(68.5f, loaded.GetSkill(SkillId.OW_REACTIVE_STRAFE).ratingMu, 0.01f);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void KinematicAnalyzer_SavitzkyGolayAndFlickTraceCapture_ComputesJerkAndInitialError()
        {
            var analyzer = new KinematicAnalyzer();
            analyzer.BeginBlock(SkillId.VAL_FLICK_CONFIRM, 0.45f);
            analyzer.RecordTargetSpawn(0.0f, 20f, 1.0f);

            var rawList = new System.Collections.Generic.List<RawMouseSample>();
            // Generate 1000Hz-like packets over 380ms: 100ms reaction, then curved flick with slight initial vertical error
            float yaw = 0f, pitch = 0f;
            for (int i = 0; i <= 38; i++)
            {
                float t = i * 0.01f;
                analyzer.RecordSample(new FrameSample
                {
                    time = t,
                    yawDeg = yaw,
                    pitchDeg = pitch,
                    angularErrorDeg = (float)Math.Sqrt((20f - yaw) * (20f - yaw) + pitch * pitch),
                    targetYawDeg = 20f,
                    targetPitchDeg = 0f,
                    targetRadiusDeg = 0.5f,
                    isOnTarget = Math.Abs(20f - yaw) < 0.5f && Math.Abs(pitch) < 0.5f
                });

                if (t >= 0.10f && t < 0.28f)
                {
                    // 10 sub-packets per 10ms frame
                    for (int sub = 0; sub < 5; sub++)
                    {
                        float dy = 0.222f;
                        float dp = (t < 0.16f) ? 0.06f : -0.03f;
                        yaw += dy;
                        pitch += dp;
                        rawList.Add(new RawMouseSample
                        {
                            timestampSec = t + sub * 0.002,
                            deltaYawDeg = dy,
                            deltaPitchDeg = dp
                        });
                    }
                }
            }
            analyzer.RecordRawMouseSamples(rawList);
            analyzer.RecordShot(0.38f, true, 0f, 0.2f);

            KinematicSummary summary = analyzer.Analyze();
            Assert.Greater(summary.normalizedJerk, 0.1f, "Savitzky-Golay normalized jerk should be computed");
            Assert.Greater(summary.initialDirectionErrorDeg, 2.0f, "Should measure initial ballistic angle error");
            Assert.GreaterOrEqual(summary.capturedFlicks.Count, 1, "Should capture normalized flick trace for replay");
            Assert.Greater(summary.capturedFlicks[0].xs.Count, 5);
        }

        [TestCase(0.98f, 0.75f, 0.10f, 0.10f, 0.98f, 0.77f, 0.20f, 0.192f, TestName = "MicroHead_SizeAtCeiling_AdvancesEntropy")]
        [TestCase(0.98f, 0.98f, 0.10f, 0.10f, 0.98f, 0.98f, 0.20f, 0.20f, TestName = "MicroHead_AllAtCeiling_PreservesSigmas")]
        [TestCase(0.75f, 0.75f, 0.10f, 0.10f, 0.78375f, 0.75f, 0.192f, 0.20f, TestName = "MicroHead_Unsaturated_AdvancesSize")]
        [TestCase(0.05f, 0.75f, -0.10f, 0.35f, 0.05f, 0.75f, 0.194f, 0.20f, TestName = "MicroHead_SizeAtFloor_KeepsReductionDiagnosis")]
        [TestCase(0.98f, 0.75f, 0.02f, 0.10f, 0.98f, 0.75f, 0.20f, 0.20f, TestName = "MicroHead_DeadZone_PreservesVector")]
        public void MicroHeadAdjustment(float size, float other, float error, float overshoot,
            float expectedSize, float expectedEntropy, float expectedSizeSigma, float expectedEntropySigma)
        {
            const SkillId id = SkillId.VAL_MICRO_HEAD;
            var current = new DifficultyVector {
                sizeDiff = size, speedDiff = other, entropyDiff = other,
                sizeSigma = 0.20f, speedSigma = 0.20f, entropySigma = 0.20f
            };
            var metrics = new KinematicSummary {
                validFlicks = 10, overshootRate = overshoot, undershootRate = 0.10f, reactionCount = 0
            };
            var next = AdaptiveCoach.ComputeMultidimensionalAdjustment(
                id, current, metrics, SkillCatalog.GetMeta(id).TargetSuccessRate + error);

            Assert.AreEqual(expectedSize, next.sizeDiff, 1e-6f);
            Assert.AreEqual(other, next.speedDiff, 1e-6f);
            Assert.AreEqual(expectedEntropy, next.entropyDiff, 1e-6f);
            Assert.AreEqual(expectedSizeSigma, next.sizeSigma, 1e-6f);
            Assert.AreEqual(0.20f, next.speedSigma, 1e-6f);
            Assert.AreEqual(expectedEntropySigma, next.entropySigma, 1e-6f);
        }

        [Test]
        public void AdaptiveCoach_MultidimensionalAdjustment_TargetsCorrectAxis()
        {
            // 1. Tracking failure with repeated delayed responses -> should ease entropyDiff specifically
            var dv = new DifficultyVector();
            dv.SetUniform(0.55f);
            var badEntropyMetrics = new KinematicSummary
            {
                lagCount = 5,
                predictionBiasRate = 0.35f,
                reversalLagMs = 240f,
                meanAngularErrorDeg = 1.4f
            };
            DifficultyVector eased = AdaptiveCoach.ComputeMultidimensionalAdjustment(
                SkillId.OW_REACTIVE_STRAFE, dv, badEntropyMetrics, 0.42f);
            Assert.Less(eased.entropyDiff, dv.entropyDiff);
            Assert.AreEqual(dv.sizeDiff, eased.sizeDiff, 0.0001f);
            Assert.AreEqual(dv.speedDiff, eased.speedDiff, 0.0001f);

            badEntropyMetrics.lagCount=1;
            var insufficient=AdaptiveCoach.ComputeMultidimensionalAdjustment(
                SkillId.OW_REACTIVE_STRAFE, dv, badEntropyMetrics, 0.42f);
            Assert.AreEqual(dv.entropyDiff,insufficient.entropyDiff,0.0001f);
            Assert.Less(insufficient.speedDiff,dv.speedDiff);

            // 2. Clicking success with low overshoot -> should tighten sizeDiff specifically
            var cleanClickMetrics = new KinematicSummary
            {
                validFlicks = 24, reactionCount = 18,
                overshootRate = 0.08f,
                undershootRate = 0.10f,
                reactionMs = 210f
            };
            DifficultyVector hardened = AdaptiveCoach.ComputeMultidimensionalAdjustment(
                SkillId.VAL_FLICK_CONFIRM, dv, cleanClickMetrics, 0.96f);
            Assert.Greater(hardened.sizeDiff, dv.sizeDiff);
            Assert.Less(hardened.sizeSigma, dv.sizeSigma);
        }

        [Test]
        public void ShortWindowCannotAdjust()
        {
            var k = new KinematicSummary { qualified = true, shots = 4, successRate = 1 };
            Assert.IsFalse(AdaptiveCoach.CanAdjust(SkillId.VAL_MICRO_HEAD,k,8));
            k.shots = 24;
            Assert.IsTrue(AdaptiveCoach.CanAdjust(SkillId.VAL_MICRO_HEAD,k,16));
        }

        [Test]
        public void SkillCatalog_All15SkillsIncludingBurstProjectileAds_ProduceValidParams()
        {
            Assert.AreEqual(15, SkillCatalog.AllSkills.Length);
            var dv = new DifficultyVector();
            dv.SetUniform(0.60f);

            BotPatternParams burst = SkillCatalog.BuildBotParams(SkillId.VAL_BURST_RECOIL, dv, null, false, 1);
            Assert.Greater(burst.recoilResetSec, 0.2f);
            Assert.GreaterOrEqual(burst.maxBurstBeforeSpread, 2);

            BotPatternParams proj = SkillCatalog.BuildBotParams(SkillId.OW_PROJECTILE_LEAD, dv, null, false, 2);
            Assert.Greater(proj.projectileSpeed, 30f);

            BotPatternParams ads = SkillCatalog.BuildBotParams(SkillId.SHARED_ADS_PRECISION, dv, null, false, 3);
            Assert.Greater(ads.adsZoomFovHoriz, 30f);
            Assert.Less(ads.adsZoomFovHoriz, 80f);
        }

        [Test]
        public void AdaptiveCoach_SkillSpecificAxisWeights_DifferentiateSmoothVsReactive()
        {
            var dv = new DifficultyVector();
            dv.SetUniform(0.50f);

            var cleanTracking = new KinematicSummary
            {
                predictionBiasRate = 0.08f,
                reversalLagMs = 180f,
                meanAngularErrorDeg = 1.1f
            };

            // OW_SMOOTH_CONTROL prioritizes size/speed over abrupt reversal entropy
            DifficultyVector smoothNext = AdaptiveCoach.ComputeMultidimensionalAdjustment(
                SkillId.OW_SMOOTH_CONTROL, dv, cleanTracking, 0.80f);
            Assert.Greater(smoothNext.sizeDiff, dv.sizeDiff, "Smooth tracking should tighten target size before abrupt reversals");
            Assert.AreEqual(dv.entropyDiff, smoothNext.entropyDiff, 0.0001f);

            // OW_REACTIVE_STRAFE prioritizes reversal entropy when prediction bias & lag are clean
            DifficultyVector reactiveNext = AdaptiveCoach.ComputeMultidimensionalAdjustment(
                SkillId.OW_REACTIVE_STRAFE, dv, cleanTracking, 0.78f);
            Assert.Greater(reactiveNext.entropyDiff, dv.entropyDiff, "Reactive tracking should escalate reversal entropy");
        }

        [Test]
        public void KinematicAnalyzer_AnalyzeSince_IsolatesRecentSlidingWindowAndUses1000HzTracking()
        {
            var analyzer = new KinematicAnalyzer();
            analyzer.BeginBlock(SkillId.OW_REACTIVE_STRAFE, 0.45f);

            // Early window [0..5s]: bad accuracy (0%) & reversal at t=1.0s
            // Recent window [6..10s]: 100% accuracy & 1000Hz raw mouse tracking with clean reversal at t=7.0s
            var rawList = new System.Collections.Generic.List<RawMouseSample>();
            analyzer.RecordTargetReversal(7.00f, -1);

            float yaw = 0f;
            for (int i = 0; i <= 1000; i++)
            {
                float t = i * 0.01f;
                bool recent = t >= 6.0f;
                analyzer.RecordSample(new FrameSample
                {
                    time = t,
                    yawDeg = yaw,
                    pitchDeg = 0f,
                    angularErrorDeg = recent ? 0.3f : 4.5f,
                    targetYawDeg = yaw,
                    targetPitchDeg = 0f,
                    targetRadiusDeg = 1.0f,
                    isOnTarget = recent
                });

                if (recent)
                {
                    for (int sub = 0; sub < 4; sub++)
                    {
                        float st = t + sub * 0.0025f;
                        float dy = (st >= 7.14f) ? -0.05f : 0.05f; // 140ms clean reaction after 7.00s reversal
                        yaw += dy;
                        rawList.Add(new RawMouseSample { timestampSec = st, deltaYawDeg = dy, deltaPitchDeg = 0f });
                    }
                }
            }
            analyzer.RecordRawMouseSamples(rawList);

            KinematicSummary full = analyzer.Analyze();
            KinematicSummary recentSlice = analyzer.AnalyzeSince(6.0f);

            Assert.Less(full.timeOnTarget, 0.55f, "Full block accuracy should be diluted by early misses");
            Assert.Greater(recentSlice.timeOnTarget, 0.95f, "AnalyzeSince should isolate clean recent window");
            Assert.Greater(recentSlice.reversalLagMs, 100f);
            Assert.Less(recentSlice.reversalLagMs, 200f);
            Assert.AreEqual(0f, recentSlice.predictionBiasRate, 0.01f);
        }

        [Test]
        public void AdaptiveCoach_30MinSession_IncludesOverloadPushAndMaintains5050Balance()
        {
            var profile = new UserProfile();
            foreach (SkillId id in SkillCatalog.AllSkills) profile.GetSkill(id);
            profile.settings.sessionDurationMinutes = 30;
            profile.settings.allowSensVariability = true;

            SessionPlan plan = AdaptiveCoach.BuildSessionPlan(profile, DateTime.UtcNow);
            Assert.AreEqual(18, plan.blocks.Count, "30-min session should have 18 blocks");

            int overloadCount = 0;
            int valCore = 0;
            int owCore = 0;
            for (int i = 0; i < plan.blocks.Count; i++)
            {
                BlockSpec b = plan.blocks[i];
                if (i > 0) Assert.AreNotEqual(plan.blocks[i - 1].skillId, b.skillId);
                if (b.role == BlockRole.OverloadPush)
                {
                    overloadCount++;
                    Assert.AreEqual(1.0f, b.sensMultiplier, 0.0001f);
                    Assert.AreEqual(55f, b.durationSec, 0.1f);
                }
                if (i >= 2 && i <= 15)
                {
                    if (b.gameAxis == GameAxis.Valorant || b.skillId == SkillId.SHARED_DYNAMIC_CLICK
                        || (b.skillId == SkillId.SHARED_ADS_PRECISION && plan.sessionIndex % 2 == 1)) valCore++;
                    else owCore++;
                }
            }

            Assert.AreEqual(2, overloadCount, "30-min session should include 2 OverloadPush blocks");
            Assert.AreEqual(7, valCore);
            Assert.AreEqual(7, owCore);
        }

        [Test]
        public void ProfileRepository_MigratesV2UnpracticedSkillsDiffVecToCalibratedLevel()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "KinesisMig_" + Guid.NewGuid().ToString("N"));
            try
            {
                var legacy = new UserProfile { version = 2 };
                foreach (SkillId id in SkillCatalog.AllSkills)
                {
                    var st = legacy.GetSkill(id);
                    st.ratingMu = 65f;
                    st.difficultyLevel = 0.62f;
                    if (id == SkillId.VAL_BURST_RECOIL)
                        st.diffVec.SetUniform(0.45f); // Simulate v2 bug where diffVec stayed at 0.45
                    else
                        st.diffVec.SetUniform(0.62f);
                }
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(tempDir).FullName, "profile.json"),
                    UnityEngine.JsonUtility.ToJson(legacy, true));

                var repo = new ProfileRepository(tempDir);
                UserProfile migrated = repo.LoadOrCreate();

                Assert.AreEqual(4, migrated.version);
                Assert.AreEqual(0.62f, migrated.GetSkill(SkillId.VAL_BURST_RECOIL).diffVec.Composite, 0.01f);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void AdaptiveCoach_AttentionalFocusCue_AdaptsToBottleneckAndBlockRole()
        {
            var st = new SkillState(SkillId.VAL_FLICK_CONFIRM) { emaOvershootRate = 0.35f };
            var b = new BlockSpec { skillId = st.skillId, role = BlockRole.AdaptiveCore };
            StringAssert.DoesNotContain("passou", AdaptiveCoach.BuildAttentionalFocusCuePt(b,st));
            st.measuredFlicks = 20;
            StringAssert.Contains("passou", AdaptiveCoach.BuildAttentionalFocusCuePt(b,st));
            b.role = BlockRole.OverloadPush;
            StringAssert.Contains("Ritmo", AdaptiveCoach.BuildAttentionalFocusCuePt(b,st));
        }

        [Test]
        public void AdaptiveCoach_CustomDurationMode_ScalesCleanlyForShortAndLongSessions()
        {
            var profile = new UserProfile();
            foreach (SkillId id in SkillCatalog.AllSkills) profile.GetSkill(id);
            profile.settings.useCustomDuration = true;
            profile.settings.allowSensVariability = true;

            foreach (int targetMin in new[] { 7, 15, 45 })
            {
                profile.settings.customDurationMinutes = targetMin;
                SessionPlan plan = AdaptiveCoach.BuildSessionPlan(profile, DateTime.UtcNow);

                float totalSec = 0;
                for(int j=0;j<plan.blocks.Count-1;j++) totalSec += AdaptiveCoach.RestSeconds(j,plan.blocks.Count);
                for (int i = 0; i < plan.blocks.Count; i++)
                {
                    BlockSpec b = plan.blocks[i];
                    totalSec += b.durationSec;
                    if (i > 0) Assert.AreNotEqual(plan.blocks[i - 1].skillId, b.skillId);
                    if (b.role == BlockRole.DailyCalibration || b.role == BlockRole.RetentionProbe || b.role == BlockRole.OverloadPush)
                        Assert.AreEqual(1.0f, b.sensMultiplier, 0.0001f);
                }

                float totalMin = totalSec / 60f;
                Assert.LessOrEqual(Math.Abs(totalMin - targetMin), 1.5f, $"Custom {targetMin} min deviated: {totalMin:0.0}");

                if (targetMin == 7)
                {
                    Assert.AreEqual(6, plan.blocks.Count);
                }
                else
                {
                    Assert.AreEqual(BlockRole.DailyCalibration, plan.blocks[0].role);
                    Assert.AreEqual(BlockRole.DailyCalibration, plan.blocks[1].role);
                    Assert.AreEqual(BlockRole.RetentionProbe, plan.blocks[plan.blocks.Count - 2].role);
                    Assert.AreEqual(BlockRole.RetentionProbe, plan.blocks[plan.blocks.Count - 1].role);

                    int valCore = 0, owCore = 0;
                    for (int i = 2; i < plan.blocks.Count - 2; i++)
                    {
                        BlockSpec b = plan.blocks[i];
                        if (b.gameAxis == GameAxis.Valorant || b.skillId == SkillId.SHARED_DYNAMIC_CLICK
                            || (b.skillId == SkillId.SHARED_ADS_PRECISION && plan.sessionIndex % 2 == 1)) valCore++;
                        else owCore++;
                    }
                    Assert.AreEqual(valCore, owCore, $"50/50 balance required for custom {targetMin} min");
                }
            }
        }

        [Test]
        public void SoundCatalog_Scan_PrioritizesCustomSkipsPlaceholdersAndWorksWithoutExternalDirs()
        {
            var empty = SoundCatalog.Scan(null, null, out int k0, out int c0);
            Assert.AreEqual(0, k0);
            Assert.AreEqual(0, c0);
            Assert.AreEqual(2, empty.Count);
            Assert.AreEqual(SoundCatalog.DefaultKey, empty[0].Key);
            Assert.AreEqual(SoundCatalog.MuteKey, empty[1].Key);

            string root = Path.Combine(Path.GetTempPath(), "KinesisSoundTest_" + Guid.NewGuid().ToString("N"));
            string customDir = Path.Combine(root, "custom");
            string kovaaksDir = Path.Combine(root, "kovaaks");
            Directory.CreateDirectory(customDir);
            Directory.CreateDirectory(kovaaksDir);
            try
            {
                File.WriteAllText(Path.Combine(customDir, "bubble pop 1.wav"), "stub");
                File.WriteAllText(Path.Combine(customDir, "readme.txt"), "ignore");
                File.WriteAllText(Path.Combine(kovaaksDir, "bubble pop 1.ogg"), "stub");
                File.WriteAllText(Path.Combine(kovaaksDir, "headShot01.ogg"), "stub");
                File.WriteAllText(Path.Combine(kovaaksDir, "killConfirmed03.ogg"), "stub");
                File.WriteAllText(Path.Combine(kovaaksDir, "spawn02.ogg"), "stub");
                File.WriteAllText(Path.Combine(kovaaksDir, "none.ogg"), "stub");
                File.WriteAllText(Path.Combine(kovaaksDir, "null.ogg"), "stub");

                var list = SoundCatalog.Scan(customDir, kovaaksDir, out int kCount, out int cCount);
                Assert.AreEqual(1, cCount);
                Assert.AreEqual(3, kCount);
                Assert.AreEqual(6, list.Count); // Default + Mute + 1 custom + 3 kovaaks

                var bubble = list.Find(x => x.Key == "bubble pop 1");
                Assert.IsNotNull(bubble);
                Assert.IsTrue(bubble.IsCustom);
                Assert.IsFalse(bubble.IsOgg);
                Assert.IsNull(list.Find(x => x.Key == "none" || x.Key == "null"));

                var recHit = SoundCatalog.GetFilteredOptions(list, SoundSlot.Hit, SoundFilter.Recommended);
                Assert.IsTrue(recHit.Exists(x => x.Key == "headShot01"));
                Assert.IsTrue(recHit.Exists(x => x.Key == "bubble pop 1"));
                Assert.IsFalse(recHit.Exists(x => x.Key == "killConfirmed03"));

                var recKill = SoundCatalog.GetFilteredOptions(list, SoundSlot.Kill, SoundFilter.Recommended);
                Assert.IsTrue(recKill.Exists(x => x.Key == "killConfirmed03"));

                var recSpawn = SoundCatalog.GetFilteredOptions(list, SoundSlot.Spawn, SoundFilter.Recommended);
                Assert.IsTrue(recSpawn.Exists(x => x.Key == "spawn02"));

                var cycle = SoundCatalog.GetSlotCycleOrder(list, SoundSlot.Hit);
                Assert.AreEqual(list.Count, cycle.Count);
                string stepped = SoundCatalog.StepSelection(cycle, SoundCatalog.DefaultKey, -1);
                Assert.AreEqual(cycle[cycle.Count - 1].Key, stepped);
                StringAssert.Contains("indisponível", SoundCatalog.GetDisplayLabel(list, "missingClip"));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void ProfileRepository_PersistsCustomSoundSelections()
        {
            string dir = Path.Combine(Path.GetTempPath(), "KinesisSoundProfile_" + Guid.NewGuid().ToString("N"));
            try
            {
                var repo = new ProfileRepository(dir);
                var profile = repo.LoadOrCreate();
                profile.settings.hitSoundName = "bubble pop 4";
                profile.settings.killSoundName = "killConfirmed05";
                profile.settings.spawnSoundName = SoundCatalog.MuteKey;
                repo.SaveProfile(profile);

                var loaded = repo.LoadOrCreate();
                Assert.AreEqual("bubble pop 4", loaded.settings.hitSoundName);
                Assert.AreEqual("killConfirmed05", loaded.settings.killSoundName);
                Assert.AreEqual(SoundCatalog.MuteKey, loaded.settings.spawnSoundName);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void ExternalOggFileUri_DecodesRealOggClipsCleanly()
        {
            var targets = new System.Collections.Generic.List<string>();
            string bundledOgg = Path.Combine(Application.dataPath, "Resources", "Sounds", "footstep_0.ogg");
            if (File.Exists(bundledOgg)) targets.Add(bundledOgg);

            string kovaaksBubble = Path.Combine(SoundCatalog.DefaultKovaaksSoundsPath, "bubble pop 1.ogg");
            string kovaaksKill = Path.Combine(SoundCatalog.DefaultKovaaksSoundsPath, "killConfirmed01.ogg");
            string kovaaksSpawn = Path.Combine(SoundCatalog.DefaultKovaaksSoundsPath, "spawn01.ogg");
            if (File.Exists(kovaaksBubble)) targets.Add(kovaaksBubble);
            if (File.Exists(kovaaksKill)) targets.Add(kovaaksKill);
            if (File.Exists(kovaaksSpawn)) targets.Add(kovaaksSpawn);

            Assert.GreaterOrEqual(targets.Count, 1);

            for (int i = 0; i < targets.Count; i++)
            {
                string uri = new Uri(Path.GetFullPath(targets[i])).AbsoluteUri;
                using (var req = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.OGGVORBIS))
                {
                    var op = req.SendWebRequest();
                    int spins = 0;
                    while (!op.isDone && spins++ < 500) Thread.Sleep(5);
                    Assert.IsTrue(op.isDone, "Timed out decoding " + targets[i]);
                    Assert.AreEqual(UnityWebRequest.Result.Success, req.result, "Failed " + targets[i] + ": " + req.error);
                    AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
                    Assert.IsNotNull(clip, "Null clip for " + targets[i]);
                    Assert.Greater(clip.length, 0.01f, "Zero length for " + targets[i]);
                    Assert.Greater(clip.samples, 64, "Too few samples for " + targets[i]);
                    UnityEngine.Object.DestroyImmediate(clip);
                }
            }
        }

        [Test]
        public void HoldDotGate_EnforcesCenterHoldVariableForeperiodAndDriftReset()
        {
            var gate = new HoldDotGate(radiusDeg: 3.5f, readySec: 0.25f, waitMinSec: 0.30f, waitMaxSec: 0.70f, graceSec: 0.15f);
            var rng = new System.Random(2026);
            gate.Arm(rng);

            // Staying off-dot keeps gate held indefinitely
            for (int i = 0; i < 40; i++)
                Assert.IsTrue(gate.Step(0.05f, 8.0f, rng));
            Assert.AreEqual(HoldDotPhase.WaitingForCenter, gate.Phase);

            // Stabilizing on dot transitions to Foreperiod
            for (int i = 0; i < 6; i++)
                Assert.IsTrue(gate.Step(0.05f, 1.0f, rng));
            Assert.AreEqual(HoldDotPhase.Foreperiod, gate.Phase);

            // Brief micro-jitter within GraceSec (0.10s <= 0.15s) does NOT reset Foreperiod
            Assert.IsTrue(gate.Step(0.10f, 5.0f, rng));
            Assert.AreEqual(HoldDotPhase.Foreperiod, gate.Phase);

            // Drifting off beyond GraceSec (0.20s > 0.15s) resets back to WaitingForCenter
            Assert.IsTrue(gate.Step(0.20f, 6.0f, rng));
            Assert.AreEqual(HoldDotPhase.WaitingForCenter, gate.Phase);

            // Holding steady releases within [ready + waitMin, ready + waitMax]
            float elapsed = 0f;
            while (gate.Step(0.02f, 0.8f, rng) && elapsed < 2.0f)
                elapsed += 0.02f;

            Assert.AreEqual(HoldDotPhase.Released, gate.Phase);
            Assert.AreEqual(1, gate.ReleasedCount);
            Assert.GreaterOrEqual(elapsed, 0.50f);
            Assert.LessOrEqual(elapsed, 1.05f);
        }

        [Test]
        public void AutoTradeDirector_ScoresOffCrosshairAnglesAndInjectsLateSwings()
        {
            var dir = new AutoTradeDirector();
            var rng = new System.Random(4242);

            // Empty screen must always recover quickly
            for (int i = 0; i < 40; i++)
            {
                float dEmpty = dir.ComputeRespawnDelay(0, rng, out bool lateEmpty);
                Assert.IsFalse(lateEmpty);
                Assert.LessOrEqual(dEmpty, 0.25f);
            }

            // With active bots remaining, ~12% late swings appear
            int lateCount = 0;
            for (int i = 0; i < 400; i++)
            {
                float d = dir.ComputeRespawnDelay(2, rng, out bool late);
                if (late)
                {
                    lateCount++;
                    Assert.GreaterOrEqual(d, 0.85f);
                }
            }
            Assert.GreaterOrEqual(lateCount, 24);
            Assert.LessOrEqual(lateCount, 76);

            // Fast TTK tightens delay vs slow TTK
            var fast = new AutoTradeDirector();
            var slow = new AutoTradeDirector();
            for (int i = 0; i < 5; i++) { fast.RecordKillTtk(0.45f); slow.RecordKillTtk(1.80f); }
            Assert.Less(fast.AverageRecentTtkSec, slow.AverageRecentTtkSec);

            // Off-crosshair & separated angle preference
            var activeYaws = new System.Collections.Generic.List<float> { 0f, -35f };
            int goodAnglePicks = 0;
            int deadCenterPicks = 0;
            for (int i = 0; i < 200; i++)
            {
                float y = dir.PickTradeYawDeg(0f, 46f, activeYaws, rng);
                if (Math.Abs(y) < 14f) deadCenterPicks++;
                if (Math.Abs(y) >= 24f && Math.Abs(y + 35f) >= 16f) goodAnglePicks++;
            }
            Assert.Greater(goodAnglePicks, deadCenterPicks * 2);
        }

        [Test]
        public void BotTacticalAI_AwayFromAimAndHitEvade_RespectCooldownAndFreezeOnProbes()
        {
            // 1) Away-From-Aim peek planner favors opposite side (~72%) without becoming 100% exploitable
            var planner = new TacticalPeekPlanner();
            var profile = BotArchetypeProfile.Get(BotArchetypeId.ValWideDuelist);
            var p = SkillCatalog.BuildBotParams(SkillId.VAL_ANGLE_PEEK, 0.5f, null, false, 101);
            var rng = new System.Random(777);
            int oppositeCount = 0;
            for (int i = 0; i < 200; i++)
            {
                var plan = planner.NextPeek(profile, p, rng, playerAimBiasSide: 1);
                if (plan.side == -1) oppositeCount++;
            }
            Assert.GreaterOrEqual(oppositeCount, 120);
            Assert.LessOrEqual(oppositeCount, 172);

            // 2) Continuous beam damage must NOT cause high-frequency jitter (anti-jitter cooldown)
            var brain = new BotTacticalBrain();
            brain.Configure(BotArchetypeProfile.Get(BotArchetypeId.OwFlanker), false, false, false, 5.2f, 0f, 0f, 12f, new System.Random(123));
            int reversals = 0;
            var simRng = new System.Random(321);
            for (int tick = 0; tick < 100; tick++) // 4.5 seconds at 0.045s beam cadence
            {
                brain.NotifyDamage(simRng, isContinuousBeam: true, damage: 8f, aimBiasSide: 1);
                brain.TickDecision(0.045f, 0.25f, 0.70f, simRng, out bool rev);
                if (rev) reversals++;
            }
            Assert.LessOrEqual(reversals, 14, "Beam damage caused excessive reversal jitter: " + reversals);

            // 3) Standardized probe remains completely immune to NotifyDamage
            var probeBrain = new BotTacticalBrain();
            probeBrain.Configure(BotArchetypeProfile.Get(BotArchetypeId.BenchmarkNeutral), true, false, false, 5.2f, 0f, 0f, 12f, new System.Random(99));
            float threatBefore = probeBrain.BB.perceivedThreat01;
            probeBrain.NotifyDamage(new System.Random(99), isContinuousBeam: false, damage: 40f, aimBiasSide: 1);
            Assert.AreEqual(threatBefore, probeBrain.BB.perceivedThreat01, 0.0001f);
        }

        [Test]
        public void OpenVaimAgentPack_ParsesAgentsWindingAnimationsAndPersistsModelChoice()
        {
            // Missing folder must gracefully return null and yield only Relay default
            Assert.IsNull(OpenVaimAgentPack.TryLoad(Path.Combine(Path.GetTempPath(), "NonExistentOpenVaim_" + Guid.NewGuid().ToString("N"))));
            var fallbackOpts = OpenVaimAgentPack.BuildModelOptions(null);
            Assert.AreEqual(1, fallbackOpts.Count);
            Assert.AreEqual(OpenVaimAgentPack.DefaultRelayKey, fallbackOpts[0].Key);

            // Settings persistence check
            string dir = Path.Combine(Path.GetTempPath(), "KinesisModelProfile_" + Guid.NewGuid().ToString("N"));
            try
            {
                var repo = new ProfileRepository(dir);
                var prof = repo.LoadOrCreate();
                prof.settings.botModelName = "jett";
                repo.SaveProfile(prof);
                Assert.AreEqual("jett", repo.LoadOrCreate().settings.botModelName);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }

            // If local openVaim installation exists on this PC, validate full binary parser, winding and pose sampling
            if (!Directory.Exists(OpenVaimAgentPack.DefaultOpenVaimResourcesPath))
                return;

            var pack = OpenVaimAgentPack.TryLoad(OpenVaimAgentPack.DefaultOpenVaimResourcesPath);
            Assert.IsNotNull(pack, "Expected local openVaim pack to load cleanly");
            Assert.IsTrue(pack.IsAvailable);
            Assert.GreaterOrEqual(pack.Agents.Count, 25);
            Assert.AreEqual("Head", pack.BoneNames[pack.HeadBoneIndex]);
            Assert.IsTrue(pack.BasePoses.ContainsKey("stand"));
            Assert.IsTrue(pack.BasePoses.ContainsKey("crouch"));
            Assert.IsTrue(pack.Tracks.ContainsKey("runE"));
            Assert.IsTrue(pack.Tracks.ContainsKey("runW"));
            Assert.IsTrue(pack.Tracks.ContainsKey("jump"));

            var opts = OpenVaimAgentPack.BuildModelOptions(pack);
            Assert.AreEqual(pack.Agents.Count + 2, opts.Count); // Relay + Random + all agents
            Assert.AreEqual(OpenVaimAgentPack.RandomValorantKey, OpenVaimAgentPack.StepModelSelection(opts, "", 1));

            var jett = pack.LoadAgentMesh("jett");
            Assert.IsNotNull(jett);
            Assert.Greater(jett.VertCount, 1000);
            Assert.Greater(jett.TriCount, 1000);
            Assert.IsNotNull(jett.AlbedoPath);

            // Verify swapped Unity CW front-face winding aligns positively with vertex normals
            int posDot = 0, negDot = 0;
            int checkTris = Math.Min(600, jett.TriCount);
            for (int t = 0; t < checkTris; t++)
            {
                int i0 = jett.Indices[t * 3];
                int i1 = jett.Indices[t * 3 + 1];
                int i2 = jett.Indices[t * 3 + 2];
                Vector3 p0 = new Vector3(jett.Positions[i0 * 3], jett.Positions[i0 * 3 + 1], jett.Positions[i0 * 3 + 2]);
                Vector3 p1 = new Vector3(jett.Positions[i1 * 3], jett.Positions[i1 * 3 + 1], jett.Positions[i1 * 3 + 2]);
                Vector3 p2 = new Vector3(jett.Positions[i2 * 3], jett.Positions[i2 * 3 + 1], jett.Positions[i2 * 3 + 2]);
                Vector3 n0 = new Vector3(jett.Normals[i0 * 3], jett.Normals[i0 * 3 + 1], jett.Normals[i0 * 3 + 2]);
                float d = Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), n0);
                if (d > 0f) posDot++; else if (d < 0f) negDot++;
            }
            Assert.Greater(posDot, negDot * 4, $"Expected outward front-face winding, got pos={posDot} neg={negDot}");

            // Verify pose sampling produces finite unit quaternions
            float[] outT = new float[pack.PoseBoneMap.Length * 3];
            float[] outQ = new float[pack.PoseBoneMap.Length * 4];
            pack.SamplePose("runE", 0.25f, outT, outQ);
            for (int i = 0; i < pack.PoseBoneMap.Length; i++)
            {
                float mag = Mathf.Sqrt(outQ[i * 4] * outQ[i * 4] + outQ[i * 4 + 1] * outQ[i * 4 + 1] +
                                       outQ[i * 4 + 2] * outQ[i * 4 + 2] + outQ[i * 4 + 3] * outQ[i * 4 + 3]);
                Assert.AreEqual(1f, mag, 0.02f);
            }
        }

        [Test]
        public void SituationalTrackingBreakdown_IsFrameRateInvariantAndDetectsWeakSpotsAndRhythm()
        {
            KinematicSummary RunSynthetic(int hz, bool metronomeStrafe)
            {
                var a = new KinematicAnalyzer();
                a.BeginBlock(SkillId.OW_DODGE_DUEL);

                // 6-second synthetic block:
                // - Target reverses at t=1.5s, 3.0s, 4.5s (1.5s each direction)
                // - During post-reversal <=0.25s: off-target (0% accuracy) -> creates 3 clean ~250ms beam breaks!
                // - During sustained strafe >=0.45s: on-target while mirroring (t in [0..3)), off-target on half of anti-mirror
                // - Occlusion from t=5.4..5.7 must NOT count as a beam break
                float[] flipTimes = metronomeStrafe
                    ? new[] { 0.5f, 1.0f, 1.5f, 2.0f, 2.5f, 3.0f, 3.5f, 4.0f, 4.5f, 5.0f } // exact 0.5s metronome
                    : new[] { 0.15f, 0.30f, 0.45f, 1.25f, 1.40f, 2.50f, 2.65f, 4.10f };    // mix of A/D spam (<0.22s) + long

                int totalFrames = hz * 6;
                int prevTargetSign = 1;
                for (int i = 0; i <= totalFrames; i++)
                {
                    float t = i / (float)hz;
                    int tSign = ((int)(t / 1.5f) % 2 == 0) ? 1 : -1;
                    if (i > 0 && tSign != prevTargetSign)
                    {
                        a.RecordTargetReversal(t, tSign);
                        prevTargetSign = tSign;
                    }

                    // Player lateral strafe sign from flipTimes
                    int flips = 0;
                    for (int f = 0; f < flipTimes.Length; f++) if (t >= flipTimes[f]) flips++;
                    int pSign = (flips % 2 == 0) ? 1 : -1;

                    float sinceRev = t % 1.5f;
                    bool inPostRev = t >= 1.5f && sinceRev <= 0.25f;
                    bool hidden = t >= 5.4f && t <= 5.7f;
                    bool mirroring = pSign == tSign;
                    bool onTarget = !hidden && !inPostRev && (mirroring || (sinceRev >= 0.75f));

                    a.RecordSample(new FrameSample
                    {
                        time = t,
                        targetVelSign = tSign,
                        lateralSpeed = pSign * 4.5f,
                        playerHorizSpeed = 4.5f,
                        isOnTarget = onTarget,
                        hidden = hidden,
                        angularErrorDeg = onTarget ? 0.4f : 2.8f
                    });
                }
                return a.Analyze();
            }

            var k60 = RunSynthetic(60, metronomeStrafe: true);
            var k240 = RunSynthetic(240, metronomeStrafe: true);

            // Frame-rate invariance across 60 Hz vs 240 Hz
            Assert.AreEqual(k60.postReversalAccuracy, k240.postReversalAccuracy, 0.05f);
            Assert.AreEqual(k60.sustainedStrafeAccuracy, k240.sustainedStrafeAccuracy, 0.04f);
            Assert.AreEqual(k60.mirrorAccuracy, k240.mirrorAccuracy, 0.04f);
            Assert.AreEqual(k60.antiMirrorAccuracy, k240.antiMirrorAccuracy, 0.04f);
            Assert.AreEqual(k60.beamReconnectMs, k240.beamReconnectMs, 25f);

            // Situational separation checks (exact analytical sustained acc: (3.90 - 1.00) / 3.90 = 0.7436)
            Assert.Less(k240.postReversalAccuracy, 0.10f);
            Assert.AreEqual(2.90f / 3.90f, k240.sustainedStrafeAccuracy, 0.02f);
            Assert.Greater(k240.mirrorAccuracy, k240.antiMirrorAccuracy + 0.15f);
            Assert.GreaterOrEqual(k240.beamBreaks, 3);
            Assert.That(k240.beamReconnectMs, Is.InRange(220f, 340f));

            // Metronome rhythm -> very high predictability (>0.85), zero A/D spam
            Assert.Greater(k240.strafeRhythmPredictability, 0.85f);
            Assert.AreEqual(0f, k240.adSpamRate, 0.01f);

            // Mixed A/D spam + long strafes -> low predictability & high adSpamRate
            var kVaried = RunSynthetic(120, metronomeStrafe: false);
            Assert.Less(kVaried.strafeRhythmPredictability, 0.30f);
            Assert.Greater(kVaried.adSpamRate, 0.45f);
        }

        [Test]
        public void DspSignal_ButterworthZeroPhasePreservesDcRampAndAttenuatesHighFreqWithZeroLag()
        {
            const int n = 480; // 2.0 seconds at 240 Hz
            var dc = new float[n];
            var ramp = new float[n];
            var sine2Hz = new float[n];
            var sine40Hz = new float[n];
            var mixHp = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = i * DspSignal.Dt;
                dc[i] = 17.5f;
                ramp[i] = (float)(-3.0 + 40.0 * t);
                sine2Hz[i] = (float)Math.Sin(2.0 * Math.PI * 2.0 * t);
                sine40Hz[i] = (float)Math.Sin(2.0 * Math.PI * 40.0 * t);
                mixHp[i] = 12.0f + (float)Math.Sin(2.0 * Math.PI * 1.0 * t) + (float)Math.Sin(2.0 * Math.PI * 10.0 * t);
            }

            // 1) Exact DC preservation (including boundaries)
            float[] lpDc = DspSignal.LowPassZeroPhase(dc, 7.0, 5);
            for (int i = 0; i < n; i++)
                Assert.AreEqual(17.5f, lpDc[i], 1e-4f);

            // 2) Linear ramp preservation + exact derivative slope
            float[] lpRamp = DspSignal.LowPassZeroPhase(ramp, 7.0, 5);
            float[] dRamp = DspSignal.Derivative(lpRamp);
            for (int i = 40; i < n - 40; i++)
            {
                Assert.AreEqual(ramp[i], lpRamp[i], 0.02f);
                Assert.AreEqual(40.0f, dRamp[i], 0.15f);
            }

            // 3) 2 Hz passband preservation with exact ZERO phase lag
            float[] lp2 = DspSignal.LowPassZeroPhase(sine2Hz, 7.0, 5);
            double sum2Sq = 0.0, orig2Sq = 0.0;
            for (int i = 60; i < n - 60; i++)
            {
                sum2Sq += lp2[i] * lp2[i];
                orig2Sq += sine2Hz[i] * sine2Hz[i];
            }
            Assert.Greater(Math.Sqrt(sum2Sq / orig2Sq), 0.985);

            int bestLag = -99;
            double bestDot = double.NegativeInfinity;
            for (int lag = -8; lag <= 8; lag++)
            {
                double dot = 0.0;
                for (int i = 80; i < n - 80; i++)
                    dot += lp2[i + lag] * sine2Hz[i];
                if (dot > bestDot) { bestDot = dot; bestLag = lag; }
            }
            Assert.AreEqual(0, bestLag, "Zero-phase filter must introduce 0 samples of phase lag");

            // 4) 40 Hz stopband attenuation in steady-state interior (>99.99%, i.e., RMS < 1e-4)
            float[] lp40 = DspSignal.LowPassZeroPhase(sine40Hz, 7.0, 5);
            double rms40 = 0.0;
            for (int i = 120; i < n - 120; i++) rms40 += lp40[i] * lp40[i];
            rms40 = Math.Sqrt(rms40 / (n - 240));
            Assert.Less(rms40, 0.0001);

            // 5) HighPassZeroPhase removes DC + 1 Hz and keeps 10 Hz
            float[] hp = DspSignal.HighPassZeroPhase(mixHp, 4.0, 4);
            double hpMean = 0.0, err10Sq = 0.0;
            for (int i = 80; i < n - 80; i++)
            {
                double t = i * DspSignal.Dt;
                double s10 = Math.Sin(2.0 * Math.PI * 10.0 * t);
                hpMean += hp[i];
                double d = hp[i] - s10;
                err10Sq += d * d;
            }
            Assert.Less(Math.Abs(hpMean / (n - 160)), 0.02);
            Assert.Less(Math.Sqrt(err10Sq / (n - 160)), 0.06);

            // 6) Angle unwrapping across +/-180 deg
            float[] uw = DspSignal.UnwrapAnglesDeg(new[] { 178f, 179.5f, -179f, -177.5f });
            Assert.AreEqual(178f, uw[0], 1e-4f);
            Assert.AreEqual(179.5f, uw[1], 1e-4f);
            Assert.AreEqual(181f, uw[2], 1e-4f);
            Assert.AreEqual(182.5f, uw[3], 1e-4f);

            // 7) Theil-Sen exact slope + single-outlier immunity
            Assert.AreEqual(0.05f, DspSignal.TheilSenSlope(new[] { 0.20f, 0.25f, 0.30f, 0.35f, 0.40f }), 1e-5f);
            Assert.AreEqual(0.05f, DspSignal.TheilSenSlope(new[] { 0.20f, 0.25f, 9.90f, 0.35f, 0.40f }), 1e-5f);
        }

        [Test]
        public void FlickDsp_SubmovementsIsoThroughputAndMeasurementMask_ExactAndFrameRateInvariant()
        {
            static float MinJerk(float u)
            {
                if (u <= 0f) return 0f;
                if (u >= 1f) return 1f;
                float u3 = u * u * u;
                return u3 * (10f - 15f * u + 6f * u * u);
            }

            KinematicSummary RunIsoBlock(int hz, float playerSpeed)
            {
                var a = new KinematicAnalyzer();
                a.BeginBlock(SkillId.VAL_FLICK_CONFIRM);
                float[] finalErrs = { -0.9f, -0.6f, -0.3f, -0.1f, 0.1f, 0.3f, 0.6f, 0.9f };
                float dt = 1f / hz;
                float tBase = 0f;

                for (int tr = 0; tr < finalErrs.Length; tr++)
                {
                    const float targetYaw = 10.0f; // A = 10 deg, W = 2 deg (radius = 1 deg)
                    const float primaryEndYaw = 12.5f; // exact 1.25x primary gain (+2.5 deg overshoot)
                    float clickYaw = targetYaw + finalErrs[tr];
                    const float dur = 0.45f; // exact integer frame count at both 60 Hz (27) and 240 Hz (108)

                    a.RecordTargetSpawn(tBase, 10.0f, 2.0f);
                    int steps = Mathf.RoundToInt(dur * hz);
                    for (int s = 0; s <= steps; s++)
                    {
                        float lt = s * dt;
                        float yaw;
                        if (lt < 0.04f) yaw = 0f;
                        else if (lt <= 0.24f) yaw = primaryEndYaw * MinJerk((lt - 0.04f) / 0.20f);
                        else if (lt < 0.28f) yaw = primaryEndYaw;
                        else if (lt <= 0.40f) yaw = primaryEndYaw + (clickYaw - primaryEndYaw) * MinJerk((lt - 0.28f) / 0.12f);
                        else yaw = clickYaw; // 60 ms dwell on target (0.40..0.46)

                        float err = Math.Abs(yaw - targetYaw);
                        a.RecordSample(new FrameSample
                        {
                            time = tBase + lt,
                            yawDeg = yaw,
                            pitchDeg = 0f,
                            targetYawDeg = targetYaw,
                            targetPitchDeg = 0f,
                            targetRadiusDeg = 1.0f,
                            angularErrorDeg = err,
                            isOnTarget = err <= 1.0f,
                            playerHorizSpeed = playerSpeed,
                            lateralSpeed = playerSpeed
                        });
                    }
                    float clickTime = tBase + steps * dt;
                    bool hit = Math.Abs(finalErrs[tr]) <= 1.0f;
                    a.RecordShot(clickTime, hit, playerSpeed, Math.Abs(finalErrs[tr]), head: hit);
                    tBase += 0.65f;
                }
                return a.Analyze();
            }

            // Closed-form ISO 9241-9 expectation:
            // SD([-0.9,-0.6,-0.3,-0.1,0.1,0.3,0.6,0.9]) = sqrt(2.54 / 7) = 0.60237625 deg
            // We = 4.133 * SD = 2.489621 deg, IDe = log2(10 / We + 1) = 2.326728 bits, MT = 0.45 s -> TP = 5.1705 bps
            double expectedSd = Math.Sqrt(2.54 / 7.0);
            double expectedWe = 4.133 * expectedSd;
            double expectedTp = Math.Log(10.0 / expectedWe + 1.0, 2.0) / 0.45;

            var k60 = RunIsoBlock(60, playerSpeed: 0f);
            var k240 = RunIsoBlock(240, playerSpeed: 0f);

            Assert.AreEqual(8, k60.dspStationaryFlicks);
            Assert.AreEqual(8, k240.dspStationaryFlicks);
            Assert.IsFalse(k240.flickMicrostructureMasked);

            Assert.AreEqual(1.25f, k240.dspPrimaryGain, 0.04f);
            Assert.AreEqual(k60.dspPrimaryGain, k240.dspPrimaryGain, 0.03f);
            Assert.AreEqual(1.0f, k240.dspOvershootShare, 0.01f);
            Assert.AreEqual(1.0f, k60.dspMeanCorrectionsNc, 0.05f);
            Assert.AreEqual(1.0f, k240.dspMeanCorrectionsNc, 0.05f);
            // Crosshair enters target radius (11.0 deg) at t ~= 0.348 s during correction and clicks at 0.450 s -> ~102 ms dwell
            Assert.That(k240.dspMedianDwellMs, Is.InRange(90f, 115f));
            Assert.AreEqual(k60.dspMedianDwellMs, k240.dspMedianDwellMs, 18f);

            Assert.AreEqual(1, k60.isoConditionCount);
            Assert.AreEqual(1, k240.isoConditionCount);
            Assert.AreEqual((float)expectedTp, k240.isoThroughputBps, 0.005f);
            Assert.AreEqual(k60.isoThroughputBps, k240.isoThroughputBps, 0.005f);

            // measurement_mask: moving/strafing flicks MUST be excluded from flick microstructure & ISO throughput
            var kMasked = RunIsoBlock(120, playerSpeed: 4.2f);
            Assert.AreEqual(0, kMasked.dspStationaryFlicks);
            Assert.IsTrue(kMasked.flickMicrostructureMasked);
            Assert.AreEqual(0, kMasked.isoConditionCount);
            Assert.IsFalse(kMasked.directionalBiasValid);

            // Left/Right directional asymmetry & bias (rightward flicks overshoot +2 deg w/ correction; leftward flicks clean)
            var asym = new KinematicAnalyzer();
            asym.BeginBlock(SkillId.VAL_FLICK_CONFIRM);
            float tCur = 0f;
            for (int tr = 0; tr < 8; tr++)
            {
                bool right = tr % 2 == 0;
                float tYaw = right ? 10.0f : -10.0f;
                float pEnd = right ? 12.2f : -10.0f;
                float dur = right ? 0.44f : 0.28f;
                asym.RecordTargetSpawn(tCur, 10.0f, 1.6f);
                int steps = Mathf.RoundToInt(dur * 240);
                for (int s = 0; s <= steps; s++)
                {
                    float lt = s / 240f;
                    float yaw;
                    if (right)
                    {
                        if (lt < 0.03f) yaw = 0f;
                        else if (lt <= 0.23f) yaw = pEnd * MinJerk((lt - 0.03f) / 0.20f);
                        else if (lt < 0.27f) yaw = pEnd;
                        else if (lt <= 0.40f) yaw = pEnd + (tYaw - pEnd) * MinJerk((lt - 0.27f) / 0.13f);
                        else yaw = tYaw;
                    }
                    else
                    {
                        if (lt < 0.03f) yaw = 0f;
                        else if (lt <= 0.23f) yaw = pEnd * MinJerk((lt - 0.03f) / 0.20f);
                        else yaw = pEnd;
                    }
                    float err = Math.Abs(yaw - tYaw);
                    asym.RecordSample(new FrameSample
                    {
                        time = tCur + lt,
                        yawDeg = yaw,
                        targetYawDeg = tYaw,
                        targetRadiusDeg = 0.8f,
                        angularErrorDeg = err,
                        isOnTarget = err <= 0.8f
                    });
                }
                asym.RecordShot(tCur + steps / 240f, true, 0f, 0f, head: true);
                tCur += 0.65f;
            }
            var kAsym = asym.Analyze();
            Assert.AreEqual(8, kAsym.dspStationaryFlicks);
            Assert.Greater(kAsym.leftRightAsymmetryDeg, 1.5f);
            Assert.IsTrue(kAsym.directionalBiasValid);
            Assert.Less(kAsym.directionalBias, -0.5f); // negative = right side is weaker

            // Premature click (missed while still moving fast) & snap-shot miss (N_c==0, <80 ms after primary end)
            var prem = new KinematicAnalyzer();
            prem.BeginBlock(SkillId.VAL_FLICK_CONFIRM);
            prem.RecordTargetSpawn(0f, 10f, 1.6f);
            for (int s = 0; s <= 40; s++)
            {
                float lt = s / 240f; // 0..167 ms: clicks mid-swing at high speed (~90 deg/s) at yaw=7.5 deg (miss)
                float yaw = 12.0f * MinJerk(lt / 0.22f);
                float err = Math.Abs(yaw - 10.0f);
                prem.RecordSample(new FrameSample
                {
                    time = lt,
                    yawDeg = yaw,
                    targetYawDeg = 10.0f,
                    targetRadiusDeg = 0.8f,
                    angularErrorDeg = err,
                    isOnTarget = err <= 0.8f
                });
            }
            prem.RecordShot(40 / 240f, hit: false, playerHorizSpeed: 0f, angularErrorDeg: 2.5f);
            var kPrem = prem.Analyze();
            Assert.AreEqual(1, kPrem.dspStationaryFlicks);
            Assert.AreEqual(1.0f, kPrem.dspPrematureClickRate, 0.01f);
            Assert.AreEqual(1.0f, kPrem.dspSnapShotMissRate, 0.01f);
        }

        [Test]
        public void TrackingDsp_JitterLagTauSpeedMatchAndCentering_FrameRateInvariant()
        {
            KinematicSummary RunTrack(int hz, float lagSec, float tremorAmpDeg)
            {
                var a = new KinematicAnalyzer();
                a.BeginBlock(SkillId.OW_REACTIVE_STRAFE);
                const float totalSec = 8.0f;
                int frames = Mathf.RoundToInt(totalSec * hz);
                for (int i = 0; i <= frames; i++)
                {
                    float t = i / (float)hz;
                    bool hidden = t >= 4.0f && t <= 4.5f; // occlusion splits into two clean segments

                    float TargetYaw(float ts) =>
                        (float)(10.0 * Math.Sin(2.0 * Math.PI * 0.55 * ts) + 4.5 * Math.Sin(2.0 * Math.PI * 1.15 * ts));

                    float tYaw = TargetYaw(t);
                    float cYaw = TargetYaw(Math.Max(0f, t - lagSec))
                        + (tremorAmpDeg > 0f ? (float)(tremorAmpDeg * Math.Sin(2.0 * Math.PI * 7.5 * t)) : 0f);

                    // Centering test: first visible half at normR=0.20 (center), second visible half at normR=0.80 (edge >0.65)
                    float errDeg = t < 4.0f ? 0.40f : 1.60f;
                    a.RecordSample(new FrameSample
                    {
                        time = t,
                        yawDeg = cYaw,
                        pitchDeg = 0f,
                        targetYawDeg = tYaw,
                        targetPitchDeg = 0f,
                        targetRadiusDeg = 2.0f,
                        angularErrorDeg = errDeg,
                        isOnTarget = !hidden,
                        hidden = hidden
                    });
                }
                return a.Analyze();
            }

            var clean60 = RunTrack(60, lagSec: 0.150f, tremorAmpDeg: 0f);
            var clean240 = RunTrack(240, lagSec: 0.150f, tremorAmpDeg: 0f);
            var tremor60 = RunTrack(60, lagSec: 0.150f, tremorAmpDeg: 0.25f);
            var tremor240 = RunTrack(240, lagSec: 0.150f, tremorAmpDeg: 0.25f);

            // Cross-correlation lag tau: exact 150 ms recovered across 60 Hz and 240 Hz
            Assert.AreEqual(150f, clean60.trackingCrossCorrLagMs, 10f);
            Assert.AreEqual(150f, clean240.trackingCrossCorrLagMs, 8f);
            Assert.AreEqual(clean60.trackingCrossCorrLagMs, clean240.trackingCrossCorrLagMs, 8f);

            // 4-22 Hz spectral jitter: low on smooth tracking, elevated with 7.5 Hz tremor, frame-rate invariant
            Assert.Less(clean240.trackingJitter, 0.12f);
            Assert.Greater(tremor240.trackingJitter, clean240.trackingJitter + 0.12f);
            Assert.AreEqual(tremor60.trackingJitter, tremor240.trackingJitter, 0.06f);

            // Centering & edge share: exact 0.50 mean (0.20 and 0.80) and ~47-53% edge share across both Hz
            Assert.AreEqual(0.50f, clean240.trackingCenteringNorm, 0.03f);
            Assert.AreEqual(clean60.trackingCenteringNorm, clean240.trackingCenteringNorm, 0.02f);
            Assert.That(clean240.trackingEdgeShare, Is.InRange(0.45f, 0.55f));

            // Speed-match separation on constant 30 deg/s ramp (matched vs under vs over)
            KinematicSummary RunSpeedMatch(float crossSpeed)
            {
                var a = new KinematicAnalyzer();
                a.BeginBlock(SkillId.OW_SMOOTH_CONTROL);
                for (int i = 0; i <= 480; i++)
                {
                    float t = i / 120f;
                    a.RecordSample(new FrameSample
                    {
                        time = t,
                        yawDeg = crossSpeed * t,
                        targetYawDeg = 30.0f * t,
                        targetRadiusDeg = 2.0f,
                        angularErrorDeg = 0.5f,
                        isOnTarget = true
                    });
                }
                return a.Analyze();
            }

            Assert.Greater(RunSpeedMatch(30f).trackingSpeedMatchShare, 0.90f);
            Assert.Greater(RunSpeedMatch(15f).trackingSpeedUnderShare, 0.90f);
            Assert.Greater(RunSpeedMatch(50f).trackingSpeedOverShare, 0.90f);
        }

        [Test]
        public void SpatialBandit_StrafeBias_OuAndProbeProtection_WorkAsSpecified()
        {
            var p = new UserProfile();
            var s = p.GetSkill(SkillId.VAL_FLICK_CONFIRM);
            var rng = new System.Random(2026);

            // Cold start and probes must be exact uniform 1/9
            float[] coldW = SpatialAdaptiveDirector.ComputeSpawnWeights(s, false, rng, out _);
            for (int i = 0; i < 9; i++) Assert.AreEqual(1f / 9f, coldW[i], 1e-5f);

            // Feed 3 updates with cell 6 (Superior-Esq) as a strong weak spot
            for (int u = 0; u < 3; u++)
            {
                var k = new KinematicSummary { dspStationaryFlicks = 18 };
                for (int c = 0; c < 9; c++)
                {
                    k.spatialCellCounts[c] = 2;
                    k.spatialDeficitZ[c] = c == 6 ? 2.2f : -0.3f;
                }
                SpatialAdaptiveDirector.UpdateSpatialBandit(s, k);
            }

            Assert.AreEqual(6, SpatialAdaptiveDirector.GetWeakestCell(s));
            Assert.Greater(s.spatialMean[6], 1.0f);
            Assert.Less(s.spatialVar[6], 0.5f);

            // Non-probe draws focus heavily (~45%) on cell 6; probe draws stay uniform (~11%)
            int hitsNonProbe = 0, hitsProbe = 0;
            for (int i = 0; i < 500; i++)
            {
                if (SpatialAdaptiveDirector.SampleCell(s, false, rng, out _, out _) == 6) hitsNonProbe++;
                if (SpatialAdaptiveDirector.SampleCell(s, true, rng, out _, out _) == 6) hitsProbe++;
            }
            Assert.GreaterOrEqual(hitsNonProbe, 200);
            Assert.That(hitsProbe, Is.InRange(30, 85));

            // Reciprocal directional strafe-hold multipliers
            s.directionalBiasBlocks = 4;
            s.emaDirectionalBias = 0.60f; // left side weaker
            SpatialAdaptiveDirector.ComputeStrafeHoldMultipliers(p, false, out float lMult, out float rMult);
            Assert.Greater(lMult, 1.20f);
            Assert.Less(rMult, 0.85f);
            Assert.AreEqual(1.0f, lMult * rMult, 1e-5f);

            SpatialAdaptiveDirector.ComputeStrafeHoldMultipliers(p, true, out float pLeft, out float pRight);
            Assert.AreEqual(1.0f, pLeft, 1e-5f);
            Assert.AreEqual(1.0f, pRight, 1e-5f);

            // Probe brain ignores directional multipliers completely
            var probeA = new BotTacticalBrain();
            var probeB = new BotTacticalBrain();
            probeA.Configure(BotArchetypeProfile.Get(BotArchetypeId.BenchmarkNeutral), true, false, false, 5.2f, 0f, 0f, 12f, new System.Random(55));
            probeB.Configure(BotArchetypeProfile.Get(BotArchetypeId.BenchmarkNeutral), true, false, false, 5.2f, 0f, 0f, 12f, new System.Random(55));
            probeB.SetDirectionalHoldMultipliers(1.50f, 1f / 1.50f);
            var rA = new System.Random(77);
            var rB = new System.Random(77);
            for (int tick = 0; tick < 120; tick++)
            {
                probeA.TickDecision(0.05f, 0.25f, 0.70f, rA, out bool revA);
                probeB.TickDecision(0.05f, 0.25f, 0.70f, rB, out bool revB);
                Assert.AreEqual(revA, revB);
                Assert.AreEqual(probeA.BB.horizSign, probeB.BB.horizSign);
            }

            // Exact Ornstein-Uhlenbeck stationary variance check: sigma / sqrt(2 * theta) = 0.22 / sqrt(0.70) = 0.26295
            float ou = 0f;
            var ouRng = new System.Random(1337);
            double sum = 0.0, sumSq = 0.0;
            const int ouSteps = 20000;
            for (int i = 0; i < ouSteps; i++)
            {
                ou = SpatialAdaptiveDirector.StepOrnsteinUhlenbeck(ou, ouRng, theta: 0.35f, mu: 0f, sigma: 0.22f, dt: 1f);
                sum += ou;
                sumSq += ou * ou;
                float mult = SpatialAdaptiveDirector.OuTimingMultiplier(ou, false);
                Assert.That(mult, Is.InRange(0.92f, 1.08f));
            }
            double empMean = sum / ouSteps;
            double empStd = Math.Sqrt(sumSq / ouSteps - empMean * empMean);
            double expectedStd = 0.22 / Math.Sqrt(2.0 * 0.35);
            Assert.AreEqual(0.0, empMean, 0.05);
            Assert.AreEqual(expectedStd, empStd, 0.025);
            Assert.AreEqual(1.0f, SpatialAdaptiveDirector.OuTimingMultiplier(2.0f, true), 1e-6f);
        }

        [Test]
        public void SessionFatigueAndCheckIn_TheilSenOutlierImmunityFatigueProtectionAnd14DayBaseline()
        {
            // 1) Steady motor fatigue triggers fatigued level; single outlier spike stays fresh
            var rising = new SessionFatigueTracker();
            for (int i = 0; i < 5; i++)
                rising.AddMeasurement(nFlicks: 15, overshootRate: 0.15f + i * 0.06f, meanFlickMs: 360f + i * 45f);
            Assert.IsTrue(rising.Current.isFatigued);
            Assert.AreEqual("fatigued", rising.Current.level);
            Assert.GreaterOrEqual(rising.Current.fatigueIndex, SessionFatigueTracker.FatiguedScore);

            var outlier = new SessionFatigueTracker();
            float[] overs = { 0.20f, 0.20f, 0.95f, 0.20f, 0.20f };
            for (int i = 0; i < overs.Length; i++)
                outlier.AddMeasurement(nFlicks: 15, overshootRate: overs[i], meanFlickMs: 380f);
            Assert.IsFalse(outlier.Current.isFatigued);
            Assert.AreEqual("fresh", outlier.Current.level);
            Assert.AreEqual(0f, outlier.Current.fatigueIndex, 1e-5f);

            // 2) Fatigue protection in AdaptiveCoach prevents downward diffVec drop when fatigued
            var prof = new UserProfile();
            var st = prof.GetSkill(SkillId.VAL_FLICK_CONFIRM);
            st.diffVec.SetUniform(0.65f);
            st.difficultyLevel = 0.65f;
            var dropVec = new DifficultyVector();
            dropVec.SetUniform(0.50f);

            var fatiguedBlock = new BlockResult
            {
                skillId = SkillId.VAL_FLICK_CONFIRM,
                role = BlockRole.AdaptiveCore,
                completedFull = true,
                durationSec = 60f,
                sensMultiplier = 1f,
                endDiffVec = dropVec.Clone(),
                fatigueIndex = 0.90f,
                kinematics = new KinematicSummary { qualified = true, shots = 40, hits = 28, successRate = 0.70f }
            };
            AdaptiveCoach.UpdateProfileAfterBlock(prof, fatiguedBlock, DateTime.UtcNow);
            Assert.AreEqual(0.65f, st.diffVec.Composite, 0.001f, "Fatigued downward drop must be protected");

            fatiguedBlock.fatigueIndex = 0.10f;
            AdaptiveCoach.UpdateProfileAfterBlock(prof, fatiguedBlock, DateTime.UtcNow);
            Assert.AreEqual(0.50f, st.diffVec.Composite, 0.001f, "Fresh downward drop must update normally");

            // 3) CheckInAnalyzer: 04:00 AM training day boundary, backfill, day-level aggregation & +/-14d standout
            Assert.AreEqual("2026-06-09", CheckInAnalyzer.TrainingDayKey(new DateTime(2026, 6, 9, 22, 30, 0)));
            Assert.AreEqual("2026-06-09", CheckInAnalyzer.TrainingDayKey(new DateTime(2026, 6, 10, 3, 45, 0)));
            Assert.AreEqual("2026-06-10", CheckInAnalyzer.TrainingDayKey(new DateTime(2026, 6, 10, 4, 15, 0)));

            var cp = new UserProfile();
            DateTime baseDay = new DateTime(2026, 6, 1, 18, 0, 0);
            BlockResult MakeOkBlock(float ratio)
            {
                float target = SkillCatalog.GetMeta(SkillId.VAL_FLICK_CONFIRM).TargetSuccessRate;
                return new BlockResult
                {
                    skillId = SkillId.VAL_FLICK_CONFIRM,
                    role = BlockRole.AdaptiveCore,
                    completedFull = true,
                    kinematics = new KinematicSummary { qualified = true, successRate = target * ratio }
                };
            }

            // Test backfill on day 0: record block BEFORE check-in, then save check-in
            CheckInAnalyzer.RecordBlockPerformance(cp, MakeOkBlock(1.00f), baseDay);
            CheckInAnalyzer.SaveCheckIn(cp, feeling: 2, energy: 2, baseDay.AddMinutes(5));
            Assert.AreEqual(2, cp.dailyPerformance[0].energy);

            // Add 3 more normal-energy days (days 1..3, multiple runs on day 1 to confirm day-level aggregation)
            for (int d = 1; d <= 3; d++)
            {
                DateTime dt = baseDay.AddDays(d);
                CheckInAnalyzer.SaveCheckIn(cp, feeling: 2, energy: 2, dt);
                CheckInAnalyzer.RecordBlockPerformance(cp, MakeOkBlock(1.00f), dt.AddMinutes(2));
                if (d == 1) CheckInAnalyzer.RecordBlockPerformance(cp, MakeOkBlock(1.00f), dt.AddMinutes(10));
            }
            // Add 3 high-energy days (days 4..6) with +12% better performance
            for (int d = 4; d <= 6; d++)
            {
                DateTime dt = baseDay.AddDays(d);
                CheckInAnalyzer.SaveCheckIn(cp, feeling: 3, energy: 3, dt);
                CheckInAnalyzer.RecordBlockPerformance(cp, MakeOkBlock(1.12f), dt.AddMinutes(2));
            }

            CheckInReport rep = CheckInAnalyzer.Analyze(cp, baseDay.AddDays(6));
            Assert.AreEqual(7, rep.checkedInDays);
            Assert.AreEqual(4, rep.energy[1].days); // energy=2 had 4 distinct days (not 5!)
            Assert.AreEqual(3, rep.energy[2].days); // energy=3 had 3 distinct days
            Assert.IsNotNull(rep.standout);
            Assert.AreEqual(3, rep.standout.answer);
            Assert.Greater(rep.standout.change, 0.06f);
        }

        [Test]
        public void ValorantStrafePlanner_ProducesAllFivePatternsAndGatesRunningFootstepsAndProbes()
        {
            var planner = new ValorantStrafePlanner();
            var rng = new System.Random(202602);
            planner.Configure(anchorX: 0f, maxOffsetX: 3.0f, isProbe: false, rng: rng);

            var seen = new System.Collections.Generic.HashSet<ValorantStrafePattern>();
            float posX = 0f;
            int crouchTicks = 0;
            int pauseTicks = 0;
            int silentTicks = 0;
            int runningFootsteps = 0;

            for (int step = 0; step < 7200; step++) // 120s @ 60 Hz
            {
                const float dt = 1f / 60f;
                planner.Tick(dt, posX, 0.25f, 0.72f, rng, out _, out bool emitStep);
                seen.Add(planner.ActivePattern);

                if (planner.WantCrouch) crouchTicks++;
                if (planner.WantPause) pauseTicks++;
                if (planner.ActivePattern == ValorantStrafePattern.SilentWalkStrafe)
                {
                    silentTicks++;
                    Assert.IsFalse(planner.IsRunningAudible, "Silent walk must never be audible");
                }
                if (planner.WantCrouch || planner.WantPause)
                    Assert.IsFalse(planner.IsRunningAudible, "Crouch/pause must never emit running footsteps");
                if (emitStep)
                {
                    Assert.IsTrue(planner.IsRunningAudible, "Footstep cue must only fire when running audibly");
                    runningFootsteps++;
                }

                float vx = planner.WantPause ? 0f : planner.DesiredHorizSign * 5.0f * planner.SpeedFactor;
                posX = Mathf.Clamp(posX + vx * dt, -3.2f, 3.2f);
            }

            Assert.AreEqual(5, seen.Count, "Expected all 5 ValorantStrafePattern states");
            Assert.Greater(crouchTicks, 60);
            Assert.Greater(pauseTicks, 20);
            Assert.Greater(silentTicks, 60);
            Assert.Greater(runningFootsteps, 5);

            // Probe planner stays completely inert
            var probePlanner = new ValorantStrafePlanner();
            probePlanner.Configure(0f, 3.0f, isProbe: true, rng: new System.Random(99));
            int startSign = probePlanner.DesiredHorizSign;
            for (int i = 0; i < 180; i++)
            {
                probePlanner.Tick(1f / 60f, 0f, 0.25f, 0.72f, new System.Random(99), out bool rev, out bool stepCue);
                Assert.IsFalse(rev);
                Assert.IsFalse(stepCue);
                Assert.AreEqual(startSign, probePlanner.DesiredHorizSign);
            }
        }

        [Test]
        public void MixedPeekPlanner_ProducesAllEightVariantsInsideCoverGapAndSeparatesSilentVsFollowUp()
        {
            var profile = BotArchetypeProfile.Get(BotArchetypeId.ValSkirmisher);
            var p = new BotPatternParams { peekDuration = 0.65f, jigglePeekRate = 0.40f, crouchSpamRate = 0.40f };
            var planner = new TacticalPeekPlanner();
            var rng = new System.Random(8888);
            var seenVariants = new System.Collections.Generic.HashSet<MixedPeekVariant>();
            var seenStyles = new System.Collections.Generic.HashSet<PeekStyle>();

            for (int i = 0; i < 200; i++)
            {
                PeekPlan plan = planner.NextPeek(profile, p, rng, playerAimBiasSide: 0, isStandardizedProbe: false);
                seenVariants.Add(plan.variant);
                seenStyles.Add(plan.style);
                Assert.Less(Math.Abs(plan.exposeX), 1.19f);

                if (plan.variant == MixedPeekVariant.TightWalk || plan.variant == MixedPeekVariant.SilentCrouchHold)
                    Assert.IsTrue(plan.isSilentWalk);
                if (plan.variant == MixedPeekVariant.TightRun || plan.variant == MixedPeekVariant.WideSwing)
                    Assert.IsFalse(plan.isSilentWalk);
                if (plan.variant == MixedPeekVariant.ShoulderBait || plan.variant == MixedPeekVariant.DoubleRePeek)
                {
                    Assert.IsTrue(plan.hasFollowUpRePeek);
                    Assert.Less(Math.Abs(plan.followUpExposeX), 1.19f);
                }
            }

            Assert.AreEqual(4, seenStyles.Count);
            Assert.AreEqual(8, seenVariants.Count, "Expected all 8 MixedPeekVariant tactical peeks");

            // Probe peeks stay neutral: no silent-walk or multi-phase follow-up surprises
            var probePlanner = new TacticalPeekPlanner();
            var probeRng = new System.Random(1901);
            for (int i = 0; i < 60; i++)
            {
                PeekPlan plan = probePlanner.NextPeek(BotArchetypeProfile.Get(BotArchetypeId.BenchmarkNeutral), p, probeRng, 0, isStandardizedProbe: true);
                Assert.IsFalse(plan.isSilentWalk);
                Assert.IsFalse(plan.hasFollowUpRePeek);
            }
        }

        [Test]
        public void InitialContactGateAndUnbrokenContact_ExcludesPreEngageAndTracksLongestStreak()
        {
            KinematicSummary RunGated(int hz)
            {
                var a = new KinematicAnalyzer();
                a.BeginBlock(SkillId.OW_REACTIVE_STRAFE);
                // 0.00..0.50s: preEngage (moving crosshair to bot, off-target)
                // 0.50..2.50s: 2.00s unbroken on-target streak
                // 2.50..3.00s: 0.50s off-target break (1 clean beam break)
                // 3.00..4.00s: 1.00s on-target streak
                int frames = hz * 4;
                for (int i = 0; i <= frames; i++)
                {
                    float t = i / (float)hz;
                    bool pre = t < 0.50f;
                    bool on = !pre && (t < 2.50f || t >= 3.00f);
                    a.RecordSample(new FrameSample
                    {
                        time = t,
                        yawDeg = t * 10f,
                        targetYawDeg = t * 10f + (on ? 0.3f : 3.0f),
                        targetRadiusDeg = 1.5f,
                        angularErrorDeg = on ? 0.3f : 3.0f,
                        isOnTarget = on,
                        isFiring = !pre,
                        preEngage = pre
                    });
                }
                return a.Analyze();
            }

            var k60 = RunGated(60);
            var k240 = RunGated(240);

            Assert.AreEqual(500f, k240.initialAcquireMs, 20f);
            Assert.AreEqual(3.50f, k240.eligibleSeconds, 0.04f);
            Assert.AreEqual(3.00f / 3.50f, k240.timeOnTarget, 0.02f);
            Assert.AreEqual(2.00f, k240.longestUnbrokenContactSec, 0.04f);
            Assert.AreEqual(1, k240.beamBreaks);

            Assert.AreEqual(k60.timeOnTarget, k240.timeOnTarget, 0.02f);
            Assert.AreEqual(k60.longestUnbrokenContactSec, k240.longestUnbrokenContactSec, 0.05f);
            Assert.AreEqual(k60.initialAcquireMs, k240.initialAcquireMs, 25f);
        }

        [Test]
        public void ChallengeTierMix_SpreadAndCarryOver_ExactMathAndBaselineProtection()
        {
            // 1) ChallengeTier assignment: probes & cold start stay AtLevel; calibrated AdaptiveCore mixes ~67/17/17
            Assert.AreEqual(ChallengeTier.AtLevel, AdaptiveCoach.AssignChallengeTier(BlockRole.DailyCalibration, true, 5, 2, 10));
            Assert.AreEqual(ChallengeTier.AtLevel, AdaptiveCoach.AssignChallengeTier(BlockRole.AdaptiveCore, false, 5, 2, 2));

            int atLvl = 0, stretch = 0, easy = 0;
            for (int i = 0; i < 60; i++)
            {
                var tier = AdaptiveCoach.AssignChallengeTier(BlockRole.AdaptiveCore, false, 4, i, 5);
                if (tier == ChallengeTier.AtLevel) atLvl++;
                else if (tier == ChallengeTier.Stretch) stretch++;
                else easy++;
            }
            Assert.AreEqual(40, atLvl);
            Assert.AreEqual(10, stretch);
            Assert.AreEqual(10, easy);

            // 2) RefreshBlock applies +/-0.05 read-only & UpdateProfileAfterBlock protects Stretch and anchors Easy
            var p = new UserProfile();
            var s = p.GetSkill(SkillId.VAL_FLICK_CONFIRM);
            s.validBlocks = 5;
            s.diffVec.SetUniform(0.60f);
            s.difficultyLevel = 0.60f;

            var stretchSpec = new BlockSpec { skillId = SkillId.VAL_FLICK_CONFIRM, role = BlockRole.AdaptiveCore, challengeTier = ChallengeTier.Stretch };
            AdaptiveCoach.RefreshBlock(stretchSpec, p);
            Assert.AreEqual(0.65f, stretchSpec.initialDiffVec.Composite, 0.001f);
            Assert.AreEqual(0.60f, s.diffVec.Composite, 0.001f);

            var easySpec = new BlockSpec { skillId = SkillId.VAL_FLICK_CONFIRM, role = BlockRole.AdaptiveCore, challengeTier = ChallengeTier.Easy };
            AdaptiveCoach.RefreshBlock(easySpec, p);
            Assert.AreEqual(0.55f, easySpec.initialDiffVec.Composite, 0.001f);

            // Stretch dropping to 0.58 (< 0.60 baseline) must NOT pull baseline down
            var dropVec = new DifficultyVector(); dropVec.SetUniform(0.58f);
            AdaptiveCoach.UpdateProfileAfterBlock(p, new BlockResult
            {
                skillId = SkillId.VAL_FLICK_CONFIRM, role = BlockRole.AdaptiveCore, challengeTier = ChallengeTier.Stretch,
                completedFull = true, durationSec = 60f, sensMultiplier = 1f, startDifficulty = 0.65f, endDiffVec = dropVec,
                kinematics = new KinematicSummary { qualified = true, shots = 40, hits = 28, successRate = 0.70f }
            }, DateTime.UtcNow);
            Assert.AreEqual(0.60f, s.diffVec.Composite, 0.001f);

            // Easy starting at 0.55 and climbing to 0.58 (+0.03 mastery) gently nudges baseline UP (0.60 + 0.35*0.03 = 0.6105), NOT down to 0.58!
            var easyEnd = new DifficultyVector(); easyEnd.SetUniform(0.58f);
            AdaptiveCoach.UpdateProfileAfterBlock(p, new BlockResult
            {
                skillId = SkillId.VAL_FLICK_CONFIRM, role = BlockRole.AdaptiveCore, challengeTier = ChallengeTier.Easy,
                completedFull = true, durationSec = 60f, sensMultiplier = 1f, startDifficulty = 0.55f, endDiffVec = easyEnd,
                kinematics = new KinematicSummary { qualified = true, shots = 40, hits = 34, successRate = 0.85f }
            }, DateTime.UtcNow);
            Assert.AreEqual(0.6105f, s.diffVec.Composite, 0.002f);

            // 3) Detrended Spread: zero noise on pure linear trend; exact SD(diffs)/sqrt(2) on alternating noise
            var linear = new System.Collections.Generic.List<RetentionProbeRecord>();
            var noisy = new System.Collections.Generic.List<RetentionProbeRecord>();
            for (int i = 0; i < 8; i++)
            {
                float trendVal = 1.0f + 0.10f * i;
                linear.Add(new RetentionProbeRecord { value = trendVal });
                noisy.Add(new RetentionProbeRecord { value = trendVal + (i % 2 == 0 ? 0.10f : -0.10f) });
            }
            var linRep = ProbeRetentionAnalyzer.Compute(linear);
            Assert.IsTrue(linRep.hasSpread);
            Assert.AreEqual(0f, linRep.spreadAbs, 1e-5f, "Linear learning trend must not inflate detrended noise spread");

            var noisyRep = ProbeRetentionAnalyzer.Compute(noisy);
            Assert.IsTrue(noisyRep.hasSpread);
            // Diffs alternate -0.10 and +0.30 (4 of -0.10, 3 of +0.30): exact sample SD / sqrt(2)
            float expectedDiffSd = DspSignal.StdDevSample(new[] { -0.10f, 0.30f, -0.10f, 0.30f, -0.10f, 0.30f, -0.10f });
            Assert.AreEqual((float)(expectedDiffSd / Math.Sqrt(2.0)), noisyRep.spreadAbs, 1e-4f);

            // 4) Carry-over across 3 delayed 24-72h pairs: gains +0.40, retained +0.30 (75%), +0.20 (50%), +0.10 (25%) -> mean 50%
            var carrySeries = new System.Collections.Generic.List<RetentionProbeRecord>
            {
                new RetentionProbeRecord { delayed = true, priorOpening = 2.00f, priorEnd = 2.40f, value = 2.30f },
                new RetentionProbeRecord { delayed = true, priorOpening = 2.00f, priorEnd = 2.40f, value = 2.20f },
                new RetentionProbeRecord { delayed = true, priorOpening = 2.00f, priorEnd = 2.40f, value = 2.10f }
            };
            var carryRep = ProbeRetentionAnalyzer.Compute(carrySeries);
            Assert.IsTrue(carryRep.hasCarryOver);
            Assert.AreEqual(3, carryRep.gainPairs);
            Assert.AreEqual(0.50f, carryRep.carryOverRatio, 1e-4f);
            Assert.AreEqual(0.10f, carryRep.meanDelayedDeltaPct, 1e-4f);
        }

        [Test]
        public void SensitivityScience_StudentTAndWelchTest_MatchExactTextbookClosedForm()
        {
            // 1) Exact Student-t two-tailed p-values & 95% critical values vs standard statistical tables
            Assert.AreEqual(0.500000, SensitivityScience.StudentTTwoTailedP(1.0, 1.0), 1e-5);
            Assert.AreEqual(0.100000, SensitivityScience.StudentTTwoTailedP(2.9199856, 2.0), 1e-5);
            Assert.AreEqual(12.706205, SensitivityScience.StudentTCritical(1.0, 0.05), 1e-4);
            Assert.AreEqual(4.302653, SensitivityScience.StudentTCritical(2.0, 0.05), 1e-4);
            Assert.AreEqual(2.570582, SensitivityScience.StudentTCritical(5.0, 0.05), 1e-4);
            Assert.AreEqual(2.228139, SensitivityScience.StudentTCritical(10.0, 0.05), 1e-4);
            Assert.AreEqual(2.042272, SensitivityScience.StudentTCritical(30.0, 0.05), 1e-4);
            Assert.AreEqual(1.962339, SensitivityScience.StudentTCritical(1000.0, 0.05), 1e-4);

            // 2) Hand-derived unequal-variance Welch two-sample t-test
            // A = {10,12,14,16,18} -> mean=14, var=10, vA=2.0
            // B = {6,7,8,9} -> mean=7.5, var=5/3, vB=5/12
            // diff=6.5, SE=sqrt(29/12)=1.5545632, t=4.181239, df=2523/457=5.520788
            var w = SensitivityScience.WelchTTest(new[] { 10f, 12f, 14f, 16f, 18f }, new[] { 6f, 7f, 8f, 9f });
            Assert.IsTrue(w.valid);
            Assert.AreEqual(14.0f, w.meanA, 1e-5f);
            Assert.AreEqual(7.5f, w.meanB, 1e-5f);
            Assert.AreEqual(6.5f, w.diffMean, 1e-5f);
            Assert.AreEqual((float)Math.Sqrt(29.0 / 12.0), w.seDiff, 1e-4f);
            Assert.AreEqual(6.5f / (float)Math.Sqrt(29.0 / 12.0), w.tStat, 1e-4f);
            Assert.AreEqual(2523f / 457f, w.df, 1e-3f);
            Assert.AreEqual(0.00689f, w.pValue, 5e-4f);
            Assert.IsTrue(w.significant);
            Assert.AreEqual(1, w.winner);
            Assert.Greater(w.ci95Low, 0f);

            // Identical samples -> t=0, p=1, inconclusive
            var tie = SensitivityScience.WelchTTest(new[] { 3.1f, 3.5f, 2.9f, 3.3f }, new[] { 3.1f, 3.5f, 2.9f, 3.3f });
            Assert.IsTrue(tie.valid);
            Assert.AreEqual(0f, tie.tStat, 1e-5f);
            Assert.AreEqual(1f, tie.pValue, 1e-5f);
            Assert.IsFalse(tie.significant);
            Assert.AreEqual(0, tie.winner);

            // 3) Quantized Overwatch <-> Valorant <-> cm/360 exactness
            float cm = SensitivityScience.ComputeCm360(4.0f, 800f);
            Assert.AreEqual(360f * 2.54f / (4.0f * 0.0066f * 800f), cm, 1e-3f);
            Assert.AreEqual(4.0f, SensitivityScience.OwSensFromCm360(cm, 800f), 1e-4f);
            Assert.AreEqual(0.377f, SensitivityScience.QuantizeVal(SensitivityScience.OwToVal(4.0f)), 1e-5f);
        }

        [Test]
        public void GainRegressionAndSensAdvisor_EnforceGuardrailsAndDetectOvershootUndershootInconclusive()
        {
            static System.Collections.Generic.List<GainSampleRecord> MakeGainSet(float trueGain, float noiseAmp)
            {
                var list = new System.Collections.Generic.List<GainSampleRecord>();
                for (int i = 0; i < 24; i++)
                {
                    float a = 6f + (i % 12) * 1.5f;
                    float noise = (i % 2 == 0 ? 1f : -1f) * noiseAmp;
                    list.Add(new GainSampleRecord { amplitudeDeg = a, primaryDispDeg = trueGain * a + noise, sensitivity = 2.0f, fov = 103f });
                }
                return list;
            }

            // 1) No-intercept OLS gain verdicts
            var over = SensitivityScience.FitPrimaryGainRegression(MakeGainSet(1.20f, 0.25f));
            Assert.AreEqual(24, over.sampleCount);
            Assert.AreEqual(1.20f, over.gain, 0.01f);
            Assert.Greater(over.ci95Low, 1.03f);
            Assert.AreEqual(GainVerdict.Overshooting, over.verdict);

            var under = SensitivityScience.FitPrimaryGainRegression(MakeGainSet(0.82f, 0.25f));
            Assert.AreEqual(0.82f, under.gain, 0.01f);
            Assert.Less(under.ci95High, 0.97f);
            Assert.AreEqual(GainVerdict.Undershooting, under.verdict);

            var cal = SensitivityScience.FitPrimaryGainRegression(MakeGainSet(1.00f, 0.15f));
            Assert.AreEqual(GainVerdict.Calibrated, cal.verdict);

            var noisy = SensitivityScience.FitPrimaryGainRegression(MakeGainSet(1.00f, 3.8f));
            Assert.AreEqual(GainVerdict.Inconclusive, noisy.verdict);

            // 2) Verify KinematicAnalyzer skips exact first 6 transient warmup flicks when emitting gainSamples
            var ka = new KinematicAnalyzer();
            ka.BeginBlock(SkillId.VAL_FLICK_CONFIRM);
            float tCur = 0f;
            for (int tr = 0; tr < 10; tr++)
            {
                ka.RecordTargetSpawn(tCur, 10f, 2f);
                for (int s = 0; s <= 72; s++)
                {
                    float lt = s / 240f;
                    float u = Mathf.Clamp01((lt - 0.03f) / 0.20f);
                    float yaw = 10f * u * u * u * (10f - 15f * u + 6f * u * u);
                    ka.RecordSample(new FrameSample { time = tCur + lt, yawDeg = yaw, targetYawDeg = 10f, targetRadiusDeg = 1f, angularErrorDeg = Math.Abs(yaw - 10f), isOnTarget = Math.Abs(yaw - 10f) <= 1f });
                }
                ka.RecordShot(tCur + 72 / 240f, true, 0f, 0f, head: true);
                tCur += 0.50f;
            }
            var ks = ka.Analyze();
            Assert.AreEqual(10, ks.dspStationaryFlicks);
            Assert.AreEqual(10 - SensitivityScience.TransientFlicksToSkip, ks.gainSamples.Count);

            // 3) SensAdvisor guardrails: < 5 sessions MUST stay WaitingData even with strong overshoot
            var p = new UserProfile { totalSessionsCompleted = 3 };
            p.settings.owSensitivity = 2.0f;
            p.settings.effectiveDpi = 1600f; // 43.3 cm/360 (within 20-80)
            p.gainSamples = MakeGainSet(1.22f, 0.20f);
            var st = p.GetSkill(SkillId.VAL_FLICK_CONFIRM);
            st.measuredDspFlicks = 60;
            st.measuredFlicks = 60;
            st.emaOvershootRate = 0.50f;
            st.emaUndershootRate = 0.12f;

            var earlyAdv = SensitivityScience.EvaluateSensAdvisor(p);
            Assert.AreEqual(SensAdviceStatus.WaitingData, earlyAdv.status);
            Assert.AreEqual(2.0f, earlyAdv.recommendedOwSens, 1e-4f);

            // Once >= 5 sessions completed: aligned H1 + H2 recommends lowering sens by <= 10%
            p.totalSessionsCompleted = 6;
            var lowerAdv = SensitivityScience.EvaluateSensAdvisor(p);
            Assert.AreEqual(SensAdviceStatus.LowerSens, lowerAdv.status);
            Assert.Less(lowerAdv.recommendedOwSens, 2.0f);
            Assert.GreaterOrEqual(lowerAdv.recommendedOwSens, 2.0f * 0.899f);
            Assert.LessOrEqual(lowerAdv.recommendedCm360, SensitivityScience.SafeCm360Max + 0.5f);

            // Conflicting signals (H1 overshooting -1 vs H5 > 80 cm/360 too slow +1) -> honest Inconclusive
            p.settings.owSensitivity = 0.80f;
            p.settings.effectiveDpi = 1600f; // 108.2 cm/360 (> 80 -> H5 raises)
            for (int i = 0; i < p.gainSamples.Count; i++) p.gainSamples[i].sensitivity = 0.80f;
            var conflictAdv = SensitivityScience.EvaluateSensAdvisor(p);
            Assert.AreEqual(SensAdviceStatus.Inconclusive, conflictAdv.status);
        }

        [Test]
        public void BlindSensProtocolAndDpiCalibrator_EnforceAbbaBalanceBlindingAndExactHardwareDpi()
        {
            // 1) Blind CompareTwo ABBA/BAAB balance, blinding & Welch significance
            var p = new UserProfile();
            p.settings.owSensitivity = 1.60f;
            var proto = new BlindSensProtocol(seed: 2026);
            proto.StartCompareTwo(1.40f, 1.80f);

            var conds = new int[4];
            var seeds = new int[4];
            for (int step = 0; step < 4; step++)
            {
                BlockSpec spec = proto.BuildCurrentBlockSpec(p);
                Assert.IsTrue(spec.isBlindTest);
                Assert.IsTrue(spec.isStandardizedProbe);
                StringAssert.DoesNotContain("1.40", spec.focusReasonPt);
                StringAssert.DoesNotContain("1.80", spec.focusReasonPt);

                conds[step] = proto.CurrentConditionIndex;
                seeds[step] = spec.deterministicSeed;

                // Build synthetic mini-block: first 4 transient shots are misses (must be skipped!),
                // followed by 16 clean shots where Condition A (0) is clearly faster (320 ms vs 520 ms)
                var k = new KinematicSummary();
                for (int a = 0; a < 20; a++)
                {
                    bool transient = a < 4;
                    k.attempts.Add(new Attempt
                    {
                        hit = !transient,
                        distanceDeg = 12f,
                        widthDeg = 1.5f,
                        latencyMs = transient ? 900f : (conds[step] == 0 ? 310f + (a % 4) * 15f : 510f + (a % 4) * 20f)
                    });
                }
                proto.RecordMiniBlockResult(k);
            }

            // Must be strictly ABBA (0,1,1,0) or BAAB (1,0,0,1) with matched pair seeds
            Assert.AreEqual(conds[0], conds[3]);
            Assert.AreEqual(conds[1], conds[2]);
            Assert.AreNotEqual(conds[0], conds[1]);
            Assert.AreEqual(seeds[0], seeds[1]);
            Assert.AreEqual(seeds[2], seeds[3]);

            Assert.IsTrue(proto.IsFinished);
            Assert.IsNotNull(proto.LastRoundTest);
            Assert.AreEqual(32, proto.LastRoundTest.nA); // 2 blocks * (20 - 4 transient)
            Assert.AreEqual(32, proto.LastRoundTest.nB);
            Assert.IsTrue(proto.LastRoundTest.significant);
            Assert.Less(proto.LastRoundTest.pValue, 0.001f);
            Assert.AreEqual(1.40f, proto.RecommendedOwSens, 1e-4f);

            // 2) BracketFinder narrows bracket across 3 rounds
            var finder = new BlindSensProtocol(seed: 777);
            finder.StartBracketFinder(1.60f, 800f);
            float span0 = Math.Abs(finder.SensB - finder.SensA);
            for (int r = 0; r < 3; r++)
            {
                for (int s = 0; s < 4; s++)
                {
                    var k = new KinematicSummary();
                    for (int a = 0; a < 16; a++)
                        k.attempts.Add(new Attempt { hit = true, distanceDeg = 10f, widthDeg = 1.5f, latencyMs = 400f + (a % 3) * 10f });
                    finder.RecordMiniBlockResult(k);
                }
                if (r < 2) Assert.IsTrue(finder.AdvanceToNextBracketRound());
            }
            Assert.IsTrue(finder.IsFinished);
            Assert.Less(Math.Abs(finder.SensB - finder.SensA), span0);

            // 3) True Mousepad DPI Calibrator exact physics + guardrails
            var cal = new DpiCalibrator();
            // Too short sweep rejected
            cal.BeginSweep(10.0f);
            cal.AddRawDelta(50, 0);
            var shortRes = cal.FinishSweep();
            Assert.IsFalse(shortRes.valid);
            Assert.IsTrue(shortRes.tooShort);

            // Skewed diagonal sweep rejected
            cal.BeginSweep(10.0f);
            cal.AddRawDelta(1000, 600);
            var skewRes = cal.FinishSweep();
            Assert.IsFalse(skewRes.valid);
            Assert.IsTrue(skewRes.skewed);

            // Clean 10.0 cm horizontal sweeps: 3150 counts -> 3150 / (10/2.54) = 800.1 DPI
            cal.BeginSweep(10.0f);
            cal.AddRawDelta(3150, 20);
            var ok1 = cal.FinishSweep();
            Assert.IsTrue(ok1.valid);
            double expectedDpi1 = Math.Sqrt(3150.0 * 3150.0 + 20.0 * 20.0) / (10.0 / 2.54);
            Assert.AreEqual((float)expectedDpi1, ok1.measuredDpi, 0.1f);

            cal.BeginSweep(10.0f);
            cal.AddRawDelta(3228, 0);
            var ok2 = cal.FinishSweep();
            Assert.IsTrue(ok2.valid);
            Assert.AreEqual(2, cal.Sweeps.Count);
            Assert.AreEqual(0.5f * (ok1.measuredDpi + ok2.measuredDpi), cal.MeanMeasuredDpi, 0.1f);
            Assert.Greater(cal.RepeatabilityCvPct, 0.5f);
            Assert.Less(cal.RepeatabilityCvPct, 3.0f);
        }

        [Test]
        public void HardwareTelemetryTracker_ComputesExactOnePercentLowRelativeStuttersAndPollingHz()
        {
            // 1) 99 frames @ 4.0ms (250 FPS) + 1 hitch frame @ 20.0ms (50 FPS) -> exact 1% Low = 50 FPS, 1 relative stutter
            var t = new HardwareTelemetryTracker();
            for (int i = 0; i < 99; i++) t.RecordFrameDt(0.004f);
            t.RecordFrameDt(0.020f);
            var snap = t.GetSnapshot();
            Assert.AreEqual(100, snap.sampleCount);
            Assert.AreEqual(4.0f, snap.medianFrameMs, 0.01f);
            Assert.AreEqual(50.0f, snap.onePercentLowFps, 0.1f);
            Assert.AreEqual(1, snap.relativeStutters);

            // 2) Steady 60 FPS monitor (16.67ms) must report 0 relative stutters
            var t60 = new HardwareTelemetryTracker();
            for (int i = 0; i < 100; i++) t60.RecordFrameDt(1f / 60f);
            var snap60 = t60.GetSnapshot();
            Assert.AreEqual(0, snap60.relativeStutters);
            Assert.AreEqual(60.0f, snap60.onePercentLowFps, 0.2f);

            // 3) 1000 Hz mouse packets with a 2-second idle gap must still measure exact 1000 Hz
            double ts = 0.0;
            for (int i = 0; i < 30; i++)
            {
                t.RecordMousePacketTime(ts);
                ts += 0.001;
            }
            ts += 2.0; // idle pause (> 25 ms, must be ignored)
            for (int i = 0; i < 30; i++)
            {
                t.RecordMousePacketTime(ts);
                ts += 0.001;
            }
            var snapPoll = t.GetSnapshot();
            Assert.AreEqual(1000.0f, snapPoll.mousePollingHz, 5.0f);
        }

        [Test]
        public void MistakeReplayEngine_RanksWorstFlicksAndBuildsValidHumanMinimumJerkReference()
        {
            var clean = new FlickTraceRecord { skillId = SkillId.VAL_FLICK_CONFIRM, overshootDeg = 0.10f, pathEfficiency = 0.98f, xs = new System.Collections.Generic.List<float> { 0f, 1f }, ys = new System.Collections.Generic.List<float> { 0f, 0f } };
            var mid = new FlickTraceRecord { skillId = SkillId.VAL_FLICK_CONFIRM, overshootDeg = -0.90f, pathEfficiency = 0.86f, xs = new System.Collections.Generic.List<float> { 0f, 1f }, ys = new System.Collections.Generic.List<float> { 0f, 0.2f } };
            var worst = new FlickTraceRecord { skillId = SkillId.VAL_FLICK_CONFIRM, overshootDeg = 2.20f, pathEfficiency = 0.70f, xs = new System.Collections.Generic.List<float> { 0f, 1.2f, 1f }, ys = new System.Collections.Generic.List<float> { 0f, -0.35f, 0f } };

            var ranked = MistakeReplayEngine.RankWorstTraces(new[] { clean, mid, worst });
            Assert.AreEqual(3, ranked.Count);
            Assert.AreEqual(2, ranked[0]);
            Assert.AreEqual(1, ranked[1]);
            Assert.AreEqual(0, ranked[2]);

            MistakeReplayEngine.BuildHumanCorrectedPath(worst, 64, out float[] xs, out float[] ys);
            Assert.AreEqual(64, xs.Length);
            Assert.AreEqual(0f, xs[0], 1e-5f);
            Assert.AreEqual(0f, ys[0], 1e-5f);
            Assert.AreEqual(1f, xs[63], 1e-5f);
            Assert.AreEqual(0f, ys[63], 1e-5f);
            // Human reaction latency holds at 0 during initial 14%
            Assert.AreEqual(0f, xs[5], 1e-5f);
            // Strictly monotonic non-decreasing with zero overshoot and bounded wrist arc
            for (int i = 1; i < xs.Length; i++)
            {
                Assert.GreaterOrEqual(xs[i], xs[i - 1] - 1e-5f);
                Assert.LessOrEqual(xs[i], 1.0001f);
                Assert.LessOrEqual(Math.Abs(ys[i]), 0.036f);
            }

            StringAssert.Contains("Overshoot", MistakeReplayEngine.DiagnoseMistakePt(worst));
            StringAssert.Contains("Undershoot", MistakeReplayEngine.DiagnoseMistakePt(mid));
            StringAssert.Contains("limpa", MistakeReplayEngine.DiagnoseMistakePt(clean));
        }

        [Test]
        public void FocusLossAltTabDiscard_ExcludesBlockFromProfileFatigueCheckInAndSessionDebrief()
        {
            var p = new UserProfile();
            var s = p.GetSkill(SkillId.VAL_FLICK_CONFIRM);
            float origDiff = s.difficultyLevel;

            var dv = new DifficultyVector();
            dv.SetUniform(0.85f);
            var altTabBlock = new BlockResult
            {
                skillId = SkillId.VAL_FLICK_CONFIRM,
                role = BlockRole.AdaptiveCore,
                completedFull = true,
                focusLostInterrupted = true,
                durationSec = 60f,
                sensMultiplier = 1f,
                endDiffVec = dv,
                kinematics = new KinematicSummary { qualified = true, shots = 50, hits = 45, firstClicks = 50, dspStationaryFlicks = 30, successRate = 0.90f }
            };

            AdaptiveCoach.UpdateProfileAfterBlock(p, altTabBlock, DateTime.UtcNow);
            Assert.AreEqual(0, s.validBlocks);
            Assert.AreEqual(origDiff, s.difficultyLevel, 1e-4f);
            Assert.AreEqual(0, p.dailyPerformance.Count);

            var fat = new SessionFatigueTracker();
            fat.AddBlock(altTabBlock);
            Assert.AreEqual(0, fat.Current.evaluatedRuns);

            var rec = new SessionRecord { totalActiveSeconds = 60f, blockResults = new System.Collections.Generic.List<BlockResult> { altTabBlock } };
            string debrief = KinematicAnalyzer.GenerateSessionDebrief(rec, p);
            StringAssert.Contains("0 de 1 blocos válidos", debrief);
            StringAssert.Contains("Alt-Tab", debrief);
        }

        [Test]
        public void ArenaGeometryPlanner_HeadGlitchCoverSightline_MathematicallyClearAcrossAllScalesAndPlayerZ()
        {
            float[] scales = { 0.76f, 0.85f, 0.96f, 1.00f, 1.12f, 1.22f };
            float[] botZs = { 12.0f, 15.0f, 18.0f, 21.0f };
            float[] headRadii = { 0.088f, 0.115f, 0.145f, 0.160f };
            float[] playerZs = { ArenaGeometryPlanner.PlayerMoveMinZ, 0f, ArenaGeometryPlanner.PlayerMoveMaxZ };
            const float coverDepth = 0.72f;

            foreach (float scale in scales)
            {
                float headLocalY = ArenaGeometryPlanner.DefaultStandingHeadLocalY * scale;
                foreach (float botZ in botZs)
                {
                    float coverZ = botZ - 1.15f;
                    foreach (float headR in headRadii)
                    {
                        float topY = ArenaGeometryPlanner.ComputeSafeHeadGlitchTopY(
                            ArenaGeometryPlanner.PlayerEyeY, 0f, headLocalY, headR, botZ, coverZ, coverDepth, ArenaGeometryPlanner.MinHeadSightlineMargin);

                        Assert.GreaterOrEqual(topY, 0.45f);
                        Assert.LessOrEqual(topY, 1.12f);

                        float headBottom = headLocalY - headR;
                        foreach (float zp in playerZs)
                        {
                            bool clear = ArenaGeometryPlanner.IsSightlineClearOverBox(
                                ArenaGeometryPlanner.PlayerEyeY,
                                zp,
                                headBottom,
                                botZ,
                                topY,
                                coverZ - coverDepth * 0.5f,
                                coverZ + coverDepth * 0.5f,
                                minClearance: 0.10f);
                            Assert.IsTrue(clear,
                                $"Head-glitch sightline occluded at scale={scale}, botZ={botZ}, headR={headR}, zp={zp}, topY={topY}");
                        }
                    }
                }
            }
        }

        [Test]
        public void ArenaGeometryPlanner_PlayableValorantAndOverwatchDecks_GuaranteeWalkBoundsAndUnobstructedSightlines()
        {
            var allDecks = new System.Collections.Generic.List<PlatformDeck>();
            allDecks.AddRange(ArenaGeometryPlanner.ValorantDecks);
            allDecks.AddRange(ArenaGeometryPlanner.OverwatchDecks);
            float[] playerZs = { ArenaGeometryPlanner.PlayerMoveMinZ, 0f, ArenaGeometryPlanner.PlayerMoveMaxZ };

            foreach (PlatformDeck d in allDecks)
            {
                Assert.Greater(d.TopY, 0.5f, $"Deck {d.Kind} must be elevated");
                Assert.GreaterOrEqual(d.EdgeMargin, 0.45f, $"Deck {d.Kind} margin too narrow");
                Assert.Greater(d.WalkMaxX, d.WalkMinX + 0.8f, $"Deck {d.Kind} horizontal walk span too narrow");
                Assert.Greater(d.WalkMaxZ, d.WalkMinZ + 0.5f, $"Deck {d.Kind} depth walk span too narrow");

                // Worst-case crouching bot at minimum difficulty scale (0.76) standing at far rear of deck
                float minCrouchTorsoY = d.TopY + 0.58f * 0.76f;
                float minStandingHeadY = d.TopY + ArenaGeometryPlanner.DefaultStandingHeadLocalY * 0.76f;
                float frontEdgeZ = d.CenterZ - d.DepthZ * 0.5f;
                float backEdgeZ = d.CenterZ + d.DepthZ * 0.5f;

                foreach (float zp in playerZs)
                {
                    Assert.IsTrue(
                        ArenaGeometryPlanner.IsSightlineClearOverBox(
                            ArenaGeometryPlanner.PlayerEyeY, zp, minStandingHeadY, d.WalkMaxZ, d.TopY, frontEdgeZ, backEdgeZ, 0.35f),
                        $"Head occluded by deck front lip on {d.Kind} from zp={zp}");

                    Assert.IsTrue(
                        ArenaGeometryPlanner.IsSightlineClearOverBox(
                            ArenaGeometryPlanner.PlayerEyeY, zp, minCrouchTorsoY, d.WalkMaxZ, d.TopY, frontEdgeZ, backEdgeZ, 0.12f),
                        $"Crouching torso occluded by deck front lip on {d.Kind} from zp={zp}");
                }
            }
        }

        [Test]
        public void ArenaGeometryPlanner_StandardizedProbesAndExcludedSkills_RemainFlatNeutral()
        {
            var rng = new System.Random(12345);
            var humanoidParams = new BotPatternParams { useHumanoid = true, headRadius = 0.125f, targetRadius = 0.24f, targetCount = 1 };

            // 1) Standardized probes NEVER receive tactical elevation, head-glitch cover, or silhouette warp
            foreach (SkillId id in SkillCatalog.AllSkills)
            {
                var meta = SkillCatalog.GetMeta(id);
                for (int i = 0; i < 40; i++)
                {
                    Assert.IsFalse(
                        ArenaGeometryPlanner.TryPlanTacticalSpawn(id, meta.Axis, humanoidParams, isStandardizedProbe: true, rng, out _),
                        $"Standardized probe {id} must stay flat ground");
                }
            }

            // 2) Micro/Reveal/Peek skills NEVER spawn elevated or behind head-glitch cover (protects QA CONTACT & micro angle span)
            SkillId[] excluded = { SkillId.VAL_MICRO_HEAD, SkillId.VAL_REVEAL, SkillId.VAL_ANGLE_PEEK };
            foreach (SkillId id in excluded)
            {
                for (int i = 0; i < 60; i++)
                {
                    Assert.IsFalse(
                        ArenaGeometryPlanner.TryPlanTacticalSpawn(id, GameAxis.Valorant, humanoidParams, isStandardizedProbe: false, rng, out _),
                        $"Skill {id} must stay ground-lane");
                }
            }

            // 3) Eligible non-probe skills actually exercise playable decks and calibrated head-glitch slots
            int valElevated = 0, valHeadGlitch = 0, owElevated = 0;
            for (int i = 0; i < 200; i++)
            {
                if (ArenaGeometryPlanner.TryPlanTacticalSpawn(SkillId.VAL_COUNTER_STRAFE, GameAxis.Valorant, humanoidParams, false, rng, out var vp))
                {
                    if (vp.SpawnY > 0.5f) valElevated++;
                    if (vp.HasHeadGlitchCover)
                    {
                        valHeadGlitch++;
                        Assert.IsTrue(vp.DisableCrouch, "Head-glitch bots must never crouch completely behind cover");
                        Assert.GreaterOrEqual(vp.CoverTopY, 0.45f);
                        Assert.LessOrEqual(vp.CoverTopY, 1.12f);
                    }
                    Assert.IsTrue(vp.HasStrafeBounds);
                    Assert.GreaterOrEqual(vp.SpawnX, vp.MinX);
                    Assert.LessOrEqual(vp.SpawnX, vp.MaxX);
                }
                if (ArenaGeometryPlanner.TryPlanTacticalSpawn(SkillId.OW_PROJECTILE_LEAD, GameAxis.Overwatch, humanoidParams, false, rng, out var op))
                {
                    if (op.SpawnY > 1.5f) owElevated++;
                    Assert.IsTrue(op.HasStrafeBounds);
                    Assert.GreaterOrEqual(op.SpawnX, op.MinX);
                    Assert.LessOrEqual(op.SpawnX, op.MaxX);
                }
            }
            Assert.Greater(valElevated, 20, "VAL_COUNTER_STRAFE should spawn on Heaven/MidCrate playable elevations");
            Assert.Greater(valHeadGlitch, 10, "VAL_COUNTER_STRAFE should spawn calibrated head-glitch cover slots");
            Assert.Greater(owElevated, 40, "OW_PROJECTILE_LEAD should spawn on Overwatch high-ground decks");
        }

        [Test]
        public void ArenaGeometryPlanner_OverwatchSilhouettes_DistinctBodyProportionsWithExactHeadScaleInvariance()
        {
            var flanker = ArenaGeometryPlanner.GetSilhouette(BotArchetypeId.OwFlanker, GameAxis.Overwatch, false);
            var duelist = ArenaGeometryPlanner.GetSilhouette(BotArchetypeId.OwDuelist, GameAxis.Overwatch, false);
            var bruiser = ArenaGeometryPlanner.GetSilhouette(BotArchetypeId.OwBruiser, GameAxis.Overwatch, false);
            var aerial = ArenaGeometryPlanner.GetSilhouette(BotArchetypeId.OwAerialSpecialist, GameAxis.Overwatch, false);

            Assert.Less(flanker.WidthMult, duelist.WidthMult);
            Assert.Greater(bruiser.WidthMult, duelist.WidthMult);
            Assert.Greater(bruiser.HeightMult, flanker.HeightMult);
            Assert.IsTrue(aerial.HasJetpackCue);
            Assert.GreaterOrEqual(aerial.AerialPitchDeg, 10f);
            Assert.GreaterOrEqual(aerial.AerialRollMaxDeg, 12f);

            // Head hitbox scale invariance across ALL archetypes & probe neutrality
            foreach (BotArchetypeId id in Enum.GetValues(typeof(BotArchetypeId)))
            {
                var owS = ArenaGeometryPlanner.GetSilhouette(id, GameAxis.Overwatch, false);
                var valS = ArenaGeometryPlanner.GetSilhouette(id, GameAxis.Valorant, false);
                var probeS = ArenaGeometryPlanner.GetSilhouette(id, GameAxis.Overwatch, true);

                Assert.AreEqual(1.0f, owS.HeadScaleMult, 1e-6f);
                Assert.AreEqual(1.0f, valS.HeadScaleMult, 1e-6f);
                Assert.AreEqual(1.0f, probeS.WidthMult, 1e-6f);
                Assert.AreEqual(1.0f, probeS.HeightMult, 1e-6f);
                Assert.AreEqual(1.0f, probeS.DepthMult, 1e-6f);
                Assert.IsFalse(probeS.HasJetpackCue);
            }
        }
    }
}
