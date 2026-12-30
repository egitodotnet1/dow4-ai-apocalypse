using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Demeisen.F30.Rig;
using Demeisen.F30.Interior;
using N=System.Numerics;
using U=UnityEngine.Object;
using static Princeps.Sunreach.Metric;
using Pose=Demeisen.F30.Rig.Pose;

namespace Princeps.Sunreach;

internal sealed class Carrier:IDisposable
{
    readonly int layer;
    readonly Task<Front> loader;
    internal Front Front {get;private set;}
    internal BoardingParty Formations {get;private set;}
    internal Princeps.Transit.Airfield Apron {get;private set;}
    internal LandingCraft Flight {get;private set;}
    internal Copper Materials=>finish;
    readonly List<Street> streets=new();
    readonly Renderer[][] shell=new Renderer[3][];
    readonly int[] totals=new int[3];
    Transform body,room;
    Transform[] bones;
    Plating skins;
    Pose[] applied;
    StreetFile file;
    Copper finish;
    Lighting lamps;
    Attendant attendant;
    bool disposed;
    int level=-1;
    public District City {get;private set;}
    public Acolyte Priest {get;private set;}
    public StationReport Crew {get;private set;}
    internal Transform Model=>body;
    internal Transform BoreMount=>bones[12];
    public bool Ready {get;private set;}
    public bool Present=>Ready&&body&&body.gameObject.activeInHierarchy&&Crew.State!="preparing"&&Crew.State!="released";
    public int Band=>level;

    // Hold short render-transition timings in memory until the match closes.
    internal readonly record struct ChangeSample(int Frame,int From,int To,int Age,int Faces,
        double Shell,double District,double Lamps,double Priest);
    internal readonly ChangeSample[] DetailCost=new ChangeSample[80];
    internal int Samples {get;private set;}
    int recent=10;
    public int Changes {get;private set;}
    public int Triangles {get;private set;}
    public int ActiveLights=>lamps?.Visible??0;
    public float PeakError {get;private set;}
    public double SlowStage {get;private set;}
    public float Range {get;private set;}
    public string Phase {get;private set;}="district";
    public int Done=0;
    public int Batches;
    public N.Vector3 Center=>City.Frame.Project(new N.Vector3(0,79,0)*Parade.Scale);

    Princeps.Transit.FerryPaint paintBook;
    LandingCraft.Extra cabinKit;
    public Carrier(int worldLayer)
    {
        layer=worldLayer;
        bool walkable=true;
        loader=Task.Run(()=>
        {
            var city=new District();
            var field=new Princeps.Transit.Airfield(city);
            paintBook=Princeps.Transit.FerryPaint.TryOpen(KitFile.Open,field.Art,field.Panels,out _);
            if(walkable)cabinKit=LandingCraft.Extra.Read(field,KitFile.Open);
            return new Front(city,field){AirPoses=new DescentBook(KitFile.Open),Drops=true};
        });
    }

    internal string FinishReport=>$"sheets={finish.Loaded} bytes={finish.TextureBytes} packed={finish.Loaded==Copper.Leaves} valkyrie={Flight?.PaintBook?.Uploaded??0} fallback={Flight?.PaintBook?.Fallbacks??8} pending={Flight?.PaintBook?.Pending??0} cpuBytes={Flight?.PaintBook?.Bytes??0} {Flight?.Readout}";

    public bool Stage()
    {
        if(disposed)throw new ObjectDisposedException(nameof(Carrier));
        if(Ready)return true;
        if(!loader.IsCompleted)return false;
        var watch=Stopwatch.StartNew();
        try
        {
            do
            {
                if(City==null)
                {
                    Front=loader.GetAwaiter().GetResult();
                    City=Front.City;Apron=Front.Apron;
                    finish=new Copper();
                    finish.Open();
                    Phase="enamel";
                    Batches=Copper.Leaves;
                }
                else if(!finish.Coated)
                {
                    if(finish.Waiting)return false;
                    finish.Coat();
                    Done=finish.Loaded;
                    if(finish.Coated)Batches=Done;
                }
                else if(skins==null)
                {
                    skins=new Plating(City.Body,new Bounds(new Vector3(0,60,0),new Vector3(200,180,230)),finish);
                    Done=0;
                    Phase="hull";
                    Batches=skins.StageCount;
                }
                else if(!skins.Ready)
                {
                    if(skins.Waiting)return false;
                    skins.Stage();
                    Done=skins.WorkDone;
                }
                else if(!body)
                {
                    Phase="rig";
                    Assemble();
                    file=District.Streets();
                    Phase="atlas";Done=0;Batches=4;
                }
                else if(file.Sheets<4){file.SkipLegacySheet();Done=file.Sheets;}
                else if(lamps==null)
                {
                    finish.Finish(file);
                    lamps=new Lighting(bones[6],file.Lights);
                    Phase="city";Done=0;Batches=file.Length;
                }
                else if(!file.Ready)
                {
                    streets.Add(new Street(bones[6],file.Next(),finish));
                    Done=file.Loaded;
                }
                else if(Flight==null)
                {
                    Flight=new LandingCraft(Apron.Art,Apron.Panels,Apron.Transport,layer,finish[0],cabinKit){PaintBook=paintBook};
                    cabinKit=null;
                    paintBook=null;
                    Phase="airframe";Done=0;Batches=Flight.Batches;
                }
                else if(Flight.Done<Flight.Batches){Flight.Stage();Done=Flight.Done;}
                else if(Formations==null)
                {
                    Formations=new BoardingParty(Front,layer);
                    Phase="sections";Done=0;Batches=Formations.Batches;
                }
                else if(Formations.Done<Formations.Batches){Formations.Stage();Done=Formations.Done;}
                else
                {
                    file.Dispose();file=null;
                    Flight.Operator?.Prepare(Front.Models.Cadian,Formations.PilotCoat);
                    body.gameObject.SetActive(true);
                    attendant=new Attendant(body,room,Machine.Palette);
                    Priest=new Acolyte(attendant.Watch);
                    Crew=attendant.Present(0,AisleDetail.Normal,true);
                    Ready=true;
                    Phase="patrol";
                    return true;
                }
            }while(watch.Elapsed.TotalMilliseconds<4.5);
            return false;
        }
        finally {SlowStage=Math.Max(SlowStage,watch.Elapsed.TotalMilliseconds);}
    }

    void Assemble()
    {
        var rig=City.Route.Rig;
        body=Item(null,Payload.Identity);
        body.gameObject.SetActive(false);
        body.gameObject.layer=layer;
        body.localScale=Vector3.one*Parade.Scale;
        bones=new Transform[rig.Joints];
        var list=new Il2CppReferenceArray<Transform>(rig.Joints);
        for(int i=0;i<rig.Joints;i++)
        {
            var parent=i==0?body:bones[rig.Parent(i)];
            list[i]=bones[i]=Item(parent,"AIA_"+i);
        }
        applied=new Pose[rig.Joints];
        Apply(true);
        for(int k=0;k<3;k++)shell[k]=skins.Mount(k,body,bones,list,out totals[k]);
        // The skin palette stays completely intact. Only this second, co-located
        // workman's mount cancels scale, so his stride and body retain real metres.
        var human=Item(bones[6],"Procession metric mount");
        var upper=Item(human,"AIA_6");
        room=Item(upper,"AIA_251");
        room.localScale=Vector3.one/Parade.Scale;
        Place(room,City.Route.Local[251]);
        if(MathF.Abs(room.lossyScale.y-1)>.0002f)throw new InvalidDataException("Human scale");
        Match();
    }

    void Apply(bool all=false)
    {
        var march=City.Route;
        body.SetPositionAndRotation(Point(march.Root.Position),Spin(march.Root.Rotation));
        for(int i=0;i<bones.Length;i++)
        {
            var p=march.Local[i];
            if(!all&&p.Position==applied[i].Position&&p.Rotation==applied[i].Rotation)continue;
            bones[i].SetLocalPositionAndRotation(Point(p.Position),Spin(p.Rotation));
            applied[i]=p;
        }
    }

    void Match()
    {
        var origin=room.position;
        var meter=Point(City.Frame.Project(Acolyte.Origin));
        var error=Mathf.Max(Vector3.Distance(origin,meter),Vector3.Distance(origin,bones[251].position));
        if(!float.IsFinite(error)||error>.003f)throw new InvalidDataException("Crew diverged by "+error);
        PeakError=Math.Max(PeakError,error);
    }

    int Detail(bool firstPerson)
    {
        if(firstPerson || Range<(level==0?121:96))return 0;
        if(Range<(level==1?301:257))return 1;
        return 2;
    }

    internal void BeginMarch(float dt)
    {
        if(!Ready||!body||!body.gameObject.activeInHierarchy)throw new InvalidOperationException("Lost F30");
        if(dt>0)City.Update(dt);
    }

    internal void FinishMarch(float dt,N.Vector3? walker)
    {
        if(dt>0)
        {
            Priest.Advance(Math.Min(dt,.125f),walker??N.Vector3.Zero,.18f);
            Apply();
        }
        Match();
    }

    // Use the final controlled eye, never Camera.main from the previous RTS frame.
    internal void PresentAt(N.Vector3 eye,float dt,bool aboard)
    {
        Range=N.Vector3.Distance(eye,Center);
        int band=Detail(aboard);
        int prior=level;
        if(band!=level)recent=0;
        bool meter=recent<10&&Samples<DetailCost.Length;
        long start=meter?Stopwatch.GetTimestamp():0;
        if(band!=level)
        {
            if(level>=0)foreach(var part in shell[level])part.enabled=false;
            foreach(var part in shell[band])part.enabled=true;
            level=band;
            Changes++;
        }
        long switched=meter?Stopwatch.GetTimestamp():0;
        var local=Point(City.Frame.Recover(eye)/Parade.Scale);
        int total=totals[level];
        foreach(var piece in streets)total+=piece.Draw(local,level,City.Water,City.Clock);
        Triangles=total;
        long streetsDone=meter?Stopwatch.GetTimestamp():0;
        lamps.Tick(local,aboard||Range<65,City.Clock);
        long lit=meter?Stopwatch.GetTimestamp():0;
        Crew=attendant.Present(dt,(AisleDetail)band,true);
        if(meter)
        {
            long end=Stopwatch.GetTimestamp();
            double u=1000.0/Stopwatch.Frequency;
            DetailCost[Samples++]=new(Time.frameCount,prior,level,recent++,total,
                (switched-start)*u,(streetsDone-switched)*u,(lit-streetsDone)*u,(end-lit)*u);
        }
        if(Crew.State=="released")throw new InvalidDataException("Crew released during patrol");
    }

    internal Vector3 Socket(int slot)=>bones[slot].position;

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        try {attendant?.Dispose();}
        finally
        {
            if(body)body.gameObject.SetActive(false);
            if(file!=null)file.Dispose();
            Formations?.Dispose();
            Flight?.Dispose();
            lamps?.Dispose();
            foreach(var piece in streets)piece.Dispose();
            streets.Clear();
            if(body)U.Destroy(body.gameObject);
            skins?.Dispose();
            finish?.Dispose();
            Ready=false;
        }
    }
}
