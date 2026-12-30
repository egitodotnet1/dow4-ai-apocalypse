using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Princeps.Field;

namespace Princeps.Ground;

// Both rigid pieces use the same opaque HDRP weapon material and atlas as the
// parent rig. Nothing is detached from the battle's copy of the weapon.
internal sealed class PowerParts
{
    readonly Transform cell;
    readonly List<Vertex> profile;
    readonly GameObject[] parts;
    readonly bool plasma;
    readonly Vector3 attachment;
    int currentLayer;
    float report;
    bool moving;

    internal PowerParts(Objects owned,Transform anchor,PowerCell cut,Material alloy,int layer)
    {
        plasma=cut.Ion;
        if(Record.Inspect)profile=cut.Battery;
        attachment=cut.Pivot.U();
        currentLayer=layer;
        var lip=Surface("cell socket lip",cut.Fixed,owned,anchor,alloy,layer);
        var pack=Surface(plasma?"plasma flask":"las pack",cut.Battery,owned,anchor,alloy,layer);
        cell=pack.transform;
        var well=Puppet.Sight(owned,layer,anchor,Furniture.Contacts(plasma,false),"power socket");
        var cap=Puppet.Sight(owned,layer,cell,Furniture.Contacts(plasma,true),"removable terminals");
        parts=new[]{pack,lip,well,cap};
        Record.Event("cell",$"plasma={plasma} divided={cut.DonorFaces} seam={cut.SectionEdges} loss={cut.AreaError:E3}");
    }

    static GameObject Surface(string name,List<Vertex> vertices,Objects owned,Transform parent,Material alloy,int layer)
    {
        int n=vertices.Count;
        var points=new Vector3[n];
        var normals=new Vector3[n];
        var texture=new Vector2[n];
        var triangles=new int[n];
        for(int i=0;i<n;i++)
        {
            var v=vertices[i];
            points[i]=v.Point.U();
            normals[i]=v.Normal.U();
            texture[i]=new(v.UV.X,v.UV.Y);
            triangles[i]=i;
        }
        var mesh=owned.Keep(new Mesh());
        mesh.name=name;
        mesh.vertices=points;mesh.uv=texture;mesh.normals=normals;
        mesh.subMeshCount=1;
        Il2CppStructArray<int> indices=triangles;
        mesh.SetTriangles(indices,0,false);
        mesh.RecalculateBounds();mesh.RecalculateTangents();
        var part=owned.Make(name,layer);
        part.transform.SetParent(parent,false);
        part.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=part.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=alloy;
        renderer.renderingLayerMask=Puppet.InfantryLayer;
        renderer.shadowCastingMode=ShadowCastingMode.Off;
        return part;
    }

    // In a private capture, project the fitted mesh through the recorded view.
    // Sample the basis from the live transform to include the rig scale and turn.
    float Margin(Lens view)
    {
        var origin=cell.TransformPoint(Vector3.zero);
        var x=(cell.TransformPoint(Vector3.right)-origin).N();
        var y=(cell.TransformPoint(Vector3.up)-origin).N();
        var z=(cell.TransformPoint(Vector3.forward)-origin).N();
        var delta=origin.N()-view.Position;
        var inverse=System.Numerics.Quaternion.Inverse(view.Rotation);
        float tan=MathF.Tan(view.Fov*Runner.Rad*.5f),edge=.5f;
        float aspect=Screen.width/(float)Math.Max(1,Screen.height);
        foreach(var v in profile)
        {
            var p=v.Point;
            var q=System.Numerics.Vector3.Transform(delta+x*p.X+y*p.Y+z*p.Z,inverse);
            if(q.Z<=.03f)return -1;
            edge=Math.Min(edge,.5f-.5f*Math.Max(Math.Abs(q.Y),Math.Abs(q.X)/aspect)/(q.Z*tan));
        }
        return edge;
    }

    internal void Pose(Runner runner,int layer,Transform hand,Vector3 handRest)
    {
        if(currentLayer!=layer)
        {
            currentLayer=layer;
            foreach(var part in parts)part.layer=layer;
        }
        if(!moving && !runner.Servicing)return;
        var pose=runner.CellPose;
        cell.localPosition=pose.Cell.Shift.U();
        cell.localRotation=pose.Cell.Turn.U();
        moving=runner.Servicing;
        if(Record.Inspect && (Time.unscaledTime>=report || !moving))
        {
            report=Time.unscaledTime+.058f;
            Vector3 connection=cell.TransformPoint(attachment);
            float distance=Vector3.Distance(connection,cell.parent.TransformPoint(attachment));
            var joint=attachment+new Vector3(plasma?-.074f:-.061f,-.036f,-.014f);
            float error=hand?Vector3.Distance(cell.TransformPoint(joint),hand.TransformPoint(handRest)):-1;
            Record.Event("cellPose",FormattableString.Invariant(
                $"gun={runner.Gun} t={runner.Reload:0.000} moving={moving} rounds={runner.Rounds} hand={pose.Touch:0.000} distance={distance:0.0000} gap={error:0.0000} margin={Margin(runner.View):0.0000} shift={pose.Cell.Shift} grip={pose.Hand}"));
        }
    }
}
