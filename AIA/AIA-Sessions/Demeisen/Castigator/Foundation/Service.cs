// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
using Demeisen.F30.Rig;
using static Demeisen.F30.Foundation.Hinge;

namespace Demeisen.F30.Foundation;

// Each of the two conduits retains its own rotary mount, total length and twenty rigid segments.
internal static class Service
{
    const int Count=20;

    internal static double Deflection(double length,double chord)
    {
        if(!(length>chord && chord>.01 && length<100))
            throw new ArithmeticException("Supply hose overextended");
        double lo=0,hi=Math.PI;
        for(int i=0;i<36;i++)
        {
            double angle=.5*(lo+hi);
            if(length*Math.Sin(angle)>chord*Count*Math.Sin(angle/Count))lo=angle;
            else hi=angle;
        }
        return (lo+hi)*.5;
    }

    internal static void Reach(Line hose,Pose pelvis,Pose shin,Span<Pose> local)
    {
        var a=Move(pelvis,hose.Seat);
        var b=Move(shin,hose.End);
        var d=Unit(b-a);
        var bend=Vector3.Transform(hose.Slack,pelvis.Rotation);
        var outwards=Unit(bend-d*Vector3.Dot(bend,d));
        var guide=Unit(Vector3.Cross(d,bend));
        var before=hose.Neutral;
        if(before.Length!=Count+1)throw new ArgumentException("Supply hose joint list");
        double angle=Deflection(hose.Length,Vector3.Distance(a,b));
        float step=hose.Length/Count;
        var start=a;
        for(int i=0;i<Count;i++)
        {
            double theta=angle*((2*i+1)/(double)Count-1);
            var span=step*((float)Math.Cos(theta)*d-(float)Math.Sin(theta)*outwards);
            var q=Carry(before[i+1]-before[i],span,hose.Direction,guide);
            local[hose.First+i]=Relative(pelvis,At(q,before[i],start));
            start+=span;
        }
        if(Vector3.Distance(start,b)>.00008f)throw new ArithmeticException("Detached hose end");
    }
}
