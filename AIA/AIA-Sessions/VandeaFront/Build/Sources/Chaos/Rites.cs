// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// The position, success and owning side always come from the installed pack's actual cast.
// Only add short visual accents. Existing impact art and gameplay remain under pack control.
using System;
using System.Collections.Generic;
namespace Demeisen.Chaos;
internal static class Rites {
    internal enum Display { None,Ascend,Summon,Open,Release,Arrival,Eye,Volley,Eruption,Smite,Binding,Rot,Meteor,Flame,Storm,Sacrifice,Shield,Strength,Smoke,Sanctuary,Oracle,Delirium,Drain }
    internal static (Display form,string grade) Resolve(string id)=>id switch {
        "unit_cha_possess_bloodthirster" or "unit_dae_consecrate_khorne" or "unit_cha_grand_lord"=>(Display.Ascend,"carmine"),
        "unit_cha_possess_guo" or "unit_dae_consecrate_nurgle"=>(Display.Ascend,"bile"),
        "unit_cha_possess_keeper" or "unit_dae_consecrate_slaanesh"=>(Display.Ascend,"violet"),
        "unit_dae_consecrate_tzeentch"=>(Display.Ascend,"cerulean"),
        "unit_cha_ascend_daemon_prince" or "unit_dae_great_transformation"=>(Display.Ascend,"amber"),
        "unit_cha_catastrophic_power" or "unit_cha_catastrophic_power_prince" or "unit_dae_spawn_angron_bloodthirster"=>(Display.Summon,"carmine"),
        "unit_dae_spawn_nurglings"=>(Display.Summon,"bile"),
        "unit_dae_spawn_furies"=>(Display.Summon,"violet"),
        "unit_cha_spawn_hell_talon"=>(Display.Summon,"amber"),
        "unit_dae_rift_lord" or "unit_dae_rift_hellspawn" or "unit_dae_rift_summon"=>(Display.Open,"cerulean"),
        "unit_dae_rift_release"=>(Display.Release,"cerulean"),
        "unit_cha_summon_gate" or "unit_cha_assaultpod"=>(Display.Arrival,"amber"),
        "unit_cha_ritual_eye" or "unit_cha_ritual_eye_prince"=>(Display.Oracle,"cerulean"),
        "unit_cha_ritual_confusion" or "unit_cha_ritual_confusion_prince"=>(Display.Delirium,"violet"),
        "unit_dae_gaze_of_murder"=>(Display.Drain,"carmine"),
        "unit_cha_eye_of_warp"=>(Display.Eye,"violet"),
        "unit_cha_doombolt" or "unit_cha_doombolt_prince" or "unit_cha_doombolt_psyker"=>(Display.Smite,"violet"),
        "unit_cha_bolt_of_change" or "unit_cha_bolt_of_change_improved" or "unit_cha_bolt_of_change_greater"=>(Display.Smite,"cerulean"),
        "unit_dae_angron_catastrophic_powers"=>(Display.Volley,"carmine"),
        "unit_cha_meteors" or "unit_cha_commander_bomb"=>(Display.Meteor,"amber"),
        "unit_cha_warp_storm" or "unit_dae_warp_storm" or "unit_dae_warp_storm_spawn"=>(Display.Storm,"cerulean"),
        "unit_dae_wall_of_fire" or "unit_dae_wall_of_fire_lord" or "unit_dae_wall_of_fire_prince"=>(Display.Flame,"amber"),
        "unit_dae_wall_of_fire_tzeentch"=>(Display.Flame,"cerulean"),
        "unit_dae_hellmouth"=>(Display.Eruption,"carmine"),
        "unit_dae_doom" or "unit_dae_doom_blast"=>(Display.Eruption,"violet"),
        "unit_cha_corruption" or "unit_cha_corruption_prince"=>(Display.Rot,"bile"),
        "unit_cha_chains_of_torment" or "unit_cha_chains_of_torment_prince"=>(Display.Binding,"violet"),
        "unit_cha_ritual_sacrifice" or "unit_cha_ritual_sacrifice_prince"=>(Display.Sacrifice,"carmine"),
        "unit_cha_worship_khorne" or "unit_cha_daemon_strength"=>(Display.Strength,"carmine"),
        "unit_cha_worship_slaanesh"=>(Display.Strength,"violet"),
        "unit_cha_warp_time"=>(Display.Strength,"cerulean"),
        "unit_cha_smoke_launchers" or "unit_cha_smoke_launchers_lr"=>(Display.Smoke,"amber"),
        "unit_dae_plane_shift"=>(Display.Shield,"cerulean"),
        "unit_dae_angron_daemonic_shroud"=>(Display.Shield,"carmine"),
        "unit_dae_maledictum_protection"=>(Display.Sanctuary,"violet"),
        "unit_cha_summon_shrine" or "unit_cha_summon_shrine_prince"=>(Display.Sanctuary,"carmine"),
        _=>(Display.None,null)
    };
    public static bool ForSite(string id)=>id is "bdg_dae_turret_maledictum_s1" or "bdg_cha_shrine_khorne_s1";
    internal static bool Avian(string id)=>id is "unit_cha_lord_of_change" or "unit_dae_lord_of_change";
    public static Cue[] Make(string id,float radius=6,float phase=0){
        if(Avian(id))return new[]{
            new Cue("runes",Surface.Floor,0,2.46f,8.9f,0,0,phase,1.27f,"cerulean"),
            new Cue("halo",Surface.Wave,0,.94f,10f,0,0,phase,1.54f,"cerulean"),
            new Cue("ground",Surface.Stream,.06f,1.27f,6.51f,0,0,phase,3.3f,"cerulean"),
            new Cue("ground",Surface.Stream,.14f,1.27f,6.51f,0,0,phase+180,3.3f,"cerulean"),
            new Cue("wings",Surface.Sigil,.27f,2.73f,5.83f,0,0,0,.69f),
            new Cue("runes",Surface.Nimbus,.27f,2.73f,5.83f,0,0,0,1.05f,"cerulean"),
            new Cue("glow",Surface.Pupil,.27f,2.73f,5.83f,0,0,0,2.85f),
        };
        var (form,hue)=Resolve(id);
        if(form==Display.None||!float.IsFinite(radius))return Array.Empty<Cue>();
        float s=Math.Clamp(radius,2.45f,8.4f);
        float pivot=phase;
        var a=new List<Cue>(8);
        void L(string key,Surface surface,float t,float life,float size,float power=1,float rotate=0,bool color=true,float x=0,float z=0){
            a.Add(new Cue(key,surface,t,life,s*size,x,z,pivot+rotate,power,color?hue:null));
        }
        void Wave(float size,float t=0,float d=.76f)=>L("halo",Surface.Wave,t,d,size,1.4f);
        void Marks(float size,float d=1.73f)=>L("runes",Surface.Floor,0,d,size,1.62f);
        void Tear(float size,float d)=>L("vortex",Surface.Aperture,0,d,size,1.67f);
        switch(form){
            case Display.Ascend:
                Marks(1.34f,2.72f);Tear(.951f,2.4f);
                L("sign",Surface.Floor,0,2.12f,.86f,1.7f);
                L(hue=="amber"?"glint":hue,Surface.Eye,0,1.38f,.57f,2.13f,35,false);
                for(int i=0;i<3;i++){
                    if(hue=="bile")L("smoke",Surface.Billow,.1f*i,2.22f,.35f,.91f,120*i,true,MathF.Cos(2.09f*i)*s*.41f,MathF.Sin(2.09f*i)*s*.41f);
                    else L("ground",hue=="carmine"?Surface.Lightning:hue=="cerulean"?Surface.Stream:Surface.Arc,.11f*i,1.57f,.93f,3.8f,120*i);
                }
                Wave(1.64f,.26f,1.27f);
                if(hue=="carmine")L("fireball",Surface.Spire,.19f,1.67f,.721f,1.5f);
                if(hue=="violet")L("breach",Surface.Wake,.17f,1.88f,1.45f,1.15f,62);
                if(hue=="cerulean"){
                    L("vortex",Surface.Tempest,.08f,1.69f,.927f,1.28f);
                    L("wings",Surface.Sigil,.87f,2.45f,.812f,.69f,0,false);
                    L("runes",Surface.Nimbus,.87f,2.45f,.812f,1.05f);
                    L("glow",Surface.Pupil,.87f,2.45f,.812f,2.85f,0,false);
                }
                if(hue=="bile")L("scorch",Surface.Veil,.14f,2.58f,1.42f,1.77f);
                break;
            case Display.Summon: case Display.Release:
                Tear(1.12f,1.44f);Wave(1.38f,.08f);
                L("ground",Surface.Stream,0,1,.68f,3.45f);
                if(form==Display.Summon)Marks(1.31f,1.7f);
                break;
            case Display.Open:
                Marks(1.08f,1.83f);Wave(1.51f,0,1.2f);
                L("vortex",Surface.Tempest,0,1.39f,.89f,1.8f);
                break;
            case Display.Arrival:
                Wave(1.27f);L("scorch",Surface.Veil,0,2.6f,1.56f,1.8f,0,false);
                for(int j=0;j<4;j++)L("ground",Surface.Trace,0,.72f,1.4f,2.66f,97*j);
                break;
            case Display.Eye:
                s=15;Marks(1,20);L("sign",Surface.Floor,.33f,19.67f,.67f,1.28f);
                L("vortex",Surface.Eye,0,20,.28f,1.35f);
                L("ground",Surface.Stream,.1f,19.7f,.64f,1.67f);
                break;
            case Display.Smite:
                L("ground",Surface.Lightning,0,.3f,.95f,4.9f);Wave(.81f);
                break;
            case Display.Volley:
                L("ground",Surface.Lightning,0,.53f,1.06f,5.2f);L("fireball",Surface.Spire,0,1.3f,.8f,1.71f);
                Wave(1);break;
            case Display.Storm:
                L("vortex",Surface.Tempest,0,1.23f,1.31f,1.11f);Wave(1.54f);break;
            case Display.Flame:
                L(hue=="cerulean"?"vortex":"fireball",Surface.Spire,0,1.8f,.71f,1.47f);
                L("ground",Surface.Stream,0,.95f,.56f,3.11f);break;
            case Display.Meteor:
                L("fireball",Surface.Fireball,0,.91f,.54f,1.54f);L("scorch",Surface.Veil,0,1.76f,1.53f,1.23f,0,false);Wave(1.42f);break;
            case Display.Eruption:
                L("sign",Surface.Floor,0,.86f,1.03f,2);L("breach",Surface.Wake,0,1.26f,1.32f,1.3f);
                L("ground",Surface.Stream,0,1.14f,.81f,3.5f);break;
            case Display.Rot:
                L("smoke",Surface.Billow,0,1.85f,.38f,1.52f);L("scorch",Surface.Veil,0,2.51f,1.17f,1.54f);
                Wave(.94f,.1f);break;
            case Display.Binding:
                Marks(1.11f);for(int i=0;i<2;i++)L("ground",Surface.Arc,0,1.6f,.96f,4.25f,180*i);
                break;
            case Display.Sacrifice:
                L("sign",Surface.Floor,0,1.1f,1.44f,1.3f);L("ground",Surface.Stream,0,.99f,1.27f,2.61f);
                break;
            case Display.Strength:
                Marks(.92f);L("ground",Surface.Stream,0,1.21f,.72f,3.15f);break;
            case Display.Smoke:
                for(int i=0;i<3;i++)L("smoke",Surface.Billow,.1f*i,3.41f,.69f,1f,103*i,false,MathF.Cos(2.09f*i)*s*.55f,MathF.Sin(2.09f*i)*s*.55f);
                break;
            case Display.Shield:
                L("breach",Surface.Wake,0,1.57f,1.15f,1.67f);
                for(int i=0;i<2;i++)L("ground",Surface.Stream,.08f*i,1.93f,.86f,2.64f,180*i);
                break;
            case Display.Oracle:
                Marks(.92f,2.7f);L("halo",Surface.Wave,.01f,.47f,1.08f,.36f);
                L("runes",Surface.Nimbus,.23f,2.31f,.91f,1.15f);
                L("glow",Surface.Lids,.23f,2.31f,.91f,.95f,0,false);
                L("glow",Surface.Iris,.23f,2.31f,.91f,.83f,0,false);
                L("ground",Surface.Stream,.25f,1.52f,.77f,2.63f,180);
                break;
            case Display.Delirium:
                Marks(1.1f,2.34f);Tear(.7f,1.74f);
                for(int j=0;j<3;j++)L("glow",Surface.Whorl,.08f+j*.055f,1.96f,1.08f,.76f,j*120,false);
                L("ground",Surface.Arc,.19f,1.69f,1.03f,4.65f,33);
                L("halo",Surface.Wave,.18f,.79f,1.26f,.24f);
                break;
            case Display.Drain:
                L("sign",Surface.Floor,0,1.21f,.94f,1.64f);
                L("ground",Surface.Lightning,0,.32f,.64f,3.6f);
                for(int j=0;j<3;j++)L("glow",Surface.Siphon,.06f,1.08f,.96f,.99f,j*120,false);
                L("glow",Surface.Ember,.06f,1.08f,.96f,.75f,0,false);
                L("halo",Surface.Wave,.1f,.72f,.8f,.64f);
                break;
            case Display.Sanctuary:
                Marks(1.4f,2.48f);Wave(1.66f,.07f,1.51f);
                for(int j=0;j<3;j++)L("ground",Surface.Stream,.053f*j,2.18f,1.2f,2.8f,120*j);
                break;
        }
        a.Sort((x,y)=>x.Start.CompareTo(y.Start));return a.ToArray();
    }
}

