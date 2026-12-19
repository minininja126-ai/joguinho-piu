using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public static partial class SpacingCoach
    {
        public const int EarlyRequired=3;
        private const int EarlyWindow=6;
        private const int EarlyDays=21;

        internal static bool IsAnchor(SkillId id) =>
            id==SkillId.VAL_FLICK_CONFIRM || id==SkillId.OW_REACTIVE_STRAFE;

        // Priority may move a task into a slot that lends time to a dose study.
        // Protect the entire planned trial, independent of the randomized sign.
        // With equal core time before exchanges, keep the same exchange size.
        internal static bool ProtectSchedule(SkillId id,SessionPlan ordinary,SessionPlan candidate)
        {
            if (ordinary.blocks.Count!=candidate.blocks.Count) return false;
            float before=0, after=0;
            int shiftBefore=0, shiftAfter=0;
            for (int i=0;i<ordinary.blocks.Count;i++)
            {
                var a=ordinary.blocks[i];
                var b=candidate.blocks[i];
                if (a.role!=b.role || a.isStandardizedProbe &&
                    (a.skillId!=b.skillId || a.doseSeries!=b.doseSeries || a.doseTrialNumber!=b.doseTrialNumber ||
                     a.doseArmSec!=b.doseArmSec || Math.Abs(a.doseBaseSeconds-b.doseBaseSeconds)>.01f)) return false;
                if (a.role!=BlockRole.AdaptiveCore) continue;
                if (a.skillId==id) { before+=a.durationSec-a.doseChangeSec; shiftBefore+=a.doseChangeSec; }
                if (b.skillId==id) { after+=b.durationSec-b.doseChangeSec; shiftAfter+=b.doseChangeSec; }
            }
            if (Math.Abs(before-after)<.01f) return shiftBefore==shiftAfter;
            return after-before>Math.Abs(shiftBefore)+Math.Abs(shiftAfter);
        }

        // A completed ordinary practice can start a clock, never a contrast.
        // No inference across missing sessions, changed controls or interruptions.
        public static void RecordPractice(UserProfile p,SessionRecord session)
        {
            if (!session.finishedPlan || session.sensVariabilityEnabled || session.sessionIndex<=0 ||
                session.blockResults.Count==0 || session.trainingFocus!=p.settings.trainingFocus) return;
            int minutes=session.blockResults[0].trainingMinutes;
            if (minutes<15) return;
            foreach (var b in session.blockResults)
                if (!b.completedFull || b.settingsChanged || b.focusLostInterrupted || b.pausedDuringPractice ||
                    b.variedSession || b.kinematics==null || !b.kinematics.qualified ||
                    b.role==BlockRole.MotorVariability || b.rest!=null && b.rest.Modified ||
                    b.sessionIndex!=session.sessionIndex || b.trainingMinutes!=minutes ||
                    !(Math.Abs(b.sensMultiplier-1)<=.001f) || !(Math.Abs(b.sensitivity-p.settings.owSensitivity)<.001f) ||
                    !(Math.Abs(b.fov-p.settings.fovHorizontal)<.01f)) return;
            foreach (var b in session.blockResults)
            {
                if (b.role!=BlockRole.AdaptiveCore || b.durationSec<30 ||
                    IsAnchor(b.skillId) ||
                    SkillExecution.Label(b.skillId).Length==0) continue;
                var state=p.skills.Find(s=>s.skillId==b.skillId);
                if (state==null || state.lastExposureSession!=session.sessionIndex ||
                    state.lastValidTicks<b.timestampTicks || state.lastPracticedTicks!=state.lastValidTicks) continue;
                state.spacingPracticeSession=session.sessionIndex;
                state.spacingPracticeTicks=state.lastValidTicks;
                state.spacingPracticeMinutes=minutes;
                state.spacingPracticeFocus=session.trainingFocus;
                state.spacingPracticeSens=b.sensitivity;
                state.spacingPracticeFov=b.fov;
                state.spacingPracticeAds=p.settings.adsSensScale;
            }
        }

        private static bool PracticeMatches(UserProfile p,SkillState s,int minutes,long now) =>
            s!=null && s.spacingPracticeTicks>0 && s.spacingPracticeTicks<now &&
            s.spacingPracticeSession==p.sessionsStarted && s.lastExposureSession==s.spacingPracticeSession &&
            s.lastPracticedTicks==s.spacingPracticeTicks && s.lastValidTicks==s.spacingPracticeTicks &&
            s.spacingPracticeMinutes==minutes && s.spacingPracticeFocus==p.settings.trainingFocus &&
            Math.Abs(s.spacingPracticeSens-p.settings.owSensitivity)<.001f &&
            Math.Abs(s.spacingPracticeFov-p.settings.fovHorizontal)<.01f &&
            (s.skillId!=SkillId.SHARED_ADS_PRECISION || Math.Abs(s.spacingPracticeAds-p.settings.adsSensScale)<.001f);

        // The four-hour layout tolerance alone can leave two entirely
        // different schedules. Recheck the matched endpoints on the clock.
        private static bool SameTime(Return x,Return y) =>
            SimilarClock(x.a.timestampTicks,y.a.timestampTicks,1) &&
            SimilarClock(x.b.timestampTicks,y.b.timestampTicks,1);

        // Restrict the early screen to scheduled first -> second checks. A recheck
        // cannot become a baseline here. Every visit has at most one owner.
        private static bool ScheduledPair(Return item)
        {
            var a=item.a;
            if (a.role!=BlockRole.SkillCheck || a.spacingMinutes<15 || !a.planVerified) return false;
            return a.focus==TrainingFocus.Mixed ?
                (a.checkPosition==2 || a.checkPosition==3) && a.sessionIndex%3==2 :
                a.checkPosition==1 && a.sessionIndex%2==1;
        }

        private static List<Return> Window(List<Return> series)
        {
            var result=new List<Return>();
            foreach (var r in series)
            {
                if (ScheduledPair(r)) result.Add(r);
                if (result.Count==EarlyWindow) break;
            }
            return result;
        }

        private static int Weekday(Return r)=>(int)(r.b.timestampTicks/TimeSpan.TicksPerDay%7);

        private static void ScreenRotation(SpacingBand report,List<Return> longer,List<Return> shorter,long now,int required=EarlyRequired)
        {
            var x=Window(longer);
            var y=Window(shorter);
            report.earlySupport=Math.Min(x.Count,y.Count);
            if (report.earlySupport<required || report.calendarConflict ||
                now-x[0].b.timestampTicks>TimeSpan.FromDays(EarlyDays).Ticks ||
                now-y[0].b.timestampTicks>TimeSpan.FromDays(PairDays).Ticks) return;
            // Repeated looks are more frequent in concentrated practice. Ask for
            // one more replication if even these six returns fit inside eight weeks.
            long oldest=Math.Min(x[required-1].b.timestampTicks,y[required-1].b.timestampTicks);
            long newest=Math.Max(x[0].b.timestampTicks,y[0].b.timestampTicks);
            if (required==EarlyRequired && newest-oldest<=TimeSpan.FromDays(PairDays).Ticks)
            {
                report.frequent=true;
                if (report.earlySupport<EarlyRequired+1) return;
            }
            // At least two distinct days in each arm, one in common and
            // interleaved observations. Time trends can mimic a gap effect.
            int a=Weekdays(x), b=Weekdays(y);
            if ((a & (a-1))==0 || (b & (b-1))==0 || (a & b)==0)
            {
                report.calendarConflict=true;
                return;
            }
            if (x[0].a.timestampTicks<=y[y.Count-1].b.timestampTicks ||
                y[0].a.timestampTicks<=x[x.Count-1].b.timestampTicks) return;
            var id=x[0].a.skillId;
            bool track=SkillCatalog.IsTrack(id);
            var visits=new HashSet<int>();
            foreach (var list in new[]{x,y})
                foreach (var r in list)
                    if (!visits.Add(r.a.sessionIndex) || !visits.Add(r.b.sessionIndex) ||
                        r.a.checkPosition!=x[0].a.checkPosition || !r.hasError || Math.Abs(r.gain)>.35f ||
                        !SimilarClock(x[0].b.timestampTicks,r.b.timestampTicks,2) ||
                        !SimilarClock(x[0].a.timestampTicks,r.a.timestampTicks,2) ||
                        Math.Abs(x[0].a.spacingWarmupSec-r.a.spacingWarmupSec)>2) return;

            // Use all recent scheduled returns, including ones with unmatched
            // doses, as a veto. Require agreement on the task-specific error.
            var slow=x.ConvertAll(r=>r.b.value);
            var fast=y.ConvertAll(r=>r.b.value);
            float baseline=Median(fast), gap=baseline-Median(slow);
            float unit=track ? 1 : baseline;
            float noise=(float)Math.Sqrt((Math.Pow(DspSignal.StdDevSample(slow),2)+
                Math.Pow(DspSignal.StdDevSample(fast),2))*.5);
            if (gap<Math.Max((track ? .07f : .09f)*unit,1.75f*noise) || gap>.35f*unit ||
                slow[slow.Count-1]+.01f*unit>fast[0] ||
                Median(x.ConvertAll(r=>r.b.skillErrorRate))-Median(y.ConvertAll(r=>r.b.skillErrorRate))<.04f ||
                Median(x.ConvertAll(r=>r.gain))-Median(y.ConvertAll(r=>r.gain))>-.03f) return;
            if (!track && (x.Exists(r=>r.trade) ||
                Median(x.ConvertAll(r=>r.b.accuracy))-Median(y.ConvertAll(r=>r.b.accuracy))>=.03f)) return;

            // No outcome-based rematching. Require independent replications
            // under comparable practice conditions AND within a common weekday.
            var used=new HashSet<int>();
            var weekdayDiffs=new List<float>();
            var phaseDiffs=new List<float>();
            foreach (var l in x)
            {
                Return best=null;
                long distance=long.MaxValue;
                foreach (var s in y)
                {
                    if (!SameTime(l,s)) continue;
                    if (l.b.sessionIndex%4==s.b.sessionIndex%4)
                        phaseDiffs.Add(-Change(id,s.b.value,l.b.value));
                    if (Weekday(l)==Weekday(s)) weekdayDiffs.Add(-Change(id,s.b.value,l.b.value));
                    if (used.Contains(s.a.sessionIndex) || !Compatible(l,s)) continue;
                    long d=Math.Abs(l.a.timestampTicks-s.a.timestampTicks);
                    if (d<distance) { best=s; distance=d; }
                }
                if (best==null) continue;
                if (l.gain-best.gain>.02f || l.b.skillErrorRate<=best.b.skillErrorRate ||
                    (!track && l.b.accuracy-best.b.accuracy>=.03f)) return;
                used.Add(best.a.sessionIndex);
            }
            if (Median(weekdayDiffs)>=.04f && Median(phaseDiffs)>=.04f && used.Count>=2) report.provisionalTicks=x[0].b.timestampTicks;
        }
    }
}
