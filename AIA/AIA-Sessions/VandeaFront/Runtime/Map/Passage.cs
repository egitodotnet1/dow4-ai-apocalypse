// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using KingArt.BattleLib;
using KingArt.BattleLib.Navigation;
using KingArt.BattleLib.Spatial;
using Vectrics;
using Grid=KingArt.BattleLib.Spatial.SpatialSystem;
using Ids=Il2CppSystem.Collections.Generic.List<int>;
using Points=Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vectrics.Vector2D>;
using NativeShape=KingArt.BattleLib.Spatial.SpatialSystem.SpatialShape;

namespace NorthVandea;
public sealed partial class Dw4Gates {
    // Navigation and visibility are independent in this build. Remember which
    // handles we own, including the interval between insertion and acknowledgement.
    readonly bool[] pathOwned=new bool[2],sightOwned=new bool[2];
    readonly ShapeId[] screens=new ShapeId[2];
    readonly IntPtr[] shapePointers=new IntPtr[2];
    internal static bool Feasible(Battle battle)=>SiegeMatch(battle)&&battle._spatialSystem!=null;

    void AddPassage(Battle b,GateId id,Points points){
        int i=(int)id;
        var grid=b._spatialSystem;
        if(grid==null||pathOwned[i]||sightOwned[i])throw new InvalidOperationException("passage already reserved");
        lanes[i].Handle=b._navigationSystem.AddCollider(points,true,true,true);
        pathOwned[i]=true;
        screens[i]=grid.AddShape(points,Grid.LineOfSightHeight.High,Grid.AirspaceClearance.LowAltitude,
            ColliderFlags.Static|ColliderFlags.IgnoredByFlying|ColliderFlags.IsEnvironmental);
        sightOwned[i]=true;
        var shape=grid.GetShape(screens[i]);
        shapePointers[i]=shape?.Pointer??IntPtr.Zero;
        if(shapePointers[i]==IntPtr.Zero)throw new InvalidOperationException("unconfirmed gate sight shape");
        grid.ClearCachedTargetsInRange();
    }
    void RemoveOwned(Battle b,int i){
        Exception error=null;
        if(pathOwned[i]){
            try{b._navigationSystem.RemoveCollider(lanes[i].Handle);pathOwned[i]=false;}
            catch(Exception fault){error=fault;}
        }
        if(sightOwned[i]){
            try{
                var grid=b._spatialSystem;
                if(shapePointers[i]!=IntPtr.Zero&&grid.GetShape(screens[i])?.Pointer!=shapePointers[i])
                    throw new InvalidOperationException("changed gate sight identity");
                grid.RemoveShape(screens[i]);sightOwned[i]=false;
                grid.ClearCachedTargetsInRange();
            }catch(Exception fault){error??=fault;}
        }
        if(error!=null)throw error;
    }
    internal void Release(Battle b){
        Suspended=true;
        if(b==null||b.Pointer!=instance)return;
        Exception problem=null;
        for(int i=0;i<2;i++){
            try{RemoveOwned(b,i);}catch(Exception e){problem??=e;}
        }
        if(problem!=null)throw new InvalidOperationException("gate cleanup",problem);
    }
    internal bool Witness(Battle b,GateId id,bool closed,long revision){
        if(Suspended||b==null||b.Pointer!=instance||!Enum.IsDefined(id))return false;
        var nav=b._navigationSystem;
        var grid=b._spatialSystem;
        int i=(int)id;
        if(nav==null||grid==null||nav.GetMeshRevision(NavMeshType.Ground)!=revision||
           pathOwned[i]!=closed||sightOwned[i]!=closed)return false;
        var r=Survey.Aperture(id).Blocker;
        float x=(r.Left+r.Right)*.5f,z=(r.North+r.South)*.5f;
        var a=id==GateId.West?V(x-24,z):V(x,z-24);
        var d=id==GateId.West?V(x+24,z):V(x,z+24);
        if(!nav.IsLegalPosition(a,NavMeshType.Ground)||!nav.IsLegalPosition(d,NavMeshType.Ground))return false;
        var end=nav.Raycast(a,d,0,false);
        float dx=end.X-d.X,dz=end.Y-d.Y,gap=dx*dx+dz*dz;
        if(!float.IsFinite(gap)||(closed?gap<9:gap>.01f))return false;
        if(closed){
            var surface=grid.GetShape(screens[i]);
            if(surface==null||surface.Pointer!=shapePointers[i]||!surface.Contains(V(x,z)))return false;
            var face=surface.TryCast<NativeShape>();
            return face!=null&&face.LosBlockType==Grid.LineOfSightHeight.High&&
                   (face.ColliderFlags&ColliderFlags.IgnoredByFlying)!=0;
        }
        // Opening is acknowledged only after both the mesh and the sight
        // broadphase release their own shapes. A reused ID must not be removed.
        return grid._shapeIdToNodeId!=null&&!grid._shapeIdToNodeId.ContainsKey(screens[i]);
    }
}

// Request fresh model extents at the moment the sill is armed. A large walker
// may clip the sweep even if its origin is outside the aperture. The broad query
// includes individual squad members and structures. Unreadable traffic vetoes.
internal sealed class Crossing {
    readonly Ids nearby=new();
    internal bool? Intersects(Battle b,GateBox box){
        var grid=b?._spatialSystem;
        if(grid==null)return null;
        float x=(box.Left+box.Right)*.5f,z=(box.North+box.South)*.5f;
        float a=box.Right-x,h=box.South-z,reach=MathF.Sqrt(a*a+h*h)+1.5f;
        nearby.Clear();
        var q=grid.QueryModelsOverlapCircle(new Vector2D{X=x,Y=z},reach,
                         Grid.SpatialModelType.Unit|Grid.SpatialModelType.Model|
                         Grid.SpatialModelType.Vehicle|Grid.SpatialModelType.Structure);
        if(q==SpatialQueryId.Invalid)return null;
        grid.ProcessQueryImmediately(q);
        grid.FillEntityIdsInto(q,nearby);
        for(int j=0;j<nearby.Count;j++){
            int id=nearby[j];
            if(!grid.TryGetPositionAndRadius(id,out var pos,out float radius))return null;
            if(box.Touches(pos.X,pos.Y,radius))return true;
        }
        return false;
    }
}
