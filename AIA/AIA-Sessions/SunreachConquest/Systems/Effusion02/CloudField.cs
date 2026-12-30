using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

internal sealed partial class Eruption
{
    readonly record struct Cloud(Vector3 P,Vector3 Rise,float Width,float Height,float Angle,
        float Phase,float Order,bool Sheet,bool Thin,int Seed);
    readonly Cloud[] clouds=new Cloud[338];
    int plumes;
    internal int Parcels=>plumes;

    // Each 256 square comes from a 62-sample optical depth integration.
    // Wrap it around a convex shell so intersections and depth have volume.
    void CloudAt(Vector3 point,Vector3 vector,float width,float height,float turn,float phase,
                 int seed,bool sheet=false,bool thin=false)
    {
        if(!(width>.024f&&height>.024f&&phase>=0&&phase<.995f))return;
        Vector3 to=point-eye;
        float d=Dot(to,sight);
        float radius=Max(width,height);
        if(d<-radius||to.LengthSquared()<.082f*radius*radius)return;
        if(plumes==clouds.Length){Clipped++;return;}
        var world=Norm(vector,UnitY);
        var p=new Cloud(point,world,width,height,turn,phase,d,sheet,thin,seed);
        int i=plumes++;
        while(i>0&&clouds[i-1].Order<d){clouds[i]=clouds[i-1];--i;}
        clouds[i]=p;
    }

    void ResolvePlumes()
    {
        for(int k=0;k<plumes;k++)
        {
            ref readonly var p=ref clouds[k];
            var mesh=p.Thin?haze:fire;
            float apparent=Max(p.Width,p.Height)/Max(1,p.Order);
            int side=apparent>.17f?9:apparent>.057f?7:5;
            if(!mesh.Space(side*side))continue;
            var towards=Norm(eye-p.P,-sight);
            var sideAxis=Norm(Cross(towards,p.Rise),screenX);
            var normalUp=Norm(Cross(sideAxis,towards),screenY);
            Vector3 up=Norm(Lerp(normalUp,p.Rise,p.Sheet ? .72f:.31f),normalUp);
            float co=Cos(p.Angle),si=Sin(p.Angle);
            Vector3 x=co*sideAxis-si*up,y=co*up+si*sideAxis;
            int frame=Math.Clamp((int)(p.Phase*63+.5f),0,63);
            int tileY=(p.Sheet?8:0)+(frame>>3);
            int tileX=frame&7;
            float curvature=Min(p.Width,p.Height)*(p.Sheet ? .25f:.54f);
            for(int i=0;i<side;i++)
            {
                float v=(float)i/(side-1),dy=2*v-1;
                for(int j=0;j<side;j++)
                {
                    float u=(float)j/(side-1),dx=2*u-1;
                    float r2=dx*dx+dy*dy;
                    float dz=Max(0,1-r2*.823f);
                    var n=Norm(towards+x*(dx*.66f)+y*(dy*.66f),towards);
                    float shear=.074f*Sin(p.Seed*.71f+3.67f*dy+p.Phase*4.31f);
                    var world=p.P+x*((dx+shear*dz)*p.Width)+y*(dy*p.Height)+towards*(dz*curvature);
                    // Taper the curtain into the moving rim. Keep the original
                    // UV gutters. No separate horizontal decal under the fire.
                    float s=((p.Seed&1)!=0?1-u:u);
                    float du=(.5f+255*s)/256,dv=(.5f+255*v)/256;
                    mesh.Add(world,n,new((tileX+du)/8,(tileY+dv)/16));
                    if(i>0&&j>0)mesh.Cell(side);
                }
            }
        }
    }

    // Faceted, tapered hot fragments. Short contact streaks stop travelling
    // when their carrier cools. They do not draw a persistent line to a victim.
    void Rod(Vector3 a,Vector3 b,float width,float intensity,int colour)
    {
        var vector=b-a;
        if(vector.LengthSquared()<.00001f||intensity<.004f||!heat.Space(18))return;
        var z=Normalize(vector);
        var x=Norm(Cross(z,UnitY),UnitX);var y=Cross(z,x);
        for(int i=0;i<3;i++)
        {
            float r=(i==0 ? .21f:i==1?1f:.09f)*width;
            var p=i==0?a:i==1?Lerp(a,b,.72f):b;
            float alpha=i==0 ? .016f:i==1 ? .762f:.29f;
            for(int j=0;j<6;j++)
            {
                float angle=j*Tau/5;
                var normal=x*Cos(angle)+y*Sin(angle);
                heat.Add(p+r*normal,normal,Shade(colour,alpha*intensity));
                if(i>0&&j>0)heat.Cell(6);
            }
        }
    }

    // A widening caustic with a graded edge. Its small axis drifts with
    // the visible exit. Attenuate at the eye to avoid a solid near screen.
    void Gleam(Vector3 point,Vector3 axis,float radius,float aspect,float gain,int colour,int seed)
    {
        const int spokes=22,levels=6;
        if(radius<.04f||gain<.001f||!heat.Space(spokes*levels))return;
        var delta=eye-point;
        float band=Smooth(.46f,Max(radius*.7f,2.4f),delta.Length());
        var toward=Norm(delta,-sight);
        var side=Norm(Cross(toward,axis),screenY);
        var along=Norm(Cross(side,toward),screenX);
        float width=1+(aspect-1)*Abs(Dot(along,axis));
        for(int j=0;j<levels;j++)
        {
            float r=(float)j/(levels-1);
            float fade=Pow(1-r,2.62f);
            for(int i=0;i<spokes;i++)
            {
                float spin=Tau*i/(spokes-1);
                float curl=Sin(5*spin+seed+63*t)+.451f*Cos(9*spin-seed+41*t);
                float reach=r*radius*(1+.108f*curl);
                var normal=Norm(toward+side*Sin(spin)*r+along*Cos(spin)*r,toward);
                var q=point+side*(reach*Sin(spin))+along*(width*reach*Cos(spin))+toward*(.42f*radius*(1-r*r));
                heat.Add(q,normal,Shade(colour,gain*band*fade*(1+.216f*curl)));
                if(i*j!=0)heat.Cell(spokes);
            }
        }
    }
    void PunchThrough(Vector3 centre,Vector3 x,Vector3 y,Vector3 z,float gain)
    {
        float strength=Smooth(.075f,.004f,t)*gain;
        float flash=Smooth(.041f,.0055f,t)*gain;
        float exit=field.Accepted?Distance(centre,field.Entry):6.38f;
        float s=Min(exit,Max(2.38f,t*RailControl.Speed));
        float tint=Smooth(.102f,.027f,t)*gain;
        Gleam(centre-z*2.63f,z,4.35f+31*t,1.17f,flash*.77f,4,7);
        Gleam(centre+z*1.95f,z,4.61f+56*t,1.24f,strength*.72f,5,41);
        if(field.Accepted&&s>=exit)
        {
            var hole=field.Entry+UnitY*.26f;
            Gleam(hole,z,1.78f+t*36,1.93f,tint*.72f,6,16);
            Gleam(hole,z,3.76f+t*44,1.18f,tint*.127f,7,85);
        }
        for(int i=0;i<13;i++)
        {
            float a=(i+.34f)/13;
            float u=t-s*a/RailControl.Speed;
            if(u<0||u>.115f)continue;
            float offset=(.178f+u*35)*Sin(4*i+t*152);
            var q=centre+z*(a*s)+UnitY*(u*13)+x*offset;
            q+=y*(.21f*Signed(i,173)+u*9);
            float strengthHere=strength*(.27f+.43f*Random(i,93));
            Gleam(q,z,.34f+.32f*Random(i,23)+22*u,2.36f,strengthHere,i>6?6:4,41+i);
            float r=(.36f+.48f*Random(i,268)+u*18)*Smooth(.099f,.017f,u);
            CloudAt(q,z+UnitY*.22f,r,r*2.75f,Signed(i,5)*.19f,.087f+.135f*Random(i,26)+u*4,328+i,false,true);
        }
        Gleam(centre+z*(3.2f+18*t)+UnitY*(19*t),z,3.16f+62*t,1.83f,.27f*tint,7,610);
    }

    void Entry(bool directed)
    {
        var z=directed?shot.Axis:Norm(shot.Impact-eye,sight);
        var x=Norm(Cross(UnitY,z),UnitX);
        var y=Cross(z,x);
        var centre=shot.Impact;
        float distance=Distance(eye,centre);
        float f=Smooth(1.2f,7,distance);
        if(!directed)
        {
            CloudAt(centre,UnitY,2.41f,2.19f,t,.272f+t*2.32f,21);
            return;
        }
        if(t<.186f)
        {
            float punch=Smooth(.073f,.008f,t);
            float pinch=Smooth(0,.016f,t)*Smooth(.163f,.086f,t);
            if(t<.106f)PunchThrough(centre,x,y,z,f);
            // The pocket goes dark after the short entry flash. Its back
            // opens before the massive, independent ground event starts.
            Vortex(centre,x,y,z,punch,pinch,f);
            float tip=Min(16f,.9f+t*266);
            Cone(centre+z*tip,x,y,z,tip*.98f,2+t*40,19,t,Smooth(.181f,.013f,t)*f,.145f);
        }
        for(int i=0;i<18;i++)
        {
            float u=t-.0025f*i;
            if(u<0||u>.67f)continue;
            float a=i*2.39996f+.21f;
            float lift=.95f+.91f*Random(i,34);
            Vector3 radial=x*Cos(a)+y*Max(-.15f,Sin(a));
            Vector3 throwAxis=Norm(z*1.98f+UnitY*lift+radial*.974f,z);
            float reach=(74+70*Random(i,14))*Drag(u,5.72f);
            float grow=Smooth(-.014f,.094f,u);
            float width=(1.61f+2.43f*Random(i,42))*(.35f+.65f*grow);
            var p=centre+throwAxis*(reach+2.28f)+radial*(.98f+u*5.8f);
            float phase=.068f+Random(i,37)*.158f+u*(1.24f+Random(i,14)*.62f);
            CloudAt(p,throwAxis,width,width*(1.18f+.91f*Random(i,715)),Signed(i,4)*.32f,phase,i,i%5==3,i%3==2||u>.361f);
        }
        for(int i=0;i<37;i++)
        {
            float age=t-.006f-.0031f*(i%8);
            if(age<0||age>.411f)continue;
            float lift=(.23f+Random(i,32)*.61f);
            var v=z*(85+47*Random(i,93))+x*(Signed(i,49)*38)+UnitY*(lift*107);
            var q=centre+v*Drag(age,4.74f)-UnitY*age*age*8;
            var prior=q-v*(.002f+.011f*Random(i,39))*Exp(-age*4.13f);
            Rod(prior,q,.033f+Random(i,42)*.121f,Smooth(.39f,.023f,age),age<.143f?6:8);
        }
        // Oily drag behind the lowest heavy fragments, on their side of
        // the impact. Its darkest part is behind the faster moving tips.
        for(int i=0;i<10;i++)
        {
            float u=t-.057f-.013f*i;
            if(u<0||u>2.58f)continue;
            float reach=(38+13*Random(i,42))*Drag(u,2.31f);
            var p=centre+z*(reach+4.1f)+x*(Signed(i,6)*(2+3*u))+UnitY*(u*5+reach*Random(i,7)*.4f);
            float r=.36f+5.4f*Smooth(0,1.34f,u);
            CloudAt(p,UnitY+z*.65f,r,r*1.13f,-.21f*u,.419f+.32f*u+Random(i,1)*.24f,95+i,false,true);
        }
    }
    void Vortex(Vector3 centre,Vector3 x,Vector3 y,Vector3 z,float punch,float pinch,float fade)
    {
        const int cols=42;
        if(!heat.Space(6*cols))return;
        for(int i=0;i<6;i++)
        for(int j=0;j<cols;j++)
        {
            float a=Tau*j/(cols-1);
            var v=Cos(a)*x+Sin(a)*y;
            float r=(.024f+.258f*i)*(.78f+.061f*Sin(a*5+21*t)+.046f*Cos(a*9))*(1.95f+7*t);
            float offset=(1.12f-.31f*i)*(1+Sin(55*t)*.31f);
            var point=centre+v*r+z*offset;
            int index=i<3?(punch>.38f?4:10):i==3?5:3;
            float alpha=i<3?(pinch*.87f+punch*.4f):i==3?punch*.97f:i==4?punch*.151f:0;
            heat.Add(point,-z,Shade(index,alpha*fade));
            if(i>0&&j>0)heat.Cell(cols);
        }
    }
}
