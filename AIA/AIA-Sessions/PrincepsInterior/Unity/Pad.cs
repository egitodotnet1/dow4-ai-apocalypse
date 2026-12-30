using System;

namespace Princeps.Ground;

// An action has two independent signals: its current level and the edge sampled this
// frame. A tap entirely within a frame must survive even if the button is up again.
[Flags]
public enum Button : ulong
{
    None=0,
    Forward=1UL<<0,
    Back=1UL<<1,
    Left=1UL<<2,
    Right=1UL<<3,
    Sprint=1UL<<4,
    Crouch=1UL<<5,
    ToggleCrouch=1UL<<6,
    Jump=1UL<<7,
    Walk=1UL<<8,
    Fire=1UL<<9,
    Aim=1UL<<10,
    Draw=1UL<<11,
    Reload=1UL<<12,
    Strike=1UL<<13,
    Dash=1UL<<14,
    View=1UL<<15,
    Switch=1UL<<16,
    Escape=1UL<<17,
    Roster=1UL<<18,
    Member=1UL<<19,
    Support=1UL<<20,
    Use=1UL<<21,
    Recover=1UL<<22,
    Hire=1UL<<23,
    Outfit=1UL<<24,
    Practice=1UL<<25,
    Detail=1UL<<26,
    Motion=1UL<<27,
    Shot=1UL<<28,
    Issued=1UL<<29,
    Recovered=1UL<<30,
    Guide=1UL<<31,
    LeftPage=1UL<<32,
    RightPage=1UL<<33,
    Next=1UL<<34,
    Previous=1UL<<35,
    Wider=1UL<<36,
    Narrower=1UL<<37,
    Faster=1UL<<38,
    Slower=1UL<<39,
    Station=1UL<<40,
    Unload=1UL<<41,
    Alternate=1UL<<42
}

public readonly record struct Pad(Button Pressed,Button Held,float LookX,float LookY,int Wheel)
{
    public bool IsDown(Button key)=>(Held & key)!=0;
    public bool Tap(Button key)=>(Pressed & key)!=0;
    internal int Axis(Button pos,Button neg)=>(IsDown(pos)?1:0)-(IsDown(neg)?1:0);
    internal bool Sane=>float.IsFinite(LookX) && float.IsFinite(LookY) && Wheel>=-1 && Wheel<=1;
}
