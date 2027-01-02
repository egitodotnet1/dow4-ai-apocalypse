// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using static System.MathF;
using V=System.Numerics.Vector3;
namespace Demeisen.Chaos;

// Visible ornaments of the equipped four-arm rig only. A cast never has access
// to targets, shot authorisation, damage or the combat clock.
internal sealed class StaffRite {
    internal const int Rod=14,Palm=28;
    internal static readonly V Heel=new(.03f,.15f,-.05f);
    internal static readonly V Mount=new(.793f,3.51f,-.756f);
    internal static readonly V Point=new(.69f,6.672f,-1.08f);
    internal static readonly V Claw=new(-.076f,.63f,.346f);
    const int Plum=0x9b43df,Pearl=0xfbf2ff,Azure=0x4dd4f9,Orchid=0xe452bc;
    internal const int Limit=1360;
    V grip,glyph,tip,hand;
    float tick,phase,amount,size;
    internal V Focus=>glyph;
    internal float Strength=>amount;
    internal void Clear(){amount=0;}
    internal void Set(float now,float age,float weight,float scale,bool visible,V origin,V hub,V end,V palm){
        Clear();
        if(!visible||!(age>.108f&&age<2.217f)||!(weight>.025f&&weight<=1.001f)
                ||!(scale>.025f&&scale<32f)||!float.IsFinite(now))return;
        if(!Lines.Valid(origin)||!Lines.Valid(hub)||!Lines.Valid(end)||!Lines.Valid(palm))return;
        float span=V.Distance(origin,end)/scale;
        if(!(span>5.6f&&span<7.55f&&V.Distance(origin,palm)<10f*scale))return;
        if(!(V.Distance(origin,hub)>2.86f*scale&&V.Distance(hub,end)<3.9f*scale))return;
        tick=now;
        phase=age;
        amount=weight;
        size=scale;
        grip=origin;
        glyph=hub;
        tip=end;
        hand=palm;
    }
    static float Curve(float a,float b,float t){
        float v=Math.Clamp((t-a)/(b-a),0,1);
        return v*v*(3-2*v);
    }
    static float Burst(float t,float center,float length){
        float v=(t-center)/length;
        return Exp(-v*v);
    }
    static V Ring(V a,V b,float phase)=>a*Cos(phase)+b*Sin(phase);
    void Braid(Lines g,V right,V forward,float energy){
        if(energy<.018f)return;
        for(int strand=0;strand<2;strand++){
            V prior=grip;
            for(int i=1;i<=26;i++){
                float t=i/26f;
                float radius=size*(.024f+.235f*Sin(PI*t)+.248f*Burst(t,.77f,.17f));
                float a=t*11.2f-phase*8.4f+PI*strand;
                V p=V.Lerp(grip,glyph,t)+radius*Ring(right,forward,a);
                float power=energy*Curve(.155f+.54f*t,.448f+.54f*t,phase)*(.46f+.48f*t);
                if(power>.008f)g.Strip(LightForm.Needle,strand==1?Plum:Azure,prior,p,
                        size*.043f,size*.043f,power*.78f);
                prior=p;
            }
        }
    }
    void Crown(Lines g,V axis,V a,V b,float charge,float pulse){
        float cloud=.82f*charge+1.45f*pulse;
        g.Star(LightForm.White,Plum,glyph,size*(1.52f+1.40f*pulse),cloud);
        g.Star(LightForm.White,Pearl,glyph,size*.417f,2.35f*charge+3.5f*pulse);
        g.Star(LightForm.White,Azure,tip,size*(.36f+1.31f*pulse),cloud);
        g.Star(LightForm.White,Pearl,tip,size*(.115f+.53f*pulse),cloud*1.6f);
        // Two broken, inclined arcs wind about the ornament. The silver blade
        // always stays at their centre. The sweep widens just as the staff plants.
        float u=Curve(.64f,1.32f,phase);
        for(int i=0;i<3;i++){
            float start=2.094395f*i+phase*3.42f;
            V v=Ring(a,b,start);
            V plane=Lines.Unit(axis*.64f+V.Cross(axis,v),b);
            float radius=(.26f+.61f*u+.36f*pulse)*size;
            V prev=glyph+v*radius;
            for(int j=1;j<=18;j++){
                float t=j/18f;
                V p=glyph+Ring(v,plane,2.44f*t)*radius*(1-.32f*t)+axis*(.18f*t*size);
                g.Strip(LightForm.Needle,i==1?Azure:Orchid,prev,p,size*.055f,size*.055f,(1.07f-t)*cloud);
                prev=p;
            }
            g.Star(LightForm.White,Pearl,glyph+v*radius,.122f*size,cloud);
        }
        if(pulse<.016f)return;
        g.Strip(LightForm.Needle,Azure,glyph,tip,.176f*size,.176f*size,pulse*1.15f);
        g.Strip(LightForm.Needle,Pearl,glyph,tip,.041f*size,.041f*size,pulse*2.91f);
    }
    void Release(Lines g,V axis,V a,V b,float curl,float pulse){
        float open=Curve(1.17f,1.78f,phase);
        float strength=curl+.92f*pulse;
        if(strength<.015f)return;
        g.Star(LightForm.White,Plum,hand,size*(1.58f+1.32f*pulse),.79f*strength);
        g.Star(LightForm.White,Pearl,hand,size*(.28f+.46f*pulse),strength*1.87f);
        // Sparks gather towards the raised palm then leave its fingers.
        for(int j=0;j<15;j++){
            float offset=j*2.399963f;
            float f=Curve(.72f+.021f*j,1.295f+.005f*j,phase);
            float r=.14f+.74f*(1-f)+open*(.7f+.08f*(j%7));
            V radial=Ring(a,b,offset+phase*(j%2==0?3:-2));
            V p=hand+size*(r*radial+axis*(.09f*Sin(offset+phase*3)+open*(.66f+.166f*(j%5))));
            V v=V.Cross(axis,radial)*.09f+radial*(open*.35f-.11f*(1-f))+.24f*open*axis;
            g.Strip(LightForm.Needle,j%3==1?Azure:Orchid,p-v*size,p,size*.056f,size*.056f,strength*.76f);
            g.Star(LightForm.White,j%3==1?Azure:Pearl,p,size*(.106f+.014f*(j%4)),strength);
        }
        if(open>.001f&&open<.97f){
            V hub=hand+axis*(open*.44f*size);
            g.Wave(Orchid,hub,axis,(.26f+open*1.05f)*size,.096f*size,(1-open)*pulse,phase*2,26);
        }
    }
    internal void Draw(Lines g,float now){
        if(!(amount>0&&now>=tick&&now-tick<.11f)){Clear();return;}
        if(g.Count>Lines.Capacity-Limit)return;
        V axis=Lines.Unit(tip-grip,V.UnitY);
        V a=Lines.Unit(V.Cross(hand-grip,axis),Lines.Basis(axis));
        V b=V.Cross(axis,a);
        float charge=amount*Curve(.14f,1.026f,phase)*(1-Curve(1.23f,1.857f,phase));
        float pulse=amount*Burst(phase,1.31f,.092f);
        float curl=amount*Curve(.64f,1.27f,phase)*(1-Curve(1.44f,2.00f,phase));
        Braid(g,a,b,charge);
        Crown(g,axis,a,b,charge,pulse);
        V outwards=Lines.Unit(V.Cross(b,axis),a);
        Release(g,outwards,axis,V.Cross(outwards,axis),curl,pulse);
    }
}
