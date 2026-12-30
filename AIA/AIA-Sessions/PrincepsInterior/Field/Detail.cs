using System;
using System.Numerics;

namespace Princeps.Field;

// Rank candidates by distance and where they fall on screen. This calculation
// cannot grant visibility. Only an already visible, eligible actor can use it.
public static class Detail
{
    public static float Range(float fov)
        =>Math.Clamp(20.8f/MathF.Tan(Math.Clamp(fov,10,104)*Runner.Rad*.5f),15,92);
    // Field of view after aiming, in degrees. Only the circular part of the glass
    // can resolve a distant infantry silhouette. Keep a small margin to avoid flicker.
    public static bool InGlass(Lens lens,Vector3 at,bool kept=false)
    {
        if(!float.IsFinite(lens.Fov+at.LengthSquared()+lens.Position.LengthSquared()+lens.Rotation.LengthSquared()) ||
           lens.Fov<4 || lens.Fov>37 || lens.Shoulder || Math.Abs(lens.Rotation.LengthSquared()-1)>.016f)
            return false;
        var eye=Vector3.Transform(at+Vector3.UnitY*1.10f-lens.Position,Quaternion.Conjugate(lens.Rotation));
        if(eye.Z<1 || eye.Length()>Range(lens.Fov)+(kept?2:0))return false;
        float width=MathF.Tan(lens.Fov*Runner.Rad*.5f)*eye.Z;
        float radius=.78f*width+.41f+(kept?.07f*width:0);
        return eye.X*eye.X+eye.Y*eye.Y<=radius*radius;
    }
    public static bool TryRank(Lens lens,Vector3 at,float aspect,bool kept,out float rank)
    {
        rank=float.MaxValue;
        if(!float.IsFinite(lens.Fov+at.LengthSquared()+lens.Rotation.LengthSquared()+aspect) ||
           aspect<.3f || aspect>5 || lens.Fov<4 || lens.Fov>=120)return false;
        var p=Vector3.Transform(at+Vector3.UnitY*1.10f-lens.Position,Quaternion.Conjugate(lens.Rotation));
        float d=p.Length();
        if(!float.IsFinite(d) || d>Range(lens.Fov)+(kept?2:0)) return false;
        float margin=kept?1.84f:1.38f;
        float cone=MathF.Tan(lens.Fov*Runner.Rad*.5f)*Math.Max(0,p.Z);
        if(d>2 && (p.Z<0 || Math.Abs(p.X)>aspect*cone+margin || Math.Abs(p.Y)>cone+margin))return false;
        float central=Math.Min(1,MathF.Sqrt(p.X*p.X/(aspect*aspect)+p.Y*p.Y)/(cone+margin));
        rank=d*(.34f+.66f*central)+(p.Z<0?3:0)-(kept?.66f:0);
        return true;
    }
}
