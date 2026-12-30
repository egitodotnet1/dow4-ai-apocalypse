using System;
using System.Numerics;

namespace Princeps.Transit;

// Sample the original ray integral first on a sparse lattice. Subdivide in
// order of observed interpolation error. Every evaluated ray retains the
// original 2x40 or 2x20 quadrature, including its depth. No previous frame
// contributes to a new camera. No display query or GPU readback is required.
internal sealed class RailField
{
    internal const int X=128,Y=96,Width=X+1,Height=Y+1,Full=Width*Height;
    readonly Vector4[] values=new Vector4[Full];
    readonly RailIntegral normal=new(40),coarse=new(20);
    readonly Patch[] heap=new Patch[4096];
    readonly struct Patch
    {
        internal readonly int I,J,Size;
        internal readonly float Weight;
        internal Patch(int i,int j,int n,float w){I=i;J=j;Size=n;Weight=w;}
    }
    RailIntegral kernel;
    int count;
    float nominal;
    Vector2 left,step;
    RailWindow window;

    internal int Cost{get;private set;}
    internal int Live{get;private set;}
    internal ReadOnlySpan<Vector4> Values=>values;
    internal RailWindow View=>window;
    internal Vector2 Spot(int i,int j)=>new(left.X+i*step.X,left.Y+j*step.Y);
    internal Vector3 Vertex(int i,int j)=>window.ToView(Spot(i,j),values[i+j*Width].W);

    Vector4 Trace(int i,int j)
    {
        ref Vector4 value=ref values[i+Width*j];
        if(value.W>0)return value;
        window.Ray(Spot(i,j),out var origin,out var ray);
        Cost++;
        if(RailRay.Clip(origin,ray,out float near,out float far))
        {
            float front=Vector3.Dot(ray,window.Forward);
            near=MathF.Max(near,RailWindow.Near/front);
            if(far>near)
            {
                Vector3 c=kernel.Sample(origin,ray,near,far,out float t);
                if(RailRay.MaxLight(c)>=.002f)
                {
                    Live++;
                    value=new Vector4(c,MathF.Max(RailWindow.Near,t*front));
                    return value;
                }
            }
        }
        value=new Vector4(0,0,0,nominal);
        return value;
    }
    static float Norm(Vector4 p)=>MathF.Max(p.X,MathF.Max(p.Y,p.Z));
    void Put(Patch p)
    {
        int k=++count;
        while(k>1 && heap[k/2].Weight<p.Weight)
        {
            heap[k]=heap[k/2];
            k/=2;
        }
        heap[k]=p;
    }
    Patch Top()
    {
        Patch first=heap[1],last=heap[count--];
        int i=1;
        while(i*2<=count)
        {
            int j=i*2;
            if(j<count&&heap[j+1].Weight>heap[j].Weight)j++;
            if(heap[j].Weight<=last.Weight)break;
            heap[i]=heap[j];
            i=j;
        }
        heap[i]=last;
        return first;
    }
    void Queue(int i,int j,int n)
    {
        int k=i+j*Width;
        Vector4 a=values[k],b=values[k+n],c=values[k+n*Width],d=values[k+n*(Width+1)];
        int h=n/2;
        Vector4 centre=Trace(i+h,j+h);
        var mn=Vector4.Min(centre,Vector4.Min(Vector4.Min(a,b),Vector4.Min(c,d)));
        var mx=Vector4.Max(centre,Vector4.Max(Vector4.Max(a,b),Vector4.Max(c,d)));
        if(Norm(mx)==0)return;
        var delta=Vector4.Abs(centre-(a+b+c+d)*.25f);
        float change=Norm(mx-mn),error=Norm(delta);
        float score=n*(error+.16f*change);
        if(score>.002f)Put(new Patch(i,j,n,score));
    }
    void Split(Patch p)
    {
        int i=p.I,j=p.J,n=p.Size,h=n/2;
        Trace(i+h,j);Trace(i+h,j+n);Trace(i,j+h);Trace(i+n,j+h);
        if(h<2)return;
        Queue(i,j,h);Queue(i+h,j,h);Queue(i,j+h,h);Queue(i+h,j+h,h);
    }
    static float Weight(Vector4 v)=>.0001f+v.X*.3f+v.Y*.6f+v.Z*.1f;
    void Bridge(int k,int gap)
    {
        if(values[k].W!=0)return;
        Vector4 a=values[k-gap],b=values[k+gap],c=(a+b)*.5f;
        float ma=Weight(a),mb=Weight(b);
        c.W=(ma*a.W+mb*b.W)/(ma+mb);
        values[k]=c;
    }
    void Fill()
    {
        for(int h=4;h>0;h/=2)
        {
            int n=h*2;
            for(int j=0;j<=Y;j+=n)
                for(int i=h;i<X;i+=n)Bridge(j*Width+i,h);
            for(int j=h;j<Y;j+=n)
                for(int i=0;i<=X;i+=h)Bridge(j*Width+i,h*Width);
        }
    }
    internal bool Draw(RailBank bank,in RailWindow view,bool low,int limit=0)
    {
        count=Cost=Live=0;window=view;
        if(!view.Visible||bank.SourceFrame<RailClock.Start)return false;
        Vector2 size=view.Upper-view.Lower;
        // A half-pixel margin keeps clamp-to-edge out of visible air.
        Vector2 guard=Vector2.Max(size/new Vector2(X,Y),new Vector2(view.PixelPitch))*.75f;
        left=view.Lower-guard;
        step=(size+guard*2)/new Vector2(X,Y);
        nominal=MathF.Max(RailWindow.Near,Vector3.Dot(new Vector3(0,0,4)-view.Eye,view.Forward));
        kernel=low?coarse:normal;
        kernel.Prepare(bank);
        Array.Clear(values);
        for(int j=0;j<=Y;j+=8)
            for(int i=0;i<=X;i+=8)Trace(i,j);
        for(int j=0;j<Y;j+=8)
            for(int i=0;i<X;i+=8)Queue(i,j,8);
        if(limit==0)
        {
            float visible=size.X*size.Y/(view.PixelPitch*view.PixelPitch);
            limit=(int)Math.Clamp(430+visible*.185f,480,low?1500:2250);
        }
        while(count>0&&Cost+8<=limit)Split(Top());
        if(Live==0)return false;
        Fill();
        return true;
    }
}
