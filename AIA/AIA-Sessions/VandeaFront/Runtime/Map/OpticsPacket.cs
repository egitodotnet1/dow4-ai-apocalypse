// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using F2=UnityEngine.Vector2;
using F3=UnityEngine.Vector3;
using F4=UnityEngine.Vector4;
using Skin=UnityEngine.BoneWeight;

namespace NorthVandea;

// No scene object or Unity call belongs on the read worker. Only move value type
// buffers after independently checking their layout on the presentation thread.
internal sealed class OpticsPacket {
    internal const int Vertices=438193,Source=1270405,Joints=41,Parts=13;
    internal const int Elements=771312*3,Last=25967*3;
    internal F3[] Vert,Normal,Shift,Turn;
    internal F2[] UV;
    internal F4[] Tangent;
    internal Skin[] Weight;
    internal int[] Face;
    [StructLayout(LayoutKind.Sequential)]
    struct Four {
        internal float w,x,y,z;
        internal int a,b,c,d;
    }
    internal static bool Fits(){
        static bool Fit<T>(T x,params float[] lanes)where T:unmanaged=>
            MemoryMarshal.Cast<T,float>(new T[]{x}.AsSpan()).SequenceEqual(lanes);
        if(!BitConverter.IsLittleEndian||!Fit(new F2(2,3),2,3)||
           !Fit(new F3(2,3,4),2,3,4)||!Fit(new F4(2,3,4,5),2,3,4,5))return false;
        var w=new Skin[]{new(){weight0=.4f,weight1=.3f,weight2=.2f,weight3=.1f,
            boneIndex0=17,boneIndex1=19,boneIndex2=21,boneIndex3=39}};
        var check=MemoryMarshal.Cast<Skin,Four>(w.AsSpan());
        if(MemoryMarshal.AsBytes(w.AsSpan()).Length!=32||check.Length!=1)return false;
        var t=check[0];
        return t.w==.4f&&t.x==.3f&&t.y==.2f&&t.z==.1f&&t.a==17&&t.b==19&&t.c==21&&t.d==39;
    }
    static void Check(bool ok,string message){
        if(!ok)throw new InvalidDataException(message);
    }
    static T[] Block<T>(Stream source,int count,IncrementalHash hash)where T:unmanaged{
        var a=new T[count];
        var dst=MemoryMarshal.AsBytes(a.AsSpan());
        while(!dst.IsEmpty){
            int n=source.Read(dst[..Math.Min(dst.Length,131072)]);
            Check(n>0,"short skin");
            hash.AppendData(dst[..n]);dst=dst[n..];
        }
        return a;
    }
    static void Vectors<T>(T[] data,float bound)where T:unmanaged{
        foreach(float v in MemoryMarshal.Cast<T,float>(data.AsSpan()))
            Check(Math.Abs(v)<=bound,"invalid vector");
    }
    internal static OpticsPacket Read(Stream stream){
        Check(stream.CanSeek&&stream.CanRead&&stream.Length==ConvoySheet.Bytes&&stream.Position==0,
            "skin length");
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var tag=Block<byte>(stream,8,hash);
        Check(Encoding.ASCII.GetString(tag)=="NVHEK001","skin tag");
        var h=Block<int>(stream,5+3*Parts,hash);
        Check(h[0]==Vertices&&h[1]==Elements&&h[2]==Parts&&h[3]==Joints&&h[4]==Source,"skin counts");
        for(int s=0;s<Parts;s++){
            int i=5+s*3;
            Check(h[i]==ConvoySheet.Lengths[s]&&h[i+1]==ConvoySheet.Original[s]*3&&
                  h[i+2]==ConvoySheet.Counts[s]*3,"skin page");
        }
        var o=new OpticsPacket{
            Vert=Block<F3>(stream,Vertices,hash),Normal=Block<F3>(stream,Vertices,hash),
            UV=Block<F2>(stream,Vertices,hash),Tangent=Block<F4>(stream,Vertices,hash)};
        var ids=Block<byte>(stream,Vertices*4,hash);
        var weights=Block<float>(stream,Vertices*4,hash);
        o.Shift=Block<F3>(stream,Vertices,hash);o.Turn=Block<F3>(stream,Vertices,hash);
        o.Face=Block<int>(stream,Elements,hash);
        Check(stream.Position==stream.Length&&
            Convert.ToHexString(hash.GetHashAndReset()).Equals(ConvoySheet.Digest,StringComparison.OrdinalIgnoreCase),
            "unrecognized lens");
        Vectors(o.Vert,100);Vectors(o.Normal,1.001f);Vectors(o.Tangent,1.001f);
        Vectors(o.UV,1.01f);Vectors(o.Shift,16);Vectors(o.Turn,2.01f);
        o.Weight=new Skin[Vertices];
        var packed=MemoryMarshal.Cast<Skin,Four>(o.Weight.AsSpan());
        Check(packed.Length==Vertices,"skin packing");
        for(int i=0;i<Vertices;i++){
            int at=i*4;
            float sum=0;
            for(int k=at;k<at+4;k++){
                Check(ids[k]<Joints&&weights[k]>=0&&weights[k]<=1,"skin weight");sum+=weights[k];
            }
            Check(Math.Abs(1-sum)<.0002f,"skin sum");
            packed[i]=new Four{w=weights[at],x=weights[at+1],y=weights[at+2],z=weights[at+3],
                a=ids[at],b=ids[at+1],c=ids[at+2],d=ids[at+3]};
        }
        int start=0,ix=0;
        for(int part=0;part<Parts;part++){
            int end=start+ConvoySheet.Lengths[part];
            int stop=ix+ConvoySheet.Counts[part]*3;
            for(;ix<stop;ix++)Check(o.Face[ix]>=start&&o.Face[ix]<end,"skin index");
            start=end;
        }
        Check(start==Vertices&&ix==Elements,"skin layout");
        return o;
    }
    internal static OpticsPacket Open(string path){
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.SequentialScan);
        return Read(stream);
    }
}

internal struct OpticalRange {
    // Nominal full standing height in render pixels. Take the original on the
    // first large frame and require a stable retreat before reducing again.
    float delay;
    internal bool Far{get;private set;}
    internal bool Select(float pixels,float seconds){
        if(!(pixels>0)||pixels>=460||!float.IsFinite(seconds)||seconds<0){
            Far=false;delay=0;
        }else if(!Far){
            if(pixels>375)delay=0;
            else if((delay+=Math.Min(.08f,seconds))>=.16f)Far=true;
        }
        return Far;
    }
}
