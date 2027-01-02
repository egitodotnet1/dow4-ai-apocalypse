// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// The effect renderer shares one atlas. Each active colour uses one dynamic draw batch.
// Tone is baked into the UV bands so this also works with HDRP/Unlit without vertex colours.
using System;
using System.Numerics;
using System.Collections.Generic;
using static System.MathF;
namespace Demeisen.Chaos;
internal enum LightForm { Star, Burn, Mist, Flare, Bolter, Plasma, Ejecta, Thermal, Fusion, Jet, Discharge, Ray, Lens, Sonic, Dyne, Volk, Pulse, Heat, Lightning, Steam, Corona, Blast, Ring, Ash, Chalk, Powder, Billow, White, Needle, Tail, Ramp, Blade }
internal sealed class LightMap {
    internal const int Tile=128,Bands=16,Width=Tile*Bands,Rows=(int)LightForm.Blade+1,Height=Tile*Rows,Bleed=5;
    internal static readonly string[] Names={
        "glint","fireball","smoke","hotring","tracer","ion","ionFire","thermal",
        "fusion","sheath","discharge","ray","meltaRing","sonic","dyne","volkite",
        "volkRing","volkFlash","crackle","embers","vortex","breach","comet","cloud","chalk","powder","billow"
    };
    internal readonly byte[] Data=new byte[Width*Height*4];
    internal static Vector2 Coord(LightForm form,int band,float u,float v)=>new(
        (band*Tile+Bleed+.5f+u*(Tile-2*Bleed-1))/Width,((int)form*Tile+Bleed+.5f+v*(Tile-2*Bleed-1))/Height);
    internal static int Exposure(float power)=>Math.Clamp((int)(Sqrt(Max(0,power)*.25f)*16+.5f),0,16)-1;
    static float Strength(Layer l,int i){
        var a=l.Texture;int p=4*i;
        // Preserve the most luminous channel of coloured donor masks. The weapon owns the hue.
        return Max(a[p],Max(a[p+1],a[p+2]))*(1f/255f)*Sqrt(a[p+3]*(1f/255f));
    }
    static float Sample(Layer l,float u,float v){
        float x=Math.Clamp(u,0,1)*(l.Width-1),y=Math.Clamp(v,0,1)*(l.Height-1);
        int i=(int)x,j=(int)y,k=Math.Min(i+1,l.Width-1),n=Math.Min(j+1,l.Height-1);
        float A(int p,int q)=>Strength(l,p+q*l.Width);
        float f=x-i,g=y-j;
        return (A(i,j)*(1-f)+A(k,j)*f)*(1-g)+(A(i,n)*(1-f)+A(k,n)*f)*g;
    }
    static float Energy(LightForm f,Layer l,float u,float v){
        float x=2*u-1,y=2*v-1,r=x*x+y*y;
        if(f==LightForm.White)return Exp(-3.9f*r)*Min(1,Max(0,(1-r)*6));
        if(f==LightForm.Needle)return Exp(-4.1f*y*y);
        if(f==LightForm.Tail)return Exp(-5.1f*y*y)*u*Min(1,(1-u)*8);
        if(f==LightForm.Blade)return Exp(-5.4f*y*y)*u*Min(1,u*3.2f);
        if(f==LightForm.Ramp)return Exp(-6*y*y)*Sin(PI*u);
        float p=Sample(l,u,v);
        if(f is LightForm.Burn or LightForm.Mist or LightForm.Ash or LightForm.Steam or LightForm.Ejecta or LightForm.Chalk or LightForm.Powder or LightForm.Billow)
            p*=Min(1,Max(0,(1-r)*3.8f));
        if(f is LightForm.Dyne or LightForm.Bolter or LightForm.Thermal or LightForm.Plasma or LightForm.Lightning or LightForm.Fusion or LightForm.Jet or LightForm.Ray)
            p*=Min(1,Max(0,(1-Abs(x))*7));
        if(f is LightForm.Burn or LightForm.Star or LightForm.Mist or LightForm.Lightning or LightForm.Ash or LightForm.Plasma or LightForm.Dyne)p*=1.68f;
        if(f is LightForm.Bolter or LightForm.Sonic or LightForm.Steam or LightForm.Heat)p*=1.18f;
        return Math.Clamp(p,0,1);
    }
    internal LightMap(WarpBank source){
        for(int layer=0;layer<Rows;layer++){
            Layer l=layer<Names.Length?source.Layers[Names[layer]]:null;
            for(int j=0;j<Tile;j++)for(int i=0;i<Tile;i++){
                float u=Math.Clamp((i-Bleed)/(float)(Tile-2*Bleed-1),0,1),v=Math.Clamp((j-Bleed)/(float)(Tile-2*Bleed-1),0,1);
                float power=Energy((LightForm)layer,l,u,v);
                int start=((j+layer*Tile)*Width+i)*4;
                for(int band=1,p=start;band<=Bands;band++,p+=4*Tile){
                    byte a=(byte)(.5f+255*power*band/Bands);
                    Data[p]=Data[p+1]=Data[p+2]=a;Data[p+3]=255;
                }
            }
        }
    }
}
// Low-level geometry shared by Unity playback and the standalone shots reviewer.
internal readonly record struct Spark(Vector3 P,Vector2 Tex);
internal sealed class Lines {
    internal sealed class Group {
        internal readonly List<Spark> V=new(128);
        internal readonly List<int> Faces=new(192);
        internal readonly int RGB;
        internal readonly Vector3 Tint;
        internal Group(int color){
            RGB=color;
            static float Lin(int b)=>Pow((b&255)/255f,2.2f);
            Tint=new Vector3(Lin(color>>16),Lin(color>>8),Lin(color))*4;
        }
        internal void Quad(Spark a,Spark b,Spark c,Spark d){
            int i=V.Count;
            V.Add(a);V.Add(b);V.Add(c);V.Add(d);
            Faces.Add(i);Faces.Add(i+1);Faces.Add(i+2);
            Faces.Add(i);Faces.Add(i+2);Faces.Add(i+3);
        }
    }
    internal readonly Dictionary<int,Group> Paint=new();
    internal Vector3 Eye,Right,Up;
    internal const int Capacity=62400;
    internal int Count;
    internal void Reset(Vector3 eye,Vector3 right,Vector3 up){
        Eye=eye;Right=right;Up=up;Count=0;
        foreach(var g in Paint.Values){g.V.Clear();g.Faces.Clear();}
    }
    internal static Vector3 Unit(Vector3 d,Vector3 fallback)=>d.LengthSquared()>1e-8f?Vector3.Normalize(d):fallback;
    internal static Vector3 Basis(Vector3 d)=>Unit(Vector3.Cross(d,Abs(d.Y)>.88f?Vector3.UnitZ:Vector3.UnitY),Vector3.UnitX);
    internal static bool Valid(Vector3 v)=>v.LengthSquared()<4e10f;
    Group Get(int color){
        if(!Paint.TryGetValue(color,out var g))Paint[color]=g=new Group(color);
        return g;
    }
    internal void Plane(LightForm form,int rgb,Vector3 a,Vector3 b,Vector3 c,Vector3 d,float gain,float from=0,float to=1,float v0=0,float v1=1){
        int band=LightMap.Exposure(gain);
        if(band<0||Count+4>Capacity||!Valid(a)||!Valid(b)||!Valid(c)||!Valid(d))return;
        Spark At(Vector3 p,float x,float y)=>new(p,LightMap.Coord(form,band,x,y));
        Get(rgb).Quad(At(a,from,v0),At(b,to,v0),At(c,to,v1),At(d,from,v1));Count+=4;
    }
    internal void Star(LightForm form,int rgb,Vector3 center,float diameter,float gain,float angle=0,float ratio=1){
        float c=Cos(angle)*diameter*.5f,s=Sin(angle)*diameter*.5f;
        Vector3 a=Right*c+Up*s,b=(Up*c-Right*s)*ratio;
        Plane(form,rgb,center-a-b,center+a-b,center+a+b,center-a+b,gain);
    }
    internal void Strip(LightForm form,int rgb,Vector3 start,Vector3 end,float first,float last,float power,float roll=0){
        Vector3 v=end-start;if(v.LengthSquared()<1e-7f)return;
        Vector3 d=Vector3.Normalize(v);
        var width=Unit(Vector3.Cross(d,Eye-(start+end)*.5f),Basis(d));
        if(roll!=0)width=width*Cos(roll)+Vector3.Cross(d,width)*Sin(roll);
        // A stretched trapezoid split into only two triangles bends the centre of its texture.
        float change=Abs(first-last)/Max(.00001f,Max(first,last));
        int slices=change<.11f?1:change<.53f?5:10;
        var p=start;var a=width*(first*.5f);
        for(int i=1;i<=slices;i++){
            float t=(float)i/slices;
            Vector3 q=start+v*t,b=width*((first+(last-first)*t)*.5f);
            Plane(form,rgb,p-a,q-b,q+b,p+a,power,(i-1f)/slices,t);
            p=q;a=b;
        }
    }
    // A wave is a true ring in space. Adjacent segments share a centreline and edge normals.
    internal void Wave(int rgb,Vector3 origin,Vector3 axis,float radius,float thickness,float gain,float angle=0,int sides=48){
        if(radius<.008f||thickness<.001f||gain<.006f||Count+sides*4>Capacity)return;
        Vector3 x=Basis(axis),y=Vector3.Cross(axis,x);
        var prev=x*Cos(angle)+y*Sin(angle);
        float inner=Max(0,radius-thickness*.5f),outer=radius+thickness*.5f;
        for(int i=1;i<=sides;i++){
            float a=angle+i*(2*PI/sides);var next=x*Cos(a)+y*Sin(a);
            Plane(LightForm.Needle,rgb,origin+prev*inner,origin+next*inner,origin+next*outer,origin+prev*outer,gain);
            if(Abs(Vector3.Dot(axis,Unit(Eye-origin,Right)))<.36f){
                // Retain the thickness of a lens viewed nearly edge-on.
                var a0=axis*(thickness*.39f);
                Plane(LightForm.Needle,rgb,origin+prev*radius-a0,origin+next*radius-a0,origin+next*radius+a0,origin+prev*radius+a0,gain*.47f);
            }
            prev=next;
        }
    }
}

