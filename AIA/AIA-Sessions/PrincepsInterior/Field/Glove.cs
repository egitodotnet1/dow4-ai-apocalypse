using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Model
{
    public const int RightPalm=54,LeftPalm=71;
    public readonly int GloveSlot=-1;
    public bool Fingers=>GloveSlot>=0;

    public Model(Model source)
    {
        Identifier=source.Identifier;
        WeaponType=source.WeaponType;
        Gun=source.Gun;
        Array.Copy(source.Labels,Labels,Labels.Length);
        Array.Copy(source.Pivot,Pivot,Pivot.Length);
        var verts=new List<Vertex>(source.Mesh);
        var gloves=new List<int>();
        for(int i=0;i<2;i++)
        {
            int sign=i==0?1:-1;
            int wrist=i==0?12:40;
            int start=i==0?RightPalm:LeftPalm;
            float size=Identifier=="unit_am_assassin"?.947f:.975f;
            var origin=Pivot[wrist];
            new GlovePattern(this,verts,gloves,start,sign,size,origin).Sew();
            WristBand(verts,gloves,wrist);
            Cuff(verts,gloves,wrist,origin);
        }
        var sleeve=new List<int>(gloves);
        Lining(verts,sleeve,10);
        Lining(verts,sleeve,38);
        Mesh=verts.ToArray();
        int[] RemoveMitts(int[] indices)
        {
            var output=new List<int>();
            for(int i=0;i<indices.Length;i+=3)
            {
                bool skip=false;
                for(int k=i;k<i+3;k++) if(Mesh[indices[k]].Bones[0] is 12 or 40) skip=true;
                if(skip) continue;
                output.Add(indices[i]);output.Add(indices[i+1]);output.Add(indices[i+2]);
            }
            return output.ToArray();
        }
        GloveSlot=source.Groups.Length;
        var hand=gloves.ToArray();
        Groups=source.Groups.Select(RemoveMitts).Append(hand).ToArray();
        int[] Eyes(int[] raw)
        {
            var output=new List<int>();
            var indices=RemoveMitts(raw);
            for(int i=0;i<indices.Length;i+=3)
            {
                // Keep the arms below the deltoid, legs and belt. Shoulder pads close to the
                // eye intersect the optical axis on a downwards turn.
                bool near=false;
                for(int k=i;k<i+3;k++)
                {
                    var v=Mesh[indices[k]];
                    if((v.Bones[0] is 2 or 3 or 10 or 38) && v.Point.Y>1.218f) near=true;
                }
                if(near) continue;
                output.AddRange(new[]{indices[i],indices[i+1],indices[i+2]});
            }
            return output.ToArray();
        }
        FirstGroups=source.FirstGroups.Select(Eyes).Append(sleeve.ToArray()).ToArray();
        Whole=Groups.SelectMany(t=>t).ToArray();
        View=FirstGroups.SelectMany(t=>t).ToArray();
    }

    // Keep a fitted undersleeve from the real elbow to the shoulder when shoulder armour is culled.
    void Lining(List<Vertex> mesh,List<int> indices,int arm)
    {
        int offset=mesh.Count;
        const int n=14;
        var a=Pivot[arm];var b=Pivot[arm+1];
        var axis=Normalize(b-a);
        var side=Normalize(Cross(axis,UnitZ));
        var back=Normalize(Cross(side,axis));
        float[] at={0,.09f,.28f,.46f,.6f,.71f,.78f,.81f,.85f,.88f,.92f,.975f,1.02f,1.07f};
        float[] width={.058f,.076f,.079f,.075f,.071f,.064f,.062f,.066f,.064f,.061f,.064f,.063f,.056f,.036f};
        for(int j=0;j<at.Length;j++)
        {
            float t=at[j],weight=Math.Clamp((t-.88f)/.18f,0,1);
            for(int k=0;k<n;k++)
            {
                float angle=2*MathF.PI*k/n;
                var radial=side*MathF.Cos(angle)+back*MathF.Sin(angle);
                mesh.Add(new(Lerp(a,b,t)+radial*width[j],radial,GloveCloth.UV(1,k/(float)n,t),
                    weight>.5f?new[]{arm+1,arm,0,0}:new[]{arm,arm+1,0,0},
                    new[]{Math.Max(1-weight,weight),Math.Min(1-weight,weight),0,0}));
                if(j==0) continue;
                int p=offset+(j-1)*n+k,q=offset+(j-1)*n+(k+1)%n;
                indices.AddRange(new[]{p,p+n,q,q,p+n,q+n});
            }
        }
    }

    // A flexible, ribbed seal closes the different cuff circumferences without deforming the hand.
    static void Cuff(List<Vertex> verts,List<int> triangles,int wrist,Vector3 origin)
    {
        int baseId=verts.Count;
        const int n=26;
        var rings=new (float y,float radius)[]{(-.014f,.021f),(-.012f,.027f),(-.009f,.031f),
            (-.007f,.032f),(-.004f,.0325f),(-.002f,.0326f),(.001f,.033f),(.004f,.034f),
            (.009f,.035f),(.014f,.036f),(.019f,.038f),(.026f,.040f),(.034f,.037f)};
        for(int j=0;j<rings.Length;j++)
        {
            (float y,float radius)=rings[j];
            int l=Math.Max(0,j-1),h=Math.Min(j+1,rings.Length-1);
            float slope=(rings[h].radius-rings[l].radius)/(rings[h].y-rings[l].y);
            float fore=Math.Clamp((y+.004f)/.025f,0,1);
            for(int k=0;k<n;k++)
            {
                float a=k*2*MathF.PI/n;
                var lateral=new Vector3(MathF.Cos(a)*.87f,0,MathF.Sin(a));
                var normal=Normalize(lateral-UnitY*slope);
                verts.Add(new(origin+UnitY*y+lateral*radius,normal,GloveCloth.UV(2,k/(float)n,.5f+y*8),
                    fore>.5f?new[]{wrist-1,wrist,0,0}:new[]{wrist,wrist-1,0,0},
                    new[]{Math.Max(1-fore,fore),Math.Min(1-fore,fore),0,0}));
                if(j==0) continue;
                int p=baseId+(j-1)*n+k,q=baseId+(j-1)*n+(k+1)%n;
                triangles.AddRange(new[]{p,p+n,q,q,p+n,q+n});
            }
        }
    }
}
