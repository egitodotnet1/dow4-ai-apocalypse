using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// Matching fittings reused from the folding seats in the same Lighter02
// material. A floor base below each post, two adjustable rudder plates and
// a back rest with two ejection handles. These are visual parts only.
internal sealed class HelmFurniture
{
    internal readonly record struct Pick(int First,int Count,int Faces);
    static readonly Pick Tray=new(13304,112,60);
    static readonly Pick[] Upright={new(13416,112,60),new(17656,34,28),new(17802,34,28),
        new(65806,40,44),new(65846,40,44),new(68466,112,60)};
    internal const int BackCount=596,BackFaces=384,PedalCount=112,PedalFaces=60;
    internal sealed class Set
    {
        internal readonly Vector3[] Points,Normals;
        internal readonly int[] Borrow,Faces;
        int k,f;
        internal Set(int count,int faces)
        {
            Points=new Vector3[count];Normals=new Vector3[count];
            Borrow=new int[count];Faces=new int[3*faces];
        }
        internal void Part(HelmHardware h,Pick p,Vector3 pivot,Vector3 location,Vector3 factor)
        {
            int start=k,first=f;
            for(int i=p.First;i<p.First+p.Count;i++)
            {
                var d=h.Points[i]-pivot;
                var n=h.Normals[i];
                Borrow[k]=i;
                Points[k]=location+new Vector3(-d.Z,d.Y,d.X)*factor;
                Normals[k]=Normalize(new Vector3(-n.Z,n.Y,n.X)/factor);
                k++;
            }
            for(int i=0;i<h.Fixed.Length;i+=3)
            {
                var j=h.Fixed[i]-p.First;
                if((uint)j>=(uint)p.Count)continue;
                for(int b=0;b<3;b++)
                {
                    j=h.Fixed[i+b]-p.First;
                    if((uint)j>=(uint)p.Count)throw new ArgumentException("Split fitting");
                    Faces[f++]=start+j;
                }
            }
            if(f-first!=p.Faces*3)throw new ArgumentException("Seat part");
        }
        internal void Validate()
        {
            if(k!=Points.Length||f!=Faces.Length)throw new ArgumentException("Incomplete furniture");
        }
    }
    internal readonly Set Back=new(BackCount,BackFaces);
    internal readonly Set[] Rudder={new(PedalCount,PedalFaces),new(PedalCount,PedalFaces)};
    internal HelmFurniture(HelmHardware h)
    {
        foreach(var p in Upright)Back.Part(h,p,new(-2.38f,2.8f,-2.85f),new(0,4.471f,8.512f),new(.891f,.643f,.371f));
        var centre=new Vector3(-2.087f,2.801f,-2.85f);
        for(int j=0;j<2;j++)
        {
            int s=j*2-1;
            Back.Part(h,Tray,centre,new(s*.352f,4.447f,9.634f),new(.162f,.52f,.18f));
            Rudder[j].Part(h,Tray,centre,new(s*.163f,4.424f,9.667f),new(.402f,.213f,.592f));
            Rudder[j].Validate();
        }
        Back.Validate();
    }
}
