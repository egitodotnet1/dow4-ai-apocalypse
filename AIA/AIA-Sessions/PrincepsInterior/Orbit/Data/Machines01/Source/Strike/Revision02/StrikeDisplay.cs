using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;
using static Princeps.Transit.Steering;

namespace Princeps.Transit;

public enum ImpactKind { None, Earth, Metal, Stone, Track }
[Flags] public enum Signs : byte { None=0, Muzzle=1, Path=2, Hit=4, All=7 }

public interface IWitness
{
    // Only remove permissions. Confirm the observer, actor and surface again.
    Signs Review(int actor,Vector3 origin,Vector3 end,Signs prior);
}

internal readonly record struct Fragment(int Actor,Signs Sign,int Frame,Vector3 A,Vector3 B,Vector3 C,Vector3 D,float Depth);

internal sealed partial class StrikeDisplay
{
    internal const int Capacity=32,GlowLimit=128,DustLimit=64;
    internal readonly Fragment[] Glow=new Fragment[GlowLimit];
    internal readonly Fragment[] Dust=new Fragment[DustLimit];
    internal int Lights {get;private set;}
    internal int Plumes {get;private set;}
    internal int Active {get;private set;}
    internal int Capped {get;private set;}

    struct Pulse
    {
        internal int Actor,Gun;
        internal Signs Allowed;
        internal ImpactKind Kind;
        internal bool Ork,Fresh;
        internal float Age,Life,Range,Scale;
        internal Vector3 Origin,Point,Dir,Normal;
        internal uint Noise;
    }
    readonly Pulse[] pending=new Pulse[Capacity];
    Vector3 eye,up,right,forward;
    uint seed=7109;

    static Signs Restricted(Signs value)
    {
        value&=Signs.All;
        if(value!=Signs.All)value&=~Signs.Path;
        return value;
    }
    public void Clear()
    {
        Active=Plumes=Lights=0;
        Array.Clear(pending,0,pending.Length);
    }
    public bool Fire(int actor,in Discharge shot,Vector3 end,ImpactKind kind,bool ork,Signs permitted,Vector3 normal=default)
    {
        if(shot.Weapon is <0 or >4 || !Sane(shot.Origin) || !Sane(shot.Axis) ||
           Abs(shot.Axis.LengthSquared()-1)>.002f || !Sane(end) ||
           kind is <ImpactKind.None or >ImpactKind.Track)return false;
        var delta=end-shot.Origin;
        float range=delta.Length();
        if(!(range is >.025f and <=2048f))return false;
        var dir=delta/range;
        if(Dot(dir,shot.Axis)<.998f)return false;
        permitted=Restricted(permitted);
        if(permitted==Signs.None || permitted==Signs.Hit && kind==ImpactKind.None)return false;
        if(!Sane(normal) || normal.LengthSquared()<.0001f)
            normal=kind==ImpactKind.Earth && dir.Y<0 ? UnitY : -dir;
        else normal=Normalize(normal);
        if(Dot(normal,dir)>0)normal=-normal;
        bool heavy=shot.Weapon is 1 or 2 or 3;
        int index=-1;
        float value=float.NegativeInfinity;
        for(int i=0;i<pending.Length;i++)
        {
            ref var old=ref pending[i];
            if(old.Allowed==Signs.None){index=i;break;}
            // Reclaim the oldest small puff first, keeping newly fired cannon hits.
            if(old.Gun is 1 or 2 or 3 && old.Age<.28f && !heavy)continue;
            float rank=old.Age/old.Life+(old.Gun is 0 or 4 ? .34f : 0);
            if(rank>value){index=i;value=rank;}
        }
        if(index<0){Capped++;return false;}
        if(pending[index].Allowed!=Signs.None)Capped++;
        seed=unchecked(seed*1664525+1013904223);
        pending[index]=new Pulse{
            Actor=actor,Gun=shot.Weapon,Ork=ork,Allowed=permitted,Kind=kind,Fresh=true,
            Life=heavy?1.16f:.54f,Range=range,Origin=shot.Origin,Point=end,Dir=dir,Normal=normal,
            Scale=shot.Weapon switch {0=>.29f,1=>.78f,2=>1,3=>1.21f,_=>.36f},Noise=seed};
        return true;
    }

    public void Tick(float dt,Vector3 position,Quaternion view,IWitness witness)
    {
        Active=Plumes=Lights=0;
        if(witness==null || !Sane(position) || !Unit(view) || !float.IsFinite(dt) || dt<0)
        {
            Clear();return;
        }
        eye=position;
        right=Transform(UnitX,view);up=Transform(UnitY,view);forward=Transform(UnitZ,view);
        for(int i=0;i<pending.Length;i++)
        {
            ref var p=ref pending[i];
            if(p.Allowed==Signs.None)continue;
            if(!p.Fresh)p.Age+=dt;
            p.Fresh=false;
            if(p.Age>=p.Life){p=default;continue;}
            p.Allowed=Restricted(p.Allowed&witness.Review(p.Actor,p.Origin,p.Point,p.Allowed));
            if(p.Allowed==Signs.None){p=default;continue;}
            ++Active;
            if((p.Allowed&Signs.Muzzle)!=0)Muzzle(p);
            if((p.Allowed&Signs.Path)!=0)Flight(p);
            if((p.Allowed&Signs.Hit)!=0 && p.Kind!=ImpactKind.None)Contact(p);
        }
    }

    // All four corners stay within the authorized travel interval. At the
    // impact, scatter is additionally clipped to the exterior half-space.
    static Vector3 Bound(in Pulse p,Vector3 v,Signs sign)
    {
        if(sign==Signs.Hit)
        {
            var h=Dot(p.Normal,v-p.Point);
            if(h<.025f)v+=p.Normal*(.025f-h);
        }
        float f=Dot(v-p.Origin,p.Dir);
        return v+p.Dir*(Math.Clamp(f,0,p.Range)-f);
    }

    // Some 32-bit donor sequences carry solid alpha and need additive light.
    internal static bool Additive(int id) => id is <17 or >=79 and <=120 or >=125;

    void Card(in Pulse p,Signs sign,int frame,Vector3 at,Vector3 w,Vector3 h)
    {
        var delta=at-eye;
        float depth=Dot(forward,delta);
        if(depth<-.2f || depth>730 || delta.LengthSquared()>780*780 ||
           w.LengthSquared()<.000001f || h.LengthSquared()<.000001f)return;
        var quad=new Fragment(p.Actor,sign,frame,Bound(p,at-w-h,sign),Bound(p,at+w-h,sign),
            Bound(p,at+w+h,sign),Bound(p,at-w+h,sign),depth);
        if(Additive(frame))
        {
            if(Lights<Glow.Length)Glow[Lights++]=quad;
            else ++Capped;
        }
        else
        {
            if(Plumes>=Dust.Length){++Capped;return;}
            // Back-to-front within the one transparent batch, at most 64 quads.
            int i=Plumes++;
            while(i>0 && Dust[i-1].Depth<depth){Dust[i]=Dust[i-1];--i;}
            Dust[i]=quad;
        }
    }
}
