// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using UnityEngine;
namespace Demeisen.F30.Interior;

public enum AisleDetail { Normal, Intermediate, Low }
public readonly record struct StationReport(string State,double Seconds,double Position,double Facing,
    double Distance,int Arrivals,int Steps,int Detail,int Changes,bool Visible,int AnimatedJoints,
    float LargestNativeAngle,float SkullHeight,float TipResidual,float MountResidual,int Fires,int Hits);

// An explicit per-hull attachment. No process hooks, scene search, orders to map units or faction changes.
public sealed class Attendant:IDisposable
{
    const string Palette="a49ca5bac1145aeaed26288b5aabb6c037f90dc11e840d080d1b617c35193e7f";
    readonly Transform deck,owner;
    internal readonly Duty Watch=new();
    Course course=>Watch.Route;
    Stride stride=>Watch.Feet;
    readonly Library source;
    readonly Wardrobe skin=new();
    bool disposed;
    int changes,level=-1;
    float maxMount,wait;
    float largestNative;
    Posture posture;
    SkinnedMeshRenderer renderer;

    public Attendant(Transform hull,Transform room,string paletteHash)
    {
        if(!hull||!room||hull.name!="AIA.F30.ImperialCastigator"||paletteHash!=Palette)
            throw new ArgumentException("Requires the matching private F30");
        owner=hull;
        deck=room;
        if(!Bound())throw new InvalidOperationException("Missing calibrated deck");
        source=new Library();
    }

    bool Bound()
    {
        return owner&&deck&&deck.IsChildOf(owner)&&deck.name=="AIA_251"&&deck.parent&&
            deck.parent.name=="AIA_6"&&
            (deck.localPosition-new Vector3(20.4975f,78.772f,0)).sqrMagnitude<.000004f&&
            Quaternion.Angle(deck.localRotation,Quaternion.identity)<.1f;
    }

    public bool MoveTo(double metresAlongDeck)=>!disposed&&course.Order(metresAlongDeck);
    public void Stop(){if(!disposed)course.Stop();}
    public void Patrol(){if(!disposed)course.Resume();}
    public void Fired(){if(!disposed)Watch.Fired();}
    public void Impact(float intensity){if(!disposed)Watch.Impact(intensity);}

    bool Prepare(int tier,float seconds)
    {
        wait+=seconds;
        if(wait>30)throw new TimeoutException("Native visual preparation");
        if(!source.Poll())return false;
        if(!skin.Ready)
        {
            skin.Attach(deck,source);
            posture=new Posture(source,skin.Root);
        }
        if(skin.Root.parent!=deck)throw new InvalidOperationException("Lost crew");
        renderer=skin.Wear(tier);
        int current=Stride.Level(renderer.sharedMesh.vertexCount);
        if(current!=tier*2)throw new InvalidDataException("Wrong crew tier");
        if(level>=0&&level!=current)++changes;
        level=current;
        wait=0;
        return true;
    }

    public StationReport Frame(float deltaSeconds,float heat,AisleDetail tier,bool visible)
    {
        if(disposed)throw new ObjectDisposedException(nameof(Attendant));
        try
        {
            if(visible)Watch.Advance(deltaSeconds,heat);
            return Present(deltaSeconds,tier,visible);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal StationReport Present(float deltaSeconds,AisleDetail tier,bool visible)
    {
        if(disposed)throw new ObjectDisposedException(nameof(Attendant));
        try
        {
            if(!visible||!Bound()||!deck.gameObject.activeInHierarchy)
            {
                Dispose();
                return Report("released",false);
            }
            int lod=(int)tier;
            if(lod<0||lod>2)throw new ArgumentOutOfRangeException(nameof(tier));
            if(!float.IsFinite(deltaSeconds)||deltaSeconds<0)
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            if(!Prepare(lod,deltaSeconds))return Report("preparing",false);
            posture.Place(course,stride,level);
            largestNative=Math.Max(largestNative,posture.LastNativeAngle);
            var current=course.Display;
            Vector3 expected=new Vector3(0,0,(float)current.Z)+
                Quaternion.AngleAxis((float)current.Yaw,Vector3.up)*Posture.ToUnity(Articulation.Body(current));
            float error=Vector3.Distance(deck.InverseTransformPoint(skin.Root.position),expected);
            if(!float.IsFinite(error)||error>.005f)
                throw new InvalidDataException("Actor drift from moving room");
            maxMount=Math.Max(maxMount,error);
            skin.Show();
            return Report(current.Task.ToString(),renderer.isVisible);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    StationReport Report(string state,bool shown)
    {
        var mark=course.Display;
        return new StationReport(state,mark.Elapsed,mark.Z,mark.Yaw,mark.Travel,mark.Arrivals,
            stride.Swings,level,changes,shown,posture?.Addressed??0,largestNative,posture?.LastServoHeight??0,
            posture?.MaxPlantResidual??0,maxMount,Watch.Fires,Watch.Hits);
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        try {posture?.Release();}
        finally
        {
            try {skin.Dispose();}
            finally {source.Dispose();}
        }
    }
}
