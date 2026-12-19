using System;
using Kinesis.Core;
using NUnit.Framework;

namespace Kinesis.Tests
{
    public class RecoveryTests
    {
        private static BlockSpec Practice(int i=0) => new BlockSpec
        {
            skillId=SkillId.VAL_MICRO_HEAD, role=BlockRole.AdaptiveCore,
            durationSec=96, blockIndex=i
        };

        private static BlockResult Drop(BlockSpec spec) => new BlockResult
        {
            blockIndex=spec.blockIndex, skillId=spec.skillId, role=spec.role,
            durationSec=spec.durationSec, kinematics=new KinematicSummary {qualified=true},
            recovery=new RecoveryReading {measured=true,decline=true}
        };

        private static SessionPlan Plan()
        {
            var plan = new SessionPlan();
            for (int i=0;i<13;i++) plan.blocks.Add(Practice(i));
            return plan;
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
        public void RealEventsInFourWindows(int skill)
        {
            var id = (SkillId)skill;
            var a = new KinematicAnalyzer();
            a.BeginBlock(id);
            bool track = SkillCatalog.IsTrack(id), switching = id==SkillId.SHARED_SWITCH_BURST;
            // 24 s per quarter. First half accurate. Second half degraded.
            for (int n=0;n<96;n++)
            {
                bool bad = n>=48;
                if (track || switching)
                {
                    if (switching && (!bad || n%2==0)) a.RecordKill(n+0.01f);
                    if (track) a.RecordTargetReversal(n,n%2==0 ? 1 : -1);
                    for (int j=0;j<120;j++)
                    {
                        float t=n+j/120f;
                        bool hit=!bad || j>=60;
                        a.RecordSample(new FrameSample {time=t, targetYawDeg=8*t,
                            yawDeg=bad ? 8*48 : 8*t, pitchDeg=hit ? 0 : 2,
                            lateralSpeed=n%2==0 ? 2 : -2, isFiring=true, isOnTarget=hit,
                            targetRadiusDeg=1, angularErrorDeg=hit ? 0 : 2});
                        if (j%6==0) a.RecordShot(t,hit,0,0);
                    }
                }
                else
                {
                    bool miss = bad && n%2==0;
                    a.RecordTargetSpawn(n,10,2);
                    for (int j=0;j<120;j++)
                    {
                        float u=Math.Min(1,Math.Max(0,(j/120f-.03f)/.2f));
                        float yaw=(miss ? 7 : 10)*u*u*u*(10-15*u+6*u*u);
                        a.RecordSample(new FrameSample {time=n+j/120f, yawDeg=yaw, targetYawDeg=10,
                            targetRadiusDeg=1, angularErrorDeg=10-yaw, isOnTarget=Math.Abs(yaw-10)<=1});
                    }
                    if (id==SkillId.OW_PROJECTILE_LEAD) a.RecordProjectileShot(n+.3f,!miss,miss ? 3 : 0,1);
                    else a.RecordShot(n+.3f,!miss,0,miss ? 3 : 0,bodyError:miss,invalid:miss && id!=SkillId.VAL_FLICK_CONFIRM,
                        premature:miss,missingStop:miss,missingZoom:miss,recoilViolation:miss,
                        timeout:miss && id==SkillId.SHARED_DYNAMIC_CLICK);
                }
            }
            var reading=a.AnalyzeRecovery(96);
            Assert.True(reading.measured,id.ToString());
            Assert.True(reading.decline,$"{id} output {reading.earlyOutput}/{reading.lateOutput}, error {reading.earlyError}/{reading.lateError}");
            Assert.True(a.AnalyzeRecovery(96).decline,"Scratch buffer must reset");
            StringAssert.Contains(SkillExecution.Label(id),reading.Comparison(id));
            Assert.AreEqual(track || switching ? 1920 : id==SkillId.SHARED_DYNAMIC_CLICK ? 72 : 96,a.Analyze().shots);
        }

        [Test]
        public void NoSignalWithUnstableReferenceSingleDipTradeOffMissingDataOrWrongTask()
        {
            KinematicSummary Click(int hits, int errors) => new KinematicSummary {
                qualified=true, hits=hits,shots=40,firstClicks=40,bodyErrors=errors,firstAccuracy=hits/40f};
            var good=Click(36,2);
            var bad=Click(19,16);
            bool Decline(params KinematicSummary[] q) => RecoveryCheck.Evaluate(SkillId.VAL_MICRO_HEAD,96,q).decline;
            Assert.True(Decline(good,good,bad,bad));
            Assert.False(Decline(good,good,good,bad));
            Assert.False(Decline(good,good,bad,good));
            Assert.False(Decline(good,bad,bad,bad));
            Assert.False(Decline(good,good,bad,null));
            Assert.False(Decline(good,good,bad,Click(19,2)));
            Assert.False(RecoveryCheck.Evaluate(SkillId.SHARED_ADS_PRECISION,96,new[]{good,good,bad,bad}).decline);
            bad.firstAccuracy=.99f;
            Assert.False(Decline(good,good,bad,bad));
            bad.firstAccuracy=.4f;
            bad.qualified=false;
            Assert.False(Decline(good,good,bad,bad));
            Assert.False(RecoveryCheck.Evaluate(SkillId.VAL_MICRO_HEAD,59,new[]{good,good,bad,bad}).measured);
        }

        [Test]
        public void DifficultyCannotBeAveragedAcrossAxesOrHideAnIncrease()
        {
            var d=new DifficultyVector();
            var a=new RecoveryDifficulty(100,d);
            a.Observe(0,40,d);
            var harder=d.Clone();
            harder.speedDiff+=.02f;
            harder.sizeDiff-=.04f;
            a.Observe(40,55,harder);
            a.Observe(55,100,d);
            Assert.False(a.Comparable);
            var b=new RecoveryDifficulty(100,d);
            b.Observe(0,50,d);
            d.entropyDiff-=.03f;
            b.Observe(50,100,d);
            Assert.True(b.Comparable);
        }

        [TestCase(16,0,30)]
        [TestCase(10,0,30)]
        [TestCase(7,3,27)]
        [TestCase(0,10,20)]
        public void OnlySecondsActuallyTakenComeOutOfTheFuturePause(int remaining,int advanced,int later)
        {
            var p=Plan();
            var r=new RestSchedule(p,new UserSettings());
            var first=r.Begin(Drop(p.blocks[0]));
            Assert.AreEqual(16,first.scheduledSec);
            r.Finish(remaining);
            Assert.AreEqual(advanced,first.advancedSec);
            if (advanced>0)
            {
                Assert.AreEqual(6,r.Begin(Drop(p.blocks[1])).scheduledSec);
                r.Finish(0);
            }
            Assert.AreEqual(later,r.Begin(Drop(p.blocks[5])).scheduledSec);
        }

        [Test]
        public void ManualExtensionIsExplicitAndCannotSpendMoreThanTheReserve()
        {
            var p=Plan();
            var r=new RestSchedule(p,new UserSettings());
            var first=r.Begin(Drop(p.blocks[0]));
            first.requestedSec+=30;
            r.Finish(25);
            r.Finish(0);
            Assert.AreEqual(21,first.elapsedSec);
            Assert.AreEqual(5,first.addedSec);
            Assert.AreEqual(10,first.advancedSec);
            Assert.AreEqual(20,r.Begin(Drop(p.blocks[5])).scheduledSec);
        }

        [Test]
        public void NoAutomaticMoveThroughChecksTrialsVariabilityOrInterruptedPractice()
        {
            for (int i=0;i<14;i++)
            {
                var p=Plan();
                var b=Drop(p.blocks[0]);
                var settings=new UserSettings();
                switch (i)
                {
                    case 0: settings.fixedRestTimes=true; break;
                    case 1: settings.allowSensVariability=true; break;
                    case 2: p.blocks[6].role=BlockRole.RetentionProbe; break;
                    case 3: p.blocks[3].isStandardizedProbe=true; break;
                    case 4: p.blocks[8].doseArmSec=14; break;
                    case 5: p.blocks[7].doseReason=DoseReason.Balance; break;
                    case 6: p.blocks[7].isBlindTest=true; break;
                    case 7: p.blocks[0].challengeTier=ChallengeTier.Stretch; break;
                    case 8: b.settingsChanged=true; break;
                    case 9: b.focusLostInterrupted=true; break;
                    case 10: b.pausedDuringPractice=true; break;
                    case 11: b.completedFull=false; break;
                    case 12: b.kinematics.qualified=false; break;
                    case 13: b.recovery.decline=false; b.fatigueIndex=1; break;
                }
                Assert.AreEqual(6,new RestSchedule(p,settings).Begin(b).scheduledSec,"condition "+i);
            }
        }

        [Test]
        public void AllDurationsPreservePracticeAndBudgetWithWorstCaseSignals()
        {
            var profile=new UserProfile();
            var settings=profile.settings;
            settings.useCustomDuration=true;
            int moves=0;
            foreach (TrainingFocus focus in Enum.GetValues(typeof(TrainingFocus)))
            for (int m=5;m<=90;m++)
            for (int index=0; index<3; index++)
            {
                settings.trainingFocus=focus;
                profile.sessionsStarted=index;
                settings.customDurationMinutes=m;
                var plan=AdaptiveCoach.BuildSessionPlan(profile,new DateTime(2026,1,1));
                var r=new RestSchedule(plan,settings);
                double total=0;
                for (int i=0; i<plan.blocks.Count;i++)
                {
                    var b=plan.blocks[i];
                    total+=b.durationSec;
                    if (i+1==plan.blocks.Count) continue;
                    var record=r.Begin(Drop(b));
                    r.Finish(0);
                    if (record.advancedSec>0) moves++;
                    if (b.isStandardizedProbe || plan.blocks[i+1].isStandardizedProbe)
                        Assert.AreEqual(record.baselineSec,record.scheduledSec);
                    Assert.GreaterOrEqual(record.scheduledSec,6);
                    total+=record.elapsedSec;
                }
                Assert.AreEqual(m*60,total,.01);
            }
            Assert.Greater(moves,0);
            TestContext.WriteLine("RECOVERY budget: 774 plans, moves "+moves);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void LaterRecheckKeepsMeasurementSeparateFromPreference(int changed)
        {
            var p=new UserProfile();
            var day=new DateTime(2026,1,1,12,0,0,DateTimeKind.Utc);
            var id=SkillId.VAL_MICRO_HEAD;
            BlockResult Check(int index) => new BlockResult {
                role=BlockRole.SkillCheck,skillId=id,sessionIndex=index,blockIndex=1,
                sensitivity=1.6f,fov=103,trainingMinutes=20,durationSec=45,
                kinematics=new KinematicSummary {qualified=true,shots=100,firstClicks=80,
                    firstAccuracy=.8f,hitsPerSec=index==1 ? 1 : 1.15f}};
            AdaptiveCoach.UpdateProfileAfterBlock(p,Check(1),day);
            var practice=Drop(Practice(2));
            practice.sessionIndex=1;
            practice.sensitivity=1.6f;
            practice.fov=103;
            practice.rest=new RestRecord {advancedSec=changed==1 ? 10 : 0};
            AdaptiveCoach.UpdateProfileAfterBlock(p,practice,day.AddMinutes(2));
            var session=new SessionRecord {finishedPlan=true,sessionIndex=1,sensVariabilityEnabled=false};
            session.blockResults.Add(practice);
            AdaptiveCoach.RecordCompletedPlan(p,session);
            var after=Check(2);
            after.restBeforeModified=changed==2;
            AdaptiveCoach.UpdateProfileAfterBlock(p,after,day.AddDays(1));
            Assert.AreEqual(2,p.retentionProbes.Count);
            Assert.True(p.retentionProbes[1].delayed);
            Assert.AreEqual(changed==0,p.retentionProbes[1].responseVerified);
            Assert.AreEqual(changed==0 ? 1 : 0,p.GetSkill(id).retentionPairs);
        }

        [Test]
        public void RestWithFocusLossDoesNotPretendToBeControlled()
        {
            var p=Plan();
            var schedule=new RestSchedule(p,new UserSettings());
            var r=schedule.Begin(Drop(p.blocks[2]));
            r.focusLost=true;
            schedule.Finish(13);
            Assert.True(r.Modified);
            Assert.AreEqual(0,r.advancedSec);
            Assert.AreEqual(30,schedule.Begin(Drop(p.blocks[5])).scheduledSec);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AlteredRestIsNotEvidenceForTimeOrDifficulty(bool finished)
        {
            var p=new UserProfile();
            var b=Drop(Practice(1));
            b.rest=new RestRecord {addedSec=5};
            var opening=new RetentionProbeRecord {skillId=b.skillId,role=BlockRole.SkillCheck,sessionIndex=1};
            p.retentionProbes.Add(opening);
            var session=new SessionRecord {finishedPlan=finished,sessionIndex=1,sensVariabilityEnabled=false};
            session.blockResults.Add(b);
            AdaptiveCoach.RecordCompletedPlan(p,session);
            Assert.True(opening.restModified);
            Assert.False(opening.planVerified);
        }
    }
}
