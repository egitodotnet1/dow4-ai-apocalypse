using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Transit;

internal sealed partial class Eruption
{
    // Compile the geometry routines against an isolated flat test bench on
    // the same preparation worker that inflates the fields. Never touch the
    // real terrain, observer, match serials or native renderer during warmup.
    internal static void Prime()
    {
        static float Floor(float x,float z)=>0;
        var scope=new RailWitness();
        var stage=new Eruption(Floor,Floor,Floor);
        Vector3 up=Normalize(new Vector3(0,1,.15f));
        Vector3 axis=Normalize(new Vector3(0,-.15f,1));
        var hit=new Vector3(0,3,0);
        var shot=new RailShot(1,1,-1,RailKind.Armour,0,hit-axis*440,axis,hit);
        var pit=new GroundStrike(1,hit,UnitZ*20,UnitZ*50,UnitZ,50,18,16,3,true);
        scope.Launch(shot,Signs.All);
        scope.Strike(shot,ImpactKind.Metal);
        if(!scope.Burrow(pit))throw new InvalidOperationException("Ground event unavailable");
        var eye=new Vector3(11,1,-48);
        double[] keys={0,.008,.017,.033,.052,.08,.129,.16,.184,.21,.289,.36,.421,.55,.74,.88,1.1,1.29,1.41,1.72,1.99,2.27};
        foreach(double time in keys)
        {
            scope.Tick(time,shot.Origin,axis,up,0,eye,Signs.All);
            stage.Draw(scope,Quaternion.Identity);
            if(stage.Clipped>0)throw new InvalidOperationException("Geometry budget");
        }
    }
}
