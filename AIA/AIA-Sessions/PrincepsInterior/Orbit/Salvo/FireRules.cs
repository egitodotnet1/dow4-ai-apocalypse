using System;
using System.Numerics;

namespace Princeps.Sunreach;

// Candidate values are a short-lived reading of the local player's visible battlefield.
// Keep range and obstruction checks on both sides of the aiming delay.
internal enum ContactKind { Unknown,Infantry,Armour,Structure }

internal readonly record struct TrackId(int Unit,int Member,long Instance)
{
    public bool Valid=>Unit>0 && Member>0 && Instance!=0;
}

internal readonly record struct Track(TrackId Key,ContactKind Kind,Vector3 Chest,
    bool Ork,bool Hostile,bool Active,bool Visible)
{
    internal bool Permitted=>Key.Valid&&Kind==ContactKind.Infantry&&Ork&&Hostile&&Active&&Visible&&
        float.IsFinite(Chest.LengthSquared());
}

internal sealed class FireRules
{
    internal const float Confirm=.36f;
    internal TrackId Lock {get;private set;}
    internal float Fixed {get;private set;}
    internal int Changes {get;private set;}

    internal void Clear()
    {
        Lock=default;
        Fixed=0;
    }

    internal bool Follow(Track enemy,bool inLine,Battery.Aim angles,float dt)
    {
        if(!inLine||!enemy.Permitted||!Battery.Fits(angles)||!(dt>=0&&dt<=.125f))
        {
            Clear();
            return false;
        }
        if(Lock!=enemy.Key)
        {
            Changes++;
            Lock=enemy.Key;
            Fixed=0;
        }
        else Fixed=Math.Min(2,Fixed+dt);
        return true;
    }
    internal bool Authorize(Track current,Battery gun,bool clear)
        =>Fixed>=Confirm && current.Permitted && clear && current.Key==Lock && gun.Aligned(current.Chest);

    internal static bool Within(Track target,Vector3 origin,float radius)
        =>target.Permitted && radius>0 && Vector3.DistanceSquared(origin,target.Chest)<=radius*radius;

    // Approximate the standing member by three separate lobes; leave the gap around
    // the head and shoulders available to a human shooter's sight ray.
    internal static float Distance(Battery.Ray beam,Vector3 chest)
    {
        float d=float.PositiveInfinity;
        void Check(Vector3 point,float radius)
        {
            Vector3 v=point-beam.Origin;
            float along=Vector3.Dot(v,beam.Axis);
            if(along<=0||along>=d+radius)return;
            float gap=(v-along*beam.Axis).LengthSquared();
            if(gap<radius*radius)d=Math.Min(d,along-MathF.Sqrt(radius*radius-gap));
        }
        Check(chest,.51f);
        Check(chest-.72f*Vector3.UnitY,.49f);
        Check(chest+.56f*Vector3.UnitY,.34f);
        return d;
    }
}
