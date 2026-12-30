using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Princeps.Field;

namespace Princeps.Ground;

// Native Unity canvases render independently of the stripped IMGUI implementation.
internal sealed partial class Display
{
    readonly GameObject root;
    readonly Objects store;
    readonly RawImage[] hair=new RawImage[4], confirm=new RawImage[4], rounds=new RawImage[Runner.Capacity];
    readonly RawImage pin,shadow,scope,leftMask,rightMask,reload;
    readonly RawImage reserve,tank,threshold;
    readonly Color rested=new(.51f,.84f,.78f,1);
    readonly Color amber=new(.98f,.65f,.23f,1),ivory=new(.96f,.95f,.88f,1),dark=new(.035f,.042f,.046f,.86f);
    readonly Color orange=new(1,.32f,.09f,1),shadowed=new(.013f,.013f,.01f,.96f);
    TextMeshProUGUI status,hint,identity,notice;
    TextMeshProUGUI nativeLabel;
    RawImage statusPanel,hintPanel,identityPanel,noticePanel;
    int width=-1,height=-1;
    float scale;
    bool optics;
    public bool Online=>root && root.activeSelf;
    internal const string Name="Princeps Field Reticle";

    internal Display(Objects owned)
    {
        store=owned;
        root=owned.Make("Field Reticle",5);
        root.name=Name;
        root.SetActive(false);
        root.AddComponent<RectTransform>();
        var canvas=root.AddComponent<Canvas>();
        canvas.renderMode=RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder=32000;
        var passthrough=root.AddComponent<CanvasGroup>();
        passthrough.blocksRaycasts=false;
        passthrough.interactable=false;
        leftMask=Block("left stop",Color.black);
        rightMask=Block("right stop",Color.black);
        scope=Block("glass",Color.white);
        scope.texture=Glass();
        Signals();
        for(int i=0;i<4;i++)
        {
            hair[i]=Block("post",ivory);
            confirm[i]=Block("impact",amber);
        }
        shadow=Block("ring",shadowed); pin=Block("dot",orange);
        for(int i=0;i<rounds.Length;i++) rounds[i]=Block("chamber "+i,amber);
        reload=Block("reload",ivory);
        tank=Block("stamina strip",dark);
        reserve=Block("stamina",rested);
        threshold=Block("dash cost",ivory);
        try
        {
            foreach(var original in UnityEngine.Object.FindObjectsOfType<TextMeshProUGUI>())
            {
                if(!original || !original.font || !original.fontSharedMaterial || original.fontSize<12 ||
                   original.fontSize>35 || string.IsNullOrWhiteSpace(original.text) || original.text.Length<4 ||
                   !original.canvas || original.canvas.renderMode==RenderMode.WorldSpace) continue;
                nativeLabel=original;break;
            }
            if(nativeLabel) Record.Event("hud","native font "+nativeLabel.font.name);
        }
        catch(Exception ex) { Record.Event("hud","using TMP default "+ex.GetType().Name); }
        try
        {
            statusPanel=Block("ammunition background",dark);
            identityPanel=Block("unit background",dark);
            hintPanel=Block("controls background",dark);
            noticePanel=Block("orders background",dark);
            Brass(statusPanel,315,42,true);
            Brass(identityPanel,428,42,false);
            Brass(hintPanel,1060,76,false,true);
            Brass(noticePanel,816,42,false,true);
            status=Label("magazine",TextAlignmentOptions.MidlineRight);
            hint=Label("field guide",TextAlignmentOptions.Center);
            identity=Label("commander",TextAlignmentOptions.MidlineLeft);
            notice=Label("orders",TextAlignmentOptions.Center);
        }
        catch(Exception ex) { Record.Fault("optional labels",ex); }
        MakeInsignia();
        Record.Event("hud","set up screen overlay and scoped reticle");
    }

    internal void Enabled(bool active)
    {
        if(root && root.activeSelf!=active) root.SetActive(active);
    }

    GameObject Item(string name)
    {
        var go=new GameObject(name);
        go.layer=5;
        var rt=go.AddComponent<RectTransform>();
        rt.SetParent(root.transform,false);
        rt.anchorMin=rt.anchorMax=rt.pivot=new Vector2(.5f,.5f);
        return go;
    }
    RawImage Block(string name,Color color)
    {
        var go=Item(name);
        var box=go.AddComponent<RawImage>();
        box.texture=Texture2D.whiteTexture;
        box.raycastTarget=false;
        box.color=color;
        return box;
    }
    TextMeshProUGUI Label(string name,TextAlignmentOptions alignment)
    {
        var text=Item(name).AddComponent<TextMeshProUGUI>();
        text.raycastTarget=false;
        if(nativeLabel)
        {
            text.font=nativeLabel.font;
            text.fontSharedMaterial=nativeLabel.fontSharedMaterial;
            text.fontStyle=nativeLabel.fontStyle & (FontStyles.Bold|FontStyles.SmallCaps);
        }
        text.alignment=alignment;
        text.color=ivory;
        text.fontSize=18;
        text.enableAutoSizing=true;
        text.fontSizeMin=12;
        text.fontSizeMax=18;
        text.overflowMode=TextOverflowModes.Ellipsis;
        // Guard02 terminated in the native TMP outline setter. Retain the shared font material untouched.
        Record.Event("label","configured "+name);
        return text;
    }

    Texture2D Glass()
    {
        const int n=Princeps.Field.Glass.Size;
        var t=store.Keep(new Texture2D(n,n,TextureFormat.RGBA32,false,false));
        var pixels=new Color32[n*n];
        for(int j=0;j<n;j++) for(int i=0;i<n;i++)
        {
            float x=(i+.5f-n*.5f)*(1080f/n),y=(j+.5f-n*.5f)*(1080f/n);
            var sample=Princeps.Field.Glass.Sample(x,y);
            pixels[j*n+i]=new Color32(sample.R,sample.G,sample.B,sample.A);
        }
        t.wrapMode=TextureWrapMode.Clamp;
        t.SetPixels32(pixels);
        t.Apply(false,true);
        return t;
    }

    static void Place(RectTransform rect,float x,float y,float w,float h,float roll=0)
    {
        rect.sizeDelta=new Vector2(w,h);
        rect.anchoredPosition=new Vector2(x,y);
        rect.localRotation=Quaternion.Euler(0,0,roll);
    }
    bool cockpit;
    void Resize()
    {
        width=Screen.width; height=Screen.height;
        scale=Math.Clamp(height/960f,.75f,2);
        float bank=(cockpit?1:-1)*(height*.5f-78*scale);
        Place(impact.rectTransform,0,0,width,height);
        float size=Math.Min(width,height);
        var extra=(width-size)*.5f;
        Place(scope.rectTransform,0,0,size,size);
        Place(leftMask.rectTransform,-size*.5f-extra*.5f,0,extra+.5f,height);
        Place(rightMask.rectTransform,size*.5f+extra*.5f,0,extra+.5f,height);
        for(int i=0;i<rounds.Length;i++)
            Place(rounds[i].rectTransform,width*.5f-(42+22*(4-i))*scale,-height*.5f+43*scale,15*scale,5*scale);
        if(status)
        {
            status.fontSizeMin=12*scale;
            status.fontSizeMax=17*scale;
            float w=Math.Min(275*scale,width*.42f);
            Place(status.rectTransform,(width-w)*.5f-33*scale,bank,w,32*scale);
            Place(statusPanel.rectTransform,(width-w)*.5f-33*scale,bank,w+22*scale,35*scale);
        }
        if(identity)
        {
            identity.fontSizeMin=12*scale;
            identity.fontSizeMax=18*scale;
            float w=Math.Min(398*scale,width*.42f);
            Place(identity.rectTransform,(w-width)*.5f+33*scale,bank,w,35*scale);
            Place(identityPanel.rectTransform,(w-width)*.5f+33*scale,bank,w+22*scale,35*scale);
        }
        if(notice)
        {
            notice.fontSizeMin=12*scale;
            notice.fontSizeMax=18*scale;
            Place(notice.rectTransform,0,-height*.5f+137*scale,Math.Min(width-34,788*scale),36*scale);
            Place(noticePanel.rectTransform,0,-height*.5f+137*scale,Math.Min(width-18,820*scale),40*scale);
        }
        if(hint)
        {
            hint.fontSizeMin=11*scale;
            hint.fontSizeMax=17*scale;
            Place(hint.rectTransform,0,height*.5f-67*scale,Math.Min(width-24,1160*scale),71*scale);
            Place(hintPanel.rectTransform,0,height*.5f-67*scale,Math.Min(width-16,1168*scale),75*scale);
        }
    }

    internal void Paint(Runner r,Training targets,Camera cam,Control control,string id,bool plates,Sling loadout)
    {
        Enabled(true);
        bool native=control?.Bound==true;
        bool vehicle=native && control.Mounted;
        bool panel=vehicle && control.ProtectedSight && !r.View.Shoulder;
        if(width!=Screen.width || height!=Screen.height || cockpit!=panel)
        {
            cockpit=panel;
            Resize();
        }
        bool illustrated=!vehicle && artReady;
        ActivateInfantry(illustrated);
        PaintRoster(control?.Roster);
        bool spectator=native && !control.LocalRifle;
        optics=!vehicle && r.Aim>.79f && !r.View.Shoulder && r.Gun==Weapon.Sniper;
        scope.enabled=leftMask.enabled=rightMask.enabled=optics;
        // The over-shoulder ray starts on the shoulder boom. Projecting from
        // the character's eye shifts the marker left of the checked line.
        var offset=System.Numerics.Vector3.Transform(r.SightOrigin+r.Forward*14-r.View.Position,
            System.Numerics.Quaternion.Conjugate(r.View.Rotation));
        float pixels=height*.5f/MathF.Tan(r.View.Fov*Runner.Rad*.5f);
        float x=optics || vehicle || spectator?0:offset.X*pixels/Math.Max(.1f,offset.Z);
        float y=optics || vehicle || spectator?0:offset.Y*pixels/Math.Max(.1f,offset.Z);
        float u=scale;
        bool onScreen=CentreOnBarrel(ref x,ref y);
        float baseSize=(illustrated?7.2f:5.3f)*u;
        Place(shadow.rectTransform,x,y,baseSize,baseSize);
        Place(pin.rectTransform,x,y,3.2f*u,3.2f*u);
        shadow.enabled=Ride?.Controls!=true && !(vehicle && control.HoldActive);
        pin.enabled=shadow.enabled && !illustrated;
        pin.color=r.Blocked?orange:optics?amber:ivory;
        shadow.color=illustrated?pin.color:shadowed;
        bool hit=Ride!=null?DirectHit:native?Time.unscaledTime-control.ConfirmedAt<.24f:targets!=null && r.Age-targets.LastHit<.24f;
        for(int i=0;i<4;i++)
        {
            hair[i].enabled=Ride?.Controls==true?onScreen:r.Equipped && !optics && !(vehicle && control.HoldActive);
            hair[i].color=Ride?.Controls==true?ivory:r.Blocked?orange:ivory;
            float a=MathF.PI*i*.5f;
            float reach=Ride?.Controls==true?10*u:u*((illustrated?9:11)+5*r.Run+11*r.Kick+6*r.Lift-4*r.Aim);
            Place(hair[i].rectTransform,x+MathF.Cos(a)*reach,y+MathF.Sin(a)*reach,(illustrated?9.7f:8)*u,(illustrated?4.9f:1.8f)*u,90*i);
            if(Ride?.Driving==true){PilotMark(i,a);continue;}
            confirm[i].enabled=hit;
            if(!hit) continue;
            a+=MathF.PI*.25f;
            confirm[i].color=Ride!=null&&Dropped?new Color(1,.38f,.17f,1):!native && targets?.Centre==true?orange:illustrated?Color.white:amber;
            Place(confirm[i].rectTransform,x+MathF.Cos(a)*15*u,y+MathF.Sin(a)*15*u,(illustrated?12:9)*u,(illustrated?5:3)*u,90*i+45);
        }
        Incoming(r,control,native,u);
        if(illustrated)
        {
            FieldPanel(r,control,native,id,plates,loadout);
            return;
        }
        for(int i=0;i<rounds.Length;i++)
        {
            rounds[i].enabled=!vehicle && !spectator;
            rounds[i].color=Condition.Supply(i,rounds.Length,r.Rounds,r.Magazine)?amber:dark;
        }
        reload.enabled=!vehicle && !spectator && r.Loading;
        if(r.Loading) Place(reload.rectTransform,width*.5f-(141-55*r.Reload)*u,-height*.5f+34*u,
                            110*r.Reload*u,2.3f*u);
        float available=Math.Clamp(r.Stamina/r.Limits.Stamina,0,1);
        float bar=Math.Min(width*.35f,266*u);
        float origin=-width*.5f+26*u;
        float row=-height*.5f+43*u;
        PlainBars(r,control,native,vehicle,u,bar,origin,row);
        bool onFoot=!vehicle && !optics;
        tank.enabled=onFoot;
        reserve.enabled=onFoot && (available>0 || r.Exhaustion>0);
        threshold.enabled=onFoot;
        if(onFoot)
        {
            float length=bar*(available>0?available:r.Exhaustion);
            Place(tank.rectTransform,origin+.5f*bar,row,bar+4*u,8*u);
            Place(reserve.rectTransform,origin+.5f*length,row,length,4.5f*u);
            Place(threshold.rectTransform,origin+bar*r.Limits.DashCost/r.Limits.Stamina,row,2*u,8*u);
            reserve.color=r.Spent?orange:r.Stamina<r.Limits.DashCost?amber:rested;
        }
        if(status)
        {
            string state=r.Loading?"RELOAD":!r.Equipped?"HOLSTERED":r.Blocked?"OBSTRUCTED":
                         r.Gun==Weapon.Sniper?"VINDICARE":r.Gun==Weapon.Bolter?"BOLT RIFLE":r.Gun.ToString().ToUpperInvariant();
            string next=vehicle?control.SeatName:native && control.PairedKit?
                (!r.Equipped?"HOLSTERED":r.Aim>.25f?"BOLT PISTOL":"CHAINSWORD"):spectator?(control.Gear.CloseCombat?"MELEE":"UNIT WEAPON"):
                state+"     "+r.Rounds+" / "+r.Magazine;
            if(!vehicle && !spectator && loadout?.Loaded==true) next=(loadout.InHand?"[2]   ":"[1]   ")+next;
            if(optics && native && r.Gun==Weapon.Sniper && !r.Loading && !r.Blocked && control.RifleMark is string focus)
                next=focus+"    "+r.Rounds+" / "+r.Magazine;
            if(optics && !r.Blocked) next=$"{r.ScopePower:0.#}x     "+next;
            if(vehicle) next+=$"     {Math.Min(999,(int)MathF.Round(control.Gauges.MetresPerSecond*3.6f))} KM/H";
            if(status.text!=next) status.text=next;
        }
        if(identity)
        {
            string title=native?Control.Title(control.Identifier)+"     "+Math.Max(0,(int)control.Health)+" HP":
                Control.Title(id)+(plates?"    /    PRACTICE":"    /    CASTIGATOR");
            if(native && control.Assistance) title+="     /     "+(control.Passenger?"SUPPORT PAUSED":control.Activity);
            if(identity.text!=title) identity.text=title;
        }
        if(notice)
        {
            var message=control!=null && Time.unscaledTime<control.Until?control.Status:control?.Nearby(r);
            // Keep the working hand and magazine clear. The permanent identity
            // line still shows support and the weapon panel shows the reload.
            if(r.Loading && message!=null && message.StartsWith("Squad support",StringComparison.Ordinal)) message=null;
            notice.enabled=!string.IsNullOrEmpty(message);
            noticePanel.enabled=notice.enabled;
            if(notice.enabled && notice.text!=message) notice.text=message;
        }
        if(hint)
        {
            bool show=GuideHeld;
            hint.enabled=show;
            if(cockpit && show)
            {
                Place(hint.rectTransform,0,height*.5f-154*u,Math.Min(width-34,1160*u),71*u);
                Place(hintPanel.rectTransform,0,height*.5f-154*u,Math.Min(width-16,1168*u),75*u);
            }
            hintPanel.enabled=show;
            if(show)
            {
                string controls=vehicle && control.HoldActive?"WASD  Walk     Mouse  Look     Ctrl / C  Crouch     X  Cupola     E  Unload     Shift+V  RTS":
                    vehicle && control.Passenger && Bay.HasRoom(control.Fit.Unit)?"WASD  Drive     X  Cupola / rail / periscope / hold     E  Unload     Alt + E  Take turret":
                    vehicle?(control.Passenger?"WASD  Drive     X  Cupola / rail / periscope     E  Unload     Alt + E  Take turret":
                    "WASD  Drive     Mouse  Aim and fire     X  Cupola / hull / periscope     U  Unload"):
                    optics?"Wheel  Zoom     RMB +/-  Aim speed     LMB  Fire     R  Reload     Release RMB  Lower sights":
                    loadout?.Loaded==true?"LMB  Fire     RMB  Aim     R  Reload     1  Issued     2  Recovered     Wheel  Swap     F  Draw     Space  Jump":
                    native && control.PairedKit?"LMB  Chainsword     RMB + LMB  Bolt pistol     Shift  Sprint     Ctrl / C  Crouch     Space  Jump     F  Draw":
                    "LMB  Fire     RMB  Aim     Shift  Sprint     Ctrl / C  Crouch     Space  Jump / climb     Mouse4 / Z  Dash     R  Reload     F  Draw";
                string guide=controls+"\nShift+V  RTS     V  View     Tab  Unit / hold for roster     E  Interact     H  Help     F5  Detail     "+
                    (vehicle?"F8 in RTS  Deployment":native?"J  Soldier     Q  Strike     F8  Support     G  Recover     Alt + E  Vehicle":"N  Outfit     G  Recover     T  Vindicare     F9  Practice");
                if(hint.text!=guide) hint.text=guide;
            }
        }
    }
}
