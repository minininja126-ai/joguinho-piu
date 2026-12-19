using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public enum StudyArm { None, Live, Stable }
    public enum StudyOutcome { Started, Awaiting, Measured, Interrupted, OutsideWindow,
        Settings, InvalidOpening, OtherTraining, Stopped, Expired, Incomplete }
    public enum StudyStatus { Active, Closed, Stopped, Expired }

    [Serializable]
    public sealed class StudyDay
    {
        public int visit, session, phase, blocks, changes;
        // Blocks arrive in plan order. Also reject a replay saved before its processed flag was written.
        public int nextBlockIndex;
        public long openTicks, closeTicks, returnTicks;
        public StudyArm arm;
        public StudyOutcome outcome;
        public float baseline, accuracy, closing, follow, followAccuracy, practice, planned;
        public float fatigue, context;
        public bool hasContext;
        public double Hours => (returnTicks-closeTicks)/(double)TimeSpan.TicksPerHour;
    }

    [Serializable]
    public sealed class IndividualRun
    {
        public int version, protocol, minutes, visits, fps;
        public long start, ended;
        public SkillId target;
        public TrainingFocus focus;
        public float sensitivity, fov, ads, dpi;
        public string model;
        public bool vsync;
        public bool graphicsLocked;
        public DisplayModeSetting displayMode;
        public int displayWidth, displayHeight;
        public int displayRefreshNum, displayRefreshDen;
        public StudyStatus status;
        public List<StudyDay> days=new List<StudyDay>();
        public StudyDay Last => days==null || days.Count==0 ? null : days[days.Count-1];
    }

    // The coin is drawn only after a qualified baseline, and persisted before
    // practice. Day n+1 closes day n before a new assignment can be made.
    public static class IndividualStudy
    {
        public const int Version=2, Limit=32, MaxDays=120;
        public static int Minutes(UserSettings s)=>s.useCustomDuration?s.customDurationMinutes:s.sessionDurationMinutes;
        public static IndividualRun Latest(UserProfile p)=>p.individualRuns==null || p.individualRuns.Count==0 ?
            null:p.individualRuns[p.individualRuns.Count-1];
        public static bool Supports(UserSettings s,SkillId id) =>
            (Minutes(s)==20 || Minutes(s)==30) && !s.allowSensVariability &&
            (id==SkillId.VAL_FLICK_CONFIRM && s.trainingFocus!=TrainingFocus.Overwatch ||
             id==SkillId.OW_REACTIVE_STRAFE && s.trainingFocus!=TrainingFocus.Valorant);
        public static bool Matches(IndividualRun r,UserSettings s,GraphicsConditionRecord effective=null)=>r!=null && r.version==Version &&
            r.protocol==AdaptiveCoach.Protocol && Supports(s,r.target) &&
            Minutes(s)==r.minutes && s.trainingFocus==r.focus && Math.Abs(s.owSensitivity-r.sensitivity)<.001f &&
            Math.Abs(s.fovHorizontal-r.fov)<.01f && Math.Abs(s.adsSensScale-r.ads)<.001f &&
            s.targetFps==r.fps && Math.Abs(s.effectiveDpi-r.dpi)<.01f && (s.botModelName??"")== (r.model??"") &&
            DisplaySettingsPolicy.AreGraphicsSettingsEquivalentForStudy(r,s,effective);

        public static bool Enroll(UserProfile p,SkillId id,DateTime now,GraphicsConditionRecord effective=null)
        {
            var s=p.settings;
            if (!Supports(s,id) || Latest(p)?.status==StudyStatus.Active) return false;
            if (p.individualRuns==null) p.individualRuns=new List<IndividualRun>();
            var run=new IndividualRun{version=Version,protocol=AdaptiveCoach.Protocol,
                start=now.Ticks,minutes=Minutes(s),target=id,focus=s.trainingFocus,sensitivity=s.owSensitivity,
                fov=s.fovHorizontal,ads=s.adsSensScale,fps=s.targetFps,dpi=s.effectiveDpi,model=s.botModelName};
            DisplaySettingsPolicy.CaptureStudyGraphicsLock(run,s,effective);
            p.individualRuns.Add(run);
            return true;
        }
        static void Close(IndividualRun r,DateTime now,StudyStatus status)
        {
            r.status=status;
            r.ended=now.Ticks;
        }
        static bool Pending(StudyDay d)=>d!=null &&
            (d.outcome==StudyOutcome.Started || d.outcome==StudyOutcome.Awaiting);
        public static void Interrupt(UserProfile p,DateTime now,StudyOutcome reason)
        {
            var r=Latest(p);
            if (r==null || r.status!=StudyStatus.Active) return;
            if (Pending(r.Last)) r.Last.outcome=reason;
            if (reason==StudyOutcome.Stopped) Close(r,now,StudyStatus.Stopped);
            else if (reason==StudyOutcome.Expired) Close(r,now,StudyStatus.Expired);
            else if (r.days.Count>=Limit) Close(r,now,StudyStatus.Closed);
        }
        public static void Refresh(UserProfile p,DateTime now)
        {
            var r=Latest(p);
            if (r==null || r.status!=StudyStatus.Active) return;
            if (now.Ticks-r.start>TimeSpan.FromDays(MaxDays).Ticks) Interrupt(p,now,StudyOutcome.Expired);
            else if (r.Last?.outcome==StudyOutcome.Awaiting &&
                now.Ticks-r.Last.closeTicks>TimeSpan.FromHours(72).Ticks) Interrupt(p,now,StudyOutcome.OutsideWindow);
        }
        public static IndividualRun Planned(UserProfile p,DateTime now,GraphicsConditionRecord effective=null)
        {
            var r=Latest(p);
            if (r==null || r.status!=StudyStatus.Active || !Matches(r,p.settings,effective) || r.start>now.Ticks ||
                now.Ticks-r.start>TimeSpan.FromDays(MaxDays).Ticks || r.days==null || r.days.Count>=Limit) return null;
            if (r.Last!=null && now.Ticks-r.Last.openTicks<TimeSpan.FromHours(18).Ticks) return null;
            return r;
        }

        public static void Begin(UserProfile p,SessionPlan plan,SessionRecord session,DateTime now,GraphicsConditionRecord effective=null)
        {
            Refresh(p,now);
            var r=Latest(p);
            if (r==null || r.status!=StudyStatus.Active) return;
            if (r.Last?.outcome==StudyOutcome.Started || r.Last?.outcome==StudyOutcome.Awaiting &&
                r.Last.visit!=r.visits) Interrupt(p,now,StudyOutcome.Interrupted);
            bool matched = Matches(r,p.settings,effective ?? session?.graphics);
            if (!matched) Interrupt(p,now,StudyOutcome.Settings);
            if (r.status!=StudyStatus.Active) return;
            session.studyVisit=++r.visits;
            session.individualStudy=matched && plan.individualStudy;
        }

        static bool Clean(IndividualRun r,BlockResult b)=>b!=null && b.completedFull && !b.settingsChanged &&
            !b.pausedDuringPractice && !b.focusLostInterrupted && !b.restBeforeModified &&
            (b.rest==null || !b.rest.Modified) && b.kinematics!=null && b.kinematics.qualified &&
            !b.variedSession && b.trainingMinutes==r.minutes &&
            (b.role==BlockRole.DailyCalibration || b.doseArmSec==0) && b.doseChangeSec==0 &&
            Math.Abs(b.sensMultiplier-1)<.001f && Math.Abs(b.sensitivity-r.sensitivity)<.001f &&
            Math.Abs(b.fov-r.fov)<.01f && b.timestampTicks>0;

        static bool Probe(IndividualRun r,BlockResult b,int index,bool closing)
        {
            if (!Clean(r,b) || b.skillId!=r.target || b.sessionIndex!=index ||
                b.role!=(closing?BlockRole.RetentionProbe:BlockRole.DailyCalibration) ||
                !(Math.Abs(b.durationSec-65)<.2f) ||
                b.seed!=1901+(int)r.target*101+(index-1)%4*421+(closing?27:0)) return false;
            var k=b.kinematics;
            return r.target==SkillId.VAL_FLICK_CONFIRM ?
                k.firstClicks>=12 && k.firstAccuracy>=0 && k.firstAccuracy<=1 &&
                    k.hitsPerSec>=0 && k.hitsPerSec<=100 :
                k.eligibleSeconds>=50 && k.firingSeconds>=.5f*k.eligibleSeconds &&
                    k.timeOnTarget>=0 && k.timeOnTarget<=1;
        }

        static float Value(IndividualRun r,BlockResult b)=>r.target==SkillId.VAL_FLICK_CONFIRM?
            b.kinematics.hitsPerSec:b.kinematics.timeOnTarget;

        public static void Opening(UserProfile p,SessionPlan plan,SessionRecord s,BlockResult b,Func<bool> drawLive)
        {
            // Last common handoff with the session snapshot before UpdateProfileAfterBlock.
            if (b != null)
                b.placementSessionEligible = s != null && plan != null && !s.sensVariabilityEnabled &&
                    !s.individualStudy && !plan.individualStudy && s.sessionIndex == b.sessionIndex &&
                    plan.sessionIndex == b.sessionIndex;
            var r=Latest(p);
            if (s.studyVisit==0 || r==null || r.status!=StudyStatus.Active || s.studyVisit!=r.visits ||
                b.role!=BlockRole.DailyCalibration || b.skillId!=r.target) return;
            int position=r.focus==TrainingFocus.Mixed && r.target==SkillId.OW_REACTIVE_STRAFE ? 1:0;
            var now=new DateTime(Math.Max(0,Math.Min(DateTime.MaxValue.Ticks,b.timestampTicks)),DateTimeKind.Utc);
            bool ok=Matches(r,p.settings,s.graphics) && s.trainingFocus==r.focus && !s.sensVariabilityEnabled &&
                (s.graphics==null || s.graphics.graphicsConfigChangesDuringSession==0) &&
                b.blockIndex==position && s.blockResults.Count==position+1 && s.sessionIndex==plan.sessionIndex &&
                s.blockResults.TrueForAll(x=>Clean(r,x)) && Probe(r,b,s.sessionIndex,false) &&
                b.timestampTicks>=r.start && b.timestampTicks-r.start<=TimeSpan.FromDays(MaxDays).Ticks;
            var previous=r.Last;
            if (previous!=null && previous.visit==r.visits) return;
            float value=ok?Value(r,b):0;
            if (previous?.outcome==StudyOutcome.Awaiting)
            {
                previous.returnTicks=b.timestampTicks;
                previous.follow=value;
                previous.followAccuracy=ok?b.kinematics.firstAccuracy:0;
                previous.outcome=!ok ? StudyOutcome.InvalidOpening :
                    previous.visit+1!=r.visits || previous.session+1!=s.sessionIndex ? StudyOutcome.Interrupted :
                    previous.Hours<22 || previous.Hours>72 ? StudyOutcome.OutsideWindow : StudyOutcome.Measured;
                if (r.days.Count==Limit) { Close(r,now,StudyStatus.Closed); return; }
            }
            if (!ok || !plan.individualStudy || !s.individualStudy || plan.studyTarget!=r.target ||
                r.days.Count>=Limit || previous!=null && b.timestampTicks-previous.openTicks<TimeSpan.FromHours(18).Ticks) return;
            float seconds=0;
            foreach(var spec in plan.blocks)
                if (spec.role==BlockRole.AdaptiveCore && spec.skillId==r.target) seconds+=spec.durationSec;
            if (seconds<60) return;
            var arm=drawLive()?StudyArm.Live:StudyArm.Stable;
            foreach(var spec in plan.blocks)
                if (spec.role==BlockRole.AdaptiveCore && spec.skillId==r.target) spec.studyArm=arm;
            r.days.Add(new StudyDay {session=s.sessionIndex,visit=s.studyVisit,phase=(s.sessionIndex-1)%4,
                baseline=value,accuracy=b.kinematics.firstAccuracy,openTicks=b.timestampTicks,planned=seconds,arm=arm});
        }

        public static void Finish(UserProfile p,SessionRecord s,DateTime now)
        {
            var r=Latest(p);
            if (s.studyVisit==0 || r==null || r.status!=StudyStatus.Active || r.visits!=s.studyVisit) return;
            var d=r.Last;
            if (d==null || d.outcome==StudyOutcome.Measured) return;
            if (d.outcome==StudyOutcome.Awaiting && d.visit!=s.studyVisit)
            { Interrupt(p,now,StudyOutcome.InvalidOpening); return; }
            if (d.outcome!=StudyOutcome.Started || d.visit!=s.studyVisit) return;
            var closing=s.blockResults.Find(b=>b.role==BlockRole.RetentionProbe && b.skillId==r.target);
            bool valid=s.individualStudy && Matches(r,p.settings,s.graphics) && s.finishedPlan && !s.sensVariabilityEnabled &&
                (s.graphics==null || s.graphics.graphicsConfigChangesDuringSession==0) &&
                s.sessionIndex==d.session && s.trainingFocus==r.focus && Probe(r,closing,s.sessionIndex,true) &&
                closing.timestampTicks>d.openTicks && closing.timestampTicks-d.openTicks<TimeSpan.FromHours(3).Ticks;
            foreach (var b in s.blockResults)
            {
                valid&=Clean(r,b) && b.doseArmSec==0 && b.individualStudy && b.sessionIndex==s.sessionIndex;
                if (b.role==BlockRole.TransferCheck && b.transfer!=null && b.transfer.complete &&
                    b.skillId==(r.target==SkillId.VAL_FLICK_CONFIRM?SkillId.VAL_REVEAL:SkillId.OW_REACQUIRE))
                { d.hasContext=true; d.context=b.transfer.primary; }
                if (b.skillId!=r.target || b.role!=BlockRole.AdaptiveCore) continue;
                d.blocks++;
                d.practice+=b.durationSec;
                d.changes+=b.liveChanges;
                d.fatigue=Math.Max(d.fatigue,b.fatigueIndex);
                valid&=b.studyArm==d.arm && b.studyRecalibrationApplied && b.challengeTier==ChallengeTier.AtLevel &&
                    b.timestampTicks>d.openTicks && closing!=null && b.timestampTicks<closing.timestampTicks;
            }
            if (!valid || !(Math.Abs(d.practice-d.planned)<.5f) || d.arm==StudyArm.Stable && d.changes!=0)
            { Interrupt(p,now,StudyOutcome.Incomplete); return; }
            d.closeTicks=closing.timestampTicks;
            d.closing=Value(r,closing);
            d.outcome=StudyOutcome.Awaiting;
        }
    }
}
