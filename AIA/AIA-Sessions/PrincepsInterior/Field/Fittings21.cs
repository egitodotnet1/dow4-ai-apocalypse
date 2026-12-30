using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Art island boundaries measured in Origin 2.1. Split by whole triangles,
// retaining seam vertices, all tangents, all UVs and original material slots.
public enum Hardware { Frame, Magazine, Action, Butt, Hilt }
public static class Fittings21
{
    public static Hardware Slot(string panel,int n)=>panel switch
    {
        "Rifle" when n<232=>Hardware.Butt,
        "Rifle" when n<280=>Hardware.Action,
        "Rifle" when n>=570 && n<694=>Hardware.Magazine,
        "Pistol" when n>=889 && n<1305=>Hardware.Magazine,
        "Pistol" when (n>=2002 && n<2366) || n>=2470 || (n>=549 && n<628)=>Hardware.Action,
        "LegRig" when n>=13749 && n<15620=>Hardware.Hilt,
        _=>Hardware.Frame
    };

    public static int[] Faces(OriginArt.Panel p,Hardware part)
    {
        var list=new System.Collections.Generic.List<int>();
        for(int k=0;k<p.Tri.Length;k+=3)
        {
            var h=Slot(p.Name,p.Tri[k]);
            if(h!=Slot(p.Name,p.Tri[k+1]) || h!=Slot(p.Name,p.Tri[k+2]))
                throw new InvalidOperationException("A triangle crosses the mechanism");
            if(h!=part)continue;
            list.Add(p.Tri[k]);list.Add(p.Tri[k+1]);list.Add(p.Tri[k+2]);
        }
        return list.ToArray();
    }
    public static readonly Link Hilt=DrawHilt();
    static Link DrawHilt()
    {
        Vector3 pommel=new(.2920f,.6435f,-.052f),guard=new(.3045f,.4655f,-.0605f);
        var z=Normalize(guard-pommel);
        var x=Normalize(Cross(UnitZ,z));
        var y=Cross(z,x);
        var frame=Matrix4x4.Transpose(new Matrix4x4(
            x.X,x.Y,x.Z,0, y.X,y.Y,y.Z,0, z.X,z.Y,z.Z,0, 0,0,0,1));
        return Link.Place(Lerp(pommel,guard,.578f),Zero,Quaternion.CreateFromRotationMatrix(frame));
    }
    public static Link Motion(Runner r,Hardware part)=>part switch
    {
        Hardware.Magazine=>r.Mechanism.Box,
        Hardware.Action=>new(-UnitZ*r.Mechanism.Travel*(r.Gun==Weapon.Pistol?.043f:.054f),Quaternion.Identity),
        Hardware.Butt=>new(UnitZ*r.Collapse,Quaternion.Identity),
        Hardware.Hilt=>Hilt,
        _=>Link.Neutral
    };
}
