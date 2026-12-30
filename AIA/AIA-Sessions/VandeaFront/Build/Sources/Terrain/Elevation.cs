// Original AI Apocalypse contributions (c) 2026 Demeisen
// SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// No Claude-assisted work. See LICENSE section 2(e). Third-party terms remain in force.
using System;
using System.IO;
using System.Linq;
using UnityEngine;
namespace DoW4AIATerrain {
 internal static partial class Work {
  // The underlying Unity terrains feed camera height and native renderers.
  // Keep the visible lake bed, navigation map and the authored rig transforms
  // untouched. Only the hidden sampling surface meets the molten waterline.
  static float[] HeightField(Terrain[] ts,float low,ref float size){
   float before=size,high=_h.Max();
   float capacity=MathF.Ceiling((high+12f-low)/32f)*32f;
   if(!float.IsFinite(capacity)||capacity>1024||capacity<=0)throw new InvalidDataException("Caldera range");
   size=Math.Max(capacity,size);
   foreach(var t in ts){
    var d=t.terrainData;
    if(Math.Abs(t.GetPosition().y-low)>.04f)throw new InvalidDataException("Uneven tile roots");
    Vector3 v=d.size;
    if(v.y!=size){d.size=new Vector3(v.x,size,v.z);t.Flush();}
   }
   var h=(float[])_h.Clone();
   if(Snow){
    if(h.Min()<low||high>low+size)throw new InvalidDataException("Winter height clipping");
    Plugin.L.LogInfo(FormattableString.Invariant($"North Vandea tile range y={low:F2} height={size:F2} crest={high:F2} res={ts[0].terrainData.heightmapResolution}"));
    return h;
   }
   using var f=new BinaryReader(File.OpenRead(Path.Combine(RootFolder,"hotspots.bin")));
   if(f.ReadUInt32()!=0x4c4f4f50||f.ReadInt32()!=1||f.ReadInt32()!=224)throw new InvalidDataException("Lake field");
   float level=f.ReadSingle();
   if(!(Math.Abs(level-78.48f)<.002f))throw new InvalidDataException("Lake height");
   Vector2[] poly=new Vector2[224];
   float minX=10000,maxX=-10000,minZ=10000,maxZ=-10000;
   for(int i=0;i<poly.Length;i++){
    float x=f.ReadSingle(),z=f.ReadSingle();
    if(!(Math.Abs(x)+Math.Abs(z)<375))throw new InvalidDataException("Shore");
    poly[i]=new Vector2(x,z);
    minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);minZ=Math.Min(minZ,z);maxZ=Math.Max(maxZ,z);
   }
   int raised=0;
   float step=2*_half*_s/(_n-1);
   for(int i=0;i<_n;i++){
    float x=_ox-_half*_s+i*step;
    if(x<minX||x>maxX)continue;
    for(int j=0;j<_n;j++){
     float z=-_oz+_half*_s-j*step;
     int at=i*_n+j;
     if(z<minZ||z>maxZ||h[at]>=level)continue;
     bool inside=false;
     var a=poly[^1];
     foreach(var b in poly){
      if((a.y>z)!=(b.y>z)&&x<a.x+(b.x-a.x)*(z-a.y)/(b.y-a.y))inside=!inside;
      a=b;
     }
     if(inside){h[at]=level;raised++;}
    }
   }
   Plugin.L.LogInfo(FormattableString.Invariant($"Sunreach tile range y={low:F2} height={before:F2}->{size:F2} level={level:F2} raised={raised} crest={high:F2} res={ts[0].terrainData.heightmapResolution}"));
   return h;
  }
  // Sample the same diagonal as the rendered grid. X indexes rows, -Z columns.
  static float SurfaceY(float[] data,float x,float z){
   float inv=(_n-1)/(2*_half*_s);
   float fi=(x-_ox+_half*_s)*inv, fj=(-z-_oz+_half*_s)*inv;
   int i=Math.Clamp((int)fi,0,_n-2),j=Math.Clamp((int)fj,0,_n-2);
   float u=fi-i,v=fj-j;int a=i*_n+j;
   return u+v<=1 ? data[a]*(1-u-v)+data[a+_n]*u+data[a+1]*v :
    data[a+_n+1]*(u+v-1)+data[a+1]*(1-u)+data[a+_n]*(1-v);
  }
  static void VerifyY(Terrain[] ts,float[] height){
   int k=Array.IndexOf(_h,_h.Max());
   float step=2*_half*_s/(_n-1);
   float peakX=_ox-_half*_s+k/_n*step,peakZ=-_oz+_half*_s-k%_n*step;
   var samples=Snow?new (string,float,float)[]{
    ("vault",1016.02f,1748.02f),("temple",-644.98f,1167.02f),("south",396.02f,387.02f),
    ("summit",peakX,peakZ),("road",899.43f,1568.01f),("ramp",1149.43f,1568.01f),
    ("yard",1320f,1230f),("south gate",1524.47f,889.43f),("gun",1200f,1050f)
   }:new (string,float,float)[]{
    ("CP6",19,43),("pool",84,-38),("west",56,-64),("crest",peakX,peakZ),
    ("slideIn",-80,-500),("slideOut",100,-500),("shock",44,553),
    ("east",122,-45),("ledge",18,53),("highroad",18,77)};
   foreach(var (area,x,z) in samples){
    float actual=float.NaN;
    foreach(var t in ts){
     var o=t.GetPosition();var sz=t.terrainData.size;
     if(x>=o.x&&x<o.x+sz.x&&z>=o.z&&z<o.z+sz.z)
      actual=t.SampleHeight(new Vector3(x,0,z))+o.y;
    }
    float want=SurfaceY(height,x,z),art=SurfaceY(_h,x,z);
    Plugin.L.LogInfo(FormattableString.Invariant($"{(Snow?"North Vandea":"Sunreach")} altitude {area} x={x:F3} z={z:F3} mesh={art:F3} target={want:F3} sample={actual:F3} delta={actual-want:F3}"));
   }
  }
 }
}
