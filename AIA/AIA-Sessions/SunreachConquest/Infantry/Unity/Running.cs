using System;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.Navigation;
using Princeps.Field;
using Vectrics;

namespace Princeps.Ground;

// One paid, solo character in a private skirmish. The sprint changes only
// the desired speed returned to movement. The underlying stat stays untouched.
internal sealed partial class Control
{
    static Control onRun;
    static bool connected;
    bool runFailed;
    IntPtr runnerPtr,navPtr;
    NavAgentId runnerAgent;
    float requested,baselineRate,nextRun;
    int requests,responded,plans,runMember;
    float lastLength,lastScale;
    static void BindPace()
    {
        if(connected)return;
        var hooks=new Harmony("aia.princeps.infantry.pace");
        var submit=AccessTools.Method(typeof(NavigationSystem),nameof(NavigationSystem.SetupAgent));
        if(submit==null)throw new MissingMethodException("Infantry pace");
        try
        {
            hooks.Patch(submit,prefix:new HarmonyMethod(typeof(Control),nameof(ObserveAgent)));
            connected=true;
        }
        catch
        {
            hooks.UnpatchSelf();
            throw;
        }
    }
    // The nominal speed getter is sampled for planning and display only.
    // Preserve the chosen destination, direction, slowing effects and every
    // collision constraint. Touch only full-speed input on this local agent.
    static void ObserveAgent(NavigationSystem __instance,NavAgentId __0,ref Vector2D __2,float __3)
    {
        var pilot=onRun;
        if(pilot==null || pilot.navPtr!=__instance.Pointer || !pilot.runnerAgent.Equals(__0))return;
        try
        {
            if(pilot.unit==null || pilot.runnerPtr!=pilot.unit.Pointer || !pilot.Bound || pilot.Pending ||
               pilot.Mounted || pilot.entering || pilot.Departing || pilot.game.IsMultiplayerGame)return;
            ++pilot.plans;
            float incoming=__2.Length;
            pilot.lastLength=incoming;
            pilot.lastScale=__3;
            if(pilot.requested<=0 || Math.Abs(__3-1f)>.001f || Math.Abs(incoming-pilot.baselineRate)>.016f)return;
            ++pilot.requests;
            if(!__instance.TryGetAgentId(pilot.member,out var current) || !current.Equals(__0))return;
            __2=__2.Sized(pilot.requested);
            ++pilot.responded;
        }
        catch(Exception e)
        {
            pilot.runFailed=true;
            pilot.ReturnPace();
            Record.Fault("infantry stride",e);
        }
    }

    internal void Pace(Runner r,Input input)
    {
        if(!Commanded || runFailed || game.IsMultiplayerGame){ReturnPace();return;}
        if(game.IsMultiplayerGame || !Bound || Pending || Mounted || entering || Departing ||
           !LocalRifle || Identifier!="unit_am_assassin" || unit.MemberCount!=1 || !Valid())
        {
            ReturnPace();
            return;
        }
        try
        {
            if(onRun==this && (unit.Pointer!=runnerPtr || member!=runMember))ReturnPace();
            if(onRun!=this)
            {
                if(onRun!=null)throw new InvalidOperationException("Already running");
                var nav=Battle.NavigationSystem;
                if(nav==null || !nav.TryGetAgentId(member,out runnerAgent))return;
                baselineRate=unit.GetCurrentSpeed();
                if(!float.IsFinite(baselineRate)||Math.Abs(baselineRate-5.5f)>.001f)return;
                BindPace();
                navPtr=nav.Pointer;
                runnerPtr=unit.Pointer;
                runMember=member;
                requests=responded=plans=0;
                nextRun=0;
                requested=0;
                onRun=this;
                Record.Event("pace",$"step=bind id={Id} actor={member} base={baselineRate} tick={battle.CurrentTick}");
            }
            bool demand=input.Side!=0 || input.Ahead!=0 || r.Dodging || r.Slide>.08f;
            requested=demand && !input.Shoot && !r.Loading?Math.Clamp(r.Speed.Length(),.53f,8):0;
            if(r.Age<nextRun)return;
            nextRun=r.Age+.15f;
            Record.Event("pace",$"step=read id={Id} frame={r.Age:F3} requested={requested:F3} calls={requests} scaled={responded} plans={plans} velocity={lastLength:F3} scale={lastScale:F3} current={r.GroundSpeed:F3} tick={battle.CurrentTick}");
        }
        catch(Exception ex)
        {
            runFailed=true;
            ReturnPace();
            Record.Fault("read selected pace",ex);
        }
    }
    void ReturnPace()
    {
        if(onRun!=this)return;
        onRun=null;
        requested=0;
        runnerPtr=navPtr=IntPtr.Zero;
        Record.Event("pace",$"step=release id={Id} calls={requests} scaled={responded} plans={plans} active={onRun!=null}");
    }
}
