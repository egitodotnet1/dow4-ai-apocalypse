using System;
using System.Numerics;
using static System.MathF;

namespace Princeps.Field;

// An opaque, colour-shifting anti-reflection coating on the outside of the
// eyepiece. No second scene camera, no surface samples from the game world.
public static class Coating
{
    public const int Size=192;
    static float Lobe(float x,float y)=>Exp(-x*x-y*y);
    static byte Byte(float v)=>(byte)Math.Clamp((int)(v+.5f),0,255);
    public static byte[] Paint()
    {
        byte[] rgba=new byte[4*Size*Size];
        int next=0;
        for(int j=0;j<Size;j++)
        for(int i=0;i<Size;i++)
        {
            float x=(2*i+1f)/Size-1;
            float y=(2*j+1f)/Size-1;
            float u=x*.862f+y*.507f;
            float v=y*.862f-x*.507f;
            float r=Sqrt(x*x+y*y);
            float clear=Max(0,1-r);
            float sky=Lobe(1.24f*u,(v-.64f)*3);
            float arc=Lobe(u*1.9f,(r-.855f)*41)*Math.Clamp((v-.3f)*2,0,1);
            float warm=Lobe((u-.34f)*2.2f,(v+.66f)*4.75f);
            float shade=Lobe((x+.2f)*1.7f,(y+.28f)*1.6f);
            float thin=Lobe(u*3,(v-.533f+u*u*.31f)*76);
            float glint=Lobe((x+.41f)*52,(y-.58f)*54);
            float light=arc*133+glint*109+thin*28;
            rgba[next++]=Byte(14+clear*16+sky*31+warm*117+light);
            rgba[next++]=Byte(23+clear*30+sky*111+warm*38+light-shade*16);
            rgba[next++]=Byte(31+clear*39+sky*135+warm*31+light-shade*16);
            rgba[next++]=255;
        }
        return rgba;
    }
    public static bool Project(Furniture detail,out Vector2 middle,out float span)
    {
        middle=default;span=0;
        if(detail.Palette[4].Name!="Lens coating" || detail.Triangles[4].Count<60)return false;
        var lo=new Vector3(100);var hi=new Vector3(-100);
        foreach(int index in detail.Triangles[4])
        {
            var p=detail.Points[index].Position;
            lo=Vector3.Min(lo,p);hi=Vector3.Max(hi,p);
        }
        var size=hi-lo;
        if(!float.IsFinite(size.LengthSquared()) || size.X<.025f || size.X>.11f ||
           Abs(size.Y-size.X)>.008f || size.Z>.026f) return false;
        middle=new((lo.X+hi.X)*.5f,(lo.Y+hi.Y)*.5f);
        span=Max(size.X,size.Y)*1.015f;
        return true;
    }
}
