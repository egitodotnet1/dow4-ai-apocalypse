using System;
using UnityEngine;
using Princeps.Transit;
using Princeps.Field;
using Princeps.Sunreach;
using static Princeps.Sunreach.Metric;

namespace Princeps.Ground;

// The command battery takes custody of the shot. The camera observes an
// authorized instant only. Pose selection has no write path to the weapon.
internal sealed partial class Ordnance
{
    readonly BoreMoment moment=new();
    BoreSurface housing;
    internal bool OpticsReady=>housing!=null;
    internal bool JetVisible=>housing?.Bank.Emitting==true;
    internal int OpticalTier=>housing?.VisibleTier??-1;
    internal int OpticalStarts {get;private set;}
    internal int OpticalFrames=>housing?.Frames??0;
    internal int OpticalKey=>housing?.Bank.SourceFrame??0;

    internal void AttachHousing(BoreSurface setup)
    {
        if(setup==null)return;
        try
        {
            setup.Mount(titan.BoreMount);
            housing=setup;
        }
        catch(Exception e){FailHousing(e);}
    }

    void FailHousing(Exception e)
    {
        StopHousing();
        Record.Event("sleeve","detached "+e.GetType().Name+" "+e.Message);
    }

    void StopHousing()
    {
        ClearHousing();
        housing=null;
    }

    void ClearHousing()
    {
        moment.Clear();
        housing?.Bank.Clear();
        housing?.Clear();
    }

    static RailExposurePose Lens(RailExposurePose sample,Camera camera)=>sample with
    {
        Eye=Number(camera.transform.position),
        View=Number(camera.transform.rotation),
        VerticalFov=camera.fieldOfView,
        PixelHeight=camera.pixelHeight,
        OrthoHeight=camera.orthographic?2*camera.orthographicSize:0,
        Aspect=camera.aspect
    };

    bool ReadView(bool play,out RailExposurePose pose) =>
        moment.Sample(Witness,play,Dominion?.Remaining??float.PositiveInfinity,out pose);

    void DrawHousing(Camera camera)
    {
        if(housing==null)return;
        try
        {
            bool play=camera&&titan.Present&&titan.Front.Match.Result==Outcome.Open;
            var film=housing.Bank;
            if(!ReadView(play,out var pose))
            {
                if(film.Active){film.Clear();housing.Clear();}
                return;
            }
            pose=Lens(pose,camera);
            if(!film.Tick(in pose,titan.Band==2)){housing.Clear();return;}
            housing.Show(titan.Band,film.SourceFrame,film.Strength,film.PortPixels,film.ReflectionPixels);
            if(film.SourceFrame==RailClock.Start)
            {
                OpticalStarts++;
                Record.Event("sleeve",$"n={OpticalStarts} frame={film.SourceFrame} tier={titan.Band} strength={film.Strength:f3} jet={film.Emitting} rays={film.Evaluations}");
            }
        }
        catch(Exception e){FailHousing(e);}
    }
}
