using System;
using System.Numerics;

namespace Princeps.Field;

// Tile across roughly 11 cm. A single linear field for small tool marks on private metalwork.
// Each quad uses the same physical scale, including tiny fasteners. Mips avoid far-view sparkle.
public static class Machining
{
    public const int Size=192;
    public static byte[] Grain()
    {
        const int n=Size;
        var bytes=new byte[n*n*4];
        var random=new Random(3017846);
        for(int y=0;y<n;y++)
        {
            int ridge=random.Next(-6,7);
            for(int x=0;x<n;x++)
            {
                int i=4*(y*n+x);
                int v=224+ridge+random.Next(-15,16);
                bytes[i]=bytes[i+1]=bytes[i+2]=(byte)v;bytes[i+3]=255;
            }
        }
        // Differing stroke lengths and directions keep the strokes clear of joins at tile edges.
        for(int j=0;j<212;j++)
        {
            int x=random.Next(n),y=random.Next(n),length=random.Next(3,j<29?64:23);
            float slope=(float)(random.NextDouble()-.5)*(j<24?1.22f:.19f);
            int tint=random.Next(6,26)*(j%2==0?-1:1);
            for(int k=0;k<length;k++)
            {
                int col=(x+k)%n,row=(int)MathF.Round(n+y+slope*k)%n;
                int i=4*(row*n+col);
                int mark=(int)(tint*MathF.Sin((k+.5f)*MathF.PI/length));
                byte v=(byte)Math.Clamp(bytes[i]+mark,125,255);
                bytes[i]=bytes[i+1]=bytes[i+2]=v;
            }
        }
        return bytes;
    }

    public static Vector2 UV(Vector3 pos,Vector3 normal)
    {
        var n=Vector3.Abs(normal);
        Vector2 plane=n.X>n.Y && n.X>=n.Z?new(pos.Z,pos.Y):n.Y>=n.Z?new(pos.Z,pos.X):new(pos.X,pos.Y);
        return plane*9.375f;
    }
}
