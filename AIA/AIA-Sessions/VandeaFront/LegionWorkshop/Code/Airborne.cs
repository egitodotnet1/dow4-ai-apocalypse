// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

// One flight cycle for hovering and travel. Fire articulates the neck, jaw,
// pipe and tongue on top of that same beat. No target, damage or root changes.
internal sealed class Airborne {
    float yaw,bank,lead,drag;
    internal static Airborne Match(Recipe d,Library lib){
        if(d.Key!="drake")return null;
        var rest=lib.Tracks[0];var glide=lib.Tracks[1];var shot=lib.Tracks[2];
        if(d.Bones!=193||lib.Parent.Length!=193||rest==null||glide==null||shot==null||
            rest.Count!=129||glide.Count!=129||rest.Fps!=30||glide.Fps!=30||shot.Count!=61||
            lib.Parent[6]!=5||lib.Parent[14]!=13||lib.Parent[79]!=2)return null;
        return new Airborne();
    }
    internal static void Breathe(Pose[] actor,Pose[] fire,float t){
        for(int i=6;i<=24;i++)actor[i]=Pose.Mix(actor[i],fire[i],t);
    }
    static float Catch(float current,float goal,float dt,float rate,float cap){
        float shift=(goal-current)*(1-MathF.Exp(-rate*dt));
        return current+Math.Clamp(shift,-dt*cap,dt*cap);
    }
    static void Turn(ref Pose p,Quaternion parent,Vector3 axis,float rad){
        var a=Quaternion.CreateFromAxisAngle(Vector3.Transform(axis,Quaternion.Conjugate(parent)),rad);
        p=new Pose(p.P,Quaternion.Normalize(a*p.Q),p.S);
    }
    internal void Follow(Pose[] p,float dt,float travelled,float arc,float fire){
        if(!(dt>0&&float.IsFinite(dt)))return;
        float rate=float.IsFinite(arc)&&MathF.Abs(arc)<1.20f?Math.Clamp(arc/dt,-1.65f,1.65f):0;
        float speed=float.IsFinite(travelled)?Math.Clamp(MathF.Abs(travelled)/dt*.36f,0,1):0;
        yaw=Catch(yaw,rate,dt,10.5f,9);
        bank=Catch(bank,-yaw*(.056f+.235f*speed),dt,6.4f,.94f);
        lead=Catch(lead,.21f*yaw*(1-.89f*fire),dt,10f,1.06f);
        drag=Catch(drag,-.224f*yaw,dt,5.8f,.96f);
        var parent=Quaternion.Normalize(p[0].Q*p[1].Q);
        Turn(ref p[2],parent,Vector3.UnitZ,bank);
        var core=Quaternion.Normalize(parent*p[2].Q);
        var neck=Quaternion.Normalize(core*p[3].Q*p[4].Q*p[5].Q);
        for(int i=6;i<=13;i++){
            Turn(ref p[i],neck,Vector3.UnitY,lead*.125f);
            neck=Quaternion.Normalize(neck*p[i].Q);
        }
        for(int i=79;i<=89;i++){
            Turn(ref p[i],core,Vector3.UnitY,drag*(1+(i-79)*.10f)/16.5f);
            core=Quaternion.Normalize(core*p[i].Q);
        }
    }
}
