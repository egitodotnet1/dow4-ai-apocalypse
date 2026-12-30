using System;
using System.IO;
using KingArt.GameCore;
using KingArt.GameLib;
using KingArt.Ui.Public.Services;
using Princeps.Field;
using UnityEngine;
using UnityEngine.InputSystem;
using Keys=Princeps.Field.Input;

namespace Princeps.Ground;

internal sealed partial class Session:IDisposable
{
    internal const string Map=Preset.Map;
    readonly string folder;
    readonly Objects owned=new();
    readonly Game game;
    readonly string generation;
    Lease lease;
    World world;
    Runner player;
    Puppet actor;
    Training training => null;
    Feedback sound;
    Display display;
    bool disposed;
    float poll,wait;
    int primed;
    int quality;
    bool fireLatch;
    bool duckToggle;
    internal Session(string dir,bool captureCursor=true,string art=null)
    {
        ownCursor=captureCursor;
        folder=dir;
        originFolder=art??Path.Combine(dir,"Crew","Origin");
        game=ServiceLocator.GetService<Game>();
        if(game==null || !game.IsBattleRunning || game.IsMultiplayerGame || game.ScenarioConfig.Identifier!=Map)
            throw new InvalidOperationException("Single-player map mismatch");
        generation=game.BattleGeneration.ToString();
        Record.Event("battle",$"single=true generation={generation} map={game.ScenarioConfig.Identifier} slot={(int)game.LocalPlayerBattleSlotId}");
    }

    bool Ready()=>game.IsBattleRunning && !game.IsMultiplayerGame && game.BattleGeneration.ToString()==generation &&
                  game.ScenarioConfig?.Identifier==Map && game.Pointer==ServiceLocator.GetService<Game>()?.Pointer;

    static int Layer(Camera c)
    {
        int mask=c.cullingMask;
        if((mask&1)!=0) return 0;
        for(int i=1;i<32;i++)
        {
            string n=LayerMask.LayerToName(i);
            if((mask&(1<<i))!=0 && n!="" && n!="UI" && (n.Contains("Unit") || n.Contains("Battle"))) return i;
        }
        throw new InvalidOperationException("No visible presentation layer");
    }

    void Leave(string reason)
    {
        if(lease==null && !awaitingBody && control==null)return;
        Handback=reason;
        var active=lease;
        lease=null;
        browsing=duckToggle=false;
        muster=-1;
        wait=Time.unscaledTime+.36f;
        try
        {
            try { RetireDetail(); }
            finally { active?.Dispose(); }
        }
        finally
        {
            if(audioRoot)audioRoot.SetActive(false);
            if(actor!=null && actor.Root)actor.Root.SetActive(false);
            display?.Enabled(false);
            player?.Interrupt();
            Clearing();
        }
    }

    readonly bool ownCursor;
    internal bool Playing=>lease!=null;
    Keys ReadKeys(Pad input)
    {
        float previousFov=player.Fov;
        float x=input.Axis(Button.Right,Button.Left);
        float z=input.Axis(Button.Forward,Button.Back);
        if(input.Tap(Button.Motion))
        {
            quality=(quality+1)%3;
            player.BobAmount=player.Shake=quality==0?1:quality==1?.38f:0;
            Record.Event("comfort","bob and shake "+player.Shake);
        }
        if(input.Tap(Button.Narrower)) player.Fov=Math.Max(60,player.Fov-4);
        if(input.Tap(Button.Wider)) player.Fov=Math.Min(92,player.Fov+4);
        int step=(input.Tap(Button.Faster)?1:0)-(input.Tap(Button.Slower)?1:0);
        if(step!=0 && input.IsDown(Button.Aim))
            player.ZoomSensitivity=Math.Clamp(player.ZoomSensitivity+step*.05f,.5f,2);
        else if(step!=0)
            player.Sensitivity=Math.Clamp(player.Sensitivity+step*.01f,.03f,.30f);
        if(step!=0 || previousFov!=player.Fov || input.Tap(Button.Motion))
            control?.Tell($"FOV {player.Fov:0.#}     Mouse {player.Sensitivity:0.000}     Aim {player.ZoomSensitivity*100:0}%     Motion {player.Shake*100:0}%",1.65f);
        if(input.Tap(Button.ToggleCrouch)) duckToggle=!duckToggle;
        if(input.Tap(Button.Crouch|Button.Sprint|Button.Jump)) duckToggle=false;
        bool sprint=input.IsDown(Button.Sprint),duck=input.IsDown(Button.Crouch);
        return new Keys(x,z,input.LookX,input.LookY,sprint,duck||duckToggle,input.Tap(Button.Jump),
            false,
            input.Tap(Button.Draw) || !player.OriginKit && input.Tap(Button.Issued) && ActiveSling?.Loaded!=true,
            !fireLatch && (input.Tap(Button.Fire) || player.Automatic && input.IsDown(Button.Fire)),
            input.IsDown(Button.Aim),input.Tap(Button.Reload),input.IsDown(Button.Jump),input.IsDown(Button.Dash),
            input.IsDown(Button.Walk) && !input.IsDown(Button.Use),
            control?.Mounted==true || control?.Roster.Armed==true?0:input.Wheel,
            !player.OriginKit?0:input.Tap(Button.Issued)?1:input.Tap(Button.Recovered)?2:input.Tap(Button.Strike)?3:0);
    }

    public void Dispose()
    {
        if(disposed) return;
        disposed=true;
        try { Leave("exit"); } finally { owned.Dispose(); }
    }
}
