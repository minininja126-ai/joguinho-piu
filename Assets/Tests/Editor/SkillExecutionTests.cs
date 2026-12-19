using System;
using System.Collections.Generic;
using NUnit.Framework;
using Kinesis.Core;

namespace Kinesis.Tests
{
    public class SkillExecutionTests
    {
        [TestCase(SkillId.VAL_MICRO_HEAD,0.05f)]
        [TestCase(SkillId.VAL_ANGLE_PEEK,0.10f)]
        [TestCase(SkillId.VAL_COUNTER_STRAFE,0.15f)]
        [TestCase(SkillId.VAL_FLICK_CONFIRM,0.20f)]
        [TestCase(SkillId.VAL_BURST_RECOIL,0.25f)]
        [TestCase(SkillId.OW_REACTIVE_STRAFE,0.30f)]
        [TestCase(SkillId.OW_SMOOTH_CONTROL,0.35f)]
        [TestCase(SkillId.OW_VERTICAL_AERIAL,0.40f)]
        [TestCase(SkillId.OW_DODGE_DUEL,0.45f)]
        [TestCase(SkillId.OW_PROJECTILE_LEAD,0.50f)]
        [TestCase(SkillId.SHARED_SWITCH_BURST,0.55f)]
        [TestCase(SkillId.SHARED_DYNAMIC_CLICK,0.60f)]
        [TestCase(SkillId.SHARED_ADS_PRECISION,0.65f)]
        public void EachOpeningUsesItsOwnExecutionMeasurement(SkillId id,float expected)
        {
            var k=new KinematicSummary{qualified=true,shots=100,kills=12,firstClicks=100,
                eligibleSeconds=40,bodyErrors=5,falseStarts=10,missingStopShots=15,dspStationaryFlicks=12,
                dspPrimaryErrorRate=0.20f,recoilViolationRate=0.25f,postReversalSeconds=10,
                postReversalAccuracy=0.70f,speedEvaluatedSeconds=20,trackingSpeedMatchShare=0.65f,
                verticalSeconds=20,verticalOutsideSeconds=8,movementChanges=4,dodgeSeconds=20,
                dodgeMissSeconds=9,leadEvaluated=20,leadOutside=10,switchWaitSeconds=22,timeouts=60,
                missingZoomShots=65,hitsPerSec=1.7f,firstAccuracy=0.8f,accuracy=0.5f,timeOnTarget=0.68f};
            var p=new UserProfile();
            var role=id==SkillId.VAL_FLICK_CONFIRM || id==SkillId.OW_REACTIVE_STRAFE ?
                BlockRole.DailyCalibration : BlockRole.SkillCheck;
            var b=new BlockResult{skillId=id,role=role,durationSec=45,sensitivity=1.6f,fov=103,kinematics=k};
            AdaptiveCoach.UpdateProfileAfterBlock(p,b,DateTime.UtcNow);
            var h=p.retentionProbes[0];
            Assert.IsTrue(h.hasSkillError);
            Assert.AreEqual(expected,h.skillErrorRate,0.0001f);
            Assert.IsTrue(SkillExecution.Latest(p,id).Contains(SkillExecution.Label(id)));
            float value=SkillCatalog.IsTrack(id) ? 0.68f : id==SkillId.SHARED_SWITCH_BURST ? 12f/45 : 1.7f;
            Assert.AreEqual(value,h.value,0.0001f);
            Assert.IsFalse(SkillExecution.TryMeasure(id,new KinematicSummary{qualified=true},out _));
            k.qualified=false;
            Assert.IsFalse(SkillExecution.TryMeasure(id,k,out _));
        }

        [Test]
        public void AllTrainingLabelsDistinctAndTransferExcluded()
        {
            var labels=new HashSet<string>();
            foreach(var id in SkillCatalog.AllSkills)
            {
                var name=SkillExecution.Label(id);
                if(id==SkillId.VAL_REVEAL || id==SkillId.OW_REACQUIRE)
                    Assert.AreEqual("",name);
                else Assert.IsTrue(name.Length>0 && labels.Add(name));
            }
            Assert.AreEqual(13,labels.Count);
        }

        [Test]
        public void EventFlagsAndUnobservedProjectilePredictions()
        {
            var analyzer=new KinematicAnalyzer();
            analyzer.BeginBlock(SkillId.OW_PROJECTILE_LEAD);
            for (int i=0;i<=200;i++)
                analyzer.RecordSample(new FrameSample{time=i*0.05f});
            analyzer.RecordShot(1,false,0,0,missingStop:true);
            analyzer.RecordShot(2,false,0,0,missingZoom:true);
            analyzer.RecordProjectileShot(3,true,0.2f,0.3f);
            analyzer.RecordProjectileShot(4,false,0.5f,0.3f);
            analyzer.RecordProjectileShot(5,false,1f);
            var k=analyzer.Analyze();
            Assert.AreEqual(1,k.missingStopShots);
            Assert.AreEqual(1,k.missingZoomShots);
            Assert.AreEqual(2,k.leadEvaluated);
            Assert.AreEqual(1,k.leadOutside);
        }

        [Test]
        public void SwitchingIncludesLastUnfinishedReacquisitionAndExcludesKillShot()
        {
            var analyzer=new KinematicAnalyzer();
            analyzer.BeginBlock(SkillId.SHARED_SWITCH_BURST);
            for(int i=0;i<=200;i++) analyzer.RecordSample(new FrameSample{time=i*0.05f});
            analyzer.RecordShot(1,true,0,0);
            analyzer.RecordKill(1);
            analyzer.RecordShot(1.1f,false,0,0);
            analyzer.RecordShot(1.4f,true,0,0);
            analyzer.RecordShot(9,true,0,0);
            analyzer.RecordKill(9);
            Assert.AreEqual(1.4f,analyzer.Analyze().switchWaitSeconds,0.001f);
            Assert.AreEqual(1f,analyzer.AnalyzeSince(2).switchWaitSeconds,0.001f);
        }

        [TestCase(SkillId.OW_DODGE_DUEL)]
        [TestCase(SkillId.OW_VERTICAL_AERIAL)]
        public void TrackingUsesTimeAndExcludesOcclusion(SkillId id)
        {
            var a=new KinematicAnalyzer();
            a.BeginBlock(id);
            for(int i=0;i<=500;i++)
                a.RecordSample(new FrameSample{time=i*0.05f,hidden=i<=100,
                    targetRadiusDeg=1,pitchDeg=i<=300 ? 3 : 0,targetPitchDeg=0,
                    lateralSpeed=i<=400 ? 1 : 0,isOnTarget=i>200});
            var k=a.Analyze();
            if(id==SkillId.OW_VERTICAL_AERIAL)
            {
                Assert.AreEqual(20,k.verticalSeconds,0.001f);
                Assert.AreEqual(10,k.verticalOutsideSeconds,0.001f);
            }
            else
            {
                Assert.AreEqual(15,k.dodgeSeconds,0.001f);
                Assert.AreEqual(5,k.dodgeMissSeconds,0.001f);
            }
        }
    }
}
