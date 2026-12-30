// Original AI Apocalypse contributions (c) 2026 Demeisen
// SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// No Claude-assisted work. See LICENSE section 2(e). Third-party terms remain in force.
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Obj=UnityEngine.Object;
namespace DoW4AIATerrain {
 internal static partial class Work {
  static bool Sunreach(string id)=>!string.IsNullOrEmpty(id) &&
    (id.Contains(EntryId)||id.Contains("AIA_CalderaDuel_mp_2p_01")||id.Contains("AIA_CalderaTwins_mp_4p_01")||id.Contains("AIA_CalderaSiege_mp_8p_01"));
  static string StoneTexture(string name)=>name switch {
   "sun_window" or "sun_iron" or "sun_bronze" => "watchtower_tile",
   "sun_rust" or "sun_blue" or "sun_white" => "defense_wall_01",
   "sun_soot" or "sun_sandstone" => "concrete_wall_01", _ => name};
  static void FinishStone(string name,Material m){
   Color tint=name switch {
    "sun_window"=>new Color(1f,.52f,.16f),
    "sun_iron"=>new Color(.55f,.58f,.61f),
    "sun_sandstone"=>new Color(1f,.87f,.68f),
    "sun_bronze"=>new Color(.77f,.49f,.263f),
    "sun_rust"=>new Color(.855f,.301f,.128f),
    "sun_soot"=>new Color(.341f,.292f,.275f),
    "sun_blue"=>new Color(.17f,.46f,1.2f),
    "sun_white"=>new Color(1.38f,1.31f,1.14f),
    "concrete_wall_01"=>new Color(.86f,.72f,.58f),
    "watchtower_tile"=>new Color(.76f,.73f,.68f),
    "defense_wall_01"=>new Color(.89f,.77f,.66f),
    _=>new Color(1.15f,.84f,.67f)};
   m.SetColor("_BaseColor",tint);
   if(name=="sun_window"){
    m.SetColor("_EmissiveColor",new Color(1.4f,.49f,.073f));
    m.SetFloat("_EmissiveExposureWeight",0);
   }
   if(name=="sun_bronze"){
    m.SetFloat("_Metallic",.41f);
    m.SetFloat("_Smoothness",.47f);
   }
   if(name=="sun_rust"||name=="sun_soot"){
    m.SetFloat("_Metallic",.08f);
    m.SetFloat("_Smoothness",.17f);
   }
   if(name=="sun_blue"||name=="sun_white"){
    m.SetFloat("_AlbedoAffectEmissive",1);
    m.SetFloat("_EmissiveExposureWeight",0);
    m.SetColor("_EmissiveColor",name=="sun_blue"?new Color(.14f,.54f,1.5f):new Color(.89f,.91f,.9f));
   }
  }
  static Texture2D detail;
  static void SetDunes(Material m){
   if(!detail){
    byte[] raw=File.ReadAllBytes(Path.Combine(Plugin.Dir,"wind.rgba"));
    if(raw.Length!=4194304)throw new InvalidDataException("Invalid detail field");
    detail=new Texture2D(1024,1024,TextureFormat.RGBA32,true,true);
    detail.SetPixelData((Il2CppStructArray<byte>)raw,0,0);
    detail.wrapMode=TextureWrapMode.Repeat;
    detail.anisoLevel=12;detail.Apply(true,true);
    detail.hideFlags=HideFlags.DontUnloadUnusedAsset;
   }
   if(m.HasProperty("_DetailMap")){
    m.SetTexture("_DetailMap",detail);m.EnableKeyword("_DETAIL_MAP");
    m.SetFloat("_DetailAlbedoScale",0);m.SetFloat("_DetailSmoothnessScale",0);
    m.SetFloat("_DetailNormalScale",.67f);
    m.SetTextureScale("_DetailMap",new Vector2(108,108));
   }
   // Diffuse reflection from warm sand in the shadow of the colony wall.
   if(m.HasProperty("_AlbedoAffectEmissive")){
    m.DisableKeyword("_EMISSIVE_COLOR_MAP");
    m.SetFloat("_AlbedoAffectEmissive",1f);m.SetFloat("_EmissiveExposureWeight",0);
    m.SetColor("_EmissiveColor",new Color(.083f,.075f,.069f));
   }
   // Keep the overhead sun on the units. Reduce the reflectance of the dunes
   // independently so dune crests and sandstone remain distinct in HDRP.
   m.SetColor("_BaseColor",new Color(.65f,.63f,.63f));
   m.SetFloat("_Smoothness",.075f);
   Plugin.L.LogInfo($"Sunreach sand ready {m.shader.name} detail={m.IsKeywordEnabled("_DETAIL_MAP")}");
  }
  static Light key;
  static Color prior;
  static bool temperature;
  static float watts;
  static Quaternion turns;
  static HDAdditionalLightData sunHD;
  static float shadowPrior;
  static void Midday(VolumeProfile p,ColorAdjustments grade){
   grade.saturation.overrideState=true;grade.saturation.value=1.5f;
   grade.contrast.overrideState=true;grade.contrast.value=1.75f;
   grade.colorFilter.overrideState=true;grade.colorFilter.value=new Color(1,.98f,.959f);
   var haze=p.Add(Il2CppType.Of<Fog>(),false).TryCast<Fog>();
   haze.active=true;
   haze.meanFreePath.overrideState=true;haze.meanFreePath.value=2150;
   haze.maximumHeight.overrideState=true;haze.maximumHeight.value=62;
   haze.baseHeight.overrideState=true;haze.baseHeight.value=-42;
   haze.tint.overrideState=true;haze.tint.value=new Color(.73f,.62f,.43f);
   haze.enableVolumetricFog.overrideState=true;haze.enableVolumetricFog.value=false;
   Sunlight();
  }
  static void Sunlight(){
   if(key)return;
   foreach(var lamp in Obj.FindObjectsByType<Light>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)){
    if(lamp==null||!lamp.enabled||lamp.type!=LightType.Directional)continue;
    Plugin.L.LogInfo($"Sunreach directional {lamp.name} sc={lamp.gameObject.scene.name} power={lamp.intensity} col={lamp.color} ray={lamp.transform.forward}");
    if(key&&lamp.intensity<=key.intensity)continue;
    key=lamp;
   }
   if(!key){Plugin.L.LogWarning("Sunreach waiting for directional light");return;}
   prior=key.color;turns=key.transform.rotation;temperature=key.useColorTemperature;watts=key.intensity;
   sunHD=key.GetComponent<HDAdditionalLightData>();
   if(sunHD){shadowPrior=sunHD.shadowDimmer;sunHD.shadowDimmer=.76f;}
   key.transform.rotation=Quaternion.Euler(64f,-38f,0);
   key.useColorTemperature=false;
   key.color=new Color(1f,.932f,.831f,1f);
   key.intensity=Mathf.Max(.1f,watts*1.54f);
   Plugin.L.LogInfo($"Sunreach noon key {key.name} HDRP={sunHD!=null} power={watts} to {key.intensity} direction={key.transform.forward}");
  }
  static void SteamColumns(){
   if(!key)Sunlight();
   Plugin.L.LogInfo($"Sunreach active daylight observed {key?.intensity} {key?.color} {key?.transform.forward}");
  }
  static void Sundown(){
   if(key){
    key.transform.rotation=turns;key.color=prior;key.useColorTemperature=temperature;key.intensity=watts;
    if(sunHD)sunHD.shadowDimmer=shadowPrior;
   }
   sunHD=null;key=null;
   Cool();
   if(_mesh)Obj.Destroy(_mesh);
   _mesh=null;
  }
 }
}
