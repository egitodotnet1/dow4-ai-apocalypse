using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Furniture
{
    void ForeEnd()
    {
        var flat=Quaternion.Identity;
        // Parallel sides, narrow top bevel and an actual open bottom rail.
        Housing(0,5,7,(183,34,45,144,8),(192,39,44,154,8),(216,40,44,155,8),
            (740,40,44,155,8),(784,40,45,155,8),(792,37,49,154,7));
        Housing(7,0,1,(193,32,150,160,4),(203,35,150,162,4),
            (756,35,150,162,4),(768,31,150,160,4));
        Housing(0,5,7,(363,27,21,34,4),(371,32,19,34,4),
            (766,32,19,34,4),(781,28,20,38,4));
        foreach(int z in new[]{371,447,528,610,692,772})
            Housing(7,7,1,(z-11,29,32,49,4),(z-7,32,29,51,4),
                (z+7,32,29,51,4),(z+11,29,32,49,4));
        // Four scallops cradle the support hand.
        Housing(7,7,1,(197,31,11,84,6),(207,39,6,91,6),(359,39,6,91,6),(371,33,12,83,6));
        for(int j=0;j<4;j++)
        {
            float z=226+j*41;
            Housing(1,7,0,(z-15,39,14,56,5),(z-10,45,3,58,6),
                (z+9,45,3,58,6),(z+14,39,14,56,5));
        }
        foreach(int side in new[]{-1,1})
        {
            Relief(side,39,42,7,1,(201,63),(206,51),(358,51),(368,62),(360,92),(206,92));
            Fastener(side,42,78,213,5.8f,true);
            Fastener(side,42,78,355,5.8f,true);
            Panel(new(side*40,55,568),new(1.2f,2,413),flat,0);
            Mark(side,40,108,642,1.12f,true);
            Relief(side,39.7f,41,2,1,(736,98),(741,92),(792,92),(792,109),(741,109),(736,104));
            for(int j=0;j<4;j++)
                Panel(new(side*40,51,398+j*110),new(1.2f,1.2f,48),flat,7);
        }
        // Swept front ears protect a thin blued blade.
        Housing(0,0,7,(743,18,149,161,3),(765,20,148,167,3),(782,20,138,175,3),(792,17,136,176,3));
        foreach(int side in new[]{-1,1})
            Relief(side,7,14,0,7,(792,163),(792,190),(784,191),(779,175),(750,155),(780,155));
        Panel(new(0,173,783),new(3,31,5),flat,1);
        Muzzle();
    }

    void Muzzle()
    {
        var flat=Quaternion.Identity;
        var bore=new Vector3(0,Model.Axis.Y*1000,0);
        float end=Model.Axis.Z*1000;
        Revolve(bore,flat,40,(781,18,2),(799,18,0),(800,29,2),(801,34,7),
            (804,37,1),(836,37,7),(888,37,7),(end-4,37,7),(end-1,36,1),
            (end,35,7),(end,26,0),(end-1,25,1),(end-2,25,2),(end-2,10,0),
            (end-5,9,2),(end-72,9,2),(end-72,.16f,2));
        // Pairs of long recessed slots, following the cylinder's contour.
        for(int j=0;j<4;j++)
        {
            var q=Quaternion.CreateFromAxisAngle(UnitZ,MathF.PI*(.193f+j*.5f));
            var p=bore+Transform(new Vector3(36.7f,0,846),q);
            Panel(p,new(1.9f,10,53),q,2);
            var radial=q*Quaternion.CreateFromAxisAngle(UnitY,MathF.PI*.5f);
            foreach(int endSign in new[]{-1,1})
                Revolve(p+UnitZ*(endSign*26),radial,12,(-2,5,0),(.94f,5,2),(.95f,.07f,2));
        }
        Ring(bore,flat,888,37.3f,1.4f,7,40);
    }
}
