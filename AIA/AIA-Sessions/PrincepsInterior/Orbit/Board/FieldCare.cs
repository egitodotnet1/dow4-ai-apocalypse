using System;

namespace Princeps.Sunreach;

// One record per embarked ID. Store the deepest wound observed in this
// sortie. A second notification for the same hit must never bill it twice.
internal sealed class FieldCare
{
    internal readonly record struct Return(int Member,float Shares,int Wounded);
    readonly int[] ids;
    readonly float[] injury;

    internal FieldCare(int[] members)
    {
        ids=(int[])members.Clone();
        injury=new float[ids.Length];
    }

    internal void Take(int id,int health,int maximum)
    {
        if(id<=0||maximum<=0||health>=maximum)return;
        int k=Array.IndexOf(ids,id);
        if(k<0)return;
        injury[k]=Math.Max(injury[k],1-Math.Max(0,health)/(float)maximum);
    }

    internal Return Read(int[] survivors)
    {
        int pick=0,n=0;
        float worst=0,total=0;
        for(int k=0;k<ids.Length;k++)
        {
            float part=injury[k];
            if(part<=0||part>=1||Array.IndexOf(survivors,ids[k])<0)continue;
            n++;
            total+=part;
            if(part>worst){worst=part;pick=ids[k];}
        }
        return new(pick,total,n);
    }

    // At Guard HQ a health tick can cross into the next soldier's share
    // before a replacement is assigned. Capacity never proves that he exists.
    // This is a read-only check of the known Cadian ten-person recovery case.
    internal static bool Recovery(float last,float now,long steps,int actual,int capacity,int original)
    {
        if(!float.IsFinite(last+now)||last<=0||steps<1||actual<=0||actual>original||
           capacity<actual||capacity>original||now<last-.01f||now-last>steps+.01f)return false;
        return now>(capacity-1)*45f&&now<=capacity*45f+.001f;
    }

    // Native health is pooled. Respect both the actual roster breakpoint and
    // the ID addressed by the damage event. Round inward from the threshold.
    internal static float Budget(float current,float maximum,int count,float share,
                                 float requested,Func<float,int> fitting)
    {
        if(count<1||current<=0||maximum<current||share<=0||requested<=0||
           !float.IsFinite(current+maximum+share+requested)||fitting==null)return 0;
        bool Allowed(float loss)=>loss<current&&fitting((current-loss)/maximum)==count;
        if(!Allowed(0))return 0;
        float top=Math.Min(share,requested+.25f),lo=0;
        if(Allowed(top))lo=top;
        else for(int step=0;step<16;step++)
        {
            float mid=(lo+top)*.5f;
            if(Allowed(mid))lo=mid;
            else top=mid;
        }
        return MathF.Floor(Math.Max(0,Math.Min(requested,lo-.25f))*100)*.01f;
    }
}
