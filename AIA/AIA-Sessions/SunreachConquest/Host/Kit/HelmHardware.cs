using System;
using System.Numerics;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

// The first close Lighter02 interior has two three-piece hand controls. Keep
// every triangle and material slot, including the donor's original red buttons.
// This operation takes place once, before the original mesh becomes unreadable.
internal sealed class HelmHardware
{
    const string Housing="9F56295E1B10B869966CBB9EF7609A3AED7E248D9B682A3565E9CE87BDA672CB";
    const string Topology="D81A998C19BFC15863A643F7459AB19123E2C93FFB67813CB8199F9F2E52FC68";
    internal const int Count=70986,FaceCount=40668,LeverCount=114,LeverFaces=96;
    internal readonly int[] Fixed=new int[(FaceCount-2*LeverFaces)*3];
    internal readonly int[][] Moving={new int[LeverFaces*3],new int[LeverFaces*3]};
    internal readonly int[][] Corners={new int[LeverCount],new int[LeverCount]};
    internal readonly Vector3[] Points=new Vector3[Count],Normals=new Vector3[Count];
    internal const float Bottom=4.431f,Top=4.622f;
    static void Need(bool ok){if(!ok)throw new ArgumentException("Unrecognized pilot console");}
    internal static HelmHardware Match(float[] v,int[] faces)
    {
        if(v?.Length!=8*Count||faces?.Length!=FaceCount*3)return null;
        if(Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(v.AsSpan())))!=Housing||
           Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(faces.AsSpan())))!=Topology)return null;
        return new HelmHardware(v,faces);
    }
    HelmHardware(float[] v,int[] faces)
    {
        var labels=new byte[Count];
        var local=new int[Count];
        for(int i=0;i<Count;i++)
        {
            int k=i*8;
            Points[i]=new(v[k],v[k+1],v[k+2]);
            Normals[i]=new(v[k+3],v[k+4],v[k+5]);
        }
        for(int i=68158;i<68270;i++)
        {
            var p=Points[i];
            p.Y=Bottom+(p.Y-4.573f)*((Top-Bottom)/.326f);
            p.Z=8.503f+(p.Z-8.377f)*.836f;
            Points[i]=p;
            var n=Normals[i];
            Normals[i]=Normalize(new Vector3(n.X,n.Y*(.326f/(Top-Bottom)),n.Z/.836f));
        }
        for(int j=0;j<2;j++)
        {
            int side=j*2-1,index=0;
            void Piece(int first,int length,Vector3 a,Vector3 b,Vector3 c,Vector3 d,float radius)
            {
                var from=Normalize(b-a);
                var to=Normalize(d-c);
                var q=SeatMotion.Align(from,to);
                float h=(d-c).Length()/(b-a).Length();
                for(int i=first;i<first+length;i++)
                {
                    Need(labels[i]==0);
                    labels[i]=(byte)(j+1);
                    local[i]=index;
                    Corners[j][index++]=i;
                    var off=Points[i]-a;var n=Normals[i];
                    Points[i]=c+Transform(radius*off+(h-radius)*Dot(off,from)*from,q);
                    Normals[i]=Normalize(Transform(n/radius+(1/h-1/radius)*Dot(n,from)*from,q));
                }
            }
            var start=SeatMotion.Pivot(side);var grip=SeatMotion.Neutral(side);
            var axis=Normalize(grip-start);
            Vector3 tip=grip+axis*.118f;
            Piece(21764+j*86,38,new(.254f*side,4.446f,9.907f),new(.267f*side,4.724f,9.563f),
                start,grip-axis*.04f,.456f);
            Piece(68270+j*42,42,new(.267f*side,4.64f,9.58f),new(.274f*side,4.829f,9.52f),
                grip-axis*.105f,tip,.345f);
            Piece(65570+j*34,34,new(.274f*side,4.829f,9.52f),new(.274f*side,4.857f,9.519f),
                tip-axis*.003f,tip+axis*.015f,.525f);
            Need(index==LeverCount);
        }
        int[] next=new int[3];
        for(int i=0;i<faces.Length;i+=3)
        {
            int section=labels[faces[i]];
            Need(labels[faces[i+1]]==section&&labels[faces[i+2]]==section);
            for(int k=0;k<3;k++)
            {
                if(section==0)Fixed[next[0]++]=faces[i+k];
                else Moving[section-1][next[section]++]=local[faces[i+k]];
            }
        }
        Need(next[0]==Fixed.Length&&next[1]==Moving[0].Length&&next[2]==Moving[1].Length);
    }
}
