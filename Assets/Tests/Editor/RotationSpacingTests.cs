using System;
using System.Linq;
using Kinesis.Core;
using NUnit.Framework;
using UnityEngine;

namespace Kinesis.Tests
{
    public class RotationSpacingTests
    {
        const SkillId Micro=SkillId.VAL_MICRO_HEAD;
        static readonly DateTime Epoch=new DateTime(2026,1,1,12,0,0,DateTimeKind.Utc);

        // Baseline already low after absence. The short gap recovers more,
        // but the long return has not fallen from its own baseline.
        static UserProfile History(out DateTime now,SkillId id=Micro,int count=6,int stride=19,float amount=.12f)
        {
            var p=new UserProfile();
            p.settings.sessionDurationMinutes=20;
            var list=AdaptiveCoach.DoseFocusChoices(TrainingFocus.Mixed);
            int position=list.IndexOf(id)<6?2:3;
            bool track=SkillCatalog.IsTrack(id);
            for (int i=0;i<count;i++)
            for (int j=0;j<2;j++)
            {
                bool longer=i==0 || (i%2==1 && i>1);
                float loss=j==0 || longer ? amount : 0;
                int index=2+i*(stride==19?15:3)+j;
                var time=Epoch.AddDays(i*stride+j*(longer?2:1));
                p.retentionProbes.Add(new RetentionProbeRecord {
                    skillId=id,role=BlockRole.SkillCheck,sessionIndex=index,checkPosition=position,
                    timestampTicks=time.Ticks,spacingEndTicks=time.AddMinutes(12).Ticks,
                    focus=TrainingFocus.Mixed,protocol=AdaptiveCoach.Protocol,spacingVersion=1,
                    spacingMinutes=20,sensitivity=1.6f,fov=103,adsScale=1,observations=60,
                    value=(track?.65f:1)-loss,accuracy=.84f-loss*.3f,activeSeconds=45,
                    hasSkillError=true,skillErrorRate=.12f+loss,planVerified=true,
                    planSeconds=90,doseCoreBlocks=1,exposureSeconds=index*90});
                p.sessionsStarted=index;
            }
            now=new DateTime(p.retentionProbes.Last().timestampTicks,DateTimeKind.Utc).AddDays(2);
            return p;
        }

        [Test]
        public void AllElevenSkillsAreIndependentAndOnlyReceiveALightPriority()
        {
            var choices=AdaptiveCoach.DoseFocusChoices(TrainingFocus.Mixed);
            Assert.AreEqual(11,choices.Count);
            foreach(var id in choices)
            {
                var p=History(out var now,id);
                var r=SpacingCoach.Describe(p,id,now);
                Assert.AreEqual(3,r.bands[1].earlySupport,id.ToString());
                Assert.False(r.bands[1].repeatedLoss);
                Assert.True(r.due,id.ToString());
                Assert.AreEqual(1.2f,r.Bonus);
                Assert.AreEqual(p.retentionProbes.Last().timestampTicks,r.signalTicks);
                Assert.False(SpacingCoach.Describe(p,SkillId.VAL_FLICK_CONFIRM,now).due);
                Assert.False(SpacingCoach.Describe(p,choices.First(s=>s!=id),now).due);
                Assert.False(SpacingCoach.Describe(p,id,now.AddDays(-1)).due);
                Assert.AreEqual(0,SpacingCoach.Describe(p,id,now.AddDays(20)).bands[1].provisionalTicks);
            }
        }

        [Test]
        public void FrequentTestingNeedsAnotherReplication()
        {
            var p=History(out var now,Micro,6,8);
            var r=SpacingCoach.Describe(p,Micro,now);
            Assert.True(r.bands[1].frequent);
            Assert.False(r.due);
            p=History(out now,Micro,8,8);
            Assert.True(SpacingCoach.Describe(p,Micro,now).due);
        }

        [TestCase("fewer")]
        [TestCase("oneBadDay")]
        [TestCase("trade")]
        [TestCase("tier")]
        [TestCase("dose")]
        [TestCase("error")]
        [TestCase("noise")]
        [TestCase("tiny")]
        [TestCase("clock")]
        [TestCase("settings")]
        [TestCase("position")]
        [TestCase("missing")]
        [TestCase("experiment")]
        [TestCase("disabled")]
        [TestCase("unverified")]
        [TestCase("otherPractice")]
        public void NoEarlyReviewWhenEvidenceIsWeakOrConfounded(string why)
        {
            var p=History(out var now,Micro,why=="fewer"?5:6,19,why=="tiny"?.02f:.12f);
            var last=p.retentionProbes.Last();
            switch(why)
            {
                case "oneBadDay": foreach(var h in p.retentionProbes) if(h!=last) h.value=1; break;
                case "trade": last.accuracy=.98f; break;
                case "tier": case "dose": case "clock":
                    for(int i=0;i<p.retentionProbes.Count;i+=2)
                    {
                        var h=p.retentionProbes[i];
                        var b=p.retentionProbes[i+1];
                        if(b.value>=1) continue;
                        if(why=="tier") h.planTier=ChallengeTier.Easy;
                        if(why=="dose") h.doseArmSec=10;
                        if(why=="clock") { b.timestampTicks+=TimeSpan.FromHours(3).Ticks; b.spacingEndTicks+=TimeSpan.FromHours(3).Ticks; }
                    }
                    break;
                case "error": foreach(var h in p.retentionProbes) h.skillErrorRate=.1f; break;
                case "noise": last.value=1.02f; break;
                case "settings": p.settings.owSensitivity+=.03f; break;
                case "position": p.retentionProbes[0].checkPosition=1; break;
                case "missing": last.hasSkillError=false; break;
                case "experiment": p.settings.allowSensVariability=true; break;
                case "disabled": p.settings.disableSpacingPriority=true; break;
                case "unverified": p.retentionProbes[0].spacingVersion=0; break;
                case "otherPractice": p.GetSkill(Micro).lastPracticedTicks=now.AddHours(-1).Ticks; break;
            }
            Assert.AreEqual(0,SpacingCoach.Describe(p,Micro,now).Bonus);
        }

        [TestCase("ok")]
        [TestCase("pause")]
        [TestCase("interrupted")]
        [TestCase("variation")]
        [TestCase("used")]
        [TestCase("later")]
        [TestCase("settings")]
        public void PracticeCanOnlyStartAClockAndCannotCountAsEvidence(string why)
        {
            var p=History(out var now);
            var signal=SpacingCoach.Describe(p,Micro,now).signalTicks;
            var b=new BlockResult{skillId=Micro,sessionIndex=++p.sessionsStarted,trainingMinutes=20,
                role=BlockRole.AdaptiveCore,sensitivity=1.6f,fov=103,durationSec=90,timestampTicks=now.Ticks,
                spacingSignalTicks=why=="used"?signal:0,pausedDuringPractice=why=="pause",
                kinematics=new KinematicSummary{qualified=true,successRate=.8f,shots=20}};
            var session=new SessionRecord{sessionIndex=b.sessionIndex,finishedPlan=why!="interrupted",
                sensVariabilityEnabled=why=="variation",trainingFocus=TrainingFocus.Mixed};
            AdaptiveCoach.UpdateProfileAfterBlock(p,b,now);
            session.blockResults.Add(b);
            AdaptiveCoach.RecordCompletedPlan(p,session);
            if(why=="later") p.sessionsStarted++;
            if(why=="settings") p.settings.fovHorizontal=110;
            var restored=JsonUtility.FromJson<UserProfile>(JsonUtility.ToJson(p));
            var r=SpacingCoach.Describe(restored,Micro,now.AddDays(2));
            Assert.AreEqual(12,restored.retentionProbes.Count);
            Assert.AreEqual(why=="settings"?0:12,r.visits);
            Assert.AreEqual(why=="settings"?0:3,r.bands[1].count);
            Assert.AreEqual(why=="ok",r.due);
            Assert.AreEqual(why=="used"?signal:0,restored.GetSkill(Micro).spacingSignalUsed);
        }

        [Test]
        public void EvenSixContrastsCannotIdentifyATimeOfDayEffect()
        {
            var p=History(out var now,Micro,12,8);
            foreach(var h in p.retentionProbes)
            {
                if(h.sessionIndex%3==2)
                {
                    h.value=1;
                    h.accuracy=.84f;
                    h.skillErrorRate=.12f;
                }
            }
            Assert.True(SpacingCoach.Describe(p,Micro,now).bands[1].repeatedLoss);
            foreach(var h in p.retentionProbes)
                if(h.value<1)
                {
                    h.timestampTicks+=TimeSpan.FromHours(3).Ticks;
                    h.spacingEndTicks+=TimeSpan.FromHours(3).Ticks;
                }
            var r=SpacingCoach.Describe(p,Micro,now.AddHours(3));
            Assert.False(r.bands[1].repeatedLoss);
            Assert.False(r.due);
        }

        [Test]
        public void PreviewDoesNotConsumeSignalOrAlterStandardChecks()
        {
            var p=History(out var now);
            p.settings.fixedPracticeTime=true;
            foreach(var id in SkillCatalog.AllSkills) p.GetSkill(id).lastValidTicks=now.AddDays(-2).Ticks;
            var first=AdaptiveCoach.BuildSessionPlan(p,now);
            var second=AdaptiveCoach.BuildSessionPlan(p,now);
            var reviewed=first.blocks.First(b=>b.skillId==Micro && b.role==BlockRole.AdaptiveCore);
            Assert.Greater(reviewed.spacingSignalTicks,0);
            Assert.AreEqual(0,p.GetSkill(Micro).spacingSignalUsed);
            CollectionAssert.AreEqual(first.blocks.Select(b=>b.skillId),second.blocks.Select(b=>b.skillId));
            p.settings.disableSpacingPriority=true;
            var control=AdaptiveCoach.BuildSessionPlan(p,now);
            Assert.False(control.blocks.Any(b=>b.spacingSignalTicks!=0));
            CollectionAssert.AreEqual(first.blocks.Select(b=>b.durationSec),control.blocks.Select(b=>b.durationSec));
            CollectionAssert.AreEqual(first.blocks.Where(b=>b.isStandardizedProbe).Select(b=>b.deterministicSeed),
                control.blocks.Where(b=>b.isStandardizedProbe).Select(b=>b.deterministicSeed));
        }
    }
}
