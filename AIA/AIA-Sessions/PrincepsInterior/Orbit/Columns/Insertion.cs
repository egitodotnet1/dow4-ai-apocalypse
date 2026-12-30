using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// A fresh reinforcement is directed to the sheltered side of the ground
// marker. Recheck the step on the current frame, including the walking Titan.
internal sealed class Insertion
{
    internal readonly Stations Ground;
    internal readonly Encounters Contacts;
    internal Func<Vector3,float,bool> Vacant {get;set;}
    internal Func<Vector3,bool> Threat {get;set;}

    internal Insertion(Stations stations,Encounters machines)
    {
        Ground=stations;
        Contacts=machines;
    }

    internal EntryState Pick(int spot,out Vector3 p,out float heading)
    {
        p=default;
        heading=0;
        var group=Ground.Crews;
        if(group.Battle.Match.Result!=Outcome.Open)return EntryState.Ended;
        if((uint)spot>=Stations.Count)return EntryState.Closed;
        var flag=Ground.Field[spot];
        if(flag.Contested||Ground.Challenged[spot])return EntryState.Disputed;
        if(!flag.Safe(1)||Ground.Native[spot]<0)return EntryState.Closed;
        var centre=Ground.Centre[spot];
        if(group.East.Active&&DistanceSquared(centre,group.East.Tank.State.Feet)<92*92||
           DistanceSquared(centre,group.Battle.East.Ship.Air.Feet)<78*78)return EntryState.Unsafe;
        if(Threat!=null&&Threat(centre))return EntryState.Unsafe;
        var dirt=group.Terrain;
        for(int j=0;j<24;j++)
        {
            float a=(j%12)*(PI/6);
            var forward=new Vector3(Cos(a),0,Sin(a));
            var q=centre-forward*(j<12?15:22);
            q.Y=dirt.Terrain(q.X,q.Z);
            if(Ground.Pedestrian(q)!=spot)continue;
            var to=q+forward*1.86f;
            to.Y=dirt.Terrain(to.X,to.Z);
            if(Abs(to.Y-q.Y)>.41f||Ground.Pedestrian(to)!=spot)continue;
            if(group.West.Active&&DistanceSquared(group.West.Tank.State.Feet,q)<19*19)continue;
            if(!dirt.Clearance(q,to,1.82f,.31f)||!Contacts.Shuttle.Allows(q,to,1.82f,.31f)||
               !Contacts.Lifter.Allows(q,to,1.82f,.31f))continue;
            if(group.Battle.West.World.Cast(q+UnitY*1.39f,forward,4,.38f)<4||
               group.Battle.West.World.Cast(q+UnitY*.36f,UnitY,2,.36f)<2)continue;
            if(Vacant!=null&&(!Vacant(q,1.52f)||!Vacant(to,1.52f)))continue;
            p=q;
            heading=Atan2(forward.X,forward.Z)*180/PI;
            return EntryState.Free;
        }
        return EntryState.Occupied;
    }
}
