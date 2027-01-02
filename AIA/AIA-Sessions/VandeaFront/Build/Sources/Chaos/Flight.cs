// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Visual time only. The battle supplies endpoints and decides every hit, miss and damage value.
using System;
using System.Numerics;
using static System.MathF;
namespace Demeisen.Chaos;
internal sealed partial class Flight {
    internal const int White=0xfff7e4,Ice=0xb7efff,Gold=0xffb32e,Rust=0xff420c;
    internal readonly Round R;
    internal readonly int Hue,Seed;
    internal Vector3 A,B;
    internal float Time,Travel,Hold;
    internal bool Contact,Suppressed,Continuous;
    internal Flight(Round r,int serial,Vector3 a,Vector3 b,float birth,float flight=-1){
        R=r;Hue=Convert.ToInt32(r.tint,16);Seed=serial;
        A=a;B=b;Time=birth;
        float dist=Vector3.Distance(a,b);
        float travel=r.speed<=0?0:dist/r.speed;
        if(r.delivery=="lob")travel=Max(.42f,travel*1.4f);
        if(r.delivery=="drop")travel=Max(.37f,travel);
        Travel=flight>0&&flight<12?flight:Math.Clamp(travel,.059f,6);
        if(r.Beam||r.delivery=="touch")Travel=0;
        if(r.delivery=="flame")Travel=Math.Clamp(Travel,.09f,.65f);
        Hold=r.family switch {
            "Melta"=>.37f,"MultiMelta"=>.44f,"Lance"=>.59f,"Lesser"=>.162f,"Charger"=>.226f,"Volkite"=>.305f,"Culverin"=>.466f,
            "LasPistol"=>.115f,"Lasgun"=>.121f,"Lascannon"=>.246f,"Bale"=>.61f,
            _ when r.delivery=="flame"=>.36f,_ when r.Beam=>.21f,_=>.05f};
    }
    internal float Splash=>Phosphor?BurnTime:R.delivery switch {
        "lob" or "shell" or "rocket" or "drop"=>.82f,"flame" or "orb" or "beam"=>.59f,
        "touch"=>.57f,"wave"=>.45f,"plasma"=>.51f,_=>.24f};
    internal float Duration=>Contact?Splash:Continuous?Hold+Travel:R.Beam?Hold:
        R.delivery=="flame"?Travel+Hold:R.delivery=="wave"?Travel*1.425f:Max(.09f,Travel+.09f);
    internal Vector3 Position(float f){
        f=Math.Clamp(f,0,1);var p=Vector3.Lerp(A,B,f);
        float distance=Vector3.Distance(A,B);
        float height=R.delivery switch {
            "lob"=>distance*(R.family=="Mortar"?.36f:.17f),"rocket"=>Min(1.5f,distance*.026f),
            "drop"=>Max(0,A.Y-B.Y)*.25f,"shell"=>Min(1.5f,distance*.009f),_=>0};
        return p+Vector3.UnitY*(height*4*f*(1-f));
    }
    internal Vector3 Tangent(float t)=>Lines.Unit(Position(t+.007f)-Position(t-.007f),Vector3.UnitX);
    float Rand(int i){
        uint x=unchecked((uint)(Seed*247631+i*115379+5473));
        x^=x>>16;x*=0x7feb352du;x^=x>>15;x*=0x846ca68bu;x^=x>>16;
        return (x&65535)*(1f/65536);
    }
    static float Sat(float t)=>Math.Clamp(t,0,1);
    // Only the moving ammunition changes scale. Measure from the firing port
    // frozen on the first draw, including height on arced and descending shots.
    internal bool Moving=>R.Moving;
    internal bool NativeFlash;
    // Resolve only the visual transit interval supplied by the host. Neither
    // combat arrival nor the point of impact is calculated from this mesh.
    internal static float Transit(float delay,float speed,float metres,float fallback){
        if(delay>0&&delay<12)return delay;
        float duration=metres/speed;
        if(float.IsFinite(speed)&&speed>0&&duration>0&&duration<12)return duration;
        return fallback;
    }
    internal const float BloomAt=1f,BloomLength=.4f;
    internal static float ScaleAt(float metres){
        float t=Sat((metres-BloomAt)/BloomLength);
        return .5f+.5f*t*t*(3f-2f*t);
    }
    float ScaleAt(Vector3 p)=>ScaleAt(Vector3.Distance(A,p));
    // For a private observer, measure an edge of the emitted core quad. The
    // flash and the impact cannot qualify. No readback in ordinary play.
    internal bool Inspect;
    internal Vector3 Centre;
    internal float Nominal,Measured;
    void Core(Lines g,int rgb,Vector3 p,float diameter,float scale,float gain,float angle=0,LightForm form=LightForm.White){
        int before=g.Count;
        g.Star(form,rgb,p,diameter*scale,gain,angle);
        if(!Inspect||g.Count!=before+4)return;
        var v=g.Paint[rgb].V;
        Nominal=diameter;Measured=Vector3.Distance(v[^1].P,v[^2].P);Centre=p;
    }
    // Preserve a single texture coordinate range over the wake. Splice the
    // one-metre shoulder into its original strip, so the rear stays narrow
    // while the nose is already full size. Most draws stay on the cheap path.
    void Wake(Lines g,LightForm form,int rgb,Vector3 start,Vector3 end,float first,float last,float power,float head,float roll=0){
        if(head<=.5f||Vector3.DistanceSquared(A,start)>2.01f&&Vector3.DistanceSquared(A,end)>2.01f){
            g.Strip(form,rgb,start,end,first*head,last*head,power,roll);
            return;
        }
        var v=end-start;
        if(v.LengthSquared()<1e-7f)return;
        float length=v.Length();
        var d=v/length;
        var width=Lines.Unit(Vector3.Cross(d,g.Eye-(start+end)*.5f),Lines.Basis(d));
        if(roll!=0)width=width*Cos(roll)+Vector3.Cross(d,width)*Sin(roll);
        float advance=Vector3.Dot(start-A,d);
        float side=Max(0,Vector3.DistanceSquared(start,A)-advance*advance);
        var p=start;
        var a=width*(first*.5f*Min(head,ScaleAt(start)));
        float prev=0;
        void Span(float t){
            if(t<=prev+.000001f)return;
            var q=start+v*t;
            var b=width*((first+(last-first)*t)*.5f*Min(head,ScaleAt(q)));
            g.Plane(form,rgb,p-a,q-b,q+b,p+a,power,prev,t);
            p=q;a=b;prev=t;
        }
        // Spatial knots follow the direction of the original texture, even
        // for reverse UV strips. Only the transition needs extra resolution.
        bool reverse=Vector3.DistanceSquared(start,A)>Vector3.DistanceSquared(end,A);
        for(int j=0;j<=4;j++){
            float radius=BloomAt+BloomLength*(reverse?4-j:j)*.25f;
            float discriminant=radius*radius-side;
            if(discriminant<0)continue;
            float crossing=((reverse?-1:1)*Sqrt(discriminant)-advance)/length;
            if(crossing>0&&crossing<1)Span(crossing);
        }
        Span(1);
    }
    internal void Draw(Lines g,float now){
        Measured=0;
        float age=now-Time;
        if(age<0||age>=Duration||Suppressed||!Lines.Valid(A)||!Lines.Valid(B))return;
        if(Contact){Hit(g,age);return;}
        if(R.delivery=="touch")return;
        if(Vector3.DistanceSquared(A,B)<.0001f)return;
        float s=R.diameter*Width;
        Vector3 d=Tangent(0);
        float flash=Sat(1-age/(.058f+Min(.075f,s*.23f)));
        if(!NativeFlash&&flash>0){
            float size=s*(R.delivery=="flame"?2.5f:R.delivery=="shell"?12:9.2f)*(Moving?.5f:1);
            Vector3 p=A+d*(size*.12f);
            g.Star(LightForm.Flare,Hue,p,size*(.7f+.55f*flash),flash*3.15f,Seed);
            g.Star(LightForm.White,White,p,size*.39f,flash*3.8f);
            g.Strip(LightForm.Ray,Hue,A,A+d*size*.88f,size*.52f,size*.13f,flash*2.85f);
            if(R.delivery is "shell" or "lob" or "rocket")
                g.Star(LightForm.Burn,Gold,A+d*.44f*size,size*1.2f,flash,Seed+age*1.1f);
        }
        switch(R.delivery){
            case "beam":Ray(g,age,d,s);return;
            case "flame":Breath(g,age,d,s);return;
            case "orb":case "plasma":Ball(g,age,s);return;
            case "wave":Wave(g,age,s);return;
            default:RoundShot(g,age,s);return;
        }
    }
    // One firing event and one impact. Attach both hot cores to the equipped
    // multi-melta's actual sockets. If a socket goes away, use one real ray.
    internal Vector3? Secondary;
    internal bool Twin(out Vector3 core){
        core=A;
        if(R.family!="MultiMelta"||!Secondary.HasValue||!Lines.Valid(Secondary.Value)||!Lines.Valid(A))return false;
        var mate=Secondary.Value;float span=Vector3.DistanceSquared(A,mate);
        if(span<.0001f||span>4||Vector3.DistanceSquared(mate,B)<.0001f)return false;
        core=(A+mate)*.5f;
        return Vector3.DistanceSquared(core,B)>=.0001f;
    }
    void FusionCore(Lines g,Vector3 muzzle,float w,float power,float age){
        g.Strip(LightForm.Needle,White,muzzle,B,w*.22f,w*.27f,power*4.7f);
        g.Strip(LightForm.Needle,Hue,muzzle,B,w*.61f,w*1.41f,power*2.4f);
        g.Star(LightForm.White,White,muzzle,w*.89f,power*3.6f);
        g.Star(LightForm.Star,Gold,muzzle,3.3f*w,power*1.52f,age*5);
    }
    void Ray(Lines g,float age,Vector3 d,float s){
        float power=Sat((Hold-age)/(R.family.StartsWith("Las",StringComparison.Ordinal)?.078f:.128f));
        float noise=.88f+.12f*Sin(106*age+Seed);
        float w=s*(.86f+power*.42f)*noise;
        bool paired=Twin(out var center);
        float metres=Vector3.Distance(center,B);
        if(paired)d=Lines.Unit(B-center,d);
        Vector3 start=center+d*w*.11f;
        if(Phosphor){WhiteFire(g,age,d,w,power);return;}
        if(paired){
            FusionCore(g,A,w,power,age);
            FusionCore(g,Secondary.Value,w,power,age);
        }else{
            g.Strip(LightForm.Needle,White,start,B,w*.36f,w*.38f,power*3.8f);
            g.Strip(LightForm.Needle,Hue,start,B,w*1.9f,w*1.82f,power*2.5f);
        }
        g.Strip(LightForm.Needle,Hue,start,B,w*5.5f,w*5.5f,power*.24f);
        if(R.family is "Melta" or "MultiMelta"){
            // A broad, turbulent heat sheath and successive compression cones.
            g.Strip(LightForm.Fusion,Gold,start,B,w*6.8f,w*3.9f,power*1.24f);
            g.Strip(LightForm.Thermal,Hue,start,B,w*4.7f,w*4.7f,power*1.15f,age*13);
            g.Star(LightForm.Lens,Hue,center,12*w,power*.95f);
            g.Star(LightForm.Discharge,Gold,center,16*w,power*1.32f);
            int n=Math.Clamp((int)(metres/(w*9)),2,7);
            for(int i=0;i<n;i++){
                float f=(age*5+i/(float)n)%1;
                var p=Vector3.Lerp(center,B,f);
                float k=power*Sin(PI*f);
                g.Strip(LightForm.Fusion,Gold,p,p+d*Min(metres*(1-f),5*w),w*2.2f,w*3.6f,k*2.1f);
                if(i<2)g.Wave(Hue,p,d,w*(1.1f+.8f*f),.73f*w,k*.95f,age);
            }

        }else if(R.family=="Lance"){
            g.Strip(LightForm.Volk,Rust,A,B,6*w,6*w,power*1.62f);
            g.Strip(LightForm.Needle,White,A,B,w*1.18f,w*1.22f,power*2.8f);
            for(int i=0;i<3;i++){
                float f=(age*2.8f+i*.333f)%1;
                g.Wave(Hue,Vector3.Lerp(A,B,f),d,(1.6f+f*2.9f)*w,w,power*Sin(PI*f),age,72);
            }
        }else if(R.family=="Lascannon"){
            g.Strip(LightForm.Ramp,Hue,A,B,4.75f*w,4.75f*w,power*.45f);
        }
        g.Star(LightForm.Star,White,center,7.8f*w,power*2.9f,age*5);
        g.Star(LightForm.White,Hue,B,w*9,power*2.31f);
        g.Star(LightForm.White,White,B,w*3.2f,power*3.83f);
    }
    void Ball(Lines g,float age,float size){
        float f=age/Travel;if(f>=1)return;
        var p=Position(f);var d=Tangent(f);
        bool plasma=R.delivery=="plasma";int white=plasma?Ice:White;
        float baseSize=size*(1f+.068f*Sin(97*age+Seed)),scale=ScaleAt(p),s=baseSize*scale;
        float n=Min(Vector3.Distance(p,A),s*(plasma?12.6f:8.3f));
        if(n>.01f){
            var a=p-d*n;
            Wake(g,plasma?LightForm.Plasma:LightForm.Fusion,Hue,p,a,baseSize*3.06f,baseSize*1.92f,2.36f,scale);
            Wake(g,LightForm.Tail,Hue,a,p,baseSize*2.03f,baseSize*2.69f,.86f,scale);
            Wake(g,LightForm.Ray,white,p,p-d*n*.74f,baseSize*1.24f,baseSize*.81f,2.2f,scale);
            if(plasma)g.Star(LightForm.Ejecta,Hue,p-d*s*1.6f,s*3.7f,1.69f,-Seed-age*11.73f);
            if(!plasma)Wake(g,LightForm.Lightning,Hue,a,p,2.62f*baseSize,2.91f*baseSize,2.9f,scale,Sin(age*43));
        }
        g.Star(plasma?LightForm.Ejecta:LightForm.Steam,Hue,p,s*4.7f,2.48f,age*15.8f+Seed);
        if(!plasma){
            g.Star(R.family=="Blood"?LightForm.Blast:LightForm.Corona,Hue,p,s*3.3f,1.95f,-age*9);
            if(R.family is "Change" or "Doom" or "Pink")g.Star(LightForm.Corona,R.family=="Pink"?0xff356b:0xaf46ff,p,s*4.81f,.59f,-age*14);
        }
        Core(g,Hue,p,baseSize*4.12f,scale,2.47f);
        g.Star(LightForm.White,white,p,s*1.46f,3.94f);
        g.Star(LightForm.Star,Hue,p,s*6.76f,.98f,age*3.8f);
    }
    void RoundShot(Lines g,float age,float size){
        float f=age/Travel,fade=Sat(1-(age-Travel)/.075f);
        if(fade<=0)return;
        var p=Position(f);var d=Tangent(f);
        float scale=ScaleAt(p),s=size*scale;
        bool shell=R.delivery is "shell" or "rocket" or "lob" or "drop";
        float n=Min(Vector3.Distance(A,p),s*(shell?7.5f:19.2f));
        if(f<1){
            Wake(g,LightForm.Bolter,Hue,p-n*d,p+s*d,size*(shell?3.3f:4.7f),size*(shell?3.94f:5.83f),fade*3.72f,scale);
            Wake(g,LightForm.Tail,Hue,p-n*d,p,size*.52f,size*2.6f,fade*1.42f,scale);
            Wake(g,LightForm.Ramp,White,p-d*Min(n,s*4.24f),p+d*s*.97f,size*.29f,size*1.24f,fade*3.23f,scale);
            Core(g,White,p,1.79f*size,scale,fade*2.28f);
            if(R.family is "Inferno" or "Blight")g.Star(LightForm.Ejecta,Hue,p,4.5f*s,1.79f,Seed+age*23);
        }
        if(!shell)return;
        if(f<1){
            Wake(g,LightForm.Jet,Hue,p-d*s*2.6f,p+d*s,size*2.42f,size*1.85f,3.7f,scale);
            if(R.delivery=="rocket")Wake(g,LightForm.Fusion,Gold,p-d*Min(n,s),p-d*Min(Vector3.Distance(A,p),s*9),size*2.22f,size*3.14f,3.8f,scale);
        }
        for(int i=0;i<8;i++){
            float t=f-i*.021f;
            if(t<0||t>1)continue;
            var q=Position(t)+Vector3.UnitY*i*.034f;
            g.Star(LightForm.Mist,Hue,q,size*ScaleAt(Position(t))*(3+i*.38f),fade*(1-i/8f)*.35f,Rand(i)*7+age);
        }
    }


    void Wave(Lines g,float age,float s){
        float f=age/Travel;if(f>1.42f)return;
        Vector3 p=Position(f),d=Tangent(f);
        Wake(g,LightForm.Dyne,Hue,A,p,3.1f*s,7.4f*s,.94f*Sat(1-f),ScaleAt(p));
        for(int i=0;i<4;i++){
            float t=f-.116f*i;if(t<=0||t>=1)continue;
            var q=Position(t);
            float w=s*ScaleAt(q)*(.86f+t*3.91f);
            float k=Sat((1-t)*7)*(1-.17f*i);
            g.Wave(Hue,q,d,w,w*.27f,k*1.24f,age*4,64);
            var x=Lines.Basis(d)*w*1.19f;var y=Vector3.Cross(d,x);
            g.Plane(LightForm.Sonic,Hue,q-x-y,q+x-y,q+x+y,q-x+y,1.39f*k);
            g.Star(LightForm.White,Hue,q,3*s*ScaleAt(q),k*.66f);
        }
        if(f<1)Core(g,White,p,s*6,ScaleAt(p),1.33f,age*6,LightForm.Star);
    }
    // Retain only the last 0.65 s of muzzle motion, at most 80 samples/s.
    // A sharp turn must not bend already emitted gas onto a fresh target.
    internal sealed class Trail {
        const int Count=64;
        struct Sample {internal float At;internal Vector3 A,B;}
        readonly Sample[] ring=new Sample[Count];
        int head=-1,used;
        internal void Add(float when,Vector3 a,Vector3 b){
            if(used>0&&when-ring[head].At<.0125f)return;
            head=(head+1)&(Count-1);used=Math.Min(Count,used+1);
            ring[head]=new Sample{At=when,A=a,B=b};
        }
        internal Vector3 Travel(float at,float amount,out Vector3 axis){
            int lo=0,hi=used-1;
            while(hi>lo){
                int j=(lo+hi)/2;
                if(ring[(head-j)&(Count-1)].At<=at)hi=j;
                else lo=j+1;
            }
            var a=ring[(head-lo)&(Count-1)];
            var b=lo==0?a:ring[(head-lo+1)&(Count-1)];
            float step=Sat((at-a.At)/Max(.00001f,b.At-a.At));
            var origin=Vector3.Lerp(a.A,b.A,step);
            bool sharp=Vector3.Dot(Lines.Unit(a.B-a.A,Vector3.UnitZ),Lines.Unit(b.B-b.A,Vector3.UnitZ))<.7f;
            var end=sharp?(step<.5f?a.B:b.B):Vector3.Lerp(a.B,b.B,step);
            axis=Lines.Unit(end-origin,Vector3.UnitZ);
            return Vector3.Lerp(origin,end,amount);
        }
    }
    internal Trail Column;
    internal float Bore;
    internal float Width=1;
    void Breath(Lines g,float age,Vector3 d,float s){
        Column?.Add(Time+age,A,B);
        var u=Lines.Basis(d);var v=Vector3.Cross(d,u);
        float strength=Sat((Hold-age)/.118f);
        bool bale=R.family=="Bale",ice=R.family=="WarpFlame";
        int heart=ice?Ice:Gold,edge=ice?0x6224ff:Rust;
        float progress=Sat(age/Travel);
        var end=Vector3.Lerp(A,B,progress);
        if(age<Hold){
            if(Column==null){
                g.Strip(LightForm.Ray,heart,A,end,s*.61f,s*2.35f,strength*2.56f);
                g.Strip(LightForm.Fusion,Hue,A,end,s*1.14f,s*4.82f,strength*2.1f);
            }else{
                var lastPoint=A;
                var lastDir=d;
                for(int j=1;j<=9;j++){
                    float lo=progress*(j-1)/9,hi=progress*j/9;
                    var q=Column.Travel(Time+age-hi*Travel,hi,out var axis);
                    if(Vector3.Dot(lastDir,axis)>.72f&&Vector3.DistanceSquared(lastPoint,q)<Max(1,Vector3.DistanceSquared(A,B)*.19f)){
                        g.Strip(LightForm.Ray,heart,lastPoint,q,(lo<=0?Bore:s*(.61f+lo*1.74f)),s*(.61f+hi*1.74f),strength*2.28f);
                        g.Strip(LightForm.Fusion,Hue,lastPoint,q,(lo<=0?Bore*1.85f:s*(1.14f+lo*3.68f)),s*(1.14f+hi*3.68f),strength*1.91f);
                    }
                    lastDir=axis;lastPoint=q;
                }
            }
            g.Star(LightForm.White,White,A,Bore>0?Bore*1.75f:1.14f*s,strength*1.44f);
        }
        // Separate parcels age along the jet. The last parcel still travels after the trigger closes.
        float metres=Vector3.Distance(A,B);
        int n=Math.Clamp((int)Ceiling(metres/(s*.54f)),bale?22:28,58);
        float spacing=metres/n;
        float exposure=Math.Clamp(spacing/(s*.64f),.32f,1f);
        int last=(int)Floor(age*n/Travel);
        for(int i=0;i<=n;i++){
            int parcel=last-i;if(parcel<0)break;
            float t0=parcel*Travel/n;
            if(t0>Hold)continue;
            float f=(age-t0)/Travel;
            if(f>1||f<0)continue;
            float a=Rand(parcel)*2*PI+f*2.61f;
            float w=s*(.97f+f*(2.29f+Rand(parcel+100)*.95f));
            if(Bore>0)w=Bore+(w-Bore)*Sat(f*metres/2.25f);
            var direction=d;
            var centre=Column==null?Vector3.Lerp(A,B,f):Column.Travel(Time+t0,f,out direction);
            if(Column!=null){u=Lines.Basis(direction);v=Vector3.Cross(direction,u);}
            var p=centre+(u*Cos(a)+v*Sin(a))*(w*f*.23f)+Vector3.UnitY*(w*f*f*.16f);
            float k=Sat((1-f)*7)*Sat((Hold-t0+.04f)/.09f)*exposure;
            g.Strip(LightForm.Ramp,Hue,p-direction*spacing*1.49f,p+direction*spacing*1.49f,w*.72f,w*.72f,k*.69f);
            if((parcel&1)==1)g.Star(LightForm.Ejecta,edge,p,w*1.37f,k*1.1f,-a-1.8f*f);
            g.Star(LightForm.Burn,edge,p,w*1.44f,k*1.65f,a+f*3.4f);
            g.Star((parcel&1)==0?LightForm.Steam:LightForm.Ejecta,Hue,p,w,k*(.85f+Rand(42+parcel)*1.28f),a);
            g.Star(LightForm.White,heart,p,w*.72f,k*.58f*(1-f*.76f),a);
            if((parcel&3)==0)g.Star(LightForm.Burn,heart,p,w*.8f,k*1.21f,-a*1.7f);
            if(bale&&(parcel&3)==1)g.Star(LightForm.Blast,edge,p,1.64f*w,k*.79f,a);
        }
    }
    void Hit(Lines g,float age){
        if(Phosphor){WhiteImpact(g,age);return;}
        float f=age/Splash,s=R.diameter;
        bool blast=R.delivery is "lob" or "drop" or "shell" or "rocket";
        bool magic=R.family!="Claws"&&(R.delivery is "wave" or "orb" or "touch");
        bool heat=R.delivery=="flame"||R.family is "Melta" or "MultiMelta";
        bool ooze=R.family is "Plague" or "Rad" or "Poison" or "Touch" or "Blight";
        float r=s*(blast?14.5f:heat?8.47f:9.1f);
        if(R.delivery=="flame")r=s*4.7f;
        float k=(1-f)*(1-f),e=1-k;
        int core=R.delivery=="plasma"?Ice:ooze?0xd4ff47:blast||heat&&R.family!="WarpFlame"?Gold:White;
        var p=B+Vector3.UnitY*e*r*.055f;
        g.Star(LightForm.White,Hue,p,r*(.4f+1.41f*e),k*1.56f);
        g.Star(LightForm.Star,core,p,r*(1+e*.68f),k*3.21f,Seed+f*.59f);
        g.Star(LightForm.White,White,p,r*(.57f+e*.33f),Sat(1-f*4.81f)*3.87f);
        if(blast||heat||ooze){
            int n=blast?7:4;
            for(int i=0;i<n;i++){
                float a=i*2*PI/n;
                float radius=r*(.05f+.49f*e)*(.59f+.41f*Rand(i+23));
                var v=new Vector3(Cos(a),.4f+Rand(i*3+4),Sin(a))*radius;
                g.Star(ooze?LightForm.Ejecta:LightForm.Burn,Hue,B+v,r*(.38f+1.01f*e),1.75f*k,f*Rand(i)*2+a);
                g.Star(ooze?LightForm.Mist:LightForm.Steam,core,B+v*.68f,r*(.27f+.77f*e),1.1f*k,-a-f);
            }
            if(blast)g.Wave(Hue,p,Vector3.UnitY,r*e*.91f,.137f*r,k*.82f,Seed,72);
        }
        if(magic||R.delivery=="plasma"){
            g.Star(LightForm.Ejecta,Hue,p,r*(.46f+.86f*e),k*2.65f,-f*3.83f);
            g.Star(R.delivery=="wave"?LightForm.Sonic:LightForm.Corona,Hue,p,r*(.48f+1.13f*e),k*1.58f,f*2.73f);
            if(R.delivery=="wave")g.Wave(Hue,p,Lines.Unit(B-A,Vector3.UnitY),r*e*.76f,.15f*r,k*.92f,Seed,64);
        }
        for(int i=0;i<(blast?16:7);i++){
            float a=Rand(i)*PI*2;
            var v=Lines.Unit(new Vector3(Cos(a),Rand(i+21)*2-.34f,Sin(a)),Vector3.UnitY);
            float d=r*e*(.48f+.83f*Rand(i+63));
            var q=B+v*d-Vector3.UnitY*(f*f*r*.61f);
            g.Strip(LightForm.Tail,((i&1)==0?core:Hue),q-v*d*.36f,q,.009f*r,.036f*r,3.15f*k);
        }
    }
}

