using System;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using U=UnityEngine.Object;

namespace Princeps.Transit;

public sealed class RailExposure : IDisposable
{
    public const string Key=RailBank.Key;
    readonly RailProjection shot;
    readonly RailSurface broadside,volume;
    readonly Il2CppStructArray<byte> portBytes,stripBytes;
    bool disposed;
    int painted;
    public Texture2D Ports{get;}
    public Texture2D Reflection{get;}
    public ReadOnlySpan<byte> PortPixels=>shot.Bank.PortPixels;
    public ReadOnlySpan<byte> ReflectionPixels=>shot.Bank.ReflectionPixels;
    public int SourceFrame=>shot.Bank.SourceFrame;
    public float Strength=>shot.Bank.Strength;
    public float Age=>shot.Bank.Age;
    public bool NewRound=>shot.Bank.NewRound;
    public bool Active=>!disposed&&shot.Bank.Active;
    public bool Emitting=>Active&&shot.Emitting;
    public int Evaluations=>shot.Evaluations;
    public RailTone Tone=>shot.Tone;

    static RailProjection Open(Func<string,Stream> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        using var input=load(Key);
        return new RailProjection(new RailBank(input));
    }
    public RailExposure(Transform parent,int layer,uint mask,Func<string,Stream> load,bool uploadPorts=false)
        :this(parent,layer,mask,Open(load),uploadPorts){}

    // Take ownership only after the worker publishes its cleared result.
    // No worker can render or warm the projection again after this transfer.
    internal RailExposure(Transform parent,int layer,uint mask,RailProjection prepared,bool uploadPorts=false)
    {
        if(!parent||layer is <0 or >31)throw new ArgumentException("Railgun presentation root");
        ArgumentNullException.ThrowIfNull(prepared);
        shot=prepared;
        shot.Clear();
        try
        {
            var shader=Shader.Find("HDRP/Lit");
            if(!shader||!shader.isSupported||QualitySettings.activeColorSpace!=ColorSpace.Linear||
               !SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf))
                throw new InvalidDataException("Unsupported optical format");
            if(uploadPorts)
            {
                Ports=RailSurface.Texture("Rail apertures",RailBank.PortWidth,RailBank.PortHeight,false);
                Reflection=RailSurface.Texture("Rail housing",RailBank.StripLength,1,false);
                portBytes=new Il2CppStructArray<byte>(RailBank.PortWidth*RailBank.PortHeight*4);
                stripBytes=new Il2CppStructArray<byte>(RailBank.StripLength*4);
            }
            broadside=new RailSurface(shader,parent,layer,mask,true);
            volume=new RailSurface(shader,parent,layer,mask,false);
        }
        catch{Dispose();throw;}
    }
    // True includes charge frames and off-screen air. The caller should
    // still drive the apertures on the recoiling tube for these frames.
    public bool Tick(in RailExposurePose pose,bool low=false)
    {
        if(disposed)return false;
        try
        {
            if(!shot.Tick(pose,low)){Clear();return false;}
            if(Ports&&painted!=SourceFrame)
            {
                RailProjection.RGB(PortPixels,portBytes.AsSpan());
                RailProjection.RGB(ReflectionPixels,stripBytes.AsSpan());
                RailSurface.Upload(Ports,portBytes);
                RailSurface.Upload(Reflection,stripBytes);
                painted=SourceFrame;
            }
            if(Emitting&&shot.Plate)broadside.Present(shot,pose);
            else broadside.Hide();
            if(Emitting&&!shot.Plate)volume.Present(shot,pose);
            else volume.Hide();
            return true;
        }
        catch{Clear();throw;}
    }
    public void Clear()
    {
        if(disposed)return;
        shot?.Clear();
        broadside?.Hide();volume?.Hide();
        if(painted!=0)
        {
            painted=0;
            portBytes.AsSpan().Clear();stripBytes.AsSpan().Clear();
            RailSurface.Upload(Ports,portBytes);
            RailSurface.Upload(Reflection,stripBytes);
        }
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        shot?.Clear();
        broadside?.Dispose();volume?.Dispose();
        if(Ports)U.Destroy(Ports);
        if(Reflection)U.Destroy(Reflection);
    }
}
