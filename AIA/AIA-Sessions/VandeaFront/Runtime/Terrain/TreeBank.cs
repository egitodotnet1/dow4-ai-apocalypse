// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections.Generic;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
namespace NorthVandea;

// A read-only local bank, associated with one height field. Upload in page order
// and retain only the placements and triangle counts once the consumer returns.
internal sealed class TreeBank {
    internal const int Kinds=6, Pages=21, Trees=2096, Groups=3*Kinds, Parts=2*Groups;
    internal readonly record struct Page(int Size,bool Bark,byte[] Data);
    internal readonly record struct Surface(int Page,float[] Vertices,int[] Indices);
    internal readonly record struct Anchor(int Model,float X,float Y,float Z,float Yaw,float Width,float Height) {
        internal Vector4 Centre=>new(X,Y+.43f*Height,Z,1);
    }
    internal readonly Anchor[] Seed=new Anchor[Trees];
    internal readonly int[] Cost=new int[Groups],Copies=new int[Kinds];
    internal int GpuBytes,GeometryBytes;
    static void Need(bool ok,string why){
        if(!ok)throw new InvalidDataException("North Vandea woodland • "+why);
    }
    static byte[] Bytes(BinaryReader b,int count) {
        var block=b.ReadBytes(count);
        Need(block.Length==count,"truncated");
        return block;
    }
    static int Length(int size){
        int n=0;
        for(;size>0;size/=2)n+=Math.Max(size,4)*Math.Max(size,4);
        return n;
    }
    static float Number(BinaryReader b,float lo,float hi) {
        float n=b.ReadSingle();
        Need(n>=lo&&n<=hi,"invalid sample");
        return n;
    }
    TreeBank(){}
    internal static TreeBank Read(Stream input,string checksum,string terrain,
                              Action<int,Page> page,Action<int,Surface> mesh){
        Need(input.CanSeek&&input.Position==0&&input.Length is >=1024 and <=41943040,"stream bounds");
        using(var sha=SHA256.Create())
            Need(Convert.ToHexString(sha.ComputeHash(input)).Equals(checksum,StringComparison.OrdinalIgnoreCase),"file digest");
        input.Position=0;
        using var b=new BinaryReader(input,Encoding.ASCII,true);
        Need(Encoding.ASCII.GetString(Bytes(b,8))=="NVFIRS04","format");
        Need(b.ReadInt32()==Kinds&&b.ReadInt32()==Pages&&b.ReadInt32()==Parts&&b.ReadInt32()==Trees,"count");
        Need(Convert.ToHexString(Bytes(b,32)).Equals(terrain,StringComparison.OrdinalIgnoreCase),"terrain identity");
        var bank=new TreeBank();
        var bark=new bool[Pages];
        for(int i=0;i<Pages;i++){
            int w=b.ReadInt32(),h=b.ReadInt32(),mode=b.ReadInt32(),size=b.ReadInt32();
            Need(w is 256 or 1024&&w==h&&mode is 0 or 1&&size==Length(w),"BC7 page");
            bark[i]=mode!=0;
            bank.GpuBytes+=size;
            page(i,new Page(w,bark[i],Bytes(b,size)));
        }
        for(int i=0;i<Parts;i++){
            int part=b.ReadInt32(),sheet=b.ReadInt32(),n=b.ReadInt32(),faces=b.ReadInt32();
            Need(part==i&&(uint)sheet<Pages&&bark[sheet]==(i%6==0||i%6==2),"surface role");
            Need(n is >=3 and <=5800&&faces is >=1 and <=4400,"mesh count");
            var v=new float[n*8];
            var tri=new int[faces*3];
            for(int j=0;j<v.Length;j+=8){
                for(int t=0;t<6;t++)v[j+t]=Number(b,-1.32f,1.32f);
                v[j+6]=Number(b,-32,32); v[j+7]=Number(b,-32,32);
                var normal=new Vector3(v[j+3],v[j+4],v[j+5]);
                Need(MathF.Abs(normal.LengthSquared()-1)<.005f,"normal");
                float radius2=(v[j]*v[j]+v[j+2]*v[j+2])*1.09f*1.09f+(v[j+1]-.43f)*(v[j+1]-.43f);
                Need(radius2<=1.12f*1.12f,"culling sphere");
            }
            for(int j=0;j<tri.Length;j++){
                int t=b.ReadUInt16();
                Need(t<n,"index"); tri[j]=t;
            }
            bank.Cost[i/2]+=faces;
            bank.GeometryBytes+=n*32+faces*6;
            mesh(i,new Surface(sheet,v,tri));
        }
        for(int k=0;k<Groups;k+=3)
            Need(bank.Cost[k]>bank.Cost[k+1]&&bank.Cost[k+1]>bank.Cost[k+2]&&bank.Cost[k+2]<=24,"level costs");
        var places=new HashSet<(float,float)>();
        for(int j=0;j<Trees;j++){
            int model=b.ReadInt32();
            Need((uint)model<Kinds,"species");
            float x=Number(b,-1883,1883),y=Number(b,-120,250),z=Number(b,-1883,1883);
            float turn=Number(b,0,2*MathF.PI),width=Number(b,4,28),height=Number(b,9,24);
            Need(width<=1.09f*height&&places.Add((x,z)),"placement");
            bank.Seed[j]=new Anchor(model,x,y,z,turn,width,height);
            bank.Copies[model]++;
        }
        foreach(int n in bank.Copies)Need(n is >0 and <=1023,"instance count");
        Need(input.Position==input.Length,"trailing data");
        return bank;
    }
}
