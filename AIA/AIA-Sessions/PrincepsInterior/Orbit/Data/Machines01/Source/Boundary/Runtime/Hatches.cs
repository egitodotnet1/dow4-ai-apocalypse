using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

public sealed partial class MachineHull
{
    const Use WalkOn=Use.All|Use.Support;

    void GuardBody()
    {
        // Lighter02 section heights at z=0. Keep the clear passage at y=2.39
        // to 5.531 all the way across the sliding doors, out to x=4.61.
        Box(Part.Floor,-3.31f,2.19f,-3.45f,3.31f,2.39f,4.53f,0,WalkOn);
        Box(Part.Hull,-2.67f,1.74f,-2.41f,2.67f,2.23f,5.66f,.22f);
        Box(Part.Cabin,-2.77f,5.531f,-7.48f,2.77f,5.94f,4.63f);
        Box(Part.Cabin,-2.78f,2.37f,3.79f,2.78f,6.04f,4.43f);
        Block(Part.Hull,new(0,7.02f,.71f),new(1.52f,.54f,5.83f),
            Quaternion.CreateFromAxisAngle(UnitX,-.19f),.41f);
        Box(Part.Hull,-1.26f,5.822f,-1.18f,1.26f,7.16f,6.64f,.2f);
        Box(Part.Hull,-2.68f,1.85f,4.05f,2.68f,5.98f,6.17f,.59f);
        Box(Part.Hull,-1.58f,1.72f,5.66f,1.58f,4.61f,11.09f,.63f);
        Tube(Part.Hull,new(0,3.21f,10.53f),new(0,2.94f,12.44f),1.22f);
        Tube(Part.Gun,new(.14f,1.4f,12.13f),Airframe.Gun-UnitZ*.36f,.409f);
        // The cockpit eye is inside the glazed volume.
        Block(Part.Canopy,new(0,6.38f,8.94f),new(1.04f,.14f,2.37f),
            Quaternion.CreateFromAxisAngle(UnitX,.423f),.078f);
        Box(Part.Canopy,-1.08f,4.44f,10.71f,1.08f,5.64f,11.05f,.13f);
        for (int s=-1;s<=1;s+=2)
        {
            Box(Part.Cabin,s*1.71f,2.23f,-3.45f,s*3.34f,5.531f,-1.284f);
            Box(Part.Cabin,s*1.71f,2.23f,1.284f,s*3.34f,5.531f,4.33f);
            Block(Part.Cabin,new(s*2.24f,4.55f,-5.12f),new(.39f,1.19f,1.96f),
                Quaternion.CreateFromAxisAngle(UnitX,.59f),.062f);
            Block(Part.Canopy,new(s*1.06f,5.21f,8.69f),new(.114f,.79f,2.14f),
                Quaternion.CreateFromAxisAngle(UnitX,.341f),.055f);
            Box(Part.Skid,s*1.94f,0,-3.85f,s*2.72f,.33f,-2.37f,.11f);
            Box(Part.Skid,s*.97f,0,3.93f,s*1.76f,.33f,6.34f,.11f);
            Tube(Part.Skid,new(s*2.27f,.25f,-3.11f),new(s*2.2f,2.29f,-2.63f),.211f);
            Tube(Part.Skid,new(s*1.38f,.25f,5.21f),new(s*1.31f,1.86f,5.02f),.18f);
            Tube(Part.Engine,new(s*2.19f,6.92f,-5.1f),new(s*2.19f,7.1f,6.11f),1.073f);
            Tube(Part.Tail,new(s*3.21f,6.56f,-2.59f),new(s*3.55f,8.21f,-14.69f),.606f);
            Block(Part.Tail,new(s*4.4f,8.18f,-13.54f),new(.21f,1.68f,1.66f),
                Quaternion.CreateFromYawPitchRoll(0,.02f,s*.22f),.082f);
            Block(Part.Tail,new(s*5.21f,6.08f,-14.31f),new(1.48f,.122f,.74f),
                Quaternion.CreateFromAxisAngle(UnitZ,-s*.74f),.066f);
            var wing=Quaternion.CreateFromAxisAngle(UnitZ,-s*.197f);
            Block(Part.Wing,new(s*4.53f,5.76f,.53f),new(1.26f,.175f,3.73f),wing,.053f);
            Block(Part.Wing,new(s*6.66f,5.34f,1.97f),new(1.18f,.192f,2.88f),wing,.057f);
            Block(Part.Wing,new(s*9.76f,3.55f,3.13f),new(2.65f,.184f,1.4f),
                Quaternion.CreateFromAxisAngle(UnitZ,-s*.561f),.051f);
            Box(Part.Engine,s*9.91f,2.24f,1.88f,s*11.52f,3.55f,4.53f,.45f);
            Tube(Part.Gun,new(s*7.64f,2.41f,-.75f),new(s*7.64f,2.41f,3.14f),.693f);
            Tube(Part.Gun,new(s*7.64f,2.9f,1.41f),new(s*7.64f,4.89f,1.41f),.33f);
        }
        Box(Part.Tail,-3.42f,8.19f,-15.26f,3.42f,8.4f,-12.93f,.054f);
    }

    void GuardDoors(float doors,float ramp)
    {
        // The host passes the eased hinge fraction, already evaluated from
        // the source clip. Keep the two physical sections distinct in flight.
        float raised=Atan2(3.32f,4),down=-Atan2(2.39f,6.05f);
        float arm=Sqrt(3.32f*3.32f+16);
        float extension=Sqrt(2.39f*2.39f+6.05f*6.05f)-arm;
        var hinge=new Vector3(0,2.39f,-3.45f);
        var q=Quaternion.CreateFromAxisAngle(UnitX,raised+(down-raised)*ramp);
        Use mask=passage ? WalkOn : Use.All;
        Block(Part.Ramp,hinge+Transform(new(0,-.057f,-arm*.5f),q),new(1.884f,.086f,arm*.5f),q,0,mask);
        var end=new Vector3(0,-.05f*(1-ramp)-.056f,-arm+.235f+(1-ramp)*(extension+.33f)-.77f);
        Block(Part.Ramp,hinge+Transform(end,q),new(1.794f,.084f,.77f),q,0,mask);
        // The lock prevents walking out while the ramp or hatch is moving.
        // A projectile only meets physical material, never this interlock.
        if (!passage) Box(Part.Ramp,-1.82f,2.36f,-3.52f,1.82f,5.55f,-3.45f,0,Use.Walker);
        for (int s=-1;s<=1;s+=2)
        {
            float travel=1.454f*doors;
            for (int dir=-1;dir<=1;dir+=2)
                Box(Part.Door,s*3.118f,2.355f,dir*travel,s*3.538f,5.6f,dir*(1.36f+travel));
            if (doors<.94f)
                Box(Part.Door,s*3.09f,2.39f,-1.284f,s*3.32f,5.53f,1.284f,0,Use.Walker);
        }
    }

    void OrkBody(bool heavy)
    {
        if (!heavy)
        {
            // The scout has an open frame, a short saddle and a narrow boom.
            // Preserve the gap between its two diagonal spars.
            Box(Part.Hull,-.89f,.79f,-.15f,.92f,3.19f,1.29f,.39f);
            Box(Part.Hull,-.87f,.79f,1.15f,.95f,2.28f,3.46f,.32f);
            Tube(Part.Hull,new(0,1.31f,2.86f),new(0,2.29f,3.34f),.46f);
            Tube(Part.Canopy,new(.13f,2.29f,3.06f),new(.13f,3.56f,3.02f),.112f);
            Box(Part.Engine,-.74f,2.41f,-2.04f,.73f,3.67f,-.27f,.28f);
            Tube(Part.Engine,new(0,.88f,-1.85f),new(0,2.71f,-.67f),.345f);
            Tube(Part.Tail,new(0,2.85f,-1.02f),new(0,3.01f,-4.5f),.254f);
            Box(Part.Tail,-.16f,2.55f,-4.61f,.15f,4.03f,-3.12f,.115f);
            Box(Part.Tail,-1.02f,3.04f,-4.4f,1.02f,3.24f,-3.5f,.044f);
            for (int s=-1;s<=1;s+=2)
            {
                Tube(Part.Engine,new(s*.93f,1.83f,-.22f),new(s*2.87f,3.54f,-.21f),.25f);
                Tube(Part.Engine,new(s*.57f,1.79f,-.12f),new(s*2.34f,4.24f,-.05f),.32f);
                Tube(Part.Engine,new(s*2.97f,3.78f,.03f),new(s*2.97f,4.85f,.02f),.58f);
                Tube(Part.Skid,new(s*.74f,.319f,-.13f),new(s*.74f,.14f,3.51f),.128f);
                Tube(Part.Tail,new(s*.45f,2.61f,-.55f),new(s*1.82f,2.8f,-2.11f),.214f);
                Tube(Part.Tail,new(s*2.17f,2.84f,-1.72f),new(s*2.17f,2.84f,-2.35f),.411f);
                Tube(Part.Gun,new(s*1.02f,1.33f,1.35f),new(s*2.12f,1.33f,1.35f),.13f);
                Box(Part.Gun,s*1.48f,1.16f,1.02f,s*2.6f,1.73f,1.98f,.15f);
                Tube(Part.Gun,new(s*.27f,.61f,.79f),new(s*.27f,.54f,2.51f),.186f);
            }
        }
        else
        {
            Box(Part.Hull,-2.64f,.31f,-5.77f,2.64f,.84f,8.76f,.19f);
            Box(Part.Floor,-2.7f,.778f,-6,2.7f,1,4.67f,0,WalkOn);
            Box(Part.Cabin,-3.92f,4.592f,-6,3.92f,4.704f,4.76f);
            Box(Part.Cabin,-2.74f,1,4.53f,2.74f,4.72f,4.69f);
            Box(Part.Hull,-3.75f,.74f,4.69f,3.75f,4.19f,9.64f,.46f);
            Box(Part.Hull,-2.54f,.53f,9.12f,2.54f,3.67f,11.37f,.43f);
            Box(Part.Hull,-1.55f,3.64f,7.82f,1.55f,4.43f,11.07f,.22f);
            Box(Part.Engine,-1.95f,4.65f,-4.04f,1.96f,5.54f,2.26f,.27f);
            Box(Part.Hull,-.89f,4.39f,8.13f,.92f,6.68f,9.73f,.39f);
            Box(Part.Hull,-.87f,4.23f,9.58f,.95f,5.91f,11.87f,.36f);
            Tube(Part.Canopy,new(.13f,5.77f,11.33f),new(.13f,7.04f,11.29f),.112f);
            Block(Part.Plough,new(0,.91f,12.41f),new(3.23f,.26f,2.21f),
                Quaternion.CreateFromAxisAngle(UnitX,.349f),.113f);
            Box(Part.Hull,-1.27f,.71f,10.26f,1.26f,2.14f,13.61f,.31f);
            for (int s=-1;s<=1;s+=2)
            {
                Box(Part.Cabin,s*1.79f,1,-6,s*3.75f,4.73f,-5.84f);
                Box(Part.Cabin,s*2.60f,1,-5.84f,s*3.74f,4.59f,-1.345f);
                Box(Part.Cabin,s*2.60f,1,1.345f,s*3.74f,4.59f,4.64f);
                Box(Part.Cabin,s*1.89f,1.07f,-5.84f,s*2.60f,2.23f,-1.47f);
                Box(Part.Cabin,s*1.89f,1.07f,1.47f,s*2.60f,2.23f,4.45f);
                Box(Part.Floor,s*2.6f,.85f,-1.425f,s*3.77f,1,1.425f,0,WalkOn);
                Box(Part.Cabin,s*2.60f,4.23f,-1.41f,s*3.77f,4.61f,1.41f);
                Box(Part.Skid,s*1.88f,0,-5.78f,s*2.44f,.145f,9.85f,.054f);
                Box(Part.Hull,s*3.63f,1.02f,-4.61f,s*4.84f,4.69f,-1.398f,.19f);
                Box(Part.Hull,s*3.63f,1.02f,1.398f,s*4.84f,4.69f,4.91f,.19f);
                Box(Part.Hull,s*2.95f,.76f,4.49f,s*4.05f,4.85f,6.91f,.24f);
                Box(Part.Floor,s*3.54f,.85f,-1.425f,s*4.83f,1,1.425f,0,WalkOn);
                Tube(Part.Engine,new(s*5.7f,4.59f,-2.2f),new(s*5.7f,6.19f,-2.13f),.924f);
                Tube(Part.Engine,new(s*2.11f,4.88f,-1.53f),new(s*5.7f,5.27f,-2.16f),.51f);
                Tube(Part.Tail,new(s*3.41f,3.46f,-5.28f),new(s*4.76f,3.47f,-6.67f),.46f);
                Box(Part.Gun,s*3.16f,1.78f,9.21f,s*5.11f,2.75f,10.99f,.19f);
            }
        }
        var hull=heavy ? RotorHull.Heavy : RotorHull.Light;
        for (int i=0;i<4;i++)
        {
            var rotor=hull.Blades[i];
            float r=rotor.Radius;
            Tube(Part.Engine,rotor.Hub+rotor.Axis*(r*.35f),rotor.Hub-rotor.Axis*(r*.082f),r*.167f);
        }
        foreach (Vector3 tip in new[]{hull.LeftGun,hull.RightGun})
            Tube(Part.Gun,tip-UnitZ*(heavy ? 2.78f : 1.52f),tip-UnitZ*.17f,.152f);
    }

    void OrkDoors(float doors,float ramp)
    {
        var hinge=RotorMotion.Hinge;
        float n=Sqrt(13.25f);
        var q=Quaternion.CreateFromAxisAngle(UnitX,PI/2-(PI/2+Atan2(1,3.5f))*ramp);
        Block(Part.Ramp,hinge+Transform(new(0,-.0625f,-n*.5f),q),new(1.77f,.0625f,n*.5f),q,
              0,passage ? WalkOn : Use.All);
        if (!passage) Box(Part.Ramp,-1.78f,1,-6.025f,1.78f,4.59f,-6,0,Use.Walker);
        for (int s=-1;s<=1;s+=2)
        {
            float z=RotorMotion.Slide*doors;
            Box(Part.Door,s*2.976f,1,z-1.365f,s*3.124f,4.23f,z+1.365f);
            if (doors<.94f)
                Box(Part.Door,s*2.976f,1,-1.335f,s*3.124f,4.23f,1.335f,0,Use.Walker);
        }
    }
}
