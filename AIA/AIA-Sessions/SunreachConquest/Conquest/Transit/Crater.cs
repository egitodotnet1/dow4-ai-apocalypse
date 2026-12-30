using System;
using System.Numerics;
using Princeps.Sunreach;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// A scar stays in this battle's Sand instance. The disk profile is never
// written, and a second round cannot dig through the same sand again.
internal readonly record struct Pit(int Serial,Vector3 Centre,Vector3 Forward,float Depth)
{
    internal const float Length=19.65f,Width=17.89f;
    internal Vector3 Lateral=>new(Forward.Z,0,-Forward.X);
    internal float Radius2(float x,float z)
    {
        x-=Centre.X;z-=Centre.Z;
        float a=(x*Forward.X+z*Forward.Z)/Length,b=(x*Forward.Z-z*Forward.X)/Width;
        return a*a+b*b;
    }
    internal float Lower(float x,float z)
    {
        float dx=x-Centre.X,dz=z-Centre.Z;
        float t=dx*Forward.X+dz*Forward.Z,l=dx*Forward.Z-dz*Forward.X;
        // The tracks bridge about 8 m on either side of their centres.
        // A rounded floor and shoulder bound the curvature seen by the end
        // rollers. The contact rim is downrange-heavy with an open throat.
        float d=Sqrt(t*t+1.012f*l*l);
        float u=Min(d,14.8f);
        float v=Math.Clamp(d-14.8f,0,5.2f);
        float w=Math.Clamp(d-20f,0,14f);
        float core=Max(0,1-(.5f*u*u/14.8f+v+w*(1-w/28f))/19.6f);
        float a=Math.Clamp((d-14f)/16.85f,0,1);
        float b=Math.Clamp((d-30.85f)/13.65f,0,1);
        float rim=a*a*(3-2*a)*(1-b*b*(3-2*b));
        float rough=1+.081f*Sin(.113f*x+.135f*z)+.086f*Cos(.147f*z-.085f*x);
        float facing=t/Max(1,d);
        float spread=1-.67f*Pow(Max(0,-facing),4);
        return Depth*(core-.162f*rim*(1+.22f*facing)*spread*rough);
    }
}

internal sealed partial class Sand
{
    internal const int Grid=561;
    internal const float Spacing=5.244f;
    const int Padding=10;
    internal const int Pulses=6;
    const int Maximum=58;
    int N=>Span;
    readonly float[] baseLevel;
    internal Func<float,float,bool> ClearLane {get;set;}
    internal int Furrow {get;private set;}
    internal int Worn {get;private set;}
    readonly Pit[] scars=new Pit[64];
    readonly float[] original=new float[Maximum*Maximum];
    readonly float[] settled=new float[Maximum*Maximum];
    internal int Changes {get;private set;}
    internal int Excavations {get;private set;}
    internal int ChangedFaces {get;private set;}
    internal int RejectedPits {get;private set;}
    internal bool Moving=>stage>0;
    internal float Fraction {get;private set;}
    internal Pit Current {get;private set;}
    internal Pit Scar(int index)=>index>=0&&index<Excavations?scars[index]:default;
    internal int X0 {get;private set;}
    internal int Z0 {get;private set;}
    internal int Span {get;private set;}
    int stage,last;
    double since;
    // The presentation can decline a footprint that crosses native structures.
    // It commits all touched terrain before accepting the new physical shape.
    internal Func<Pit,bool> Allowed {get;set;}
    internal Func<Sand,bool> SurfaceUpdate {get;set;}
    internal static float XAt(int i)=>(i-280)*Pitch-Pitch;
    internal static float ZAt(int j)=>(280-j)*Pitch-Pitch-Pitch;
    internal float OriginalAt(int i,int j)=>baseLevel[i*Side+j];
    internal float SampleAt(int i,int j)=>y[i*Side+j];

    // Barycentric displacement relative to the patch immediately before
    // this shot. Native samples keep any pre-existing offset from this grid.
    internal float Displacement(float x,float z)
    {
        float u=x/Spacing+281-X0,v=278-z/Spacing-Z0;
        if(!Strike.Accepted||N==0||u<0||v<0||u>=N-1||v>=N-1)return 0;
        int i=(int)u,j=(int)v,k=i*N+j;
        u-=i;v-=j;
        float D(int t)=>settled[t]-original[t];
        return u+v<=1?D(k)*(1-u-v)+D(k+N)*u+D(k+1)*v:
            D(k+N+1)*(u+v-1)+D(k+1)*(1-u)+D(k+N)*(1-v);
    }

    internal bool Impact(in RailShot shot,int damage,bool authorized)
    {
        if(!authorized||damage<=0||shot.Number<=last||shot.Key==0||shot.Side is not (1 or -1)||
           shot.Kind is not (RailKind.Unit or RailKind.Squad or RailKind.Armour))return false;
        last=shot.Number;
        if(!Moving)Strike=default;
        if(Moving||Excavations>=scars.Length||!Patch(shot))
        {
            RejectedPits++;
            return false;
        }
        stage=1;
        since=0;
        Fraction=0;
        return true;
    }

    bool Patch(in RailShot shot)
    {
        var p=shot.Impact;
        if(!float.IsFinite(p.LengthSquared()+shot.Axis.LengthSquared()+shot.Origin.LengthSquared())||
           Abs(shot.Axis.LengthSquared()-1)>.002f||shot.Range<109||shot.Range>1000||
           Abs(p.X)>1215||Abs(p.Z)>1215||shot.Axis.Y>.057f)return false;
        var v=new Vector3(shot.Axis.X,0,shot.Axis.Z);
        if(v.LengthSquared()<.008f)v=UnitZ;
        var forward=Normalize(v);
        float h=Terrain(p.X,p.Z);
        if(h<-49||p.Y<h-.08f||p.Y-h>6.65f)return false;
        if(Abs(p.X)>899f||p.X*p.X+p.Z*p.Z<166*166||!Contact(shot,forward,out var entry))return false;
        if(!Landing(p,forward,entry,out var pit,out float length))
            return Bank(shot,forward,entry);
        float entryDistance=Dot(entry-p,forward);
        var from=p;
        int ax=(int)Round(pit.Centre.X/Spacing)+281,bz=278-(int)Round(pit.Centre.Z/Spacing);
        int bx=(int)Round(from.X/Spacing)+281,az=278-(int)Round(from.Z/Spacing);
        int n=2*Padding+1+Math.Max(Math.Abs(ax-bx),Math.Abs(az-bz));
        if(n>Maximum)return false;
        int x0=Math.Clamp(Math.Min(ax,bx)-Padding,1,Grid-n-2);
        int z0=Math.Clamp(Math.Min(az,bz)-Padding,1,Grid-n-2);
        int changed=0;
        for(int i=0;i<n;i++)
        for(int j=0;j<n;j++)
        {
            float x=XAt(i+x0),z=ZAt(j+z0);
            int k=(i+x0)*Side+j+z0;
            float f=y[k],baseY=baseLevel[k];
            original[i*n+j]=settled[i*n+j]=f;
            float field=pit.Radius2(x,z);
            var offset=new Vector3(x,0,z)-p;
            float run=Dot(offset,forward),side=Dot(offset,pit.Lateral);
            if(run<2.9f||field>6.48f&&(run>length||Abs(side)>14))continue;
            float amount=pit.Lower(x,z);
            float trough=Channel(run,side,entryDistance,length);
            if(trough>0&&amount>0)
            {
                float v1=Max(0,.47f-Abs(amount-trough));
                amount=Max(amount,trough)+Min(Min(amount,trough)*.38f,v1*v1/1.88f);
            }
            else if(trough>0||amount==0)amount=trough;
            if(Abs(amount)<.00005f)continue;
            if(i==0||j==0||i==n-1||j==n-1)return false;
            bool able=baseY>h-1.24f&&baseY<h+3.1f&&Abs(x)<937&&x*x+z*z>=128*128&&baseY>=-49&&
                !Molten(new(x,baseY,z))&&SoundRim(k,baseY,baseY>h-.04f?.932f:.51f)&&FreeDeposit(x,z)&&
                Walls.Trace(new Vector3(x,baseY+5,z),-UnitY,10,3.88f)>=9.999f;
            if(!able&&field<.391f)return false;
            if(!able||Abs(f-baseY)>.0002f)continue;
            settled[i*n+j]=baseY-Math.Clamp(amount,-1.28f,pit.Depth);
            changed++;
        }
        // Distribute displaced grains across a neighbourhood before applying
        // the local grade limit. The bed of the gully meets the rim smoothly.
        Span<float> smooth=stackalloc float[Maximum*Maximum];
        for(int i=1;i<n-1;i++)
        for(int j=1;j<n-1;j++)
        {
            int k=i*n+j;
            float a=settled[k]-original[k];
            if(a==0){smooth[k]=0;continue;}
            float d=0;
            for(int u=-1;u<=1;u++)
            for(int w=-1;w<=1;w++)
            {
                int ix=k+u*n+w;
                d+=(settled[ix]-original[ix])*(u==0?.61f:.195f)*(w==0?.61f:.195f);
            }
            smooth[k]=d;
        }
        for(int i=1;i<n-1;i++)for(int j=1;j<n-1;j++)settled[i*n+j]=original[i*n+j]+smooth[i*n+j];
        // Restrict introduced edges in both directions. A cliff or building
        // remains an immovable boundary, including under the raised side.
        for(int lap=0;lap<4;lap++)
        for(int h1=1;h1<n-1;h1++)
        for(int h2=1;h2<n-1;h2++)
        {
            int i=(lap&1)==1?n-1-h1:h1;
            int j=(lap&2)==2?n-1-h2:h2;
            int k=i*n+j;
            if(settled[k]==original[k])continue;
            if(settled[k]<original[k])
            {
                float high=Max(Max(settled[k-1],settled[k+1]),Max(settled[k+n],settled[k-n]));
                const float cap=1.12f;
                settled[k]=Max(settled[k],Min(high-cap,original[k]));
            }
            else
            {
                float low=Min(Min(settled[k-1],settled[k+1]),Min(settled[k+n],settled[k-n]));
                settled[k]=Min(settled[k],Max(low+.927f,original[k]));
            }
        }
        // On a restricted spur leave the thin outside banks in place.
        // The ejected material skirts the drop instead of removing the
        // last footing immediately under a passing vehicle.
        if(length<49)
        for(int i=1;i<n-1;i++)
        for(int j=1;j<n-1;j++)
        {
            int k=i*n+j;
            var d=new Vector3(XAt(i+x0),0,ZAt(j+z0))-pit.Centre;
            float cut=Ease(0,12,Dot(d,forward));
            float edge=Ease(1.1f,13f,Abs(Dot(d,pit.Lateral)));
            settled[k]=original[k]+(settled[k]-original[k])*(1-.75f*edge*cut);
        }
        if(changed<8)return false;
        // Protect the low end rollers on a long tracked vehicle from a sudden
        // change of grade. The rise of the actual bed matters on a hillside,
        // not only the added relief. An excluded vertex remains immovable.
        for(int lap=0;lap<32;lap++)
        for(int h1=1;h1<n-1;h1++)
        for(int h2=1;h2<n-1;h2++)
        {
            int i=(lap&1)==1?n-1-h1:h1;
            int j=(lap&2)==2?n-1-h2:h2;
            int k=i*n+j;
            if(settled[k]>=original[k])continue;
            float lower=Max(Max(settled[k+1]+settled[k-1],settled[k+n]+settled[k-n])-(length<49?.42f:.374f),
                Max(settled[k+n+1]+settled[k-n-1],settled[k+n-1]+settled[k-n+1])-(length<49?.79f:.691f));
            settled[k]=Max(settled[k],Min(original[k],.5f*lower));
        }
        X0=x0;Z0=z0;Span=n;
        Current=pit;
        Strike=new(shot.Number,p,entry,pit.Centre,forward,length,Pit.Length,Pit.Width,pit.Depth,true);
        Furrow=0;
        Worn=0;
        for(int step=3;step<=length;step++)
        {
            var q=p+forward*step;
            if(Displacement(q.X,q.Z)>-.05f)continue;
            Furrow=step;
            Worn++;
        }
        return true;
    }

    // Every triangle touching this vertex needs a sound approach. The
    // diagonal between two adjacent cells can otherwise touch a cliff
    // even when all four axial neighbours are level with the centre.
    bool SoundRim(int key,float h,float limit)
    {
        for(int x=-1;x<=1;x++)
        for(int z=-1;z<=1;z++)
        {
            int k=key+x*Side+z;
            if(Abs(baseLevel[k]-h)>limit)return false;
        }
        return true;
    }

    static float Ease(float a,float b,float value)
    {
        float f=Math.Clamp((value-a)/(b-a),0,1);
        return f*f*(3-2*f);
    }

    // Six short steps keep a loaded bogie within suspension travel while
    // the plume covers the opening. A slow frame cannot skip support checks.
    internal bool Settle(float dt)
    {
        if(!Moving||!(dt>0)||!float.IsFinite(dt))return false;
        since+=Min(dt,.15f);
        if(since+1e-6<.131+(stage-1)*.073)return false;
        float was=Fraction;
        Fraction=stage/(float)Stages;
        Fill(Fraction);
        if(SurfaceUpdate!=null&&!SurfaceUpdate(this))
        {
            Fraction=was;
            Fill(was);
            if(was>0)scars[Excavations++]=Current with{Depth=Current.Depth*was};
            if(was==0)Strike=default;
            stage=0;
            RejectedPits++;
            return false;
        }
        ChangedFaces=Earth.Refit(X0,Z0,N,y);
        Changes++;
        if(stage++==Stages)
        {
            scars[Excavations++]=Current;
            stage=0;
        }
        return true;
    }

    void Fill(float t)
    {
        for(int i=0;i<N;i++)
        for(int j=0;j<N;j++)
        {
            int k=i*N+j;
            y[(i+X0)*Side+j+Z0]=original[k]+t*(settled[k]-original[k]);
        }
    }
}
