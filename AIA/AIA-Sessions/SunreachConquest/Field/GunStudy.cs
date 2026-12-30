using System;
using System.Numerics;
using Princeps.Transit;
using Princeps.Sunreach;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Ground;

// Only the opt-in camera study uses these distances. No member of the
// ordinary simulation reads a study frame, phase, pose or light value.
internal static class GunStudy
{
    internal const float Pixel=585/31.54f;
    internal readonly record struct Shot(int Key,float Seconds,string Label);
    internal static readonly int[] Keys={0,2548,2568,2569,2573,2600,2631,2669,2712,2794,2842,-1,0};
    internal const int Views=4;
    internal static int Total=>Keys.Length*Views;
    internal static int Tier(int view)=>view==3?1:view;
    internal static string View(int view)=>view switch {0=>"Near",1=>"Side",2=>"Distant",3=>"Reverse",_=>throw new ArgumentOutOfRangeException()};

    internal static Shot Still(int frame)
    {
        int index=frame%Keys.Length;
        int k=Keys[index];
        string tag=k==0?(index==0?"Cold":"Clear"):k<0?"Fade":k.ToString();
        return new(k==-1?RailClock.Last:k,k==0?-1:k<0?.353f:RailClock.Seconds(k),View(frame/Keys.Length)+tag);
    }

    internal static (Vector3 Position,Vector3 Aim,float Fov) Look(int view,Battery.Ray barrel,Vector3 up,float aspect,bool settling)
    {
        float range=view switch {0=>-36,1=>-113,2=>-326,3=>105,_=>throw new ArgumentOutOfRangeException()};
        var right=Normalize(Cross(up,barrel.Axis));
        var centre=barrel.Origin+(up*3-barrel.Axis*90)*(Parade.Scale/Pixel);
        var offset=right*range;
        // Use the default distance hysteresis. Move close for the near
        // approach before levelling out, without changing a global LOD.
        if(view==0&&settling)offset+=up*20;
        float height=Max(660,1300/Math.Clamp(aspect,.65f,3.6f))*Parade.Scale/Pixel;
        float fov=2*Atan2(height*.5f,offset.Length())/Battery.Rad;
        return(centre+offset,Normalize(-offset),fov);
    }
}
