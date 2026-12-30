using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Sunreach;

internal sealed partial class Boarders
{
    // Swing samples are taken in contact order. A broad cut can catch a
    // shoulder, a thrust has more reach and a narrower line. One release
    // cannot damage multiple units or continue through a friendly.
    internal bool BladeLine(Vector3 start,Vector3 forward,bool thrust,int side,
                            out Vector3 axis,out float range)
    {
        axis=forward;range=thrust?2.06f:1.69f;
        if(!Owner.OnBoard||Match.Result!=Outcome.Open||!(forward.LengthSquared()>.97f))return false;
        Vector3 right=Cross(UnitY,forward);
        if(right.LengthSquared()<.001f)right=UnitX;
        else right=Normalize(right);
        Vector3 above=Cross(forward,right);
        int count=thrust?5:15;
        for(int i=0;i<count;i++)
        {
            float f=i/(float)(count-1)*2-1;
            float x=f*(thrust?.084f:.428f)*(side<0?1:-1);
            float y=thrust?-.025f:-.116f-.057f*f;
            var test=Normalize(forward+right*x+above*y);
            float reach=range;
            if(Ray(Owner,start,test,ref reach)==null)continue;
            if(Shell.Trace(start,test,reach,.026f)<reach-.003f)continue;
            axis=test;
            return true;
        }
        return false;
    }
}
