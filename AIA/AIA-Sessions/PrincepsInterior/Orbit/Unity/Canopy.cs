using System;
using UnityEngine;
using UnityEngine.Rendering;
using Princeps.Transit;
using static Princeps.Sunreach.Metric;
using N=System.Numerics;
using static System.MathF;

namespace Princeps.Sunreach;

internal sealed partial class LandingCraft
{
    Mesh packForm,packBuckle;
    Transform pack,parachute;

    Transform Wearable(string name)
    {
        var part=Item(null,name);
        part.gameObject.layer=root.gameObject.layer;
        part.gameObject.SetActive(false);
        return part;
    }

    void Skin(Transform node,Mesh geometry,int finish)
    {
        var item=node.gameObject;
        item.AddComponent<MeshFilter>().sharedMesh=geometry;
        var renderer=item.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=surface[finish];
        renderer.shadowCastingMode=ShadowCastingMode.TwoSided;
        renderer.allowOcclusionWhenDynamic=false;
    }

    void Fit()
    {
        pack=Wearable("Grav chute");
        for(int i=0;i<2;i++)
        {
            var child=Item(pack,"Harness "+i);
            child.localPosition=new Vector3(2.158f,-3.311f,2.85f);
            Skin(child,i==0?packForm:packBuckle,i==0?7:0);
        }
        pack.localScale=new Vector3(.682f,.682f,.682f);
        parachute=Wearable("Vented canopy");
        var shape=new Rigging();
        var cloth=new Mesh();
        cloth.name="Gores and suspension";
        cloth.hideFlags=HideFlags.HideAndDontSave;
        parts.Add(cloth);
        int n=shape.Points.Count;
        var positions=new Vector3[n];
        var normals=new Vector3[n];
        var uv=new Vector2[n];
        var detail=new Vector2[n];
        for(int i=0;i<n;i++)
        {
            var t=shape.Coordinates[i];
            positions[i]=Point(shape.Points[i]);
            normals[i]=Point(shape.Normals[i]);
            uv[i]=new Vector2(t.X,t.Y);
            detail[i]=new Vector2(positions[i].x,positions[i].y+positions[i].z)*.75f;
        }
        cloth.vertices=positions;cloth.normals=normals;
        cloth.uv=uv;cloth.uv2=detail;
        cloth.triangles=shape.Indices.ToArray();
        cloth.RecalculateBounds();
        cloth.RecalculateTangents();
        cloth.UploadMeshData(true);
        Skin(parachute,cloth,0);
        FitJumpers(cloth);
    }

    Transform squadCanopy,squadPack;
    void FitJumpers(Mesh cloth)
    {
        squadCanopy=Wearable("Drop section suspension");
        Skin(squadCanopy,cloth,0);
        squadPack=Wearable("Drop section harness");
        for(int k=0;k<2;k++)
        {
            var p=Item(squadPack,"Buckle "+k);
            p.localPosition=new Vector3(2.158f,-3.311f,2.85f);
            Skin(p,k==0?packForm:packBuckle,k==0?7:0);
        }
        squadPack.localScale=new Vector3(.682f,.682f,.682f);
    }

    internal void RigPassenger(Airlift lift,bool visible)
    {
        if(!visible||lift.InAir==null)
        {
            if(squadCanopy&&squadCanopy.gameObject.activeSelf)squadCanopy.gameObject.SetActive(false);
            if(squadPack&&squadPack.gameObject.activeSelf)squadPack.gameObject.SetActive(false);
            return;
        }
        if(!pack)Fit();
        ref readonly var jump=ref lift.Jump;
        var shape=lift.Suspension;
        var bearing=lift.JumpOrientation;
        var stem=jump.Feet+shape.Stem;
        var u=N.Vector3.Transform(N.Vector3.UnitZ,bearing);
        squadPack.SetPositionAndRotation(Point(stem-u*.219f-N.Vector3.UnitY*.055f),
                Spin(bearing*N.Quaternion.CreateFromAxisAngle(N.Vector3.UnitY,PI*.5f)));
        if(!squadPack.gameObject.activeSelf)squadPack.gameObject.SetActive(true);
        bool show=jump.Inflation>.025f;
        if(show)
        {
            squadCanopy.SetPositionAndRotation(Point(stem),Spin(shape.Turn));
            squadCanopy.localScale=Point(shape.Scale);
        }
        if(squadCanopy.gameObject.activeSelf!=show)squadCanopy.gameObject.SetActive(show);
    }

    internal void Rig(Journey passenger)
    {
        bool equipped=passenger!=null&&!passenger.Dead&&!passenger.Driving;
        bool carried=equipped&&(passenger.Pack||passenger.Man.Parachute);
        if(!carried)
        {
            if(pack&&pack.gameObject.activeSelf)pack.gameObject.SetActive(false);
            if(parachute&&parachute.gameObject.activeSelf)parachute.gameObject.SetActive(false);
            return;
        }
        if(!pack)Fit();
        var p=passenger.Man;
        bool show=p.Inflation>.025f;
        if(parachute.gameObject.activeSelf!=show)parachute.gameObject.SetActive(show);
        bool display=p.View.Shoulder;
        if(pack.gameObject.activeSelf!=display)pack.gameObject.SetActive(display);
        var spin=passenger.Rotation*N.Quaternion.CreateFromAxisAngle(N.Vector3.UnitY,p.Heading*PI/180);
        var spine=passenger.Feet+passenger.Axis(N.Vector3.UnitY)*(p.Height*.767f);
        if(display)
            pack.SetPositionAndRotation(Point(spine-N.Vector3.Transform(N.Vector3.UnitZ,spin)*.219f-passenger.Axis(N.Vector3.UnitY)*.055f),
                 Spin(spin*N.Quaternion.CreateFromAxisAngle(N.Vector3.UnitY,PI*.5f)));
        if(!show)return;
        var velocity=p.Speed;
        float roll=ClampSlope(velocity.X)*.103f+.016f*Sin(p.Age*2.12f);
        float lean=-ClampSlope(velocity.Z)*.103f+.017f*Sin(p.Age*1.38f);
        var bank=N.Quaternion.CreateFromYawPitchRoll(0,lean,roll);
        parachute.SetPositionAndRotation(Point(spine),Spin(bank*spin));
        float t=p.Inflation;
        float span=.055f+.945f*t*t*(3-2*t);
        float height=.225f+.775f*Sqrt(t)+.093f*Sin(PI*t);
        parachute.localScale=new Vector3(span,height,span);
    }
    static float ClampSlope(float x)=>Math.Clamp(x/11,-1,1);
}
