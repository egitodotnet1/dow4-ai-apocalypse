using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

internal sealed partial class Eruption
{
    static Vector2 Pigment(float u,float v)=>new(.05f+.90f*Sat(u),.072f+.334f*Sat(v));

    // Bounded Voronoi cuts are computed once, on the same preparation
    // worker as the optical fields. The circular domain is warped again at
    // presentation. All three points on any shared edge have the same rest
    // position, including the irregular middle cleft.
    readonly record struct Flake(Vector2 Centre,Vector2[] Belt);
    static readonly Flake[] crust=Fracture();
    static Flake[] Fracture()
    {
        const int count=94,edges=32;
        var seeds=new Vector2[count];
        for(int i=0;i<count;i++)
        {
            float a=i*2.3999632f+Signed(i,790)*.077f;
            float r=Sqrt((i+.5f)/count);
            seeds[i]=new Vector2(Cos(a),Sin(a))*r*(.96f+.055f*Signed(i,344));
        }
        var outcrop=new Flake[count];
        var polygon=new Vector2[count+edges+4];
        var temp=new Vector2[polygon.Length];
        for(int i=0;i<count;i++)
        {
            var seed=seeds[i];
            int n=edges;
            for(int k=0;k<n;k++)polygon[k]=new Vector2(Cos(Tau*k/n),Sin(Tau*k/n));
            for(int j=0;j<count;j++)
            {
                if(j==i)continue;
                var ray=seeds[j]-seed;
                float h=Vector2.Dot((seed+seeds[j])*.5f,ray);
                int m=0;
                Vector2 a=polygon[n-1];
                float da=Vector2.Dot(a,ray)-h;
                for(int k=0;k<n;k++)
                {
                    var b=polygon[k];
                    float db=Vector2.Dot(b,ray)-h;
                    if((db>0)!=(da>0))temp[m++]=Vector2.Lerp(a,b,da/(da-db));
                    if(db<=0)temp[m++]=b;
                    a=b;da=db;
                }
                n=m;
                (temp,polygon)=(polygon,temp);
            }
            var middle=Vector2.Zero;
            var belt=new Vector2[2*n];
            for(int j=0;j<n;j++)
            {
                Vector2 v=polygon[j],w=polygon[(j+1)%n],c=(v+w)*.5f;
                float l=Vector2.Distance(v,w)*.123f;
                belt[j*2]=v;
                belt[j*2+1]=c+new Vector2(Sin(31*c.X+43*c.Y),Cos(37*c.Y-47*c.X))*l;
                middle+=v/n;
            }
            outcrop[i]=new(middle,belt);
        }
        return outcrop;
    }

    // The short-lived skin of heaved earth has a displaced lip and
    // individually pitching slabs. Only the owner's Sand affects traversal.
    Vector3 Blister(Vector2 at,float size,float lift)
    {
        float r2=at.LengthSquared();
        float q=1+.041f*Sin(at.X*9+at.Y*4)+.036f*Cos(11*at.Y-at.X*5);
        float h=Max(0,1-r2);
        float undulate=Sin(12*at.Y+7*at.X)*.061f+Cos(18*at.X-15*at.Y)*.046f;
        float up=(h*(.93f+undulate)+.065f*Sin(PI*h))*lift;
        var p=field.Centre+field.Lateral*(q*size*at.X)+field.Forward*(size*at.Y*(.95f+.04f*q)+.214f*up);
        float floor=Ground(p);
        p.Y=floor+up-.09f-.33f*r2;
        return p;
    }
    void Turnover()
    {
        float life=Smooth(RailWitness.HeaveTime,.162f,t)*Smooth(.314f,.176f,t);
        if(life<.008f)return;
        var z=field.Forward;var x=field.Lateral;
        float height=Min(9.04f,field.Depth*2.75f)*life;
        float extent=Min(16.5f,Min(field.Width,field.Radius))*.87f;
        float rupture=Smooth(.105f,.163f,t);
        float loose=Smooth(.142f,.266f,t);
        float glow=Smooth(.101f,.148f,t)*Smooth(.291f,.172f,t);
        for(int j=0;j<crust.Length;j++)
        {
            ref readonly var cell=ref crust[j];
            int n=cell.Belt.Length;
            var a=cell.Centre;
            float c=Max(0,1-a.LengthSquared());
            var basePt=Blister(a,extent,height);
            if(basePt.Y<field.Centre.Y-14||basePt.Y>field.Centre.Y+21)continue;
            float seed=Random(j,820),pitch=Signed(j,822),yaw=Signed(j,725);
            float gate=Smooth(.093f+.019f*seed,.177f+.01f*pitch,t);
            float force=(.16f+.84f*c)*gate;
            float bright=glow*Smooth(.04f,.58f,c)*(.17f+.81f*Random(j,944));
            float split=.014f+force*(.067f+.17f*seed+.49f*loose);
            var shift=(x*(pitch*.35f)+z*(.36f+.43f*yaw)+UnitY*(.08f+.76f*seed))*force;
            shift+=force*loose*(z*(1+seed*6)+UnitY*(2+5*pitch)+x*(2.1f*yaw));
            float du=Random(j,671)*.57f,dv=Random(j,366)*.43f+.165f;
            var norm=Norm(UnitY+(x*(a.X*1.32f+pitch*.48f)+z*(a.Y*1.54f+yaw*.47f))*life,UnitY);
            if(!dirt.Space(1+3*(n+1))||!heat.Space(2*(n+1)))continue;
            int start=dirt.Count;
            dirt.Add(basePt+shift+UnitY*(.45f*seed*life),norm,Pigment(du+.17f,dv));
            for(int k=0;k<=n;k++)
            {
                var b=cell.Belt[k%n];var offset=b-a;
                Vector3 lip=Blister(b,extent,height);
                // No curtain across a ravine. The neighbouring plates, vapour
                // and dislodged stones remain independent at an irregular edge.
                if(Abs(lip.Y-basePt.Y)>6.4f)lip.Y=basePt.Y-1.15f;
                Vector3 top=Lerp(lip,basePt,split)+shift+UnitY*(life*(pitch*offset.X+yaw*offset.Y)*3.88f);
                Vector3 side=Norm(x*offset.X+z*offset.Y,z);
                Vector3 wall=top-UnitY*(.35f+.57f*seed+.21f*loose);
                Vector3 inside=lip-UnitY*(.54f+.33f*force);
                Vector2 uv=Pigment(du+.17f+offset.X,dv+offset.Y);
                int d=dirt.Count;
                dirt.Add(top,Norm(norm+.39f*side,norm),uv);
                dirt.Add(top,side,uv);
                dirt.Add(wall,side,Pigment(du+.17f+offset.X,.763f));
                int h=heat.Count;
                heat.Add(wall+side*.016f,side,Shade(8,bright*.82f));
                heat.Add(inside,side,Shade(6,bright));
                if(k==0)continue;
                dirt.Tri(start,d,d-3);
                dirt.Quad(d-2,d+1,d+2,d-1);
                heat.Quad(h-2,h,h+1,h-1);
            }
            if(force>.09f&&j%3==0)
            {
                float ht=(1.72f+seed*3.31f)*force;
                var lean=Norm(UnitY*(.86f+.26f*pitch)+z*.36f+x*.28f*yaw,UnitY);
                var stem=basePt+shift-lean*.71f;
                CloudAt(stem,lean,ht*(.43f+.18f*pitch),ht,pitch*.31f,
                    .03f+.163f*seed+loose*.285f,2150+j,false,j%2!=0);
            }
        }
        for(int i=0;i<15;i++)
        {
            float a=i*2.39996f;
            var lateral=x*Cos(a)+z*Sin(a);
            var foot=field.Centre+lateral*extent*(.67f+.24f*Random(i,223));
            foot.Y=Ground(foot);
            if(Abs(foot.Y-field.Centre.Y)>6.72f)continue;
            var axis=Norm(UnitY+lateral*.66f+z*.46f,UnitY);
            float span=(.8f+.72f*Random(i,157))*life;
            CloudAt(foot+axis*(.72f*span),axis,span*2.4f,span*1.86f,.33f*Signed(i,585),
                .253f+.245f*Random(i,102)+.144f*rupture,3200+i,true,true);
        }
    }

    // The gouge starts at the punched hull and runs exclusively forward.
    // At entry the real continuing shot disappears under the surface. Only
    // dust and the approved second impulse extend beyond the final contact.
    void Plough()
    {
        Vector3 x=field.Lateral,z=field.Forward;
        int samples=budget==1?8:14;
        float length=field.Length;
        for(int k=0;k<samples;k++)
        {
            float s=(k+.36f)/(samples+.3f);
            float run=2+s*(length-2);
            float age=t-.0061f-run/1190f;
            if(age<0||age>2.2f)continue;
            for(int side=-1;side<2;side+=2)
            {
                int i=2*k+(side+1)/2;
                float width=(.77f+4.1f*s)*(.74f+.43f*Random(i,182));
                var basePt=field.Point(run,side*width);
                basePt.Y=Prior(basePt);
                if(basePt.Y<-49)continue;
                float exitSpeed=42+31*Random(i,14);
                float range=exitSpeed*Drag(age,4.3f);
                var lift=Norm(z*(.61f+.22f*s)+x*(side*(.39f+.48f*s))+UnitY*(.77f+Random(i,53)*.57f),UnitY);
                var p=basePt+lift*range-UnitY*age*age*1.96f;
                float spread=(1+Random(i,47)*1.49f)*(.61f+Smooth(.007f,.20f,age))*Min(1,age*49);
                var h=range*(.79f+Random(i,46)*.43f);
                float phase=.206f+.13f*Random(i,44)+age*(.68f+.23f*Random(i,32));
                CloudAt(p-lift*h*.3f,lift,spread,Max(.45f,h),.092f*side,phase,240+i,true,(i%3)!=1);
                if(t<.48f)
                {
                    var source=basePt+UnitY*.08f+z*range*.21f;
                    Rake(source,x*side,lift,h,spread*.94f,age,i);
                }
            }
        }
        // Extra shear stays above the surface. Suppress lifted sand over
        // a cliff or a sharp discontinuity and never dig a second furrow.
        for(int j=0;j<24;j++)
        {
            float run=length+4.3f+j*6.17f;
            float u=t-RailWitness.BreakTime-(run-length)/191f;
            if(u<0||u>3.6f||run>200)continue;
            float a=Random(j,88);
            var origin=field.Point(run,Signed(j,12)*(2+.107f*run));
            float y=Prior(origin);
            if(y<-49||Abs(y-field.Centre.Y)>5.1f||Abs(Prior(origin+z*4)-y)>1.2f||
                Abs(Prior(origin-z*4)-y)>1.2f)continue;
            float size=(2.11f+2.87f*a)*Smooth(-.03f,.28f,u);
            var q=origin+z*(Drag(u,3.1f)*20);
            q.Y=y+.57f*size+u*.39f;
            CloudAt(q,z+UnitY*.355f,size,1.95f*size,.15f*Signed(j,2),.45f+.208f*u+.12f*a,400+j,true,true);
        }
    }

    void Rake(Vector3 p,Vector3 lateral,Vector3 direction,float length,float span,float u,int seed)
    {
        const int rows=9,cols=5;
        if(length<.46f||!mist.Space(rows*cols))return;
        var normal=Norm(Cross(lateral,direction),field.Forward);
        float erode=Smooth(.404f,.035f,u);
        for(int k=0;k<rows;k++)
        {
            float along=k/(float)(rows-1);
            for(int j=0;j<cols;j++)
            {
                float across=j*.5f-1;
                float rag=Sin(7*along+seed+21*u+across*.71f)+.33f*Cos(19*along+seed);
                float a=along*(1+.14f*rag);
                float rock=span*(across*(.83f-.32f*a)+.26f*rag);
                var point=p+direction*(a*length)+lateral*rock;
                point+=field.Forward*(a*a*.46f*length);
                float alpha=erode*Sin(PI*along)*(.47f+.307f*rag)*(1-Abs(across));
                mist.Add(point,normal,Shade(u<.049f?9:1,alpha));
                if(j>0&&k>0)mist.Cell(cols);
            }
        }
    }

    void BreakOpen()
    {
        float age=t-RailWitness.BreakTime;
        if(age<0)return;
        var z=field.Forward;var x=field.Lateral;var basePoint=field.Centre;
        var lean=Normalize(UnitY+z*.55f);
        float punch=Smooth(0,.42f,age);
        float up=1-Exp(-age*1.36f);
        float climb=5+15.1f*punch+11.5f*up+4.75f*age;
        float stretch=1.54f+15.4f*punch+12.15f*up;
        var centre=basePoint+UnitY*climb+z*(.45f*climb+age*2.5f);
        if(age<.385f)
        {
            float strength=Smooth(.363f,.037f,age);
            float span=4+14.83f*Smooth(0,.38f,age);
            Cone(basePoint+lean*span,x,Normalize(Cross(lean,x)),lean,span,.65f*span+1,270,age,strength,.089f);
        }

        // Hot pockets below the cap are overtaken by fast rolling gas.
        // Cool material recirculates over the crown, leaving a dark underside.
        for(int k=0;k<7;k++)
        {
            float a=age-.032f*k;
            if(a<0||a>2.3f)continue;
            float seed=Random(k,117),s=Smooth(-.028f,.35f,a);
            float w=(3.55f+8.84f*s+1.47f*seed)*(1-.12f*a);
            float angle=k*2.39996f;
            float arc=(.13f+.36f*seed)*stretch;
            Vector3 p=basePoint+lean*(5.3f+(.61f+.48f*seed)*climb)+
                (x*Cos(angle)+z*Sin(angle))*arc;
            CloudAt(p,lean,w,w*(1.21f+.52f*seed),Signed(k,17)*.65f+a*.226f,.047f+.448f*a+.121f*seed,k+2000);
        }

        // A ring of rising, overturning volume, distributed in real XZ.
        // The upper edge is large and ragged while the root remains narrow.
        int count=budget==1?12:18;
        for(int i=0;i<count;i++)
        {
            float seed=Random(i,141);
            float a=age-.042f-.133f*Random(i,86);
            if(a<0)continue;
            float spin=Tau*i/count+.13f*Signed(i,97)+a*(.051f+.045f*seed);
            float turn=a*1.012f+1.53f*seed+.663f;
            var radial=x*Cos(spin)+z*Sin(spin);
            float h=Sin(turn);
            float radialSize=stretch*(.615f+.117f*Cos(turn)+.146f*seed);
            var p=centre+radial*radialSize+UnitY*stretch*(.18f*h+.094f*Signed(i,89)-.082f);
            float radius=(.45f+.253f*seed)*stretch*Smooth(-.023f,.29f,a);
            float phase=.086f+.11f*Random(i,75)+.381f*(1-Exp(-a*.95f))+.063f*a;
            if(i%4==1)phase+=.175f;
            CloudAt(p,UnitY+radial*(.337f+h*.21f),radius,radius*(.81f+.27f*seed),
                    Signed(i,101)*1.73f-.21f*turn,phase,876+i,false,age>4.8f||i%5==3);
        }

        for(int i=0;i<17;i++)
        {
            float a=age-.039f-.036f*i;
            if(a<0)continue;
            float step=Random(i,154);
            float w=.148f+.124f*Signed(i,86);
            float lane=.15f+(.83f-step*.173f)*i/17;
            float depth=climb*lane;
            float angle=i*2.39996f+.11f*a;
            var p=basePoint+UnitY*depth+z*(.436f*depth+age*1.23f)
                    +(x*Cos(angle)+z*Sin(angle))*(w*stretch+.7f);
            float radius=stretch*(.152f+.158f*step)*Smooth(-.035f,.21f,a);
            float phase=.143f+.289f*step+.336f*(1-Exp(-a*.88f))+.064f*a;
            CloudAt(p,lean,radius,radius*1.54f,.32f*Sin(angle)+.126f*a,phase,706+i,false,i%3==2||age>3.85f);
        }

        // Distinct low wave, accelerating granular roll and long trailing soot.
        int total=budget==1?18:29;
        for(int j=0;j<total;j++)
        {
            float a=age-.031f-.071f*Random(j,11);
            if(a<0||a>6)continue;
            float phase=.218f+.167f*Random(j,17)+.147f*a+.13f*(1-Exp(-a*1.7f));
            float spin=Tau*j/total+.079f*Signed(j,70);
            float ahead=Sin(spin);
            float h=Random(j,16);
            var axis=x*Cos(spin)+z*ahead;
            float distance=(15+22*h+9*ahead)*Drag(a,1.19f);
            var p=basePoint+axis*(distance+3.2f)+z*(1.16f*a+11*up);
            float y=Ground(p);
            if(y<-48||Abs(y-basePoint.Y)>4.37f)continue;
            float radius=(3.1f+h*6.1f)*Smooth(-.06f,.458f,a);
            p.Y=y+radius*.42f+.48f*a;
            CloudAt(p,UnitY+axis*.47f,radius*1.45f,radius,.35f*Signed(j,881),phase,806+j,true,j%4!=0||a>2.1f);
        }
    }
}
