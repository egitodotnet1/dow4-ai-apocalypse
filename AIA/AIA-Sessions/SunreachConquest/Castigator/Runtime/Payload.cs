// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Demeisen.F30.Rig;

internal sealed class Part
{
    internal readonly string File,Hash;
    internal readonly int Vertices,Triangles;
    internal readonly int[] IndexCounts,Materials;
    internal readonly string EdgeFile,EdgeHash;
    internal readonly int EdgeStart,EdgeCount;

    internal Part(string folder,int id,JsonElement row,int tier,SurfaceTable table)
    {
        string name=Files.Text(row,"file");
        Validate.Require(name==$"Body{id:00}.mkskin","Unexpected body name");
        File=Files.Inside(folder,name);
        Hash=Files.Hash(row,"sha");
        Validate.Require(new FileInfo(File).Length==Files.Number(row,"size",1,81_000_000),"File size");
        Vertices=Files.Number(row,"vertices",3,1000000);
        Triangles=Files.Number(row,"triangles",1,2000000);
        var slots=row.GetProperty("slots");
        int n=slots.GetArrayLength();
        Validate.Require(n>=1 && n<=256,"Skin submeshes");
        IndexCounts=new int[n];
        Materials=new int[n];
        int vertex=0, index=0;
        for(int i=0;i<n;++i)
        {
            JsonElement slot=slots[i];
            Files.Number(slot,"slot",i,i);
            Files.Number(slot,"firstIndex",index,index);
            Files.Number(slot,"firstVertex",vertex,vertex);
            int count=Files.Number(slot,"vertices",3,Vertices-vertex);
            int span=Files.Number(slot,"indices",3,Triangles*3-index);
            Validate.Require(span%3==0,"Slot split");
            IndexCounts[i]=span;
            int material=Files.Number(slot,"material",0,table.Levels[tier].Length-1);
            Materials[i]=table.Levels[tier][material];
            Validate.Require(Files.Text(slot,"finish")==table.Finishes[Materials[i]].Name,"Material alignment");
            if(slot.GetProperty("honed").GetBoolean())
            {
                var edge=slot.GetProperty("edgeMask");
                Validate.Require(EdgeFile==null && table.Finishes[Materials[i]].Name=="source","Unexpected mask");
                EdgeFile=Files.Inside(folder,Files.Text(edge,"file"));
                EdgeHash=Files.Hash(edge,"sha");
                EdgeCount=Files.Number(edge,"count",count,count);
                EdgeStart=Files.Number(edge,"start",vertex,vertex);
                Validate.Require(new FileInfo(EdgeFile).Length==12L*EdgeCount,"Edge channel count");
            }
            vertex+=count; index+=span;
        }
        Validate.Require(vertex==Vertices && index==Triangles*3,"Incomplete body");
    }

    internal byte[] EdgeBytes()
    {
        if (EdgeFile==null) throw new InvalidOperationException("No edge channel");
        return Skins.ReadFile(EdgeFile,EdgeHash,12*EdgeCount,12*EdgeCount);
    }

    internal SkinSummary Inspect(Machine machine)
    {
        var s=Skins.Check(File,Hash,machine);
        Validate.Require(s.Vertices==Vertices && s.Faces==Triangles && s.Slots==Materials.Length &&
            s.Counts.AsSpan().SequenceEqual(IndexCounts),"Rig readback");
        return s;
    }
}

internal sealed class Payload
{
    internal const string Identity="AIA.F30.ImperialCastigator";
    internal readonly Machine Skeleton;
    internal readonly SurfaceTable Table;
    internal readonly Part[][] Levels=new Part[3][];
    internal readonly int[] Markers;
    internal readonly string Hash;

    static string Subfolder(string path,string name)
    {
        string folder=Path.Combine(path,name);
        Validate.Require(Directory.Exists(folder) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint)==0,
            "Unavailable payload group");
        return folder;
    }

    internal Payload(string root,string hash)
    {
        Validate.Require(Directory.Exists(root) && Path.IsPathFullyQualified(root) &&
            (File.GetAttributes(root)&FileAttributes.ReparsePoint)==0,"Payload location");
        using var doc=Files.Read(root,"Assembly.json",hash);
        var spec=doc.RootElement;
        Files.Number(spec,"version",1,1);
        Validate.Require(Files.Text(spec,"id")==Identity && Files.Text(spec,"faction")=="Guard" &&
              Files.Text(spec,"mode")=="Conquest" && !spec.GetProperty("pilotEnabled").GetBoolean() &&
              spec.GetProperty("height").GetDouble()==120 && Files.Hash(spec,"palette")==Machine.Palette,
              "F30 review only");
        Hash=hash;
        Skeleton=Machine.Load(Files.Inside(root,"Controls.f30"),Files.Hash(spec,"bank"));
        var check=Files.Number(spec,"crewRoom",251,251);
        Validate.Require(check==Skeleton.Slot("Procession.Room"),"Crew room");
        Table=new SurfaceTable(Subfolder(root,"Surfaces"),Files.Hash(spec,"materials"));
        Markers=ReadMarkers(root,spec);
        ReadLevels(root,spec);
    }

    int[] ReadMarkers(string folder,JsonElement spec)
    {
        using var rig=Files.Read(folder,"Rig.json",Machine.Palette);
        var labels=rig.RootElement.GetProperty("labels");
        var parents=rig.RootElement.GetProperty("parents");
        Validate.Require(labels.GetArrayLength()==Skeleton.Joints && parents.GetArrayLength()==Skeleton.Joints,
            "Joint population");
        for(int i=0;i<Skeleton.Joints;++i)
            Validate.Require(labels[i].GetString()==Skeleton.Label(i) && parents[i].GetInt32()==Skeleton.Parent(i),
                "Joint identity");
        var control=Files.Hash(spec,"sockets");
        using var map=Files.Read(folder,"Mounts.json",Files.Hash(spec,"mounts"));
        using var sockets=Files.Read(folder,"Sockets.json",control);
        var m=map.RootElement;
        var original=sockets.RootElement;
        Validate.Require(Files.Hash(m,"rig")==Machine.Palette && Files.Hash(m,"sockets")==control &&
            Files.Text(original,"model")=="F30" && Files.Text(original,"defaultControl")=="RTS" &&
            !original.GetProperty("pilotEnabled").GetBoolean() && !m.GetProperty("pilotEnabled").GetBoolean(),
            "Optional piloting unavailable");
        var rows=m.GetProperty("mapping");
        Validate.Require(rows.GetArrayLength()==104 && original.GetProperty("anchors").GetArrayLength()==70,
            "Attachment count");
        int[] result=new int[rows.GetArrayLength()];
        var used=new HashSet<int>();
        for(int i=0;i<result.Length;++i)
        {
            int joint=Files.Number(rows[i],"slot",0,Skeleton.Joints-1);
            Validate.Require(used.Add(joint) && Skeleton.Label(joint)==Files.Text(rows[i],"name") &&
                Files.Text(rows[i],"alias")=="AIA_"+joint && Skeleton.Parent(joint)==rows[i].GetProperty("parent").GetInt32(),
                "Mount alignment");
            result[i]=joint;
        }
        return result;
    }

    void ReadLevels(string root,JsonElement spec)
    {
        var tiers=spec.GetProperty("levels");
        Validate.Require(tiers.GetArrayLength()==3,"Detail count");
        for(int i=0;i<3;++i)
        {
            string folder=Subfolder(root,"L"+i);
            var row=tiers[i];
            Files.Number(row,"level",i,i);
            using var doc=Files.Read(folder,"Hull.json",Files.Hash(row,"manifest"));
            var hull=doc.RootElement;
            Files.Number(hull,"tier",i,i);
            Validate.Require(Files.Text(hull,"model")=="F30" && Files.Text(hull,"faction")=="Guard" &&
                Files.Hash(hull,"palette")==Machine.Palette && Files.Hash(hull,"inputShell")==Table.Sources[i],
                "Unexpected hull");
            var batches=hull.GetProperty("batches");
            int n=Files.Number(row,"batches",1,8);
            Validate.Require(n==batches.GetArrayLength(),"Batch size");
            int vertices=0,triangles=0,masks=0;
            Levels[i]=new Part[n];
            for(int j=0;j<n;++j)
            {
                var part=Levels[i][j]=new Part(folder,j,batches[j],i,Table);
                vertices+=part.Vertices;
                triangles+=part.Triangles;
                masks+=part.EdgeFile==null?0:1;
            }
            Files.Number(row,"vertices",vertices,vertices);
            Files.Number(row,"triangles",triangles,triangles);
            Validate.Require(masks==1,"Missing claw control");
        }
    }
}
