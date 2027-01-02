// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using static System.MathF;
namespace Demeisen.Chaos;
// Joined, independently closed lobes, each with a differently warped projection.
// Split the rising column, rolled rim and hot underside so they can advect at different speeds.
internal static class Vapor {
    static float Noise(int k)=>.5f+.5f*Sin((k+3)*17.3174f+Cos(3.7f*k)*12.5f);
    public static (Vector3[],Vector2[],int[],int,int) Build(Surface kind){
        bool stem=kind==Surface.Column,fire=kind==Surface.Curl;
        int count=stem?18:fire?15:23;
        const int n=32,rows=18;
        int stride=(n+1)*(rows+1);
        var v=new Vector3[stride*count];var uv=new Vector2[v.Length];var idx=new int[n*rows*6*count];int off=0;
        for(int k=0;k<count;k++){
            float a=Tau*k/(stem?4.7f:fire?15:15)+Noise(k)*.27f;
            var radial=new Vector3(Cos(a),0,Sin(a));
            var azimuth=new Vector3(-Sin(a),0,Cos(a));
            float w=.25f+.133f*Noise(k+4),distance=.6f+Noise(k)*.113f,level=-.028f+.18f*(Noise(k+9)-.5f),stretch=1;
            if(stem){
                float u=k/(count-1f);
                w=(.109f+.08f*Abs(2*u-1)+.064f*Noise(k+1))*(.83f+.69f*u);
                level=u*.84f+.08f;
                distance=(.029f+Noise(k+6)*.036f)*(1+.72f*u);
                stretch=1.23f;
            }else if(fire){
                w*=.76f;
                level-=.125f;distance*=.9f;
            }else if(k>=15){
                distance=k==22?0f:.33f;
                level=.165f+.095f*Noise(k+20);
                w*=1.21f;
            }
            var center=radial*distance+Vector3.UnitY*level;
            float phi=k*2.39996f;
            for(int row=0;row<=rows;row++){
                float h=(float)row/rows,latitude=PI*(h-.5f);
                float y=Sin(latitude),rr=Max(0,Cos(latitude));
                for(int col=0;col<=n;col++){
                    float theta=col==n?0:Tau*col/n;
                    float x=rr*Cos(theta),z=rr*Sin(theta);
                    float noise=.093f*Sin(7*x+4*z+phi)*Cos(5*y+phi)+.042f*Cos(x*11-y*8+z*4)+.037f*Sin(z*13-y*4+phi);
                    float r=w*(1+noise);
                    int j=k*stride+row*(n+1)+col;
                    v[j]=center+r*(radial*x*.97f+Vector3.UnitY*y*stretch+azimuth*z);
                    float tx=z*Cos(phi)+y*Sin(phi),ty=y*Cos(phi)-z*Sin(phi);
                    uv[j]=new Vector2(.51f+.40f*tx+.37f*noise,.49f+.392f*ty+.16f*noise);
                    if(col>=n||row>=rows)continue;
                    int b=j+n+1;
                    idx[off++]=j;idx[off++]=b;idx[off++]=j+1;
                    idx[off++]=j+1;idx[off++]=b;idx[off++]=b+1;
                }
            }
        }
        return (v,uv,idx,n,count*(rows+1)-1);
    }
}
