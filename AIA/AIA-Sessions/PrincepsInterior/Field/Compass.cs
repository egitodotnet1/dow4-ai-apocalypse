using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// North is the positive Z axis of the skirmish. The moving card indicates
// where the gunner is looking, independent of the smaller hull bearing dial.
public sealed partial class Furniture
{
    public static readonly Vector3 CompassSocket=new(0,.226f,.300f);
    static readonly Quaternion Flat=Quaternion.Identity;
    public static float Sleeve(float effort)=>Math.Clamp(effort,-1,1)*.028f;
    public static Furniture Compass()
    {
        var rose=new Furniture(Weapon.Vehicle);
        rose.Revolve(Zero,Flat,52,(0,.10f,2),(0,31,2),(1,32,0),(5,32,0));
        for(int i=0;i<72;i++)
        {
            float a=-i*MathF.PI/36;
            var q=Quaternion.CreateFromAxisAngle(UnitZ,a);
            float extent=i%9==0?6:i%2==0?3.7f:2;
            int pigment=i==0?5:i%9==0?3:1;
            rose.Panel(Transform(new Vector3(0,29-extent*.5f,-.68f),q),
                        new(i%9==0?1.35f:.76f,extent,.56f),q,pigment);
        }
        void Stroke(float x,float y,float width,float length,int cardinal,float angle=0)
        {
            var q=Quaternion.CreateFromAxisAngle(UnitZ,-cardinal*MathF.PI*.5f);
            rose.Panel(Transform(new Vector3(x,y+16,-1.15f),q),new(width,length,.5f),
                q*Quaternion.CreateFromAxisAngle(UnitZ,angle),cardinal==0?3:4);
        }
        Stroke(-2.25f,0,1.4f,7,0);Stroke(2.25f,0,1.4f,7,0);
        Stroke(0,0,1.45f,8,0,.602f);
        Stroke(-2,0,1.4f,7,1);
        for(int i=-1;i<=1;i++)
        {
            Stroke(.25f,i*3,4.55f,1.18f,1);
            Stroke(0,i*3,5.24f,1.20f,2);
        }
        Stroke(2,-1.55f,1.36f,3.1f,2);Stroke(-2,1.55f,1.36f,3.1f,2);
        Stroke(-3,0,1.2f,7,3,.18f);Stroke(3,0,1.2f,7,3,-.18f);
        Stroke(-1.15f,-1.13f,1.25f,4.8f,3,-.5f);Stroke(1.15f,-1.13f,1.25f,4.8f,3,.5f);
        for(int arm=0;arm<4;arm++)
        {
            var q=Quaternion.CreateFromAxisAngle(UnitZ,arm*MathF.PI*.5f);
            rose.Panel(Transform(new Vector3(0,6,-1),q),new(1.08f,8,.64f),q,arm==0?3:1);
        }
        rose.Revolve(Zero,Flat,16,(-4,.11f,0),(-4,1.6f,3),(-3,2.8f,1),(-1,3.1f,0),(0,4,2));
        return rose;
    }

    public static Vector3 TrackSlot(int side)=>new(side*.107f,.226f,.296f);
    public static readonly Vector3 TapeSocket=new(-.078f,-.238f,.295f);
    public static Furniture Tape()
    {
        var bar=new Furniture(Weapon.Vehicle);
        bar.Panel(new(78,0,0),new(156,7,2),Flat,4);
        return bar;
    }

    public static Furniture Tab()
    {
        var cursor=new Furniture(Weapon.Vehicle);
        cursor.Panel(Zero,new(7,18,4),Flat,0);
        cursor.Panel(new(0,0,-3),new(4.4f,15,2),Flat,3);
        cursor.Panel(new(0,0,-4),new(2.2f,10,1),Flat,4);
        return cursor;
    }

    // A separate panel keeps the fittings below the 16-bit mesh limit.
    public static Furniture Mantel()
    {
        var frame=new Furniture(Weapon.Vehicle);
        void Rivet(float x,float y,float z,float scale=1)
        {
            var p=new Vector3(x,y,z);
            frame.Revolve(p,Flat,12,(-7,.2f,2),(-7,2.75f*scale,2),(-7.4f,4.8f*scale,1),
                (-6,6.3f*scale,0),(-4,7.2f*scale,0),(-3,8*scale,2),(1,8*scale,2));
            frame.Panel(p-new Vector3(0,0,7.45f),new(6*scale,1.2f*scale,1),
                Quaternion.CreateFromAxisAngle(UnitZ,(y+x)*.012f),2);
        }
        // Machined bezel and witness line above the rotating card.
        var o=CompassSocket*1000;
        frame.Revolve(o,Flat,56,(12,32.8f,2),(1,32.8f,2),(-3,33.2f,1),
            (-4.3f,34,3),(-4.3f,35,0),(-3,37,0),(-1,38,1),(5,39,0),(8,38,2),(18,38,2));
        frame.Panel(o+new Vector3(0,31,-5),new(2,11,2),Flat,3);
        for(int s=-1;s<=1;s+=2)
        {
            var slot=TrackSlot(s)*1000;
            frame.Panel(slot+UnitZ*18,new(139,50,22),Flat,0);
            frame.Panel(slot+UnitZ*6,new(130,39,8),Flat,1);
            frame.Panel(slot+UnitZ*4,new(127,36,7),Flat,2);
            frame.Panel(slot+UnitZ*3,new(71,11,6),Flat,0);
            frame.Panel(slot+UnitZ*1,new(64,5,4),Flat,2);
            for(int k=-4;k<=4;k++)
                frame.Panel(slot+new Vector3(k*7,10,0),new(1.7f,k%2==0?6:2.8f,1.4f),Flat,k==0?4:1);
            frame.Panel(slot+new Vector3(0,-11,0),new(3,6,1),Flat,3);
            frame.Panel(slot+new Vector3(s*34,0,-1),new(2,8,2),Flat,5);
            Rivet(slot.X-53,slot.Y,slot.Z,.76f);
            Rivet(slot.X+53,slot.Y,slot.Z,.76f);
            // Rolled side armour and vertical recessed pins. Everything remains
            // outside the opening even at the widest field of view.
            var crown=new Vector3(s*456,0,335);
            frame.Panel(crown+UnitZ*22,new(126,308,67),Flat,0);
            frame.Panel(crown+UnitZ*7,new(112,295,43),Flat,1);
            frame.Panel(crown-UnitZ*3,new(109,292,29),Flat,2);
            frame.Panel(crown-UnitZ*12,new(94,280,20),Flat,0);
            frame.Panel(crown-UnitZ*22,new(71,221,7),Flat,2);
            for(int k=-3;k<=3;k++)
            {
                var strip=crown+new Vector3(0,k*27,-24);
                frame.Panel(strip,new(55,12,7),Flat,0);
                frame.Panel(strip+new Vector3(0,6,-4),new(56,2,2),Flat,1);
            }
            foreach(int end in new[]{-1,1})
            {
                frame.Panel(crown+new Vector3(0,125*end,-22),new(77,8,3),Flat,2);
                Rivet(crown.X-24,125*end,313);
                Rivet(crown.X+24,125*end,313);
            }
            var lip=new Vector3(0,219*s,417);
            frame.Panel(lip,new(1250,9,42),Flat,2);
            frame.Panel(lip+UnitZ*16,new(1244,11,27),Flat,0);
            // An optically thin line at the edge of the aperture.
            frame.Panel(lip+UnitZ*23-UnitY*(s*5.5f),new(1235,1.5f,3),Flat,1);
        }
        return frame;
    }
}
