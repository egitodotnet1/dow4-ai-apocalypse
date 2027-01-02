// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Portable part of the FX renderer. All timing uses game seconds. No simulation references.
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Numerics;
namespace Demeisen.Chaos;
internal sealed class Layer {
    public readonly string Key;
    public readonly float Duration,PeakWidth;
    public readonly int Blend,Width,Height;
    public readonly byte[] Texture;
    readonly float[] radius,length,color;
    public Layer(BinaryReader b){
        Key=b.ReadString();Duration=b.ReadSingle();Blend=b.ReadInt32();Width=b.ReadInt32();Height=b.ReadInt32();
        if(Key.Length>32||!(Duration>0&&Duration<60)||Width is <1 or >2048||Height is <1 or >2048||Blend is <1 or >2)throw new InvalidDataException("effect parameters");
        radius=Curve(b,2);length=Curve(b,2);color=Curve(b,5);
        // Soulstorm additive keys can encode energy in RGB alone.
        bool rgbOnly=Blend==2;
        for(int i=4;i<color.Length;i+=5)rgbOnly&=color[i]==0;
        if(rgbOnly)for(int i=4;i<color.Length;i+=5)color[i]=255;
        float peak=.01f;
        for(int i=1;i<radius.Length;i+=2)peak=Math.Max(peak,radius[i]);
        PeakWidth=peak;
        Texture=b.ReadBytes(Width*Height*4);
        if(Texture.Length!=Width*Height*4)throw new InvalidDataException("effect surface");
    }
    // LoadRawTextureData validates the buffer against all allocated mip levels.
    // Supply the base surface plus zero storage for lower levels. Apply regenerates
    // those levels from the original, including odd and non-square textures.
    public byte[] Upload(int levels){
        if(levels<1||levels>12)throw new ArgumentOutOfRangeException(nameof(levels));
        if(levels==1)return Texture;
        int bytes=0;
        for(int i=0;i<levels;i++)bytes+=4*Math.Max(1,Width>>i)*Math.Max(1,Height>>i);
        var full=new byte[bytes];
        Buffer.BlockCopy(Texture,0,full,0,Texture.Length);
        return full;
    }
    static float[] Curve(BinaryReader b,int stride){
        int n=b.ReadInt32();if(n is <1 or >128)throw new InvalidDataException("curve length");
        float[] v=new float[n*stride];
        for(int i=0;i<v.Length;i++){
            v[i]=b.ReadSingle();
            if(!float.IsFinite(v[i])||Math.Abs(v[i])>8192f||i%stride==0&&(v[i]<0||v[i]>1f||i>0&&v[i]<v[i-stride]))throw new InvalidDataException("effect curve");
        }
        return v;
    }
    static float Point(float[] v,int stride,int comp,float f){
        if(f<=v[0])return v[comp];
        for(int i=stride;i<v.Length;i+=stride)if(v[i]>=f){
            float t=(f-v[i-stride])/Math.Max(.000001f,v[i]-v[i-stride]);
            return v[i-stride+comp]+t*(v[i+comp]-v[i-stride+comp]);
        }
        return v[v.Length-stride+comp];
    }
    public float Radius(float t)=>Point(radius,2,1,t);
    public float Length(float t)=>Point(length,2,1,t);
    public Vector4 Color(float t)=>new Vector4(Point(color,5,1,t),Point(color,5,2,t),Point(color,5,3,t),Point(color,5,4,t))/255f;
}
internal sealed class WarpBank {
    public readonly Dictionary<string,Layer> Layers=new();
    public readonly Dictionary<string,string> Keys=new();
    public WarpBank(string file){
        using var stream=File.OpenRead(file);
        using var b=new BinaryReader(stream);
        if(stream.Length>40*1024*1024||Encoding.ASCII.GetString(b.ReadBytes(8))!="AIAwarp2")throw new InvalidDataException("effect bank");
        int l=b.ReadInt32(),p=b.ReadInt32();
        if(l is <1 or >64||p is <1 or >64)throw new InvalidDataException("effect count");
        for(int i=0;i<p;i++){
            var key=b.ReadString();var val=b.ReadString();
            if(key.Length>32||!Guid.TryParseExact(val,"N",out var _))throw new InvalidDataException("base address");
            Keys.Add(key,val);
        }
        for(int i=0;i<l;i++){var layer=new Layer(b);Layers.Add(layer.Key,layer);}
        if(stream.Position!=stream.Length)throw new InvalidDataException("trailing effect data");
    }
}
internal enum Surface { Native,Floor,Shock,Shaft,Wake,Cap,Skirt,Neck,Filament,Locator,Wave,Corona,Eye,Fireball,Crown,Arc,Trace,Veil,Stream,Billow,Curl,Column,Well,Tempest,Lightning,Spire,Aperture,Sigil,Nimbus,Pupil,Chasm,Lids,Iris,Whorl,Siphon,Ember }
internal sealed class Shell {
    public readonly Vector3[] V;
    public readonly Vector2[] UV;
    public readonly int[] Idx;
    public readonly int Sectors,Rows;
    public Shell(Surface shape){
        if(shape==Surface.Native)throw new ArgumentException();
        if(shape is Surface.Billow or Surface.Column or Surface.Curl){
            (V,UV,Idx,Sectors,Rows)=Vapor.Build(shape);return;
        }
        int n=Sectors=shape switch { Surface.Lids=>160,Surface.Iris=>192,Surface.Whorl or Surface.Siphon=>18,Surface.Ember=>48,Surface.Shock=>192,Surface.Chasm=>192,Surface.Nimbus=>144,Surface.Sigil=>96,Surface.Floor=>128,Surface.Filament=>24,Surface.Wave or Surface.Locator=>160,Surface.Crown or Surface.Fireball or Surface.Eye=>80,Surface.Lightning=>12,Surface.Tempest=>120,Surface.Arc or Surface.Trace or Surface.Stream=>16,_=>96 };
        int m=Rows=shape switch { Surface.Lids=>12,Surface.Iris=>18,Surface.Whorl or Surface.Siphon=>96,Surface.Lightning=>132,Surface.Chasm=>44,Surface.Nimbus=>16,Surface.Sigil=>24,Surface.Tempest=>64,Surface.Floor=>8,Surface.Shock=>14,Surface.Filament=>72,Surface.Shaft or Surface.Corona=>56,Surface.Arc or Surface.Trace or Surface.Stream=>80,Surface.Locator or Surface.Wave=>14,_=>28 };
        V=new Vector3[(n+1)*(m+1)];UV=new Vector2[V.Length];Idx=new int[n*m*6];
        var offset=0;
        const float tau=MathF.PI*2;
        for(int row=0;row<=m;row++){
            float h=(float)row/m;
            for(int i=0;i<=n;i++){
                float s=(float)i/n,phase=i==n?0:s*tau;
                float x=MathF.Cos(phase),z=MathF.Sin(phase);
                float u=s,v=h,r=1f,y=h;
                float ripple=MathF.Sin(phase*5+h*6)*.049f+MathF.Cos(phase*9-h*4)*.035f+MathF.Cos(phase*3+h)*.026f;
                switch(shape){
                    case Surface.Lids:{
                        // Two curved, tapered margins on one closed loop. Bow toward the viewer.
                        float rim=2*h-1;
                        float bx=.838f+.034f*rim;
                        float by=.392f+.042f*rim;
                        y=z*by*MathF.Sqrt(1-.963f*x*x);
                        x*=bx;z=.408f*y+.257f*x*x-.08f+.04f*rim*rim;
                        u=.5f+.143f*rim;v=.5f+.018f*MathF.Cos(8*phase);
                        break;
                    }
                    case Surface.Iris:{
                        // Radial fibres sweep out from a dark, vertical aperture to a corneal rim.
                        float tip=.086f*MathF.Sqrt(1-.982f*z*z);
                        y=z*(.277f+.055f*h);
                        x*=tip+(.323f-tip)*h;
                        z=.405f*y+.108f*h*h-.132f;
                        u=.5f+.079f*h+.023f*MathF.Sin(35*phase+h*1.9f);
                        v=.5f+.033f*MathF.Cos(37*phase+.7f*h);
                        break;
                    }
                    case Surface.Siphon:
                    case Surface.Whorl:{
                        bool blood=shape==Surface.Siphon;
                        float head=MathF.Sin(MathF.PI*h);
                        float spiral=h*tau*(blood?1.34f:.824f);
                        float path=blood?.003f+.395f*(1-h)*(1-h):.11f+.61f*head+.12f*h;
                        float breadth=(blood?.072f:.068f)*(.022f+.978f*head);
                        float side=(blood?.042f:.013f)*(.017f+.983f*head);
                        float across=path+x*breadth;
                        float along=z*side;
                        x=across*MathF.Cos(spiral)-along*MathF.Sin(spiral);
                        z=across*MathF.Sin(spiral)+along*MathF.Cos(spiral);
                        y=h+(blood?0f:.036f*head*MathF.Cos(spiral*3));
                        u=.5f+.19f*MathF.Cos(phase);v=.5f+.074f*(2*h-1);
                        break;
                    }
                    case Surface.Ember:{
                        float lat=h*MathF.PI;
                        r=.001f+MathF.Sin(lat);
                        y=-MathF.Cos(lat);
                        u=.5f+.083f*r*x;v=.5f+.084f*y;
                        break;
                    }
                    case Surface.Nimbus:{
                        // A rotating band of donor runes on the inside of a concave vault.
                        // Its plane tilts back above the hovering eye and it turns around a local axis.
                        float rad=.001f+.999f*h;
                        u=.5f+.498f*rad*x;v=.5f+.498f*rad*z;
                        y=rad*z;x=rad*x;
                        z=.39f*y+.23f*(1-rad)+.06f*MathF.Sin(3*phase)*rad;
                        break;
                    }
                    case Surface.Sigil:{
                        // A curved, backward-leaning aperture with the supplied emblem at its
                        // native aspect ratio. Parameterise all four corners, keeping the eye centered.
                        float outer=MathF.Max(MathF.Abs(x),MathF.Abs(z));
                        float sx=h*x/outer,sy=h*z/outer;
                        u=.5f+.5f*sx;v=.5f+.5f*sy;
                        x=sx-.002f;y=(v-.4791f)*2.6574074f;
                        z=.388f*y+.25f*x*x+.035f*MathF.Sin(y*2.9f)*x*x;
                        break;
                    }
                    case Surface.Chasm:{
                        // Convex inner lip folds out into a low, broken spiral on the terrain.
                        float inward=1-h,theta=phase+4.1f*inward+2.23f*inward*inward;
                        float path=MathF.Sin(4*theta)+.54f*MathF.Sin(7*theta+.71f)+.21f*MathF.Cos(13*theta);
                        float band=MathF.Exp(-58*(h-.29f)*(h-.29f));
                        float radialFactor=.043f+.94f*h;
                        r=radialFactor*(1+.055f*path+.045f*ripple);
                        y=.023f+(.61f+.26f*path)*band+.42f*inward*inward+.045f*path*MathF.Sin(h*MathF.PI);
                        float tc=.044f+.445f*h;
                        u=.5f+tc*MathF.Cos(theta);v=.5f-tc*MathF.Sin(theta);
                        break;
                    }
                    case Surface.Tempest:{
                        // A warped funnel with two winds cutting into the flared rim.
                        float th=phase+9.3f*h+.73f*MathF.Cos(h*8);
                        float fluting=MathF.Sin(th*3.0f)+.56f*MathF.Cos(th*7.0f);
                        float neck=.154f+.067f*MathF.Exp(-24*h)+.76f*h*h*h;
                        r=neck*(.967f+.104f*fluting+.63f*ripple);
                        x+=.17f*MathF.Sin(6.7f*h)*MathF.Sin(h*MathF.PI);
                        z+=.10f*MathF.Cos(11f*h)*MathF.Sin(h*MathF.PI);
                        y=h*(.944f+.061f*fluting*h*h);
                        float tex=.469f*(.21f+.78f*h);
                        u=.5f+tex*MathF.Cos(th);v=.5f+tex*MathF.Sin(th);break;
                    }
                    case Surface.Lightning:{
                        // Hollow tubes with a branching, jagged strike line and a narrow foot.
                        float k1=phase,drift=h*.87f+.065f*MathF.Sin(h*7.5f);
                        float echo=MathF.Abs(MathF.Sin(32*h))-.64f;
                        float taper=.002f+.009f*MathF.Sin(MathF.PI*h);
                        x=drift+.137f*echo+.043f*MathF.Cos(112*h)+.024f*MathF.Cos(265*h)+taper*MathF.Cos(k1);
                        z=.26f*MathF.Sin(h*5)+.082f*MathF.Cos(34*h)+.024f*MathF.Sin(h*99)+taper*MathF.Sin(k1);
                        r=1;u=.12f+h*.78f;v=.5f+.105f*MathF.Cos(phase);break;
                    }
                    case Surface.Spire:
                        r=(.82f+.21f*MathF.Cos(phase*4+7*h))*(1-.83f*h)*(1+.9f*ripple);
                        u=.5f+.46f*MathF.Cos(phase+5*h)*(1-h);v=.5f+.46f*MathF.Sin(phase+5*h)*(1-h);break;
                    case Surface.Aperture:
                    case Surface.Well:
                        r=.001f+.999f*h;y=h*h;
                        float whirl=phase+1.92f*(1-h)*(1-h);
                        u=.5f+.491f*r*MathF.Cos(whirl);
                        v=.5f-.491f*r*MathF.Sin(whirl);break;
                    case Surface.Locator:
                        // The legacy locator uses corner brackets. Map the complete square,
                        // including the four corners, onto the ground.
                        r=(.001f+.999f*h)/MathF.Max(MathF.Abs(x),MathF.Abs(z));y=0;
                        u=.5f+.4998f*r*x;v=.5f+.4998f*r*z;break;
                    case Surface.Floor:
                        r=.001f+.999f*h;y=0;
                        u=.5f+.498f*r*x;v=.5f+.498f*r*z;break;
                    case Surface.Wave:
                        r=.001f+.999f*h;y=.91f*MathF.Pow(MathF.Sin(MathF.PI*h*h),2)+.018f;
                        u=.5f+.493f*r*x;v=.5f+.493f*r*z;break;
                    case Surface.Corona:
                        r=(.82f+1.35f*MathF.Exp(-18*h)+.1f*MathF.Cos(37*h+phase*9));
                        u=.02f+h*.96f;v=.505f+.037f*MathF.Sin(phase*5+h*10);break;
                    case Surface.Pupil:{
                        float lat=MathF.PI*h;
                        r=.001f+MathF.Sin(lat);
                        y=-MathF.Cos(lat);
                        u=.5f+.17f*x*r;v=.5f+.17f*y;
                        break;
                    }
                    case Surface.Eye:
                    case Surface.Fireball:
                        float phi=h*MathF.PI;
                        float f1=MathF.Sin(phi);
                        r=.001f+f1*(1+1.35f*ripple*f1);
                        y=-MathF.Cos(phi)*.88f+.49f*ripple*f1;
                        // Sloped projection. Every camera angle sees a curved, mottled edge.
                        u=.5f+.476f*x*f1;v=.5f+.448f*(y*.85f+z*f1*.44f);break;
                    case Surface.Crown:
                        float roll=MathF.PI*h,bulge=MathF.Sin(roll);
                        float lobe=MathF.Sin(phase*11+.74f*MathF.Cos(phase*3));
                        r=.66f+(.23f+.081f*lobe)*bulge+ripple;
                        y=-.46f*MathF.Cos(roll)+.076f*lobe+.61f*ripple;
                        u=.5f+.475f*MathF.Sin(phase*5+.5f)*bulge;
                        v=.5f+.44f*MathF.Cos(roll);break;
                    case Surface.Veil:
                        r=.12f+.86f*h*(1+ripple);
                        y=(1-h)*(.72f+2.24f*ripple);
                        u=.5f+.465f*x*h;v=.5f+.465f*z*h;break;
                    case Surface.Arc:
                    case Surface.Trace:
                    case Surface.Stream:
                        float bend=h*(1-h);
                        float radius=.002f+MathF.Sin(h*MathF.PI)*(shape==Surface.Trace?.006f:.021f);
                        float angle=h*(shape==Surface.Stream?14.2f:3.74f)+.21f*MathF.Cos(14*h);
                        float wave=MathF.Sin(h*86)*.023f+MathF.Sin(h*24)*.052f+MathF.Sin(h*175)*.012f;
                        float radial=shape==Surface.Stream?.20f+h*.74f:.22f+.69f*h;
                        if(shape==Surface.Trace){
                            x=.074f+.92f*h+radius*x;z=.09f*MathF.Sin(3.1f*h)+radius*z;
                            y=3.7f*bend+.022f;
                        }else{
                            x=MathF.Cos(angle)*radial+radius*x+wave;
                            z=MathF.Sin(angle)*radial+radius*z+MathF.Sin(angle*8)*.026f;
                        }
                        r=1;u=h;v=.5f+.08f*MathF.Sin(phase);break;
                    case Surface.Shock:
                        r=.74f+.26f*h;y=.02f+.98f*MathF.Pow(MathF.Sin(MathF.PI*h),2);
                        u=.25f+.082f*x;v=h;break;
                    case Surface.Shaft:
                        r=(.72f+.28f*MathF.Exp(-18*h)+.043f*MathF.Cos(10*h+phase*4));
                        u=.02f+h*.975f;v=.5f+.196f*MathF.Sin(phase*3+h*4f);break;
                    case Surface.Wake:
                        r=(.19f+.80f*h+.07f*ripple)*(.97f+.03f*MathF.Sin(phase*4));
                        y=(1-h)*(1-h);u=.5f+.499f*x*h;v=.5f+.499f*z*h;break;
                    case Surface.Cap:
                        // A rolled toroidal rim over an expanding crown. Keep the upper surface curved.
                        float a=h*MathF.PI;
                        r=.006f+MathF.Sin(a)*(1+ripple*.85f);
                        y=-MathF.Cos(a)*.43f+.11f*MathF.Cos(2*a)+ripple*.36f;
                        u=.5f+.493f*x*MathF.Sin(a);v=.5f+.493f*z*MathF.Sin(a);break;
                    case Surface.Skirt:
                        r=(.77f+.22f*MathF.Sin(MathF.PI*h))*(1+ripple);y=(h-.5f)*.72f;
                        u=s*4;v=h;break;
                    case Surface.Neck:
                        r=(.51f+.33f*MathF.Pow(2*h-1,2)+ripple*1.74f)*(.27f+.73f*MathF.Sin(MathF.PI*(h*.76f+.216f)));
                        float fade=Math.Clamp((h-.53f)/.45f,0,1);fade=fade*fade*(3-2*fade);
                        u=.05f+.56f*h;v=.53f+.127f*MathF.Sin(7*phase+3.53f*h)+.51f*fade;break;
                    case Surface.Filament:
                        // Continuous three-dimensional corkscrew around the beam.
                        float t=h*tau*1.76f;
                        r=(.26f+.63f*(1-h))*(1+.045f*MathF.Sin(t*5f));
                        x=MathF.Cos(t)*r+.022f*x;z=MathF.Sin(t)*r+.022f*z;r=1;
                        u=h;v=.38f+.24f*s;break;
                }
                int j=row*(n+1)+i;
                V[j]=new Vector3(x*r,y,z*r);UV[j]=new Vector2(u,v);
                if(row==m||i==n)continue;
                int b=j+n+1;
                Idx[offset++]=j;Idx[offset++]=b;Idx[offset++]=j+1;
                Idx[offset++]=j+1;Idx[offset++]=b;Idx[offset++]=b+1;
            }
        }
    }
}
internal readonly struct WarpFrame {
    public readonly Vector3 Scale;
    public readonly float Rise,Angle;
    public readonly Vector4 Tint;
    public WarpFrame(Vector3 s,float r,float a,Vector4 t){Scale=s;Rise=r;Angle=a;Tint=t;}
}
internal readonly struct Cue {
    public readonly string Key,Grade;
    public readonly Surface Shape;
    public readonly float Start,Life,Size,X,Z,Phase,Power;
    public Cue(string k,Surface shape,float start,float life,float size,float x=0,float z=0,float phase=0,float power=1,string grade=null){
        Key=k;Shape=shape;Start=start;Life=life;Size=size;X=x;Z=z;Phase=phase;Power=power;Grade=grade;
    }
    public bool FaceCamera=>Shape is Surface.Sigil or Surface.Lids or Surface.Iris;
    public float End=>Start+Life;
    static float Smooth(float v){v=Math.Clamp(v,0,1);return v*v*(3-2*v);}
    public WarpFrame Sample(Layer l,float t){
        float q=Math.Clamp((t-Start)/Life,0,1),r=Size,h=.05f,rise=.18f,turn=Phase;
        float opacity=Smooth((1-q)*5)*Smooth(q*25);
        float value=Power;
        float at=q;
        if(Key=="ground")at=.012f+q*.205f;
        if(Key=="glow")at=.0065f+q*.0365f;
        if(Key=="warp")at=q*.34f;
        if(Shape==Surface.Shock&&Key=="core")at=.64f+q*.19f;
        Vector4 tint=l.Color(at);
        float curve=Math.Clamp(l.Radius(q)/l.PeakWidth,.005f,1.12f);
        switch(Shape){
            case Surface.Lids:
            case Surface.Iris:{
                float open=Smooth(q*6)*Smooth((1-q)*5);
                float blink=1-.87f*MathF.Pow(MathF.Max(0,1-MathF.Abs(q-.581f)*12.5f),2f);
                r*=.41f+.59f*Smooth(q*5);
                h=r*(.043f+.957f*open*blink);
                turn=0;
                rise=Size*(.72f+.5f*Smooth(q*3)+.28f*q);
                tint=Shape==Surface.Lids?new Vector4(.12f,.86f,1.74f,.91f):new Vector4(1.64f,.509f,.045f,.95f);
                opacity*=Smooth(q*8)*Smooth((1-q)*5);
                break;
            }
            case Surface.Whorl:{
                float peak=Smooth(q*3.91f)*Smooth((1-q)*3.4f);
                h=Size*(.19f+1.07f*peak);
                r=Size*(.27f+.73f*peak);
                turn-=q*334;
                tint=new Vector4(.82f,.107f,1.34f,.87f);
                break;
            }
            case Surface.Ember:
            case Surface.Siphon:{
                float peak=Smooth(q*3.76f);
                float beat=.5f+.5f*MathF.Cos(34.7f*q);
                float height=Size*(.19f+1.31f*peak+.23f*q);
                turn+=q*289;
                if(Shape==Surface.Siphon){
                    r=Size*(.32f+.68f*Smooth((1-q)*1.56f));
                    h=height;
                    tint=new Vector4(1.85f,.073f,.022f,.87f);
                }else{
                    rise+=height;
                    r=Size*(.025f+.072f*peak)*(.79f+.21f*beat);h=1.22f*r;
                    tint=new Vector4(1.92f,.63f,.064f,.91f);
                }
                break;
            }
            case Surface.Pupil:
                float spark=Smooth((q-.15f)*7)*Smooth((.87f-q)*5);
                float pulse=.45f+.55f*MathF.Pow(MathF.Abs(MathF.Cos(9.33f*q)),5f);
                r*=.008f+.021f*spark*(.77f+.23f*pulse);h=r;
                turn=q*327;rise=Size*(.72f+.5f*Smooth(q*3)+.28f*q);
                tint=new Vector4(1.5f+.9f*pulse,.47f+.26f*pulse,.036f,.93f);
                opacity*=spark;break;
            case Surface.Nimbus:
                r*=(1.388f+.17f*Smooth((q-.75f)*4))*(.49f+.51f*Smooth(q*4));
                h=r;turn=q*89f-38f;
                rise=Size*(.72f+.5f*Smooth(q*3)+.28f*q);
                opacity*=Smooth(q*7)*Smooth((1-q)*3.44f);break;
            case Surface.Sigil:
                r*=curve;h=r;
                turn=3.6f*MathF.Sin(2*MathF.PI*q);
                rise=Size*(.72f+.5f*Smooth(q*3)+.28f*q);
                opacity*=Smooth(q*9)*Smooth((1-q)*3.5f);
                break;
            case Surface.Chasm:{
                float swell=Smooth(5.2f*q)*Smooth(5.2f*(1-q));
                float beat=.5f+.5f*MathF.Sin(q*35.2f+Phase);
                h=Size*(.05f+.33f*swell+.09f*beat);
                r=Size*(.12f+(.815f+.080f*beat)*swell);
                turn+=q*(Key=="vortex"?-596:321);
                value*=.78f+.33f*beat;rise=.24f;
                break;
            }
            case Surface.Tempest:
                float grow=Smooth(q*4.34f)*(.08f+.92f*Smooth((1-q)*5));
                h=Size*(.22f+1.09f*grow);r*=.18f+(.823f+.045f*MathF.Sin(41*q+Phase))*grow;
                turn+=q*(Key=="vortex"?612f:-542f);
                break;
            case Surface.Lightning:
                h=Size*(1.49f+.11f*MathF.Cos(Phase));r*=.96f+.01f*MathF.Sin(19*q);
                opacity*=.24f+.76f*MathF.Pow(MathF.Abs(MathF.Cos(q*10.7f)),3);
                turn+=q*3;
                break;
            case Surface.Spire:
                h=Size*(.12f+1.81f*Smooth(q*3.22f));r*=.81f*(1-q)+.048f;
                turn+=q*246;opacity*=Smooth((1-q)*1.5f);break;
            case Surface.Aperture:
                r*=.43f+.57f*Smooth(q*5);h=Size*(.046f+.071f*MathF.Sin(MathF.PI*q));
                turn+=q*286f;rise=.16f;break;
            case Surface.Column:
                h=Size*(.11f+.93f*Smooth(q*1.87f));r=Size*(.37f+.63f*Smooth(q*1.72f));
                turn+=q*126;break;
            case Surface.Billow: case Surface.Curl:
                float swelling=Smooth(q*1.78f);
                rise=Size*(.104f+1.124f*swelling);
                r*=.13f+.87f*swelling+.051f*q;
                h=r*.89f;turn+=q*(Shape==Surface.Curl?-32:38);break;
            case Surface.Locator:
                r*=.65f+.16f*(1-Smooth(q));
                turn+=q*38f;rise=.31f;break;
            case Surface.Eye:
                r*=.25f+.75f*Smooth(q*3.5f);
                h=r*(.66f+.12f*MathF.Cos(15*q));rise=r*.46f;
                turn+=q*98f;break;
            case Surface.Corona:
                h=108f;r*=.58f+.72f*MathF.Pow(1-q,2);
                turn+=q*107;rise=.03f;break;
            case Surface.Arc:case Surface.Stream:
                h=r*(Shape==Surface.Stream?2.18f:1.24f);
                r*=.21f+.79f*Smooth(1-q);turn+=q*(Shape==Surface.Stream?334f:-112f);
                break;
            case Surface.Trace:
                r*=.04f+.96f*(1-MathF.Pow(1-q,2.5f));
                h=r*(.56f-.41f*q);rise=.28f;break;
            case Surface.Wave:
                r*=.14f+.86f*(1-MathF.Pow(1-q,3));h=r*.095f;turn+=q*24;break;
            case Surface.Veil:
                h=r*.27f*(1-q);r*=.18f+.84f*Smooth(q*2.8f);turn+=q*31;break;
            case Surface.Fireball:
                float ext=Smooth(q*2.56f);
                rise=Size*(.08f+.65f*ext+.21f*q);
                r*=.06f+.79f*ext+.12f*q;
                h=r*.91f;turn+=q*76;break;
            case Surface.Crown:
                rise=Size*(.097f+1.13f*Smooth(q*1.8f));
                r*=.095f+.8f*Smooth(q*1.83f)+.14f*q;
                h=r*.97f;turn+=q*45;break;
            case Surface.Floor:
                r*=curve;turn+=q*(Key=="runes"?-52f:Key=="sign"?44f:115f);
                rise+=Key=="sight"?.03f:.08f;
                if(Key=="sight")r*=1.21f-Smooth(q)*.21f;
                break;
            case Surface.Shock:
                r*=.11f+.89f*(1-MathF.Pow(1-q,3));h=r*.026f;turn+=q*17;break;
            case Surface.Shaft:case Surface.Filament:
                h=Math.Min(200,l.Length(q)*2.6f+4f);
                r*=curve;turn+=q*(Shape==Surface.Shaft?62f:245f);
                rise=.12f;break;
            case Surface.Wake:
                h=.32f*r*(1-q);r*=.18f+.82f*Smooth(q*1.8f);
                turn+=q*37;break;
            case Surface.Neck:
                h=Size*(.13f+.87f*Smooth(q*1.94f));
                r=Size*.38f*(.56f+.49f*Smooth(q*1.64f));turn+=q*92;break;
            case Surface.Cap:case Surface.Skirt:
                rise=Size*(.117f+1.12f*Smooth(q*1.8f));
                r*=.11f+.90f*Smooth(q*1.55f);
                r*=.78f+.22f*curve;h=r*(Shape==Surface.Skirt?1:.87f);
                turn+=q*48;break;
        }
        if(Key=="fireball"&&(Shape==Surface.Curl||Shape==Surface.Column))opacity*=1f-Smooth((q-.34f)/.39f);
        if(Key=="ground"||Key=="glow")opacity*=.92f+.08f*MathF.Cos(29*q+Phase);
        if(Shape==Surface.Tempest&&Key=="fireball")tint=new Vector4(1,.258f,.098f,.87f);
        if(Shape==Surface.Tempest&&Key=="violet")tint=new Vector4(.89f,.34f,.95f,.95f);
        if(Shape==Surface.Tempest&&Key=="smoke")tint=new Vector4(.23f,.127f,.25f,.77f);
        if(Key=="sheath")tint*=new Vector4(.92f,.52f,.62f,1);
        if(Shape==Surface.Corona)tint*=new Vector4(1,.85f,.87f,1);
        if(Grade!=null){
            Vector4 wash=Grade switch {
                "carmine"=>new Vector4(1.74f,.24f,.09f,1),
                "bile"=>new Vector4(.63f,1.64f,.076f,1),
                "violet"=>new Vector4(1.21f,.127f,1.74f,1),
                "cerulean"=>new Vector4(.102f,.89f,1.71f,1),
                "amber"=>new Vector4(1.69f,.71f,.092f,1),
                _=>Vector4.One
            };
            float lum=(tint.X+tint.Y+tint.Z)/3;
            tint=Vector4.Lerp(tint,wash*new Vector4(lum,lum,lum,tint.W),.91f);
        }
        tint.W*=opacity;
        tint.X*=value;tint.Y*=value;tint.Z*=value;
        return new WarpFrame(new Vector3(r,MathF.Max(.002f,h),r),rise,turn,tint);
    }
}
internal static class Score {
    public const string End="unit_cha_world_end", Doom="unit_dae_exterminator",
        Chaos="unit_cha_superweapon_storm", Daemon="unit_dae_superweapon_storm";
    public static float Impact(string id)=>id switch {End=>13f,Doom=>8.8f,Chaos or Daemon=>3.03f,_=>0f};
    public static float FirstHit(string id)=>id==End?3.03f:Impact(id);
    // Follow the game's later impacts with the same donor palette and compact,
    // animated geometry. Neither a scene prefab nor a terrain grid is retained.
    public static Cue[] Aftershock(string id,float radius,float now){
        string grade=id switch {Daemon=>"cerulean",Chaos=>"carmine",End=>"violet",_=>"amber"};
        float size=Math.Clamp(2.8f+MathF.Sqrt(MathF.Abs(radius))*1.15f,3.3f,14.2f);
        float az=(now*137.508f)%360f;
        bool fork=id==Chaos||id==Daemon;
        return new[]{
            new Cue("ground",fork?Surface.Lightning:Surface.Trace,0,.59f,size*1.35f,phase:az,power:3.72f,grade:grade),
            new Cue("halo",Surface.Wave,.037f,.91f,size,phase:az+73,power:1.67f,grade:grade),
            new Cue(fork?"vortex":"embers",fork?Surface.Aperture:Surface.Fireball,.065f,.83f,size*.45f,phase:az+143,power:1.56f,grade:grade)
        };
    }
    public static Cue[] Make(string id){
        float t=Impact(id);if(t<=0)return Array.Empty<Cue>();
        bool sun=id==End,storm=id==Chaos||id==Daemon;
        float size=sun?1.16f:storm?.64f:1f;
        var a=new List<Cue>();
        void Part(string k,Surface shape,float at,float dur,float scale,float power=1,float phase=0,string grade=null){
            a.Add(new Cue(k,shape,at,dur,scale*size,0,0,phase,power,grade));
        }
        void Base(string k,float at,float life,float scale,float x=0,float z=0){
            // Never multiply a full prefab hierarchy by the number of satellite
            // strikes. Only the two focal effects of a large detonation need one.
            if(!storm&&x==0&&z==0&&(k=="beam"||k=="atomic")){
                a.Add(new Cue(k,Surface.Native,at,life,scale*size,x*size,z*size));
                return;
            }
            var grade=id==Daemon?"cerulean":id==Chaos?"carmine":sun?"violet":"amber";
            float az=(MathF.Atan2(z,x)*57.29578f+360+at*27.3f)%360;
            (string tex,Surface shape,float width,float power,float limit)=k switch {
                "beam"=>("core",Surface.Shaft,x==0&&z==0?1.73f:.96f,2.78f,1.55f),
                "smite"=>("ground",Surface.Lightning,13.64f,4.11f,.68f),
                "lock"=>("halo",Surface.Wave,6.71f,1.44f,3.28f),
                "shock"=>("glint",Surface.Wave,9.22f,1.83f,1.66f),
                "dust"=>("ground",Surface.Trace,9.18f,1.74f,1.61f),
                "debris"=>("embers",Surface.Crown,4.33f,2.18f,1.95f),
                "fire"=>("fireball",Surface.Fireball,4.09f,1.81f,1.74f),
                "magma"=>("embers",Surface.Fireball,5.35f,1.69f,1.93f),
                "cloudfront"=>("glow",Surface.Shock,13.53f,1.17f,2.13f),
                "ash"=>("embers",Surface.Billow,5.76f,.61f,6.6f),
                "atomic"=>("fireball",Surface.Crown,6.98f,2.6f,2.27f),
                "lightning"=>("ground",Surface.Lightning,10.36f,4.24f,1.04f),
                _=>throw new InvalidDataException("Unknown stage layer "+k)
            };
            a.Add(new Cue(tex,shape,at,Math.Min(life,limit),width*scale*size,x*size,z*size,az,power,grade));

        }
        // First warn the player, then bring the field in over the last three seconds.
        Part("sight",Surface.Locator,0,t+.32f,storm?20:18,1.6f);
        Part("runes",Surface.Floor,0,t+.38f,storm?19:17,1.65f);
        Part("sign",Surface.Floor,.09f,t+.36f,storm?15:13,2.5f);
        Part("breach",Surface.Wake,Math.Max(0,t-4.8f),Math.Min(t,4.8f)+.26f,13f,1.9f);
        Part("glint",Surface.Eye,t-1.26f,1.79f,12,3.4f);
        if(sun){
            Base("lock",0,3.29f,1.22f);
            Base("lightning",3.03f,3.25f,2.12f);
            Part("burst",Surface.Floor,3.03f,2,11.21f,2.45f);
            // The native PortalFracture stands upright and is cut in half by the floor.
            // Give the opening its own horizontal lip and a contracting warp funnel.
            Part("vortex",Surface.Chasm,3.28f,8.88f,8.65f,1.86f,0,"violet");
            Part("breach",Surface.Chasm,3.47f,8.31f,6.7f,2.8f,40,"carmine");
            for(int j=0;j<3;j++)
                Part("ground",Surface.Stream,3.67f+j*.135f,8.38f,5.42f,2.47f,120*j,"violet");
            Part("glint",Surface.Eye,5.22f,6.75f,2.3f,2.46f,0,"amber");
            Base("smite",7.03f,2.56f,1.3f);
            Base("lightning",10.03f,2.35f,1.7f);
            Part("ground",Surface.Shock,12.03f,1.59f,60.34f,1.85f);
            Base("cloudfront",12.03f,3.2f,2.87f);
        }
        Part("glow",Surface.Floor,Math.Max(0,t-5),5,13f,4f);
        Base("lock",Math.Max(0,t-3),3.35f,2.35f);
        Part("warp",Surface.Wake,t-2.4f,2.8f,17,2.1f);
        Part("sheath",Surface.Shaft,t-.945f,1.5f,9.5f,1.45f);
        Part("sheath",Surface.Corona,t-.53f,.92f,1.55f,3.5f);
        Part("halo",Surface.Wave,t-.79f,1.2f,19,2.1f);
        for(int j=0;j<3;j++)Part("ground",Surface.Arc,t-.96f+.06f*j,1.14f,15,1.38f,120*j+24);
        Part("core",Surface.Shaft,t-.945f,1.5f,2.55f,4.25f);
        for(int j=0;j<3;j++)Part("ground",Surface.Filament,t-1.24f,2,11,3.6f,120*j);
        Base("beam",t-.18f,5.75f,2.65f);
        Base("shock",t,3.4f,3.15f);
        if(!storm)Base("atomic",t,7.8f,3.05f);
        else Base("lightning",t-.061f,3.6f,3.15f);
        Part("heat",Surface.Wake,t-.06f,2f,19f,2.55f);
        Part("hotring",Surface.Floor,t,2f,21,2.8f);
        Part("core",Surface.Shock,t,1.65f,43,2.8f);
        Part("comet",Surface.Wave,t,1.81f,48,1.93f);
        // The old sloped disc was opaque at the perimeter. Use a receding
        // transparent ripple that leaves the terrain and targets visible.
        Part("halo",Surface.Wave,t+.12f,2.87f,39,.89f,21,storm?(id==Daemon?"cerulean":"carmine"):"amber");
        Part("fireball",Surface.Fireball,t,2.53f,14.6f,2.7f);
        Part("embers",Surface.Fireball,t+.09f,2.16f,11.2f,2.41f,21);
        for(int j=0;j<9;j++)Part("ground",Surface.Trace,t+.079f+j*(storm?.059f:.016f),1.38f+.116f*(j%4),38f+6f*MathF.Sin(j*8),3.18f,137.5f*j);
        Part("burst",Surface.Floor,t+.11f,2,40,1.6f);
        Base("dust",t+(storm?.36f:.22f),3.1f,2.8f);
        Base("debris",t+(storm?.49f:.31f),2.9f,2.12f);
        // Exterminatus visual cadence, 4/6/8 rays. Bound the visible footprint instead of
        // instantiating one field per gameplay pulse. No strategy or hit proxy is invoked.
        int rings=sun?3:storm?1:2;
        for(int k=0;k<rings;k++){
            int n=4+2*k;float rad=13+13*k;
            for(int i=0;i<n;i++){
                float az=MathF.Tau*(i/(float)n+.074f*k)+.13f;
                float x=rad*MathF.Cos(az),z=rad*MathF.Sin(az);
                float at=t+(storm?.55f+.13f*i:.18f+.15f*k+i*.032f);
                Base("beam",at,4.6f,.8f,x,z);
                Base(storm?"smite":i%2==0?"fire":"magma",at+.24f,2.4f,1.38f,x,z);
            }
        }
        if(!storm){
            Part("neck",Surface.Neck,t+.21f,8.3f,31,.56f);
            Part("cap",Surface.Cap,t+.35f,10,24.6f,.56f);
            Part("cloud",Surface.Skirt,t+.35f,10,22.1f,.327f,28);
            Part("smoke",Surface.Billow,t+.31f,10.65f,26.7f,2.94f,75);
            Part("fireball",Surface.Curl,t+.32f,10.2f,26.2f,1.16f,38);
            Part("smoke",Surface.Column,t+.18f,10.62f,30,2.13f,114);
            Part("fireball",Surface.Column,t+.24f,10.3f,28.22f,.386f,176);
            Part("plume",Surface.Cap,t+.5f,10,24,.87f,101);
            Base("cloudfront",t+.71f,3.4f,3.32f);
            Base("ash",t+2.4f,9,2.28f);
            Base("ash",t+5.25f,9,2.91f,3,-2);
            Part("glow",Surface.Floor,t+3,9,21,1.2f);
        }else{
            bool daemonic=id==Daemon;
            string mark=daemonic?"cerulean":"carmine";
            Part(mark,Surface.Aperture,t+.34f,10.9f,31,2.2f);
            Part("runes",Surface.Floor,t+.52f,11.85f,24.25f,1.9f,35,mark);
            Part("vortex",Surface.Aperture,t+1.63f,9.6f,17.74f,1.51f,0,mark);
            Part("breach",Surface.Floor,t+2.22f,8.66f,19.28f,1.3f,64,mark);
            Part("smoke",Surface.Tempest,t+.62f,9.46f,23,1.05f,140);
            Part("vortex",Surface.Tempest,t+.45f,9.33f,26,daemonic?1.35f:1.47f,0,daemonic?null:"amber");
            Part(daemonic?"violet":"carmine",Surface.Tempest,t+1.32f,8.27f,29,1.78f,77);
            for(int i=0;i<4;i++){
                Part(i%2==0?"ground":mark,Surface.Stream,t+.67f+i*.16f,9.24f,17+i%2*3,2.56f,95*i,mark);
            }
            // One-second field ticks lead to an eleven-second decay. Match their pulse cadence.
            for(int i=1;i<=10;i++){
                float start=t+i,angle=i*137.508f;
                Part(i%2==1?"halo":"breach",Surface.Wave,start,1.41f,17f+i*.585f,1.48f,angle,mark);
                if(i<9){
                    Part("ground",Surface.Lightning,start-.064f,.63f,21+(i%3)*5,5.94f,angle,daemonic?"cerulean":"amber");
                    Part("ground",Surface.Lightning,start-.024f,.42f,16+(i%4)*4,2.53f,angle+145,mark);
                }
            }
            Part(daemonic?"cerulean":"carmine",Surface.Eye,10.6f,2.21f,12.9f,3.1f);
            Part("glint",Surface.Wave,12.03f,2.05f,81,2.68f);
            Part(daemonic?"vortex":"fireball",Surface.Fireball,12.03f,2.12f,16,2.51f);
            Part("sign",Surface.Floor,12.03f,7.12f,26,1.57f,0,mark);
            for(int i=0;i<5;i++)Part("halo",Surface.Wave,14.03f+1.05f*i,1.14f,29+i*4,1.42f,69*i,mark);
            Part("breach",Surface.Chasm,t+2.5f,7.5f,15.2f,2.43f,0,mark);
            Base("lightning",t+6.2f,3.2f,2.82f);
            Base("atomic",12.03f,5.2f,2.6f);
            Part("ground",Surface.Shock,12.03f,2.42f,70,2f);
            Base("cloudfront",12.21f,3.4f,2.5f);
        }
        a.Sort((x,y)=>x.Start.CompareTo(y.Start));
        return a.ToArray();
    }
}
