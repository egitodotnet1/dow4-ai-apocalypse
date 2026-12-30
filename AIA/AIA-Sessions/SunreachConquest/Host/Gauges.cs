using System;
using UnityEngine;
using UnityEngine.UI;
using Princeps.Field;

namespace Princeps.Ground;

internal sealed partial class Display
{
    int lastStrength=-2;
    float rawStrength,rawEndurance=-3,lastDash=-2;
    bool wasSoldier;
    FrameClass lastFrame;
    ClipStrip? lastClip;
    Weapon? lastGun;
    string currentName;
    bool wasPaired,wasAiming;
    void ActivateInfantry(bool active)
    {
        if(!artReady || active==insignia.activeSelf)return;
        insignia.SetActive(active);
        void Change(RawImage mark,Glyph glyph)
        {
            mark.texture=active?etching:Texture2D.whiteTexture;
            if(active)Print(mark,glyph);
            else mark.uvRect=new Rect(0,0,1,1);
        }
        Change(shadow,Regalia.SightCore);
        for(int i=0;i<4;i++)
        {
            Change(hair[i],Regalia.SightPost);
            Change(confirm[i],Regalia.SightHit);
        }
        if(identity)identity.enabled=identityPanel.enabled=!active;
        if(status)status.enabled=statusPanel.enabled=!active;
        if(notice)notice.enabled=noticePanel.enabled=false;
        if(hint)hint.enabled=hintPanel.enabled=false;
        reserve.enabled=tank.enabled=threshold.enabled=reload.enabled=false;
        healthFrame.enabled=healthFill.enabled=frameLeft.enabled=frameRight.enabled=false;
        for(int i=0;i<rounds.Length;i++)rounds[i].enabled=false;
        if(!active)return;
        lastWearer=long.MinValue;currentId=null;lastClip=null;lastGun=null;
        SetLayout();
    }

    void Rail(RawImage image,Glyph graphic,float fraction,float row,float h)
    {
        bool visible=fraction>.001f;
        if(image.enabled!=visible)image.enabled=visible;
        if(!visible)return;
        float w=262*fraction;
        Print(image,graphic,fraction);
        Place(image.rectTransform,area.Port(138+w*.5f),area.Rise(row),w*area.Unit,h*area.Unit);
    }
    void Strength(Runner r,Control c,bool native,string id,bool plates)
    {
        float now=Time.unscaledTime;
        long wearer=native?c.Identity:0;
        string suit=native?c.Identifier:id;
        var h=native?c.Vitals:default;
        if(Ride!=null)h=VitalsAt(now);
        bool soldier=(native||Ride!=null)&&h.Valid;
        if(lastWearer!=wearer || currentId!=suit || lastFrame!=r.Body || soldier!=wasSoldier)
        {
            lastWearer=wearer;currentId=suit;lastFrame=r.Body;joined=now;
            lastStrength=-2;rawStrength=-1;rawEndurance=-3;lastDash=-2;
            wasSoldier=soldier;
            Print(banner,r.Body switch{
                FrameClass.Augmented=>Regalia.Marksman,FrameClass.Marine=>Regalia.Astartes,_=>Regalia.Infantry});
            Write(title,Control.Title(suit));
            vessel.enabled=aid.enabled=soldier;
            foreach(var mark in divisions)mark.enabled=soldier;
            if(!soldier)wounds.enabled=loss.enabled=false;
            Record.Event("portrait",$"name={suit} frame={r.Body} squad={soldier}");
        }
        life.Track(wearer,h,now,Time.unscaledDeltaTime);
        int health=soldier?Math.Max(0,(int)MathF.Ceiling(h.Health)):-1;
        if(health!=lastStrength)
        {
            lastStrength=health;
            Write(hpLabel,soldier?health.ToString():null);
            hpLabel.color=h.Fraction<.23f?warning:parchment;
        }
        if(soldier)
        {
            if(life.Core!=rawStrength)
            {
                rawStrength=life.Core;
                Rail(wounds,Regalia.Vital,life.Core,73,14);
            }
            if(life.Tail>life.Core)Rail(loss,Regalia.Pulse,life.Tail,73,12);
            else if(loss.enabled)loss.enabled=false;
        }
        float cost=r.Limits.DashCost/r.Limits.Stamina;
        if(cost!=lastDash)
        {
            lastDash=cost;
            Place(notch.rectTransform,area.Port(138+262*cost),area.Rise(56),12*area.Unit,8*area.Unit);
        }
        float endurance=Math.Clamp(r.Stamina/r.Limits.Stamina,0,1);
        float state=r.Spent?-r.Exhaustion:endurance;
        if(state!=rawEndurance)
        {
            rawEndurance=state;
            Rail(breath,Regalia.Exertion,endurance,49,6);
            breath.color=endurance<cost?new Color(1,.74f,.47f,1):Color.white;
            Rail(drain,Regalia.Pulse,r.Exhaustion,49,6);
            drain.color=warning;
            notch.color=endurance<cost?warning:Color.white;
        }
        if(Ride!=null){FieldStatus();return;}
        Write(modeLabel,native?null:plates?"PRACTICE":"F30");
        Write(context,native?null:plates?"F9   End practice      H   Help":"V   View     Shift+V   RTS");
        bool reading=c!=null && now<c.Until;
        string invite=plates || reading?null:"T   Vindicare     Hold to recruit";
        string note=native && c.Commanded && now-joined<3.5f?"VERY HARD     /     Shift+V   Command":
            native && c.Commanded?c.Marching:
            native && c.Assistance?c.Activity:now-joined<5?(native?"Shift+V   Command     H   Controls":invite):null;
        Write(dispatch,note);
        bool advancing=native && c.Commanded && c.Marching!=null && note==c.Marching;
        if(direction.enabled!=advancing)direction.enabled=advancing;
        if(advancing)direction.rectTransform.localRotation=Quaternion.Euler(0,0,180-c.Bearing(r));
    }
    void Count(ClipStrip strip)
    {
        if(lastClip==strip)return;
        lastClip=strip;
        int n=strip.Size;
        if(n!=stripSize)
        {
            stripSize=n;
            float u=area.Unit;
            for(int i=0;i<cartridges.Length;i++)
            {
                var bead=cartridges[i];
                bead.enabled=i<n;
                if(i>=n)continue;
                float spacing=strip.Interval;
                float x=area.Starboard(37+(n-i-.5f)*spacing);
                Place(bead.rectTransform,x,area.Rise(37),Math.Min(19,spacing*.95f)*u,13*u);
            }
            Write(supply,n==0?null:"/ "+n);
        }
        count[0].enabled=n>0 && strip.Tens>=0;
        count[1].enabled=n>0;
        if(n>0)
        {
            if(strip.Tens>=0)Print(count[0],Regalia.Figures[strip.Tens]);
            Print(count[1],Regalia.Figures[strip.Ones]);
            count[0].color=count[1].color=strip.Warn?warning:Color.white;
        }
        for(int i=0;i<n;i++)
            cartridges[i].color=i>=strip.Visible?emptyInk:strip.Warn?warning:strip.Reloading?amber:Color.white;
        capacitor.enabled=n>0 && strip.Reloading;
        if(capacitor.enabled)
        {
            float span=strip.Size*strip.Interval,w=span*strip.Progress;
            Place(capacitor.rectTransform,area.Starboard(37+span-.5f*w),area.Rise(24),w*area.Unit,4*area.Unit);
        }
    }
    void Armament(Runner r,Control c,bool native,Sling sling)
    {
        if(Ride?.Controls==true)
        {
            Count(default);
            kitMark.enabled=false;
            firearm.color=parchment;
            return;
        }
        kitMark.enabled=true;
        bool paired=native && c.PairedKit, close=paired && r.Aim<=.25f;
        bool own=!native || c.LocalRifle;
        var gun=paired?Weapon.Blade:own?r.Gun:Weapon.Native;
        if(lastGun!=gun || wasPaired!=paired || wasAiming!=close)
        {
            lastGun=gun;wasPaired=paired;wasAiming=close;
            var (icon,name)=gun switch{
                Weapon.Sniper=>(Regalia.Exitus,"EXITUS RIFLE"),
                Weapon.Pistol=>(Regalia.Sidearm,"EXITUS PISTOL"),
                Weapon.Dagger=>(Regalia.Dagger,"DAGGER"),
                Weapon.Lasgun=>(Regalia.Lasgun,"LASGUN"),
                Weapon.Plasma=>(Regalia.Plasma,"PLASMA GUN"),
                Weapon.Bolter=>(Regalia.Bolter,"BOLT RIFLE"),
                Weapon.Blade when !close=>(Regalia.Bolter,"BOLT PISTOL"),
                Weapon.Blade=>(Regalia.Blade,"CHAINSWORD"),
                _=>(Regalia.Orders,c?.Gear.CloseCombat==true?"MELEE":"SQUAD WEAPON")};
            currentName=name;
            Print(kitMark,icon);
        }
        Count(own && !paired && gun!=Weapon.Dagger?ClipStrip.For(r.Rounds,r.Magazine,r.Loading,r.Loading?r.Reload:0):default);
        string state=r.Changing?"SWITCHING":r.Loading?"RELOADING":!r.Equipped?"HOLSTERED":r.Blocked?"OBSTRUCTED":
            optics?(r.ScopePower.ToString("0.#")+"x   "+(native?c.RifleMark:null)):currentName;
        if(sling?.Loaded==true && !r.Loading && r.Equipped && !optics)
            state=(sling.InHand?"2    ":"1    ")+state;
        Write(firearm,state);
        firearm.color=r.Loading?bronze:r.Blocked?warning:parchment;
    }
}
