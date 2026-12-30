using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Princeps.Field;

namespace Princeps.Ground;

internal sealed partial class Display
{
    internal bool GuideHeld;
    void FieldPanel(Runner r,Control c,bool native,string id,bool plates,Sling sling)
    {
        if(width!=placedW || height!=placedH)
        {
            SetLayout();
            lastClip=null;lastWearer=long.MinValue;
        }
        Strength(r,c,native,id,plates);
        Armament(r,c,native,sling);
        bool roster=c?.Roster?.Open==true;
        bool show=!roster && GuideHeld;
        guideBack.enabled=guideRule.enabled=guideTitle.enabled=guideKeys.enabled=guideValues.enabled=show;
        if(show)
        {
            if(Ride!=null)TravelGuide();
            else Guide(native,optics,c,sling);
        }
        var action=Ride!=null?transportHint:c!=null && Time.unscaledTime<c.Until?c.Status:c?.Nearby(r);
        if(show || roster || string.IsNullOrWhiteSpace(action) ||
           action.StartsWith("Squad support",StringComparison.Ordinal)) action=null;
        Write(memo,action);
        memoShade.enabled=action!=null;
        if(action!=null)
        {
            float span=Math.Clamp(action.Length*10.2f,206,635);
            float u=area.Unit;
            Place(memoShade.rectTransform,area.Port(51+span*.46f),area.Rise(167),span*2.14f*u,90*u);
        }
    }
    void Guide(bool native,bool zoomed,Control c,Sling sling)
    {
        Write(guideTitle,zoomed?"EXITUS OPTIC":"VINDICARE");
        Write(guideKeys,"W A S D     SHIFT\nCTRL     /     C\nSPACE\nMOUSE 4     /     Z\nLMB     /     RMB\nR     /     F\nWHEEL   /   1 2 3\nF8\nF7\n"+
            (zoomed?"+  -":"[   ]     /     +  -")+"\nSHIFT+V / ESC");
        Write(guideValues,"Move   /   Sprint\nCrouch or slide   /   Toggle\nJump or climb\nDash\nShoot or slash   /   Aim or thrust\nReload   /   Holster\nSwitch weapon   /   Zoom in scope\nSquad marker\nCamera motion\n"+
            (zoomed?"Aim sensitivity":"Field of view   /   Look speed")+"\nReturn to command");
    }
}
