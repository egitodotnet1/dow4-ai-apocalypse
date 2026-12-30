using System;
using System.Numerics;
using Demeisen.F30.Rig;
using static Princeps.Sunreach.Footways;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// Feet remain on level masonry in the cathedral frame, even while the hull yaws and recoils.
// Pose translations from the rig are expressed in original 120 m model units.
// The frame, its inverse and every passenger position use physical metres thereafter.
internal sealed class DeckFrame
{
    readonly Machine rig;
    readonly Matrix4x4[] bind;
    internal Vector3 Center {get;private set;}
    internal Quaternion Turn {get;private set;}=Quaternion.Identity;
    internal Matrix4x4 ToBattle {get;private set;}
    internal Vector3 Right=>Transform(UnitX,Turn);
    internal Vector3 Up=>Transform(UnitY,Turn);
    internal Vector3 Forward=>Transform(UnitZ,Turn);
    internal Vector3 Project(Vector3 aboard)=>Transform(aboard,ToBattle);
    internal Vector3 Recover(Vector3 p)=>Transform(p-Center,Quaternion.Conjugate(Turn));

    internal DeckFrame(Machine source)
    {
        rig=source;
        if(rig.Slot("Cathedral")!=6 || rig.Slot("Procession.Room")!=251 ||
           rig.Parent(251)!=6 || rig.Slot("Helm")!=19 || rig.Slot("Battery.Recoil")!=11)
            throw new InvalidOperationException("Changed Castigator hierarchy");
        bind=new Matrix4x4[source.Joints];
        Pose[] rest=new Pose[source.Joints],home=new Pose[source.Joints];
        source.Reset(rest);
        source.World(rest,home);
        for(int i=0;i<home.Length;i++)bind[i]=Physical(home[i]);
    }

    static Matrix4x4 Physical(in Pose p)
    {
        Matrix4x4 m=Matrix4x4.CreateFromQuaternion(p.Rotation);
        m.Translation=p.Position*Scale;
        return m;
    }

    internal void Update(ReadOnlySpan<Pose> model,Pose root,Screen screen)
    {
        var upper=model[6];
        Center=root.Position+Transform(upper.Position*Scale,root.Rotation);
        Turn=Quaternion.Normalize(root.Rotation*upper.Rotation);
        var frame=Matrix4x4.CreateFromQuaternion(Turn);
        frame.Translation=Center;
        ToBattle=frame;
        if(screen==null)return;
        var cathedral=Physical(upper);
        for(int i=0;i<model.Length;i++)
        {
            if(i==6)continue;
            var joint=model[i];
            var inv=Matrix4x4.CreateFromQuaternion(Quaternion.Conjugate(joint.Rotation));
            inv.Translation=Vector3.TransformNormal(-joint.Position*Scale,inv);
            screen.ToRest[i]=cathedral*inv*bind[i];
        }
    }

    // Stabilise most of the horizon while keeping view translation and broad turn.
    // The centred aim ray uses the resulting camera basis as well.
    internal Quaternion Upright(float comfort)
    {
        Vector3 v=Forward;
        var yaw=Quaternion.CreateFromAxisAngle(UnitY,MathF.Atan2(v.X,v.Z));
        return Quaternion.Slerp(Turn,yaw,Math.Clamp(comfort,0f,1f));
    }
}
