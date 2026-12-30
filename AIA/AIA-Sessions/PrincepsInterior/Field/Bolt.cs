using System;
using System.Collections.Generic;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// A fitted bolt rifle uses the visible gun already in the chosen Marine's hands.
// Its hand and muzzle sockets give a common basis even when the squad is at ease.
public sealed class Bolt
{
    public static readonly Vector3 Tip=new(0,.16f,1.04f);
    public readonly int[] Indices;
    public readonly float Height,Ocular,StockTop,StockWidth;
    public readonly int Count;
    public readonly Vector3 Low,High;
    public readonly Vector3 Right,Left;
    public Bolt(Vector3[] pose,int[] faces,Vector3 trigger,Vector3 support)
    {
        if(!float.IsFinite(trigger.LengthSquared()+support.LengthSquared()) ||
           Math.Abs(trigger.X)>.26f || trigger.Z>-.6f || trigger.Z< -1.42f ||
           support.Z<=trigger.Z+.21f || support.Z>-.09f) throw new ArgumentException("Unexpected hand sockets");
        var section=new Sections(pose,faces,true);
        Sections.Island gun=null;
        foreach(var part in section.Parts)
        {
            if(part.Tip>.175f) break;
            if(part.Faces<90 || part.Size.Z<.79f || part.Size.Z>1.51f ||
               part.Size.Y<.19f || part.Size.Y>.99f || part.Size.X>.51f ||
               part.Low.Z>trigger.Z+.20f || part.High.Z>.195f || part.High.Y>.55f) continue;
            if(gun==null || part.Faces>gun.Faces) gun=part;
        }
        if(gun==null) throw new ArgumentException("No connected bolt rifle on the firing socket");
        Count=gun.Count;
        Low=gun.Low+Tip;High=gun.High+Tip;
        Right=Tip+trigger;
        Left=Tip+support;
        var chosen=new List<int>(gun.Faces*3);
        float top=.22f;
        foreach(int i in faces)
        {
            if(section.PartOf(i)!=gun.Key) continue;
            chosen.Add(i);
            var point=pose[i]+Tip;
            if(Math.Abs(point.X)<.091f) top=Math.Max(top,point.Y);
        }
        Height=top+.026f;
        if(Height>.698f || chosen.Count!=gun.Faces*3) throw new ArgumentException("Unsupported sight");
        Indices=chosen.ToArray();
        Ocular=High.Z;
        // Only the stock behind the optic contributes to the cheek piece.
        float rear=0,width=0;
        foreach(int i in Indices)
        {
            var p=pose[i]+Tip;
            if(p.Z<-.013f && p.Y>.085f && p.Y<Height-.075f && Math.Abs(p.X)<.105f)
            {
                rear=Math.Max(rear,p.Y);
                width=Math.Max(width,Math.Abs(p.X));
            }
            if(p.Y>Height-.122f && Math.Abs(p.X)<.094f) Ocular=Math.Min(Ocular,p.Z);
        }
        StockTop=Math.Min(rear,Height-.113f);
        StockWidth=width;
    }
}

public sealed partial class Runner
{
    float boltLine=.41f;
    public void ZeroBolt(float top)
    {
        if(!float.IsFinite(top) || top<.21f || top>.70f) throw new ArgumentOutOfRangeException();
        boltLine=top;
    }
    void BoltPose(float dt)
    {
        float iron=Footwork.AimRaise(Aim);
        float run=CarryRaise*(1-iron);
        float shake=Sway*BobAmount*(1-iron);
        var shift=new Vector3(.233f+MathF.Sin(Stride)*.019f*shake,-boltLine-.098f-.053f*LookingDown+
                MathF.Cos(Stride*2)*.018f*shake+.003f*MathF.Sin(Age*1.7f)*BobAmount,.474f);
        var q=Quaternion.CreateFromYawPitchRoll(-.135f,-.025f,-.086f);
        Link hand=Link.Mix(new(shift,q),new(new Vector3(0,-boltLine-.014f,.395f),Quaternion.Identity),iron);
        hand=Link.Mix(hand,new(new Vector3(.274f,-boltLine-.148f,.337f),
            Quaternion.CreateFromYawPitchRoll(-.91f,.21f,.188f)),run);
        float load=MathF.Sin(ServicePose*MathF.PI);
        hand=Link.Mix(hand,new(new Vector3(.232f,-.277f,.471f),
            Quaternion.CreateFromYawPitchRoll(-.71f,-.19f,-.65f)),load);
        // Keep the stock anchored as the gauntlet pulls the box clear. Return
        // to the working position before the other hand reaches the bolt.
        hand=new Link(hand.Shift+new Vector3(-.012f,.154f,.14f)*BoltReload.Present(ServicePose),hand.Turn);
        var rotation=Quaternion.Inverse(Facing)*View.Rotation;
        var pivot=ToBody(View.Shoulder?Eye:View.Position);
        Vector3 muzzle=Model.Tip(Weapon.Bolter);
        var line=hand.Apply(new Vector3(0,muzzle.Y,0));
        var from=ToWorld(pivot+Transform(line,rotation));
        var forward=Transform(UnitZ,View.Rotation*hand.Turn);
        var reach=from-Eye;
        Blocked=reach.LengthSquared()>.0001f && field.Reach(Eye,Normalize(reach),reach.Length()+.03f,.061f)<reach.Length() ||
            field.Reach(from,forward,muzzle.Z+.13f,.075f)<muzzle.Z+.09f;
        Obstruction=Approach(Obstruction,Blocked?1:0,dt*(Blocked?16:8));
        var low=new Link(new(.274f,-boltLine-.081f,.282f),Quaternion.CreateFromYawPitchRoll(-.86f,.65f,-.23f));
        hand=Link.Mix(hand,low,Ease(Math.Max(Obstruction,DashWeight)));
        hand=Link.Mix(new(new Vector3(.456f,-1.115f,.05f),
            Quaternion.CreateFromYawPitchRoll(-1.25f,.91f,-.55f)),hand,Ease(Held));
        // At the shoulder, absorb the impulse along the bore. Let the camera take
        // most of the rise so the post never walks through the sight line.
        var kick=hand.Shift+new Vector3(-lagYaw*.021f*(1-iron),(.032f-.036f*iron)*Kick,-.122f*Kick);
        var anchor=pivot+Transform(kick,rotation);
        var turn=rotation*hand.Turn*Quaternion.CreateFromYawPitchRoll((.012f-.009f*iron)*Kick,
            (-.126f+.098f*iron)*Kick,(-.044f+.039f*iron)*Kick);
        CarryMotion(ref anchor,ref turn,rotation);
        Rifle=new(anchor,turn);
    }
}
