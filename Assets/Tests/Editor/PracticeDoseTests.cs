using System;
using System.Collections.Generic;
using NUnit.Framework;
using Kinesis.Core;

namespace Kinesis.Tests
{
    public class PracticeDoseTests
    {
        private static readonly DateTime Start = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        private const int Half = 8, Total = 16;
        private const SkillId Id = SkillId.VAL_FLICK_CONFIRM;

        private static UserProfile Trained(TrainingFocus focus = TrainingFocus.Valorant)
        {
            var p = new UserProfile { createdTicks = Start.Ticks };
            p.settings.trainingFocus = focus;
            p.settings.sessionDurationMinutes = 20;
            foreach (var id in SkillCatalog.AllSkills) p.GetSkill(id).validBlocks = 6;
            p.GetSkill(Id).ratingMu = 0;
            p.GetSkill(SkillId.OW_REACTIVE_STRAFE).ratingMu = 0;
            return p;
        }

        [TestCase(TrainingFocus.Mixed)]
        [TestCase(TrainingFocus.Valorant)]
        [TestCase(TrainingFocus.Overwatch)]
        public void ExchangePreservesTimeTestsAndDifficulty(TrainingFocus focus)
        {
            var p = Trained(focus);
            p.settings.useCustomDuration = true;
            int changes = 0;
            for (int m = 5; m <= 90; m++)
            for (int i = 0; i < 12; i++)
            {
                p.settings.customDurationMinutes = m;
                p.sessionsStarted = i;
                p.settings.fixedPracticeTime = true;
                var reference = AdaptiveCoach.BuildSessionPlan(p, Start);
                p.settings.fixedPracticeTime = false;
                var plan = AdaptiveCoach.BuildSessionPlan(p, Start);
                var repeat = AdaptiveCoach.BuildSessionPlan(p, Start);
                int[] balance = { 0, 0 };
                double total = 0;
                foreach (var b in plan.blocks)
                {
                    var a = reference.blocks[b.blockIndex];
                    Assert.AreEqual(a.skillId, b.skillId);
                    Assert.AreEqual(a.role, b.role);
                    Assert.AreEqual(a.challengeTier, b.challengeTier);
                    Assert.AreEqual(a.deterministicSeed, b.deterministicSeed);
                    Assert.AreEqual(repeat.blocks[b.blockIndex].durationSec,b.durationSec);
                    Assert.AreEqual(a.durationSec+b.doseChangeSec,b.durationSec,0.001f);
                    total += b.durationSec;
                    if (b.blockIndex < plan.blocks.Count-1) total += AdaptiveCoach.RestSeconds(b.blockIndex,plan.blocks.Count);
                    if (b.doseChangeSec == 0) continue;
                    changes++;
                    Assert.GreaterOrEqual(m,15);
                    Assert.IsFalse(b.isStandardizedProbe);
                    Assert.AreEqual(BlockRole.AdaptiveCore,b.role);
                    Assert.AreEqual(ChallengeTier.AtLevel,b.challengeTier);
                    Assert.That(b.durationSec,Is.InRange(60f,180f));
                    Assert.LessOrEqual(Math.Abs(b.doseChangeSec),a.durationSec*0.15f);
                    balance[focus == TrainingFocus.Mixed ? b.blockIndex % 2 : 0] += b.doseChangeSec;
                }
                Assert.AreEqual(m*60,total,0.02);
                CollectionAssert.AreEqual(new[]{0,0}, balance);
            }
            Assert.Greater(changes,100);
            Assert.IsEmpty(p.retentionProbes);
        }

        [Test]
        public void NoColdStartOrSensitivityInterference()
        {
            foreach (var p in new[]{new UserProfile(), Trained()})
            {
                p.settings.allowSensVariability = p.GetSkill(Id).validBlocks > 0;
                for (int i=0;i<48;i++)
                {
                    p.sessionsStarted = i;
                    Assert.IsFalse(AdaptiveCoach.BuildSessionPlan(p,Start).blocks.Exists(b=>b.doseArmSec!=0 || b.doseChangeSec!=0));
                }
            }
        }

        private static BlockResult Result(BlockSpec b, int index, float value)
        {
            return new BlockResult { blockIndex=b.blockIndex, role=b.role, skillId=b.skillId, sessionIndex=index,
                durationSec=b.durationSec, trainingMinutes=20, challengeTier=b.challengeTier, sensitivity=1.6f, fov=103,
                doseSeries=b.doseSeries, doseArmSec=b.doseArmSec, doseBaseSeconds=b.doseBaseSeconds, doseTrialNumber=b.doseTrialNumber,
                doseChangeSec=b.doseChangeSec, doseReason=b.doseReason,
                kinematics=new KinematicSummary { qualified=true, shots=100, firstClicks=100, firstAccuracy=0.85f,
                    hitsPerSec=value, successRate=0.85f, firstClickMs=500 } };
        }

        // Exercise the actual planner, exposure accounting, completion and recheck.
        // Reserve even starts for the same anchor context, at least one day apart.
        private static SessionPlan Next(UserProfile p, DateTime now)
        {
            for (int i=0; i<30; i++)
            {
                p.sessionsStarted += p.sessionsStarted % 2 == 0 ? 1 : 2;
                var plan = AdaptiveCoach.BuildSessionPlan(p, now);
                if (plan.blocks.Exists(b=>b.skillId==Id && b.role==BlockRole.AdaptiveCore &&
                    b.challengeTier==ChallengeTier.AtLevel)) return plan;
            }
            throw new Exception("No eligible test appeared.");
        }

        private static UserProfile Series(int sign, int count=Total)
        {
            var p = Trained();
            for (int n=0;n<count;n++)
            {
                var now = Start.AddDays(n*3);
                var plan = Next(p,now);
                var opening = plan.blocks[0];
                Assert.AreNotEqual(0,opening.doseArmSec);
                var session = new SessionRecord { sessionIndex=plan.sessionIndex, finishedPlan=true,
                    trainingFocus=TrainingFocus.Valorant, sensVariabilityEnabled=false };
                foreach (var b in plan.blocks)
                {
                    var r = Result(b,plan.sessionIndex,1f);
                    session.blockResults.Add(r);
                    now = now.AddSeconds(b.durationSec);
                    if (b.skillId==Id) AdaptiveCoach.UpdateProfileAfterBlock(p,r,now);
                    now = now.AddSeconds(AdaptiveCoach.RestSeconds(b.blockIndex,b.totalBlocks));
                }
                AdaptiveCoach.RecordCompletedPlan(p,session);
                var start = p.retentionProbes[p.retentionProbes.Count-2];
                Assert.IsTrue(start.planVerified);
                Assert.AreEqual(opening.doseArmSec,start.planDoseChangeSec);
                float val = 1f + (Math.Sign(opening.doseArmSec)==sign ? 0.05f : 0f);
                var follow = Result(opening,plan.sessionIndex+1,val);
                follow.doseSeries=follow.doseArmSec=follow.doseTrialNumber=0;
                follow.doseBaseSeconds=0;
                AdaptiveCoach.UpdateProfileAfterBlock(p,follow,Start.AddDays(n*3+1).AddSeconds(opening.durationSec));
                Assert.IsTrue(p.retentionProbes[p.retentionProbes.Count-1].responseVerified);
                p.sessionsStarted = plan.sessionIndex+1;
                p.GetSkill(Id).ratingMu=0;
            }
            Assert.AreEqual(0,p.GetSkill(Id).retentionPairs);
            return p;
        }

        private static int Choice(UserProfile p, int day=50)
        {
            int saved = p.sessionsStarted;
            var b = Next(p,Start.AddDays(day)).blocks.Find(x=>x.skillId==Id && x.doseReason==DoseReason.Confirmed);
            p.sessionsStarted = saved;
            return b==null ? 0 : Math.Sign(b.doseChangeSec);
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void NeedsBothHalvesAndExpires(int sign)
        {
            Assert.AreEqual(0,Choice(Series(sign,Half),26));
            Assert.AreEqual(0,Choice(Series(sign,Total-1)));
            var p = Series(sign);
            Assert.AreEqual(sign,Choice(p));
            Assert.AreEqual(0,Choice(p,75));
            for (int offset=0;offset<Total;offset+=Half)
            {
                int longs=0;
                for(int i=offset;i<offset+Half;i++)
                    if(p.retentionProbes[3*i].doseArmSec>0) longs++;
                Assert.That(longs,Is.InRange(3,5));
            }
        }

        [Test]
        public void OppositeLaterDataOrOnlyOneOutlierDoesNotLearn()
        {
            var p = Series(1);
            for(int i=Half;i<Total;i++) p.retentionProbes[3*i+2].value = p.retentionProbes[3*i].doseArmSec<0 ? 1.05f : 1;
            Assert.AreEqual(0,Choice(p));
            foreach (var b in p.retentionProbes) b.value=1f;
            p.retentionProbes[2].value=1.28f;
            Assert.AreEqual(0,Choice(p));
        }

        [TestCase("precision")]
        [TestCase("baseline")]
        [TestCase("gap")]
        [TestCase("missing")]
        [TestCase("incomplete")]
        [TestCase("variation")]
        [TestCase("settings")]
        [TestCase("tiny")]
        [TestCase("decline")]
        [TestCase("exposure")]
        public void NoCreditForUnreliableContrasts(string problem)
        {
            var p = Series(1);
            for (int i=Half;i<Total;i++)
            {
                var a=p.retentionProbes[3*i];
                var b=p.retentionProbes[3*i+2];
                bool longer=a.doseArmSec>0;
                if (problem=="precision" && longer) b.accuracy-=0.02f;
                if (problem=="baseline" && longer) a.value=b.priorOpening=0.94f;
                if (problem=="gap" && longer) b.gapHours+=14;
                if (problem=="missing" && (i==Half || i==Half+2)) b.delayed=false;
                if (problem=="incomplete") a.planVerified=false;
                if (problem=="variation") b.previousVaried=true;
                if (problem=="settings") b.sensitivity=1.8f;
                if (problem=="tiny" && longer) b.value=1.002f;
                if (problem=="decline") b.value-=0.15f;
                if (problem=="exposure") b.responseSeconds+=2;
            }
            Assert.AreEqual(0,Choice(p));
        }

        [Test]
        public void EvidenceDoesNotCrossSettingsOrLegacyData()
        {
            var p=Series(1);
            p.settings.owSensitivity=2;
            Assert.AreEqual(0,Choice(p));
            p.settings.owSensitivity=1.6f;
            p.settings.fovHorizontal=90;
            Assert.AreEqual(0,Choice(p));
            p.settings.fovHorizontal=103;
            p.settings.sessionDurationMinutes=30;
            Assert.AreEqual(0,Choice(p));
            p.settings.sessionDurationMinutes=20;
            foreach (var h in p.retentionProbes) h.doseSeries=0;
            Assert.AreEqual(0,Choice(p));
        }

        [Test]
        public void MissesSuspendSamplingAndInconclusiveBatchDoesNotSlide()
        {
            var p = Series(1,2);
            p.retentionProbes[2].delayed=p.retentionProbes[5].delayed=false;
            Assert.AreEqual(0,Next(p,Start.AddDays(6)).blocks[0].doseArmSec);
            Assert.AreEqual(3,Next(p,Start.AddDays(18)).blocks[0].doseTrialNumber);
            p=Series(0,24);
            var wait=Next(p,Start.AddDays(74));
            Assert.IsFalse(wait.blocks.Exists(b=>b.skillId==Id && b.doseChangeSec!=0));
            var restart=Next(p,Start.AddDays(100));
            Assert.AreEqual(1,restart.blocks[0].doseTrialNumber);
            Assert.AreNotEqual(0,restart.blocks[0].doseArmSec);
        }

        [Test]
        public void PendingLastFollowUpCannotBecomeEarlyEvidence()
        {
            var p=Series(1);
            p.retentionProbes.RemoveAt(p.retentionProbes.Count-1);
            var a=p.retentionProbes[p.retentionProbes.Count-2];
            var plan=Next(p,Start.AddDays(47));
            a.sessionIndex=plan.sessionIndex-1;
            p.sessionsStarted=plan.sessionIndex-1;
            var pending=AdaptiveCoach.BuildSessionPlan(p,Start.AddDays(47));
            Assert.IsFalse(pending.blocks.Exists(b=>b.skillId==Id && b.doseChangeSec!=0));
        }

        // Independently enumerate orders rather than using the production generator.
        private static readonly List<int> Orders = new List<int>(System.Linq.Enumerable.Where(
            System.Linq.Enumerable.Range(0,256), x => {
                int n=Convert.ToString(x,2).Replace("0","").Length;
                return n>=3 && n<=5;
            }));

        private static int SetOrder(RetentionProbeRecord a, RetentionProbeRecord b, int i, int order)
        {
            int direction = (order & (1 << (i%Half)))!=0 ? 1 : -1;
            int dose=direction*Math.Abs(a.doseArmSec);
            a.doseArmSec=a.planDoseChangeSec=b.responseDoseChangeSec=dose;
            a.planSeconds=b.responseSeconds=a.doseBaseSeconds+dose;
            return direction;
        }

        [Test]
        public void PeriodicNullEnumeratesEveryAssignment()
        {
            Assert.AreEqual(182, Orders.Count);
            var p=Series(1);
            int spurious=0;
            foreach (int first in Orders)
            foreach (int second in Orders)
            {
                for (int i=0;i<Total;i++)
                {
                    var b=p.retentionProbes[3*i+2];
                    SetOrder(p.retentionProbes[3*i],b,i,i<Half ? first : second);
                    // The calendar alone generates a repeating four-session pattern.
                    b.value=i%4==1 || i%4==2 ? 1.05f : 1f;
                }
                if (Choice(p)!=0) spurious++;
            }
            TestContext.WriteLine($"DOSE PERIODIC {spurious}/33124");
            Assert.LessOrEqual(spurious,2);
        }

        [TestCase(413295,1000,0,"STRESS")]
        [TestCase(177018,2000,1,"WEEK")]
        [TestCase(7410937,5000,2,"HOLDOUT")]
        public void RepeatedSeriesWithCalendarEffects(int seed,int players,int scenario,string label)
        {
            var rnd=new Random(seed);
            var p=Series(0,24);
            var early=Series(0);
            // Replay both eligible looks on the very same opening records.
            early.retentionProbes=p.retentionProbes.GetRange(0,3*Total);
            float Noise() => (float)(rnd.NextDouble()*2-1);
            int spurious=0, families=0, moderate=0, hard=0, wrong=0;
            for (int run=0;run<players;run++)
            {
                bool any=false;
                double playerPhase=scenario==2 ? Math.PI*Noise() : 0;
                for (int j=0;j<15;j++)
                {
                    int truth=j<13 ? 0 : run%2==0 ? 1 : -1;
                    float serial=0;
                    double phase=scenario==2 ? playerPhase : Math.PI*Noise();
                    int order=0;
                    for (int i=0;i<24;i++)
                    {
                        var a=p.retentionProbes[3*i];
                        var b=p.retentionProbes[3*i+2];
                        if (i%Half==0) order=Orders[rnd.Next(Orders.Count)];
                        int dir=SetOrder(a,b,i,order);
                        serial=scenario==0 ? 0.75f*serial+0.013f*Noise() : 0.65f*serial+0.017f*Noise();
                        float gain=0.01f+0.03f*Noise();
                        if (truth==0)
                        {
                            if (scenario==0)
                                gain+=serial+0.035f*(float)Math.Sin(phase+2*Math.PI*3*i/7);
                            else if (scenario==1)
                                gain+=serial+0.001f*i+0.032f*(float)Math.Cos(phase+2*Math.PI*i*2/7);
                            else
                            {
                                // New shared calendar across 13 skills, serial noise,
                                // a learning curve, a four-session cycle and outliers.
                                gain+=serial+0.04f*(float)Math.Exp(-i/7.0)+0.03f*(float)Math.Sin(phase+Math.PI*i/2);
                                if (rnd.NextDouble()<0.04) gain+=Noise()*0.13f;
                            }
                        }
                        if (j==14) gain+=serial+0.02f*Noise()+(rnd.NextDouble()<0.05 ? Noise()*0.12f : 0);
                        b.delayed=scenario==0 || j==13 || rnd.NextDouble()>=0.02;
                        if (dir==truth) gain+=j==13 ? 0.03f : 0.045f;
                        b.value=1+gain;
                    }
                    int result=Choice(early);
                    if (result==0) result=Choice(p,74);
                    if (truth==0 && result!=0) { any=true; spurious++; }
                    if (truth!=0 && result==-truth) wrong++;
                    if (j==13 && result==truth) moderate++;
                    if (j==14 && result==truth) hard++;
                }
                if (any) families++;
            }
            TestContext.WriteLine($"DOSE {label} null {spurious}/{13*players}, families {families}/{players}, moderate {moderate}/{players}, hard {hard}/{players}, wrong {wrong}/{2*players}");
            Assert.LessOrEqual(families,players/100);
            Assert.AreEqual(0,wrong);
            Assert.Greater(moderate,players/10);
        }

        [Test]
        public void ExtendedStudyHasOnlyOneMoreLook()
        {
            var p=Series(0,24);
            for(int i=0;i<24;i++)
                p.retentionProbes[3*i+2].value=p.retentionProbes[3*i].doseArmSec>0 ? 1.05f : 1;
            // One invalid opening per group creates tied alternatives. It cannot
            // become a new trial, and the final look counts ties conservatively.
            p.retentionProbes[2].delayed=false;
            var last=p.retentionProbes.GetRange(3*23,3);
            p.retentionProbes.RemoveRange(3*23,3);
            Assert.AreEqual(0,Choice(p,74));
            p.retentionProbes.AddRange(last);
            Assert.AreEqual(1,Choice(p,74));
            Assert.AreEqual(0,Choice(p,101));
        }

        [Test]
        public void DifferentLayoutsAloneCannotWin()
        {
            var p=Series(1);
            for (int i=0;i<Total;i++)
            {
                var o=p.retentionProbes[i*3];
                o.doseCoreBlocks=o.doseArmSec>0 ? 2 : 1;
            }
            Assert.AreEqual(0,Choice(p));
        }

        [Test]
        public void OldHistoryAndStaleOrBrokenSequencesAreNotEligible()
        {
            var p=Series(1);
            p.retentionProbes[9].doseTrialNumber=0;
            Assert.AreEqual(0,Choice(p));
            Assert.AreEqual(1,Next(p,Start.AddDays(49)).blocks[0].doseTrialNumber);
            p=Series(1);
            Assert.AreEqual(1,Next(p,Start.AddDays(240)).blocks[0].doseTrialNumber);
        }

        [TestCase(TrainingFocus.Mixed,11)]
        [TestCase(TrainingFocus.Valorant,6)]
        [TestCase(TrainingFocus.Overwatch,6)]
        public void FocusKeepsPairsAndCoversEverySkill(TrainingFocus focus,int count)
        {
            var ids=AdaptiveCoach.DoseFocusChoices(focus);
            Assert.AreEqual(count,new HashSet<SkillId>(ids).Count);
            foreach(var id in ids)
            {
                var p=Trained(focus);
                p.settings.doseFocusSkill=(int)id+1;
                int visits=0;
                var covered=new HashSet<SkillId>();
                for(int i=0;i<18;i++)
                {
                    p.sessionsStarted=focus==TrainingFocus.Mixed ? i*3+1 : i*2;
                    var start=AdaptiveCoach.BuildSessionPlan(p,Start);
                    p.sessionsStarted++;
                    var next=AdaptiveCoach.BuildSessionPlan(p,Start.AddDays(1));
                    foreach(var b in start.blocks)
                    {
                        if(b.role!=BlockRole.SkillCheck) continue;
                        Assert.AreEqual(b.skillId,next.blocks[b.blockIndex].skillId);
                        Assert.IsTrue(start.blocks.Exists(x=>x.skillId==b.skillId && x.role==BlockRole.AdaptiveCore));
                        covered.Add(b.skillId);
                        if (b.skillId==id) visits++;
                    }
                    Assert.IsFalse(start.blocks.Exists(x=>x.isStandardizedProbe && x.doseChangeSec!=0));
                }
                Assert.AreEqual(count,covered.Count);
                Assert.AreEqual(12,visits);
            }
        }

        [Test]
        public void ChangedFocusFinishesPendingPair()
        {
            var p=Trained();
            p.settings.doseFocusSkill=1+(int)SkillId.VAL_ANGLE_PEEK;
            var start=AdaptiveCoach.BuildSessionPlan(p,Start);
            var check=start.blocks[1];
            var result=Result(check,1,1);
            AdaptiveCoach.UpdateProfileAfterBlock(p,result,Start);
            p.sessionsStarted=1;
            p.settings.doseFocusSkill=0;
            var next=AdaptiveCoach.BuildSessionPlan(p,Start.AddDays(1));
            Assert.AreEqual(check.skillId,next.blocks[1].skillId);
        }

        [TestCase(0, 1)]
        [TestCase(1, -1)]
        [TestCase(-1, 1)]
        public void SamePlayerCanHaveDifferentResponsesInFlickAndTracking(int flick, int track)
        {
            var p=Trained(TrainingFocus.Mixed);
            var ids=new[]{Id, SkillId.OW_REACTIVE_STRAFE};
            int[] truth={flick,track}, prior={0,0}, found={0,0};
            for (int day=0;day<365;day++)
            {
                DateTime now=Start.AddDays(day);
                var plan=AdaptiveCoach.BuildSessionPlan(p,now);
                p.sessionsStarted=plan.sessionIndex;
                var session=new SessionRecord {sessionIndex=plan.sessionIndex,finishedPlan=true,
                    trainingFocus=TrainingFocus.Mixed,sensVariabilityEnabled=false};
                int[] current={0,0};
                foreach (var b in plan.blocks)
                {
                    var r=Result(b,plan.sessionIndex,1);
                    r.kinematics.eligibleSeconds=b.durationSec;
                    r.kinematics.kills=40;
                    r.kinematics.timeOnTarget=0.6f;
                    int axis=Array.IndexOf(ids,b.skillId);
                    if (axis>=0)
                    {
                        if (b.doseArmSec!=0) current[axis]=Math.Sign(b.doseArmSec);
                        if (prior[axis]!=0 && prior[axis]==truth[axis] && b.role==BlockRole.DailyCalibration)
                        {
                            if (axis==0) r.kinematics.hitsPerSec=1.05f;
                            else r.kinematics.timeOnTarget=0.63f;
                        }
                        if (b.doseReason==DoseReason.Confirmed)
                        {
                            Assert.AreEqual(truth[axis],Math.Sign(b.doseChangeSec),b.skillId.ToString());
                            found[axis]++;
                        }
                    }
                    now=now.AddSeconds(b.durationSec);
                    session.blockResults.Add(r);
                    AdaptiveCoach.UpdateProfileAfterBlock(p,r,now);
                    now=now.AddSeconds(AdaptiveCoach.RestSeconds(b.blockIndex,b.totalBlocks));
                }
                AdaptiveCoach.RecordCompletedPlan(p,session);
                prior=current;
                // Exercise both references throughout the test.
                foreach (var id in ids) p.GetSkill(id).ratingMu=0;
            }
            for(int j=0;j<2;j++) Assert.AreEqual(truth[j]!=0,found[j]>0,ids[j].ToString());
        }

        [Test]
        public void ChallengeEvidenceIsIndependentForEachSkillAndIgnoresTimeTrials()
        {
            var p=Trained(TrainingFocus.Mixed);
            foreach (var id in SkillCatalog.AllSkills)
            {
                if (id==SkillId.VAL_REVEAL || id==SkillId.OW_REACQUIRE) continue;
                var best = id==Id ? ChallengeTier.AtLevel : id==SkillId.OW_REACTIVE_STRAFE ?
                    ChallengeTier.Stretch : ChallengeTier.Easy;
                for(int i=0;i<8;i++)
                foreach (ChallengeTier tier in Enum.GetValues(typeof(ChallengeTier)))
                    p.retentionProbes.Add(new RetentionProbeRecord{skillId=id,focus=TrainingFocus.Mixed,
                        protocol=AdaptiveCoach.Protocol,activeSeconds=65,trainingMinutes=20,sensitivity=1.6f,
                        fov=103,adsScale=1,delayed=true,measuredPractice=true,responseTier=tier,
                        responseSeconds=90,responseVerified=true,gainPerMinute=best==tier ? 0.04f : 0});
                for(int i=0;i<12;i++)
                    p.retentionProbes.Add(new RetentionProbeRecord{skillId=id,focus=TrainingFocus.Mixed,
                        protocol=AdaptiveCoach.Protocol,activeSeconds=65,trainingMinutes=20,sensitivity=1.6f,
                        fov=103,adsScale=1,delayed=true,measuredPractice=true,responseTier=ChallengeTier.Stretch,
                        responseSeconds=90,responseVerified=true,responseDoseChangeSec=8,gainPerMinute=0.20f});
            }
            int checkedSkills=0;
            foreach (var id in SkillCatalog.AllSkills)
            {
                if (id==SkillId.VAL_REVEAL || id==SkillId.OW_REACQUIRE) continue;
                var best = id==Id ? ChallengeTier.AtLevel : id==SkillId.OW_REACTIVE_STRAFE ?
                    ChallengeTier.Stretch : ChallengeTier.Easy;
                Assert.AreEqual(best,AdaptiveCoach.PreferredTier(p,id,20,90,false),id.ToString());
                checkedSkills++;
            }
            Assert.AreEqual(13,checkedSkills);
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void RepeatedTaskSpecificLossCanVetoButCannotCreateAPreference(int sign)
        {
            var p=Series(sign);
            for (int i=0;i<Total;i++)
            {
                var a=p.retentionProbes[3*i];
                var b=p.retentionProbes[3*i+2];
                a.hasSkillError=b.hasSkillError=true;
                a.skillErrorRate=0.05f;
                b.skillErrorRate=Math.Sign(a.doseArmSec)==sign ? 0.15f : 0.05f;
            }
            Assert.AreEqual(0,Choice(p));
            for (int i=Half;i<Total;i++) p.retentionProbes[3*i+2].skillErrorRate=0.05f;
            Assert.AreEqual(sign,Choice(p));
            for (int i=0;i<Total;i++)
            {
                p.retentionProbes[3*i+2].value=1;
                p.retentionProbes[3*i+2].skillErrorRate=p.retentionProbes[3*i].doseArmSec>0 ? 0 : 0.25f;
            }
            Assert.AreEqual(0,Choice(p));
        }

        [Test]
        public void SeededNoiseDriftOutliersAndSignal()
        {
            // Reuse actual schedules, replacing only the simulated measurements.
            // Half of null runs have clean baselines, no invalid or missing trials.
            var rnd = new Random(862531);
            var p = Series(1);
            float Noise() => (float)(rnd.NextDouble()*2-1);
            int falsePositive=0, correct=0, wrong=0;
            for (int run=0;run<4000;run++)
            {
                int truth = run<3000 ? 0 : (run%2==0 ? 1 : -1);
                float drift = Noise()*0.002f, serial=0;
                for (int i=0;i<Total;i++)
                {
                    var a=p.retentionProbes[3*i];
                    var b=p.retentionProbes[3*i+2];
                    bool noisy=run>=1500 && run<3000;
                    serial=0.7f*serial+Noise()*0.016f;
                    float baseline=noisy ? 1+0.004f*i+Noise()*0.025f : 1f;
                    float gain=truth==0 ? 0.01f + drift*i + Noise()*0.04f : Noise()*0.012f;
                    if (noisy) gain += serial + (rnd.NextDouble()<0.08 ? Noise()*0.18f : 0);
                    if (Math.Sign(a.doseArmSec)==truth) gain+=0.045f;
                    a.value=b.priorOpening=baseline;
                    b.value=baseline*(1+gain);
                }
                int choice=Choice(p);
                if (truth==0 && choice!=0) falsePositive++;
                if (truth!=0 && choice==truth) correct++;
                if (truth!=0 && choice==-truth) wrong++;
            }
            TestContext.WriteLine($"DOSE BENCH null {falsePositive}/3000, signal {correct}/1000, wrong {wrong}/1000");
            Assert.LessOrEqual(falsePositive,3);
            Assert.Greater(correct,900);
            Assert.AreEqual(0,wrong);
        }
    }
}
