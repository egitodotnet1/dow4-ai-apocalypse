using System;
using System.Collections.Generic;

namespace Princeps.Field;

public sealed partial class Runner
{
    public void ClearTrigger() { trigger=0; Release=null; }
}

// A snapshot of friendly field units. Membership never shifts under the pointer during a hold.
// IDs alone are insufficient after a kill or a pooled replacement.
public readonly record struct Choice(int Unit,long Instance,string Name,int Members,float Health,float Metres,float Gaze)
{
    public bool Same(Choice other)=>Unit==other.Unit && Instance==other.Instance && Name==other.Name;
    public bool Possible=>Unit>=0 && Instance!=0 && Members>0 && Health>0 && Health<=1 && Metres>=0 &&
        float.IsFinite(Health+Metres+Gaze) && Math.Abs(Gaze)<=1.001f && Loadout.Try(Name,out _);
    public bool Sighted=>Gaze>=.9991f && Metres<50;
}
public readonly record struct Browse(bool Down=false,bool Held=false,bool Cancel=false,int Steps=0);
public enum RequestKind { None, Cycle, Enumerate, Take, Cancel }
public sealed class Platoon
{
    readonly List<Choice> options=new();
    bool waiting;
    float started;
    public bool Open {get;private set;}
    public int Current {get;private set;}
    public int Generation {get;private set;}
    public int Count=>options.Count;
    public Choice Chosen=>Count==0?default:options[Current];
    public Choice Option(int index)=>options[index];
    public bool Armed=>waiting || Open;
    public int Top=>Math.Clamp(Current-2,0,Math.Max(0,Count-5));
    public void Reset()
    {
        Open=waiting=false;
        Current=0;
        options.Clear();
        Generation++;
    }
    public RequestKind Touch(Browse b,float time)
    {
        if(!float.IsFinite(time) || b.Cancel && (Armed || b.Down))
        {
            Reset();return RequestKind.Cancel;
        }
        if(!Armed)
        {
            if(!b.Down) return RequestKind.None;
            waiting=true;
            started=time;
        }
        if(!b.Held)
        {
            bool take=Open;
            waiting=Open=false;
            return take?RequestKind.Take:RequestKind.Cycle;
        }
        if(!Open && (time-started>=.215f || b.Steps!=0))
        {
            Open=true;
            waiting=false;
            options.Clear();
            Current=0;
            Generation++;
            return RequestKind.Enumerate;
        }
        if(Open) Shift(b.Steps);
        return RequestKind.None;
    }
    public void Add(Choice item,int controlled)
    {
        if(!Open || !item.Possible || item.Unit==controlled) return;
        for(int i=0;i<Count;i++) if(options[i].Unit==item.Unit)return;
        options.Add(item);
    }
    public void Finish(int steps)
    {
        if(!Open) return;
        options.Sort((a,b)=>
        {
            int s=b.Sighted.CompareTo(a.Sighted);
            if(s==0)s=a.Metres.CompareTo(b.Metres);
            return s!=0?s:a.Unit.CompareTo(b.Unit);
        });
        Shift(steps);
    }
    void Shift(int steps)
    {
        if(Count<2 || steps==0)return;
        Current=((Current+Math.Clamp(steps,-5,5))%Count+Count)%Count;
        Generation++;
    }
}
