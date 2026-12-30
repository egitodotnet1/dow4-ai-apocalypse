using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Transit;

public sealed partial class MachineHull
{
    readonly record struct Disc(Vector3 Hub,Quaternion Turn,float Radius,float HalfHeight);
    readonly record struct Vane(int Rotor,Vector3 Centre,Vector3 Half,Quaternion Turn);

    void RotorParts(bool heavy,RotorMotion motion)
    {
        var blades=heavy ? WarkoptaBlades : DeffkoptaBlades;
        var discs=heavy ? WarkoptaDiscs : DeffkoptaDiscs;
        bool spinning=motion==null || motion.Spin>.012f;
        Span<Mechanism> turns=stackalloc Mechanism[4];
        for (int i=0;i<4;i++)
        {
            turns[i]=motion==null ? new(Zero,Quaternion.Identity) : motion.Pose(RotorMotion.First+i);
            var d=discs[i];
            // Always retain the physical hub. A bullet is never stopped by
            // empty air between blades, even at the highest rotor speed.
            Tube(Part.Rotor,d.Hub,d.Hub,d.Radius*.157f);
            if (!spinning) continue;
            const int rows=9;
            float h=d.Radius/rows;
            var side=Transform(UnitZ,d.Turn);
            for (int k=-4;k<=4;k++)
            {
                float along=2*k*h;
                float z=Max(0,Abs(along)-h);
                float w=Sqrt(Max(0,d.Radius*d.Radius-z*z));
                Block(Part.Rotor,d.Hub+side*along,new(w,d.HalfHeight+.055f,h),d.Turn,
                      0,Use.Walker|Use.Moving);
            }
        }
        foreach (var blade in blades)
        {
            var m=turns[blade.Rotor];
            Block(Part.Rotor,m.Apply(blade.Centre),blade.Half,m.Turn*blade.Turn,0,spinning ? Use.Shot : Use.All);
        }
    }
}
