using System;
using System.Linq;
using Kinesis.Core;
using NUnit.Framework;

namespace Kinesis.Tests
{
    public class SpacingTests
    {
        static readonly DateTime Start=new DateTime(2026,1,1,12,0,0,DateTimeKind.Utc);

        // Disjoint visits, no interval between successive pairs is eligible.
        // Alternate which type occurred first in each comparison.
        private static DateTime AddHistory(UserProfile p,SkillId id,int length=12,float loss=.12f,int days=2)
        {
            bool daily=id==SkillId.VAL_FLICK_CONFIRM || id==SkillId.OW_REACTIVE_STRAFE;
            bool track=SkillCatalog.IsTrack(id);
            DateTime end=Start;
            for (int i=0;i<length;i++)
            {
                bool longer=(i%4==0 || i%4==3);
                for (int j=0;j<2;j++)
                {
                    float drop=longer && j==1?loss:0;
                    int index=i*3+i/4+1+j;
                    end=Start.AddDays(i*8+j*(longer?days:1));
                    var h=new RetentionProbeRecord {skillId=id,sessionIndex=index,protocol=AdaptiveCoach.Protocol,
                        role=daily ? BlockRole.DailyCalibration : BlockRole.SkillCheck, spacingVersion=1,spacingMinutes=30,
                        activeSeconds=daily?65:45,adsScale=1,focus=TrainingFocus.Mixed,sensitivity=1.6f,fov=103,
                        timestampTicks=end.Ticks,spacingEndTicks=end.AddMinutes(20).Ticks,
                        value=(track?.62f:1)-drop,accuracy=(track?.62f:.85f)-drop*.5f,
                        observations=40,hasSkillError=true,skillErrorRate=.12f+drop,
                        planVerified=true,doseCoreBlocks=1,planSeconds=90,exposureSeconds=index*90,
                        spacingClosing=daily?1:0};
                    p.retentionProbes.Add(h);
                    p.sessionsStarted=index;
                }
            }
            return end.AddDays(days);
        }

        [TestCase(21.99,-1)]
        [TestCase(22,0)]
        [TestCase(35.99,0)]
        [TestCase(36,1)]
        [TestCase(60,2)]
        [TestCase(108,3)]
        [TestCase(180,3)]
        [TestCase(180.01,-1)]
        public void BandBoundaries(double gap,int expected)
        {
            Assert.AreEqual(expected,SpacingCoach.Band(gap));
            Assert.AreEqual(-1,SpacingCoach.Band(double.NaN));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        [TestCase(8)]
        [TestCase(9)]
        [TestCase(10)]
        [TestCase(11)]
        [TestCase(12)]
        public void RepeatedLossRequiresSameSkillAndObservedInterval(int code)
        {
            var id=(SkillId)code;
            var p=new UserProfile();
            var now=AddHistory(p,id);
            var report=SpacingCoach.Describe(p,id,now);
            Assert.AreEqual(6,report.bands[0].count);
            Assert.AreEqual(6,report.bands[1].matches);
            Assert.True(report.due,id.ToString());
            Assert.False(SpacingCoach.Describe(p,id,now.AddDays(-1)).due);
            Assert.False(SpacingCoach.Describe(p,id,now.AddDays(2)).due);
            Assert.False(SpacingCoach.Describe(p,id,now.AddHours(9)).due);
            Assert.False(SpacingCoach.Describe(p,id,now.AddDays(35)).bands[1].repeatedLoss);
            Assert.AreEqual(0,SpacingCoach.Describe(p,id,now.AddDays(181)).visits);
            Assert.AreEqual(0,SpacingCoach.Describe(p,SkillId.VAL_REVEAL,now).visits);
            Assert.AreEqual(0,SpacingCoach.Describe(p,SkillId.OW_REACQUIRE,now).visits);
            Assert.False(SpacingCoach.Describe(p,(SkillId)((code+1)%13),now).due);
        }

        [TestCase("sensitivity")]
        [TestCase("focus")]
        [TestCase("zoom")]
        [TestCase("fov")]
        [TestCase("rest")]
        [TestCase("old")]
        [TestCase("varied")]
        [TestCase("short")]
        [TestCase("exposure")]
        [TestCase("dose")]
        [TestCase("tier")]
        [TestCase("warmup")]
        [TestCase("clock")]
        [TestCase("intervening")]
        [TestCase("invalid")]
        [TestCase("disabled")]
        [TestCase("experiment")]
        [TestCase("morePractice")]
        public void ExclusionsDoNotGenerateAPreference(string why)
        {
            var p=new UserProfile();
            var id=SkillId.SHARED_ADS_PRECISION;
            DateTime now=AddHistory(p,id);
            var h=p.retentionProbes[0];
            switch (why)
            {
                case "sensitivity": h.sensitivity+=.002f; break;
                case "focus": h.focus=TrainingFocus.Overwatch; break;
                case "zoom": h.adsScale+=.05f; break;
                case "fov": h.fov=100; break;
                case "rest": h.restModified=true; break;
                case "old": h.spacingVersion=0; break;
                case "varied": h.varied=true; break;
                case "short": h.spacingMinutes=20; break;
                case "exposure": h.exposureSeconds+=20; break;
                case "dose": h.doseArmSec=10; break;
                case "tier": h.planTier=ChallengeTier.Easy; break;
                case "warmup": h.spacingWarmupSec+=6; break;
                case "clock": h.timestampTicks-=TimeSpan.FromHours(5).Ticks; break;
                case "intervening": p.sessionsStarted++; break;
                case "invalid": h.value=float.NaN; break;
                case "disabled": p.settings.disableSpacingPriority=true; break;
                case "experiment": p.settings.allowSensVariability=true; break;
                case "morePractice": p.GetSkill(id).lastPracticedTicks=now.AddHours(-1).Ticks; break;
            }
            Assert.False(SpacingCoach.Describe(p,id,now).due);
        }

        [Test]
        public void EarliestPossibleDecisionAndNegativeControls()
        {
            var id=SkillId.VAL_MICRO_HEAD;
            var p=new UserProfile();
            DateTime now=AddHistory(p,id,11);
            Assert.False(SpacingCoach.Describe(p,id,now).due);
            p=new UserProfile();
            now=AddHistory(p,id,12,0);
            p.retentionProbes.Last().value=.7f;
            Assert.False(SpacingCoach.Describe(p,id,now).due);
            p=new UserProfile();
            now=AddHistory(p,id);
            foreach(var h in p.retentionProbes) h.hasSkillError=false;
            Assert.False(SpacingCoach.Describe(p,id,now).due);
            p=new UserProfile();
            now=AddHistory(p,id);
            foreach(var h in p.retentionProbes) if(h.value<1) h.accuracy=.96f;
            Assert.False(SpacingCoach.Describe(p,id,now).due);
        }

        [Test]
        public void DistinguishesWarmupFromLongerTermChange()
        {
            var p=new UserProfile();
            var id=SkillId.VAL_FLICK_CONFIRM;
            DateTime now=AddHistory(p,id,12,0);
            foreach(var h in p.retentionProbes) h.spacingClosing=1.35f;
            var r=SpacingCoach.Describe(p,id,now);
            Assert.True(r.hasClosing);
            Assert.AreEqual(.35f,r.lastWithin,.001);
            Assert.AreEqual(0,r.lastChange,.001);
            Assert.False(r.due);
        }

        [Test]
        public void ConfoundedDailySeedPhaseIsNotEvidence()
        {
            var p=new UserProfile();
            var id=SkillId.VAL_FLICK_CONFIRM;
            DateTime now=AddHistory(p,id);
            for (int i=0;i<p.retentionProbes.Count;i++)
                p.retentionProbes[i].sessionIndex=(i/2)*3+1+i%2;
            p.sessionsStarted=p.retentionProbes.Last().sessionIndex;
            var r=SpacingCoach.Describe(p,id,now);
            Assert.AreEqual(6,r.bands[1].matches);
            Assert.False(r.bands[1].repeatedLoss);
            Assert.False(r.due);
        }

        [Test]
        public void NoIndependentWeekdayVariationNoPriority()
        {
            var p=new UserProfile();
            var id=SkillId.VAL_MICRO_HEAD;
            DateTime now=AddHistory(p,id);
            for(int i=0;i<p.retentionProbes.Count;i++)
            {
                var h=p.retentionProbes[i];
                long shift=TimeSpan.FromDays(i/2).Ticks;
                h.timestampTicks-=shift;
                h.spacingEndTicks-=shift;
            }
            var r=SpacingCoach.Describe(p,id,now.AddDays(-11));
            Assert.True(r.bands[1].calendarConflict);
            Assert.False(r.due);
        }

        [Test]
        public void NoPoolingAndPlannerPreservesTimingProbesAndLevel()
        {
            var p=new UserProfile();
            var id=SkillId.VAL_FLICK_CONFIRM;
            DateTime now=AddHistory(p,id);
            AddHistory(p,SkillId.OW_REACTIVE_STRAFE,12,0);
            p.sessionsStarted=p.retentionProbes.Last().sessionIndex;
            Assert.True(SpacingCoach.Describe(p,id,now).due);
            Assert.False(SpacingCoach.Describe(p,SkillId.OW_REACTIVE_STRAFE,now).due);
            p.settings.fixedPracticeTime=true;
            foreach(var s in SkillCatalog.AllSkills)
            {
                p.GetSkill(s).validBlocks=6;
                p.GetSkill(s).lastValidTicks=now.AddDays(-2).Ticks;
            }
            var baseline=p.GetSkill(id).diffVec.Composite;
            var plan=AdaptiveCoach.BuildSessionPlan(p,now);
            p.settings.disableSpacingPriority=true;
            var control=AdaptiveCoach.BuildSessionPlan(p,now);
            Assert.True(plan.blocks.Exists(b=>b.skillId==id && b.role==BlockRole.AdaptiveCore));
            Assert.Greater(plan.blocks.FindAll(b=>b.skillId==id && b.role==BlockRole.AdaptiveCore).Count,
                control.blocks.FindAll(b=>b.skillId==id && b.role==BlockRole.AdaptiveCore).Count);
            Assert.AreEqual(baseline,p.GetSkill(id).diffVec.Composite);
            Assert.AreEqual(control.blocks.Count,plan.blocks.Count);
            for(int i=0;i<plan.blocks.Count;i++)
            {
                var a=control.blocks[i];
                var b=plan.blocks[i];
                Assert.AreEqual(a.durationSec,b.durationSec);
                Assert.AreEqual(a.role,b.role);
                if (!a.isStandardizedProbe) continue;
                Assert.AreEqual(a.skillId,b.skillId);
                Assert.AreEqual(a.deterministicSeed,b.deterministicSeed);
                Assert.AreEqual(a.initialDifficulty,b.initialDifficulty);
            }
        }

        [Test]
        public void ReadsFiveDayReturnsWithoutChangingTheExistingDelayedStudy()
        {
            var p=new UserProfile();
            var id=SkillId.VAL_MICRO_HEAD;
            for(int i=0;i<2;i++)
            {
                var now=Start.AddDays(i*5);
                var session=new SessionRecord{sessionIndex=i+1,finishedPlan=true,sensVariabilityEnabled=false};
                var test=new BlockResult {role=BlockRole.SkillCheck,sessionIndex=i+1,skillId=id,trainingMinutes=20,
                    durationSec=45,sensitivity=1.6f,fov=103,timestampTicks=now.Ticks,
                    kinematics=new KinematicSummary {qualified=true,shots=80,firstClicks=70,firstAccuracy=.82f,hitsPerSec=1-.05f*i}};
                session.blockResults.Add(test);
                AdaptiveCoach.UpdateProfileAfterBlock(p,test,now);
                if (i==0)
                {
                    var practice=new BlockResult{role=BlockRole.AdaptiveCore,blockIndex=1,sessionIndex=i+1,skillId=id,
                        durationSec=90,sensitivity=1.6f,fov=103,timestampTicks=now.AddMinutes(8).Ticks,
                        kinematics=new KinematicSummary{qualified=true,shots=100,firstClicks=80,successRate=.80f}};
                    session.blockResults.Add(practice);
                    AdaptiveCoach.UpdateProfileAfterBlock(p,practice,now.AddMinutes(8));
                }
                AdaptiveCoach.RecordCompletedPlan(p,session);
                p.sessionsStarted=i+1;
            }
            p.settings.sessionDurationMinutes=20;
            var latest=p.retentionProbes.Last();
            Assert.False(latest.delayed);
            Assert.False(latest.responseVerified);
            Assert.AreEqual(0,p.GetSkill(id).retentionPairs);
            var report=SpacingCoach.Describe(p,id,Start.AddDays(6));
            Assert.AreEqual(1,report.bands[3].count);
            Assert.AreEqual(-.05f,report.lastChange,.001);
            Assert.False(report.hasClosing);
            Assert.False(report.due);
        }
    }
}
