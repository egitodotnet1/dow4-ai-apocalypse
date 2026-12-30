using System.Collections.Generic;
using Princeps.Field;
using UnityEngine;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

internal sealed partial class Puppet
{
    readonly Transform shroud,stock;
    readonly LostWeapon contactProfile;
    internal LostWeapon ContactProfile=>contactProfile;
    float nextStock;

    static IEnumerable<V> Exterior(Furniture receiver,Furniture front,Furniture butt,Furniture box,Furniture handle)
    {
        var ready=Exchange.Pose(0,0);
        foreach(var p in receiver.Points)yield return p.Position;
        foreach(var p in front.Points)yield return p.Position;
        foreach(var p in butt.Points)yield return p.Position;
        foreach(var p in box.Points)yield return ready.Magazine.Apply(p.Position);
        foreach(var p in handle.Points)yield return ready.Handle.Apply(p.Position);
    }

    // Use the same closed action, family of materials, mesh data and footprint
    // when the rifle is recovered from a fallen ally. Keep the live bones alone.
    internal GameObject DisplayRifle(Objects owned,Transform drop)
    {
        var root=owned.Make("Exitus",Layer);
        root.transform.SetParent(drop,false);
        void Share(Transform part,Link at)
        {
            var view=owned.Make("Exitus hardware",Layer);
            view.transform.SetParent(root.transform,false);
            view.transform.localPosition=at.Shift.U();
            view.transform.localRotation=at.Turn.U();
            view.AddComponent<MeshFilter>().sharedMesh=part.GetComponent<MeshFilter>().sharedMesh;
            var draw=view.AddComponent<MeshRenderer>();
            draw.sharedMaterials=part.GetComponent<MeshRenderer>().sharedMaterials;
            draw.renderingLayerMask=InfantryLayer;
        }
        Share(sights.transform,Link.Neutral);
        Share(shroud,Link.Neutral);
        Share(stock,Link.Neutral);
        var seat=Exchange.Pose(0,0);
        Share(magazine,seat.Magazine);
        Share(bolt,seat.Handle);
        return root;
    }
}
