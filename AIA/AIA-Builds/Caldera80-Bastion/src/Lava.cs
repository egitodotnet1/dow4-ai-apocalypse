// Original AI Apocalypse contributions (c) 2026 Demeisen
// SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// No Claude-assisted work. See LICENSE section 2(e). Third-party terms remain in force.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Obj=UnityEngine.Object;
namespace DoW4AIATerrain {
 internal static partial class Work {
  // Each XZ shoreline is exported in world metres from the contour used by the
  // nav and seat compilers. Only the lip of the lake extends into rock.
  sealed class Pool {
   public Vector3[] edge;
   public Vector3 centre;
   public Vector3[] seeds;
   public int rings;
   public float width,wave;
  }
  // Two dynamic meshes for the whole caldera. Reuse Il2Cpp array storage.
  sealed class Weir {
   public GameObject go;public Mesh surface;public Material skin;
   public Il2CppStructArray<Vector3> p;public Il2CppStructArray<Vector2> uv;
   public int v;
   public Weir(string name,Material m,int count,List<int> tris){
    p=new Il2CppStructArray<Vector3>(count);
    uv=new Il2CppStructArray<Vector2>(count);
    skin=m;skin.hideFlags=HideFlags.DontUnloadUnusedAsset;
    surface=new Mesh();surface.hideFlags=HideFlags.DontUnloadUnusedAsset;
    surface.name=name;surface.MarkDynamic();surface.vertices=p;
    surface.triangles=new Il2CppStructArray<int>(tris.ToArray());
    go=new GameObject(name);go.layer=_ground.layer;go.transform.SetParent(_ground.transform,false);
    go.AddComponent<MeshFilter>().sharedMesh=surface;
    var r=go.AddComponent<MeshRenderer>();r.sharedMaterial=skin;
    r.renderingLayerMask=_ground.GetComponent<MeshRenderer>().renderingLayerMask;
    r.shadowCastingMode=ShadowCastingMode.Off;
   }
   public void Vertex(Vector3 point,Vector2 st){p[v]=point;uv[v++]=st;}
   public void Submit(){
    if(v!=p.Length)throw new InvalidDataException($"Incomplete surface {v}/{p.Length}");
    surface.vertices=p;surface.uv=uv;
    surface.RecalculateNormals();surface.RecalculateBounds();
    v=0;
   }
   public void Drop(){if(go)Obj.Destroy(go);if(surface)Obj.Destroy(surface);if(skin)Obj.Destroy(skin);}
  }
  static Pool[] baths;
  static Texture2D fireTexture;
  static Weir fireLake,blisters;
  static float nextHeat,fireClock;
  static bool coolError;
  const int Faces=10,Tiers=5,Grains=4;
  const float Revolution=6.283185307f;
  static void MakeLake(){
   if(baths!=null)throw new InvalidOperationException("Pools already active");
   using var fp=new BinaryReader(File.OpenRead(Path.Combine(RootFolder,"hotspots.bin")));
   if(fp.ReadUInt32()!=0x4c4f4f50 || fp.ReadInt32()!=1)throw new InvalidDataException("Sunreach pools");
   var list=new Pool[1];int vn=0,gases=0;var sheet=new List<int>();
   for(int n=0;n<list.Length;n++){
    int count=fp.ReadInt32();float y=fp.ReadSingle();
    if(count!=224||MathF.Abs(y-78.48f)>.002f||!float.IsFinite(y))throw new InvalidDataException("Invalid lake contour");
    var s=list[n]=new Pool();
    s.edge=new Vector3[count];s.rings=29;
    s.width=154f;s.wave=.62f;
    for(int j=0;j<count;j++){
     float x=fp.ReadSingle(),z=fp.ReadSingle();
     if(!(MathF.Abs(x)+MathF.Abs(z)<375))throw new InvalidDataException("Rim XZ");
     s.centre+=(s.edge[j]=new Vector3(x,y,z));
    }
    s.centre/=count;
    if((s.centre-new Vector3(91.776056f,78.48f,-43.555908f)).sqrMagnitude>1)throw new InvalidDataException("Lake registration");
    s.centre=new Vector3(84f,78.48f,-38f);
    int origin=vn++;
    for(int k=1;k<=s.rings;k++){
     for(int j=0;j<count;j++){
      int a=vn+j,b=vn+(j+1)%count;
      sheet.Add(k==1?origin:a-count);sheet.Add(b);sheet.Add(a);
      if(k>1){sheet.Add(a-count);sheet.Add(b-count);sheet.Add(b);}
     }
     vn+=count;
    }
    // (centre on the surface, nominal bubble radius) in x,z and y.
    s.seeds=new Vector3[47];
    // Vents along the four outer insteps surround the hot metal. These remain part
    // of the magma bed when a Titan leaves the pool.
    float[] jets={-53,25.1f,-44.8f,22,-42.5f,12,-52,3.3f,
     -45.1f,-2,-33.9f,-5.1f,-31,-14,-42,-23.5f,
     53,-33.6f,42,-32.5f,37.8f,-23.1f,46,-6.85f,
     43,7,32,14,34.6f,26,51,35.16f};
    for(int j=0;j<s.seeds.Length;j++){
     // Distributed across the shared vent. Keep the largest plumes between the feet.
     float theta=2.39996323f*j+.32f;
     float r=MathF.Sqrt((j+.63f)/31);
     float x=23.2f*r*MathF.Cos(theta),z=68f*r*MathF.Sin(theta);
     if(j>=31){x=jets[2*(j-31)];z=jets[2*(j-31)+1];}
     var pt=s.centre+new Vector3(.77992854f*x-.62586858f*z,0,.62586858f*x+.77992854f*z);
     pt.y=(.675f+.312f*MathF.Sin((j+1)*3.747f))*(j<7?5.64f:j<31?3.79f:1.39f);
     s.seeds[j]=pt;
    }
    gases+=s.seeds.Length;
   }
   if(fp.BaseStream.Position!=fp.BaseStream.Length)throw new InvalidDataException("Trailing POOL records");
   var globs=new List<int>();int gn=0;
   for(int j=0;j<gases*(1+Grains);j++){
    for(int k=0;k<Tiers;k++){
     for(int h=0;h<Faces;h++){
      int a=gn+k*Faces+h,b=gn+k*Faces+(h+1)%Faces;
      if(k!=0){globs.Add(a);globs.Add(a+Faces);globs.Add(b);}
      if(k+1!=Tiers){globs.Add(b);globs.Add(a+Faces);globs.Add(b+Faces);}
     }
    }
    gn+=(Tiers+1)*Faces;
   }
   fireTexture=new Texture2D(2,2,TextureFormat.RGBA32,true);
   if(!ImageConversion.LoadImage(fireTexture,(Il2CppStructArray<byte>)File.ReadAllBytes(Path.Combine(RootFolder,"sun_lava.png")),false))throw new InvalidDataException("Missing magma field");
   fireTexture.name="Sunreach glass crust";fireTexture.wrapMode=TextureWrapMode.Repeat;
   fireTexture.filterMode=FilterMode.Trilinear;fireTexture.anisoLevel=4;fireTexture.hideFlags=HideFlags.DontUnloadUnusedAsset;
   Material Heat(Color c,float smooth){
    var m=Lit();
    m.SetTexture("_BaseColorMap",fireTexture);
    m.SetColor("_BaseColor",new Color(1f,.94f,.91f));
    m.SetFloat("_AlbedoAffectEmissive",1);m.SetFloat("_EmissiveExposureWeight",0);
    m.DisableKeyword("_EMISSIVE_COLOR_MAP");m.SetColor("_EmissiveColor",c);
    m.SetFloat("_Smoothness",smooth);m.SetFloat("_Metallic",.037f);
    return m;
   }
   fireLake=new Weir("Sunreach shared crater",Heat(new Color(1.96f,1.25f,1.01f),.215f),vn,sheet);
   blisters=new Weir("Sunreach lava fountains",Heat(new Color(3.44f,1.89f,1.04f),.38f),gn,globs);
   baths=list;coolError=false;fireClock=0;nextHeat=0;
   Simmer(Time.realtimeSinceStartup);
   Plugin.L.LogInfo($"Sunreach magma 1 pool {gases} vents {vn}+{gn} vertices, {sheet.Count/3+globs.Count/3} triangles, centre {baths[0].centre}");
  }
  static void Cool(){
   baths=null;fireLake?.Drop();fireLake=null;blisters?.Drop();blisters=null;
   if(fireTexture)Obj.Destroy(fireTexture);fireTexture=null;
   if(detail)Obj.Destroy(detail);detail=null;
  }
  static float SurfaceWave(float x,float z,float t){
   return .51f*MathF.Sin(.146f*x-.072f*z+1.42f*t)+.4f*MathF.Sin(.191f*z+.115f*x-.93f*t)+.176f*MathF.Sin(.298f*x-.376f*z+2.32f*t);
  }
  static void Globe(Vector3 c,float r,float lift,float source,float t){
   // Ring normals are recalculated on the true oblate cap and airborne globules.
   for(int j=0;j<=Tiers;j++){
    float a=(j*(1f/Tiers)-.5f)*3.14159265f;
    float section=r*MathF.Max(.0002f,MathF.Cos(a));
    float top=MathF.Sin(a)*lift;
    for(int i=0;i<Faces;i++){
     float theta=i*(Revolution/Faces);
     var unit=new Vector3(MathF.Cos(theta),0,MathF.Sin(theta));
     var p=c+unit*section;
     p.y+=top;
     blisters.Vertex(p,new Vector2(source+(p.x-c.x)*.038f,.6f+.027f*(p.z-c.z)+top*.046f-t*.07f));
    }
   }
  }
  static void Simmer(float now){
   if(baths==null||coolError||!_ground)return;
   fireClock+=MathF.Min(.1f,Time.deltaTime);
   if(now<nextHeat||Time.timeScale==0&&nextHeat!=0)return;
   nextHeat=now+.04f;
   float t=fireClock;
   try{
    foreach(var s in baths){
     for(int k=0;k<=s.rings;k++){
      float d=k/(float)s.rings;
      // Waves break in the middle. The slower outer liquid stays above the soles.
      float wave=.105f+(s.wave-.105f)*Math.Clamp((.197f-d)*10.3f,0,1);
      for(int j=0;j<(k==0?1:s.edge.Length);j++){
       var p=s.centre+(s.edge[j]-s.centre)*d;
       float x=p.x-s.centre.x,z=p.z-s.centre.z;
       float h=SurfaceWave(x,z,t);
       // Hold the edge below the rock. Velocity and relief approach zero there.
       p.y+=h*wave*MathF.Min(1,(1-d)*4.85f);
       var uv=new Vector2(.5f+x/s.width+.009f*h+.0041f*t,
                          .5f+z/s.width+.011f*MathF.Sin(x*.18f+t*.84f)-.006f*t);
       fireLake.Vertex(p,uv);
      }
     }
     int ix=0;
     foreach(var seed in s.seeds){
      float phase=ix++*1.7419f+seed.x*.042f;
      float period=3.67f+.74f*MathF.Cos(phase)+.5f*MathF.Sin(2.3f*phase);
      float r=seed.y,local=(t+18+ix*5.17f)%period;
      float duration=1.45f+.24f*MathF.Sin(phase);
      var centre=new Vector3(seed.x,s.centre.y,seed.z);
      centre.y+=s.wave*SurfaceWave(centre.x-s.centre.x,centre.z-s.centre.z,t);
      float q=Math.Clamp(local/duration,0,1);
      float puff=1-(1-q)*(1-q);
      float fall=Math.Clamp((local-duration)/.132f,0,1);
      float size=r*(.35f+.65f*puff);
      var apex=centre+Vector3.up*((puff-1)*r-.24f*r-1.8f*r*fall);
      Globe(apex,size,size*(.76f+.68f*q)*(1-.8f*fall),phase,t);
      // Ballistic arcs share the moment the gas cap bursts. Fold them back
      // under the surface at splashdown, never below an adjacent cliff.
      for(int j=0;j<Grains;j++){
       float theta=phase+j*2.399963f;
       float u=Math.Clamp((local-duration)/(.53f+.17f*MathF.Cos(phase+j)+.092f*r),0,1);
       float radius=r*(.103f+.042f*MathF.Sin(7f*theta));
       float spread=(.52f+1.27f*u)*r;
       var pt=centre+new Vector3(MathF.Sin(theta)*spread,r*((1-u)*.63f+u*(1-u)*(5.6f+2.1f*MathF.Cos(theta))),MathF.Cos(theta)*spread);
       if(local<duration||u>=1)pt.y=centre.y-radius*3.8f-.28f;
       Globe(pt,radius,radius*(1+.93f*MathF.Abs(2*u-1)),theta,t);
      }
     }
    }
    fireLake.Submit();blisters.Submit();
   }catch(Exception ex){
    coolError=true;Plugin.L.LogError("Sunreach lava motion "+ex);
   }
  }
 }
}
