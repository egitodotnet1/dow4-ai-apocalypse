// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Generated from fitted joint weights by sole.py. Output remains in model space.
using System;
using System.Numerics;
namespace Demeisen.Chaos;
internal static class CrewFloor {
    static float Dot(Vector4 v,float x,float y,float z)=>v.X*x+v.Y*y+v.Z*z+v.W;
    public static void Plant(Pose[] pose,int[] parent){
        if(pose.Length!=68||parent[0]>=0||parent[63]>=0)throw new InvalidOperationException("mortar root");
        Span<Vector4> y=stackalloc Vector4[62];
        for(int i=0;i<62;i++){
            if(i>2&&i<52)continue;
            int j=parent[i];
            Vector4 old=j<0?new Vector4(0,1,0,0):y[j];
            Vector3 axis=new Vector3(old.X,old.Y,old.Z);
            y[i]=new Vector4(Vector3.Transform(axis,Quaternion.Conjugate(pose[i].Q)),old.W+Vector3.Dot(axis,pose[i].P));
        }
        float low=10;
        low=MathF.Min(low,0.8313726f*Dot(y[56],-0.0214142f,0.055855f,0.0768908f)+0.1686275f*Dot(y[55],-0.2104769f,0.0438281f,0.0768909f));
        low=MathF.Min(low,1.0f*Dot(y[56],-0.1147254f,0.0182438f,0.0006341f));
        low=MathF.Min(low,1.0f*Dot(y[56],-0.0766856f,0.0433486f,0.0646092f));
        low=MathF.Min(low,0.9098039f*Dot(y[55],-0.1517524f,0.0785615f,0.0843142f)+0.0901961f*Dot(y[56],0.0460299f,0.0661635f,0.0843142f));
        low=MathF.Min(low,1.0f*Dot(y[56],-0.1017287f,0.0388048f,0.0095463f));
        low=MathF.Min(low,1.0f*Dot(y[61],0.0702144f,-0.0515002f,-0.056938f));
        low=MathF.Min(low,1.0f*Dot(y[61],0.1018539f,-0.0389952f,-0.0090826f));
        low=MathF.Min(low,0.9098039f*Dot(y[60],0.1524274f,-0.0781746f,-0.0837523f)+0.0901961f*Dot(y[61],-0.0452588f,-0.066057f,-0.0837529f));
        low=MathF.Min(low,1.0f*Dot(y[61],0.1177185f,-0.0198839f,-0.0022483f));
        if(low<.003f){
            var a=pose[0];
            pose[0]=new Pose(a.P+Vector3.UnitY*MathF.Min(.35f,.003f-low),a.Q,a.S);
        }
    }
}
