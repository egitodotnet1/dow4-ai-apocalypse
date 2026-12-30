using System;
using System.Collections.Generic;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Model
{
    // Points in millimetres in the bind hand. Skinning stays on the existing
    // seventeen joints per hand. The ulnar and radial edges have different arcs.
    readonly record struct Cut(Vector3 P,Vector3 Out,int First,int Second,float Mix)
    {
        public Cut Rise(float mm)=>this with {P=P+Out*mm};
    }

    sealed class GlovePattern
    {
        readonly List<Vertex> vertices;
        readonly List<int> triangles;
        readonly Vector3 wrist;
        readonly float metre;
        readonly int sign,root;
        readonly Vector3[] joints;
        readonly string[] names;

        public GlovePattern(Model wearer,List<Vertex> v,List<int> f,int baseJoint,int side,float scale,Vector3 pivot)
        {
            vertices=v;triangles=f;wrist=pivot;metre=scale*.001f;
            sign=side;root=baseJoint;joints=wearer.Pivot;names=wearer.Labels;
        }

        Vector3 Point(float x,float distance,float z)=>new(x*sign,-distance,z);
        static float Bell(float p,float c,float w)
        {
            float t=(p-c)/w;
            return MathF.Exp(-t*t);
        }

        static float Ease(float x)
        {
            x=Math.Clamp(x,0,1);
            return x*x*(3-2*x);
        }

        // An independent UV island for each cut. Never interpolate through a
        // different band of the textile atlas when changing materials.
        void Sheet(int width,int length,int fabric,Func<float,float,Cut> section,bool tube=false)
        {
            int first=vertices.Count;
            int pitch=width+1;
            var grid=new Cut[(length+1)*pitch];
            for(int j=0;j<=length;j++)
            for(int i=0;i<=width;i++)
                grid[j*pitch+i]=section(tube && i==width?0:i/(float)width,j/(float)length);

            for(int j=0;j<=length;j++)
            for(int i=0;i<=width;i++)
            {
                int a=j*pitch+i;
                var c=grid[a];
                int prev=i==0?(tube?width-1:0):i-1;
                int next=i==width?(tube?1:width):i+1;
                var du=grid[j*pitch+next].P-grid[j*pitch+prev].P;
                var dv=grid[a+(j<length?pitch:0)].P-grid[a-(j>0?pitch:0)].P;
                var normal=Cross(du,dv);
                if(normal.LengthSquared()<.0000001f)normal=c.Out;
                normal=Normalize(normal);
                if(Dot(normal,c.Out)<0)normal=-normal;
                int x=c.First,y=c.Second;
                float w=c.First==c.Second?0:Math.Clamp(c.Mix,0,1);
                if(w>.5f){(x,y)=(y,x);w=1-w;}
                var uv=GloveCloth.UV(fabric,.012f+.976f*i/width,j/(float)length);
                vertices.Add(new(wrist+metre*c.P,normal,uv,new[]{x,y,0,0},new[]{1-w,w,0,0}));
            }
            void Face(int a,int b,int c)
            {
                if(Dot(Cross(grid[b].P-grid[a].P,grid[c].P-grid[a].P),grid[a].Out+grid[b].Out+grid[c].Out)<0)
                    (b,c)=(c,b);
                triangles.Add(first+a);triangles.Add(first+b);triangles.Add(first+c);
            }
            for(int j=0;j<length;j++)
            for(int i=0;i<width;i++)
            {
                int a=j*pitch+i;
                Face(a,a+1,a+pitch);
                Face(a+1,a+pitch+1,a+pitch);
            }
            if(!tube)return;
            for(int i=1;i<width-1;i++)
            {
                // Opposite ends wind in opposite directions. A seam duplicate
                // wraps the tube but does not belong in either cap.
                int end=first+length*pitch;
                bool positive=Dot(Cross(grid[i].P-grid[0].P,grid[i+1].P-grid[0].P),grid[pitch].P-grid[0].P)>0;
                int a=positive?i+1:i,b=positive?i:i+1;
                triangles.Add(first);triangles.Add(first+a);triangles.Add(first+b);
                triangles.Add(end);triangles.Add(end+b);triangles.Add(end+a);
            }
        }

        static float Rounded(float t)=>MathF.CopySign(MathF.Pow(MathF.Abs(t),.82f),t);
        static float Rim(float u,float v)
        {
            float edge=Math.Min(Math.Min(1-u,u),Math.Min(1-v,v));
            return Ease(edge*7);
        }

        Cut Palm(float d,float a)
        {
            float z=Rounded(MathF.Sin(a)),x=Rounded(MathF.Cos(a));
            float arch=Ease((d+4)/72);
            float end=Ease((d-78)/20);
            float breadth=32+12.8f*arch-21*end;
            float depth=20+3*Bell(d,30,26)-2*arch-16*end;
            float centre=1+5*arch+6*end;
            float h=centre+breadth*z;
            float back=Math.Max(0,x);
            float pad=6*Bell(d,35,24)*Bell(h,19,17)+4*Bell(d,48,32)*Bell(h,-21,13);
            float cords=0;
            for(int j=0;j<4;j++)
                cords+=Bell(h,(37-j*21)*(.51f+.49f*arch),4.7f);
            float bulge=back*(cords*1.5f*Bell(d,56,28)-2*Bell(d,14,6));
            float px=x*depth-3*arch+bulge+Math.Min(0,x)*pad;
            // The little finger starts proximal to the index and middle fingers.
            float dist=d-9*Ease((d-57)/31)*Ease((-h-1)/26);
            var at=Point(px,dist,h);
            return new(at,Normalize(Point(x,0,z)),root,root+1,Ease((d-18)/47));
        }

        void Metacarpals()
        {
            Sheet(40,40,0,(u,v)=>Palm(-12+110*v,2*MathF.PI*u),true);
            // Close-fitting curved back panel and inset padded channels. The
            // upper edge steps back before the little finger bends.
            Cut Saddle(float u,float v)
            {
                float span=(u*2-1)*(1-.122f*MathF.Pow(2*v-1,8));
                float a=span*(.94f-.09f*v)+.02f;
                float start=16+5*span*span;
                float end=74-4*span*span+4*span;
                return Palm(start+v*(end-start),a);
            }
            Sheet(20,14,2,(u,v)=>Saddle(u,v).Rise(-.86f+2.55f*Rim(u,v)));
            for(int i=0;i<4;i++)
            {
                float middle=.154f+.23f*i;
                Sheet(8,12,7,(u,v)=>{
                    float width=.111f*(1-.24f*MathF.Pow(2*v-1,6));
                    float s=middle+(2*u-1)*width;
                    float t=.075f+v*.86f+.03f*MathF.Sin(MathF.PI*u);
                    return Saddle(s,t).Rise(.26f+3.15f*Rim(u,v)+.68f*MathF.Sin(MathF.PI*u));
                });
            }
            // The reinforced heel and thenar pad follow opposing curves.
            foreach(float side in new[]{-1f,1f})
                Sheet(10,14,1,(u,v)=>{
                    float a=MathF.PI+side*(.51f+.08f*v)+(u-.5f)*(.87f-.24f*MathF.Pow(2*v-1,6));
                    return Palm(10+v*61,a).Rise(-.7f+2.35f*Rim(u,v));
                });
        }

        void Finger(int digit,Vector3 a,Vector3 b,Vector3 c,Vector3 tip,float radius)
        {
            int first=root+2+digit*3;
            joints[first]=wrist+a*metre;
            joints[first+1]=wrist+b*metre;
            joints[first+2]=wrist+c*metre;
            bool thumb=digit==4;
            var dorsal=thumb?Normalize(new Vector3(sign*.47f,.06f,.88f)):UnitX*sign;
            Vector3 Axis(float t)=>t<=1?Lerp(a,b,t):t<=2?Lerp(b,c,t-1):Lerp(c,tip,t-2);
            Cut Ring(float t,float angle)
            {
                var tangent=Normalize(Axis(t+.22f)-Axis(t-.22f));
                var up=Normalize(dorsal-tangent*Dot(dorsal,tangent));
                var across=Normalize(Cross(tangent,up));
                float k=Rounded(MathF.Cos(angle)),z=Rounded(MathF.Sin(angle));
                float cap=MathF.Pow(Ease((t-2.49f)/.57f),2);
                float size=1-.083f*t-.039f*Bell(t,.7f,.19f)+.109f*Bell(t,0,.28f)+
                    .068f*Bell(t,1,.16f)+.058f*Bell(t,2,.13f);
                if(thumb)size+=.19f*Bell(t,-.08f,.48f);
                float r=radius*size*MathF.Sqrt(1-.998f*cap);
                float flex=.085f*Bell(t,1,.076f)+.058f*Bell(t,2,.064f);
                float cushion=.121f*Bell(t,2.47f,.34f);
                float height=k*(.98f+(k<0?cushion-flex:.045f));
                var outward=Normalize(up*k+across*z);
                var centre=Axis(t)+r*(up*height+across*z)+tangent*(cap*1.5f);
                int i=Math.Clamp((int)MathF.Floor(t+.5f),0,3);
                int prior=i==0?root+1:first+i-1;
                int joint=first+Math.Min(i,2);
                return new(centre,outward,prior,joint,Ease(.5f+(t-i)*(i==0?1.64f:1.93f)));
            }
            Sheet(18,33,0,(u,v)=>Ring(-.3f+3.3f*v,2*MathF.PI*u),true);
            // A padded knuckle followed by a separate shield on each phalanx.
            void Shield(float from,float to,float angle,float lift,int material)
            {
                Sheet(10,8,material,(u,v)=>{
                    float x=u*2-1,y=v*2-1;
                    float inset=.126f*MathF.Pow(x,6);
                    float t=from+(to-from)*(inset+v*(1-2*inset));
                    float width=angle*(1-.21f*MathF.Pow(y,6));
                    float relief=-.85f+lift*Rim(u,v)+.4f*(1-x*x);
                    return Ring(t,x*width).Rise(relief);
                });
            }
            Shield(-.14f,.23f,1.08f,3.07f,7);
            Shield(.235f,.839f,.98f,2.42f,3);
            Shield(1.14f,1.83f,.917f,2.07f,3);
            Shield(2.095f,2.68f,.90f,1.47f,1);
            // A dark reinforced grip at each fingertip, stopping short of its bend.
            Sheet(8,7,2,(u,v)=>Ring(2.16f+.66f*v,MathF.PI+.96f*(2*u-1)).Rise(-.34f+1.16f*Rim(u,v)));
        }

        public void Sew()
        {
            joints[root]=wrist;
            joints[root+1]=wrist+Point(-3,48,5)*metre;
            string[] digits={"Index","Middle","Ring","Little","Thumb"};
            string name=sign>0?"Right":"Left";
            names[root]=name+" wrist liner";
            names[root+1]=name+" palm";
            for(int j=0;j<15;j++) names[root+j+2]=name+" "+digits[j/3]+" "+(j%3+1);
            Metacarpals();
            Finger(0,Point(0,88,39),Point(-1,124,41),Point(-4,147,42),Point(-8,169,42),10.81f);
            Finger(1,Point(1,91,17),Point(0,131,17),Point(-4,156,18),Point(-9,177,19),11.13f);
            Finger(2,Point(0,88,-5),Point(-1,124,-6),Point(-6,148,-6),Point(-12,169,-6),10.47f);
            Finger(3,Point(-3,81,-25),Point(-4,111,-27),Point(-10,130,-28),Point(-15,148,-28),9.31f);
            Finger(4,Point(-12,34,25),Point(-30,57,46),Point(-45,75,56),Point(-56,97,56),13.47f);
        }
    }
}
