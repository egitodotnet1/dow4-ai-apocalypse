using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

public sealed partial class MachineHull
{
    // Hull fits are in metres relative to the tread contact midpoint. Both
    // sides retain their rounded shoe ends and a clear gap below the belly.
    void BanebladeBody()
    {
        Box(Part.Hull,-3.27f,.87f,-6.37f,3.3f,3.95f,6.46f,.26f);
        Box(Part.Hull,-3.24f,2.52f,-5.87f,3.23f,4.90f,2.85f,.34f);
        Box(Part.Hull,-2.8f,1.81f,-7.47f,2.8f,4.12f,-5.95f,.36f);
        Box(Part.Hull,-2.8f,2.54f,2.8f,2.69f,3.94f,6.98f,.25f);
        for (int side=-1;side<=1;side+=2)
        {
            Box(Part.Track,side*2.60f,0,-5.04f,side*4.97f,3.53f,5.46f,.55f);
            Box(Part.Track,side*2.6f,.61f,-6.96f,side*4.99f,3.68f,7.34f,.59f);
            Box(Part.Track,side*2.66f,1.54f,-7.71f,side*4.93f,3.64f,8.23f,.46f);
            Box(Part.Hull,side*3.75f,1.51f,-2.14f,side*6.20f,3.97f,1.57f,.30f);
            Box(Part.Engine,side*.63f,2.6f,-7.69f,side*2.49f,4.65f,-5.73f,.23f);
        }
    }

    void GuardGuns(Tank t)
    {
        var turret=t.Pose(Joint.Turret);
        Block(Part.Turret,turret.Point(new(.98f,5.58f,-1.74f)),new(2.39f,.86f,2.57f),turret.Turn,.44f);
        Block(Part.Turret,turret.Point(new(1.53f,6.42f,-2.11f)),new(1.24f,.77f,1.24f),turret.Turn,.49f);
        var main=t.Pose(Joint.Gun);
        Vector3 hinge=Hardpoints.Hinge;
        Block(Part.Gun,main.Point(hinge+new Vector3(.41f,.16f,.53f)),new(1.29f,.64f,.91f),main.Turn,.17f);
        Tube(Part.Gun,main.Point(hinge),main.Point(Hardpoints.Barrel-UnitZ*.44f),.409f);
        Tube(Part.Gun,main.Point(Hardpoints.Barrel-UnitZ*1.53f),
                      main.Point(Hardpoints.Barrel-UnitZ*.545f),.51f);
        var coax=t.Pose(Joint.Coax);
        Tube(Part.Gun,coax.Point(Hardpoints.Auto-UnitZ*2.49f),coax.Point(Hardpoints.Auto-UnitZ*.21f),.201f);
        var siege=t.Pose(Joint.Siege);
        Tube(Part.Gun,siege.Point(Hardpoints.Breach-UnitZ*.31f),siege.Point(Hardpoints.Mortar-UnitZ*.45f),.42f);
        var fore=t.Pose(Joint.FrontBolter);
        Tube(Part.Gun,fore.Point(new(1.26f,4.03f,3.18f)),fore.Point(new(1.26f,4.03f,5.01f)),.21f);
        for (int side=-1;side<=1;side+=2)
        {
            var bolter=t.Pose(side<0 ? Joint.LeftBolter : Joint.RightBolter);
            var laser=t.Pose(side<0 ? Joint.LeftLaser : Joint.RightLaser);
            Tube(Part.Gun,bolter.Point(new(side*5.63f,2.71f,-.31f)),bolter.Point(new(side*7.04f,2.71f,-.31f)),.25f);
            Block(Part.Turret,laser.Point(new(side*5.08f,4.23f,-.77f)),new(1.04f,.42f,1.02f),laser.Turn,.26f);
            Tube(Part.Gun,laser.Point(new(side*5.08f,4.36f,-.77f)),laser.Point(new(side*5.08f,4.36f,2.51f)),.175f);
        }
    }

    void BurstaBody()
    {
        Box(Part.Hull,-2.45f,.7f,-7.01f,2.45f,5.06f,5.26f,.51f);
        Box(Part.Hull,-3.88f,3.17f,-6.8f,3.88f,6.64f,3.43f,.54f);
        Box(Part.Hull,-3.64f,5.96f,-5.99f,3.64f,7.21f,2.1f,.32f);
        Box(Part.Hull,-1.92f,6.55f,-3.87f,1.98f,8.45f,.82f,.45f);
        Box(Part.Engine,-3.83f,1.86f,-8.32f,3.93f,5.16f,-5.91f,.39f);
        for (int side=-1;side<=1;side+=2)
        {
            Box(Part.Track,side*2.02f,0,-6.06f,side*4.19f,3.81f,6.01f,.61f);
            Box(Part.Track,side*2.09f,.67f,-7.61f,side*4.22f,3.89f,6.62f,.53f);
            // Concave blade. Leave the space between the front tips and the
            // bore open, including during full recoil.
            var q=Quaternion.CreateFromAxisAngle(UnitY,.39f*side);
            Block(Part.Plough,new(side*2.21f,1.40f,8.12f),new(2.53f,1.24f,.43f),q,.19f);
            Tube(Part.Plough,new(side*3.61f,2.21f,5.77f),new(side*3.61f,1.26f,8.01f),.33f);
        }
        Tube(Part.Engine,new(3.15f,3.6f,-6.4f),new(3.94f,8.8f,-6.4f),.39f);
        Tube(Part.Engine,new(-.54f,2.31f,-7.59f),new(-.54f,2.5f,-9.83f),.384f);
        Tube(Part.Engine,new(-.57f,5.82f,-7.38f),new(-.52f,8.51f,-7.58f),.42f);
        Tube(Part.Engine,new(-1.07f,6.84f,-6.64f),new(-1.07f,9.45f,-6.67f),.37f);
        Tube(Part.Engine,new(-1.64f,4.36f,-6.65f),new(-2.21f,8.51f,-6.89f),.44f);
    }

    void OrkGuns(Tank t)
    {
        var hinge=Hardpoints.KJoint;
        var gun=t.Pose(Joint.Gun);
        Block(Part.Gun,gun.Point(hinge+new Vector3(0,.27f,.8f)),new(1.67f,1.48f,1.63f),gun.Turn,.78f);
        var end=t.Pose(Joint.Segment4);
        Tube(Part.Gun,t.Pose(Joint.Segment2).Point(hinge+UnitZ*2.47f),
             t.Pose(Joint.Segment3).Point(hinge+UnitZ*3.61f),.96f);
        Tube(Part.Gun,t.Pose(Joint.Segment3).Point(hinge+UnitZ*3.78f),
             end.Point(Hardpoints.KBarrel-UnitZ*.77f),.735f);
        var a=t.Pose(Joint.LeftBolter);
        var b=t.Pose(Joint.RightBolter);
        Tube(Part.Gun,a.Point(Hardpoints.KLeft),a.Point(Lerp(Hardpoints.KLeft,Hardpoints.KPort,.91f)),.184f);
        Tube(Part.Gun,b.Point(Hardpoints.KRight),b.Point(Lerp(Hardpoints.KRight,Hardpoints.KStarboard,.91f)),.184f);
    }
}
