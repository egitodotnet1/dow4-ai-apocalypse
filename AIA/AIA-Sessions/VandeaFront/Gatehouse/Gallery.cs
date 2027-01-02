// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Shared coordinates. Battle +Z is south. Unity and the terrain reader use -Z.
// Only layer zero can reach the handle. Both supports are sampled after native terrain sync.
using System;
namespace NorthVandea;
internal static class Gallery {
    internal const string Key="aia.north-vandea.plate."+Survey.Geometry;
    internal const float Up=48f, Depth=99.5f, Across=65.70f, BaseDepth=86.83f, BaseAcross=62.31f;
    internal const float Low=83.5f,High=115.30f,Front=50.90f,Back=83.25f;
    internal const int Half=6,N=2*Half+1,Cells=N*N;
    const float Pitch=2f;
    internal static (float X,float Z) Point(GateId id,float along,float toward){
        var aperture=Survey.Aperture(id).Blocker;
        float x=.5f*(aperture.Left+aperture.Right),z=.5f*(aperture.North+aperture.South);
        return id==GateId.West?(x+along,z-toward):(x+toward,z-along);
    }
    internal static bool Covers(GateId id,float x,float z){
        var (u,v)=Point(id,0,0);
        float a=id==GateId.West?x-u:v-z;
        float b=id==GateId.West?v-z:x-u;
        return a>=Low&&a<=High&&b>=Front&&b<=Back;
    }
    internal static float[] Read(Func<float,float,float> actual,out int mask,out float worst){
        // Write the complete, bounded table before publishing a single immutable reference.
        var table=new float[2*Cells];
        mask=0;worst=0;
        for(int k=0;k<2;k++){
            var (x,z)=Point((GateId)k,Depth,Across);
            bool good=true;
            for(int j=0;j<N;j++)for(int i=0;i<N;i++){
                int u=i-Half,v=j-Half;
                float y=actual(x+Pitch*u,-z-Pitch*v);
                table[Cells*k+j*N+i]=y;
                if(u*u+v*v>32)continue;
                float err=float.IsFinite(y)?Math.Abs(y-Up):999f;
                worst=Math.Max(worst,err);
                if(err>.24f)good=false;
            }
            if(good)mask|=1<<k;
        }
        return table;
    }
    internal static float Height(float[] table,GateId id,float x,float z){
        if(table==null||table.Length!=Cells*2||id is not (GateId.West or GateId.South))return float.NaN;
        var (cx,cz)=Point(id,Depth,Across);
        float u=(x-cx)/Pitch+Half,v=(z-cz)/Pitch+Half;
        if(!(u>=0&&v>=0&&u<N-1&&v<N-1))return float.NaN;
        int i=(int)u,j=(int)v,a=Cells*(int)id+j*N+i;
        u-=i;v-=j;
        return (table[a]*(1-u)+table[a+1]*u)*(1-v)+(table[a+N]*(1-u)+table[a+N+1]*u)*v;
    }
    internal static float Above(GateId id,float x,float z)=>
        Height(AppDomain.CurrentDomain.GetData(Key) as float[],id,x,z);
    internal static bool Supported(float h)=>float.IsFinite(h)&&Math.Abs(h-Up)<=.24f;
}
