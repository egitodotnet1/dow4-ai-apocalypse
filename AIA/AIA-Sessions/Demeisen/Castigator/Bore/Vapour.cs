// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using static System.MathF;
namespace Demeisen.F30.Bore;

internal enum MaterialId { Ring, Glint, Steam, Smoke, Gas }

internal readonly record struct Lobe(MaterialId Surface,Vector3 Position,Vector3 HalfLength,
    float Radius,Vector4 Color,float Turn)
{
    internal bool Lit=>Surface==MaterialId.Ring||Surface==MaterialId.Glint||Surface==MaterialId.Gas;
}

// Reproduce the AIA donor jets, pressure, drift and smouldering wake of Cinema/ordnance and Battery/plume.
// Positions are stable in the launcher's parent frame. Only the attached light reads the current lip.
internal static class Vapour
{
    internal const int Maximum=36;
    static float Ease(float t,float lo,float hi)
    {
        float x=Math.Clamp((t-lo)/(hi-lo),0,1);
        return Math.Clamp(x*x*x*(x*(6*x-15)+10),0f,1f);
    }

    static float Window(float age,float a,float b,float c,float d)=>
        Ease(age,a,b)-Ease(age,c,d);

    internal static int Write(Release start,in Flight shot,Vector3 lipAxis,Span<Lobe> supply)
    {
        if(supply.Length<Maximum)throw new ArgumentException("Bounded F30 discharge staging");
        if(!shot.Air&&!shot.Smoke)return 0;
        if(!(Abs(lipAxis.LengthSquared()-1)<.0001f))throw new ArgumentException("No unit bore axis");
        int n=0;
        var z=shot.Direction;
        float t=(float)shot.Age;
        if(shot.AtLip)
        {
            float glow=.662f*(1-Ease(t,.0019f,.047f));
            if(glow>.000662f)supply[n++]=new(MaterialId.Ring,shot.Lip+lipAxis*.152f,Vector3.Zero,1.141f,
                              new Vector4(1.04f,.74f,.48f,glow),.33f+t*2.7f);
        }
        if(t>0&&t<.156f)
        {
            for(int k=0;k<2;k++)
            {
                float age=t-.0005f*k;
                float alpha=Window(age,.001f,.022f,.067f,.155f)*.31f;
                if(alpha<=0)continue;
                float s=k==0?-1:1;
                float drag=1-Exp(-31*age);
                var centre=start.Origin+z*5.78f+s*start.Up*(.041f+4.042f*drag);
                supply[n++]=new(MaterialId.Gas,centre,Vector3.Zero,.452f+1.812f*drag,
                                   new Vector4(1.034f,.851f,.582f,alpha),1.61f*s+age);
            }
        }
        if(shot.Smoke)
        {
            // The source is right-handed. Reflect local X once into Unity, as for the rest of F30.
            var x=-start.Right;
            var y=start.Up;
            for(int i=0;i<11;++i)
            {
                float age=t-.013f*(i%4);
                float life=.706f+.653f*(.5f+.5f*Sin(i*2.252f));
                float alpha=(.35f+.048f*(i%4))*Window(age,.041f,.184f,.236f,life);
                if(alpha<=0)continue;
                float phi=2.399963f*i;
                float drag=1-Exp(-6.76f*age);
                Vector3 ring=x*Cos(phi)+y*Sin(phi);
                var centre=start.Origin+z*(.4f+(1.34f+i*1.147f)*drag)+ring*(.392f+1.41f*drag);
                centre+=Vector3.UnitY*(2.26f*age*age+1.64f*age)-x*.748f*age;
                float warm=1-Ease(age,.031f,.289f);
                var tint=new Vector4(.867f+.47f*warm,.886f+.211f*warm,.939f-.106f*warm,alpha);
                supply[n++]=new(i%3==0?MaterialId.Smoke:MaterialId.Steam,centre,Vector3.Zero,
                    .632f+.159f*i+1.41f*drag+1.84f*age,tint,phi+age*1.174f);
            }
        }
        if(t>0&&t<.91f)n=Ports(start,t,supply,n);
        if(shot.Light)
        {
            supply[n++]=new(MaterialId.Ring,shot.Lip+lipAxis*(3.84f+t*41),lipAxis*((7.364f+t*81)*.5f),3.19f,
                              new Vector4(2.98f,2.31f,1.73f,shot.Glow*1.45f),0);
            supply[n++]=new(MaterialId.Glint,shot.Lip+lipAxis*.674f,Vector3.Zero,4.74f,
                              new Vector4(1.1f,.72f,.479f,shot.Glow*.89f),0);
        }
        return n;
    }

    static int Ports(Release start,float t,Span<Lobe> output,int n)
    {
        var x=-start.Right;
        var y=start.Up;
        var z=start.Direction;
        const float rear=-31.539f,pitch=(-4.59f-rear)/10f;
        for(int i=0;i<10;i++)
        {
            float phase=Cos(5.91f*i+.24f);
            float age=t-.004f-.0017f*i-.003f*phase;
            float life=.516f+.1305f*(1+Sin(3.7f*i));
            if(!(age>0&&age<life))continue;
            float slide=1-Exp(-10.6f*age);
            float alpha=.336f*Window(age,0,.061f,.155f,life);
            float distance=rear+(i+.5f)*pitch;
            for(int side=-1;side<=1;side+=2)
            {
                var pos=start.Origin+distance*z+x*side*(2-.018f*i);
                pos+=x*side*(.194f+(1.625f+.64f*phase)*slide)+z*(.236f*Sin(i*4.26f)*slide);
                pos+=y*(.183f*side*slide)+Vector3.UnitY*(2.24f*age*age+age*(.93f+.26f*phase));
                var color=new Vector4(.759f+.27f*Exp(-13*age),.813f,.927f,alpha);
                float radius=.184f+(.64f+.209f*phase)*slide+age*1.158f;
                output[n++]=new(i%3==0?MaterialId.Steam:MaterialId.Smoke,pos,Vector3.Zero,
                    radius,color,i*2.3f+side*(age+1.017f));
            }
        }
        return n;
    }
}
