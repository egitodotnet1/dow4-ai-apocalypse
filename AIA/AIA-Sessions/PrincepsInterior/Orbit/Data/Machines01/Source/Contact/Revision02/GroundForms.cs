using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

public enum ContactKind { Valkyrie,Warkopta,Deffkopta,Baneblade,KillBursta,Infantry }

// Local ambient occlusion for the Sunreach height field. Cover only a small
// area at a real support. The host owns sight and the on-ground decision.
internal sealed class GroundForms
{
    internal const int Limit=6144,IndexLimit=Limit*3;
    internal const int Vehicles=5,People=20;
    const float Pitch=5.244f;    // Sand01, each tile split along X-Z = k*pitch
    const float Edge=1236;
    internal readonly Vector4[] Vertices=new Vector4[Limit];  // world X,Y,Z and opacity
    internal readonly int[] Faces=new int[IndexLimit];
    readonly Func<float,float,float> ground;
    Vector3 eye,feet,right,nose;
    float fade,offset,slack,cap;
    bool active;
    int people,machines;
    public int Used {get;private set;}
    public int Indices {get;private set;}
    public int Count=>people+machines;
    public int Probes {get;private set;}
    public int Capped {get;private set;}
    public int Rejected {get;private set;}

    public GroundForms(Func<float,float,float> surface)
    {
        ground=surface??throw new ArgumentNullException(nameof(surface));
    }

    public void Clear()
    {
        active=false;
        people=machines=Used=Indices=Probes=Capped=Rejected=0;
    }

    public void Begin(Vector3 observer)
    {
        Clear();
        active=Valid(observer);
        eye=observer;
    }

    static bool Valid(Vector3 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&float.IsFinite(v.Z);
    static float Weight(float t)
    {
        t=Math.Clamp(t,0,1);
        return t*t*(3-2*t);
    }

    float Probe(float x,float z)
    {
        ++Probes;
        if(Abs(x)>Edge || Abs(z)>Edge)return float.NaN;
        float y=ground(x,z);
        return y is > -50 and <100 ? y : float.NaN;
    }

    public bool Add(ContactKind kind,Vector3 root,Quaternion rotation,bool visible,bool groundedOnSand,float ramp=0)
    {
        if(!active || !visible || !groundedOnSand || (uint)kind>(uint)ContactKind.Infantry ||
           !Valid(root) || !(Abs(rotation.LengthSquared()-1)<.01f))return false;
        bool foot=kind==ContactKind.Infantry;
        bool track=kind is ContactKind.Baneblade or ContactKind.KillBursta;
        float distance=Distance(eye,root);
        float limit=foot?28:80;
        if(!(distance<limit) || eye.Y<root.Y-.55f)return false;
        if(foot ? people>=People : machines>=Vehicles){++Capped;return false;}
        if(Transform(UnitY,rotation).Y<.925f)return false;
        float y=Probe(root.X,root.Z);
        float epsilon=foot?.092f:track?.43f:.11f;
        if(!float.IsFinite(y) || Abs(y-root.Y)>epsilon || eye.Y<y+.05f){++Rejected;return false;}
        feet=root;
        right=Transform(UnitX,rotation);
        nose=Transform(UnitZ,rotation);
        cap=foot?.26f:track?.455f:.32f;
        slack=foot?.15f:track?.66f:.38f;
        offset=foot?.004f:.008f;
        fade=Weight((limit-distance)/(foot?11:32));
        fade*=Weight((epsilon-Abs(y-root.Y))/(epsilon*.32f));
        if(fade<.012f)return false;
        int a=Used,b=Indices;
        bool committed=false;
        try
        {
            if(Shape(kind,ramp) && Indices>b)
            {
                if(foot)++people;else ++machines;
                committed=true;
                return true;
            }
            ++Rejected;
            return false;
        }
        finally
        {
            if(!committed){Used=a;Indices=b;}
        }
    }

    bool Shape(ContactKind kind,float ramp)
    {
        return kind switch
        {
            ContactKind.Infantry=>Pad(0,0,.49f,.62f,.31f),
            ContactKind.Baneblade=>Pad(0,.25f,5.98f,8.12f,.20f,6,8) &&
                Pair(3.731f,.08f,1.93f,6.28f,.355f,4,8,true),
            // The lower run spans -4.71 to +5.44. The rear engine box
            // overhangs it and cannot be used as a ground support.
            ContactKind.KillBursta=>Pad(0,.36f,4.73f,6.23f,.22f,6,8) &&
                Pair(3.064f,.36f,1.62f,6.11f,.36f,4,8,true),
            ContactKind.Valkyrie=>Pad(0,1.70f,4.74f,9.58f,.175f,6,8) &&
                Pair(2.316f,-3.11f,1.02f,1.44f,.36f) && Pair(1.365f,5.12f,1,1.93f,.36f) &&
                Ramp(ramp),
            ContactKind.Warkopta=>Pad(0,1.74f,5.19f,10.51f,.19f,6,8) &&
                Pair(2.16f,2.04f,.89f,8.67f,.36f,4,8,true) && Ramp(ramp),
            ContactKind.Deffkopta=>Pad(0,1,2.40f,4.10f,.18f,6,6) &&
                Pair(.74f,1.68f,.46f,2.41f,.315f,4,6,true),
            _=>false
        };
    }

    bool Ramp(float open)=>!(open>.984f && open<=1.001f) ||
        Pad(0,-9.27f,2.24f,.91f,.31f*Weight((open-.984f)/.016f),6,4,true);
    bool Pair(float x,float z,float halfWidth,float halfLength,float shade,int nx=4,int nz=4,bool rail=false)
        =>Pad(-x,z,halfWidth,halfLength,shade,nx,nz,rail)&&Pad(x,z,halfWidth,halfLength,shade,nx,nz,rail);

    // Each control point carries its shade. Clipping interpolates this value
    // across the real ground triangles so the edge never bridges a ridge.
    bool Pad(float x,float z,float w,float h,float shade,int nx=4,int nz=4,bool rail=false)
    {
        Span<Vector4> grid=stackalloc Vector4[81];
        int row=nx+1;
        for(int j=0;j<=nz;j++)
        {
            float v=2f*j/nz-1;
            float zWeight=Weight((1-Abs(v))/(rail?.51f:1f));
            for(int i=0;i<=nx;i++)
            {
                float u=2f*i/nx-1;
                float value=fade*shade*zWeight*Weight(1-Abs(u));
                grid[j*row+i]=new Vector4(feet+right*(x+w*u)+nose*(z+h*v),value);
            }
        }
        Span<Vector4> polygon=stackalloc Vector4[4];
        for(int j=0;j<nz;j++)
        for(int i=0;i<nx;i++)
        {
            int k=j*row+i;
            polygon[0]=grid[k];polygon[1]=grid[k+row];
            polygon[2]=grid[k+row+1];polygon[3]=grid[k+1];
            if(!Split(polygon,0,0))return false;
        }
        return true;
    }

    static float Value(Vector4 p,int lane)=>lane==0?p.X:lane==1?p.Z:p.X-p.Z;

    bool Split(ReadOnlySpan<Vector4> q,int axis,int depth)
    {
        if(depth>9 || q.Length>11)return false;
        for(int k=axis;k<3;k++)
        {
            float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
            for(int i=0;i<q.Length;i++)
            {
                float h=Value(q[i],k);
                lo=Min(lo,h);hi=Max(hi,h);
            }
            float seam=(Floor((lo+.0004f)/Pitch)+1)*Pitch;
            if(seam>=hi-.0004f)continue;
            Span<Vector4> halves=stackalloc Vector4[24];
            int left=0,right=12;
            var a=q[^1];
            float va=Value(a,k)-seam;
            for(int i=0;i<q.Length;i++)
            {
                var b=q[i];
                float vb=Value(b,k)-seam;
                if(va*vb<0)
                {
                    var cut=Vector4.Lerp(a,b,va/(va-vb));
                    halves[left++]=halves[right++]=cut;
                }
                if(vb<=0)halves[left++]=b;
                if(vb>=0)halves[right++]=b;
                va=vb;a=b;
            }
            return left>=3 && right>=15 && Split(halves[..left],k+1,depth+1) &&
                   Split(halves[12..right],k,depth+1);
        }
        return Emit(q);
    }

    bool Emit(ReadOnlySpan<Vector4> q)
    {
        if(Used+q.Length>Limit || Indices+(q.Length-2)*3>IndexLimit)
        {
            ++Capped;
            return false;
        }
        int first=Used;
        for(int j=0;j<q.Length;j++)
        {
            var p=q[j];
            float y=Probe(p.X,p.Z);
            float gap=Abs(p.Y-y);
            if(!float.IsFinite(y) || gap>slack)return false;
            Vertices[Used++]=new(p.X,y+offset,p.Z,p.W*Weight((slack-gap)/(.50f*slack)));
        }
        for(int i=first+1;i<Used-1;i++)
        {
            var u=Vertices[i]-Vertices[first];
            var v=Vertices[i+1]-Vertices[first];
            float area=u.Z*v.X-u.X*v.Z;
            if(area<=.000001f)continue;
            float dx=u.Y*v.Z-u.Z*v.Y;
            float dz=u.X*v.Y-u.Y*v.X;
            if(area>.0006f && Sqrt(dx*dx+dz*dz)>cap*area+.00012f)return false;
            Faces[Indices++]=first;
            Faces[Indices++]=i;
            Faces[Indices++]=i+1;
        }
        return true;
    }
}
