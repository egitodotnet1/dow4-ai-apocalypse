// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Numerics;

namespace NorthVandea;

// North Vandea only. The continuous height field, physics and AI retain every sample.
// Duplicate a seam's indices in its neighbour so Unity can reject sectors independently.
internal sealed class SnowSector {
    internal const int Cuts=8, N=561, Cells=(N-1)/Cuts, Side=Cells+1, Count=Side*Side;
    internal readonly record struct Sample(Vector3 Vertex,Vector3 Normal,Vector2 UV,Vector4 Tangent);
    readonly float[] data;
    readonly float originX,originZ,metres,half,unit;
    internal readonly int[] Indices;
    internal readonly float Low,High;
    internal SnowSector(int side,float level,float unitToMetres,float x0,float z0,float[] values) {
        if(side!=N || values==null || values.Length!=N*N || level!=560f || unitToMetres!=3.67687225341796875f ||
           x0!=0 || z0!=0) throw new InvalidDataException("Wrong sector frame");
        float min=float.PositiveInfinity,max=float.NegativeInfinity;
        foreach(float v in values){
            if(!float.IsFinite(v)||v< -120f||v>400f)throw new InvalidDataException("Invalid surface height");
            min=Math.Min(min,v);max=Math.Max(max,v);
        }
        Low=min;High=max;
        data=values;originX=x0;originZ=z0;half=level;metres=unitToMetres;unit=2*half/(N-1);
        Indices=new int[6*Cells*Cells];
        int at=0;
        for(int x=0;x<Cells;x++)for(int z=0;z<Cells;z++){
            int a=x*Side+z, east=a+Side, south=a+1;
            Indices[at++]=a;Indices[at++]=east;Indices[at++]=south;
            Indices[at++]=east+1;Indices[at++]=south;Indices[at++]=east;
        }
    }
    internal Sample At(int x,int z) {
        if((uint)x>=N||(uint)z>=N)throw new ArgumentOutOfRangeException();
        int west=Math.Max(x-1,0),east=Math.Min(x+1,N-1);
        int north=Math.Max(z-1,0),south=Math.Min(z+1,N-1);
        float dx=(data[east*N+z]-data[west*N+z])/((east-west)*unit*metres);
        float dz=(data[x*N+south]-data[x*N+north])/((south-north)*unit*metres);
        // A symmetric difference at a sharp saddle can point through one of
        // the six incident faces. Retain the aspect, reducing tilt only as
        // much as required to keep the frame above every supporting face.
        float step=unit*metres;
        int p=x*N+z;
        float y=data[p],lower=0;
        if(x<N-1&&z<N-1)
            lower=MathF.Min(lower,dx*(data[p+N]-y)+dz*(data[p+1]-y));
        if(x>0&&z>0)
            lower=MathF.Min(lower,dx*(y-data[p-N])+dz*(y-data[p-1]));
        if(x>0&&z<N-1){
            float across=data[p-N+1];
            lower=MathF.Min(lower,dx*(y-data[p-N])+dz*(across-data[p-N]));
            lower=MathF.Min(lower,dx*(data[p+1]-across)+dz*(data[p+1]-y));
        }
        if(x<N-1&&z>0){
            float across=data[p+N-1];
            lower=MathF.Min(lower,dx*(across-data[p-1])+dz*(y-data[p-1]));
            lower=MathF.Min(lower,dx*(data[p+N]-y)+dz*(data[p+N]-across));
        }
        if(lower<-.78f*step){
            float factor=-.78f*step/lower;
            dx*=factor;dz*=factor;
        }
        // Unity world Z is negative config Y. Texture V increases with world Z.
        var normal=Vector3.Normalize(new Vector3(-dx,1,dz));
        var tangent=Vector3.Normalize(new Vector3(1,dx,0));
        float u=x*unit-half,v=z*unit-half;
        return new Sample(new Vector3(originX+u*metres,data[x*N+z],-(originZ+v*metres)),
                          normal,new Vector2((u+512)/1024,(512-v)/1024),new Vector4(tangent,-1f));
    }
    // The consumer reuses one buffer for all 64 sectors.
    internal void Fill(int east,int south,Sample[] output) {
        if((uint)east>=Cuts||(uint)south>=Cuts||output==null||output.Length!=Count)
            throw new ArgumentException("Sector bounds");
        int index=0;
        for(int x=0;x<Side;x++)for(int z=0;z<Side;z++)
            output[index++]=At(east*Cells+x,south*Cells+z);
    }
}
