using System;
using System.Collections.Generic;

namespace Kinesis.Core
{
    // One opening and its delayed return constitute one observation. Individual
    // shots, targets and frames within that opening are not independent samples.
    internal struct DoseObservation
    {
        internal bool longer, usable, hasSkillError;
        internal float errorChange;
        internal int layout;
        internal float gain, accuracyChange, start, hours;
    }

    internal static class DoseStudy
    {
        internal const int Group = 8, FirstLook = 16, LastLook = 24;
        internal static readonly int[] Orders = MakeOrders();

        private static int[] MakeOrders()
        {
            var orders = new List<int>();
            for (int mask = 0; mask < (1 << Group); mask++)
            {
                int n = 0;
                for (int bits = mask; bits != 0; bits >>= 1) n += bits & 1;
                if (n >= 3 && n <= 5) orders.Add(mask);
            }
            return orders.ToArray();
        }

        // Draw once for all three groups. Only the first session and immutable
        // profile/context data enter the seed. Previewing consumes no random state.
        internal static int Allocation(int seed, int index)
        {
            int size = Orders.Length;
            int order = new Random(seed).Next(size*size*size);
            for (int g=0; g<index/Group; g++) order /= size;
            return (Orders[order%size] & (1 << (index%Group))) != 0 ? 1 : -1;
        }

        private sealed class Contrast
        {
            internal int[] scores = new int[Orders.Length];
            internal double gain, accuracy, baseline, hours, weight;
            internal double longMean, shortMean;
        }

        // Two separate checks. Randomize the bounded observed gains, centering
        // each group without using arm labels. Also require agreement within
        // layouts (same block count and overload), so layout mix alone cannot win.
        private static Contrast Analyze(DoseObservation[] observations, int offset)
        {
            var c = new Contrast();
            int longer=0, shorter=0, mask=0, overlap=0;
            double center=0;
            int valid=0;
            for (int i=0; i<Group; i++)
            {
                var a=observations[offset+i];
                if (a.usable) { center+=Bound(a.gain); valid++; }
            }
            if (valid<Group-1) return null;
            center/=valid;
            for (int i=0; i<Group; i++)
            {
                var a=observations[offset+i];
                if (a.longer) mask |= 1 << i;
                if (!a.usable) continue;
                if (a.longer) longer++; else shorter++;
                int n=0, longs=0;
                double mean=0, accuracy=0, baseline=0, hours=0;
                for (int j=0; j<Group; j++)
                {
                    var b=observations[offset+j];
                    if (!b.usable || a.layout!=b.layout) continue;
                    n++;
                    if (b.longer) longs++;
                    mean+=Bound(b.gain);
                    accuracy+=b.accuracyChange;
                    baseline+=b.start;
                    hours+=b.hours;
                }
                double residual=Bound(a.gain)-mean/n;
                int bp=(int)Math.Round((Bound(a.gain)-center)*10000);
                for (int k=0; k<Orders.Length; k++)
                    if ((Orders[k] & (1 << i))!=0) c.scores[k]+=bp;

                if (longs==0 || longs==n) continue;
                overlap++;
                if (a.longer)
                {
                    c.gain+=residual;
                    c.accuracy+=a.accuracyChange-accuracy/n;
                    c.baseline+=(a.start-baseline/n)/(baseline/n);
                    c.hours+=a.hours-hours/n;
                    c.weight+=(n-longs)/(double)n;
                    c.longMean+=Bound(a.gain)*(n-longs)/n;
                }
                else c.shortMean+=Bound(a.gain)*longs/n;
            }
            int actual=Array.IndexOf(Orders,mask);
            if (actual<0 || longer<3 || shorter<3 || overlap<4 || c.weight<0.75) return null;
            int observed=c.scores[actual];
            for (int k=0; k<c.scores.Length; k++) c.scores[k]-=observed;
            return c;
        }

        private static double Bound(float gain) => Math.Max(-0.08, Math.Min(0.08,gain));

        // Replication is a skill-wide requirement. Application also requires
        // direct support in the specific layout being scheduled today.
        internal static bool SupportsLayout(DoseObservation[] observations,int layout,int direction)
        {
            int longer=0, shorter=0;
            double gain=0, accuracy=0;
            for (int offset=0; offset<observations.Length; offset+=Group)
            {
                int a=0,b=0;
                double x=0,y=0,ax=0,ay=0;
                for (int i=offset;i<offset+Group;i++)
                {
                    var o=observations[i];
                    if (!o.usable || o.layout!=layout) continue;
                    if (o.longer) { a++; x+=Bound(o.gain); ax+=o.accuracyChange; }
                    else { b++; y+=Bound(o.gain); ay+=o.accuracyChange; }
                }
                if (a==0 || b==0) continue;
                longer+=a;
                shorter+=b;
                gain+=(b*x-a*y)/(a+b);
                accuracy+=(b*ax-a*ay)/(a+b)+direction*0.005*a*b/(a+b);
            }
            return longer>=2 && shorter>=2 && direction*gain>0 && direction*accuracy>=0;
        }

        // Each decision uses one preselected metric for this skill. A veto needs
        // repeated harm, with at least two observations of each duration within
        // matched layouts. No imputation or search for a favorable diagnostic.
        private static bool RepeatedExecutionLoss(DoseObservation[] observations,int direction)
        {
            int harms=0;
            for (int start=0;start<observations.Length;start+=Group)
            {
                int longer=0, shorter=0;
                double loss=0,weight=0;
                for (int i=start;i<start+Group;i++)
                {
                    var a=observations[i];
                    if (!a.usable || !a.hasSkillError) continue;
                    int n=0,opposite=0;
                    double sum=0;
                    for (int j=start;j<start+Group;j++)
                    {
                        var b=observations[j];
                        if (!b.usable || !b.hasSkillError || b.layout!=a.layout) continue;
                        n++;
                        if (b.longer!=a.longer) opposite++;
                        sum+=Math.Max(-0.15f,Math.Min(0.15f,b.errorChange));
                    }
                    if (opposite==0) continue;
                    if (!a.longer) { shorter++; continue; }
                    longer++;
                    loss+=Math.Max(-0.15f,Math.Min(0.15f,a.errorChange))-sum/n;
                    weight+=opposite/(double)n;
                }
                if (longer>=2 && shorter>=2 && direction*loss>=0.05*weight) harms++;
            }
            return harms>=2;
        }

        internal static int Decide(DoseObservation[] observations)
        {
            if (observations.Length!=FirstLook && observations.Length!=LastLook) return 0;
            int count=observations.Length/Group;
            var parts=new Contrast[count];
            double effect=0, weight=0, baseline=0, accuracy=0, hours=0, winningGain=0;
            int direction=0;
            for (int g=0; g<count; g++)
            {
                var c=parts[g]=Analyze(observations,g*Group);
                if (c==null || Math.Abs(c.gain)<0.005*c.weight) return 0;
                if (g==0) direction=Math.Sign(c.gain);
                if (direction*c.gain<=0 || direction*c.accuracy < -0.01*c.weight ||
                    Math.Abs(c.baseline)>0.05*c.weight || Math.Abs(c.hours)>8*c.weight) return 0;
                effect+=c.gain;
                weight+=c.weight;
                baseline+=c.baseline;
                accuracy+=c.accuracy;
                hours+=c.hours;
                winningGain+=direction>0 ? c.longMean : c.shortMean;
            }
            if (weight<count || direction*effect < 0.02*weight || winningGain<=0 ||
                direction*accuracy < -0.005*weight || Math.Abs(baseline)>0.015*weight ||
                Math.Abs(hours)>4*weight) return 0;

            if (RepeatedExecutionLoss(observations,direction)) return 0;
            // The only looks are 16 and (if needed) 24. Include ties. Under
            // fixed outcomes and uniform allocation the two-direction union bound
            // for four rounds of 13 studies is 104 * (1/33124 + 360/6028568).
            int extreme=0;
            // Sort best first so we can stop as soon as a combination cannot
            // beat the observed assignment, or the rank budget is spent.
            foreach (var c in parts)
            {
                for (int i=0;i<c.scores.Length;i++) c.scores[i]*=direction;
                Array.Sort(c.scores);
                Array.Reverse(c.scores);
            }
            int bestLast=count==2 ? 0 : parts[2].scores[0];
            foreach (int x in parts[0].scores)
            {
                if (x+parts[1].scores[0]+bestLast<0) break;
                foreach (int y in parts[1].scores)
                {
                    if (x+y+bestLast<0) break;
                    if (count==2)
                    {
                        if (++extreme>1) return 0;
                    }
                    else foreach (int z in parts[2].scores)
                    {
                        if (x+y+z<0) break;
                        if (++extreme>360) return 0;
                    }
                }
            }
            return direction;
        }
    }
}
