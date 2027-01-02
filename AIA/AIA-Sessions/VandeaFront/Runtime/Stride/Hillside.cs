// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// The server and the visible tiles use the same two triangles, indexed X then south.
using System;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using static System.MathF;
namespace NorthVandea;

internal sealed class Hillside {
    const int Count=561,Length=24+4*Count*Count;
    readonly float[] table;
    readonly float per;
    private Hillside(byte[] data){
        if(!BitConverter.IsLittleEndian||BitConverter.ToUInt32(data)!=0x47414941||
           BitConverter.ToInt32(data,4)!=Count||BitConverter.ToInt64(data,12)!=0||BitConverter.ToSingle(data,20)!=560f)
            throw new InvalidDataException("North Vandea grid");
        float step=2*BitConverter.ToSingle(data,8);
        if(!(step>7&&step<8))throw new InvalidDataException("North Vandea stride");
        per=1/step;
        table=MemoryMarshal.Cast<byte,float>(data.AsSpan(24)).ToArray();
    }
    internal static Hillside Load(string path,string sha){
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length!=Length)throw new InvalidDataException("Wrong grid length");
        var data=new byte[Length];
        for(int pos=0;pos<Length;){
            int n=stream.Read(data,pos,Length-pos);
            if(n<=0)throw new EndOfStreamException();
            pos+=n;
        }
        if(!string.Equals(Convert.ToHexString(SHA256.HashData(data)),sha,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unrecognised support");
        return new(data);
    }
    internal float Level(Vector2 point){
        float i=point.X*per+280f,j=point.Y*per+280f;
        if(!(i>=0&&j>=0&&i<560&&j<560))return float.NaN;
        int u=(int)i,v=(int)j;
        float x=i-u,z=j-v;
        int k=u*Count+v;
        float b=table[k+Count],c=table[k+1];
        if(x+z<=1){
            float a=table[k];
            return a+(b-a)*x+(c-a)*z;
        }
        float d=table[k+Count+1];
        return d+(b-d)*(1-z)+(c-d)*(1-x);
    }
}

internal readonly struct Footing {
    internal readonly Vector2 Origin,Right,Forward;
    internal readonly float Scale,Zero;
    readonly Hillside grid;
    internal Footing(Hillside field,Vector2 origin,Vector2 forward,float scale){
        grid=field;
        Scale=scale;
        Origin=origin;
        Zero=field.Level(origin);
        Forward=Vector2.Normalize(forward)*scale;
        Right=new Vector2(-Forward.Y,Forward.X);
    }
    internal float Floor(float x,float z)=>(grid.Level(Origin+Right*x+Forward*z)-Zero)/Scale;
    internal float Floor(Vector3 point)=>Floor(point.X,point.Z);
    internal float Normal(Vector3 ankle,float r,out Vector3 axis,out float deviation){
        float x=ankle.X,z=ankle.Z;
        float h=Floor(x,z),left=Floor(x-r,z),right=Floor(x+r,z),fore=Floor(x,z+r),aft=Floor(x,z-r);
        float dx=(right-left)*(.5f/r),dz=(fore-aft)*(.5f/r);
        deviation=Max(Abs(left+right-2*h),Abs(aft+fore-2*h))*.5f;
        axis=Vector3.Normalize(new Vector3(-dx,1,-dz));
        return Sqrt(dx*dx+dz*dz);
    }
}
