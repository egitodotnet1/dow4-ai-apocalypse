using System;
using System.Collections.Generic;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Only a nearby observed death supplies a gun. Use its side profile so the sights, stock
// and magazine settle on the local incline. Never register another battle entity.
public sealed class LostWeapon
{
    readonly Vector3[] contacts;
    readonly Vector3 centre;

    static IEnumerable<Vector3> Original(Model model)
    {
        foreach(int index in model.Gun)yield return model.Mesh[index].Point;
    }
    public LostWeapon(Model model):this(Original(model)) {}
    public LostWeapon(IEnumerable<Vector3> points)
    {
        var min=new Vector3(float.PositiveInfinity);
        var max=new Vector3(float.NegativeInfinity);
        foreach(var p in points)
        {
            min=Min(min,p);max=Max(max,p);
        }
        centre=(min+max)*.5f;
        var size=max-min;
        if(!float.IsFinite(size.LengthSquared()) || size.Y<.001f || size.Z<.001f || size.Length()>5)
            throw new ArgumentException("Missing firearm dimensions");
        // Lay the left face against the floor. Keep one low point per occupied cell.
        var chosen=new Dictionary<int,Vector3>();
        foreach(var p in points)
        {
            int length=Math.Clamp((int)(8*(p.Z-min.Z)/size.Z),0,7);
            int width=Math.Clamp((int)(3*(p.Y-min.Y)/size.Y),0,2);
            int cell=width*8+length;
            if(!chosen.TryGetValue(cell,out var old) || p.X<old.X)chosen[cell]=p;
        }
        contacts=new Vector3[chosen.Count];
        chosen.Values.CopyTo(contacts,0);
    }

    public readonly record struct Rest(Vector3 Centre,Vector3 Offset,Quaternion Turn,float Snap,int Samples)
    {
        public const float Duration=.545f;
        public (Vector3 position,Quaternion rotation) Pose(float age)
        {
            const float fall=.437f;
            float phase=Math.Clamp(age/fall,0,1);
            float bounce=Math.Clamp((age-fall)/(Duration-fall),0,1);
            float lift=.937f*(1-phase*phase)+.057f*bounce*(1-bounce);
            float roll=.90f*(1-phase)+.062f*bounce*(1-bounce);
            var turn=Turn*Quaternion.CreateFromAxisAngle(UnitZ,roll);
            return (Centre+UnitY*lift-Transform(Offset,turn),turn);
        }
    }

    public bool Place(IField terrain,Vector3 site,int person,out Rest answer)
    {
        answer=default;
        if(!terrain.Ground(site,out float h) || !float.IsFinite(h))return false;
        site.Y=h;
        float Rise(Vector3 axis)
        {
            const float gap=.34f;
            bool positive=terrain.Ground(site+gap*axis,out var hi);
            bool negative=terrain.Ground(site-gap*axis,out var lo);
            float grade=positive && negative?(hi-lo)/(gap*2):positive?(hi-h)/gap:negative?(h-lo)/gap:0;
            return float.IsFinite(grade)?Math.Clamp(grade,-.85f,.85f):0;
        }
        var normal=Normalize(new Vector3(-Rise(UnitX),1,-Rise(UnitZ)));
        var slope=Quaternion.Normalize(new Quaternion(Cross(UnitY,normal),1+normal.Y));
        float best=float.PositiveInfinity;
        for(int i=0;i<3;i++)
        {
            float angle=((long)person*67%360+60*i)*Runner.Rad;
            var turn=slope*Quaternion.CreateFromYawPitchRoll(angle,0,MathF.PI*.5f);
            float need=float.NegativeInfinity,low=float.PositiveInfinity;
            int count=0;
            foreach(var point in contacts)
            {
                var offset=Transform(point-centre,turn);
                if(!terrain.Ground(site+offset,out float floor) || !float.IsFinite(floor))continue;
                float y=floor-offset.Y;
                need=MathF.Max(need,y);
                low=MathF.Min(low,y);
                count++;
            }
            if(count<3 || MathF.Abs(need-h)>.42f)continue;
            float quality=need-low+(contacts.Length-count)*.026f;
            if(quality>=best)continue;
            best=quality;
            // A small clearance leaves the face visible without hovering on level snow.
            answer=new(new Vector3(site.X,need+.006f,site.Z),centre,turn,need-h,count);
            if(quality<.09f && count==contacts.Length)break;
        }
        return float.IsFinite(best);
    }
}
