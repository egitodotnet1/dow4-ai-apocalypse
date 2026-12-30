using System;
using System.Collections.Generic;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Work on the selected unit's current pose only. The output is component bounds and membership
// in the firing socket's coordinate system. Nothing about the pose or its vertices leaves the game.
public sealed class Sections
{
    public sealed class Island
    {
        public int Key {get;}
        public int Count {get;private set;}
        public Vector3 Low {get;private set;}=new(float.MaxValue);
        public Vector3 High {get;private set;}=new(float.MinValue);
        public float Tip {get;private set;}=float.PositiveInfinity;
        public Vector3 Size=>High-Low;
        public Vector3 Center=>(Low+High)*.5f;
        public int Faces {get;internal set;}
        public Island(int key) { Key=key; }
        internal void Add(Vector3 p)
        {
            Count++;
            Low=Min(Low,p);High=Max(High,p);
            Tip=Math.Min(Tip,p.Length());
        }
    }
    public IReadOnlyList<Island> Parts {get;}
    readonly int[] label;
    public int PartOf(int vertex)=>label[vertex];
    public Sections(Vector3[] position,int[] triangles,bool seal)
    {
        int count=position.Length;
        if(count<3 || count>36000 || triangles.Length<3 || triangles.Length>216000 || triangles.Length%3!=0)
            throw new ArgumentException("Skin budget");
        label=new int[count];
        Array.Fill(label,-1);
        int Root(int i)
        {
            while(label[i]!=i)
            {
                label[i]=label[label[i]];i=label[i];
            }
            return i;
        }
        void Join(int i,int j)
        {
            int a=Root(i),b=Root(j);
            if(a!=b) label[Math.Max(a,b)]=Math.Min(a,b);
        }
        var coincident=seal?new Dictionary<(int,int,int),int>(count):null;
        foreach(int index in triangles)
        {
            if(index<0 || index>=count) throw new ArgumentException("Missing vertex");
            if(label[index]>=0) continue;
            var p=position[index];
            if(!(p.LengthSquared()<400)) throw new ArgumentException("Not in hand coordinates");
            label[index]=index;
            if(!seal) continue;
            var key=((int)MathF.Round(p.X*4000),(int)MathF.Round(p.Y*4000),(int)MathF.Round(p.Z*4000));
            if(coincident.TryGetValue(key,out int prior)) Join(prior,index);
            else coincident.Add(key,index);
        }
        for(int i=0;i<triangles.Length;i+=3)
        {
            Join(triangles[i],triangles[i+1]);Join(triangles[i],triangles[i+2]);
        }
        var groups=new Dictionary<int,Island>();
        for(int i=0;i<count;i++)
        {
            if(label[i]<0) continue;
            int key=label[i]=Root(i);
            if(!groups.TryGetValue(key,out var island)) groups.Add(key,island=new Island(key));
            island.Add(position[i]);
        }
        for(int i=0;i<triangles.Length;i+=3) groups[label[triangles[i]]].Faces++;
        var sorted=new List<Island>(groups.Values);
        sorted.Sort((a,b)=>a.Tip==b.Tip?a.Key.CompareTo(b.Key):a.Tip.CompareTo(b.Tip));
        Parts=sorted;
    }
}
