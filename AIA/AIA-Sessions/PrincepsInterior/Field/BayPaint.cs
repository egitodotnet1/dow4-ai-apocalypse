using System;
using System.Collections.Generic;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// One small light and wear atlas for each rigid interior section, in hull space.
// No new camera, light probes or shadow budget in the RTS scene.
public sealed class BayPaint
{
    public readonly Vector2[] UV;
    public readonly byte[] Pixels;
    public readonly int Width,Height;
    readonly record struct Tile(int Face,int Metal,int W,int H,int X,int Y);
    static float Fit(float v)=>Math.Clamp(v,0f,1f);
    static byte Byte(float v)=>(byte)Math.Clamp((int)(v+.5f),0,255);

    readonly List<Tile> tiles;
    readonly Furniture surface;
    int painted;
    public bool Finished=>painted==tiles.Count;
    public bool Advance(int pixels)
    {
        if(pixels<=0)throw new ArgumentException("Positive bake budget");
        while(painted<tiles.Count && pixels>0)
        {
            var tile=tiles[painted++];
            Write(surface,tile);
            pixels-=(tile.W+2)*(tile.H+2);
        }
        return Finished;
    }
    public BayPaint(Furniture item,bool all=true)
    {
        if(item.CabinSection<0 || item.Points.Count%4!=0)throw new ArgumentException("Expected a cabin section");
        surface=item;
        tiles=new List<Tile>(item.Points.Count/4);
        int area=0;
        for(int m=0;m<item.Triangles.Length;m++)
        {
            var index=item.Triangles[m];
            for(int p=0;p<index.Count;p+=6)
            {
                int i=index[p];
                var a=item.Points[i].Position;
                int Side(int j)=>Math.Clamp(2+(int)(Distance(a,item.Points[i+j].Position)*55),3,188);
                int w=Side(1),h=Side(3);
                tiles.Add(new(i,m,w,h,0,0));
                area+=(w+2)*(h+2);
            }
        }
        tiles.Sort((a,b)=>b.H!=a.H ? b.H.CompareTo(a.H):a.Face.CompareTo(b.Face));
        Width=area>153600?1024:512;
        int x=0,y=0,rise=0;
        for(int n=0;n<tiles.Count;n++)
        {
            var t=tiles[n];
            if(x+t.W+2>Width)
            {
                x=0;y+=rise;rise=0;
            }
            tiles[n]=t with{X=x+1,Y=y+1};
            rise=Math.Max(rise,t.H+2);
            x+=t.W+2;
        }
        int height=32;
        while(height<y+rise)height*=2;
        if(height>2048)throw new InvalidOperationException("Cabin atlas overflow");
        Height=height;
        Pixels=new byte[Width*Height*4];
        UV=new Vector2[item.Points.Count];
        if(all)Advance(int.MaxValue);
    }
    void Write(Furniture item,Tile t)
    {
        int i=t.Face;
        var a=item.Points[i].Position;
        var u=item.Points[i+1].Position-a;
        var v=item.Points[i+3].Position-a;
        var n=item.Points[i].Normal;
        var color=item.Palette[t.Metal];
        Vector2 Page(int x,int y)=>new((t.X+x+.5f)/Width,(t.Y+y+.5f)/Height);
        UV[i]=Page(0,0);
        UV[i+1]=Page(t.W-1,0);
        UV[i+2]=Page(t.W-1,t.H-1);
        UV[i+3]=Page(0,t.H-1);
        float invX=1f/(t.W-1),invY=1f/(t.H-1);
        uint rng=unchecked((uint)(i*13921+item.CabinSection*3697+331));
        float patina=.908f+.14f*((i*45979%66367)/66367f);
        for(int j=-1;j<=t.H;j++)
        {
            float r=Fit(j*invY);
            var row=a+v*r;
            for(int k=-1;k<=t.W;k++)
            {
                float s=Fit(k*invX);
                var p=row+u*s;
                int z=((t.Y+j)*Width+t.X+k)*4;
                int edge=Math.Min(Math.Min(k,j),Math.Min(t.H-1-j,t.W-1-k));
                rng=unchecked(1664525*rng+1013904223);
                float random=(rng>>16)/65536f;
                float grout=edge<=0?.74f:edge==1?1.065f:1f;
                float worn=edge==1 && random>.81f && t.Metal!=5?24:0;
                float grain=.927f+random*.145f;
                // The long cages light both benches. Fill from the centre aisle,
                // then occlude the return below the seats and at the floor seam.
                float dx=.848f-Math.Abs(p.X);
                float dy=1.825f-p.Y;
                float dz=Math.Clamp(MathF.Round(p.Z/1.018f),-2,2)*1.018f-p.Z;
                var ray=new Vector3(p.X<0?-dx:dx,dy,dz);
                float d2=ray.LengthSquared();
                float cosine=Fit(Dot(n,ray)/MathF.Sqrt(.02f+d2));
                float lamp=(.308f+.585f*cosine)/(.343f+d2*.92f);
                float wall=Fit(1.6f-Math.Abs(p.X))*Fit(2.79f-Math.Abs(p.Z));
                float occlusion=(.63f+.37f*Fit(p.Y*4+wall))*(.72f+.28f*Fit(wall*3));
                float door=Fit((Math.Abs(p.Z)-1.88f)*2.1f);
                float rim=Fit((Math.Abs(p.X)-1.32f)*6f)*Fit(1.5f-Math.Abs(p.Y-1.34f)*5.35f);
                float warmth=door*(p.Z<0?.225f:.095f)+.025f;
                float filler=.67f+Math.Clamp(n.Y*.18f,-.08f,.18f)+.22f*wall;
                float light=patina*grain*grout*occlusion;
                float red=light*(filler+lamp*.93f+warmth+rim*.42f);
                float green=light*(filler+lamp*1.09f+rim*.51f);
                float blue=light*(filler+lamp*1.075f-warmth*.63f+rim*.54f);
                if(t.Metal==4)
                {
                    red=green=blue=.79f+.225f*Fit(5*Fit(Math.Min(s,1-s)));
                    worn=0;
                }
                Pixels[z]=Byte(color.R*red+worn);
                Pixels[z+1]=Byte(color.G*green+worn);
                Pixels[z+2]=Byte(color.B*blue+worn*.92f);
                Pixels[z+3]=255;
            }
        }
    }
}
