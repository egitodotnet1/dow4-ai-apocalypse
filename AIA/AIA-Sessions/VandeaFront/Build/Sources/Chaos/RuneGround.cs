// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

// A cast shares a small, world-aligned height field. The texture still turns
// and expands in local space. No physics queries are made while drawing it.
internal sealed class RuneGround {
    const int Side=17,Half=Side/2;
    const float Spacing=3.5f;
    readonly float[] samples=new float[Side*Side];
    readonly float[] low=new float[Side*Side];
    readonly float[] high=new float[Side*Side];
    readonly Func<float,float,float> sample;
    readonly float baseY;
    int stride=4,index;
    float lastChange;
    public bool Ready=>stride==0;
    public int Queries{get;private set;}
    public float Low{get;private set;}
    public float High{get;private set;}
    public RuneGround(float y,Func<float,float,float> fn,float now){
        baseY=y;sample=fn;
        // The opening brackets and two concentric layers share these 24 traces.
        Fill(24,now);
        if(stride!=2)throw new InvalidOperationException("missing first level");
        Array.Copy(high,low,high.Length);
    }
    static int At(int x,int z)=>x+Side*z;
    static float Lerp(float a,float b,float v)=>a+(b-a)*v;
    static float Interp(float[] s,float x,float z,int step){
        x=Math.Clamp(x,0,Side-1);z=Math.Clamp(z,0,Side-1);
        int i=Math.Min((int)x/step*step,Side-1-step);
        int j=Math.Min((int)z/step*step,Side-1-step);
        float dx=(x-i)/step,dz=(z-j)/step;
        return Lerp(Lerp(s[At(i,j)],s[At(i+step,j)],dx),
                    Lerp(s[At(i,j+step)],s[At(i+step,j+step)],dx),dz);
    }
    void Commit(float now){
        Array.Copy(high,low,high.Length);
        for(int j=0;j<Side;j++)for(int i=0;i<Side;i++){
            int id=At(i,j);
            high[id]=Interp(samples,i,j,stride);
            if(stride!=1||i==0||i==Side-1||j==0||j==Side-1)continue;
            // Reject a solitary steep spike, such as the top of a vehicle.
            // Keep broad slopes and steps intact.
            float a=samples[id-1],b=samples[id+1],c=samples[id+Side],d=samples[id-Side];
            float lo=Math.Min(Math.Min(a,b),Math.Min(c,d));
            float hi=Math.Max(Math.Max(a,b),Math.Max(c,d));
            high[id]=Math.Clamp(high[id],lo-.68f,hi+.68f);
        }
        lastChange=now;index=0;stride/=2;
    }
    public void Fill(int budget,float now){
        if(Ready||budget<=0)return;
        int skip=2*stride;
        while(index<samples.Length){
            int i=index%Side,j=index/Side;
            if(i%stride==0&&j%stride==0&&(i!=Half||j!=Half)&&
               (stride==4||i%skip!=0||j%skip!=0)){
                if(budget<=0)return;
                float h=sample((i-Half)*Spacing,(j-Half)*Spacing)-baseY;
                Queries++;budget--;
                // A genuine cliff or tunnel can occupy another walkable plane.
                // Do not stretch the rune through that level or up a tower.
                h=float.IsFinite(h)&&MathF.Abs(h)<11f?h:high[index];
                samples[index]=h;Low=Math.Min(Low,h);High=Math.Max(High,h);
            }
            index++;
        }
        Commit(now);
    }
    public float Delta(float x,float z,float now){
        float i=x/Spacing+Half,j=z/Spacing+Half;
        float f=Math.Clamp((now-lastChange)*9f,0,1);
        float value=Interp(high,i,j,1);
        return f>=1?value:Lerp(Interp(low,i,j,1),value,f*f*(3-2*f));
    }
    public static Vector2 World(float localX,float localZ,float scale,float cos,float sin)=>
        new((localX*cos+localZ*sin)*scale,(localZ*cos-localX*sin)*scale);
}

