// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Security.Cryptography;

namespace NorthVandea;

// This fixes only the sampling surface under the masonry. A tower is in
// metres in the atlas. The GPU copy advances row by row towards world +Z.
internal sealed class WallSurface {
    internal const string Token="aia.north-vandea.gunfloor";
    internal const string Bank="AIA.NorthVandea.Plinths";
    internal const float Pitch=1.8384361267089844f;
    internal const int N=TileSurface.Size;
    private const int C=N/2;
    readonly record struct Change(int Cell,float Height);
    internal readonly record struct Ramp(float X,float Z,int East,int South,float Y);
    private readonly Ramp[] stages=new Ramp[22];
    internal readonly float Head,End;
    internal readonly int Samples;
    private static void Need(bool pass,string why) {
        if(!pass)throw new InvalidDataException("Bastions • "+why);
    }
    internal static WallSurface Load(float[] pixels,float low,float span) {
        using var src=typeof(WallSurface).Assembly.GetManifestResourceStream(Bank);
        return new WallSurface(pixels,low,span,src);
    }
    internal WallSurface(float[] pixels,float low,float span,Stream input) {
        Need(Survey.Count==22&&input!=null&&input.CanRead&&input.CanSeek&&input.Position==0&&
             input.Length==LayerPin.Bytes&&input.Length<=200000,"header");
        Need(pixels?.Length==N*N&&float.IsFinite(low)&&float.IsFinite(span)&&span>0&&
             low<=0&&low+span>=64,"target");
        using(var sha=SHA256.Create()) {
            Need(Convert.ToHexString(sha.ComputeHash(input))==LayerPin.Hash,"resource");
        }
        input.Position=0;
        using var reader=new BinaryReader(input,System.Text.Encoding.UTF8,true);
        Need(System.Text.Encoding.ASCII.GetString(reader.ReadBytes(8))=="NVBASE02"&&
             Convert.ToHexString(reader.ReadBytes(32)).Equals(Survey.Geometry,StringComparison.OrdinalIgnoreCase)&&
             Convert.ToHexString(reader.ReadBytes(32)).Equals(Edition.Ground,StringComparison.OrdinalIgnoreCase),"map");
        Need(reader.ReadInt32()==N&&reader.ReadSingle()==Pitch&&reader.ReadInt32()==Survey.Count,"frame");
        Head=reader.ReadSingle();End=reader.ReadSingle();
        Need(Head>=20&&Head<21&&End>73&&End<74,"gallery");
        // Commit only after the final sample has been checked. An unrelated,
        // truncated or stale surface cannot leave a partially modified terrain.
        var patch=new Change[LayerPin.Count];
        int at=0;
        for(int i=1;i<=Survey.Count;i++){
            var (cx,cz,y)=Survey.Seat(i);
            int key=reader.ReadInt32(),dx=reader.ReadInt32(),dz=reader.ReadInt32(),count=reader.ReadInt32();
            Need(key==i&&Math.Abs(dx)<=1&&Math.Abs(dz)<=1&&dx*dx+dz*dz!=0&&count>10&&count<=1024&&
                 count<=patch.Length-at,"tower order");
            var stage=new Ramp((float)cx,(float)cz,dx,dz,(float)y);
            stages[i-1]=stage;
            int last=-1;
            for(int j=0;j<count;j++) {
                int cell=reader.ReadInt32();
                float before=reader.ReadSingle(),next=reader.ReadSingle();
                Need(cell>last&&cell<pixels.Length&&next>=48f&&next<=y&&next>=before-.001f,"cell");
                float x=(cell%N-C)*Pitch-stage.X,z=(C-cell/N)*Pitch-stage.Z;
                var current=low+2f*span*pixels[cell];
                Need(Math.Abs(current-before)<.001f,"terrain changed");
                bool near=x*x+z*z<=22f*22f;
                if(!near){
                    float inv=1f/MathF.Sqrt(dx*dx+dz*dz);
                    float u=(x*dx+z*dz)*inv,v=(z*dx-x*dz)*inv;
                    Need(u>14f&&u<=(y==64?80:35)&&Math.Abs(v)<=10.25f,"footprint");
                }
                last=cell;
                patch[at++]=new Change(cell,next);
            }
        }
        Need(at==patch.Length&&input.Position==input.Length,"trailing data");
        float gain=.5f/span;
        foreach(var item in patch)pixels[item.Cell]=(item.Height-low)*gain;
        Samples=at;
    }
    internal Ramp At(int key)=>stages[key-1];

    internal float DeckTop(float distance) {
        float Ease(float x)=>.25f*(Math.Max(0,x)+2*Math.Max(0,x-Pitch)+Math.Max(0,x-2*Pitch));
        float s=(Ease(distance-Head)-Ease(distance-End+2*Pitch))/(End-Head-2*Pitch);
        return 64f-16f*Math.Clamp(s,0f,1f);
    }
    // The callback takes Unity X, Z. It must sample actual synchronised terrain
    // after upload, not the original authoring mesh under the walls.
    internal int Inspect(Func<float,float,float> height,out float worst) {
        int ready=0;
        worst=0;
        if(height==null)return 0;
        for(int i=1;i<=stages.Length;i++){
            var deck=At(i);
            bool good=true;
            float top=0;
            void Probe(float x,float z,float y,float tolerance) {
                float h=height(deck.X+x,-deck.Z-z);
                float err=float.IsFinite(h)?Math.Abs(h-y):1e6f;
                good&=err<=tolerance;
                top=Math.Max(top,err);
            }
            Probe(0,0,deck.Y,.065f);
            for(int j=0;j<16;j++){
                float a=j*(MathF.PI/8);
                Probe(11.91f*MathF.Cos(a),11.91f*MathF.Sin(a),deck.Y,.075f);
            }
            float inv=1f/MathF.Sqrt(deck.East*deck.East+deck.South*deck.South);
            bool high=deck.Y==64f;
            for(int j=0;j<(high?11:4);j++){
                float u=high?(j==10?End:Head+(End-Head)*j*.1f):13f+5f*j;
                float v=high?(i==3||i==10?-1.56f:1.56f):0;
                Probe((u*deck.East-v*deck.South)*inv,(u*deck.South+v*deck.East)*inv,
                      high?DeckTop(u):deck.Y,.16f);
            }
            worst=Math.Max(worst,top);
            if(good)ready|=1<<(i-1);
        }
        return ready;
    }
}
