using System;
using System.IO;
using System.Reflection;
using Kinesis.Core;
using NUnit.Framework;
using UnityEngine;

namespace Kinesis.Tests
{
    public sealed class StudyLossAuditTests
    {
        static IndividualRun Example(int direction = 1, bool losses = false)
        {
            var now = new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
            var run = new IndividualRun { version = IndividualStudy.Version, protocol = AdaptiveCoach.Protocol,
                status = StudyStatus.Closed, target = SkillId.OW_REACTIVE_STRAFE, visits = 33,
                start = now.Ticks, ended = now.AddDays(32).Ticks };
            for (int i=0; i<32; i++)
            {
                bool live = i%8 < 4;
                var open = now.AddDays(i);
                run.days.Add(new StudyDay {
                    session=i+1, visit=i+1, phase=i%4, blocks=1, changes=live ? 2 : 0,
                    openTicks=open.Ticks, closeTicks=open.AddMinutes(20).Ticks, returnTicks=open.AddDays(1).Ticks,
                    arm=live ? StudyArm.Live : StudyArm.Stable, planned=90, practice=90,
                    outcome=losses && (i==4 || i==8) ? StudyOutcome.OutsideWindow : StudyOutcome.Measured,
                    baseline=.5f, follow=live ? .5f + direction*.15f : .5f, accuracy=.8f, followAccuracy=.8f
                });
            }
            return run;
        }

        [Test]
        public void SameCountsDoNotLinkTwoDifferentDecisions()
        {
            var first = IndividualAnalysis.Describe(Example());
            var other = Example(-1);
            Assert.AreEqual(StudyArm.Live,first.favored);
            Assert.AreEqual(StudyArm.Stable,IndividualAnalysis.Describe(other).favored);
            var report = IndividualSensitivity.Analyze(other,first);
            Assert.AreEqual(StudyArm.Stable,report.official.favored);
            Assert.AreEqual(report.observedDifference,report.official.difference);
        }

        [TestCase("changes")]
        [TestCase("ticks")]
        [TestCase("missingBaseline")]
        [TestCase("phase")]
        public void RejectImpossibleRecords(string issue)
        {
            var run = Example(1,true);
            if (issue=="changes") run.days[0].changes=-1;
            if (issue=="ticks")
            {
                var d=run.days[0];
                d.closeTicks=DateTime.MaxValue.Ticks;
                d.returnTicks=d.closeTicks+TimeSpan.TicksPerDay;
            }
            if (issue=="missingBaseline") run.days[4].baseline=float.NaN;
            if (issue=="phase") run.days[2].phase=3;
            var report=IndividualSensitivity.Analyze(run);
            Assert.AreEqual(SensitivityAvailability.CorruptedData,report.availability);
            Assert.IsFalse(report.scenariosComputed);
        }

        [Test]
        public void GridCrossingWithNegativeAdvantageIsNotAnExactTie()
        {
            var run=Example(1,true);
            foreach(var d in run.days)
                if (d.arm==StudyArm.Live) d.follow=.51f;
            run.days[0].follow=.515f;
            var report=IndividualSensitivity.Analyze(run);
            // Live mean = 31/30, Stable mean = 0. Each arm loses 1/16 of delta.
            Assert.AreEqual(8.5,report.zeroOrReversal.delta);
            Assert.AreEqual(-7.0/240,report.deltaGrid[17].alignedAdvantage,1e-12);
            string summary=IndividualSensitivity.FormatUiSummaryPt(report,run.target);
            StringAssert.DoesNotContain("zera em", summary);
            StringAssert.Contains("inversão em Δ = 8,5", summary);
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void AsymmetricLossesMatchDirectCompletionOfAllDraws(int sign)
        {
            var run=Example(sign);
            // 11 vs 21 draws with 1 vs 3 losses. Mix actual scores within each arm.
            for (int i=0; i<32; i++)
            {
                var d=run.days[i];
                bool live=i%3==0;
                d.arm=live ? StudyArm.Live : StudyArm.Stable;
                d.changes=live ? 1 : 0;
                d.follow=.5f + sign * (live ? (i%2==0 ? .08f : .19f) : (i%2==0 ? .03f : -.02f));
                if (i==0 || i==1 || i==2 || i==5)
                {
                    d.outcome=StudyOutcome.Interrupted;
                    d.returnTicks=d.closeTicks=0;
                    d.follow=0;
                }
            }
            var report=IndividualSensitivity.Analyze(run);
            Assert.AreEqual(81,report.deltaGrid.Count);
            Assert.AreEqual(10,report.liveCounts.measured);
            Assert.AreEqual(18,report.stableCounts.measured);
            // Live retains five 8s and five 19s. Stable retains nine 3s and nine -2s.
            for(int j=0; j<=80; j++)
            {
                double live=(135+Math.Max(-20,13.5-j*.5))/11;
                double stable=(9+3*Math.Min(20,.5+j*.5))/21;
                Assert.AreEqual(sign*(live-stable),report.deltaGrid[j].signedDifference,1e-12,"step "+j);
            }
            Assert.AreEqual(report.official.worstMargin,report.atMaxDelta.alignedAdvantage,1e-12);
        }

        [Test]
        public void ExportDoesNotOverwriteAnUnrelatedTemporaryFile()
        {
            var p=new UserProfile();
            var run=Example();
            p.individualRuns.Add(run);
            string dir=Path.Combine(Path.GetTempPath(),"kinesis-audit-"+Guid.NewGuid().ToString("N"));
            try
            {
                var repo=new ProfileRepository(dir);
                string tmp=Path.Combine(dir,"sensibilidade_"+run.start+".json.tmp");
                File.WriteAllText(tmp,"other operation");
                var result=repo.ExportStudyDetailed(p);
                Assert.IsTrue(result.studyWritten && result.sensitivityWritten);
                Assert.IsTrue(File.Exists(tmp));
                Assert.AreEqual("other operation",File.ReadAllText(tmp));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }

        // Use the runtime tab and fonts. The editor tests only reference the Core assembly.
        [TestCase("corrupt")]
        [TestCase("pending")]
        [TestCase("waiting")]
        [TestCase("nullDays")]
        [TestCase("flick")]
        [TestCase("track")]
        public void StudyPanel(string mode)
        {
            var run=Example(1,true);
            if (mode=="corrupt") run.days[4].outcome=(StudyOutcome)99;
            if (mode=="pending" || mode=="waiting")
            {
                run.status=StudyStatus.Active;
                run.start=DateTime.UtcNow.Ticks;
                run.Last.outcome=mode=="pending" ? StudyOutcome.Started : StudyOutcome.Awaiting;
                run.Last.closeTicks=DateTime.UtcNow.Ticks;
            }
            if (mode=="nullDays") run.days=null;
            if (mode=="flick") run.target=SkillId.VAL_FLICK_CONFIRM;
            var p=new UserProfile();
            p.individualRuns.Add(run);
            var type=Type.GetType("Kinesis.UI.AppUI, Assembly-CSharp",true);
            var fonts=Type.GetType("Kinesis.UI.UIStyleKit, Assembly-CSharp",true);
            const BindingFlags flags=BindingFlags.NonPublic | BindingFlags.Instance;
            var host=new GameObject("StudyPanelAudit",typeof(RectTransform));
            try
            {
                var rt=(RectTransform)host.transform;
                rt.sizeDelta=new Vector2(1920*.88f,1080*.68f);
                var ui=host.AddComponent(type);
                type.GetField("_profile",flags).SetValue(ui,p);
                type.GetField("_font",flags).SetValue(ui,fonts.GetProperty("BodyFont").GetValue(null));
                type.GetField("_semiBoldFont",flags).SetValue(ui,fonts.GetProperty("SemiBoldFont").GetValue(null));
                type.GetMethod("BuildIndividualTab",flags).Invoke(ui,new object[]{rt});
                type.GetMethod("ShowIndividual",flags).Invoke(ui,null);
                object Label(string name) => type.GetField("_study"+name,flags).GetValue(ui);
                string Read(string name) => (string)Label(name).GetType().GetProperty("text").GetValue(Label(name));
                if (mode=="corrupt" || mode=="nullDays")
                {
                    StringAssert.DoesNotContain("Sinal favorável",Read("Value"));
                    StringAssert.DoesNotContain("Ganho médio",Read("Data"));
                    return;
                }
                if (mode=="pending" || mode=="waiting")
                {
                    StringAssert.Contains("Perdas   2",Read("Value"));
                    StringAssert.DoesNotContain("Limite de p",Read("Data"));
                    return;
                }
                StringAssert.Contains(IndividualAnalysis.Describe(run).reason,Read("Value"));
                foreach (var name in new[]{"Value","Data","Advice"})
                {
                    var label=Label(name);
                    var rect=((RectTransform)((Component)label).transform).rect;
                    float needed=(float)label.GetType().GetProperty("preferredHeight").GetValue(label);
                    Assert.Greater(needed,0,name);
                    Assert.LessOrEqual(needed,rect.height+1,name+" text clipped");
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(host); }
        }
    }
}
