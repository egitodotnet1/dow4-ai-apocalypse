using System;
using System.Numerics;
using static System.MathF;

namespace Princeps.Transit;

// At load time only, carry the brightness of each additive donor into
// transparency too. Black has no coverage even if a shader falls back to
// constant emission. Divide linear colour by the same factor before sRGB
// storage. Original donor bytes, alpha plumes and all UVs remain untouched.
internal static class FlashCover
{
    static float Linear(float code)=>code<=.04045f?code/12.92f:Pow((code+.055f)/1.055f,2.4f);
    static float Encode(float v)=>v<=.0031308f?12.92f*v:1.055f*Pow(v,1/2.4f)-.055f;
    internal static int Prepare(ImpactAtlas atlas,Span<byte> pixels)
    {
        const int size=ImpactAtlas.Size;
        if(pixels.Length!=4*size*size)throw new ArgumentException("Flash coverage buffer");
        // At most 32,895 quotients are reachable because each component
        // is bounded by its pixel maximum. One temporary byte lookup.
        var lut=new byte[256*256];
        for(int peak=1;peak<256;++peak)
            for(int value=1;value<=peak;++value)
            {
                float v=Linear(value/255f)*(255f/peak);
                lut[(peak<<8)+value]=(byte)Math.Clamp((int)Round(Encode(v)*255f),0,255);
            }
        int converted=0;
        for(int i=0;i<ImpactAtlas.Frames;++i)
        {
            if(!StrikeDisplay.Additive(i))continue;
            Vector4 q=atlas.UV[i]*size;
            int first=(int)Floor(q.X),last=(int)Ceiling(q.Z);
            int bottom=(int)Floor(q.Y),top=(int)Ceiling(q.W);
            if(first<0||bottom<0||last>size||top>size||first>=last||bottom>=top)
                throw new ArgumentException("Flash bounds");
            for(int y=bottom;y<top;y++)
            {
                int end=4*(y*size+last);
                for(int p=4*(y*size+first);p<end;p+=4)
                {
                    int peak=Math.Max(pixels[p],Math.Max(pixels[p+1],pixels[p+2]));
                    int offset=peak<<8;
                    pixels[p]=lut[offset+pixels[p]];
                    pixels[p+1]=lut[offset+pixels[p+1]];
                    pixels[p+2]=lut[offset+pixels[p+2]];
                    pixels[p+3]=(byte)((pixels[p+3]*peak+127)/255);
                    converted++;
                }
            }
        }
        return converted;
    }
}
