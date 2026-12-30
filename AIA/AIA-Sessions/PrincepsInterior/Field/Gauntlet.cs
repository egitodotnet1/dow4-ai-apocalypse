using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Furniture
{
    // Separate wrist and elbow allow the sleeve to remain attached along the full cut.
    public Furniture(bool left,bool sleeve,bool rifle=false):this(Weapon.Blade)
    {
        Palette[4]=new("Crimson plate",127,28,24,.52f,.39f);
        Palette[5]=new("Raised enamel",164,49,35,.41f,.42f);
        var flat=Quaternion.Identity;
        int side=left?-1:1;
        Vector3 wrist=Duel.Wrist(left)*1000;
        if(sleeve)
        {
            Vambrace(left);
            return;
        }
        void Bridge(Vector3 a,Vector3 b,float r,int finish)
        {
            var d=b-a;
            float length=d.Length();
            var q=Quaternion.CreateFromYawPitchRoll(MathF.Atan2(d.X,d.Z),-MathF.Asin(Math.Clamp(d.Y/length,-1,1)),0);
            Revolve(a,q,12,(-4,.1f,2),(-4,r*.79f,2),(1,r,finish),(length-2,r*.96f,finish),
                          (length+3,r*.79f,1),(length+3,.1f,2));
        }
        if(!left && !rifle) PistolSight();
        var pad=left?new Vector3(-59,-15,0):new Vector3(57,-24,-26);
        Bridge(wrist,pad,60,2);
        Bridge(wrist+UnitX*27*side,pad+UnitX*28*side,41,4);
        var yAxis=Quaternion.CreateFromAxisAngle(UnitX,-MathF.PI*.5f);
        var xAxis=Quaternion.CreateFromAxisAngle(UnitY,side*MathF.PI*.5f);
        Panel(pad+UnitX*49*side,new(25,left?105:148,left?154:114),flat,4);
        Panel(pad+UnitX*62*side,new(5,left?99:138,left?126:102),flat,5);
        Revolve(pad,xAxis,18,(62,24,0),(69,25,3),(71,23,3),(71,17,0),(73,15,4),(73,1,4));
        for(int finger=0;finger<4;finger++)
        {
            float line=60-finger*38;
            float curl=1-Math.Abs(1.35f-finger)*.054f;
            Vector3 a,b,c,d;
            if(left)
            {
                a=new(-69,17,line);b=new(-37,59*curl,line);c=new(32,59*curl,line);d=new(57,9,line);
            }
            else
            {
                float h=line-20;
                a=new(68,h,9);b=new(36,h,54*curl);c=new(-21,h,61*curl);d=new(-49,h,13);
                if(finger==0) { b=new(36,42,82);c=new(-6,42,90);d=new(-27,40,54); }
            }
            Bridge(a,pad+new Vector3(0,left?2:line,left?line:0),22,2);
            Bridge(a,b,19,4);Bridge(b,c,18.75f,2);Bridge(c,d,17,0);
            Bridge(Lerp(b,c,.1f),Lerp(b,c,.91f),19.6f,4);
            Revolve(b,left?flat:yAxis,12,(-18,14,0),(-15,21,4),(16,21,4),(18,16,1),(18,.1f,4));
        }
        if(left)
        {
            Bridge(new(-60,-59,50),new(9,-63,57),27,2);
            Bridge(new(9,-63,57),new(63,-7,39),21,4);
        }
        else
        {
            Bridge(new(36,4,-69),new(-47,12,-76),28,2);
            Bridge(new(-47,12,-76),new(-69,31,16),21,4);
        }
    }

    // A broad wrist seal, three overlapping clam-shell plates, and the corrugated elbow joint.
    // Radius varies along both axes so the sleeve has a flattened inner face where it meets the gun.
    void Vambrace(bool left)
    {
        var flat=Quaternion.Identity;
        var up=Quaternion.CreateFromAxisAngle(UnitX,-MathF.PI/2);
        int side=left?-1:1;
        Revolve(Zero,flat,32,
            (-58,.1f,2),(-49,39,2),(-33,68,2),(-27,73,0),(-12,74,2),(-9,78,1),
            (-5,88,0),(2,88,1),(5,91,4),(31,95,4),(36,94,5),(38,91,1),
            (42,85,2),(58,86,2),(69,85,0),(179,96,2),(243,99,0),(291,94,2),
            (311,86,0),(349,89,2),(390,112,4),(472,117,4),(500,105,2),(500,.1f,2));
        for(int j=0;j<4;j++) Ring(Zero,flat,45+5*j,89,3.8f,0,28);
        for(int j=0;j<6;j++) Ring(Zero,flat,299+9*j,98,6.8f,2,28);
        for(int j=0;j<3;j++)Ring(Zero,flat,-23+6*j,76,4,2,28);
        void Shell(float angle,float span,float low,float high,float radius,float growth,int finish)
        {
            Vector3 Surface(float u,float v,float d)
            {
                float a=u*span;
                float z=low+(high-low)*v;
                z+=9*u*u*(1-v)-u*u*21*v;
                z+=7*side*u*(.5f-v);
                float r=radius+growth*v+MathF.Sin(v*MathF.PI)*4+d;
                var p=new Vector3(r*MathF.Sin(a),r*MathF.Cos(a),z);
                p.X*=1.045f;
                return Transform(p,Quaternion.CreateFromAxisAngle(UnitZ,angle));
            }
            void Tile(int color,Vector3 a,Vector3 b,Vector3 c,Vector3 d)
            {
                var n=Normalize(Cross(b-a,d-a));
                Face(color,a,b,c,d,n,n);
            }
            // Inner edges are folded back into the black rubber undersuit.
            const int m=16;
            for(int i=0;i<m;i++)
            {
                float a=2f*i/m-1,b=2f*(i+1)/m-1;
                Vector3 Low(float k)=>Surface(k,.033f,0);
                Vector3 High(float k)=>Surface(k,.971f,0);
                var first=Low(a);var second=Low(b);
                Tile(0,Surface(a,0,-13),Surface(a,0,-4),Surface(b,0,-4),Surface(b,0,-13));
                Tile(5,Surface(a,0,-4),first,second,Surface(b,0,-4));
                for(int j=1;j<=5;j++)
                {
                    float t=.033f+.938f*j/5;
                    var next=Surface(a,t,0);
                    var step=Surface(b,t,0);
                    Tile(i is 0 or m-1?5:finish,first,next,step,second);
                    if(i==0) Tile(0,first,first-Normalize(new Vector3(first.X,first.Y,0))*15,
                                  next-Normalize(new Vector3(next.X,next.Y,0))*15,next);
                    if(i==m-1) Tile(0,second,step,step-Normalize(new Vector3(step.X,step.Y,0))*15,
                                   second-Normalize(new Vector3(second.X,second.Y,0))*15);
                    first=next;second=step;
                }
                Tile(1,High(a),Surface(a,1,-4),Surface(b,1,-4),High(b));
                Tile(2,Surface(a,1,-4),Surface(a,1,-14),Surface(b,1,-14),Surface(b,1,-4));
            }
        }
        Shell(MathF.PI,1.40f,67,278,93,14,4);
        Shell(side*1.78f,.475f,88,287,98,20,4);
        Shell(-side*1.64f,.32f,88,276,94,19,4);
        Shell(0,1.247f,65,260,101,24,4);
        Shell(0,1.185f,206,299,124,9,4);
        // Removable forearm service plate with a black latch, indexing marks and worn rivets.
        var tilt=Quaternion.CreateFromAxisAngle(UnitX,-.137f);
        Panel(new(4*side,118,138),new(67,8,96),tilt,0);
        Panel(new(4*side,121,138),new(62,8,92),tilt,5);
        Panel(new(4*side,123,138),new(56,6,86),tilt,4);
        Panel(new(4*side,125,136),new(32,5,46),tilt,2);
        for(int i=-2;i<=2;i++)
        {
            Panel(new(4*side,128+i*1.12f,136+i*8),new(26,3,4),tilt,i==-2?3:0);
            Panel(new(4*side,129+i*1.12f,135+i*8),new(25,2,1),tilt,1);
        }
        foreach(int edge in new[]{-1,1})
        {
            foreach(int j in new[]{-1,1})
            {
                var p=new Vector3(4*side+edge*20,126+j*4.47f,138+j*33);
                Revolve(p,tilt*up,16,(-5,5,0),(0,5,0),(1,4,1),(1.4f,.15f,0));
                Revolve(p,tilt*up,6,(1,2,2),(1.7f,2,2),(1.7f,.2f,2));
            }
            for(int j=0;j<2;j++)
            {
                var p=new Vector3(edge*54,119+j*5,229+j*36);
                Revolve(p,up,16,(-15,8,0),(3,8,1),(4,7,0),(6,6,3),(6,.15f,3));
            }
        }
    }

    void PistolSight()
    {
        // Sight line is in the pistol's local frame. Leave a true slot, with the post below the HUD pip.
        var flat=Quaternion.Identity;
        var back=Quaternion.CreateFromAxisAngle(UnitY,MathF.PI);
        Panel(new(0,266,-71),new(83,32,38),flat,0);
        Panel(new(0,282,-71),new(74,6,35),flat,1);
        Panel(new(0,286,-71),new(67,5,32),flat,2);
        for(int side=-1;side<=1;side+=2)
        {
            Panel(new(21*side,298,-71),new(20,24,24),flat,0);
            Panel(new(21*side,309,-71),new(18,4,22),flat,1);
            Revolve(new(21*side,302,-83),back,18,(0,5,2),(.8f,5,0),(2,4.3f,3),(2.3f,.1f,3));
            // Rear reinforcement and two countersunk screws, clear of the grip and barrel.
            Panel(new(34*side,179,-136),new(10,119,37),flat,0);
            Panel(new(34*side,179,-155),new(6,78,2),flat,3);
            for(int j=0;j<2;j++)
                Revolve(new(34*side,131+j*96,-154),back,12,(0,6,2),(2,6,0),(3,4,1),(3,2,0),(3,.1f,2));
        }
        Panel(new(0,271,506),new(41,22,35),flat,0);
        Panel(new(0,293,507),new(11,31,17),flat,2);
        Panel(new(0,305,506),new(10,11,19),flat,3);
    }
}
