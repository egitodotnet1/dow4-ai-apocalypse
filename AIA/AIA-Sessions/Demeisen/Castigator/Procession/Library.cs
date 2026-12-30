// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using KingArt.Data;
using KingArt.Dow.ArmyPainter;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace Demeisen.F30.Interior;

// The plugin carries identifiers and control code. Each handle belongs to this caller alone.
internal sealed class NativeHandle<T>:IDisposable where T:UnityEngine.Object
{
    AsyncOperationHandle<T> operation;
    bool owned;
    readonly string key;
    internal NativeHandle(string guid)
    {
        key=guid;
        operation=Addressables.LoadAssetAsync<T>((Il2CppSystem.String)guid);
        owned=true;
    }
    internal bool Ready
    {
        get
        {
            if(!owned||!operation.IsValid())throw new InvalidOperationException("Missing handle "+key);
            if(!operation.IsDone)return false;
            if(operation.Status!=AsyncOperationStatus.Succeeded||!operation.Result)
                throw new InvalidDataException("Unavailable reference "+key);
            return true;
        }
    }
    internal T Value=>Ready?operation.Result:throw new InvalidOperationException("Pending "+key);
    public void Dispose()
    {
        if(!owned)return;
        owned=false;
        if(operation.IsValid())Addressables.Release<T>(operation);
    }
}

internal sealed class Library : IDisposable
{
    internal const string Prefab="d591b5246e0f2af44b14e60de1be423f";
    internal const string Model="adm_tchpriestuniq_base";
    internal const string Config="11580f12ccb03ed4c90facf5fa8ee9f6";
    internal const string Walking="ae2bcc626007c9242965741a7578cffd";
    internal const string Resting="7401486f10b42ea4c853441326a64979";
    internal const string Alarm="eaaf8bef9cacdad4ab1c03667d851f7e";

    readonly NativeHandle<ModelData> data=new(Config);
    readonly List<IDisposable> locks=new();
    readonly NativeHandle<GameObject>[] bodies=new NativeHandle<GameObject>[3];
    readonly NativeHandle<ArmyPainterModelData>[] paints=new NativeHandle<ArmyPainterModelData>[3];
    NativeHandle<AnimationClip> moving,idle,alert;
    NativeHandle<GameObject> prefab;
    bool issued,ready,disposed;
    internal AnimationClip Move=>moving.Value;
    internal AnimationClip Idle=>idle.Value;
    internal AnimationClip Alert=>alert.Value;
    internal float TravelSpeed=>data.Value.Animations.Movement.Run.Speed;

    NativeHandle<T> Acquire<T>(string guid) where T:UnityEngine.Object
    {
        var owned=new NativeHandle<T>(guid);
        locks.Add(owned);
        return owned;
    }

    void Request()
    {
        var model=data.Value;
        if(model.PuppetPrefab.AssetGUID!=Prefab||
           model.Animations.Movement.Run.Animation.AssetGUID!=Walking||
           model.Animations.Standing.Idles.DefaultIdle.AssetGUID!=Resting||
           model.Animations.Standing.Idles.CombatIdle.AssetGUID!=Alarm||
           Math.Abs(TravelSpeed-5.5f)>.001f)
            throw new InvalidDataException("Recheck installed Mechanicus references");
        prefab=Acquire<GameObject>(Prefab);
        moving=Acquire<AnimationClip>(Walking);
        idle=Acquire<AnimationClip>(Resting);
        alert=Acquire<AnimationClip>(Alarm);
        for(int i=0;i<3;i++)
        {
            bodies[i]=Acquire<GameObject>(Selection.Body[i]);
            int match=Array.IndexOf(Selection.Paint,Selection.Paint[i]);
            paints[i]=match<i?paints[match]:Acquire<ArmyPainterModelData>(Selection.Paint[i]);
        }
        issued=true;
    }

    internal bool Poll()
    {
        if(disposed)throw new ObjectDisposedException(nameof(Library));
        if(ready)return true;
        if(!data.Ready)return false;
        if(!issued){Request();return false;}
        if(!(moving.Ready&&idle.Ready&&alert.Ready&&prefab.Ready))return false;
        for(int i=0;i<3;i++)if(!(bodies[i].Ready&&paints[i].Ready))return false;
        if(prefab.Value.name!=Model||!(Move.length>0&&Idle.length>0&&Alert.length>0))
            throw new InvalidDataException("Native references incomplete");
        ready=true;
        return true;
    }

    internal Mesh Shape(int tier)
    {
        var body=bodies[tier].Value;
        if(body.name!=Selection.PrefabLabel[tier])throw new InvalidDataException("Different silhouette");
        var visual=body.GetComponent<SkinnedMeshRenderer>();
        var mesh=visual?visual.sharedMesh:null;
        if(!mesh||mesh.name!=Selection.MeshLabel[tier]||mesh.vertexCount!=Selection.Vertices[tier]||
           mesh.subMeshCount!=1||mesh.GetIndexCount(0)!=3*Selection.Triangles[tier]||
           mesh.bindposeCount!=Selection.Bind[tier].Length)
            throw new InvalidDataException("Different skin at level "+tier);
        return mesh;
    }

    internal Material Colour(int tier)
    {
        var material=paints[tier].Value.SourceMaterial;
        if(!material||!material.shader||!material.shader.isSupported)
            throw new InvalidDataException("No supported Mechanicus finish");
        foreach(string channel in new[]{"_BaseColorMap","_NormalMap","_MaskMap"})
            if(!material.HasProperty(channel)||!material.GetTexture(channel))
                throw new InvalidDataException("Missing channel "+channel);
        return material;
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        List<Exception> issues=null;
        for(int i=locks.Count-1;i>=-1;i--)
        {
            try
            {
                if(i<0)data.Dispose();else locks[i].Dispose();
            }
            catch(Exception e){(issues??=new()).Add(e);}
        }
        locks.Clear();
        if(issues!=null)throw new AggregateException("Asset release",issues);
    }
}
