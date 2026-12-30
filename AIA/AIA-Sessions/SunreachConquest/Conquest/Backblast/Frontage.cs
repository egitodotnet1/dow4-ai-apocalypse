using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

internal sealed partial class Eruption
{
    // Slant range is measured from the same spherical wave as the report.
    // A hill picks up the gust sooner than the valley behind it. The lip
    // shears apart there. Never fill the intervening canyon with a polygon.
    void Frontage(RailWitness w)
    {
        if(w.Allowed==Signs.All&&w.Age<.39f)Condensation(w.Age,w.Up);
        if(terrain==null||(w.Allowed&Signs.Muzzle)==0)return;
        float radius=w.Age*RailWitness.SoundSpeed;
        Vector3 source=w.Shot.Origin;
        float d=Distance(source,eye);
        if(radius<13||radius>d+180||radius>3960)return;
        float gain=Smooth(13,93,radius)*Smooth(d+180,d+36,radius)/(1+radius*.00062f);
        if(gain<=.002f)return;
        // Choose a contiguous arc of a world-aligned angular lattice. Its
        // translation depends on the shot clock and actual support alone.
        float bearing=Atan2(eye.Z-source.Z,eye.X-source.X);
        const int azimuths=640,steps=8;
        const float step=Tau/azimuths;
        int mid=(int)Round(bearing/step);
        int span=Math.Min(azimuths/2,(int)Ceiling((.42f+274/Max(radius,1))/step));
        float reach=Min(56,9+.085f*radius);
        // The two pressure surfaces share points. Reserve capacity for an
        // entire circumference before committing a column, even on a close
        // shot with overlapping ground impacts. Every coarser angle remains
        // exactly on the world lattice, including its noise and radius.
        int columns=Math.Min(shock.Data.Length-shock.Count,mist.Data.Length-mist.Count)/steps;
        if(columns<24)return;
        int stride=1;
        while((2*span)/stride+1>columns)stride*=2;
        int prev=-1;
        for(int j=(mid-span+stride-1)&~(stride-1);j<=mid+span;j+=stride)
        {
            float angle=j*step;
            var axis=new Vector3(Cos(angle),0,Sin(angle));
            var approx=source+axis*radius;
            approx.Y=Ground(approx);
            if(!InFront(approx,reach+118)){prev=-1;continue;}
            int id=(j+azimuths)%azimuths;
            float seed=Signed(id,508);
            float edge=span==azimuths/2?1:Smooth(span,span-18,Abs(j-mid));
            float grain=Sin(33*angle+radius*.054f)+.52f*Sin(99*angle-.087f*radius)+.28f*seed;
            float rake=Sin(6*angle+radius*.026f)+.64f*Sin(17*angle+.043f*radius+.48f*grain);
            float cloud=Smooth(-1.44f,.28f,rake+.62f*grain)*(.79f+.21f*seed);
            float cap=Min(8.24f,2.61f+radius*.016f)*(.85f+.143f*grain+.113f*rake);
            if(!MistSpace(steps,1))break;
            int start=shock.Count;
            for(int i=0;i<steps;i++)
            {
                float u=i switch{0=>0,1=>.049f,2=>.119f,3=>.23f,4=>.36f,5=>.54f,6=>.757f,_=>1};
                float slant=Max(0,radius-u*reach*(1+.26f*grain));
                float ground=approx.Y;
                var p=approx;
                for(int k=0;k<3;k++)
                {
                    float h=source.Y-ground;
                    p=source+axis*Sqrt(Max(0,slant*slant-h*h));
                    ground=Ground(p);
                }
                bool support=float.IsFinite(ground)&&ground>-40&&ground<90;
                if(!support)ground=-48;
                p.Y=ground;
                float dist=Distance(p,source);
                float fit=Smooth(2.85f,.34f,Abs(dist-slant));
                float eyeRange=Distance(eye,p);
                float falling=Smooth(1,.18f,u);
                float energy=Smooth(0,.15f,u)*falling;
                float cloudlet=1+.167f*Sin(3.24f*grain+8*u+radius*.064f);
                float lift=cap*energy*cloudlet;
                p.Y+=Max(-.16f,lift-.16f+u*.97f);
                var normal=Norm(axis*(1.1f-1.91f*u)+UnitY*(.29f+.73f*energy),UnitY);
                // Let the grounded billows take over before the observer
                // would cross a folded pressure surface at the ridge.
                float load=support?fit*edge*gain*Smooth(24,79,eyeRange)*Smooth(d-23,d-76,radius):0;
                float air=load*(.11f+.89f*cloud)*cloudlet;
                float front=i==1?.36f:i==2?.58f:i==3?.36f:i==4?.26f:i==5?.165f:i==6?.074f:0;
                // The palette stores unrelated entries in the rest of its
                // columns. The dust feather must stay on the same swatch.
                if(i==3&&plumes<214&&id%3==0&&air>.052f&&eyeRange<690)
                {
                    float weight=air*Smooth(690,510,eyeRange);
                    float windUp=Signed(id,737);
                    float radial=Smooth(-1f,.92f,grain);
                    float size=Min(1.32f,1.65f*weight)*(.81f+.44f*radial);
                    var drift=axis*(windUp*7-7.8f);
                    var centre=p+drift;
                    centre.Y=Ground(centre);
                    if(Abs(centre.Y-ground)<3.91f&&size>.05f)
                        CloudAt(centre+UnitY*(.44f+1.17f*size),
                            UnitY+axis*(.71f+.29f*windUp),
                            size*(8.1f+Min(11,radius*.017f)),size*(3.5f+1.61f*windUp),
                            .24f*windUp,.42f+.14f*grain+.061f*windUp,id+61421,true,true);
                }
                float traction=(i==1?.49f:i==2?1:i==3?-.69f:i==4?-.41f:0)*air;
                var offset=new Vector2(Dot(screenX,axis),Dot(screenY,axis)+.73f)*traction;
                shock.Add(p,normal,new Vector2(.5f)+Vector2.Clamp(offset,new(-1),new(1))*.498f);
                mist.Add(p,normal,Shade(i<=2?3:2,front*air));
                if(prev<0||i==0)continue;
                // All four tested support points must belong to one bank.
                var old=shock.Data[prev+i].Point;var a=shock.Data[start+i-1].Point;
                var b=shock.Data[prev+i-1].Point;
                float limit=10.7f+.005f*radius;
                if(Abs(old.Y-p.Y)>limit||Abs(a.Y-p.Y)>limit||Abs(b.Y-a.Y)>limit||
                   Abs(b.Y-old.Y)>limit||DistanceSquared(old,p)>34*34)continue;
                Stitch(steps);
            }
            prev=start;
        }
        Spray(source,radius,d,gain);
        Gravel(source,radius,d,gain);
    }

    // Foreground grit lifts from the same world cells as the travelling
    // pressure. The grains are opaque, small, irregular, and cast no hits.
    // Use the source height on launch, never drag grains up a bank.
    void Gravel(Vector3 source,float radius,float d,float gain)
    {
        if(radius<d-32||radius>d+147||d<38||eye.Y-Ground(eye)>8.4f)return;
        const float pitch=2.42f;
        int x=(int)Floor(eye.X/pitch),z=(int)Floor(eye.Z/pitch);
        for(int i=x-12;i<=x+12;i++)
        for(int j=z-12;j<=z+12;j++)
        {
            if(dirt.Count+24>dirt.Data.Length)return;
            int key=i*14531+j+721;
            var p=new Vector3((i+.5f+.434f*Signed(key,39))*pitch,0,(j+.5f+.443f*Signed(key,82))*pitch);
            float span=DistanceSquared(new(eye.X,0,eye.Z),p);
            if(span>27*27||span<4)continue;
            float y=p.Y=Ground(p);
            if(!float.IsFinite(y)||y< -31||y>74||Abs(y-eye.Y)>5.3f)continue;
            float h=(radius-Distance(p,source))/RailWitness.SoundSpeed-.078f*Random(key,85);
            if(h<=0||h>=.42f)continue;
            var axis=Norm(new Vector3(p.X-source.X,0,p.Z-source.Z),UnitZ);
            Vector3 drift=axis*(18+24*Random(key,77))+Cross(axis,UnitY)*(Signed(key,92)*6.4f);
            float rise=h*(5.9f+12.2f*Random(key,155)-24*h);
            var at=p+drift*Drag(h,2.78f)+UnitY*rise;
            float range=DistanceSquared(at,eye);
            if(rise<=0||range>22*22||range<.27f||!InFront(at,.18f))continue;
            if(Ground(at)>at.Y-.03f||Ground((at+p)*.5f)>(at.Y+y)*.5f+.12f)continue;
            float weight=gain*Smooth(.42f,.27f,h)*Smooth(0,.038f,h)*Smooth(22*22,14*14,range);
            float size=(.021f+.083f*Pow(Random(key,76),3))*weight;
            var q=Quaternion.CreateFromYawPitchRoll(35*h+key%17,19*h+key%27,key%23-25*h);
            Rock(at,q,size,key);
        }
    }

    // Fixed sandy patches peel after the front, then settle. No information
    // about the target or its team is used in either of the public passes.
    void Spray(Vector3 source,float radius,float d,float gain)
    {
        if(radius<d-208||radius>d+154||d<34||eye.Y-Ground(eye)>56)return;
        const float pitch=9.5f;
        int x=(int)Floor(eye.X/pitch),z=(int)Floor(eye.Z/pitch);
        for(int i=x-12;i<=x+12;i++)
        for(int j=z-12;j<=z+12;j++)
        {
            int key=i*6691+j;
            float chance=Random(key,694);
            var p=new Vector3((i+.5f+.39f*Signed(key,510))*pitch,0,(j+.5f+.45f*Signed(key,515))*pitch);
            float y=p.Y=Ground(p);
            if(y< -35||y>85||!float.IsFinite(y))continue;
            float dist=Distance(p,eye);
            if(dist>111||dist<3||!InFront(p,6))continue;
            float lag=(radius-Distance(p,source))/RailWitness.SoundSpeed;
            if(lag<0||lag>.54f)continue;
            var axis=Norm(new Vector3(p.X-source.X,0,p.Z-source.Z),UnitZ);
            float weight=gain*Smooth(111,74,dist)*Smooth(2,11,dist)*Smooth(0,.059f,lag)*Smooth(.54f,.14f,lag);
            if(weight<.027f)continue;
            var q=p+axis*((24+25*chance)*Drag(lag,5.4f));
            q.Y=Ground(q);
            if(Abs(q.Y-y)>5.11f)continue;
            if(chance<.64f&&plumes<214)
            {
                float height=(1.48f+6.75f*chance)*weight;
                CloudAt(q+UnitY*(.57f*height),unit(1.36f),weight*(8.8f+6.55f*chance),height,
                    .27f*Signed(key,513),.349f+.12f*chance+.72f*lag,14137+key,true,true);
                if(dist<45&&dist>8&&plumes<214&&weight>.09f)
                    CloudAt(q-axis*2.58f+UnitY*(1.07f*height),unit(1.75f),weight*9.7f,.89f*height,
                        .41f*Signed(key,818),.29f+.23f*chance+.85f*lag,38215+key,true,true);
            }
            if(dist>46||chance<.13f||lag>.44f)continue;
            for(int k=0;k<7;k++)
            {
                int id=k+key*17;
                float u=Random(id,545);
                float rise=lag*(5+10*u-19*lag);
                var at=p+new Vector3(Signed(id,603)*4,0,Signed(id,605)*4)+axis*(Max(0,lag-.018f)*(26+12*u));
                float bed=Ground(at);
                if(Abs(y-bed)>4||rise<0||!InFront(at,.32f))continue;
                at.Y=bed+rise;
                float length=(.085f+.69f*u)*weight;
                var tail=at-unit(.033f+.294f*u)*length;
                if(heat.Count+18<=heat.Data.Length)Rod(tail,at,.014f+.029f*u,weight*.93f,13);
            }
            Vector3 unit(float slope)=>Norm(axis+UnitY*slope,UnitY);
        }
    }

    // A broken accelerating boundary with a hot, very short initial core.
    // The leading vertex never precedes the moving shell. On the second
    // phase there is only turbulent air. It does not traverse the target.
    void Condensation(float age,Vector3 top)
    {
        float front=Min(shot.Range,age*RailControl.Speed);
        if(front<=6)return;
        var z=shot.Axis;
        var x=Norm(Cross(top,z),UnitX);
        var y=Cross(z,x);
        const int along=61,layers=4;
        for(int band=0;band<6;band++)
        {
            if(!MistSpace(along,layers))return;
            float phase=Tau*band/6;
            for(int i=0;i<along;i++)
            {
                float u=i/(along-1f);
                float m=5+(front-6)*u;
                float delta=age-m/RailControl.Speed;
                float h=.76f*Sin(m*.037f+phase*3+delta*13)+.39f*Sin(m*.13f-phase+delta*34);
                float flare=Smooth(0,.085f,u)*Smooth(1,.899f,u);
                float shape=Smooth(-1,.29f,h+.36f*Cos(phase));
                float phi=phase+m*.048f+delta*(12+3*Sin(m*.11f));
                float size=(.65f+(.92f+.33f*h)*Min(26,delta*93))*(.8f+.12f*Sin(.066f*m));
                float force=Smooth(.39f,.027f,delta)*(.18f+.82f*shape)*flare;
                for(int j=0;j<layers;j++)
                {
                    float a=j/(layers-1f);
                    float theta=phi+.23f*a;
                    var n=x*Cos(theta)+y*Sin(theta);
                    var p=shot.Origin+z*m+n*size*(.48f+.92f*a);
                    var dir=Norm(eye-p,-sight);
                    float scatter=.22f+.78f*Pow(1-Abs(Dot(dir,n)),2);
                    float k=(j==0||j==3)?0:force*scatter;
                    var shift=new Vector2(Dot(screenX,n),Dot(screenY,n))*k;
                    shock.Add(p,n,new Vector2(.5f)+shift*.432f);
                    float heat=Smooth(.034f,.0f,delta);
                    float coverage=k*(.249f+.094f*heat);
                    mist.Add(p,n,Shade(delta<.016f?4:3,coverage));
                    if(i>0&&j>0)Stitch(layers);
                }
            }
        }
    }
}
