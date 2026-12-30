using System;
using System.Numerics;
using Princeps.Transit;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// The five objective numbers are layout identifiers. The numbers shown to the
// rider run west to east. The power relay remains exclusive to the Titan.
internal sealed class Stations
{
    internal const int Count=5;
    internal static readonly int[] Id={11,9,6,2,12};
    internal static readonly string[] Name={"Guard works","West pass","Caldera","East pass","Ork works"};
    internal static readonly string[] Code={"1","2","3","4","5"};
    internal readonly ControlPoint[] Field=new ControlPoint[Count];
    internal readonly Vector3[] Centre=new Vector3[Count];
    internal readonly int[] Native=new int[Count];
    internal readonly bool[] Challenged=new bool[Count];
    internal int West {get;private set;}
    internal int East {get;private set;}
    internal int Standing {get;private set;}=-1;
    internal int Measured {get;private set;}
    internal int Tanks {get;private set;}
    internal int Both {get;private set;}
    internal int Transfers {get;private set;}
    internal bool Occupied {get;set;}
    internal Journey Rider {get;set;}
    internal readonly Platoon Crews;
    int lostW,lostE;
    readonly Contest match;

    internal Stations(Platoon units)
    {
        Crews=units;
        match=units.Battle.Match;
        lostW=units.West.Losses;
        lostE=units.East.Losses;
        for(int i=0;i<Count;i++)
        {
            Field[i]=new ControlPoint(10+i);
            Centre[i]=SunreachRoads.Stop(Id[i],units.West.Gate);
        }
    }

    internal int Identify(Vector3 at)
    {
        if(!float.IsFinite(at.X+at.Z))return -1;
        for(int i=0;i<Count;i++)
        {
            Vector3 delta=at-Centre[i];
            if(delta.X*delta.X+delta.Z*delta.Z<12*12)return i;
        }
        return -1;
    }

    internal void Source(int index,int holder,bool threatened)
    {
        if((uint)index>=Count||holder is <-1 or >1)throw new ArgumentOutOfRangeException();
        Native[index]=holder;
        Challenged[index]=threatened;
        Measured++;
    }

    internal int Pedestrian(Vector3 p)
    {
        var dirt=Crews.Terrain;
        if(!float.IsFinite(p.LengthSquared())||dirt.Molten(p))return -1;
        for(int i=0;i<Count;i++)
        {
            var d=Centre[i]-p;
            if(d.X*d.X+d.Z*d.Z>ArmourApproach.Radius*ArmourApproach.Radius||Abs(d.Y)>2.5f)continue;
            if(!dirt.Ground(p,out float y)||Abs(y-p.Y)>.17f)continue;
            float span=d.Length();
            if(span>3.25f&&dirt.Walls.Trace(p+UnitY*1.36f,d/span,span-3,.04f)<span-3.005f)continue;
            return i;
        }
        return -1;
    }

    internal void Advance(float step,float time)
    {
        int own=0,foe=0;
        bool present=Occupied&&Rider!=null&&!Rider.Dead;
        Standing=present&&Rider.Area==Region.Ground&&Rider.Man.Grounded?Pedestrian(Rider.Feet):-1;
        for(int i=0;i<Count;i++)
        {
            var point=Field[i];
            point.Clear();
            if(Native[i]!=0)
            {
                point.Touch(Native[i]);
                if(Challenged[i])point.Touch(-Native[i]);
            }
            bool guard=Crews.West.OnSite(Id[i]),ork=Crews.East.OnSite(Id[i]);
            if(guard)
            {
                point.Touch(1);
                if(present&&Rider.Riding)Standing=i;
            }
            if(ork)point.Touch(-1);
            if(guard||ork)Tanks++;
            if(guard&&ork)Both++;
            if(Standing==i&&!Rider.Riding)point.Touch(1);
            int before=point.Flag;
            point.Advance(step,time);
            if(before!=point.Flag)Transfers++;
            if(point.Contested)continue;
            if(point.Flag>0)own++;
            if(point.Flag<0)foe++;
        }
        West=own;East=foe;
        if(Crews.West.Losses>lostW)match.Loss(1,(Crews.West.Losses-lostW)*3);
        if(Crews.East.Losses>lostE)match.Loss(-1,(Crews.East.Losses-lostE)*3);
        lostW=Crews.West.Losses;
        lostE=Crews.East.Losses;
    }
}
