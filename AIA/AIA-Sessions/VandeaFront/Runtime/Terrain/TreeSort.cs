// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace NorthVandea;

internal readonly record struct TreeCamera(Vector4 X,Vector4 Y,Vector4 Z,Vector4 W,float Scale) {
    internal bool Planes(Span<Vector4> planes) {
        if(!float.IsFinite(Scale)||Scale<=0)return false;
        planes[0]=W+X;planes[1]=W-X;planes[2]=W+Y;planes[3]=W-Y;planes[4]=W+Z;planes[5]=W-Z;
        for(int i=0;i<6;i++){
            var p=planes[i];
            float size=MathF.Sqrt(p.X*p.X+p.Y*p.Y+p.Z*p.Z);
            if(!float.IsFinite(size)||!float.IsFinite(p.W)||size<1e-9f)return false;
            planes[i]=p/size;
        }
        return true;
    }
}

// Budget applies after camera culling. Admit the silhouettes first so even
// the highest overhead view keeps every tree. Spend remaining detail on trees
// with the largest projected height, independent of their source order.
internal sealed class TreeSort {
    internal const int Budget=272000;
    internal const float Near=.192f, Mid=.039f, Edge=1.28f;
    const int Depths=256,N=TreeBank.Trees;
    readonly TreeBank bank;
    readonly int[] first=new int[Depths],next=new int[N],request=new int[N],last=new int[N];
    internal readonly int[][] Index=new int[TreeBank.Groups][];
    internal readonly int[] Count=new int[TreeBank.Groups];
    internal int Faces,Seen,Reduced;
    internal TreeSort(TreeBank data){
        bank=data;
        for(int i=0;i<Index.Length;i++)Index[i]=new int[bank.Copies[i/3]];
        Forget();
    }
    internal void Forget()=>Array.Fill(last,-1);
    internal bool Update(in TreeCamera cam) {
        Faces=Seen=Reduced=0;
        Array.Clear(Count,0,Count.Length);Array.Fill(first,-1);
        Span<Vector4> planes=stackalloc Vector4[6];
        if(!cam.Planes(planes))return false;
        for(int i=N-1;i>=0;i--){
            ref readonly var t=ref bank.Seed[i];
            var p=t.Centre;
            float edge=-t.Height*Edge;
            bool inside=true;
            for(int q=0;q<6;q++)if(Vector4.Dot(p,planes[q])<edge){inside=false;break;}
            if(!inside){last[i]=-1;continue;}
            float height=t.Height*cam.Scale/MathF.Max(.02f,Vector4.Dot(cam.W,p));
            // Small dead band prevents chattering at a stationary zoom boundary.
            int old=last[i];
            float near=old==0?Near*.91f:Near;
            float mid=old==0||old==1?Mid*.91f:Mid;
            request[i]=height>=near?0:height>=mid?1:2;
            int bin=(int)MathF.Min(Depths-1,512*height);
            next[i]=first[bin];first[bin]=i;
            Faces+=bank.Cost[t.Model*3+2];Seen++;
        }
        for(int bin=Depths-1;bin>=0;bin--)
            for(int i=first[bin];i>=0;i=next[i]){
                int start=bank.Seed[i].Model*3,tier=request[i],far=bank.Cost[start+2];
                while(tier<2&&Faces+bank.Cost[start+tier]-far>Budget)tier++;
                if(tier>request[i])Reduced++;
                int group=start+tier;
                Index[group][Count[group]++]=i;
                Faces+=bank.Cost[group]-far;
                last[i]=tier;
            }
        return true;
    }
}
