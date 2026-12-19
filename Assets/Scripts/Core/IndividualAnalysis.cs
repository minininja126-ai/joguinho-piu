using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    public sealed class IndividualResult
    {
        public int measured, live, stable, missing, changed;
        public double difference, pBound=1, accuracyDifference, liveMean, stableMean, worstMargin;
        public bool evaluated;
        public StudyArm favored;
        public string reason="Coleta em andamento";
    }

    // Single fixed look. Under the sharp null and independent fair draws,
    // all subsets of the observed size are equiprobable. Count their sums
    // exactly, retaining signs, time order in the records and ties in the tail.
    public static class IndividualAnalysis
    {
        public const double MaxP=.01;
        public const int Bound=40; // 0.5 percentage point units
        public static int Units(SkillId target,StudyDay d)
        {
            double change=target==SkillId.VAL_FLICK_CONFIRM ?
                2.0*(d.follow-d.baseline)/Math.Max(.0001,d.follow+d.baseline):d.follow-d.baseline;
            return (int)Math.Round(Math.Min(Bound,Math.Max(-Bound,change*200)),MidpointRounding.AwayFromZero);
        }

        public static double TailBound(int[] scores,int take,int observed)
        {
            if (scores.Length>IndividualStudy.Limit || take<=0 || take>=scores.Length) return 1;
            int width=2*Bound*take+1;
            long[,] ways=new long[take+1,width];
            ways[0,0]=1;
            for(int i=0;i<scores.Length;i++)
            {
                int shifted=scores[i]+Bound;
                if (shifted<0 || shifted>2*Bound) return 1;
                for(int j=Math.Min(i+1,take);j>0;j--)
                    for(int k=0;k<=2*Bound*(j-1);k++) ways[j,k+shifted]+=ways[j-1,k];
            }
            long total=0,extreme=0;
            for(int k=0;k<width;k++)
            {
                total+=ways[take,k];
                if (k>=observed+take*Bound) extreme+=ways[take,k];
            }
            return Math.Min(1,2.0*extreme/total);
        }
        static IndividualResult Reject(IndividualResult t,string reason) { t.reason=reason; return t; }

        public static IndividualResult Describe(IndividualRun r)
        {
            var t=new IndividualResult();
            if (r==null || r.days==null) return Reject(t,"Sem estudo");
            t.measured=r.days.FindAll(x=>x!=null && x.outcome==StudyOutcome.Measured).Count;
            t.missing=r.days.Count-t.measured;
            if (r.status==StudyStatus.Active) return t;
            if (r.status!=StudyStatus.Closed || r.days.Count!=IndividualStudy.Limit)
                return Reject(t,"Coleta encerrada sem completar o protocolo.");
            if (r.version!=IndividualStudy.Version || r.protocol!=AdaptiveCoach.Protocol ||
                (r.target!=SkillId.VAL_FLICK_CONFIRM && r.target!=SkillId.OW_REACTIVE_STRAFE))
                return Reject(t,"Protocolo diferente da versão atual.");
            var count=new int[2,2];
            var gain=new double[2,2];
            var acc=new double[2];
            var gap=new double[2];
            var dose=new double[2];
            var phases=new int[2];
            int previous=0;
            bool flick=r.target==SkillId.VAL_FLICK_CONFIRM;
            for(int i=0;i<r.days.Count;i++)
            {
                var d=r.days[i];
                if (d==null || d.visit<=previous || d.phase<0 || d.phase>3 ||
                    d.arm!=StudyArm.Live && d.arm!=StudyArm.Stable ||
                    d.outcome==StudyOutcome.Awaiting || d.outcome==StudyOutcome.Started)
                    return Reject(t,"Registro de sorteio inconsistente.");
                previous=d.visit;
                if (d.outcome!=StudyOutcome.Measured) continue;
                if (!(d.Hours>=22 && d.Hours<=72 && d.baseline>=0 && d.follow>=0 &&
                    d.baseline<=(flick?100:1) && d.follow<=(flick?100:1) &&
                    d.accuracy>=0 && d.accuracy<=1 && d.followAccuracy>=0 && d.followAccuracy<=1 &&
                    d.openTicks<d.closeTicks && d.practice>=60 && Math.Abs(d.practice-d.planned)<.5f &&
                    (d.arm!=StudyArm.Stable || d.changes==0)))
                    return Reject(t,"Medição fora do protocolo.");
                int arm=d.arm==StudyArm.Live?0:1;
                int half=i<IndividualStudy.Limit/2?0:1;
                count[arm,half]++;
                gain[arm,half]+=Units(r.target,d)*.5;
                phases[arm]|=1<<d.phase;
                acc[arm]+=d.followAccuracy-d.accuracy;
                gap[arm]+=d.Hours;
                dose[arm]+=d.practice;
                if (arm==0 && d.changes>0) t.changed++;
            }
            t.live=count[0,0]+count[0,1];
            t.stable=count[1,0]+count[1,1];
            if (t.measured<28 || Math.Min(t.live,t.stable)<10)
                return Reject(t,"Poucos retornos válidos ou sorteios desequilibrados.");
            t.liveMean=(gain[0,0]+gain[0,1])/t.live;
            t.stableMean=(gain[1,0]+gain[1,1])/t.stable;
            t.difference=t.liveMean-t.stableMean;
            t.accuracyDifference=100*(acc[0]/t.live-acc[1]/t.stable);
            int direction=t.difference>=0 ? 1:-1;
            // For the observed direction impute every missing outcome against
            // it. Each swapped subset's upper-tail indicator can only increase.
            // Doubling this one-sided bound covers selection of either direction.
            int[] scores=new int[r.days.Count];
            int take=0,observed=0,other=0;
            for(int i=0;i<scores.Length;i++)
            {
                var d=r.days[i];
                bool live=d.arm==StudyArm.Live;
                scores[i]=d.outcome==StudyOutcome.Measured ? direction*Units(r.target,d) : live?-Bound:Bound;
                if (live) { take++; observed+=scores[i]; } else other+=scores[i];
            }
            t.evaluated=true;
            t.worstMargin=.5*((double)observed/take-(double)other/(scores.Length-take));
            t.pBound=TailBound(scores,take,observed);
            int shared=phases[0]&phases[1], n=0;
            for(int mask=shared;mask!=0;mask&=mask-1) n++;
            if (n<3 || Math.Abs(gap[0]/t.live-gap[1]/t.stable)>8 ||
                Math.Abs(dose[0]/t.live-dose[1]/t.stable)>5)
                return Reject(t,"As sequências, os intervalos ou os tempos de prática diferiram demais.");
            if (2*t.changed<t.live) return Reject(t,"O ajuste ao vivo raramente mudou a dificuldade.");
            if (flick && t.accuracyDifference*direction<=-3)
                return Reject(t,"A condição mais rápida também perdeu precisão.");
            for(int h=0;h<2;h++)
                if (count[0,h]<4 || count[1,h]<4 ||
                    (gain[0,h]/count[0,h]-gain[1,h]/count[1,h])*direction<=0)
                    return Reject(t,"As duas metades não sustentam a mesma conclusão.");
            if (t.worstMargin<(flick?4:3) || t.pBound>MaxP)
                return Reject(t,"A diferença não superou os critérios de ruído e perdas.");
            t.favored=direction==1?StudyArm.Live:StudyArm.Stable;
            t.reason=direction==1?"Sinal favorável ao ajuste durante o exercício.":
                "Sinal favorável à dificuldade estável durante o exercício.";
            return t;
        }
    }
}
