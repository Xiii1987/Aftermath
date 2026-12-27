using System;
using UnityEngine;

namespace Aftermath.Prototype
{
    // Cross sections at fixed northings. Linear interpolation matches the mesh edges exactly.
    [Serializable]
    public sealed class TownshipRiver
    {
        public const int Step=5;
        public Vector2[] banks;
        public bool Active=>banks!=null && banks.Length>1;

        public Vector2 Banks(float y)
        {
            float row=Mathf.Clamp(y/Step,0,banks.Length-1);
            int i=Mathf.Min((int)row,banks.Length-2);
            return Vector2.Lerp(banks[i],banks[i+1],row-i);
        }

        public float Clearance(Vector2 p)
        {
            var b=Banks(p.y);
            return Mathf.Max(b.x-p.x,p.x-b.y);
        }

        public static TownshipRiver Generate(TownshipPlan.Rules rules)
        {
            var river=new TownshipRiver();
            if(!rules.enableRiver)return river;
            int size=rules.Size;
            var random=new System.Random(rules.seed);
            float Phase()=>(float)random.NextDouble()*Mathf.PI*2;
            float a=Phase(),b=Phase(),c=Phase();
            float centre=size*(.46f+.08f*(float)random.NextDouble());
            float scale=Mathf.Min(1,size/1000f);
            river.banks=new Vector2[size/Step+1];
            for(int i=0;i<river.banks.Length;i++)
            {
                float t=i*Step/scale;
                float x=centre+scale*rules.meanderStrength*(75*Mathf.Sin(t/195+a)+16*Mathf.Sin(t/62+b));
                float half=.5f*rules.riverWidth*(1+.11f*Mathf.Sin(t/80+c)+.045f*Mathf.Sin(t/37+a));
                river.banks[i]=new Vector2(x-half,x+half);
            }
            return river;
        }
    }
}
