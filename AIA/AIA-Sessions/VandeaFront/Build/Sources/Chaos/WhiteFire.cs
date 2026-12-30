// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Volkite. The ray stops at the trigger release. Hot fragments and ash survive the ray.
// Visual only. No change to hit logic or a unit's health, cost, damage or status.
using System;
using System.Numerics;
using static System.MathF;
namespace Demeisen.Chaos;
internal sealed partial class Flight {
    internal bool Phosphor=>R.family is "Charger" or "Lesser" or "Volkite" or "Culverin";
    internal float BurnTime=>R.family switch{"Lesser"=>1.32f,"Charger"=>1.63f,"Volkite"=>2.04f,"Culverin"=>2.71f,_=>.01f};
    const int Chalk=0xfffefa,Fume=0xdee5eb,Fringe=0xff9a38,Hot=0xffe078;
    void WhiteFire(Lines g,float age,Vector3 d,float w,float power){
        var side=Lines.Basis(d);
        var up=Vector3.Cross(d,side);
        float distance=Vector3.Distance(A,B);
        bool heavy=R.family=="Culverin";
        // The original UV mask is retained on the beam envelope.
        g.Strip(LightForm.Volk,Fringe,A,B,w*5.7f,w*6.4f,power*.41f);
        g.Strip(LightForm.Needle,Hue,A,B,w*2.2f,w*2.8f,power*1.73f);
        g.Strip(LightForm.Needle,Chalk,A,B,w*.79f,w*.92f,power*3.99f);
        g.Strip(LightForm.Needle,Hue,A,B,w*7.3f,w*9.5f,power*.16f);
        g.Star(LightForm.Heat,Hue,A,16*w,power*3.49f);
        g.Star(LightForm.Pulse,Chalk,A,5.8f*w,power*3.73f,age*3);
        g.Star(LightForm.Pulse,Hot,B,w*12.9f,power*2.09f,-age*1.68f);
        int n=heavy?15:10;
        for(int i=0;i<n;i++){
            float f=(i/(float)n+age*2.19f)%1;
            float a=Rand(i+16)*PI*2+age*4.5f;
            var p=Vector3.Lerp(A,B,f)+(side*Cos(a)+up*Sin(a))*w*(.51f+2.45f*Rand(i+17));
            float gain=power*Sat(5*Min(f,1-f));
            g.Strip(LightForm.Tail,Hue,p-d*Min(distance*f,w*(1.17f+Rand(i)*8.11f)),p,.18f*w,.68f*w,2.97f*gain);
            if(i%3==0)g.Star(LightForm.Powder,Fume,p,w*4,gain*.47f,age*.93f+a);
        }
        // Pale flakes leave the muzzle ahead of its short-lived white vapour.
        for(int i=0;i<7;i++){
            float f=(age*3.9f+i/7f)%1;
            float a=Rand(i+121)*2*PI;
            var spin=(side*Cos(a)+up*Sin(a));
            var p=A+d*Min(distance*.29f,w*f*(9.4f+Rand(i+59)*6.6f))+spin*(f*w*(1+Rand(i)*2.65f));
            float v=power*Sat(6*f)*Sat(2.7f*(1-f));
            g.Strip(LightForm.Tail,Chalk,p-(d+spin*.21f)*w*2.38f,p,.18f*w,.36f*w,v*3.45f);
            g.Star(LightForm.Chalk,Fume,p,w*(2.7f+3.8f*f),v*.51f,a+f);
        }
        if(heavy){
            g.Strip(LightForm.Thermal,Hue,A,B,5.1f*w,6.3f*w,power*1.1f,age*12);
            g.Strip(LightForm.Lightning,Chalk,A,B,2.3f*w,2.3f*w,power*.7f,Sin(age*15));
        }
    }
    void WhiteImpact(Lines g,float age){
        float life=BurnTime,t=age/life,k=1-t;
        float s=R.diameter,rad=.67f+s*4.32f;
        bool heavy=R.family=="Culverin";
        float fast=Sat(1-age/.24f);
        var y=Vector3.UnitY;
        var axis=Lines.Unit(A-B,Vector3.UnitX);
        var lateral=Lines.Unit(Vector3.Cross(axis,y),Vector3.UnitZ);
        var wind=new Vector3(.36f,0,.17f);
        // The simulation may put the endpoint inside the hull. Keep the first
        // flash on the recorded impact, then throw flakes back out of the plate.
        float near=Min(Vector3.Distance(A,B)*.17f,rad*.64f);
        var origin=B+(axis*near+y*(rad*.24f))*Sat(age*24f);
        if(age<.18f){
            g.Star(LightForm.Star,Chalk,B,rad*4.41f,3.18f*fast,age*4.3f);
            g.Strip(LightForm.Ramp,Hot,B,origin,rad*.18f,rad*.52f,fast*2.74f);
        }
        float steady=Sat((.8f-t)*4.1f)*(.88f+.12f*Cos(age*83.14f));
        // Sharp first bloom followed by irregular cores that keep burning through the smoke.
        g.Star(LightForm.Star,Hue,origin,rad*(1.98f+3.91f*fast),2.93f*fast,Seed);
        g.Star(LightForm.White,Chalk,origin,rad*(.34f+1.38f*fast),3.94f*fast);
        g.Star(LightForm.White,Hot,origin,rad*1.69f,steady*.69f);
        for(int j=0;j<(heavy?9:6);j++){
            float a=Rand(310+j)*2*PI;
            var v=(axis*Cos(a)+lateral*Sin(a))*rad*(.21f+.56f*Rand(305+j))*Sat(age*6);
            float f=(age*(1.4f+Rand(j+133))+Rand(j+130))%1;
            float bright=Sat((.78f-t)*4)*Sin(f*PI);
            var p=origin+v+y*rad*(.12f+1.13f*f);
            g.Star(LightForm.Steam,Hue,p,rad*(.8f+.89f*f),bright*1.42f,a+f*2);
            g.Star(LightForm.Ejecta,Chalk,p-y*.16f*rad,rad*.57f,bright*1.57f,2.8f*f-a);
            g.Star(LightForm.White,Chalk,p-y*.21f*rad,rad*.34f,bright*1.68f);
        }
        // Repeated ejection from the impact. Each fleck has its own ballistic path and fume trail.
        int count=heavy?34:R.family=="Volkite"?24:17;
        for(int j=0;j<count;j++){
            float start=j<5?0:life*.39f*Pow(Rand(j+1),2.35f);
            float duration=.32f+.61f*Rand(j+60)+(heavy?.13f:0);
            float t0=age-start;if(t0<0||t0>duration+.37f)continue;
            float a=Rand(j+86)*2*PI;
            var outwards=axis*Cos(a)+lateral*Sin(a);
            float scale=.44f+Rand(j+81)*.86f;
            // A few longer, brighter fragments form arcs at RTS scale. Keep
            // the rest close enough to see a sustained surface reaction.
            bool spray=j%4==0;
            var speed=rad*(((spray?3.61f:2.52f)*scale)*outwards+
                (1.05f+(spray?2.84f:1.87f)*Rand(j+22))*y+axis*(spray?.82f:.52f));
            Vector3 At(float f){
                f=Sat(f);
                var move=speed*(f*(1.31f-.51f*f));
                move.Y=Max(-.42f*rad,move.Y-rad*(1.53f+Rand(j+24)*1.75f)*f*f);
                return origin+move;
            }
            float u=t0/duration;
            var p=At(u);float amp=Sat(7.3f*(1-u))*(.69f+.31f*Cos(j+age*64));
            if(u<=1){
                float size=Max(s*.83f,.109f);
                var tail=At(u-(spray?.24f:.15f));
                g.Strip(LightForm.Tail,Hot,tail,p,size*.39f,size*1.86f,amp*1.41f);
                g.Strip(LightForm.Tail,Chalk,tail,p,size*.12f,size*.94f,amp*3.95f);
                g.Star(LightForm.White,Chalk,p,size*(1.75f+.84f*scale),amp*3.82f);
                if(j%3==1||spray)g.Star(LightForm.Star,Hue,p,size*6.69f,amp*2.92f,a);
            }
            if(j%2==0){
                for(int m=1;m<=4;m++){
                    float q=u-m*.068f;
                    if(q<0||q>=1)continue;
                    var past=At(q)+(y+wind)*(.086f*m)*scale;
                    float puff=Sat(4*q)*Sat(4*(1-q))*(1-m/5f);
                    g.Star(m%2==0?LightForm.Powder:LightForm.Chalk,Fume,past,Max(.102f,s)*(1.86f+m*.8f),puff*.86f,a+m*.69f);
                }
            }
        }
        // Rising columns use two Chaos white-smoke textures and the wider donor cloud mask.
        int columns=heavy?5:4;
        for(int j=0;j<columns;j++){
            float a=2*PI*j/columns;
            var drift=(axis*Cos(a)+lateral*Sin(a))*rad;
            for(int i=0;i<5;i++){
                float f=(age-(i*.087f+Rand(124+j)*.04f)*life)/(.65f*life);
                if(f<0||f>=1)continue;
                float spread=rad*(.38f+f*(1.53f+.64f*Rand(i+171)));
                var p=origin+drift*(.13f+1.09f*f)+(wind*(f*f*1.63f)+y*(f*(2.29f+Rand(540+j)*2.08f)))*rad;
                p+=axis*(.26f+.29f*Sin(f*4.1f+a))*rad;
                p+=lateral*(.15f*Sin(11*f+a))*rad;
                float opacity=Sat(6*f)*Sat((1-f)*2.2f)*Sat(6*k)*(.69f+.31f*Rand(530+i+j));
                var shape=(j+i)%3==0?LightForm.Billow:(j+i)%3==1?LightForm.Powder:LightForm.Chalk;
                g.Star(shape,i==0?Fume:Chalk,p,spread*1.68f,opacity*.78f,a+f*1.84f+i*2.13f);
            }
        }
    }
}

