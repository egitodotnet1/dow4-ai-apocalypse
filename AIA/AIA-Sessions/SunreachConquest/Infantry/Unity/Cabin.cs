using System;
using System.Collections.Generic;
using UnityEngine;
using Princeps.Field;
using Keys=Princeps.Field.Input;
using Q=System.Numerics.Quaternion;
using V=System.Numerics.Vector3;

namespace Princeps.Ground;

internal sealed partial class Session
{
    readonly Bay passage=new();
    readonly Dictionary<Puppet,Puppet> mates=new();
    GameObject interiorRoot;
    Puppet fellow;
    Runner walker,guard;
    int carrierKey=-1,otherPassenger=-1;
    float inspectBay;

    void WalkHold(Keys keys,float dt)
    {
        if(walker==null || carrierKey!=control.CarrierId)
        {
            HideHold();
            carrierKey=control.CarrierId;
            walker=NewPerson(Bay.Entry,0,false);
            guard=NewPerson(V.Zero,112,true);
            inspectBay=0;
            Record.Event("holdEntry",$"carrier={carrierKey} squad={control.Id} member={control.SoldierId} at={walker.Foot}");
        }
        Runner NewPerson(V at,float direction,bool full)
        {
            var person=new Runner(passage,at,direction);
            person.Fit(FrameClass.Human);
            person.Arm(player.Gun);
            person.InheritView(player);
            person.SafeStow(full);
            return person;
        }
        walker.InheritView(player);
        walker.Advance(dt,Bay.Interior(keys));
        otherPassenger=control.Fellow;
        if(otherPassenger>=0)
        {
            var delta=walker.Foot-Bay.ForwardPost;
            float yaw=Math.Clamp(MathF.Atan2(delta.X,delta.Z)/Runner.Rad,68,159);
            float tilt=walker.Crouch*-.27f;
            var face=new Keys(Yaw:Math.Clamp(yaw-guard.Heading,-92*dt,92*dt)/guard.LookGain,
                              Pitch:Math.Clamp(tilt/Runner.Rad-guard.Pitch,-39*dt,39*dt)/guard.LookGain);
            guard.Advance(dt,face);
        }

        var t=control.VehicleTurn;
        var q=new Q(t.x,t.y,t.z,t.w);
        var lens=Bay.Aboard(walker.View,control.CarrierOrigin.N(),q);
        player.DeckView(lens);
        if(Record.Inspect && Time.unscaledTime>=inspectBay)
        {
            inspectBay=Time.unscaledTime+.102f;
            var inverse=Quaternion.Inverse(t)*(lens.Position.U()-control.CarrierOrigin)-Bay.Deck.U();
            float error=Vector3.Distance(inverse,walker.View.Position.U());
            Record.Event("holdPose",FormattableString.Invariant(
                $"carrier={carrierKey} member={control.SoldierId} fellow={otherPassenger} hull={control.CarrierOrigin.N()} course={t.eulerAngles.y:0.0} local={walker.Foot} eye={walker.View.Position} drift={error:0.000000} trip={walker.Odometer:0.000} heading={walker.Heading:0.0} tilt={walker.Pitch:0.0} shoulder={walker.View.Shoulder} requested={walker.Shoulder} duck={walker.Crouch:0.00} shots={walker.Shots}"));
        }
    }
    // Called only at the end of a private game framebuffer capture.
    void CabinFrame(string key)
    {
        var course=control.VehicleTurn;
        var foot=control.CarrierOrigin+course*(walker.Foot.U()+Bay.Deck.U());
        Record.Event("cabinFrame",FormattableString.Invariant(
            $"key={key} frame={Time.frameCount} carrier={carrierKey} member={control.SoldierId} other={otherPassenger} hull={control.CarrierOrigin.N()} turn={course.eulerAngles.y:0.00} world={foot.N()} local={walker.Foot} deck={Bay.Deck} crew={Bay.ForwardPost} step={walker.Odometer:0.000} heading={walker.Heading:0.0} tilt={walker.Pitch:0.0} low={walker.Crouch:0.00} shoulder={walker.View.Shoulder} speed={control.Gauges.MetresPerSecond:0.000}"));
    }

    int prepared;
    bool waiting;
    Furniture part;
    BayPaint coating;
    double total,slow;
    int slices;

    void ChangeStation(bool action)
    {
        if(!control.Passenger || !control.ProtectedSight || !Bay.HasRoom(control.Fit.Unit))waiting=false;
        if(!control.Mounted || !action && !waiting)return;
        if(control.Passenger && control.ProtectedSight && Bay.HasRoom(control.Fit.Unit) && prepared<6)
        {
            if(action && waiting)
            {
                waiting=false;
                control.Tell("Periscope",.6f);
                return;
            }
            if(!waiting)control.Tell("Opening troop compartment     X  Cancel",3);
            waiting=true;
            return;
        }
        waiting=false;
        control.SwitchSeat();
    }

    void PrepareHold()
    {
        if(prepared>=6)return;
        int layer=owned.Foreground(actor.Layer);
        if(!interiorRoot)
        {
            interiorRoot=owned.Make("Chimera troop compartment",layer);
            interiorRoot.SetActive(false);
        }
        long start=System.Diagnostics.Stopwatch.GetTimestamp();
        bool built=false;
        if(part==null)
        {
            part=Furniture.Hold(prepared);
            coating=new BayPaint(part,false);
        }
        else if(!coating.Finished)
        {
            // End each slice after a modest texel budget or 1.6 milliseconds,
            // whichever arrives first. Upload the completed sheet next frame.
            for(int n=0;n<10 && !coating.Advance(3400);n++)
                if((System.Diagnostics.Stopwatch.GetTimestamp()-start)*10000>System.Diagnostics.Stopwatch.Frequency*16)break;
        }
        else
        {
            var node=Puppet.Sight(owned,layer,interiorRoot.transform,part,"compartment "+prepared,coating);
            node.GetComponent<MeshRenderer>().shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            built=true;
            part=null;
            coating=null;
        }
        double ms=1000.0*(System.Diagnostics.Stopwatch.GetTimestamp()-start)/System.Diagnostics.Stopwatch.Frequency;
        total+=ms;slices++;
        slow=Math.Max(slow,ms);
        if(!built)return;
        if(Record.Inspect)Record.Event("holdBuild",FormattableString.Invariant(
            $"piece={prepared} ms={slow:0.00} total={total:0.00} slices={slices} upload={ms:0.00}"));
        prepared++;
        slow=total=0;slices=0;
    }

    void ShowHold()
    {
        if(prepared!=6)throw new InvalidOperationException("No cabin ready");
        var turn=control.VehicleTurn;
        var pivot=control.CarrierOrigin+turn*Bay.Deck.U();
        interiorRoot.transform.SetPositionAndRotation(pivot,turn);
        if(!interiorRoot.activeSelf)interiorRoot.SetActive(true);
        if(control.Suited)
        {
            actor.Show(walker,false,pivot+turn*walker.Foot.U(),turn*walker.Facing.U(),interior:true);
            if(otherPassenger>=0)
            {
                if(!mates.TryGetValue(actor,out var mate))
                {
                    mate=new Puppet(owned,folder,actor.Layer,wearer:actor,equipment:actor);
                    mates.Add(actor,mate);
                }
                if(fellow!=null && fellow!=mate)fellow.Root.SetActive(false);
                fellow=mate;
                float speed=Math.Clamp(control.Gauges.MetresPerSecond/5.5f,0,1);
                float roll=speed*(.73f*MathF.Sin(guard.Age*5.73f)+.27f*MathF.Sin(guard.Age*19.2f));
                fellow.Show(guard,false,pivot+turn*Bay.ForwardPost.U(),turn*Bay.SentryFacing.U(),sway:roll,
                    interior:true,whole:true);
                return;
            }
        }
        else if(actor.Root.activeSelf)actor.Root.SetActive(false);
        if(fellow!=null && fellow.Root.activeSelf)fellow.Root.SetActive(false);
    }

    void HideHold()
    {
        if(walker!=null)
            Record.Event("holdExit",$"carrier={carrierKey} local={walker.Foot} trip={walker.Odometer:0.00}");
        if(interiorRoot && interiorRoot.activeSelf)interiorRoot.SetActive(false);
        if(fellow!=null && fellow.Root.activeSelf)fellow.Root.SetActive(false);
        walker=guard=null;
        fellow=null;
        carrierKey=otherPassenger=-1;
    }
}
