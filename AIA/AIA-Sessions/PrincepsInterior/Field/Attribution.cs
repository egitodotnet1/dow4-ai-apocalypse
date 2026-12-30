using System;

namespace Princeps.Field;

// A native event can arrive after the health poll, after a member dies, or after aiming at another squad.
// Only match units and members present when the user requested a legitimate attack.
public sealed class Attribution
{
    readonly record struct Request(int Unit,int[] Squad,int Target,int[] Victims,float Sent);
    readonly Request[] recent=new Request[24];
    int cursor;
    public void Clear() { Array.Clear(recent,0,recent.Length);cursor=0; }
    public void Order(int unit,int[] squad,int target,int[] victims,float sent)
    {
        if(unit<0 || target<0 || unit==target || !float.IsFinite(sent)) return;
        recent[cursor]=new(unit,squad,target,victims,sent);
        cursor=(cursor+1)%recent.Length;
    }
    static bool Includes(int id,int key,int[] members)=>id==key || members!=null && Array.IndexOf(members,id)>=0;
    public bool Match(int unit,int attacker,int receiver,float damage,float now,out int target)
    {
        target=-1;
        if(unit<0 || attacker<0 || receiver<0 || attacker==receiver || damage<=0 || !float.IsFinite(now+damage)) return false;
        for(int i=1;i<=recent.Length;i++)
        {
            var item=recent[(cursor+recent.Length-i)%recent.Length];
            if(item.Unit!=unit || item.Squad==null || now<item.Sent || now-item.Sent>4.5f) continue;
            if(!Includes(attacker,unit,item.Squad) || !Includes(receiver,item.Target,item.Victims)) continue;
            target=item.Target;
            return true;
        }
        return false;
    }
}
