using System;
using KingArt.BattleLib;
using Vectrics;
using MotionStat=KingArt.BattleLib.Public.Entities.Entities.Components.MotionSpeed;

namespace Princeps.Ground;

internal sealed partial class Control
{
    // Observe the simulation before deciding which type of movement is suitable for a squad.
    // No navigation writes, physics overrides or relocation.
    bool skipVelocity;
    float nextTrace;
    internal void AnchorVelocity(Princeps.Field.Runner runner)
    {
        if(skipVelocity || !Bound || Mounted || Pending || member<0) return;
        try
        {
            var nav=Battle.NavigationSystem;
            if(nav==null || !nav.TryGetAgentId(member,out var agent)) return;
            var movement=Vector2DUtil.ToVector3(nav.GetAgentVelocity(agent),0);
            runner.WalkingVelocity(movement.N());
            if(Record.Inspect && runner.Age>=nextTrace)
            {
                nextTrace=runner.Age+.33f;
                Record.Event("stride",$"unit={Id} member={member} hint={movement} speed={runner.GroundSpeed:0.000} offset={runner.LastOffset:0.000}");
            }
        }
        catch(Exception e)
        {
            skipVelocity=true;
            Record.Fault("unit velocity reading",e);
        }
    }
}
