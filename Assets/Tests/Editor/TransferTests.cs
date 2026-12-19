using System;
using System.Collections.Generic;
using System.Linq;
using Kinesis.Core;
using NUnit.Framework;
using UnityEngine;

namespace Kinesis.Tests
{
    public class TransferTests
    {
        static readonly DateTime Start=new DateTime(2026,1,1,13,0,0,DateTimeKind.Utc);
        const SkillId Reveal=SkillId.VAL_REVEAL, Return=SkillId.OW_REACQUIRE;

        [TestCase(45,12)]
        [TestCase(65,20)]
        public void BalancedUnseenFormsHaveCompleteWindows(int duration,int count)
        {
            var fingerprints=new HashSet<string>();
            for(int i=1;i<=1000;i++)
            {
                int seed=TransferForm.Seed(i,Return);
                var form=new TransferForm(seed,duration);
                var masks=form.masks;
                Assert.AreEqual(count,masks.Length);
                Assert.AreEqual(count/2,masks.Count(x=>x.longer));
                Assert.AreEqual(.405f*count,masks.Sum(x=>x.to-x.from),.001f);
                float previous=0;
                foreach(var m in masks)
                {
                    Assert.Greater(m.from,previous);
                    Assert.Greater(m.to,m.from+.24f);
                    Assert.Less(m.to+1.15f,duration);
                    previous=m.to+1.15f;
                }
                form.Position(masks[0].from,out float x,out float z);
                Assert.True(fingerprints.Add($"{x:R}|{z:R}|{masks[1].to:R}"));
                var repeat=new TransferForm(seed,duration);
                repeat.Position(masks[0].from,out float x2,out float z2);
                Assert.AreEqual(x,x2);
                Assert.AreEqual(z,z2);
                Assert.AreEqual(masks[1].to,repeat.masks[1].to);
            }
        }

        [Test]
        public void BothSidesHaveBalancedExitsEvenWhenPlanIsReplayed()
        {
            for(int seed=1;seed<=100;seed++)
            {
                var form=new TransferForm(TransferForm.Seed(seed,Reveal),65);
                for(int batch=0;batch<4;batch++)
                {
                    var exits=Enumerable.Range(batch*12,12).Select(form.AtExit).ToArray();
                    Assert.True(exits.All(x=>Math.Abs(x.x)<=.56f && x.z>=13 && x.z<=17));
                    for(int i=1;i<12;i++) Assert.AreEqual(-exits[i-1].side,exits[i].side);
                    foreach(int sign in new[]{-1,1})
                    {
                        var side=exits.Where(x=>x.side==sign).ToArray();
                        Assert.AreEqual(6,side.Length);
                        Assert.AreEqual(2,side.Count(x=>x.wait>0));
                        Assert.AreEqual(1.1f,side.Sum(x=>x.wait),.001f);
                        Assert.AreEqual(15f,side.Average(x=>x.z),.001f);
                    }
                }
            }
        }

        [Test]
        public void ReservationSurvivesDiscardAndPreviewsAreReadOnly()
        {
            var p=new UserProfile();
            SessionPlan Plan()=>AdaptiveCoach.BuildSessionPlan(p,Start);
            int Seed(SessionPlan q)=>q.blocks.First(b=>b.role==BlockRole.TransferCheck).deterministicSeed;
            var first=Plan();
            Assert.AreEqual(Seed(first),Seed(Plan()));
            Assert.AreEqual(0,p.transferSerial);
            p.transferSerial=first.transferSerial;
            var next=Plan();
            Assert.AreNotEqual(Seed(first),Seed(next));
            Assert.AreEqual(first.sessionIndex,next.sessionIndex);
            Assert.AreEqual(first.blocks.Sum(b=>b.durationSec),next.blocks.Sum(b=>b.durationSec));
            CollectionAssert.AreEqual(first.blocks.Where(b=>b.role!=BlockRole.TransferCheck).Select(b=>b.deterministicSeed),
                next.blocks.Where(b=>b.role!=BlockRole.TransferCheck).Select(b=>b.deterministicSeed));
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(144)]
        public void FirstSecondCountsOnlySustainedFiringAndIncludesMissedReturns(int hz)
        {
            var meter=new TransferMeter();
            for(int i=0;i<12;i++)
            {
                int t=3*i;
                meter.Return(t,i%2==0);
                for(int j=0;j<=hz;j++)
                    meter.Sample(t+j/(float)hz,true,i%2==0 && j>=hz/2);
            }
            var r=meter.Finish(Return,12,45);
            Assert.True(r.complete);
            Assert.AreEqual(.25,r.primary,.0001);
            Assert.AreEqual(0,r.regularRate);
            Assert.AreEqual(.5,r.specialRate,.0001);
        }

        [TestCase("hidden")]
        [TestCase("stalled")]
        [TestCase("last")]
        public void MissingObservationsAreNotSuccesses(string kind)
        {
            var meter=new TransferMeter();
            for(int i=0;i<12;i++)
            {
                meter.Return(3*i,i%2==0);
                for(int j=0;j<=60;j++)
                {
                    if(i==11 && (kind=="stalled" && j<25 || kind=="last" && j==60)) continue;
                    meter.Sample(3*i+j/60f,kind!="hidden" || j!=30,true);
                }
            }
            Assert.False(meter.Finish(Return,12,45).complete);
        }

        [Test]
        public void AllResolvedExitsCountIncludingWithdrawalsAndAnticipations()
        {
            var meter=new TransferMeter();
            var form=new TransferForm(49,45);
            meter.EarlyClick();
            for(int i=0;i<24;i++) meter.Exit(form.AtExit(i).wait>0,i>=2,i==1);
            var r=meter.Finish(Reveal,12,45);
            Assert.True(r.complete);
            Assert.AreEqual(2,r.early);
            Assert.AreEqual(8,r.special);
            Assert.AreEqual(22f/45,r.primary,.0001f);
            Assert.AreEqual(22f/24,r.precision,.0001f);
        }

        static SessionRecord Session(UserProfile p,int day)
        {
            var plan=AdaptiveCoach.BuildSessionPlan(p,Start.AddDays(day));
            p.sessionsStarted=plan.sessionIndex;
            p.transferSerial=Math.Max(plan.transferSerial,p.transferSerial);
            var s=new SessionRecord{sessionIndex=plan.sessionIndex,trainingFocus=p.settings.trainingFocus,
                finishedPlan=true,sensVariabilityEnabled=false};
            foreach(var b in plan.blocks)
            {
                var item=new BlockResult{sessionIndex=s.sessionIndex,blockIndex=b.blockIndex,role=b.role,
                    skillId=b.skillId,durationSec=b.durationSec,sensitivity=1.6f,fov=103,seed=b.deterministicSeed,
                    challengeTier=b.challengeTier,trainingMinutes=p.settings.sessionDurationMinutes,
                    timestampTicks=Start.AddDays(day).AddMinutes(b.blockIndex).Ticks,
                    kinematics=new KinematicSummary{qualified=true,firstClicks=24,eligibleSeconds=36,
                        firstAccuracy=.8f,hitsPerSec=1.1f,timeOnTarget=.6f}};
                if(b.role==BlockRole.TransferCheck)
                {
                    bool val=b.skillId==Reveal;
                    int n=val?36:b.durationSec<60?12:20;
                    item.transfer=new TransferReading{version=1,count=n,special=val?12:n/2,
                        precision=.5f,specialRate=.5f,regularRate=.5f,complete=true,
                        primary=val?18/b.durationSec:.5f};
                }
                s.blockResults.Add(item);
            }
            return s;
        }

        [TestCase(TrainingFocus.Mixed,20,2)]
        [TestCase(TrainingFocus.Mixed,30,2)]
        [TestCase(TrainingFocus.Valorant,30,1)]
        [TestCase(TrainingFocus.Overwatch,20,1)]
        [TestCase(TrainingFocus.Mixed,12,2)]
        [TestCase(TrainingFocus.Valorant,15,1)]
        [TestCase(TrainingFocus.Mixed,11,0)]
        public void OnlyScheduledValidPairsAreSavedOnce(TrainingFocus focus,int minutes,int expected)
        {
            var p=new UserProfile();
            p.settings.trainingFocus=focus;
            p.settings.sessionDurationMinutes=p.settings.customDurationMinutes=minutes;
            p.settings.useCustomDuration=true;
            var session=Session(p,0);
            AdaptiveCoach.RecordCompletedPlan(p,session);
            AdaptiveCoach.RecordCompletedPlan(p,session);
            var copy=JsonUtility.FromJson<UserProfile>(JsonUtility.ToJson(p));
            Assert.AreEqual(expected,copy.transferVisits.Count);
            Assert.True(copy.transferVisits.All(x=>TransferStudy.Describe(copy,x.id,Start.AddDays(1)).days==1));
            Assert.False(copy.skills.Any(s=>s.validBlocks!=0 || s.retentionPairs!=0));
        }

        [TestCase("rest")]
        [TestCase("interrupted")]
        [TestCase("unchecked")]
        [TestCase("sensitivity")]
        [TestCase("fov")]
        [TestCase("duration")]
        [TestCase("anchor")]
        [TestCase("seed")]
        [TestCase("old")]
        [TestCase("trial")]
        [TestCase("nan")]
        [TestCase("experiment")]
        [TestCase("incomplete")]
        public void InterruptedOrInvalidPlansDoNotLeakIntoEvaluation(string reason)
        {
            var p=new UserProfile();
            p.settings.trainingFocus=TrainingFocus.Valorant;
            var s=Session(p,0);
            var test=s.blockResults.First(b=>b.role==BlockRole.TransferCheck);
            switch(reason)
            {
                case "rest": s.blockResults[3].pausedDuringPractice=true; break;
                case "interrupted": test.focusLostInterrupted=true; break;
                case "unchecked": s.finishedPlan=false; break;
                case "sensitivity": test.sensitivity+=.03f; break;
                case "fov": test.fov+=1; break;
                case "duration": test.durationSec-=3; break;
                case "anchor": s.blockResults[0].seed++; break;
                case "seed": test.seed++; break;
                case "old": test.transfer.version=0; break;
                case "trial": test.doseChangeSec=10; break;
                case "nan": test.transfer.precision=float.NaN; break;
                case "experiment": s.sensVariabilityEnabled=true; break;
                case "incomplete": test.transfer.count=6; break;
            }
            AdaptiveCoach.RecordCompletedPlan(p,s);
            Assert.IsEmpty(p.transferVisits);
        }

        [TestCase("flat")]
        [TestCase("joint")]
        [TestCase("reference")]
        [TestCase("context")]
        [TestCase("sameDay")]
        [TestCase("replay")]
        [TestCase("one")]
        [TestCase("conflict")]
        public void CompareOnlyDisjointCompleteSeries(string mode)
        {
            var p=new UserProfile();
            p.settings.trainingFocus=TrainingFocus.Overwatch;
            for(int i=0;i<16;i++)
            {
                var s=Session(p,mode=="sameDay"?0:i);
                var c=s.blockResults.First(x=>x.skillId==Return).transfer;
                if (i>=8 && (mode=="reference" || mode=="joint")) s.blockResults[0].kinematics.timeOnTarget=.83f;
                if (i>=8 && (mode=="context" || mode=="joint" || mode=="conflict") || i==15 && mode=="one")
                {
                    c.primary=c.precision=.69f;
                    c.regularRate=mode=="conflict"?.96f:.69f;
                    c.specialRate=mode=="conflict"?.42f:.69f;
                }
                TransferStudy.Record(p,s);
                if(i==14) Assert.False(TransferStudy.Describe(p,Return,Start.AddDays(16)).comparable);
            }
            if (mode=="replay") p.transferVisits[8]=p.transferVisits[0];
            var report=TransferStudy.Describe(p,Return,Start.AddDays(17));
            Assert.AreEqual(mode!="sameDay" && mode!="replay",report.comparable);
            Assert.AreEqual(mode=="reference" || mode=="joint",report.referenceUp);
            Assert.AreEqual(mode=="context" || mode=="joint",report.contextUp);
            Assert.False(TransferStudy.Describe(p,Reveal,Start.AddDays(17)).comparable);
            Assert.False(TransferStudy.Describe(p,Return,Start.AddDays(300)).comparable);
            p.settings.fovHorizontal=100;
            Assert.False(TransferStudy.Describe(p,Return,Start.AddDays(17)).comparable);
        }
    }
}
