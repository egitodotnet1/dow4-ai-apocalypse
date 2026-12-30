using System;
using System.IO;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Princeps.Transit;
using U=UnityEngine.Object;

namespace Princeps.Ground;

// Local, reversible copy of just the covered texels of one native tile.
// Preserve the map's own installed heights and the half-range encoding.
// Registration is checked in world metres on both sides of each operation.
internal sealed class TileCut:IDisposable
{
    readonly Terrain tile;
    readonly TerrainData data;
    readonly int x,z,w,h;
    readonly RectInt rect;
    readonly Vector2Int corner;
    readonly float left,back,spacingX,spacingZ;
    readonly float[] was,delta;
    readonly RenderTexture stored;
    Texture2D cpu;
    Il2CppStructArray<float> raw;
    bool touched;
    internal int Count=>w*h;

    static RenderTexture Same(RenderTexture original,int w,int h)
    {
        var desc=original.descriptor;
        desc.width=w;desc.height=h;desc.useMipMap=false;desc.autoGenerateMips=false;
        var r=new RenderTexture(desc);
        r.hideFlags=HideFlags.HideAndDontSave;
        r.filterMode=FilterMode.Point;
        if(!r.Create()){U.Destroy(r);throw new InvalidDataException("Terrain staging");}
        return r;
    }

    internal static TileCut Open(Terrain t,Sand map)
    {
        var d=t.terrainData;
        var origin=t.GetPosition();
        int n=d.heightmapResolution;
        if(n<33||n>4097||!(d.size.x>16&&d.size.z>16&&d.size.y>50))
            throw new InvalidDataException("Terrain resolution");
        float dx=d.size.x/(n-1),dz=d.size.z/(n-1);
        if(dx>Sand.NativeReach||dz>Sand.NativeReach)throw new InvalidDataException("Native height footprint");
        int i=Math.Max(0,(int)MathF.Floor((Sand.XAt(map.X0)-origin.x)/dx));
        int j=Math.Max(0,(int)MathF.Floor((Sand.ZAt(map.Z0+map.Span-1)-origin.z)/dz));
        int a=Math.Min(n-1,(int)MathF.Ceiling((Sand.XAt(map.X0+map.Span-1)-origin.x)/dx));
        int b=Math.Min(n-1,(int)MathF.Ceiling((Sand.ZAt(map.Z0)-origin.z)/dz));
        if(a<=i||b<=j)return null;
        return new TileCut(t,d,i,j,a-i+1,b-j+1,origin.x+i*dx,origin.z+j*dz,dx,dz,map);
    }

    TileCut(Terrain owner,TerrainData d,int x0,int z0,int width,int height,
            float xStart,float zStart,float dx,float dz,Sand map)
    {
        if(width>718||height>718)throw new InvalidDataException("Unsupported terrain sample range");
        tile=owner;data=d;x=x0;z=z0;w=width;h=height;
        rect=new(0,0,w,h);corner=new(x,z);
        left=xStart;back=zStart;spacingX=dx;spacingZ=dz;
        var old=RenderTexture.active;
        RenderTexture image=null;
        try
        {
            var src=data.heightmapTexture;
            stored=Same(src,w,h);
            Graphics.CopyTexture(src,0,0,x,z,w,h,stored,0,0,0,0);
            cpu=new Texture2D(w,h,TextureFormat.RFloat,false,true);
            cpu.hideFlags=HideFlags.HideAndDontSave;
            cpu.filterMode=FilterMode.Point;
            image=RenderTexture.GetTemporary(w,h,0,RenderTextureFormat.RFloat,RenderTextureReadWrite.Linear);
            Graphics.Blit(stored,image);
            RenderTexture.active=image;
            cpu.ReadPixels(new Rect(0,0,w,h),0,0,false);
            var colours=cpu.GetPixels(0);
            if(colours.Length!=Count)throw new InvalidDataException("Native tile readback");
            var px=colours.AsSpan();
            was=new float[Count];delta=new float[Count];
            raw=new Il2CppStructArray<float>(Count);
            float factor=.5f/data.size.y;
            for(int j=0;j<h;j++)
            for(int i=0;i<w;i++)
            {
                int k=j*w+i;
                was[k]=px[k].r;
                delta[k]=map.Displacement(left+dx*i,back+dz*j)*factor;
                if(!float.IsFinite(was[k]+delta[k])||was[k]+delta[k]<0||was[k]>.501f||was[k]+delta[k]>.501f||delta[k]>map.MaxBank*factor||delta[k]<-map.MaxCut*factor)
                    throw new InvalidDataException("Nonrepresentable terrain");
            }
            Verify(0);
        }
        catch{Dispose();throw;}
        finally
        {
            RenderTexture.active=old;
            if(image)RenderTexture.ReleaseTemporary(image);
        }
    }

    void Verify(float fraction)
    {
        for(int i=1;i<=3;i++)
        for(int j=1;j<=3;j++)
        {
            int a=w*i/4,b=h*j/4,k=a+b*w;
            float estimate=(was[k]+delta[k]*fraction)*2*data.size.y;
            float actual=data.GetHeight(x+a,z+b);
            if(!float.IsFinite(actual+estimate)||Math.Abs(actual-estimate)>.024f)
                throw new InvalidDataException("Native height sample differs");
        }
    }

    void Copy(RenderTexture src)
    {
        if(!tile||!data||tile.terrainData.Pointer!=data.Pointer)
            throw new InvalidDataException("Map changed during contact");
        var before=RenderTexture.active;
        try
        {
            RenderTexture.active=src;
            data.CopyActiveRenderTextureToHeightmap(rect,corner,TerrainHeightmapSyncControl.HeightAndLod);
            data.SyncHeightmap();
        }
        finally{RenderTexture.active=before;}
    }

    internal void Push(float fraction)
    {
        if(!cpu||!stored)throw new ObjectDisposedException(nameof(TileCut));
        var buffer=raw.AsSpan();
        for(int k=0;k<buffer.Length;k++)buffer[k]=was[k]+fraction*delta[k];
        cpu.SetPixelData<float>(raw,0);cpu.Apply(false,false);
        var old=RenderTexture.active;
        var tmp=RenderTexture.GetTemporary(stored.descriptor);
        try
        {
            Graphics.Blit(cpu,tmp);
            touched=true;
            Copy(tmp);
            Verify(fraction);
        }
        finally
        {
            RenderTexture.active=old;
            RenderTexture.ReleaseTemporary(tmp);
        }
    }

    internal void Cancel(float fraction)
    {
        if(!touched)return;
        if(fraction==0){Copy(stored);touched=false;return;}
        Push(fraction);
    }

    internal void Rest()
    {
        if(cpu)U.Destroy(cpu);
        cpu=null;
        raw=null;
    }

    public void Dispose()
    {
        try
        {
            if(stored&&touched&&tile&&data&&tile.terrainData.Pointer==data.Pointer)
            {
                Copy(stored);
                Verify(0);
            }
        }
        finally
        {
            touched=false;
            Rest();
            if(stored){stored.Release();U.Destroy(stored);}
        }
    }
}
