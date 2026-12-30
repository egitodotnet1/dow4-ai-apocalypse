using System;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Princeps.Ground;

internal static class Desktop
{
    internal static bool Read(out Pad result,bool expert=false)
    {
        result=default;
        var keys=Keyboard.current;
        var mouse=Mouse.current;
        if(keys==null || mouse==null)return false;
        Button pressed=0,held=0;
        void Sample(Button name,ButtonControl source)
        {
            if(source==null)return;
            if(source.isPressed)held|=name;
            if(source.wasPressedThisFrame)pressed|=name;
        }
        Sample(Button.Forward,keys.wKey);
        Sample(Button.Back,keys.sKey);
        Sample(Button.Left,keys.aKey);
        Sample(Button.Right,keys.dKey);
        Sample(Button.Sprint,keys.leftShiftKey);
        Sample(Button.Sprint,keys.rightShiftKey);
        Sample(Button.Crouch,keys.leftCtrlKey);
        Sample(expert?Button.Dash:Princeps.Field.Footwork.ToggleCrouch?Button.ToggleCrouch:Button.Crouch,keys.cKey);
        Sample(Button.Jump,keys.spaceKey);
        Sample(Button.Walk,keys.leftAltKey);
        Sample(Button.Fire,mouse.leftButton);
        Sample(Button.Aim,mouse.rightButton);
        Sample(Button.Draw,keys.fKey);
        Sample(Button.Reload,keys.rKey);
        Sample(Button.Strike,keys.qKey);
        if(expert)
        {
            Sample(Button.Aim,keys.lKey);
            Sample(PilotPad.PanUp,keys.digit7Key);
            Sample(PilotPad.PanUp,keys.numpad8Key);
            Sample(PilotPad.PanDown,keys.digit8Key);
            Sample(PilotPad.PanDown,keys.numpad2Key);
            Sample(PilotPad.PanLeft,keys.digit9Key);
            Sample(PilotPad.PanLeft,keys.numpad4Key);
            Sample(PilotPad.PanRight,keys.digit0Key);
            Sample(PilotPad.PanRight,keys.numpad6Key);
        }
        else
        {
            Sample(Button.Strike,keys.digit3Key);
            Sample(Button.Strike,mouse.middleButton);
        }
        Sample(Button.Dash,keys.zKey);
        if(!expert)Sample(Button.Dash,mouse.backButton);
        Sample(Button.Switch,keys.vKey);
        Sample(Button.Alternate,keys.f6Key);
        Sample(Button.Escape,keys.escapeKey);
        Sample(Button.Roster,keys.tabKey);
        Sample(expert?Button.Fire:Button.Member,keys.jKey);
        Sample(Button.Support,keys.f8Key);
        Sample(Button.Use,keys.eKey);
        Sample(Button.Recover,keys.gKey);
        Sample(Button.Hire,keys.tKey);
        Sample(Button.Outfit,keys.nKey);
        Sample(Button.Practice,keys.f9Key);
        Sample(Button.Detail,keys.f5Key);
        Sample(Button.Motion,keys.f7Key);
        Sample(Button.Issued,keys.digit1Key);
        Sample(Button.Recovered,keys.digit2Key);
        Sample(Button.Guide,keys.hKey);
        Sample(Button.LeftPage,keys.leftArrowKey);
        Sample(Button.RightPage,keys.rightArrowKey);
        Sample(Button.Next,keys.downArrowKey);
        Sample(Button.Previous,keys.upArrowKey);
        Sample(Button.Wider,keys.rightBracketKey);
        Sample(Button.Narrower,keys.leftBracketKey);
        Sample(Button.Faster,keys.equalsKey);
        Sample(Button.Slower,keys.minusKey);
        Sample(Button.Station,keys.xKey);
        Sample(Button.Unload,keys.uKey);
        var delta=mouse.delta.ReadValue();
        result=new(pressed,held,delta.x,delta.y,Math.Sign(mouse.scroll.ReadValue().y));
        return result.Sane;
    }
}
