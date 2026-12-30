using System;
using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

internal sealed partial class Eruption
{
    // Native HDRP/Unlit DistortionOnly reads the signed XY offset through a
    // linear vector map. The camera-facing projection lives in UV, so looking
    // straight down the bore and looking sideways produce different warps.
    void Vapour(Vector3 p,Vector3 normal,float impulse,float visible,int colour=3)
    {
        var delta=p-eye;
        float d=Max(.001f,delta.Length());
        float facing=Abs(Dot(normal,delta))/d;
        float graze=Pow(Max(0,1-facing),3.5f);
        float clip=Smooth(.31f,3.71f,d);
        float relative=clip*(.19f+.81f*graze);
        float magnitude=relative*impulse/Max(1f,Sqrt(d*.0025f));
        var shift=new Vector2(Dot(normal,screenX),Dot(normal,screenY))*Math.Clamp(magnitude,-1f,1f);
        shock.Add(p,normal,new Vector2(.5f)+shift*.498f);
        mist.Add(p,normal,Shade(colour,visible*relative));
    }
    bool MistSpace(int rows,int cols)=>shock.Space(rows*cols)&&mist.Space(rows*cols);
    void Stitch(int stride)
    {
        shock.Cell(stride);mist.Cell(stride);
    }

    // Open, asymmetric cones and coils. The leading edge moves with the
    // shell. Later vapour has already lost the shaft's collimation.
    void Crossing(float age,Vector3 top)
    {
        Vector3 z=shot.Axis,x=Norm(Cross(top,z),UnitX),y=Cross(z,x);
        float horizon=shot.Range,front=Min(age*RailControl.Speed,horizon);
        float tail=Max(7,front-58);
        if(front>tail&&t<.009f)
        {
            var p=shot.Origin+z*front;
            float strength=Smooth(.005f,-.006f,t);
            Gleam(p,z,1.11f,7.44f,.53f*strength,4,233);
            Gleam(p-z*1.67f,z,1.8f,3.2f,.118f*strength,4,62);
            float l=front-tail;
            for(int k=1;k<7;k++)
                Gleam(p-z*(k*l/7),z,.56f+.102f*k,7.92f,.199f*strength*(1-k/7f),4,66+k);
        }
        for(int i=0;i<3;i++)
        {
            float lane=i switch {0=>.306f,1=>.715f,_=>.938f};
            float depth=lane*horizon;
            float delta=age-depth/RailControl.Speed;
            if(delta<0||delta>.165f)continue;
            float fade=Smooth(.157f,.021f,delta)*Min(1,horizon/218);
            float r=(1.7f+delta*(116+i*19))*(.88f+.17f*Signed(i,5));
            float drive=Min(front-1,depth+111*delta);
            float stretch=Min(drive-4,(9.6f+r*(.98f+.52f*Random(i,9))));
            if(stretch<.04f)continue;
            var tip=shot.Origin+drive*z;
            if(!InFront(tip,r+stretch))continue;
            Cone(tip,x,y,z,stretch,r,i,delta,fade,.07f);
        }
    }

    void Cone(Vector3 tip,Vector3 u,Vector3 v,Vector3 axis,float length,float radius,
              int seed,float age,float fade,float frost)
    {
        const int cols=55,rows=12;
        if(!(fade>.001f)||!MistSpace(rows,cols))return;
        float phase=seed*3.651f+age*8;
        for(int i=0;i<rows;i++)
        {
            float a=i/(float)(rows-1);
            float band=Sin(PI*a);
            float roll=phase+a*.69f;
            for(int j=0;j<cols;j++)
            {
                float b=(float)j/(cols-1);
                float turn=Tau*b;
                var n=Cos(turn)*u+Sin(turn)*v;
                float swirl=Sin(3*turn+.34f+roll)+.48f*Cos(7*turn-roll)+.17f*Sin(17*turn+roll);
                float slide=Sin(turn+roll)+.34f*Sin(5*turn-roll);
                float spread=(.156f+.826f*a)*(1+.097f*slide+.035f*swirl);
                float lag=length*a*(.889f+.073f*swirl);
                var p=tip+n*spread*radius-axis*lag;
                var norm=Normalize(n+axis*((.63f+.42f*a)*radius/length+.12f*swirl));
                float gap=Smooth(-.66f,.37f,swirl+.275f);
                float pulse=(.31f+.69f*gap)*fade*band;
                float wrinkle=Sin(5.86f*a+.45f*swirl-.36f);
                Vapour(p,norm,pulse*wrinkle*(.876f+.12f*slide),pulse*frost*(.31f+.69f*gap)*(.6f+.3f*slide));
                if(i!=0&&j!=0)Stitch(cols);
            }
        }
    }

    // The pressure on the sand is a moving region of the same sphere,
    // not a painted ring. Each patch is evaluated at terrain height. Folds
    // in the surface and a missing bank break up its apparent contour.
    void TerrainFront(float age)
    {
        if(age<=0||age>4.94f)return;
        Vector3 centre=field.Centre;
        float radius=age*RailWitness.SoundSpeed;
        float d=Distance(eye,centre);
        float eyeHeight=eye.Y-Ground(eye);
        float power=Smooth(2.2f,15.3f,radius)*Smooth(191,119,radius);
        if(power>.001f)Crest(centre,radius,power);
        if(age<1.43f)
        {
            // Stones echo individual pressure pickups rather than following
            // the shock indefinitely. The intervening sectors are deliberately
            // left open to preserve sight of the skirt under the mushroom.
            int n=budget==1?37:59;
            for(int i=0;i<n;i++)
            {
                float phase=i*2.39996f;
                float random=Random(i,401);
                float distance=12+(117f*i/n)+5.51f*Signed(i,478);
                var line=field.Lateral*Cos(phase)+field.Forward*Sin(phase);
                var p=centre+line*distance;
                if(radius+1<distance)continue;
                p.Y=Ground(p);
                if(p.Y<-47||Abs(p.Y-centre.Y)>14||Abs(Ground(p-line*4)-p.Y)>2.5f)continue;
                float elapsed=age-Distance(p,centre)/RailWitness.SoundSpeed;
                if(elapsed<0||elapsed>.97f)continue;
                float size=(.51f+.79f*random)*Smooth(0,.092f,elapsed)*Smooth(.974f,.56f,elapsed);
                var outflow=Norm(line+field.Forward*.17f,line);
                var axis=Norm(UnitY+outflow*(.62f+.28f*random),UnitY);
                float kick=(24+24*random)*Drag(elapsed,6);
                var q=p+outflow*kick;
                float floor=Ground(q);
                if(Abs(floor-p.Y)>2.26f)continue;
                q.Y=floor+.25f*size+1.48f*elapsed;
                float colour=.237f+.146f*random+.56f*elapsed;
                CloudAt(q,axis,size*(5.53f+.044f*distance),size*(1.82f+1.71f*random),
                        .11f*Signed(i,434),colour,3600+i,true,i%3!=0);
            }
        }
        // At long range use the viewer's small visible patch of a fixed
        // world grid. The front strikes it according to slant range, even if
        // the eye has moved or the source lies below the local ridge.
        if(d<112||d>1330||eyeHeight>30||eyeHeight<-2||radius<d-106||radius>d+237)return;
        const float stride=9.5f;
        int a=(int)Floor(eye.X/stride),b=(int)Floor(eye.Z/stride);
        float fade=Smooth(112,190,d)*Smooth(1330,900,d)*Smooth(30,11,eyeHeight);
        for(int i=a-5;i<=a+5;i++)
        for(int j=b-5;j<=b+5;j++)
        {
            int code=i*517+j;
            var p=new Vector3(stride*(i+.5f+.29f*Signed(code,101)),0,
                              stride*(j+.5f+.29f*Signed(code,107)));
            p.Y=Ground(p);
            float length=Distance(p,eye);
            if(length>=45||p.Y<-47||!InFront(p,5.87f))continue;
            float u=age-Distance(p,centre)/RailWitness.SoundSpeed;
            if(u<0||u>.471f)continue;
            float value=Random(code,35);
            var dir=p-centre;dir.Y=0;
            dir=Norm(dir,field.Forward);
            float air=Smooth(45,21,length)*Smooth(2.71f,7,length)*fade*
                Smooth(-.008f,.052f,u)*Smooth(.467f,.258f,u);
            float height=(.75f+value*1.97f)*air;
            if(height<.031f)continue;
            Vector3 q=p+dir*((18+value*11)*Drag(u,8.1f));
            q.Y=Ground(q);
            if(Abs(q.Y-p.Y)>2.88f)continue;
            var kick=UnitY+dir*(.52f+value*.47f);
            CloudAt(q+UnitY*(height*.25f),kick,5.94f*air,height,.14f*Signed(code,70),
                    .309f+.137f*value+1.28f*u,5400+code,true,true);
        }
    }

    void Crest(Vector3 centre,float r,float strength)
    {
        const int along=7,across=93;
        if(!MistSpace(along,across))return;
        float width=Min(12.61f,r*.36f+1.64f);
        for(int j=0;j<across;j++)
        {
            float angle=Tau*j/(across-1);
            var radial=field.Lateral*Cos(angle)+field.Forward*Sin(angle);
            float crinkle=Sin(7*angle+.03f*r)+.52f*Sin(17*angle-.03f*r)+.31f*Cos(33*angle);
            float irregular=Smooth(-1.2f,.24f,crinkle);
            float top=Ground(centre+radial*r);
            float ripple=(.55f+.19f*crinkle)*strength;
            float offset=(Sin(3*angle-.740f)+.5f*crinkle)*1.52f;
            int start=shock.Count;
            for(int i=0;i<along;i++)
            {
                float a=i/(float)(along-1);
                float x=Max(0,r+offset-a*width);
                var point=centre+radial*x;
                float h=Ground(point);
                float gate=Smooth(1.97f,.64f,Abs(top-h))*Smooth(13,5,Abs(h-centre.Y));
                if(gate<.005f){h=centre.Y;gate=0;}
                float wave=Sin(PI*a);
                float lift=wave*(1.36f+.61f*crinkle+.016f*r)+.32f*a;
                point.Y=h+lift-.14f;
                var normal=Norm(radial*(.79f-1.44f*a)+UnitY*(.34f+.016f*r),UnitY);
                float pulse=gate*wave*irregular*ripple;
                Vapour(point,normal,Sin(5.42f*a+.33f*crinkle)*pulse*1.52f,pulse*.157f,2);
                if(j==0||i==0)continue;
                // Do not stretch a polygon over a canyon, even when only
                // one end has lost all of its opacity.
                var other=shock.Data[start+i-along].Point;
                if(Abs(other.Y-point.Y)<3.6f&&Abs(shock.Data[start+i-1].Point.Y-point.Y)<3.6f)
                    Stitch(along);
            }
        }
    }

    // Ground and muzzle shocks are spherical delays from different audible
    // sources. Only the visible section near the eye is tessellated at range.
    // Neither surface obtains target coordinates on a muzzle-only observer.
    void Front(Vector3 centre,float age,bool muzzle)
    {
        if(age<0||age>11.7f)return;
        float r=age*RailWitness.SoundSpeed;
        float d=Distance(eye,centre);
        if(r<1.6f||r>d+112||d-r>Max(510,r*.8f))return;
        float lead=Smooth(1.6f,10,r)*Smooth(d+112,d+17,r);
        float radius=muzzle?25:39;
        float scale=lead*(muzzle ? .38f:.93f)*(.16f+.84f/Sqrt(1+r*r/(radius*radius)));
        var dir=Norm(eye-centre,sight);
        Vector3 x=Norm(Cross(UnitY,dir),screenX),y=Norm(Cross(dir,x),screenY);
        const int cols=68,rows=16;
        if(!MistSpace(cols,rows))return;
        float limit=Min(2.34f,.065f+137/Max(1,r));
        for(int i=0;i<rows;i++)
        {
            float a=i/(float)(rows-1);
            float b=limit*a;
            for(int j=0;j<cols;j++)
            {
                float angle=Tau*j/(cols-1f);
                var tangent=x*Cos(angle)+y*Sin(angle);
                var n=Cos(b)*dir+Sin(b)*tangent;
                float rip=Sin(5*angle+27*b+age*11)+.47f*Cos(11*angle-41*b)+.36f*Sin(9*angle+8*age+19*b);
                var normal=Normalize(n+tangent*(.15f*rip)+x*(.057f*Sin(13*angle+6*age)));
                var p=centre+n*(r+(.34f*Sin(4*b+age*2)+.34f*rip)*a);
                float pulse=Sin(PI*a)*(.7f+.19f*rip);
                float visible=muzzle ? .021f:.048f;
                Vapour(p,normal,(.36f*lead+scale)*pulse*(.5f+.4f*rip),visible*scale*pulse,2);
                if(i!=0&&j!=0)Stitch(cols);
            }
        }
    }
}
