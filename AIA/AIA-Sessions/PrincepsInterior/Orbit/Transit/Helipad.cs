using System;
using System.Numerics;
using Princeps.Sunreach;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// Physical coordinates inside DeckFrame. A return is measured from the berth
// rather than the hip, so motion includes tangential velocity in a turn.
internal sealed class Helipad
{
    internal readonly Vector3 Centre;
    internal static readonly Quaternion Aft=Quaternion.CreateFromAxisAngle(UnitY,MathF.PI);
    internal Dock Now {get;private set;}
    internal Vector3 Toe=>Centre-UnitZ*Cabin.Toe;
    bool ready;

    internal Helipad(int side)
    {
        if(side!=1&&side!=-1)throw new ArgumentException("Berth side");
        Centre=new(side*33.72f,113.118f,-39.36f);
    }

    internal void Follow(DeckFrame frame,float dt)=>Follow(frame.Center,frame.Turn,dt);

    internal void Follow(Vector3 origin,Quaternion turn,float dt)
    {
        var p=origin+Transform(Centre,turn);
        var v=ready && dt>0?(p-Now.Feet)/dt:Zero;
        Now=new(p,Quaternion.Normalize(turn*Aft),v);
        ready=true;
    }

    internal Vector3 ToDeck(Vector3 local)=>Centre+Transform(local,Aft);
    internal Vector3 ToShip(Vector3 p)=>Transform(p-Centre,Quaternion.Conjugate(Aft));

    internal static Vector3 Forward(Quaternion q)=>Transform(UnitZ,q);
    internal static float Yaw(Quaternion q)
    {
        var f=Forward(q);
        return MathF.Atan2(f.X,f.Z)*(180/MathF.PI);
    }

    internal static Vector3 In(Dock frame,Vector3 point)=>Transform(point-frame.Feet,Quaternion.Conjugate(frame.Rotation));
    internal static Vector3 Out(Dock frame,Vector3 point)=>frame.Feet+Transform(point,frame.Rotation);
}
