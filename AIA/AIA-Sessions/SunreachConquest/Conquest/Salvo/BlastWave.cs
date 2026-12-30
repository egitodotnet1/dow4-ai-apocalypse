using System;
using System.Numerics;
using Princeps.Transit;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// Observer-local and transient. Effects can only lose permission after a shot.
// Never use an observed position to find another target or to grant team sight.
internal sealed class BlastWave
{
    internal readonly RailWitness Ear=new();
    int serial;
    Signs rights;
    internal void Launch(in RailShot shot,bool fullLine)
    {
        if(shot.Number<=serial)return;
        serial=shot.Number;
        rights=fullLine?Signs.All:Signs.Muzzle;
        Ear.Launch(shot,rights);
    }

    internal void Arrive(in RailShot shot,int damage,Part part)
    {
        if(shot.Number!=serial||!Ear.Active)return;
        if(damage<=0)
        {
            rights&=Signs.Muzzle;
            return;
        }
        bool hard=shot.Kind is RailKind.Titan or RailKind.Aircraft or RailKind.Armour;
        Ear.Strike(shot,part==Part.Track?ImpactKind.Track:hard?ImpactKind.Metal:ImpactKind.Earth);
    }

    internal void Clear()
    {
        rights=Signs.None;
        Ear.Clear();
    }

    internal void Listen(double now,CommandGun gun,Vector3 eye,bool active)
    {
        if(!active||gun==null){Clear();return;}
        var muzzle=gun.Arm.Bore;
        Ear.Tick(now,muzzle.Origin,muzzle.Axis,gun.Arm.Up,gun.Order.Charge,eye,
            Ear.Active?rights:Signs.Muzzle);
    }

    // No reticle movement or gameplay recoil is stored on the soldier.
    internal Concussion Feel(Vector3 eye,Vector3 up,float sky,float strength,float aim)=>
        Concussion.Read(Ear,eye,up,sky,strength,aim);
    internal Vector3 Offset(Vector3 eye,Vector3 up,float sky,float strength,float aim)=>
        Feel(eye,up,sky,strength,aim).Shift;

}
