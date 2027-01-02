// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

internal sealed partial class Serpent {
    // The two outboard spans share their joint pivot with the shoulder.
    // Carry the recorded turn through each membrane after the arm stops.
    struct SpanLag {
        Quaternion previous,lag;
        bool set;
        internal Quaternion Follow(Quaternion direct,float dt,float time){
            if(!set||dt<=0f||dt>.14f){
                previous=lag=direct;
                set=true;
                return direct;
            }
            // Integrate an input interpolated from the last sampled turn.
            float k=dt/time;
            float response=1f-MathF.Exp(-k);
            float lead=k<.005f?.5f+k/12f:1f/response-1f/k;
            var goal=Quaternion.Slerp(previous,direct,lead);
            lag=Quaternion.Normalize(Quaternion.Slerp(lag,goal,response));
            previous=direct;
            return lag;
        }
    }
    SpanLag rightWing,leftWing;
    static void TrailTip(Pose[] data,int joint,Quaternion chest,ref SpanLag lag,float dt,float delay,float weight){
        ref var tip=ref data[joint];
        var socket=Quaternion.Normalize(chest*data[joint-1].Q);
        var authored=Quaternion.Normalize(socket*tip.Q);
        var held=lag.Follow(authored,dt,delay);
        var chord=Quaternion.Dot(held,authored)<0f?held+authored:held-authored;
        if(chord.LengthSquared()<=1e-14f||weight<=0f)return;
        // Smoothly limit the delayed part to about five degrees on a fast cut.
        float amount=.79f*weight/MathF.Sqrt(1f+300f*chord.LengthSquared());
        var rotation=Quaternion.Slerp(authored,held,amount);
        tip=new Pose(tip.P,Quaternion.Normalize(Quaternion.Conjugate(socket)*rotation),tip.S);
    }
    void TrailWings(Pose[] data,float dt,float weight){
        if(weight<=.001f){
            leftWing=rightWing=default;
            return;
        }
        var chest=data[3].Q*data[4].Q;
        float mix=Smooth(weight)*(1f-Smooth(load));
        TrailTip(data,7,chest,ref rightWing,dt,.165f,mix);
        TrailTip(data,9,chest,ref leftWing,dt,.172f,mix);
    }
}
