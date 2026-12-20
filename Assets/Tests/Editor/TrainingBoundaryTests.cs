using System;
using System.Collections;
using System.Reflection;
using Kinesis.Core;
using NUnit.Framework;
using UnityEngine;

namespace Kinesis.Tests
{
    public class TrainingBoundaryTests
    {
        private static KinematicAnalyzer ProjectileBlock()
        {
            var a = new KinematicAnalyzer();
            a.BeginBlock(SkillId.OW_PROJECTILE_LEAD);
            for (int i = 0; i <= 600; i++) a.RecordSample(new FrameSample { time = i / 10f });
            return a;
        }

        [Test]
        public void LateTimeoutStaysInLaunchQuarterAndNextOpenWindow()
        {
            var a = ProjectileBlock();
            for (int i = 0; i < 60; i++)
            {
                if (i == 14) continue;
                a.RecordProjectileShot(i, true, 0, 1);
                if (i == 15)
                {
                    // The hit at 15 resolved first. Defer it until the shot at 14 resolves.
                    Assert.AreEqual(14, a.AnalyzeProjectileWindow(0, 14).shots);
                    a.RecordProjectileShot(14, false, 2, 1);
                    var next = a.AnalyzeProjectileWindow(14, 16);
                    Assert.AreEqual(2, next.shots);
                    Assert.AreEqual(1, next.hits);
                }
            }
            var reading = a.AnalyzeRecovery(60);
            Assert.IsTrue(reading.measured);
            Assert.AreEqual(29f / 30, reading.earlyOutput, 0.0001f);
            Assert.AreEqual(1, reading.lateOutput, 0.0001f);
            Assert.AreEqual(60, a.Analyze().shots);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PendingAtDeadlineCountsOnceOnlyOnNormalFinish(bool completed)
        {
            // Gameplay is in Assembly-CSharp, outside the Core test assembly.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var drill = Type.GetType("Kinesis.Gameplay.DrillController, Assembly-CSharp", true);
            var projectile = Type.GetType("Kinesis.Gameplay.ProjectileShot, Assembly-CSharp", true);
            var host = new GameObject("Drill");
            var ball = new GameObject("Pending", typeof(MeshRenderer));
            try
            {
                var controller = host.AddComponent(drill);
                var shot = ball.AddComponent(projectile);
                projectile.GetField("_visRenderer", flags).SetValue(shot, ball.GetComponent<MeshRenderer>());
                projectile.GetMethod("Launch").Invoke(shot, new object[] {
                    Vector3.zero, Vector3.forward, 20f, 0f, 60f, 2f, 1f, null, null, true
                });
                var pending = (IList)drill.GetField("_projectiles", flags).GetValue(controller);
                pending.Add(shot);
                var a = (KinematicAnalyzer)drill.GetField("_analyzer", flags).GetValue(controller);
                a.BeginBlock(SkillId.OW_PROJECTILE_LEAD);
                for (int i = 0; i <= 60; i++) a.RecordSample(new FrameSample {time = i});
                var clear = drill.GetMethod("ClearBots", flags);
                clear.Invoke(controller, new object[] {completed});
                clear.Invoke(controller, new object[] {completed});
                Assert.IsEmpty(pending);
                Assert.IsFalse(ball.activeSelf);
                var k = a.Analyze();
                Assert.AreEqual(completed ? 1 : 0, k.shots);
                Assert.AreEqual(k.shots, drill.GetField("_totalShots", flags).GetValue(controller));
                Assert.AreEqual(k.shots, k.leadOutside);
                Assert.AreEqual(0, k.hits);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(ball);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CancelSweepPreservesCompletedReadingsUntilReset()
        {
            var cal = new DpiCalibrator();
            cal.BeginSweep(10);
            cal.AddRawDelta(3150, 0);
            Assert.IsTrue(cal.FinishSweep().valid);
            float mean = cal.MeanMeasuredDpi;
            cal.BeginSweep(10);
            cal.AddRawDelta(500, 10);
            cal.CancelSweep();
            cal.CancelSweep();
            Assert.IsFalse(cal.IsRecording);
            Assert.AreEqual(0, cal.LiveCounts);
            Assert.AreEqual(1, cal.Sweeps.Count);
            Assert.AreEqual(mean, cal.MeanMeasuredDpi);
            cal.ResetAll();
            Assert.IsEmpty(cal.Sweeps);
        }

        [Test]
        public void RankSkipsOversizedTicksAndKeepsStandardOpening()
        {
            var rank = Type.GetType("Kinesis.UI.RankSystemUI, Assembly-CSharp", true);
            var p = new UserProfile();
            var s = p.settings;
            RetentionProbeRecord Opening(long ticks) => new RetentionProbeRecord {
                role = BlockRole.DailyCalibration, protocol = AdaptiveCoach.Protocol,
                sensitivity = s.owSensitivity, fov = s.fovHorizontal, adsScale = s.adsSensScale,
                focus = s.trainingFocus, value = 1, accuracy = 0.8f, timestampTicks = ticks
            };
            p.retentionProbes.Add(Opening(DateTime.MaxValue.Ticks + 1));
            p.retentionProbes.Add(Opening(DateTime.MaxValue.Ticks));
            var varied = Opening(DateTime.UtcNow.Ticks);
            varied.varied = true;
            p.retentionProbes.Add(varied);
            var result = rank.GetMethod("Evaluate").Invoke(null, new object[] {p});
            Assert.AreEqual(1, result.GetType().GetField("ValidRecords").GetValue(result));
        }
    }
}
