using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Text.Json;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.BattlePlan;
using KingArt.BattleLib.Navigation;
using KingArt.BattleLib.Factions;
using KingArt.GameCore;
using KingArt.Serialization;
using UnityEngine;
using Vectrics;
using Il2Gen = Il2CppSystem.Collections.Generic;

namespace DoW4AIAMap {
 internal static partial class MapWork {
  const string Original="AIA_AIApocalypse_mp_6p_01";
  static int Slots => _lay?.RootElement.GetProperty("starts").GetArrayLength() ?? 6;
  sealed class Entry {
   internal string Id, Name, Text, Dir;
   internal ScenarioConfig Scenario;
   internal BattlefieldConfig Field;
   internal JsonDocument Layout;
   internal bool Own;
  }
  static readonly Dictionary<string,Entry> Registry=new Dictionary<string,Entry>(StringComparer.Ordinal);
  static int Barrier(JsonElement r,string type,int i){
   if(type=="holes_convex"){
    if(NorthVandea.FieldIdentity.Matches(EntryId))return WinterVisibility(i);
    foreach(var key in r.GetProperty("defence_walls").EnumerateArray()){
     if(i==key.GetInt32())return (int)KingArt.BattleLib.Spatial.SpatialSystem.LineOfSightHeight.High;
    }
   }
   return (int)KingArt.BattleLib.Spatial.SpatialSystem.LineOfSightHeight.None;
  }
  static void Activate(Entry e) {
   _scn=EntryId=e.Id; EntryName=e.Name; EntryText=e.Text; _scen=_myScen=e.Scenario;
   _cfg=_myField=e.Field; _lay=e.Layout; _layName=_lay.RootElement.GetProperty("ua_name").GetString(); _ownSlots=e.Own;
   var app=AppDomain.CurrentDomain;
   app.SetData("aia.atlas.id",e.Id);app.SetData("aia.atlas.dir",e.Dir);
   app.SetData("aia.atlas.name",e.Name);app.SetData("aia.atlas.text",e.Text);
   var r=_lay.RootElement;
   int np=new[]{"strategic_points","critical_locations","relics","slag_deposits"}.Sum(k=>r.GetProperty(k).GetArrayLength());
   IconHook.Factor=np>24?Mathf.Sqrt(24f/np):1f;
   var rect=r.GetProperty("dow4_rect");
   ThinkHook.Every=Mathf.Clamp(Mathf.RoundToInt(rect[2].GetSingle()/15f*rect[3].GetSingle()/15f*np*.75f/(43f*51f*14f)),1,90);
  }
  static void SlotsFor(ScenarioConfig sc, ScenarioConfig st) {
   var r=_lay.RootElement;
   if(!r.TryGetProperty("players",out var p))return;
   int n=p.GetInt32();
   var src=st.BattleSlotsConfig.GetPlayableBattleSlotConfigs();
   if(src.Count!=6 || !_ownSlots)throw new InvalidDataException("Expected six independent Prism slots");
   var dest=sc.BattleSlotsConfig;
   var donor=new Dictionary<int,BattleSlotConfig>();
   for(int i=0;i<src.Count;i++)donor.Add((int)src[i].BattleSlotId,src[i]);
   for(int i=1;i<=6;i++)dest.RemoveBattleSlotConfig((BattleSlotId)i);
   for(int i=1;i<=n;i++){
    var orig=donor[i>6?(i==7?1:4):i];
    var c=orig.MemberwiseClone().Cast<BattleSlotConfig>();c.BattleSlotId=(BattleSlotId)i;
    int teamSplit=r.GetProperty("allies").GetInt32();
    if(teamSplit!=(NorthVandea.FieldIdentity.Matches(EntryId)?1:n==2?1:n==4?2:3))throw new InvalidDataException("Team split");
    var side=donor[i<=teamSplit?1:4];
    c.DefaultTeam=side.DefaultTeam;c.ChosenTeam=side.ChosenTeam;
    if(orig.AvailableTeams!=null)c.AvailableTeams=orig.AvailableTeams.GetRange(0,orig.AvailableTeams.Count);
    if(orig.ModifiersConfig!=null)c.ModifiersConfig=orig.ModifiersConfig.MemberwiseClone().Cast<ScenarioModifiersConfig>();
    if(orig.AiConfig!=null)c.AiConfig=orig.AiConfig.MemberwiseClone().Cast<AIConfig>();
    // One distinct lobby swatch per slot, always a fresh color. The user may still change teams.
    var color=SColor.White.MemberwiseClone().Cast<SColor>();color.A=1f;
    if(i<=teamSplit){color.R=.065f+(i-1)*.075f;color.G=.22f+(i-1)*.195f;color.B=1f;}
    else{float k=i-teamSplit-1;color.R=1f-.037f*k;color.G=1f-.03f*k;color.B=1f-.023f*k;}
    c.Color=color;
    if(orig.ChosenHeroIdentifiers!=null)c.ChosenHeroIdentifiers=orig.ChosenHeroIdentifiers.GetRange(0,orig.ChosenHeroIdentifiers.Count);
    var pos=r.GetProperty("starts")[i-1];c.CameraStartPosition=V(pos.GetProperty("x").GetSingle(),pos.GetProperty("z").GetSingle());
    dest.AddBattleSlotConfig(c);
    Plugin.L.LogInfo($"Atlas {EntryId} spawn {i} default={c.DefaultTeam} selected={c.ChosenTeam} location={c.CameraStartPosition}");
   }
   if(dest.GetPlayableBattleSlotConfigs().Count!=n || st.BattleSlotsConfig.GetPlayableBattleSlotConfigs().Count!=6)throw new InvalidDataException("Slot readback failed");
  }
  static void RegisterAtlas(ConfigService svc,ScenarioConfig st,BattlefieldConfig sf) {
   var first=new Entry{Id=EntryId,Name=EntryName,Text=EntryText,Dir=EntryId==Original?Plugin.Dir:Path.Combine(Plugin.Dir,"atlas","GatesOfUltramar"),Field=_cfg,Scenario=_scen,Layout=_lay,Own=_ownSlots};
   Registry.Add(first.Id,first);
   AppDomain.CurrentDomain.SetData("aia.atlas.folder."+first.Id,first.Dir);
   string dir=Path.Combine(Plugin.Dir,"atlas"),index=Path.Combine(dir,"index.json");
   if(!File.Exists(index)){Activate(first);return;}
   try{
    using var doc=JsonDocument.Parse(File.ReadAllText(index));
    foreach(var row in doc.RootElement.EnumerateArray()){
     string slug=row.GetProperty("slug").GetString();
     try{
      if(string.IsNullOrEmpty(slug)||slug.Any(c=>!char.IsLetterOrDigit(c)))throw new InvalidDataException("invalid map folder");
      string id=row.GetProperty("id").GetString(),sub=Path.Combine(dir,slug);
      if(id==first.Id)continue;
      var layout=JsonDocument.Parse(File.ReadAllText(Path.Combine(sub,"layout.json")));var r=layout.RootElement;
      int n=row.GetProperty("players").GetInt32();
      if((n!=2&&n!=4&&n!=6&&n!=8)||id!=$"AIA_{slug}_mp_{n}p_01"||id!=r.GetProperty("entry_id").GetString()
       ||r.GetProperty("scenario").GetString()!=_base||r.GetProperty("format").GetString()!="aia-dow4-layout 2"
       ||!r.GetProperty("checks_passed").GetBoolean()||!r.GetProperty("placements_ok").GetBoolean()
       ||r.GetProperty("starts").GetArrayLength()!=n||r.GetProperty("placements").GetArrayLength()!=n
       ||Registry.ContainsKey(id))throw new InvalidDataException("layout mismatch");
      foreach(string f in new[]{"ua8_ground.bin","ua8_objects.bin","ua8_ground.dxt","ua8_minimap.png"})
       if(!File.Exists(Path.Combine(n==4?sub:Plugin.Dir,f)))throw new InvalidDataException("missing "+f);
      ReviewField(id,sub,r,row.GetProperty("title").GetString(),n);
      EntryId=id;EntryName=row.GetProperty("title").GetString();_lay=layout;
      EntryText="AI Apocalypse by Demeisen. "+(NorthVandea.FieldIdentity.Matches(id)?NorthVandea.FieldIdentity.Copy:n==2?"West against east. Three power sites at home. Hold the caldera to call a Titan.":n==4?"Two commanders and six power sites per island. Fight across the short coast.":"Three western allies against five besiegers. Hold the narrow path to the Titans.");
      // Build the field privately. Publish the clone only once all polygons round-trip.
      var candidate=sf.MemberwiseClone().Cast<BattlefieldConfig>();
      _cfg=candidate;_oldConvex=sf.ConvexPolygons;
      int undoCount=_undo.Count;Strip();_undo.RemoveRange(undoCount,_undo.Count-undoCount);
      var pa=_cfg.PlayableArea;
      _clamp=new Vector4(pa.Min(v=>v.X)+.2f,pa.Min(v=>v.Y)+.2f,pa.Max(v=>v.X)-.2f,pa.Max(v=>v.Y)-.2f);
      float sign=0f;
      for(int i=0;i<(_oldConvex?.Count??0);i++)sign+=Mathf.Sign(Area2(_oldConvex[i].Vertices));
      if(sign==0)sign=-1;
      var walls=new List<(Il2CppStructArray<Vector2D> v,int los)>();
      foreach(string k in new[]{"holes_convex","void_convex"})foreach(var h in r.GetProperty(k).EnumerateArray())
       walls.Add((Poly(h,sign),Barrier(r,k,walls.Count)));
      candidate.ConvexPolygons=MakeWalls(walls);
      if(RawWrong(candidate.ConvexPolygons,null,walls)!=0||!candidate.IsValid(out _))throw new InvalidDataException("invalid converted field");
      var field=MakeEntry(svc,st,candidate,out var scene);
      var e=new Entry{Id=id,Name=EntryName,Text=EntryText,Dir=n==4?sub:Plugin.Dir,Scenario=scene,Field=field,Layout=layout,Own=_ownSlots};
      Registry.Add(id,e);
      AppDomain.CurrentDomain.SetData("aia.atlas.folder."+id,n==4?sub:Plugin.Dir);
      Plugin.L.LogInfo($"atlas-map registered {id} slots={n} walls={walls.Count} field={r.GetProperty("world_border")[2]}");
     }catch(Exception ex){Plugin.L.LogError($"atlas-map {slug} skipped: {ex}");}
    }
   }catch(Exception ex){Plugin.L.LogError("atlas-map index error: "+ex);}
   finally{Activate(first);_oldConvex=sf.ConvexPolygons;Plugin.L.LogInfo($"atlas-map ready {Registry.Count} entries");}
  }
  // Resize only fresh Prism battle-plan copies belonging to an Atlas scenario.
  static void CheckRoles(BattlePlanData d,int count){
   var a=d.InstantActions;var bt=d.BattleSlotBaseTemplates;
   int[] masks=new int[count+1],templates=new int[count+1];
   var keys=new HashSet<int>();
   for(int i=0;i<a.Count;i++){
    if(!(Real(a[i]) is AbstractSpawnEntityScriptingActionConfig act))continue;
    if(!keys.Add(act.SUID))throw new InvalidDataException("Duplicate action SUID");
    int s=(int)act.BattleSlotId;if(s==0)continue;
    if(s<1||s>count||!act.Enabled)throw new InvalidDataException("Invalid player action "+s);
    string n=act.DisplayName??"";
    int k=n.Contains("HQ")?1:n.Contains("Turret")?((masks[s]&2)==0?2:4):n.Contains("Builder")?8:n.Contains("Additional")?16:n.Contains("Hero")?32:n.Contains("StarterUnits")?64:0;
    if(k==0||(masks[s]&k)!=0)throw new InvalidDataException("Unexpected or duplicate starter "+n);
    masks[s]|=k;
   }
   if(bt!=null)for(int j=0;j<bt.Count;j++){
    var t=bt[j];int s=(int)t.BattleSlotId;
    if(s<1||s>count||!keys.Add(t.SUID)||!t.Enabled||t.TemplateIdentifier!="HL_PS_6P_01_BP_Template_01")throw new InvalidDataException("Unexpected template "+s);
    templates[s]++;
   }
   for(int i=1;i<=count;i++)if(masks[i]!=127||templates[i]!=1)throw new InvalidDataException("Incomplete Prism starters for slot "+i);
  }
  static void AdaptSlots(BattlePlanData d,int count){
   if(_base!="Highlands_PrismSite_mp_6p_01"||!_entry)return;
   CheckRoles(d,6);if(count==6)return;
   var a=d.InstantActions;var bp=d.BattleSlotBaseBlueprints;var bt=d.BattleSlotBaseTemplates;
   int next=d.NextSUID;
   if(count==2||count==4){
    for(int i=a.Count-1;i>=0;i--)if(Real(a[i]) is AbstractSpawnEntityScriptingActionConfig x && (int)x.BattleSlotId>count)a.RemoveAt(i);
    if(bp!=null)for(int i=bp.Count-1;i>=0;i--)if((int)bp[i].BattleSlotId>count)bp.RemoveAt(i);
    if(bt!=null)for(int i=bt.Count-1;i>=0;i--)if((int)bt[i].BattleSlotId>count)bt.RemoveAt(i);

   }else if(count==8){

    for(int k=7;k<=8;k++){
     int from=k==7?1:4;
     var slot=(BattleSlotId)k;int total=a.Count;int added=0;
     for(int i=0;i<total;i++){
      if(!(Real(a[i]) is AbstractSpawnEntityScriptingActionConfig src)||(int)src.BattleSlotId!=from)continue;
      var c=src.MemberwiseClone().Cast<AbstractSpawnEntityScriptingActionConfig>();
      c.BattleSlotId=slot;c.SUID=next++;a.Add(c);added++;
     }
     if(added!=7)throw new InvalidDataException("Prism slot action mismatch");
     if(bt!=null)for(int j=0;j<bt.Count;j++)if((int)bt[j].BattleSlotId==from){
      var t=bt[j].MemberwiseClone().Cast<BattleSlotBaseTemplateConfig>();t.BattleSlotId=slot;t.SUID=next++;bt.Add(t);break;}
     if(bp!=null)for(int j=0;j<bp.Count;j++)if((int)bp[j].BattleSlotId==from){
      var t=bp[j].MemberwiseClone().Cast<BattleSlotBaseBlueprintConfig>();t.BattleSlotId=slot;t.SUID=next++;bp.Add(t);break;}
 

    }
    d.NextSUID=next;
   }
   CheckRoles(d,count);
  }
  static void AdaptPlots(BaseTemplate tpl){
   int slots=Slots;
   if(!_entry)return;
   var src=tpl.Plots;
   for(int j=0;j<src.Count;j++)if(src[j]!=null&&src[j].Id>=1000)throw new InvalidDataException("Template was already expanded");
   var next=new Il2Gen.List<BaseTemplatePlot>();
   var assignments=_lay.RootElement.GetProperty("base_plots");
   for(int i=0;i<src.Count;i++){
    var p=src[i];if(p==null)continue;
    // Prism stores HQ plots separately from the 194 editable production plots.
    // Verified against the game's baseplots_1.tsv. The last three IDs run in reverse.
    int hq=p.Identifier=="plot_hqs" ? p.Id switch {0=>1,1=>2,2=>3,3=>6,4=>5,5=>4,_=>throw new InvalidDataException("Unknown Prism HQ plot")} : 0;
    if(slots==6||(hq>0&&hq<=slots)||assignments.TryGetProperty(p.Id.ToString(),out _)){
     var detached=p.MemberwiseClone().Cast<BaseTemplatePlot>();
     if(p.StructureLegalResults!=null)detached.StructureLegalResults=p.StructureLegalResults.GetRange(0,p.StructureLegalResults.Count);
     next.Add(detached);
    }
    if(slots!=8 || (hq!=1 && hq!=4 && !assignments.TryGetProperty((1000+p.Id).ToString(),out _)))continue;
    var clone=p.MemberwiseClone().Cast<BaseTemplatePlot>();clone.Id=(short)(1000+p.Id);
    if(p.StructureLegalResults!=null)clone.StructureLegalResults=p.StructureLegalResults.GetRange(0,p.StructureLegalResults.Count);
    if(p.StartingStructures!=null){
     var copied=p.StartingStructures.GetRange(0,p.StartingStructures.Count);
     for(int j=0;j<copied.Count;j++){
      var val=copied[j];int old=(int)val.BattleSlotId;
      if(old!=1&&old!=4)continue;
      // The IL2CPP list contains a struct with a managed string, not boxed objects.
      // Copy via native GetRange, then change only the slot field in the private copy.
      IntPtr cls=IL2CPP.il2cpp_object_get_class(copied.Pointer);
      IntPtr items=IL2CPP.il2cpp_class_get_field_from_name(cls,"_items");
      if(items==IntPtr.Zero)throw new InvalidDataException("Missing starting structures");
      IntPtr array=Marshal.ReadIntPtr(copied.Pointer+(int)IL2CPP.il2cpp_field_get_offset(items));
      IntPtr ac=IL2CPP.il2cpp_object_get_class(array),el=IL2CPP.il2cpp_class_get_element_class(ac);
      IntPtr fld=IL2CPP.il2cpp_class_get_field_from_name(el,"<BattleSlotId>k__BackingField");
      if(fld==IntPtr.Zero)throw new InvalidDataException("Slot layout unavailable");
      int offset=(int)IL2CPP.il2cpp_field_get_offset(fld)-2*IntPtr.Size;
      int stride=(int)IL2CPP.il2cpp_array_element_size(ac);
      if(stride!=16 || offset!=0 || copied._items.Pointer==p.StartingStructures._items.Pointer)throw new InvalidDataException("Unexpected starting structure storage");
      IntPtr at=array+4*IntPtr.Size+stride*j+offset;
      if(Marshal.ReadByte(at)!=old)throw new InvalidDataException("Starter slot mismatch");
      Marshal.WriteByte(at,(byte)(old==1?7:8));
      if(copied[j].StructureIdentifier!=val.StructureIdentifier||(int)p.StartingStructures[j].BattleSlotId!=old||(int)copied[j].BattleSlotId!=(old==1?7:8))throw new InvalidDataException("Starter copy readback failed");
     }
     clone.StartingStructures=copied;
    }
    next.Add(clone);
   }
   int found=0;
   for(int j=0;j<next.Count;j++)if(next[j].Identifier=="plot_hqs")found++;
   if(found!=slots)throw new InvalidDataException("Prism HQ mismatch "+found+"/"+slots);
   tpl.Plots=next;
  }
 }
}
