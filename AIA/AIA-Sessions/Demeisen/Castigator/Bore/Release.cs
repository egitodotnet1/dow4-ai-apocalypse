// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using Demeisen.F30.Rig;
namespace Demeisen.F30.Bore;

// Inspection only. The world trajectory belongs to one discharge. The travelling part never
// receives an update from the returning sled, the muzzle glow follows the lip while it cools.
internal readonly record struct Flight(
    double Age,bool Flying,bool AtLip,bool Light,bool Air,bool Smoke,int Emission,
    double Metres,Vector3 Nose,Vector3 Lip,Vector3 Direction,float Glow);

internal sealed class Release
{
    internal const double Speed=16000;
    internal const double Length=.98595;
    internal const double ReferenceFlight=.469930365709806;
    internal const double Lit=.182,Cloud=.483,Fade=1.36;
    internal readonly Vector3 Origin,Direction,Up,Right;
    internal readonly double Time,Duration;
    double last=-1;
    int issued;
    internal int Shots=>issued;

    internal Release(Machine machine,double seconds=ReferenceFlight)
    {
        var clip=machine[CourseId.Advance];
        var cue=clip.Events[0];
        if(cue.Name!="fire"||cue.Anchor!=54||machine.Label(cue.Anchor)!="Muzzle.Rail.R"||
           !(seconds>Length/Speed&&seconds<=10))throw new ArgumentException("Unverified shot");
        Time=cue.Time;
        Duration=seconds;
        var poses=new Pose[machine.Joints];
        var world=new Pose[machine.Joints];
        machine.Sample(poses,Time);
        machine.World(poses,world);
        var start=world[cue.Anchor];
        Origin=start.Position;
        Direction=Vector3.Normalize(Vector3.Transform(Vector3.UnitZ,start.Rotation));
        Right=Vector3.Normalize(Vector3.Transform(Vector3.UnitX,start.Rotation));
        Up=Vector3.Normalize(Vector3.Cross(Direction,Right));
    }

    internal Flight Sample(double seconds,bool pulse,Vector3 mouth)
    {
        if(!(seconds>=0 && seconds>=last && double.IsFinite(seconds))||!float.IsFinite(mouth.LengthSquared()))
            throw new ArgumentException("Invalid shot observation");
        bool crossed=last<Time && seconds>=Time;
        if(crossed!=pulse)throw new InvalidOperationException("Duplicate, missing or early release");
        if(pulse)++issued;
        last=seconds;
        double age=seconds-Time;
        if(issued==0||seconds>=Time+Math.Max(Duration,Fade))
            return new Flight(age,false,false,false,false,false,issued,0,Origin,mouth,Direction,0);
        bool traveling=seconds<Time+Duration;
        double metres=traveling?Speed*age:Speed*Duration;
        // The air volume extends past this 182 ms bright phase. Preserve the same timed
        // envelope as the sealed studio. The later hull response has its own event.
        float hot=(float)Math.Exp(-27.6*age);
        return new Flight(age,traveling,seconds<Time+.047,seconds<Time+Lit,seconds<Time+Cloud,seconds>Time&&seconds<Time+Fade,issued,metres,
            Origin+Direction*(float)metres,mouth,Direction,hot);
    }
}
