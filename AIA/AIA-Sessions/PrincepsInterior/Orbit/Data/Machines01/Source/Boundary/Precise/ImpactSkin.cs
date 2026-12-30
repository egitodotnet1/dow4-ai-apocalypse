using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace Princeps.Transit;

// Load once for each distinct model. Immutable after construction. The skin
// keeps positions and bounds only. Any number of poses can share these arrays.
public sealed class ImpactSkin
{
    internal readonly ImpactTree[] Trees;
    public Machine Kind {get;}
    public int Triangles {get;}
    public int ArrayBytes {get;}

    ImpactSkin(Machine kind,List<ImpactTree> payload)
    {
        Kind=kind;
        Trees=payload.ToArray();
        bool hull=false;
        foreach (var tree in Trees)
        {
            if (tree.Joint==0) hull=true;
            ArrayBytes+=tree.Bytes;
            Triangles+=tree.Count;
        }
        if (!hull || Trees.Length is <1 or >80 || Triangles>180000)
            throw new InvalidDataException("Vehicle surface");
    }

    internal static ImpactSkin FromLighter(TransportData.SpanGroup[] groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        if (groups.Length is <16 or >64) throw new InvalidDataException("Airframe parts");
        var parts=new List<ImpactTree>(groups.Length);
        int count=0;
        foreach (var g in groups)
        {
            // The march-distance mesh is another LOD of these same faces.
            if (g.Finish==8) continue;
            var pos=g.Vertices;
            var ix=g.Faces;
            if (g.Group is <0 or >16 || pos.Length%8!=0 || ix.Length%3!=0 ||
                (count+=ix.Length/3)>100000) throw new InvalidDataException("Airframe surface");
            Vector3 Point(int i)
            {
                int k=checked(ix[i]*8);
                return new(pos[k],pos[k+1],pos[k+2]);
            }
            var faces=new Facet[ix.Length/3];
            for (int i=0;i<faces.Length;i++)
                faces[i]=new Facet(Point(3*i),Point(3*i+1),Point(3*i+2));
            parts.Add(new ImpactTree(g.Group,faces));
        }
        return new ImpactSkin(Machine.Valkyrie,parts);
    }

    // The caller owns the stream. Shell.Read validates the format and all
    // section bounds. Textures and normals are immediately released.
    public static ImpactSkin FromKit(Machine kind,Stream data)
    {
        ArgumentNullException.ThrowIfNull(data);
        int key=kind switch
        {
            Machine.Baneblade=>0, Machine.KillBursta=>1, Machine.Deffkopta=>2,
            Machine.Warkopta=>3, _=>throw new ArgumentException("Use FromLighter")
        };
        var builder=new Builder(key>=2);
        Shell.Read(data,key,builder);
        return new ImpactSkin(kind,builder.Trees);
    }

    sealed class Builder : Shell.IBuilder
    {
        readonly bool aircraft;
        internal readonly List<ImpactTree> Trees=new();
        Vector3[] xyz;
        internal Builder(bool air) { aircraft=air; }

        public void Texture(int id,int width,int height,bool linear,int levels,byte[] blocks) { }
        public void Surface(int id,int pigment,int normal,int belt) { }
        public void Begin(int joint,Vector3[] positions,Vector3[] normals,Vector2[] uv,int sections) => xyz=positions;
        public void End(int joint) => xyz=null;
        public void Batch(int joint,int index,int material,int[] ix)
        {
            if (aircraft && joint==RotorMotion.Pilot) return;
            if (aircraft ? (joint!=0 && (joint<18 || joint>24)) : joint>=18)
                throw new InvalidDataException("Unknown articulated group");
            var faces=new Facet[ix.Length/3];
            for (int i=0;i<faces.Length;i++)
                faces[i]=new Facet(xyz[ix[3*i]],xyz[ix[3*i+1]],xyz[ix[3*i+2]]);
            Trees.Add(new ImpactTree(joint,faces));
        }
    }
}
