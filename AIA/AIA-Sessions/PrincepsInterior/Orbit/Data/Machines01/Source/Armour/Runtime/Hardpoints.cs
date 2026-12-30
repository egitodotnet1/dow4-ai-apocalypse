using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

internal enum Joint : byte
{
    Hull, Turret, Gun, Siege, LeftBolter, RightBolter, LeftLaser, RightLaser, FrontBolter,
    Segment2, Segment3, Segment4, Coax, Plough, Stack1, Stack2, Stack3, Stack4
}

// Pose of a rest-space point relative to the track datum. Visual and physical
// mounts share this transform. Compose child before parent in the local frame.
internal readonly record struct JointPose(Quaternion Turn,Vector3 Offset)
{
    internal static JointPose Rest => new(Quaternion.Identity,Zero);
    internal Vector3 Point(Vector3 p) => Transform(p,Turn)+Offset;
    internal Vector3 Axis => Transform(UnitZ,Turn);

    internal JointPose Move(Vector3 pivot,float yaw,float pitch=0,float back=0)
    {
        Quaternion q=Quaternion.CreateFromYawPitchRoll(yaw,-pitch,0);
        return new(Turn*q,Point(pivot-Transform(pivot+UnitZ*back,q)));
    }
}

internal static class Hardpoints
{
    // Subtract the measured tread contact centroid from AIA pack coordinates.
    internal static readonly Vector3 Base = new(-1.018718f,0,1.439664f);
    internal static readonly Vector3 Ring = new Vector3(0,3.7781167f,.07228f)-Base;
    internal static readonly Vector3 Hinge = new Vector3(-.3617428f,5.4434067f,2.423f)-Base;
    internal static readonly Vector3 Barrel = new Vector3(-.3617428f,5.4434067f,10.6899262f)-Base;
    internal static readonly Vector3 Auto = new Vector3(.6709369f,5.3104282f,6.1520111f)-Base;
    internal static readonly Vector3 Mortar = new Vector3(-2.2903841f,3.3994523f,9.4682437f)-Base;
    internal static readonly Vector3 Breach = Mortar-UnitZ*.916f;

    // Gladius Kill Bursta bind matrices, 0.11 m per source unit. The side guns
    // point outwards in their bind pose. Rotate them by the measured toe angle.
    internal static readonly Vector3 KBase = new(.083488f,0,.246849f);
    internal static readonly Vector3 KJoint = new Vector3(.083421f,3.96648f,4.405619f)-KBase;
    internal static readonly Vector3 KBarrel = new Vector3(.083421f,3.96648f,10.179029f)-KBase;
    internal static readonly Vector3 KLeft = new Vector3(-2.88431f,7.353306f,.086168f)-KBase;
    internal static readonly Vector3 KRight = new Vector3(2.889965f,7.548733f,-1.609037f)-KBase;
    internal static readonly Vector3 KPort = new Vector3(-4.556828f,7.353306f,1.634252f)-KBase;
    internal static readonly Vector3 KStarboard = new Vector3(4.484435f,7.548733f,.019319f)-KBase;
    internal static readonly float PortRest = Yaw(KPort-KLeft);
    internal static readonly float StarboardRest = Yaw(KStarboard-KRight);

    internal static JointPose Guard(Joint id,Tank t)
    {
        JointPose root=JointPose.Rest;
        float yaw=t.Turret;
        JointPose ring=root.Move(Ring,yaw);
        return id switch
        {
            Joint.Turret => ring,
            Joint.Gun => ring.Move(Hinge,0,t.Elevation,.699547f*t.MainKick),
            Joint.Coax => ring.Move(Hinge,0,t.Elevation,.048528f*t.LightKick),
            Joint.Siege => root.Move(Breach,t.FixedYaw,t.FixedPitch,.26157f*t.HullKick),
            Joint.LeftBolter => root.Move(new Vector3(-6.2129574f,2.5228748f,1.1275069f)-Base,
                t.PortYaw+PI*.5f),
            Joint.RightBolter => root.Move(new Vector3(4.1675182f,2.5210607f,1.1275119f)-Base,
                t.StarboardYaw-PI*.5f),
            Joint.LeftLaser => root.Move(new Vector3(-6.1053633f,4.3601203f,.676029f)-Base,
                t.PortLaser),
            Joint.RightLaser => root.Move(new Vector3(4.0488709f,4.3583469f,.6760338f)-Base,
                t.StarboardLaser),
            Joint.FrontBolter => root.Move(new Vector3(.207747f,4.0680269f,4.6707666f)-Base,
                t.ForeYaw),
            _ => root
        };
    }

    internal static JointPose Ork(Joint id,Tank t)
    {
        JointPose root=JointPose.Rest;
        if (id==Joint.LeftBolter || id==Joint.RightBolter)
        {
            bool port=id==Joint.LeftBolter;
            float home=port ? PortRest : StarboardRest;
            Vector3 pivot=port ? KLeft : KRight;
            float yaw=port ? t.PortYaw : t.StarboardYaw;
            return root.Move(pivot,yaw,t.Elevation,.098f*t.LightKick).Move(pivot,-home);
        }
        float length=id switch { Joint.Gun=>.28f,Joint.Segment2=>.67f,Joint.Segment3=>.99f,Joint.Segment4=>1.32f,_=>0 };
        return length>0 ? root.Move(KJoint,t.FixedYaw,t.FixedPitch,length*t.MainKick) : root;
    }

    internal static (Vector3 point,Vector3 axis,int index) Solution(Tank t)
    {
        if (t.IsOrk)
        {
            if (t.Weapon==4)
            {
                bool port=t.FiringPort;
                var g=Ork(port ? Joint.LeftBolter : Joint.RightBolter,t);
                return (g.Point(port ? KPort : KStarboard),
                    Transform(Forward(port ? PortRest : StarboardRest),g.Turn),port ? 3 : 5);
            }
            var k=Ork(Joint.Segment4,t);
            return (k.Point(KBarrel),k.Axis,0);
        }
        Joint id=t.Weapon switch { 3=>Joint.Siege, 4=>Joint.Coax, _=>Joint.Gun };
        Vector3 tip=t.Weapon switch { 3=>Mortar, 4=>Auto, _=>Barrel };
        var pose=Guard(id,t);
        return (pose.Point(tip),pose.Axis,t.Weapon switch { 3=>1,4=>7,_=>0 });
    }
}
