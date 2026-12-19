using System;
using System.Collections.Generic;
using NUnit.Framework;
using Kinesis.Core;

namespace Kinesis.Tests
{
    public class LearningTests
    {
        private static readonly DateTime Start = new DateTime(2026,12,1,18,0,0,DateTimeKind.Utc);
        private static BlockResult Run(BlockRole role, int session, float value=1.5f, float accuracy=0.9f)
        {
            return new BlockResult { role=role, sessionIndex=session, skillId=SkillId.VAL_FLICK_CONFIRM,
                sensitivity=1.6f, fov=103, trainingMinutes=30, durationSec=65,
                kinematics=new KinematicSummary { qualified=true, shots=100, firstClicks=100,
                hitsPerSec=value, successRate=accuracy, firstAccuracy=accuracy, firstClickMs=550 } };
        }

        [TestCase(20)]
        [TestCase(30)]
        [TestCase(90)]
        public void DailyRoutinePairsEvenWithScheduledBreaks(int minutes)
        {
            var p=new UserProfile();
            p.settings.useCustomDuration=true;
            p.settings.customDurationMinutes=minutes;
            for (int day=0; day<31; day++)
            {
                DateTime now=Start.AddDays(day);
                var plan=AdaptiveCoach.BuildSessionPlan(p,now);
                p.sessionsStarted=plan.sessionIndex;
                foreach(var b in plan.blocks)
                {
                    now=now.AddSeconds(b.durationSec);
                    if (b.skillId==SkillId.VAL_FLICK_CONFIRM && b.isStandardizedProbe)
                        AdaptiveCoach.UpdateProfileAfterBlock(p, Run(b.role,day+1),now);
                    now=now.AddSeconds(AdaptiveCoach.RestSeconds(b.blockIndex,b.totalBlocks));
                }
            }
            Assert.AreEqual(30,p.retentionProbes.FindAll(x=>x.delayed).Count);
        }

        [TestCase(0.70f,0)]
        [TestCase(0.90f,1)]
        public void FasterIsNotLearningAtAnyCost(float accuracy,int pairs)
        {
            var p=new UserProfile();
            AdaptiveCoach.UpdateProfileAfterBlock(p,Run(BlockRole.DailyCalibration,1),Start);
            AdaptiveCoach.UpdateProfileAfterBlock(p,Run(BlockRole.AdaptiveCore,1),Start.AddMinutes(8));
            AdaptiveCoach.UpdateProfileAfterBlock(p,Run(BlockRole.RetentionProbe,1),Start.AddMinutes(28));
            AdaptiveCoach.UpdateProfileAfterBlock(p,Run(BlockRole.DailyCalibration,2,1.75f,accuracy),Start.AddDays(1));
            Assert.IsTrue(p.retentionProbes[2].delayed);
            Assert.AreEqual(pairs==0,p.retentionProbes[2].speedAccuracyTrade);
            Assert.AreEqual(pairs,p.GetSkill(SkillId.VAL_FLICK_CONFIRM).retentionPairs);
        }

        [TestCase(0.50f,0.59475f,0.60f)]
        [TestCase(1f,0.65f,0.60f)]
        [TestCase(1f,0.68f,0.61f)]
        public void ChallengeOnlyBanksEarnedProgress(float accuracy,float endSpeed,float expected)
        {
            var p=new UserProfile();
            var s=p.GetSkill(SkillId.VAL_COUNTER_STRAFE);
            s.diffVec.SetUniform(0.60f);
            var r=Run(BlockRole.AdaptiveCore,1,1f,accuracy);
            r.skillId=s.skillId;
            r.kinematics.shots=40;
            r.challengeTier=ChallengeTier.Stretch;
            r.startDifficulty=0.65f;
            r.endDiffVec.SetUniform(0.65f);
            r.endDiffVec.speedDiff=endSpeed;
            AdaptiveCoach.UpdateProfileAfterBlock(p,r,Start);
            Assert.AreEqual(expected,s.difficultyLevel,0.0001f);
        }

        [Test]
        public void FewerEndpointErrorsCannotMasqueradeAsFatigue()
        {
            var fatigue=new SessionFatigueTracker();
            var b=Run(BlockRole.AdaptiveCore,1);
            b.kinematics.dspStationaryFlicks=100;
            foreach(var pair in new[]{(20,20),(12,6),(8,2),(2,0)})
            {
                b.kinematics.dspOvershootShare=(float)pair.Item1/(pair.Item1+pair.Item2);
                b.kinematics.dspPrimaryErrorRate=(pair.Item1+pair.Item2)/100f;
                fatigue.AddBlock(b);
            }
            Assert.AreEqual(4,fatigue.Current.evaluatedRuns);
            Assert.AreEqual(0,fatigue.Current.fatigueIndex);
            b.kinematics.comparableFlickCosts=new List<float>{0.1f,0.3f,0.5f,0.7f};
            Assert.IsTrue(fatigue.AddBlock(b).isFatigued);
            var end=Run(BlockRole.RetentionProbe,1);
            Assert.IsTrue(SessionFatigueTracker.EvaluateSession(new[]{b,end}).isFatigued);
            Assert.IsFalse(fatigue.AddBlock(end).isFatigued);
            b.skillId=SkillId.OW_REACTIVE_STRAFE;
            Assert.IsFalse(fatigue.AddBlock(b).isFatigued);
        }

        [Test]
        public void SameTargetOnRightCanRequireAFlickToLeft()
        {
            Assert.AreEqual(3,SpatialAdaptiveDirector.MovementCell(12-24,0,16));
            Assert.AreEqual(5,SpatialAdaptiveDirector.MovementCell(12-0,0,16));
            Assert.AreEqual(4,SpatialAdaptiveDirector.MovementCell(12-11,1,16));
            Assert.AreEqual(6,SpatialAdaptiveDirector.MovementCell(-12,12,16));
            Assert.AreEqual(4,SpatialAdaptiveDirector.MovementCell(0,0,0));
        }

        [Test]
        public void ContextSequencesStayFreshAfterFourCycles()
        {
            var p=new UserProfile();
            var seeds=new HashSet<int>();
            for (int day=0;day<60;day++)
            {
                p.sessionsStarted=day;
                foreach(var b in AdaptiveCoach.BuildSessionPlan(p,Start.AddDays(day)).blocks)
                    if (b.role==BlockRole.TransferCheck || b.role==BlockRole.SkillCheck)
                        Assert.IsTrue(seeds.Add(b.deterministicSeed));
            }
            Assert.AreEqual(120,seeds.Count);
        }

        [TestCase(TrainingFocus.Mixed)]
        [TestCase(TrainingFocus.Valorant)]
        [TestCase(TrainingFocus.Overwatch)]
        public void GoalPlansRespectBudgetAndKeepAssessmentsIsolated(TrainingFocus focus)
        {
            var p=new UserProfile();
            p.settings.useCustomDuration=true;
            p.settings.trainingFocus=focus;
            var ids=new HashSet<SkillId>();
            for (int day=0;day<19;day++)
            for (int minutes=5;minutes<=90;minutes++)
            {
                p.sessionsStarted=day;
                p.settings.customDurationMinutes=minutes;
                var plan=AdaptiveCoach.BuildSessionPlan(p,Start.AddDays(day));
                float total=0;
                int opening=0,closing=0;
                foreach(var b in plan.blocks)
                {
                    Assert.Greater(b.durationSec,30f);
                    Assert.LessOrEqual(b.durationSec,190f);
                    Assert.AreEqual(plan.blocks.Count,b.totalBlocks);
                    if (focus!=TrainingFocus.Mixed)
                        Assert.AreNotEqual(focus==TrainingFocus.Valorant?GameAxis.Overwatch:GameAxis.Valorant,b.gameAxis);
                    if (b.blockIndex>0)
                        Assert.AreNotEqual(plan.blocks[b.blockIndex-1].skillId,b.skillId,$"{focus} {day} {minutes}");
                    if (b.role==BlockRole.DailyCalibration) opening++;
                    if (b.role==BlockRole.RetentionProbe) closing++;
                    if (b.role==BlockRole.SkillCheck)
                    {
                        Assert.IsTrue(b.isStandardizedProbe);
                        Assert.AreEqual(1f,b.sensMultiplier);
                        Assert.AreEqual(0.55f,b.initialDifficulty,0.001);
                        ids.Add(b.skillId);
                        if (focus==TrainingFocus.Mixed ? plan.sessionIndex%3==2 : plan.sessionIndex%2==1)
                            Assert.IsTrue(plan.blocks.Exists(x=>x.skillId==b.skillId && x.role==BlockRole.AdaptiveCore));
                    }
                    total+=b.durationSec;
                    if (b.blockIndex+1<b.totalBlocks) total+=AdaptiveCoach.RestSeconds(b.blockIndex,b.totalBlocks);
                }
                Assert.AreEqual(minutes<10 ? 0 : focus==TrainingFocus.Mixed ? 2 : 1,opening);
                Assert.AreEqual(opening,closing);
                Assert.AreEqual(minutes*60,total,0.02f);
            }
            Assert.AreEqual(focus==TrainingFocus.Mixed ? 11 : 6,ids.Count);
        }

        [TestCase(SkillId.VAL_COUNTER_STRAFE)]
        [TestCase(SkillId.OW_DODGE_DUEL)]
        [TestCase(SkillId.OW_PROJECTILE_LEAD)]
        [TestCase(SkillId.SHARED_SWITCH_BURST)]
        [TestCase(SkillId.SHARED_ADS_PRECISION)]
        public void OnlyMatchedSkillChecksTeachTheCoach(SkillId id)
        {
            var p=new UserProfile();
            for(int day=0;day<4;day++)
            {
                var now=Start.AddDays(day);
                var b=Run(BlockRole.SkillCheck,day+1,1.5f+day*0.04f);
                b.skillId=id; b.durationSec=45;
                b.kinematics.timeOnTarget=0.6f+0.01f*day;
                b.kinematics.eligibleSeconds=45;
                b.kinematics.kills=15+day;
                b.kinematics.accuracy=0.7f;
                if (id==SkillId.SHARED_SWITCH_BURST || id==SkillId.OW_PROJECTILE_LEAD) b.kinematics.firstClicks=0;
                if(day==2) b.sensitivity=2.0f;
                AdaptiveCoach.UpdateProfileAfterBlock(p,b,now);
                var practice=Run(BlockRole.AdaptiveCore,day+1);
                practice.skillId=id;
                AdaptiveCoach.UpdateProfileAfterBlock(p,practice,now.AddMinutes(4));
            }
            var s=p.GetSkill(id);
            Assert.AreEqual(1,s.retentionPairs);
            Assert.IsTrue(p.retentionProbes[1].measuredPractice);
            Assert.IsTrue(s.retainedRate>0);
            Assert.AreEqual(4,s.validBlocks);
            Assert.IsTrue(AdaptiveCoach.FeedbackMatches(s,p.settings));
            p.settings.trainingFocus=TrainingFocus.Valorant;
            Assert.IsFalse(AdaptiveCoach.FeedbackMatches(s,p.settings));
        }

        [Test]
        public void NoSkillPracticeNoGainAndNoCrossFocusComparison()
        {
            var p=new UserProfile();
            for(int day=0;day<3;day++)
            {
                if(day==2) p.settings.trainingFocus=TrainingFocus.Overwatch;
                var b=Run(BlockRole.SkillCheck,day+1);
                b.skillId=SkillId.OW_PROJECTILE_LEAD;
                AdaptiveCoach.UpdateProfileAfterBlock(p,b,Start.AddDays(day));
                if(day==1)
                {
                    b.role=BlockRole.AdaptiveCore;
                    AdaptiveCoach.UpdateProfileAfterBlock(p,b,Start.AddDays(day).AddMinutes(3));
                }
            }
            Assert.IsFalse(p.retentionProbes.Exists(x=>x.delayed));
        }

        [TestCase(false,false)]
        [TestCase(true,true)]
        public void FollowupCarriesOnlyCompletedPrescription(bool complete,bool expected)
        {
            var p=new UserProfile();
            var opening=Run(BlockRole.DailyCalibration,1);
            var exercise=Run(BlockRole.AdaptiveCore,1);
            exercise.blockIndex=2;
            exercise.challengeTier=ChallengeTier.Stretch;
            var closing=Run(BlockRole.RetentionProbe,1);
            closing.blockIndex=12;
            var session=new SessionRecord{sessionIndex=1,finishedPlan=complete,sensVariabilityEnabled=false};
            session.blockResults.AddRange(new[]{opening,exercise,closing});
            foreach(var r in session.blockResults)
                AdaptiveCoach.UpdateProfileAfterBlock(p,r,Start.AddMinutes(r.blockIndex));
            AdaptiveCoach.RecordCompletedPlan(p,session);
            AdaptiveCoach.UpdateProfileAfterBlock(p,Run(BlockRole.DailyCalibration,2,1.55f),Start.AddDays(1));
            var check=p.retentionProbes[2];
            Assert.AreEqual(expected,check.responseVerified);
            if (expected) Assert.AreEqual(ChallengeTier.Stretch,check.responseTier);
        }

        [TestCase(3,false,ChallengeTier.AtLevel)]
        [TestCase(8,true,ChallengeTier.AtLevel)]
        [TestCase(8,false,ChallengeTier.Easy)]
        public void PreferenceRequiresComparableRepeatedLowNoiseAdvantage(int count,bool noisy,ChallengeTier expected)
        {
            var p=new UserProfile();
            var id=SkillId.VAL_FLICK_CONFIRM;
            for(int i=0;i<count;i++)
            foreach(var trial in new[]{ChallengeTier.AtLevel,ChallengeTier.Easy})
            {
                p.retentionProbes.Add(new RetentionProbeRecord{
                    skillId=id,protocol=AdaptiveCoach.Protocol,role=BlockRole.DailyCalibration,
                    responseTier=trial, responseSeconds=90, responseVerified=true, measuredPractice=true,
                    sensitivity=1.6f,fov=103,activeSeconds=65,trainingMinutes=20,delayed=true,
                    gainPerMinute=trial==ChallengeTier.AtLevel ? 0.01f : 0.05f+(noisy ? (i%2==0?0.18f:-0.18f):0)});
            }
            Assert.AreEqual(expected,AdaptiveCoach.PreferredTier(p,id,20,90,false));
            Assert.AreEqual(ChallengeTier.AtLevel,AdaptiveCoach.PreferredTier(p,id,20,90,true));
            Assert.AreEqual(ChallengeTier.AtLevel,AdaptiveCoach.PreferredTier(p,id,20,180,false));
            Assert.AreEqual(ChallengeTier.AtLevel,AdaptiveCoach.PreferredTier(p,id,30,90,false));
            p.settings.owSensitivity=1.8f;
            Assert.AreEqual(ChallengeTier.AtLevel,AdaptiveCoach.PreferredTier(p,id,20,90,false));
        }

        [TestCase(TrainingFocus.Mixed)]
        [TestCase(TrainingFocus.Valorant)]
        [TestCase(TrainingFocus.Overwatch)]
        public void FullDailySeriesFeedsEveryTrainableTaskInFocus(TrainingFocus focus)
        {
            var p=new UserProfile();
            p.settings.trainingFocus=focus;
            for(int day=0;day<45;day++)
            {
                var now=Start.AddDays(day);
                var plan=AdaptiveCoach.BuildSessionPlan(p,now);
                var session=new SessionRecord{sessionIndex=plan.sessionIndex,finishedPlan=true,sensVariabilityEnabled=false};
                p.sessionsStarted=plan.sessionIndex;
                foreach(var b in plan.blocks)
                {
                    now=now.AddSeconds(b.durationSec);
                    var r=Run(b.role,plan.sessionIndex);
                    r.skillId=b.skillId; r.blockIndex=b.blockIndex; r.challengeTier=b.challengeTier;
                    r.durationSec=b.durationSec; r.kinematics.kills=20; r.kinematics.accuracy=0.8f;
                    r.kinematics.eligibleSeconds=b.durationSec; r.kinematics.timeOnTarget=0.7f;
                    session.blockResults.Add(r);
                    AdaptiveCoach.UpdateProfileAfterBlock(p,r,now);
                    now=now.AddSeconds(AdaptiveCoach.RestSeconds(b.blockIndex,b.totalBlocks));
                }
                AdaptiveCoach.RecordCompletedPlan(p,session);
            }
            var ids=new HashSet<SkillId>();
            foreach(var h in p.retentionProbes)
                if (h.responseVerified) ids.Add(h.skillId);
            Assert.AreEqual(focus==TrainingFocus.Mixed ? 13 : 7,ids.Count,string.Join(",",ids));
        }
    }
}
