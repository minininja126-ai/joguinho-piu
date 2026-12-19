using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public sealed class SpacingBand
    {
        public int count, matches;
        public float median;
        public bool repeatedLoss, calendarConflict, frequent;
        public int earlySupport;
        public long provisionalTicks;
    }

    public sealed class SpacingReport
    {
        public readonly SpacingBand[] bands = {new SpacingBand(),new SpacingBand(),new SpacingBand(),new SpacingBand()};
        public int currentBand = -1;
        public bool due, comparableNow;
        public long signalTicks;
        public float Bonus => !due ? 0 : signalTicks>0 ? 1.2f : 2.4f;
        public int visits;
        public double lastHours;
        public float lastChange, lastWithin, lastAccuracy;
        public bool hasClosing, trade;
    }

    // Associations within one player's standardized openings. Never infer a
    // physiological memory trace from a score or an immediate post-practice peak.
    public static partial class SpacingCoach
    {
        public const int Required = 6;
        private const int Version = 1;
        private const int HorizonDays = 180;
        private const int PairDays = 56;
        private const int FreshDays = 35;
        public static readonly string[] Labels = { "22–35 h", "36–59 h", "60–107 h", "108–180 h" };
        public static int Band(double hours) => !(hours>=22 && hours<=180) ? -1 :
            hours<36 ? 0 : hours<60 ? 1 : hours<108 ? 2 : 3;

        // Only stamp a finished session. Invalid observations cannot bridge a gap.
        // A daily anchor measured twice without extra practice is its own layout.
        public static void VerifyVisit(UserProfile p, SessionRecord session, RetentionProbeRecord opening, float seconds)
        {
            if (!session.finishedPlan || session.sensVariabilityEnabled || opening.restModified ||
                opening.varied || opening.protocol!=AdaptiveCoach.Protocol || opening.timestampTicks<=0) return;
            bool daily=opening.role==BlockRole.DailyCalibration;
            if (!daily && opening.role!=BlockRole.SkillCheck) return;
            if (opening.checkPosition<0 || opening.checkPosition>=session.blockResults.Count) return;
            var test=session.blockResults[opening.checkPosition];
            if (test.blockIndex!=opening.checkPosition || test.role!=opening.role || test.skillId!=opening.skillId || test.trainingMinutes<10 ||
                test.sessionIndex!=opening.sessionIndex || session.trainingFocus!=opening.focus) return;
            long end=0;
            float warmup=0;
            foreach (var b in session.blockResults)
            {
                if (!b.completedFull || b.settingsChanged || b.focusLostInterrupted || b.pausedDuringPractice ||
                    b.variedSession || b.kinematics==null || !b.kinematics.qualified ||
                    b.role==BlockRole.MotorVariability || b.rest!=null && b.rest.Modified) return;
                if (b.blockIndex<test.blockIndex) warmup+=b.durationSec+(b.rest?.elapsedSec ?? 0);
                if (b.skillId!=opening.skillId || b.blockIndex<=test.blockIndex) continue;
                if (Math.Abs(b.sensitivity-opening.sensitivity)>=.001f || Math.Abs(b.fov-opening.fov)>=.01f ||
                    Math.Abs(b.sensMultiplier-1)>.001f) return;
                if (b.role==BlockRole.AdaptiveCore || b.role==BlockRole.OverloadPush)
                    end=Math.Max(end,b.timestampTicks);
            }
            if (daily)
            {
                var close=p.retentionProbes.FindLast(h=>h.sessionIndex==opening.sessionIndex &&
                    h.skillId==opening.skillId && h.role==BlockRole.RetentionProbe);
                if (close==null || close.protocol!=opening.protocol || close.focus!=opening.focus ||
                    Math.Abs(close.activeSeconds-opening.activeSeconds)>.2f || close.timestampTicks<=end ||
                    Math.Abs(close.sensitivity-opening.sensitivity)>=.001f || Math.Abs(close.fov-opening.fov)>=.01f ||
                    close.restModified || close.varied || !ValidValue(close)) return;
                opening.spacingClosing=close.value;
                end=close.timestampTicks;
            }
            // A follow-up can end the pair even without new practice that day.
            if (!daily && seconds==0) end=opening.timestampTicks;
            else if (end<=opening.timestampTicks || end-opening.timestampTicks>TimeSpan.FromHours(3).Ticks) return;
            opening.spacingMinutes=test.trainingMinutes;
            opening.spacingWarmupSec=warmup;
            opening.spacingEndTicks=end;
            opening.spacingVersion=Version;
        }

        private sealed class Return
        {
            public RetentionProbeRecord a,b;
            public float gain,accuracy,error;
            public double hours;
            public bool trade,hasError;
        }

        private static bool ValidValue(RetentionProbeRecord h)
        {
            bool tracking=SkillCatalog.IsTrack(h.skillId);
            return h.value>0 && h.value<=(tracking ? 1 : 100) && h.accuracy>=0 && h.accuracy<=1 &&
                (tracking || h.observations>=(h.skillId==SkillId.SHARED_SWITCH_BURST ? 6 : 12));
        }

        private static bool Matches(RetentionProbeRecord h, UserSettings opt, int minutes, long now)
        {
            bool daily=h.skillId==SkillId.VAL_FLICK_CONFIRM || h.skillId==SkillId.OW_REACTIVE_STRAFE;
            float seconds=daily && minutes>=20 ? 65 : 45;
            return h.spacingVersion==Version && h.protocol==AdaptiveCoach.Protocol && h.spacingMinutes==minutes &&
                h.sessionIndex>0 && h.timestampTicks>0 && h.spacingEndTicks>=h.timestampTicks && h.spacingEndTicks<=now &&
                h.spacingEndTicks-h.timestampTicks<=TimeSpan.FromHours(3).Ticks && h.spacingWarmupSec>=0 &&
                h.exposureSeconds>=0 && h.exposureSeconds<float.PositiveInfinity && h.planSeconds>=0 && h.planSeconds<5400 &&
                now-h.timestampTicks<=TimeSpan.FromDays(HorizonDays).Ticks && h.focus==opt.trainingFocus &&
                !h.restModified && !h.varied && h.role==(daily ? BlockRole.DailyCalibration : BlockRole.SkillCheck) &&
                Math.Abs(h.sensitivity-opt.owSensitivity)<.001f && Math.Abs(h.fov-opt.fovHorizontal)<.01f &&
                Math.Abs(h.activeSeconds-seconds)<.2f &&
                (h.skillId!=SkillId.SHARED_ADS_PRECISION || Math.Abs(h.adsScale-opt.adsSensScale)<.001f) &&
                ValidValue(h);
        }

        private static float Change(SkillId id,float from,float to) =>
            SkillCatalog.IsTrack(id) ? to-from : to/from-1;

        private static Return Measure(RetentionProbeRecord a,RetentionProbeRecord b)
        {
            if (a.sessionIndex+1!=b.sessionIndex || a.checkPosition!=b.checkPosition ||
                Math.Abs(a.spacingWarmupSec-b.spacingWarmupSec)>2 ||
                (a.planVerified ? a.doseCoreBlocks<1 || a.planSeconds<30 :
                    a.role!=BlockRole.DailyCalibration || a.planSeconds!=0) ||
                Math.Abs(b.exposureSeconds-a.exposureSeconds-a.planSeconds)>.5f) return null;
            double hours=((b.timestampTicks-a.spacingEndTicks)/(double)TimeSpan.TicksPerSecond-b.activeSeconds)/3600;
            if (Band(hours)<0) return null;
            bool hasError=a.hasSkillError && b.hasSkillError && a.skillErrorRate>=0 && a.skillErrorRate<=1 &&
                b.skillErrorRate>=0 && b.skillErrorRate<=1;
            return new Return { a=a,b=b,hours=hours,gain=Change(a.skillId,a.value,b.value),
                accuracy=b.accuracy-a.accuracy,hasError=hasError,error=b.skillErrorRate-a.skillErrorRate,
                trade=!SkillCatalog.IsTrack(a.skillId) && AdaptiveCoach.SpeedAccuracyTrade(a.value,b.value,a.accuracy,b.accuracy) };
        }

        private static bool SimilarClock(long a,long b,int hours=4)
        {
            long distance=Math.Abs(a-b)%TimeSpan.TicksPerDay;
            return Math.Min(distance,TimeSpan.TicksPerDay-distance)<=TimeSpan.FromHours(hours).Ticks;
        }

        // Match by design variables only, never by outcome. Do not reuse an
        // opening as the endpoint of one contrast and baseline of another.
        private static bool Compatible(Return longer,Return shorter)
        {
            var x=longer.a;
            var y=shorter.a;
            return Math.Abs(x.sessionIndex-y.sessionIndex)>1 && x.planTier==y.planTier &&
                x.checkPosition==y.checkPosition && x.planVerified==y.planVerified &&
                x.planOverload==y.planOverload && x.doseCoreBlocks==y.doseCoreBlocks &&
                x.doseArmSec==y.doseArmSec && x.planDoseChangeSec==y.planDoseChangeSec &&
                Math.Abs(x.planSeconds-y.planSeconds)<=.15f*Math.Min(x.planSeconds,y.planSeconds) &&
                Math.Abs(x.spacingWarmupSec-y.spacingWarmupSec)<=2 &&
                Math.Abs(x.timestampTicks-y.timestampTicks)<=TimeSpan.FromDays(PairDays).Ticks &&
                longer.hours-shorter.hours>=18 &&
                (x.role!=BlockRole.SkillCheck || SameTime(longer,shorter)) &&
                SimilarClock(x.timestampTicks,y.timestampTicks) && SimilarClock(longer.b.timestampTicks,shorter.b.timestampTicks);
        }

        private static float Median(List<float> values)
        {
            if (values.Count==0) return 0;
            values.Sort();
            return (values[(values.Count-1)/2]+values[values.Count/2])*.5f;
        }

        // A matched subset cannot overrule the entire observed series. Assess
        // variation inside each gap separately, in chronological order. This
        // veto uses overlapping information and is not a second significance test.
        private static bool Separated(List<Return> longer,List<Return> shorter)
        {
            const int recent=24;
            var x=new List<float>();
            var y=new List<float>();
            var dx=new List<float>();
            var dy=new List<float>();
            int xSeeds=0,ySeeds=0;
            void Values(List<Return> group,List<float> values,List<float> diff,ref int phases)
            {
                foreach (var r in group)
                {
                    if (values.Count>=recent) break;
                    if (values.Count>0) diff.Add(r.b.value-values[values.Count-1]);
                    values.Add(r.b.value);
                    phases |= 1 << (r.b.sessionIndex%4);
                }
            }
            Values(longer,x,dx,ref xSeeds);
            Values(shorter,y,dy,ref ySeeds);
            if (x.Count<Required || y.Count<Required) return false;
            int common=xSeeds & ySeeds;
            if (longer[0].a.role==BlockRole.DailyCalibration && (common & (common-1))==0) return false;
            float noise=(float)Math.Sqrt((Math.Pow(DspSignal.StdDevSample(dx),2)+Math.Pow(DspSignal.StdDevSample(dy),2))/4);
            float reference=Median(y);
            float threshold=SkillCatalog.IsTrack(longer[0].a.skillId) ? .04f : .06f*reference;
            return reference-Median(x)>=Math.Max(threshold,1.25f*noise);
        }

        private static int Weekdays(List<Return> values)
        {
            int mask=0;
            for (int i=0;i<Math.Min(24,values.Count);i++)
                mask |= 1 << (int)((values[i].b.timestampTicks/TimeSpan.TicksPerDay)%7);
            return mask;
        }

        private static void Compare(SpacingBand report, List<Return> longer,List<Return> shorter,long now)
        {
            var used=new HashSet<int>();
            int matches=0;
            var errors=new List<float>();
            int early=0, drops=0, hits=0, agree=0;
            var net=new List<float>();
            var precision=new List<float>();
            int tradeConflicts=0;
            var matchedLong=new List<Return>();
            var matchedShort=new List<Return>();
            long last=0;
            bool valid=true;
            foreach (var x in longer)
            {
                if (used.Contains(x.a.sessionIndex) || used.Contains(x.b.sessionIndex)) continue;
                Return best=null;
                long distance=long.MaxValue;
                foreach (var y in shorter)
                {
                    if (used.Contains(y.a.sessionIndex) || used.Contains(y.b.sessionIndex) || !Compatible(x,y)) continue;
                    long separation=Math.Abs(x.a.timestampTicks-y.a.timestampTicks);
                    if (separation<distance) { best=y; distance=separation; }
                }
                if (best==null) continue;
                matchedLong.Add(x);
                matchedShort.Add(best);
                used.Add(x.a.sessionIndex); used.Add(x.b.sessionIndex);
                used.Add(best.a.sessionIndex); used.Add(best.b.sessionIndex);
                if (x.a.timestampTicks<best.a.timestampTicks) early++;
                last=Math.Max(last,x.b.timestampTicks);
                bool tracking=SkillCatalog.IsTrack(x.a.skillId);
                float floor=tracking ? .04f : .06f;
                // Two checks: what remained relative to each opening, and the
                // return itself. Consecutive long gaps can have two low openings.
                // Equal weights are a conservative design choice, not a fitted coefficient.
                float endpoint=Change(x.a.skillId,best.b.value,x.b.value);
                float delta=x.gain-best.gain;
                float contrast=(delta+endpoint)*.5f;
                net.Add(delta);
                precision.Add((x.accuracy-best.accuracy+x.b.accuracy-best.b.accuracy)*.5f);
                if (!tracking && (x.trade || x.b.accuracy-best.b.accuracy>=.03f)) tradeConflicts++;
                if (contrast<=-floor) hits++;
                if (contrast<0 && endpoint<0) agree++;
                if (x.gain<=-floor/2) drops++;
                if (x.hasError && best.hasError)
                    errors.Add((x.error-best.error+x.b.skillErrorRate-best.b.skillErrorRate)*.5f);
                if (Math.Abs(x.gain)>.35f || Math.Abs(best.gain)>.35f || Math.Abs(endpoint)>.35f) valid=false;
                if (++matches==Required) break;
            }
            report.matches=matches;
            // If long gaps always end on Monday we cannot separate the calendar
            // from the gap. Keep reporting the observations without intervening.
            int weekdays=Weekdays(longer) & Weekdays(shorter);
            report.calendarConflict=matches==Required && (weekdays & (weekdays-1))==0;
            if (matches==Required && longer[0].a.role==BlockRole.SkillCheck)
            {
                var byDay=new List<float>();
                var byPhase=new List<float>();
                foreach (var l in matchedLong)
                    foreach (var s in matchedShort)
                    {
                        float difference=-Change(l.a.skillId,s.b.value,l.b.value);
                        if (Weekday(l)==Weekday(s)) byDay.Add(difference);
                        if (l.b.sessionIndex%4==s.b.sessionIndex%4) byPhase.Add(difference);
                    }
                if (Median(byDay)<.03f || Median(byPhase)<.03f) valid=false;
            }
            report.repeatedLoss=!report.calendarConflict && valid && matches==Required && early>=1 && early<Required &&
                hits>=Required-1 && agree==Required && drops>=Required/2 && Median(net)<=-.03f &&
                tradeConflicts<=1 && Median(precision)<.03f && errors.Count>=Required-1 && Median(errors)>=.02f &&
                errors.FindAll(v=>v>0).Count>=Required-2 &&
                now-last<=TimeSpan.FromDays(FreshDays).Ticks && Separated(longer,shorter);
        }

        public static SpacingReport Describe(UserProfile p,SkillId id,DateTime now)
        {
            var report=new SpacingReport();
            var opt=p.settings;
            int minutes=opt.useCustomDuration ? opt.customDurationMinutes : opt.sessionDurationMinutes;
            if (minutes<10 || SkillExecution.Label(id).Length==0) return report;
            var bands=new[]{new List<Return>(),new List<Return>(),new List<Return>(),new List<Return>()};
            RetentionProbeRecord newer=null, latest=null;
            for (int i=p.retentionProbes.Count-1;i>=0;i--)
            {
                var h=p.retentionProbes[i];
                if (h.skillId!=id || h.role!=BlockRole.DailyCalibration && h.role!=BlockRole.SkillCheck) continue;
                if (!Matches(h,opt,minutes,now.Ticks)) { newer=null; continue; }
                if (latest==null) latest=h;
                report.visits++;
                if (newer!=null)
                {
                    var item=Measure(h,newer);
                    if (item!=null)
                    {
                        bands[Band(item.hours)].Add(item);
                        if (report.lastHours==0)
                        {
                            report.lastHours=item.hours;
                            report.lastChange=item.gain;
                            report.lastAccuracy=item.accuracy;
                            report.trade=item.trade;
                            report.hasClosing=h.role==BlockRole.DailyCalibration && h.spacingClosing>0;
                            if (report.hasClosing) report.lastWithin=Change(id,h.value,h.spacingClosing);
                        }
                    }
                }
                newer=h;
            }
            for (int i=0;i<bands.Length;i++)
            {
                var group=report.bands[i];
                group.count=bands[i].Count;
                group.median=Median(bands[i].ConvertAll(x=>x.gain));
                if (i>0 && group.count>0 && bands[0].Count>0)
                {
                    Compare(group,bands[i],bands[0],now.Ticks);
                    if (latest.role==BlockRole.SkillCheck && !group.repeatedLoss)
                        ScreenRotation(group,bands[i],bands[0],now.Ticks);
                }
            }
            if (latest==null) return report;
            var state=p.skills.Find(s=>s.skillId==id);
            bool tested=latest.sessionIndex==p.sessionsStarted && (latest.planVerified ||
                latest.role==BlockRole.DailyCalibration) &&
                (state==null || state.lastPracticedTicks-latest.spacingEndTicks<=TimeSpan.TicksPerSecond);
            bool practiced=latest.role==BlockRole.SkillCheck && PracticeMatches(p,state,minutes,now.Ticks);
            if (!tested && !practiced) return report;
            long end=tested ? latest.spacingEndTicks : state.spacingPracticeTicks;
            double hours=(now.Ticks-end)/(double)TimeSpan.TicksPerHour;
            report.currentBand=Band(hours);
            if (report.currentBand<=0) return report;
            var current=report.bands[report.currentBand];
            if (!current.repeatedLoss)
            {
                if (current.provisionalTicks<=0 || current.provisionalTicks<=(state?.spacingSignalUsed ?? 0))
                    return report;
                report.signalTicks=current.provisionalTicks;
            }
            int similar=0;
            foreach (var r in bands[report.currentBand])
                if (Math.Abs(hours-r.hours)<=8 && SimilarClock(now.Ticks,r.b.timestampTicks,latest.role==BlockRole.SkillCheck ? 1 : 4) &&
                    SimilarClock(tested ? latest.timestampTicks : end,tested ? r.a.timestampTicks : r.a.spacingEndTicks) &&
                    ++similar>=2) { report.comparableNow=true; break; }
            report.due=report.comparableNow && !opt.disableSpacingPriority && !opt.allowSensVariability;
            return report;
        }
    }
}
