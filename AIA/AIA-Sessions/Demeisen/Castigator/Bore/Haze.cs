// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
using N=System.Numerics;
using static Demeisen.F30.Bore.Carrier;
namespace Demeisen.F30.Bore;

// A small reusable set. The scene owns no emitters, trails, particles, global lights or
// subsequent shots. Sorting and depth are the same transparent pass as the AIA bank.
internal sealed class Haze:IDisposable
{
    readonly Corona source;
    readonly Transform anchor;
    readonly GameObject[] nodes=new GameObject[Vapour.Maximum];
    readonly MeshRenderer[] draws=new MeshRenderer[Vapour.Maximum];
    readonly MaterialPropertyBlock paint=new();
    readonly Lobe[] buffer=new Lobe[Vapour.Maximum];
    int used;
    bool disposed;
    internal int Peak {get;private set;}
    internal int Active=>used;
    internal int Visible {get;private set;}
    internal int Hot {get;private set;}
    internal int SeenPeak {get;private set;}
    internal int KindMask {get;private set;}
    internal float Worst {get;private set;}

    internal Haze(Transform stage,Corona palette)
    {
        source=palette;
        anchor=stage;
        try
        {
            for(int i=0;i<nodes.Length;i++)
            {
                var node=nodes[i]=Add(stage,"Vapour."+i);
                node.AddComponent<MeshFilter>().sharedMesh=source.Panel;
                var r=draws[i]=node.AddComponent<MeshRenderer>();
                r.shadowCastingMode=ShadowCastingMode.Off;
                r.receiveShadows=false;
                r.enabled=false;
                node.SetActive(true);
            }
        }
        catch {Dispose();throw;}
    }

    void Paint(int i,in Lobe part,in Plate basis)
    {
        var c=part.Color;
        var tint=part.Lit?new Vector4(c.X*c.W,c.Y*c.W,c.Z*c.W,1):new Vector4(c.X,c.Y,c.Z,c.W);
        var r=draws[i];
        var a=Vec(basis.Span);
        var b=Vec(basis.Height);
        var t=nodes[i].transform;
        var q=Quaternion.LookRotation(Vector3.Cross(a,b).normalized,b.normalized);
        t.SetLocalPositionAndRotation(Vec(part.Position),q);
        var scale=new Vector3(a.magnitude,b.magnitude,1);
        t.localScale=scale;
        if(r.sharedMaterial!=source[part.Surface])r.sharedMaterial=source[part.Surface];
        paint.Clear();
        if(source.Direct)paint.SetVector("_UnlitColor",tint);
        else
        {
            paint.SetVector("_BaseColor",tint);
            paint.SetVector("_EmissiveColor",tint*.72f);
        }
        r.SetPropertyBlock(paint);
        r.enabled=true;
        KindMask|=1<<(int)part.Surface;
        if(part.Lit)Hot++;
        var rotation=t.localRotation;
        var extent=t.localScale;
        float error=Math.Max(Vector3.Distance(rotation*Vector3.right*extent.x,a),
            Vector3.Distance(rotation*Vector3.up*extent.y,b));
        error=Math.Max(error,Vector3.Distance(t.localPosition,Vec(part.Position)));
        if(!(error<.00015f))throw new InvalidOperationException("Unstable pressure frame");
        Worst=Math.Max(Worst,error);
    }

    internal void Draw(Release cue,in Flight state,N.Vector3 bore,Transform camera)
    {
        if(disposed)throw new ObjectDisposedException(nameof(Haze));
        Visible=0;
        Hot=0;
        for(int i=0;i<used;++i)if(draws[i].isVisible)++Visible;
        SeenPeak=Math.Max(SeenPeak,Visible);
        int count=Vapour.Write(cue,state,bore,buffer);
        int next=0;
        if(count>0)
        {
            var eye=Point(anchor.InverseTransformPoint(camera.position));
            var right=Point(anchor.InverseTransformDirection(camera.right));
            var up=Point(anchor.InverseTransformDirection(camera.up));
            for(int i=0;i<count;i++)
            {
                ref readonly var part=ref buffer[i];
                if(part.Color.W<=.001f||part.Radius<=.0001f)continue;
                var basis=Plane.Orient(part,eye,right,up);
                Paint(next++,part,basis);
            }
        }
        for(int i=next;i<used;i++)draws[i].enabled=false;
        used=next;
        Peak=Math.Max(Peak,used);
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        foreach(var node in nodes)if(node){node.SetActive(false);Object.Destroy(node);}
    }
}
