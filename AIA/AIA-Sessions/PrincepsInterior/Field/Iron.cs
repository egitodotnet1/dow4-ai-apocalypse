using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Furniture
{
    // Fit an open sight to each supplied receiver. All dimensions here are in millimetres
    // in the weapon grip frame. Its barrel and the actual firing path stay in place.
    public static Furniture Iron(Weapon kind)
    {
        if(kind!=Weapon.Lasgun && kind!=Weapon.Plasma) throw new ArgumentException("No iron fit");
        var kit=new Furniture(kind);
        bool ion=kind==Weapon.Plasma;
        if(ion) kit.Palette[4]=new("Blue ceramic",65,157,174,.44f,.62f);
        else kit.Palette[4]=new("Ochre sight",195,140,38,.21f,.64f);
        float z=ion?187:111,front=ion?619:572;
        float baseY=ion?227:176;
        float bar=ion?268:208;
        var flat=Quaternion.Identity;
        var back=Quaternion.CreateFromAxisAngle(UnitY,MathF.PI);
        void Plate(float x,float y,float at,float wide,float high,float deep,int surface)=>
            kit.Panel(new(x,y,at),new(wide,high,deep),flat,surface);
        // Recessed notch. The two rear pins deliberately bracket the blade in the fully raised pose.
        Plate(0,baseY-5,z,ion?72:52,20,35,0);
        Plate(0,baseY+5,z,ion?70:49,4,31,1);
        Plate(0,baseY+10,z,ion?64:44,7,28,2);
        float half=ion?19:15;
        for(int i=-1;i<=1;i+=2)
        {
            float x=i*half;
            float rise=bar-baseY-7;
            Plate(x,bar-rise*.5f,z,12,rise,23,0);
            Plate(x,bar,z,11,2.5f,21,1);
            kit.Revolve(new(x,bar-7,z-11),back,16,(0,5,0),(1.9f,5,2),(2.5f,3.8f,3),(2.5f,.1f,4));
            for(int n=0;n<3;n++)
                Plate(i*(half+6.2f),bar-11-n*4,z,1.15f,2,18,2);
        }
        float deck=ion?190:141;
        Plate(-3,deck-4,front,46,19,41,0);
        Plate(0,deck+7,front,28,5,32,1);
        Plate(0,deck+15,front,19,15,22,0);
        Plate(0,(bar+deck)/2+5,front,8,bar-deck-19,15,2);
        Plate(0,bar-7,front,7.5f,8,17,4);
        if(ion)
        {
            // Barrel cage sits on the original receiver. Leave its existing vents clear.
            for(int i=0;i<7;i++)
            {
                Plate(-3,177,331+18*i,81,9,9,2);
                Plate(-3,182,331+18*i,75,5,6,4);
            }
            for(int side=-1;side<=1;side+=2)
            {
                Plate(-3+side*44,171,397,7,27,146,0);
                Plate(-3+side*44,185,397,6,2,138,1);
            }
        }
        else
        {
            Plate(-5,168,299,39,8,135,0);
            for(int i=0;i<9;i++) Plate(-5,174,241+14*i,37,5,7,i==0?3:1);
        }
        kit.Breech(ion);
        return kit;
    }
}
