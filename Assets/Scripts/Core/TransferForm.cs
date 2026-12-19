using System;

namespace Kinesis.Core
{
    [Serializable]
    public sealed class TransferReading
    {
        public int version, count, special, early;
        // Per-condition fractions. Immediate / wait, or short / long occlusion.
        public float regularRate, specialRate, primary, precision;
        public bool complete;
    }

    // Only the two standardized context tests see these rules. No sampling
    // from gameplay RNG: frame rate, shot count and input cannot reroll a form.
    public sealed class TransferForm
    {
        public const int Version=1;
        public const int Exits=12;
        public struct Exit
        {
            public int side;
            public float x,z,wait;
        }
        public struct Mask
        {
            public float from,to;
            public bool longer;
        }
        public static int Seed(int serial,SkillId id) =>
            unchecked(1700003+serial*8191+(int)id*101+(int)BlockRole.TransferCheck);

        public readonly Mask[] masks;
        readonly int direction;
        readonly float period, phase1, phase2, phase3;
        readonly uint key;
        readonly Exit[] exits=new Exit[Exits];
        int batch=-1;
        const double Tau=Math.PI*2;
        static uint Mix(uint x)
        {
            unchecked
            {
                x^=x>>16; x*=0x7feb352d; x^=x>>15; x*=0x846ca68b;
                return x^(x>>16);
            }
        }
        float Unit(int i)=> (Mix(unchecked(key+(uint)i*0x9e3779b9U))>>8)*(1f/16777216f);

        public TransferForm(int seed,float seconds)
        {
            key=Mix(unchecked((uint)seed));
            direction=Unit(0)<.5f ? -1 : 1;
            phase1=(float)Tau*Unit(1);
            phase2=(float)Tau*Unit(2);
            phase3=(float)Tau*Unit(3);
            masks=new Mask[seconds<60 ? 12 : 20];
            period=(seconds-1)/(masks.Length+.35f);
            int[] order={0,1,2,3};
            for(int g=0;g<masks.Length;g+=4)
            {
                // Every quartet crosses short/long interruptions with two
                // motion phases. Paired jitter keeps total hidden time fixed.
                for(int i=3;i>0;i--)
                {
                    int j=(int)(Unit(10+g*8+i)*(i+1));
                    int tmp=order[i]; order[i]=order[j]; order[j]=tmp;
                }
                for(int k=0;k<4;k++)
                {
                    int code=order[k];
                    bool longer=(code&1)!=0;
                    float sign=code<2 ? -1 : 1;
                    float span=(longer?.52f:.29f)+sign*(Unit(200+g+(code&1))-.5f)*.08f;
                    float mid=period*(g+k+(code<2?.37f:.62f))+.16f*(Unit(300+g+k)-.5f);
                    masks[g+k]=new Mask{from=mid-span/2,to=mid+span/2,longer=longer};
                }
            }
        }

        public void Position(float seconds,out float x,out float z)
        {
            // Continuous analytic path through every mask, with bounded
            // speed and independent depth motion. Time is the block clock.
            x=direction*(float)(3.15*Math.Sin(Tau*(seconds/period-.37))+
                .65*Math.Sin(2.83*seconds+phase1)+.55*Math.Sin(1.17*seconds+phase2));
            z=11.6f+.85f*(float)Math.Sin(1.31*seconds+phase3);
        }

        public Exit AtExit(int index)
        {
            if (index<0) throw new ArgumentOutOfRangeException(nameof(index));
            int group=index/Exits;
            if (group!=batch)
            {
                batch=group;
                // Two waits per side. Each side has one wait in each half,
                // one of each distance pair and the same total waiting time.
                int start=400+group*80;
                for(int s=0;s<2;s++)
                {
                    int side=s==0 ? direction : -direction;
                    int a=(int)(3*Unit(start+s)), b=(int)(3*Unit(start+s+2));
                    float jitter=.24f*(Unit(start+4+s)-.5f);
                    for(int i=0;i<6;i++)
                    {
                        int slot=2*i+s;
                        float sign=i<3?1:-1;
                        int j=start+8+(i%3)*2+s;
                        float offset=(.18f+.38f*Unit(j))*sign*(Unit(j+8)<.5f?-1:1);
                        exits[slot]=new Exit {side=side,x=offset,
                            z=15+sign*1.85f*(2*Unit(j+16)-1),
                            wait=i==a?.55f+jitter:i==3+b?.55f-jitter:0};
                    }
                }
            }
            return exits[index%Exits];
        }
    }

    // Use the fixed block duration for throughput, not a self-selected
    // stopping time. Preserve the exact two denominators for accuracy.
    public sealed class TransferMeter
    {
        readonly TransferReading r=new TransferReading{version=TransferForm.Version};
        float specialHits, regularHits, last, end;
        bool active, priorContact, special, broken;
        public void EarlyClick()
        {
            r.early++;
        }
        public void Exit(bool wait,bool hit,bool premature)
        {
            if (premature) r.early++;
            if (wait) { r.special++; if (hit) specialHits++; }
            else if (hit) regularHits++;
            r.count++;
        }
        public void Return(float now,bool longer)
        {
            if (active) broken=true;
            last=now;
            end=now+1;
            active=true;
            special=longer;
            priorContact=false;
        }
        public void Sample(float now,bool visible,bool firingOnTarget)
        {
            if (!active) return;
            if (now<last || now-last>.08f || (!visible && now<end)) broken=true;
            float dt=Math.Min(now,end)-last;
            if (priorContact)
            {
                if (special) specialHits+=dt; else regularHits+=dt;
            }
            priorContact=visible && firingOnTarget;
            last=now;
            if (now<end) return;
            active=false;
            r.count++;
            if (special) r.special++;
        }
        public TransferReading Finish(SkillId id,int maskCount,float duration)
        {
            bool val=id==SkillId.VAL_REVEAL;
            if (broken || active || duration<=0 || r.special<=0 || r.special>=r.count ||
                (val ? r.count<TransferForm.Exits : r.count!=maskCount || r.special!=maskCount/2)) return r;
            r.specialRate=specialHits/r.special;
            r.regularRate=regularHits/(r.count-r.special);
            r.precision=(specialHits+regularHits)/r.count;
            r.primary=val?(specialHits+regularHits)/duration:r.precision;
            r.complete=true;
            return r;
        }
    }
}
