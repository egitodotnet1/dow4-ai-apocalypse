namespace Princeps.Field;

// Relative times follow the visible mechanism. A full magazine may be in
// the well while the bolt is still open or the cell connector is latching.
public readonly record struct ReloadBeat(float At,Cue Sound,float Gain);
public readonly record struct ReloadPlan(float Seconds,ReloadBeat Withdraw,ReloadBeat Contact,
    ReloadBeat Seat,ReloadBeat Finish)
{
    public static ReloadPlan For(Weapon kind)=>kind switch
    {
        Weapon.Sniper=>new(2.48f,new(.179f,Cue.Grip,.248f),new(.539f,Cue.Guide,.217f),
            new(.685f,Cue.Seat,.371f),new(.813f,Cue.DrawBolt,.395f)),
        Weapon.Lasgun=>new(Footwork.LongGunReady,new(.208f,Cue.Latch,.22f),new(.305f,Cue.Action,.168f),
            new(Footwork.LongGunSeat/Footwork.LongGunReady,Cue.Contact,.316f),new(.829f,Cue.Latch,.18f)),
        Weapon.Plasma=>new(2.58f,new(.19f,Cue.Vent,.322f),new(.286f,Cue.Grip,.251f),
            new(.786f,Cue.Contact,.37f),new(.826f,Cue.Prime,.251f)),
        Weapon.Bolter=>new(2.32f,new(.182f,Cue.Action,.284f),new(.545f,Cue.Guide,.29f),
            new(.695f,Cue.Slam,.408f),new(.844f,Cue.Rack,.368f)),
        _=>default
    };
}
