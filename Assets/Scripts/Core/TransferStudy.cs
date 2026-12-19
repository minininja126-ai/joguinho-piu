using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    [Serializable]
    public sealed class TransferVisit
    {
        public SkillId id;
        public int protocol, serial, seed, session, minutes;
        public TrainingFocus focus;
        public long ticks;
        public float sensitivity, fov, reference, accuracy;
        public TransferReading reading;
    }

    public sealed class TransferReport
    {
        public TransferVisit last;
        public int days, batches, partial;
        public long comparedThrough;
        public int progress => days%16;
        public bool referenceUp, contextUp, conflict;
        public float referenceDelta, contextDelta, initialContext, latestContext;
        public bool comparable => batches>=4;
        public string Verdict => !comparable ? "Aguardando duas séries de oito dias válidos." :
            conflict ? "Ritmo e precisão em conflito. Resultado inconclusivo." :
            referenceUp && contextUp ? "Melhora consistente na referência e no contexto." :
            contextUp ? "Só o contexto passou o critério de melhora." :
            referenceUp ? "Só a referência passou o critério de melhora." :
            "Sem evidência suficiente de melhora conjunta.";
    }

    // One-way evaluation. A visit is never used to tune task selection,
    // difficulty, rest or duration. Retention and dose keep their own protocol.
    public static class TransferStudy
    {
        public static bool Available(TrainingFocus focus,SkillId id) =>
            id==SkillId.VAL_REVEAL ? focus!=TrainingFocus.Overwatch :
            id==SkillId.OW_REACQUIRE && focus!=TrainingFocus.Valorant;
        static bool Fraction(float v)=>v>=0 && v<=1;
        static bool Valid(TransferVisit v)
        {
            var r=v.reading;
            bool val=v.id==SkillId.VAL_REVEAL;
            int n=val?TransferForm.Exits:v.minutes<20?12:20;
            if (r==null || r.version!=TransferForm.Version || !r.complete || v.protocol!=AdaptiveCoach.Protocol ||
                v.minutes<12 || v.minutes>90 || v.session<=0 || v.serial<v.session || v.ticks<=0 ||
                v.seed!=TransferForm.Seed(v.serial,v.id) || !Available(v.focus,v.id) ||
                (val ? r.count<n || r.count>900 || r.special<4 || r.special>=r.count ||
                    Math.Abs(r.special-r.count/3f)>2.01f : r.count!=n || r.special!=n/2) || r.early<0 ||
                !(v.reference>0 && v.reference<=(val?100:1)) || !Fraction(v.accuracy) ||
                !(r.primary>=0 && r.primary<=(val?15:1)) || !Fraction(r.precision) ||
                !Fraction(r.regularRate) || !Fraction(r.specialRate)) return false;
            float average=(r.regularRate*(r.count-r.special)+r.specialRate*r.special)/r.count;
            return Math.Abs(average-r.precision)<.0001f &&
                (val ? Math.Abs(r.primary*(v.minutes<20?45:65)-r.precision*r.count)<.001f :
                    Math.Abs(r.primary-r.precision)<.0001f);
        }

        public static void Record(UserProfile p,SessionRecord session)
        {
            if (!session.finishedPlan || session.sensVariabilityEnabled || p.settings.allowSensVariability ||
                session.trainingFocus!=p.settings.trainingFocus || session.sessionIndex!=p.sessionsStarted ||
                p.transferSerial<=0 || session.blockResults.Count==0) return;
            var blocks=session.blockResults;
            int minutes=blocks[0].trainingMinutes;
            bool mixed=session.trainingFocus==TrainingFocus.Mixed;
            int anchors=mixed?2:1;
            if (minutes<12 || (mixed && minutes>=15 && session.sessionIndex%3!=1)) return;
            int pairs=AdaptiveCoach.PracticePairs(minutes);
            if (pairs<3 || blocks.Count!=2*pairs+2*anchors) return;
            for(int i=0;i<blocks.Count;i++)
            {
                var b=blocks[i];
                if (b.blockIndex!=i || b.sessionIndex!=session.sessionIndex || b.trainingMinutes!=minutes ||
                    !b.completedFull || b.settingsChanged || b.focusLostInterrupted || b.variedSession ||
                    b.pausedDuringPractice || b.restBeforeModified || b.rest!=null && b.rest.Modified ||
                    b.kinematics==null || !b.kinematics.qualified || b.role==BlockRole.MotorVariability ||
                    !(Math.Abs(b.sensitivity-p.settings.owSensitivity)<.001f) ||
                    !(Math.Abs(b.fov-p.settings.fovHorizontal)<.01f) || !(Math.Abs(b.sensMultiplier-1)<.001f)) return;
            }
            if (p.transferVisits==null) p.transferVisits=new List<TransferVisit>();
            for(int lane=0;lane<anchors;lane++)
            {
                var test=blocks[blocks.Count-2*anchors+lane];
                var a=blocks[lane];
                bool val=session.trainingFocus==TrainingFocus.Valorant || mixed && lane==0;
                int seconds=minutes>=20?65:45;
                if (test.role!=BlockRole.TransferCheck || a.role!=BlockRole.DailyCalibration ||
                    test.skillId!=(val?SkillId.VAL_REVEAL:SkillId.OW_REACQUIRE) ||
                    a.skillId!=(val?SkillId.VAL_FLICK_CONFIRM:SkillId.OW_REACTIVE_STRAFE) ||
                    !(Math.Abs(test.durationSec-seconds)<.2f) || !(Math.Abs(a.durationSec-seconds)<.2f) ||
                    test.timestampTicks<=a.timestampTicks || a.timestampTicks<=0 ||
                    test.timestampTicks-a.timestampTicks>TimeSpan.FromHours(3).Ticks ||
                    a.seed!=1901+(int)a.skillId*101+((session.sessionIndex-1)%4)*421 ||
                    test.doseChangeSec!=0 || test.challengeTier!=ChallengeTier.AtLevel ||
                    (val ? a.kinematics.firstClicks<12 || test.kinematics.firstClicks<12 :
                           a.kinematics.eligibleSeconds<20 || test.kinematics.eligibleSeconds<20)) continue;
                var v=new TransferVisit { id=test.skillId,protocol=AdaptiveCoach.Protocol,minutes=minutes,
                    serial=p.transferSerial,seed=test.seed,session=session.sessionIndex,focus=session.trainingFocus,
                    ticks=test.timestampTicks,sensitivity=test.sensitivity,fov=test.fov,reading=test.transfer,
                    reference=val?a.kinematics.hitsPerSec:a.kinematics.timeOnTarget,
                    accuracy=val?a.kinematics.firstAccuracy:a.kinematics.timeOnTarget };
                if (Valid(v) && !p.transferVisits.Exists(x=>x!=null && x.id==v.id &&
                    (x.seed==v.seed || x.session==v.session))) p.transferVisits.Add(v);
            }
        }

        // Four phases of the opening reference, one independent day each.
        // First eligible visit per phase wins, irrespective of its score.
        public static TransferReport Describe(UserProfile p,SkillId id,DateTime now)
        {
            var result=new TransferReport();
            var opt=p.settings;
            int minutes=opt.useCustomDuration?opt.customDurationMinutes:opt.sessionDurationMinutes;
            if (p.transferVisits==null || !Available(opt.trainingFocus,id)) return result;
            var seen=new HashSet<int>();
            var series=new List<TransferVisit[]>();
            var batch=new TransferVisit[4];
            long previous=0, started=0;
            foreach(var v in p.transferVisits)
            {
                if (v==null || v.id!=id || v.focus!=opt.trainingFocus || v.minutes!=minutes ||
                    v.ticks>now.Ticks ||
                    !(Math.Abs(v.sensitivity-opt.owSensitivity)<.001f) || !(Math.Abs(v.fov-opt.fovHorizontal)<.01f) ||
                    !Valid(v) || !seen.Add(v.seed)) continue;
                if (started!=0 && v.ticks-started>TimeSpan.FromDays(180).Ticks)
                {
                    batch=new TransferVisit[4];
                    series.Clear();
                    result.days=result.partial=0;
                    started=0;
                }
                result.last=v;
                if(v.ticks-previous<TimeSpan.FromHours(18).Ticks ||
                    v.ticks/TimeSpan.TicksPerDay==previous/TimeSpan.TicksPerDay) continue;
                int phase=(v.session-1)%4;
                if (batch[phase]!=null) continue;
                if (result.days%16==0) started=v.ticks;
                previous=v.ticks;
                batch[phase]=v;
                result.days++;
                if (++result.partial==4)
                {
                    series.Add(batch);
                    batch=new TransferVisit[4];
                    result.partial=0;
                }
            }
            if (result.last==null || now.Ticks-result.last.ticks>TimeSpan.FromDays(180).Ticks)
                return new TransferReport();
            result.batches=series.Count;
            if (series.Count>=2)
            {
                result.initialContext=Median(Join(series[0],series[1]),x=>x.reading.primary);
                result.latestContext=Median(Join(series[series.Count-2],series[series.Count-1]),x=>x.reading.primary);
            }
            if (series.Count<4) return result;
            // Lock a decision every 16 valid days. Never drop one old day
            // and rerun the same hypothesis repeatedly on overlapping data.
            int complete=series.Count/4*4;
            var first=Join(series[complete-4],series[complete-3]);
            var end=Join(series[complete-2],series[complete-1]);
            foreach (var v in end) result.comparedThrough=Math.Max(result.comparedThrough,v.ticks);
            if (now.Ticks-result.comparedThrough>TimeSpan.FromDays(180).Ticks)
            {
                result.batches%=4;
                result.comparedThrough=0;
                return result;
            }
            bool val=id==SkillId.VAL_REVEAL;
            result.referenceDelta=Difference(first,end,true,val);
            result.contextDelta=Difference(first,end,false,val);
            bool reference=Improved(first,end,true,val);
            bool context=Improved(first,end,false,val);
            result.conflict=val && (reference && Trade(first,end,true) || context && Trade(first,end,false));
            result.referenceUp=reference && !result.conflict;
            result.contextUp=context && !result.conflict;
            return result;
        }

        static TransferVisit[] Join(TransferVisit[] a,TransferVisit[] b)
        {
            var joined=new TransferVisit[8];
            a.CopyTo(joined,0);
            b.CopyTo(joined,4);
            return joined;
        }

        static float Value(TransferVisit v,bool reference)=>reference?v.reference:v.reading.primary;
        static float Median(TransferVisit[] a,Func<TransferVisit,float> select)
        {
            float[] v=Array.ConvertAll(a,x=>select(x));
            Array.Sort(v);
            return (v[(v.Length-1)/2]+v[v.Length/2])*.5f;
        }
        static float Difference(TransferVisit[] a,TransferVisit[] b,bool reference,bool val)
        {
            float start=Median(a,x=>Value(x,reference)), end=Median(b,x=>Value(x,reference));
            return val ? start>0 ? end/start-1 : float.NaN : end-start;
        }
        static bool Trade(TransferVisit[] a,TransferVisit[] b,bool reference) =>
            AdaptiveCoach.SpeedAccuracyTrade(Median(a,x=>Value(x,reference)),Median(b,x=>Value(x,reference)),
                Median(a,x=>reference?x.accuracy:x.reading.precision),
                Median(b,x=>reference?x.accuracy:x.reading.precision));
        static bool Improved(TransferVisit[] a,TransferVisit[] b,bool reference,bool val)
        {
            float start=Median(a,x=>Value(x,reference)), end=Median(b,x=>Value(x,reference));
            float spread(TransferVisit[] g)=>DspSignal.StdDevSample(Array.ConvertAll(g,x=>Value(x,reference)));
            float noise=(float)Math.Sqrt((Math.Pow(spread(a),2)+Math.Pow(spread(b),2))/2);
            if (start<=0 || end-start<Math.Max(val?.10f*start:.075f,2.25f*noise)) return false;
            int wins=0;
            for(int half=0;half<2;half++)
            {
                int local=0;
                for(int i=half*4;i<half*4+4;i++)
                    if (Value(b[i],reference)>Value(a[i],reference)) local++;
                if (local<3) return false;
                wins+=local;
            }
            if (wins<(val && !reference ? 7 : 8)) return false;
            var prior=Array.ConvertAll(a,x=>Value(x,reference));
            var next=Array.ConvertAll(b,x=>Value(x,reference));
            Array.Sort(prior);
            Array.Sort(next);
            if (next[1]<=prior[6]) return false;
            if (reference) return true;
            if (val && Median(b,x=>(float)x.reading.early/x.reading.count)>
                Median(a,x=>(float)x.reading.early/x.reading.count)+.02f) return false;
            return Median(b,x=>x.reading.specialRate)>=Median(a,x=>x.reading.specialRate)-.03f &&
                Median(b,x=>x.reading.regularRate)>=Median(a,x=>x.reading.regularRate)-.03f;
        }
    }
}
