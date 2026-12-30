using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Princeps.Transit;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using U=UnityEngine.Object;

namespace Princeps.Ground;

// One private mesh and the actual height samples used by grounded units.
// The stored map and the original renderer stay intact for restoration.
internal sealed class SandSkin:IDisposable
{
    readonly Sand map;
    readonly Contacts sites;
    readonly List<TileCut> touched=new();
    MeshFilter holder;
    Mesh original,working;
    Il2CppStructArray<Vector3> points,normal;
    SandTrace trace;
    bool disabled,lostPigment;
    int start,applied;
    float previous;
    const int Grid=Sand.Grid;

    internal SandSkin(Sand table,Contacts sites)
    {
        map=table;this.sites=sites;
        map.Allowed=Fits;
        map.ClearLane=sites.OpenSand;
        map.SurfaceUpdate=Write;
    }
    bool Fits(Pit pit)
    {
        if(disabled)return false;
        try{return sites.ClearBase(pit);}
        catch(Exception e){Record.Event("craterSkip","Foundation check "+e.GetType().Name);return false;}
    }

    void Prepare()
    {
        var item=GameObject.Find("AIA_UA_ground");
        if(!item||item.transform.position.sqrMagnitude>.0001f||
           (item.transform.lossyScale-Vector3.one).sqrMagnitude>.0001f)
            throw new InvalidDataException("No matched Caldera ground");
        holder=item.GetComponent<MeshFilter>();
        original=holder?.sharedMesh;
        if(!original||!original.isReadable||original.vertexCount!=Grid*Grid)
            throw new InvalidDataException("Caldera mesh format");
        points=original.vertices;normal=original.normals;
        if(normal.Length!=Grid*Grid)throw new InvalidDataException("Ground normals");
        var v=points.AsSpan();
        for(int a=6;a<Grid-6;a+=29)
        for(int b=6;b<Grid-6;b+=29)
        {
            var p=v[a*Grid+b];
            if(Math.Abs(p.x-Sand.XAt(a))>.003f||Math.Abs(p.z-Sand.ZAt(b))>.003f||
               Math.Abs(p.y-map.SampleAt(a,b))>2.36f)
                throw new InvalidDataException("Mismatched surface coordinates");
        }
        working=U.Instantiate(original);
        working.hideFlags=HideFlags.HideAndDontSave;
        working.name="Caldera, current battle";
        working.MarkDynamic();
    }

    void Area()
    {
        previous=0;
        start=touched.Count;
        if(!working)Prepare();
        if(!holder||!holder.sharedMesh||
           (holder.sharedMesh.Pointer!=original.Pointer&&holder.sharedMesh.Pointer!=working.Pointer))
            throw new InvalidDataException("Ground ownership changed");
        int total=0;
        var tiles=Terrain.activeTerrains;
        if(tiles==null||tiles.Length!=9)throw new InvalidDataException("Expected nine Sunreach sections");
        for(int i=0;i<tiles.Length;i++)
        {
            var patch=TileCut.Open(tiles[i],map);
            if(patch==null)continue;
            touched.Add(patch);total+=patch.Count;
        }
        if(total<4||touched.Count-start>4)throw new InvalidDataException("Unmatched ground footprint");
        Record.Event("craterOpen",$"shot={map.Current.Serial} tiles={touched.Count-start} samples={total}");
    }

    void Draw(float fraction)
    {
        var v=points.AsSpan();var n=normal.AsSpan();
        int right=map.X0+map.Span,bottom=map.Z0+map.Span;
        for(int a=map.X0;a<right;a++)
        for(int b=map.Z0;b<bottom;b++)
        {
            int k=a*Grid+b;
            v[k].y=map.SampleAt(a,b)+(fraction-map.Fraction)*map.Displacement(Sand.XAt(a),Sand.ZAt(b));
        }
        for(int a=map.X0;a<right;a++)
        for(int b=map.Z0;b<bottom;b++)
        {
            int k=a*Grid+b;
            n[k]=new Vector3(v[k-Grid].y-v[k+Grid].y,2*Sand.Spacing,v[k+1].y-v[k-1].y).normalized;
        }
        working.vertices=points;working.normals=normal;
        if(holder.sharedMesh.Pointer!=working.Pointer)holder.sharedMesh=working;
        if(!lostPigment)
        {
            try
            {
                trace??=new SandTrace(holder.transform);
                trace.Draw(map,v,n);
            }
            catch(Exception e)
            {
                lostPigment=true;
                trace?.Dispose();trace=null;
                Record.Event("craterPigment",e.GetType().Name+" "+e.Message);
            }
        }
    }

    bool Write(Sand s)
    {
        if(disabled||s!=map)return false;
        try
        {
            if(s.Fraction==1f/s.Stages)Area();
            for(int i=start;i<touched.Count;i++)touched[i].Push(s.Fraction);
            Draw(s.Fraction);
            previous=s.Fraction;
            if(s.Fraction>=1)
            {
                for(int i=start;i<touched.Count;i++)touched[i].Rest();
                applied++;
                Record.Event("crater",$"shot={s.Current.Serial} count={applied} depth={s.Current.Depth:f2} length={s.Furrow} scour={s.Worn} reached={s.ChangedFaces}");
            }
            return true;
        }
        catch(Exception e)
        {
            disabled=true;
            Record.Event("craterSkip",e.GetType().Name+" "+e.Message);
            for(int i=touched.Count-1;i>=start;i--)
            {
                try{touched[i].Cancel(previous);}
                catch(Exception fail){Record.Fault("local terrain rollback",fail);}
            }
            try{if(working&&holder&&previous>0)Draw(previous);}
            catch(Exception fail){Record.Fault("local mesh rollback",fail);}
            return false;
        }
    }

    public void Dispose()
    {
        map.SurfaceUpdate=null;map.Allowed=null;map.ClearLane=null;
        for(int i=touched.Count-1;i>=0;i--)
        {
            try{touched[i].Dispose();}
            catch(Exception e){Record.Fault("crater rollback",e);}
        }
        touched.Clear();
        try
        {
            if(holder&&original&&working&&holder.sharedMesh&&holder.sharedMesh.Pointer==working.Pointer)
                holder.sharedMesh=original;
        }
        finally
        {
            trace?.Dispose();trace=null;
            if(working)U.Destroy(working);
            working=null;points=normal=null;holder=null;
        }
    }
}
