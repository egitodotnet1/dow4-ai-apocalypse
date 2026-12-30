using System;
using System.Numerics;

namespace Princeps.Transit;

// Keeps the optical data, the air volume and the port readback on a single
// exposure. It neither owns the servo nor infers shots from a change of age.
internal sealed class RailProjection
{
    internal readonly RailBank Bank;
    internal readonly RailTone Tone=new();
    readonly RailField field=new();
    RailExposurePose last;
    int key,revision;
    bool lastLow;
    float power;
    internal bool Emitting{get;private set;}
    internal bool Plate{get;private set;}
    internal bool Moved{get;private set;}
    internal bool Repaint{get;private set;}
    internal int Evaluations{get;private set;}
    internal RailProjection(RailBank bank)=>Bank=bank;

    internal void Clear()
    {
        Bank.Clear();
        key=Evaluations=0;
        Moved=Repaint=Emitting=Plate=false;
        last=default;
    }
    internal bool Tick(in RailExposurePose pose,bool low)
    {
        if(!RailWindow.Valid(pose)||!Bank.Seek(pose.Age)){Clear();return false;}
        Evaluations=0;
        Repaint=Moved=false;
        if(Bank.SourceFrame<RailClock.Start)
        {
            Emitting=Plate=false;
            key=0;
            return true;
        }
        var w=RailWindow.Make(pose);
        if(!w.Visible)
        {
            Emitting=Plate=false;
            key=0;
            return true;
        }
        bool same=key==Bank.SourceFrame&&lastLow==low&&Plate==w.Plate;
        bool reuse=same && (Plate || pose==(last with{Age=pose.Age}));
        if(!reuse)
        {
            Plate=w.Plate;
            Emitting=Plate||field.Draw(Bank,w,low);
            if(!Plate)Evaluations=field.Cost;
            Moved=Emitting;
        }
        Repaint=Emitting&&(!reuse||revision!=Tone.Revision||power!=Bank.Strength);
        key=Bank.SourceFrame;
        power=Bank.Strength;revision=Tone.Revision;
        last=pose;lastLow=low;
        return true;
    }
    internal void Paint(Span<byte> destination)
    {
        if(!Emitting)throw new InvalidOperationException("Inactive emission");
        if(Plate)Tone.Plane(Bank.DischargePixels,destination,Bank.Strength);
        else Tone.Volume(field.Values,destination,Bank.Strength);
    }
    // Optional presentation only. Original Paint, Point, UV and Tick remain
    // the low cost path and use exactly the same data as before.
    internal bool Magnified=>Emitting&&!Plate&&RailLens.Useful(field.View);
    internal void PaintFine(Span<byte> destination)
    {
        if(!Magnified)throw new InvalidOperationException("No magnified exposure");
        RailLens.Paint(field.Values,destination,Tone,Bank.Strength);
    }
    internal Vector3 Point(int x,int y)
    {
        if(!Plate)return field.Vertex(x*2,y*2);
        float z=x==0?RailRay.Max.Z:RailRay.Min.Z;
        float h=y==0?RailRay.Min.Y:RailRay.Max.Y;
        return new Vector3(0,h,z)*RailRay.Scale;
    }
    internal static Vector2 UV(bool plate,int x,int y)
    {
        if(!plate)return new Vector2((x*2+.5f)/RailField.Width,(y*2+.5f)/RailField.Height);
        float z=x==0?RailRay.Max.Z:RailRay.Min.Z;
        float h=y==0?RailRay.Min.Y:RailRay.Max.Y;
        return new Vector2((272-z*RailRay.Pixels)/448f,(108-h*RailRay.Pixels)/216f);
    }
    internal static Quaternion Basis(in RailExposurePose pose)
    {
        Vector3 z=Vector3.Normalize(pose.Axis);
        Vector3 x=Vector3.Normalize(Vector3.Cross(pose.Up,z));
        Vector3 y=Vector3.Cross(z,x);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            x.X,x.Y,x.Z,0,y.X,y.Y,y.Z,0,z.X,z.Y,z.Z,0,0,0,0,1)));
    }
    internal static void RGB(ReadOnlySpan<byte> bytes,Span<byte> rgba)
    {
        if(bytes.Length*4!=rgba.Length*3||bytes.Length%3!=0)throw new ArgumentException("Aperture size");
        for(int i=0,j=0;i<bytes.Length;i+=3,j+=4)
        {
            rgba[j]=bytes[i];rgba[j+1]=bytes[i+1];rgba[j+2]=bytes[i+2];rgba[j+3]=255;
        }
    }
}
