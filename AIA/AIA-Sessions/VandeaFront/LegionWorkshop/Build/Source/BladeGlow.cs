// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
namespace Demeisen.Chaos;

// A continuous ribbon between adjacent source markers. Each point is transformed by
// the final palm, including animation mixing, corrections and the live unit scale.
// No temporal extrapolation across teleports, changes of owner or a hidden model.
internal sealed partial class BladeGlow {
    internal readonly Vector3[] Points;
    readonly int color,hot,shade;
    readonly bool voidEdge,blight,chosen;
    readonly float[] times=new float[12];
    readonly Vector3[][] history=new Vector3[12][];
    readonly float lifetime;
    int lead,entries;
    internal int Samples=>entries;
    internal BladeGlow(Equipment kit){
        Points=new Vector3[kit.edge.Length];
        for(int i=0;i<history.Length;i++)history[i]=new Vector3[Points.Length];
        voidEdge=kit.choice=="void_sword";blight=kit.choice=="doom_sickle";chosen=kit.choice=="chosen_sword";
        (color,hot,shade,lifetime)=kit.choice switch{
            "fire_sword"=>(0xff6718,0xffeb83,0xd2290b,.105f),
            "void_sword"=>(0xa056ff,0xf7ddff,0x5037ed,.128f),
            "doom_sickle"=>(0x91c222,0xcdffac,0x39833d,.117f),
            "chosen_sword"=>(0xff3736,0xffce8a,0xb82520,.091f),
            _=>throw new ArgumentException("Blade recipe")
        };
    }
    internal void Break(){lead=0;entries=0;}
    int Back(int offset)=>(lead-offset+times.Length)%times.Length;
    float Trace(float now,float weight,float scale){
        int end=Points.Length-1;
        float delta=entries>0?now-times[lead]:0f;
        if(delta<0||delta>.12f||entries>0&&Distance(Points[0],history[lead][0])>scale*(3.5f+delta*405))Break();
        if(entries==0||delta>.005f){
            lead=Back(-1);
            times[lead]=now;Array.Copy(Points,history[lead],Points.Length);
            entries=Math.Min(entries+1,times.Length);
        }
        while(entries>2&&now-times[Back(entries-2)]>lifetime)entries--;
        if(entries<2||weight<=0)return 0;
        int old=Back(1);
        var tip=Points[end]-history[old][end];
        var grip=Points[0]-history[old][0];
        float speed=(tip-grip).Length()/(Max(.001f,now-times[old])*scale);
        return Math.Clamp((speed-7f)*.028f,0,1)*weight;
    }
    static Vector3 Smooth(Vector3 a,Vector3 b,Vector3 c,Vector3 d,float t){
        var m=.5f*(c-a);var n=.5f*(d-b);
        return b+t*(m+t*(3*(c-b)-2*m-n+t*(2*(b-c)+m+n)));
    }
    void Veil(Lines g,float now,float power,float scale,int limit=Lines.Capacity){
        if(entries<2||power<.025f)return;
        int end=Points.Length-1;
        for(int j=0;j<entries-1;j++){
            int front=Back(j),rear=Back(j+1);
            var a=history[Back(Math.Max(0,j-1))];var b=history[front];
            var c=history[rear];var d=history[Back(Math.Min(entries-1,j+2))];
            float fade=Max(0,1-(now-times[front])/lifetime);
            float gain=power*fade*fade;
            if(fade<=.001f)break;
            float older=1-(now-times[rear])/lifetime;
            float step=Distance(b[end],c[end])/scale;
            if(step>30f)break;
            int n=Math.Clamp((int)Ceiling(step*1.28f),2,12);
            for(int k=0;k<n;k++){
                if(g.Count+8*end>limit)return;
                float t=(float)k/n,t1=(float)(k+1)/n;
                float t0=fade+(older-fade)*t,t2=fade+(older-fade)*t1;
                if(t0<.001f)break;
                t2=Max(0,t2);
                Vector3 Arc(int i,float s)=>Smooth(a[i],b[i],c[i],d[i],s);
                Vector3 u=Arc(1,t),v=Arc(1,t1);
                for(int e=2;e<=end;e++){
                    var p=Arc(e,t);var q=Arc(e,t1);
                    float a0=(float)(e-2)/(end-1),a1=(float)(e-1)/(end-1);
                    // One falloff across the full arc. Repeating the same cross-section
                    // per source marker would leave comb-shaped gaps in the veil.
                    g.Plane(LightForm.Blade,shade,u,v,q,p,power*.71f,t0,t2,.49f*a0,.49f*a1);
                    g.Plane(LightForm.Blade,color,u,v,q,p,power*.36f,t0,t2,.68f*a0,.68f*a1);
                    if(e==end){
                        g.Strip(LightForm.Needle,color,p,q,scale*.57f,scale*.57f,gain*.78f);
                        g.Strip(LightForm.Needle,hot,p,q,scale*.096f,scale*.096f,gain*.58f);
                    }
                    u=p;v=q;
                }
            }
        }
    }
    internal void Render(Lines g,float now,float weight,float scale){
        if(!float.IsFinite(now)||!(scale>.01f&&scale<100))return;
        foreach(var p in Points)if(!Lines.Valid(p)){Break();return;}
        float swing=Trace(now,Math.Clamp(weight,0,1),scale);
        float pulse=.84f+.16f*Sin(now*5.1f);
        int end=Points.Length-1;
        Veil(g,now,swing,scale);
        if(entries>1&&swing>.06f){
            // Detached sparks follow the real edge velocity and disperse as the
            // weapon clears them. Keep the halo short compared to the blade.
            for(int tick=1;tick<entries;tick++){
                int j=Back(tick);float age=(now-times[j])/lifetime;
                if(age>=1)continue;
                var flow=history[j];float born=times[j];
                for(int ember=0;ember<4;ember++){
                    float rnd=Sin(3.1f*ember+811*born);
                    float where=(end-1)*(.52f+.44f*Sin(300*born+1.533f*ember));
                    int k=1+(int)where;var p=Lerp(flow[k],flow[k+1],where%1);
                    var velocity=Lines.Unit(p-Points[k],UnitY);
                    var drift=velocity*(.3f+.75f*rnd)+g.Right*Sin(61*born+6.7f*ember)+g.Up*(.8f*rnd+.24f);
                    p+=scale*age*drift;
                    float gain=swing*(1-age)*(.87f+.28f*rnd);
                    if(blight)g.Star(LightForm.Mist,color,p,scale*(.48f+age*2.3f),gain*.53f,born*46);
                    else if(voidEdge)g.Star(LightForm.Star,hot,p,scale*(.52f+.31f*rnd),gain*.83f,7*born);
                    else g.Strip(LightForm.Tail,hot,p-scale*drift*.43f,p,scale*.12f,scale*.12f,gain*1.3f);
                }
            }
        }
        for(int i=0;i<=end;i++){
            var p=Points[i];float w=.53f+.47f*i/end;
            float spark=Sin(11.3f*now-2.2f*i)*.25f+.74f;
            if(i>0){
                var a=Points[i-1];
                g.Strip(LightForm.Needle,color,a,p,scale*1.28f,scale*1.28f,w*(.38f+swing*.36f));
                if(blight||voidEdge)g.Star(LightForm.White,color,p,scale*(2.14f+.55f*spark),w*(.36f+.21f*swing));
                g.Strip(LightForm.Needle,hot,a,p,scale*.134f,scale*.134f,w*(.49f+.44f*pulse+swing*.21f));
                if(voidEdge){
                    var axis=Lines.Basis(p-a);
                    var mid=Lerp(a,p,.5f)+axis*.105f*Sin(now*38+i);
                    g.Strip(LightForm.Lightning,color,a,mid,scale*.4f,scale*.4f,spark*.56f);
                    g.Strip(LightForm.Lightning,color,mid,p,scale*.4f,scale*.4f,spark*.56f);
                }
            }
            if(blight){
                g.Star(LightForm.Mist,color,p,scale*(3.72f+1.29f*spark),1.18f*w,now+i);
                g.Star(LightForm.Ash,shade,p+UnitY*scale*.45f,scale*3.25f,1.15f*w,-now-i);
                var cap=p+UnitY*(.8f+spark)*scale;
                g.Strip(LightForm.Ejecta,color,p,cap,.79f*scale,.48f*scale,1.47f*w);
                float t=now*1.19f+i*.34f;t-=Floor(t);
                g.Star(LightForm.Plasma,hot,p+scale*t*(UnitY*.83f+g.Right*Sin(i*81f)*.23f),scale*(.35f-.2f*t),w*.6f*(1-t),i+now);
            }else if(!voidEdge){
                for(int z=0;z<2;z++){
                    float t=now*2.18f+.368f*i+.51f*z;t-=Floor(t);
                    Vector3 offset=UnitY*(.42f+t)*scale*(chosen?1.54f:2.13f)+g.Right*(.36f*scale*Sin(9*now+i*2.153f+z));
                    var pt=Lerp(p,Points[Math.Min(i+1,end)],.35f*z);
                    g.Star(LightForm.Burn,color,pt+offset*.23f,scale*(1.18f+t),w*(1-t)*.87f,now*2+i);
                    g.Strip(LightForm.Jet,color,pt,pt+offset,scale*1.06f,scale*.56f,(1-t)*1.83f*w);
                    g.Strip(LightForm.Tail,hot,pt+offset*.62f,pt,scale*.3f,scale*.3f,(1-t)*1.17f*w);
                    g.Star(LightForm.Ejecta,hot,pt+offset*(1.7f*t),scale*(.28f-.17f*t),w*(1-t),now+i);
                }
                if(chosen&&i%2==0){
                    g.Star(LightForm.Burn,shade,p,1.86f*scale,spark*.76f,-now);
                    g.Star(LightForm.Star,hot,p,1.94f*scale,spark*.61f,.35f);
                }
            }
            float strength=(i==end?1.24f:.42f)*pulse*w;
            g.Star(LightForm.White,hot,p,(i==end?.6f:.34f)*scale,strength);
            if(i==end)g.Star(LightForm.Star,color,p,scale*(2.22f+swing*1.52f),strength*.72f,now*1.09f);
        }
    }
}

