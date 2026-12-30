using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Furniture
{
    // Millimetres in the bolt rifle frame. The short overlap at y = −6 mm
    // covers the cut when seated even while recoil changes the view direction.
    public static Furniture BoltWell()
    {
        var part=new Furniture(Weapon.Bolter);
        var flat=Quaternion.Identity;
        part.Panel(new(0,-3,234),new(126,10,232),flat,2);
        part.Panel(new(0,-7,234),new(91,5,191),flat,0);
        foreach(int s in new[]{-1,1})
        {
            part.Panel(new(63*s,9,234),new(11,39,239),flat,0);
            part.Panel(new(62*s,-11,234),new(9,7,233),flat,1);
            part.Panel(new(65*s,-15,234),new(12,4,241),flat,2);
            part.Panel(new(0,7,234+s*119),new(129,33,13),flat,0);
            part.Panel(new(0,-12,234+s*119),new(125,9,11),flat,1);
            var q=Quaternion.CreateFromAxisAngle(UnitY,s*MathF.PI*.5f);
            foreach(float z in new[]{139,328})
                part.Revolve(new(s*68,11,z),q,12,(-3,8,2),(2,8,2),(3,7,1),(3.6f,4,3),(3.7f,.1f,3));
        }
        // The slideway is fixed to the port side and runs parallel to the bore.
        part.Panel(new(-73,129,85),new(12,42,222),flat,0);
        part.Panel(new(-79,129,85),new(6,25,201),flat,2);
        part.Panel(new(-82,145,85),new(4,3,207),flat,1);
        return part;
    }
    public static Furniture FeedLip()
    {
        var part=new Furniture(Weapon.Bolter);
        var flat=Quaternion.Identity;
        part.Panel(new(0,-13,234),new(112,17,218),flat,0);
        part.Panel(new(0,-4,234),new(103,5,209),flat,2);
        foreach(int s in new[]{-1,1})
        {
            part.Panel(new(s*50,0,234),new(8,19,209),flat,1);
            part.Panel(new(s*43,7,234),new(15,4,189),flat,0);
            // The upper two rounds and their feed lips are seen during extraction.
            var p=new Vector3(s*21,3+s*4,231);
            part.Revolve(p,flat,20,(-80,.1f,0),(-79,17,1),(-75,18,3),(-72,16,2),(-69,18,3),
                     (20,17,3),(27,14,1),(37,14,3),(39,13,2),(61,12,0),(76,7,3),(81,.6f,1));
            var q=Quaternion.CreateFromAxisAngle(UnitY,s*MathF.PI*.5f);
            // Tapered stamped ribs follow the curve of the magazine below the well.
            for(int i=-1;i<=1;i++)
            {
                float z=221+i*42;
                var tilt=Quaternion.CreateFromAxisAngle(UnitX,-.263f);
                part.Panel(new(50*s,-99,z+25),new(7,147,12),tilt,0);
                part.Panel(new(53*s,-93,z+23),new(3,126,4),tilt,1);
                part.Revolve(new(52*s,-44,z+10),q,12,(-3,6,2),(2,6,0),(4,5,3),(4.2f,.3f,3));
            }
        }
        return part;
    }
}
