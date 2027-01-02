// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

// Only verified Fiend and Blue Horror libraries are eligible. A private copy
// keeps original authored keys available to donor inspection and other rigs.
internal static partial class ArmBank {
    readonly record struct Key(int Frame,float Value);
    readonly record struct Arc(int Joint,string Axis,float Forearm,Key[] Points);
    readonly record struct Borrow(int Joint,int Role,int Frame,Key[] Points);
    static float At(Key[] keys,int f){
        if(f<keys[0].Frame||f>keys[^1].Frame)return 0;
        for(int j=1;j<keys.Length;j++){
            var a=keys[j-1];var b=keys[j];
            if(f>b.Frame)continue;
            float t=(f-a.Frame)/(float)(b.Frame-a.Frame);
            return a.Value+(b.Value-a.Value)*(t*t*(3-2*t));
        }
        return keys[^1].Value;
    }
    static Quaternion Q(Quaternion a,Quaternion b)=>Quaternion.Normalize(a*b);
    static void Put(Span<Pose> pose,int j,Quaternion q){
        var old=pose[j];pose[j]=new Pose(old.P,q,old.S);
    }
    static void Turn(Span<Pose> pose,int[] parents,Arc arc,float degrees){
        int j=arc.Joint;
        Span<Quaternion> basis=stackalloc Quaternion[39];
        for(int i=0;i<=j+1;i++)
            basis[i]=i==0?pose[i].Q:Q(basis[parents[i]],pose[i].Q);
        var parent=basis[parents[j]];
        float angle=degrees*(MathF.PI/180f);
        if(arc.Axis=="twist"){
            // Swing the elbow around the shoulder-to-wrist line, then restore
            // the orientation of the wrist in model space.
            Vector3 ray=Vector3.Transform(pose[j+1].P,basis[j])+Vector3.Transform(pose[j+2].P,basis[j+1]);
            if(ray.LengthSquared()<.000001f)return;
            var turn=Quaternion.CreateFromAxisAngle(Vector3.Normalize(ray),angle);
            Put(pose,j,Q(Quaternion.Conjugate(parent),Q(turn,basis[j])));
            var hand=Q(basis[j+1],pose[j+2].Q);
            Put(pose,j+2,Q(Quaternion.Conjugate(Q(turn,basis[j+1])),hand));
            return;
        }
        var axis=arc.Axis[1] switch{'x'=>Vector3.UnitX,'y'=>Vector3.UnitY,_=>Vector3.UnitZ};
        if(arc.Axis[0]=='m')axis=Vector3.Transform(axis,Quaternion.Conjugate(parent));
        var before=pose[j].Q;
        Put(pose,j,Q(Quaternion.CreateFromAxisAngle(axis,angle),before));
        if(arc.Forearm==0)return;
        var elbow=Vector3.Transform(axis,Quaternion.Conjugate(before));
        Put(pose,j+1,Q(Quaternion.CreateFromAxisAngle(elbow,angle*arc.Forearm),pose[j+1].Q));
    }
    static Track Adapt(Library lib,int role,Arc[] arcs,Borrow[] actions){
        var input=lib.Tracks[role];
        if(arcs.Length==0&&actions.Length==0)return input;
        var data=(Pose[])input.Data.Clone();
        for(int j=0;j<input.Count;j++){
            var frame=data.AsSpan(j*39,39);
            foreach(var arc in arcs){
                var amount=At(arc.Points,j);
                if(amount!=0)Turn(frame,lib.Parent,arc,amount);
            }
            foreach(var action in actions){
                float weight=At(action.Points,j);
                if(weight<=0)continue;
                var source=lib.Tracks[action.Role].Data;
                for(int i=action.Joint;i<action.Joint+2;i++){
                    var a=frame[i];var b=source[39*action.Frame+i];
                    Put(frame,i,Quaternion.Normalize(Quaternion.Slerp(a.Q,b.Q,weight)));
                }
            }
        }
        return new Track(input.Id,input.Count,input.Fps,data);
    }
    internal static Track[] Fit(Library lib,Recipe model){
        bool blue=model.Key=="blue";
        if(!Ground.BlueRig(model)||!string.Equals(model.PoseDigest,blue?BlueHash:ShadowHash,StringComparison.OrdinalIgnoreCase)||
            lib.Parent.Length!=39||lib.Scaled||lib.Tracks[0]?.Count!=211||lib.Tracks[1]?.Count!=91||
            lib.Tracks[2]?.Count!=91||lib.Tracks[3]?.Count!=61)return lib.Tracks;
        if(lib.ArmTracks!=null)return lib.ArmModel==model.Key?lib.ArmTracks:lib.Tracks;
        var arcs=blue?Blue:Shadow;var borrow=blue?BlueSources:ShadowSources;
        var fitted=new Track[4];
        for(int i=0;i<4;i++)fitted[i]=Adapt(lib,i,arcs[i],borrow[i]);
        lib.ArmModel=model.Key;
        return lib.ArmTracks=fitted;
    }
}
