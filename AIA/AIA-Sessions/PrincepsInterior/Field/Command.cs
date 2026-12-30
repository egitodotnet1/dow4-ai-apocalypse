using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public enum Station { Infantry, FightingCompartment, Hull }
public readonly record struct Participant(int Entity,int Slot,long Instance,string Unit,bool Alive,bool Selected,bool Authorized);
public readonly record struct Target(int Entity,Vector3 Point,float Radius,bool Visible,bool Enemy,bool InRange);
public readonly record struct Loadout(FrameClass Frame,Weapon Arm,bool Vehicle,bool CloseCombat)
{
    public static bool Try(string unit,out Loadout loadout)
    {
        loadout=default;
        if(unit==null) return false;
        switch(unit)
        {
            case "unit_am_assassin":
                loadout=new(FrameClass.Augmented,Weapon.Sniper,false,false);return true;
            case "unit_am_guardsmen":case "unit_am_kasrkin":case "unit_am_conscripts":case "unit_am_stormtrooper":
            case "unit_am_commissar_cadet":case "unit_imp_guardsman_shocktroop-lasgun":
            case "unit_imp_guardsman_lasgun_default":
                loadout=new(FrameClass.Human,Weapon.Lasgun,false,false); return true;
            case "unit_am_command_squad_colonel":case "unit_am_commander":case "unit_am_command_squad_advance_sp":
            case "unit_am_officer_squad":case "unit_am_officer_support_squad":
            case "unit_am_heavy_weapons_team_squad":case "unit_am_heavy_weapons_team_support_squad":
                loadout=new(FrameClass.Human,Weapon.Native,false,false);return true;
            case "unit_am_psyker":case "unit_am_commander_squad":
            case "unit_am_mx_skitarii_rangers":case "unit_am_mx_skitarii_vanguard":
            case "unit_am_mx_kataphron_breachers":case "unit_am_mx_kataphron_destroyers":
                loadout=new(FrameClass.Augmented,Weapon.Native,false,false);return true;
            case "unit_am_mx_sicarians":case "unit_am_mx_electro_priests":
                loadout=new(FrameClass.Augmented,Weapon.Blade,false,true);return true;
            case "unit_am_guardsmen_specialweapons":case "unit_imp_guardsman_plasmagun-max":
                loadout=new(FrameClass.Human,Weapon.Plasma,false,false);return true;
            case "unit_am_ogryns":case "unit_am_commissar":case "unit_am_priest":case "unit_imp_commander_default":
                loadout=new(unit=="unit_am_ogryns"?FrameClass.Marine:FrameClass.Human,Weapon.Blade,false,true);return true;
            case "unit_am_mx_intercessors":case "unit_spm_intercessor_boltrifle_default":
            case "unit_am_mx_terminators":case "unit_am_mx_eradicators":
                loadout=new(FrameClass.Marine,Weapon.Bolter,false,false);return true;
            case "unit_am_mx_eliminators":case "unit_spm_eliminator_boltsniper_default":
                loadout=new(FrameClass.Marine,Weapon.Sniper,false,false);return true;
            case "unit_am_mx_assault_intercessors":case "unit_am_mx_bladeguard":
            case "unit_spm_bladeguard_default":case "unit_spm_asintercessor_chainswd_default":
                loadout=new(FrameClass.Marine,Weapon.Blade,false,true);return true;
            case "unit_am_chimera":case "unit_am_chimera_kronus":case "unit_am_taurox":case "unit_am_hellhound":
            case "unit_am_sentinel":case "unit_am_griffon_mortar":case "unit_am_hydra_aa_tank":case "unit_am_basilisk":
            case "unit_am_laser_destroyer":case "unit_am_baneblade":case "unit_am_stormblade":case "unit_am_shadowsword":
            case "unit_am_stormsword":case "unit_am_stormhammer":case "unit_am_stormlord":case "unit_am_firesword":
            case "unit_am_mx_repulsor_executioner":case "unit_am_mx_gladiator_reaper":case "unit_am_mx_redemptor":
            case "unit_am_mx_ironstrider":case "unit_am_mx_kastelan":case "unit_am_mx_onager_dunecrawler":
            case "unit_am_mx_skorpius":
            case "unit_am_lemanruss":case "unit_am_lemanruss_vanquisher_command":case "unit_am_lemanruss_punisher":
            case "unit_am_lemanruss_exterminator":case "unit_am_lemanruss_conqueror":case "unit_am_lemanruss_vanquisher":
            case "unit_am_lemanruss_eradicator":case "unit_am_lemanruss_demolisher":case "unit_am_lemanruss_inferno":
            case "unit_am_lemanruss_annihilator":case "unit_am_lemanruss_executioner":
                loadout=new(FrameClass.Human,Weapon.Vehicle,true,false);return true;
            default: return false;
        }
    }
}

// The game still validates orders and owns the shot, damage, range, armour and visibility.
public sealed class Command
{
    readonly Participant owner;
    public int Entity=>owner.Entity;
    public string Identifier=>owner.Unit;
    public Loadout Kit {get;}
    float moveAfter,attackAfter,refreshBurst;
    int burstTarget=-1;
    Vector3 heading;
    public bool Moving {get;private set;}
    public int LastTarget {get;private set;}=-1;
    public Command(Participant p)
    {
        if(!p.Alive || !p.Authorized || !p.Selected || p.Instance==0 || p.Entity<0 || !Loadout.Try(p.Unit,out var kit))
            throw new InvalidOperationException("Single owned live unit required");
        owner=p;Kit=kit;
    }
    public bool Valid(Participant p)=>p==owner;

    public bool Walk(Participant p,Vector3 direction,float time,bool dash=false)
    {
        if(!Valid(p) || !float.IsFinite(time+direction.LengthSquared()) || direction.LengthSquared()<.01f) return false;
        direction=Normalize(direction);
        if(!dash && time<moveAfter && Dot(direction,heading)>.69f) return false;
        if(time<moveAfter-(Moving?.128f:0)) return false;
        heading=direction;
        Moving=true;moveAfter=time+.20f;LastTarget=-1;
        return true;
    }
    public bool Stop(Participant p)
    {
        if(!Moving || !Valid(p)) return false;
        Moving=false;moveAfter=0;
        return true;
    }
    public bool Attack(Participant p,Target t,float time,bool samePress=false,bool movingShot=false)
    {
        if(!Valid(p) || t.Entity<0 || Entity==t.Entity || !t.Visible || !t.Enemy || !t.InRange ||
           !float.IsFinite(time+t.Point.LengthSquared()+t.Radius) || t.Radius<=0 || time<attackAfter) return false;
        // A held automatic trigger maintains a single focus order. Replacing it every few
        // frames starves the pathfinder. A fresh press or a new target can always break the burst.
        if(samePress && burstTarget==t.Entity && time<refreshBurst)return false;
        Moving=false;
        burstTarget=LastTarget=t.Entity;
        refreshBurst=time+.88f;
        attackAfter=time+.235f;
        moveAfter=time+(movingShot?.127f:.245f);
        return true;
    }
    public static bool Intersect(Vector3 eye,Vector3 direction,Target target,ref float nearest)
    {
        if(!target.Visible || !target.Enemy || !target.InRange || target.Radius<=0 ||
           !float.IsFinite(eye.LengthSquared()+direction.LengthSquared()+target.Point.LengthSquared()+target.Radius+nearest) ||
           MathF.Abs(direction.LengthSquared()-1)>.001f) return false;
        var v=target.Point-eye;
        float along=Dot(v,direction);
        if(along<=0) return false;
        float delta=target.Radius*target.Radius-Cross(v,direction).LengthSquared();
        if(delta<0) return false;
        float contact=Math.Max(0,along-MathF.Sqrt(delta));
        if(contact>=nearest) return false;
        nearest=contact;
        return true;
    }
}
