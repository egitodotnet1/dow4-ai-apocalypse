using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Eight-sided sheet-metal sections shared by optics, bolt rifle and the Exitus.
public sealed partial class Furniture
{
    static Vector3[] Crown(float z,float half,float height,float bottom,float edge)
    {
        float start=bottom+edge;
        float step=height-edge;
        return new Vector3[]{
            new(half,start,z),new(half,step,z),new(half-edge,height,z),
            new(-half+edge,height,z),new(-half,step,z),new(-half,start,z),
            new(-half+edge,bottom,z),new(half-edge,bottom,z)};
    }

    void Laminate(Vector3[] a,Vector3[] b,int top,int side,int corner)
    {
        for(int i=0;i<8;i++)
        {
            int j=(i+1)%8;
            var normal=Normalize(Cross(a[j]-a[i],b[i]-a[i]));
            int material=i switch { 2=>top, 0 or 4=>side,6=>2,_=>corner };
            Face(material,a[i],a[j],b[j],b[i],normal,normal);
        }
    }

    void RearHousing()
    {
        var flat=Quaternion.Identity;
        Housing(0,5,7,(-79,34,63,149,7),(-67,40,56,166,8),(-55,42,53,168,9),
            (17,43,52,166,9),(25,45,58,158,9),(181,45,58,158,9),(193,39,68,151,8));
        Housing(2,0,7,(-86,34,66,147,7),(-80,36,63,151,6),(-76,36,63,151,6),
            (-72,34,65,148,6));
        // Only the sleeve around the top of the magazine stays in place.
        Housing(2,0,7,(22,40,55,82,6),(36,44,47,82,6),(174,44,47,82,6),(185,40,58,82,6));
        foreach(int side in new[]{-1,1})
        {
            var axle=Quaternion.CreateFromAxisAngle(UnitY,side*MathF.PI*.5f);
            // One light bank above the magazine between two bevelled rails.
            Relief(side,43.8f,50,7,1,(23,93),(30,86),(179,86),(187,93),(187,158),(23,158));
            Relief(side,49.9f,52,2,0,(35,103),(174,103),(174,146),(35,146));
            Panel(new(side*52.1f,104,105),new(.96f,2,125),flat,1);
            foreach(float z in new[]{69,103,137})
            {
                Revolve(new(side*51.8f,124,z),axle,20,(-.6f,10,0),(1,10,2),(2,8.1f,0),
                    (1.4f,7,2),(2.9f,6,6),(3.8f,4,6),(4,.1f,6));
            }
            // The short bolt handle travels beneath the ward.
            Relief(side,41.6f,45,5,0,(-69,71),(-62,63),(15,63),(20,72),(18,134),(-68,134));
            Mark(side,45,111,-22,1.23f,false);
            Fastener(side,45,108,-60,4.7f,true);
            Fastener(side,45,108,11,4.7f,true);
            Fastener(side,50,150,32,4.2f);
            Fastener(side,50,92,177,4.2f);
            Relief(side,44,49,2,7,(-64,70),(-60,63),(82,63),(87,68),(83,76),(-62,76));
            Panel(new(side*48.6f,68,10),new(1.7f,1.8f,130),flat,0);
        }
        // Three raised steps behind the scope and a broad single saddle.
        for(int j=0;j<3;j++)Panel(new(0,166,-52+24*j),new(71,12,17),flat,0);
        Housing(7,5,1,(23,28,151,165,6),(54,34,151,173,6),(112,34,151,173,6),(132,29,151,162,5));
        var up=Quaternion.CreateFromAxisAngle(UnitX,-MathF.PI*.5f);
        Revolve(new(0,169,-55),up,20,(0,11,0),(3,10,7),(5,7,0),(5,4,3),(5.4f,.15f,0));
        CurvedGrip();
    }

    void CurvedGrip()
    {
        // Loft the backstrap from the receiver to a flared heel.
        Vector3[] last=null;
        void Cut(float y,float z,float width,float depth)
        {
            var row=Crown(y,width,-z+depth,-z-depth,6);
            for(int j=0;j<8;j++)row[j]=new Vector3(row[j].X,row[j].Z,-row[j].Y);
            if(last==null)
            {
                Panel(new(0,y,z),new(width*2,2,depth*2),Quaternion.Identity,0);
            }
            else Laminate(row,last,0,5,7);
            last=row;
        }
        Cut(-93,-70,24,31);Cut(-85,-69,28,32);Cut(-67,-65,26,32);
        Cut(-46,-58,25,32);Cut(-22,-46,25,32);Cut(9,-22,23,31);
        Cut(24,-18,23,26);Cut(47,-23,23,24);Cut(65,-21,24,31);
        var cant=Quaternion.CreateFromAxisAngle(UnitX,.28f);
        Panel(new(0,-92,-71),new(59,10,76),cant,0);
        foreach(int side in new[]{-1,1})
        {
            Relief(side,23,27,5,0,(-94,-79),(-47,-85),(-22,-23),(8,11),(-39,12),(-77,-44));
            Fastener(side,27,-74,-81,5.3f,true);
            Fastener(side,24,31,-23,4.6f,true);
        }
        Panel(new(0,3,19),new(14,8,85),Quaternion.Identity,5);
        Panel(new(0,29,56),new(15,55,8),Quaternion.Identity,5);
        Panel(new(0,43,26),new(13,27,7),Quaternion.CreateFromAxisAngle(UnitX,.24f),2);
        Panel(new(0,21,26),new(13,22,7),Quaternion.CreateFromAxisAngle(UnitX,-.49f),2);
    }
}
