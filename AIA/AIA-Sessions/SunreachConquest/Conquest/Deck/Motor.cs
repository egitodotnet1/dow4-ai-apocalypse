using System;
using System.Numerics;
using Princeps.Field;
using static Princeps.Sunreach.Footways;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

internal interface IBoundary
{
    // Origin, distance and radius are already in physical metres aboard.
    float Trace(Vector3 start,Vector3 axis,float distance,float radius);
}

// One input-driven Vindicare on a moving rigid upper hull. The controller is the same Runner
// as in the shipped infantry kit. Feet, ammunition, optics, weapon clearance and camera use
// this frame. Convert to battle coordinates only when presenting a pose or emitting a shot.
internal sealed partial class Motor : IField,IObstacle,ITraverse
{
    internal readonly Footways Map;
    internal readonly Acolyte Priest;
    internal readonly IBoundary Hull;
    internal Runner Pilot {get;}
    internal int Contacts {get;private set;}
    internal Func<Vector3,Vector3,float,bool> People;
    internal Func<Vector3,Vector3,float,float,float> Boom;
    internal int CrewBlocks {get;private set;}
    internal int Ceiling {get;private set;}
    internal int SubSteps {get;private set;}
    internal ISupport Away {get;private set;}
    internal int At=>Away==null?Below(Pilot.Foot):0;
    internal bool OnDeck=>Away==null;
    internal void Transfer(ISupport target,Vector3 foot,float floor,float heading,Vector3 speed,bool raised)
    {
        ResetEdge();
        Away=target;
        Pilot.AllowLedges=target is IOutdoor;
        Pilot.Fold();
        Pilot.Crossing(foot,floor,heading,speed,raised);
    }
    internal Vector3 Local=>Pilot.Foot/Scale;
    internal float Gap=>Priest.Gap(Pilot.Foot);

    internal Motor(Footways map,IBoundary structure,Acolyte other,Vector3 spawn,float yaw)
    {
        Map=map;
        Hull=structure;
        Priest=other;
        int id=map.Snap(spawn,.25f);
        if(id==0 || other.Gap(map[id].Position*Scale)<.15f)
            throw new ArgumentException("Unsafe spawn");
        Pilot=new Runner(this,map[id].Position*Scale,yaw);
        Pilot.CarryExitus();
        Pilot.BobAmount=.67f;
        Pilot.Shake=.64f;
        Pilot.Fov=78;
    }
    int Below(Vector3 body)
    {
        float level=Pilot?.Floor??body.Y;
        return Map.Near(Pixel(body.X/Scale),Pixel(body.Z/Scale),level/Scale,.16f);
    }
    public bool Ground(Vector3 p,out float y)
    {
        if(Away!=null)return Away.Ground(p,out y);
        y=0;
        int id=Below(p);
        if(id==0 || !Map[id].Able(Pilot?.Height??Stand))return Block();
        y=Map.Ground(p/Scale,id)*Scale;
        return true;
    }

    bool Block()
    {
        Contacts++;
        return false;
    }

    public bool Sweep(Vector3 from,Vector3 to,float height,float width)
    {
        if(People!=null&&!People(Pilot.Foot,to-from,Pilot.Height)){CrewBlocks++;return false;}
        if(Away!=null)return Away.Sweep(from,to,height,width);
        // Runner omits the auto-step region from the lower body sweep.
        // Here each site already tests the entire capsule, including both boots.
        int id=Below(from);
        if(id==0)return Block();
        Vector3 a=Pilot.Foot;
        Vector3 delta=to-from;
        delta.Y=0;
        int n=Math.Max(1,(int)MathF.Ceiling(delta.Length()/(Tick*Scale*.39f)));
        for(int i=1;i<=n;i++)
        {
            float fraction=i/(float)n;
            Vector3 p=(a+delta*fraction)/Scale;
            float body=Pilot.Height;
            if(!Map.Step(ref p,id,body,out int j))return Block();
            float top=Map[j].Level*Scale+Map[j].Roof*Scale;
            float crown=(Pilot.Grounded?p.Y*Scale:Math.Max(p.Y*Scale,a.Y))+body;
            if(crown>top+.001f)return Block();
            if(!Priest.Allows(a,p*Scale)){CrewBlocks++;return Block();}
            id=j;
        }
        SubSteps+=n;
        return true;
    }

    public bool Headroom(Vector3 p,float before,float after,float width)
    {
        if(Away!=null)return Away.Headroom(p,before,after,width);
        int id=Below(p);
        return id>0 && Map[id].Able(after+Math.Max(0,p.Y-Map[id].Level*Scale));
    }

    // The rampart, wells and the plugged door remain impassable even on a jump.
    public bool Top(Vector3 p,float h,out float y)
    {
        y=0;
        return Away!=null && Away.Top(p,h,out y);
    }
    public bool Clearance(Vector3 from,Vector3 to,float height,float radius)=>
        Away!=null && Away.Clearance(from,to,height,radius);

    public float Reach(Vector3 origin,Vector3 direction,float max,float radius)
    {
        if(max<=0 || !float.IsFinite(max+origin.LengthSquared()+direction.LengthSquared()))return 0;
        if(radius>=.14f&&Boom!=null)max=Boom(origin,direction,max,radius);
        if(Away!=null)return Away.Reach(origin,direction,max,radius);
        if(radius==.094f && max<.17f && direction==UnitY && Pilot!=null)
        {
            if(OverEdge)return Hull.Trace(origin,direction,max,radius);
            int id=At;
            if(id==0)return 0;
            float roof=(Map[id].Level+Map[id].Roof)*Scale-.006f;
            float distance=roof-origin.Y-radius;
            if(distance<max)Ceiling++;
            return Math.Clamp(distance,0,max);
        }
        float limit=Priest.Reach(origin,direction,max,radius);
        return Hull.Trace(origin,direction,limit,radius);
    }

    internal void Advance(float dt,Input input,double heat=0,bool advanceCrew=true)
    {
        if(dt<=0 || !float.IsFinite(dt) || dt>.4f){Pilot.Interrupt();return;}
        if(advanceCrew)Priest.Advance(Math.Min(dt,.125f),OnDeck?Pilot.Foot:new Vector3(3000,0,0),heat);
        Pilot.Advance(dt,input);
        if(OnDeck && ((!Pilot.AcrossLip && !(OverEdge&&beyond>0) && At==0) || Gap<-.001f))throw new InvalidOperationException("Lost deck or crew clearance");
    }
}
