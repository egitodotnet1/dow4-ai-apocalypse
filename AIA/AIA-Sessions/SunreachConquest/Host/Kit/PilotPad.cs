using System;
using Princeps.Transit;
using static Princeps.Transit.Steering;

namespace Princeps.Ground;

// Desktop.Read uses the seat-only keyboard map in the integration overlay.
// Keep physical Q separate from the normal middle-button and 3 aliases.
internal sealed class PilotPad
{
    internal const Button PanLeft=(Button)(1UL<<43), PanRight=(Button)(1UL<<44),
        PanUp=(Button)(1UL<<45), PanDown=(Button)(1UL<<46);
    bool waitE,waitGun,waitPods;
    internal void Board()
    {
        waitE=waitGun=waitPods=true;
    }
    internal static bool Leave(Pad p)=>p.Tap(Button.Unload);
    internal static bool View(Pad p)=>p.Tap(Button.View);

    internal ExpertKeys Sample(Pad p,float dt,float gain)
    {
        if(!p.Sane || !(dt>0) || !float.IsFinite(dt))return default;
        if(!p.IsDown(Button.Use))waitE=false;
        if(!p.IsDown(Button.Fire))waitGun=false;
        if(!p.IsDown(Button.Aim))waitPods=false;
        float pan=110*Rad*Math.Min(.12f,dt);
        float yaw=(waitE?0:p.IsDown(Button.Use)?1:0)-(p.IsDown(Button.Strike)?1:0);
        return new(p.Axis(Button.Back,Button.Forward),p.Axis(Button.Right,Button.Left),yaw,
            p.IsDown(Button.Jump),p.IsDown(Button.Crouch),p.IsDown(Button.Sprint),
            !waitGun&&(p.IsDown(Button.Fire)||p.Tap(Button.Fire)),
            !waitPods&&(p.IsDown(Button.Aim)||p.Tap(Button.Aim)),p.Tap(Button.Reload),
            p.LookX*Safe(gain)+pan*p.Axis(PanRight,PanLeft),
            p.LookY*Safe(gain)+pan*p.Axis(PanUp,PanDown),p.Tap(Button.Draw),
            p.IsDown(Button.Dash)||(!waitE && p.IsDown(Button.Use)&&p.IsDown(Button.Strike)));
    }
}
