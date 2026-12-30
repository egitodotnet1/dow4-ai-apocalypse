using System;
using System.IO;
using System.Numerics;
using static System.MathF;

namespace Princeps.Transit;

// All 129 private textures stay in their original positions. The unused
// bottom strip holds four small profiles for the fitted conductor and air.
internal sealed class RailSheet
{
    internal const int Strip=ImpactAtlas.Frames,Fog=Strip+8,Air=Fog+8,Fire=Air+8,Count=Fire+8;
    internal readonly Vector4[] UV=new Vector4[Count];
    const int Size=ImpactAtlas.Size;

    internal RailSheet(Stream data,Span<byte> pixels)
    {
        var source=new ImpactAtlas(data,pixels);
        if(FlashCover.Prepare(source,pixels)==0)throw new InvalidDataException("Missing discharge art");
        source.UV.CopyTo(UV,0);
        foreach(var tile in source.UV)
            if(tile.Z*Size>544&&tile.W*Size>968)throw new InvalidDataException("Rail light margin");
        for(int j=0;j<8;j++)
        {
            int x=544+60*j;
            Swatch(pixels,Strip,j,x,968,20,32);
            Swatch(pixels,Fog,j,x+20,968,40,32);
            Swatch(pixels,Air,j,x,1001,32,22);
            Swatch(pixels,Fire,j,x+32,1001,28,22);
        }
    }

    internal static int Tile(int start,float strength)
    {
        if(!(strength>.009f))return -1;
        return start+Math.Clamp((int)Round(8*Sqrt(strength))-1,0,7);
    }
    static byte Value(float x)=>(byte)Math.Clamp((int)Round(255*x),0,255);

    void Swatch(Span<byte> dst,int style,int j,int x,int y,int w,int h)
    {
        UV[style+j]=new Vector4(x+.52f,y+.52f,x+w-.52f,y+h-.52f)/Size;
        float exposure=(j+1)*(j+1)/64f;
        for(int v=0;v<h;v++)
        for(int u=0;u<w;u++)
        {
            float a=Abs(2f*u/(w-1)-1),b=Abs(2f*v/(h-1)-1);
            float d=a*a+b*b;
            float k=style switch
            {
                Strip=>Max(0,1- Pow(a,7))*Max(0,1-Pow(b,3))*(.76f+.24f*Cos(b*PI)),
                Air=>Max(0,1-b*b)*(.26f*Exp(-4*b*b)+.74f*Exp(-49*b*b)),
                _=>Max(0,1-d)*(.64f*Exp(-4*d)+.36f*Exp(-23*d))
            };
            int p=4*((y+v)*Size+x+u);
            var colour=style switch
            {
                Strip=>new Vector3(.17f+exposure*.48f,.97f,1f),
                Fog=>new Vector3(.19f+.41f*k,.77f+.21f*k,1f),
                Air=>new Vector3(.72f,.92f,1f),
                _=>new Vector3(1f,.55f+.415f*k,.18f+.66f*k)
            };
            dst[p]=Value(colour.X);
            dst[p+1]=Value(colour.Y);
            dst[p+2]=Value(colour.Z);
            dst[p+3]=Value(k*exposure);
        }
    }
}
