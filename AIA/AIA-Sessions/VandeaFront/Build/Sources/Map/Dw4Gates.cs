using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib;
using KingArt.BattleLib.Navigation;
using Vectrics;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;

namespace NorthVandea;

// Private adapter only. An authoritative simulation host must supply the current
// occupancy and the independent route / sight acknowledgement for each request.
// No game loop, automatic registration, screen callbacks or multiplayer entry.
public sealed partial class Dw4Gates : IDeferredPassage
{
    public delegate bool? Occupancy(GateId id,GateBox safety);
    public delegate bool Evidence(GateId id,bool blocked,long newRevision);

    private enum Stage { Clear, Adding, Closed, Removing }
    private sealed class Lane
    {
        public Stage Status;
        public long PriorRevision;
        public ColliderId Handle;
    }
    private readonly Lane[] lanes={new(),new()};
    private readonly Occupancy occupied;
    private readonly Evidence confirmed;
    private readonly IntPtr instance;
    private int tick;
    private bool initialized;
    public bool Suspended { get; private set; }

    private Dw4Gates(Battle b,Occupancy traffic,Evidence evidence)
    {
        instance=b.Pointer;
        tick=b.CurrentTick;
        occupied=traffic;
        confirmed=evidence;
    }

    private static bool SiegeMatch(Battle b)
    {
        if(!Dw4Casemates.Match(b) || b._navigationSystem==null ||
           b._battleParticipantSystem==null)return false;
        var players=b._battleParticipantSystem;
        for(int i=1;i<=4;i++)
        {
            if(!players.DoesBattleSlotHaveValidOperator((Slot)i))return false;
            for(int j=1;j<i;j++)
                if(players.IsEnemy((Slot)i,(Slot)j)!=(j==1))return false;
        }
        return true;
    }

    public static Dw4Gates ForCurrentBattle(Occupancy traffic,Evidence evidence)
    {
        var b=Battle.Instance;
        return traffic!=null && evidence!=null && SiegeMatch(b) ?
               new Dw4Gates(b,traffic,evidence) : null;
    }

    private Battle Current()
    {
        if(Suspended)return null;
        var b=Battle.Instance;
        if(!SiegeMatch(b) || b.Pointer!=instance || b.CurrentTick<tick)
        {
            Suspended=true;
            return null;
        }
        tick=b.CurrentTick;
        return b;
    }

    public bool IsOccupied(GateId id)
    {
        if(!Enum.IsDefined(id) || Current()==null)return true;
        return occupied(id,Survey.Aperture(id).Sweep)!=false;
    }

    private static Vector2D V(float x,float z)=>new Vector2D{X=x,Y=z};

    private static Il2CppStructArray<Vector2D> Vertices(GateBox r)
    {
        var q=new Il2CppStructArray<Vector2D>(4);
        q[0]=V(r.Left,r.North);q[1]=V(r.Left,r.South);
        q[2]=V(r.Right,r.South);q[3]=V(r.Right,r.North);
        return q;
    }

    private static bool CheckSamples(Battle b,GateId gate,bool blocked)
    {
        var box=Survey.Aperture(gate).Blocker;
        float x=(box.Left+box.Right)/2,z=(box.North+box.South)/2;
        for(int i=-1;i<=1;i++)
        {
            var point=gate==GateId.West?V(x,z+i*32):V(x+i*32,z);
            if(b._navigationSystem.IsLegalPosition(point,NavMeshType.Ground)==blocked)return false;
        }
        return true;
    }

    // Call once during initialization, before enabling the siege HUD or the AI.
    // Do not retry initialization after a fault. Discard the failed private battle.
    public bool BeginSeal()
    {
        if(initialized || Current()==null || lanes[0].Status!=Stage.Clear || lanes[1].Status!=Stage.Clear ||
           IsOccupied(GateId.West) || IsOccupied(GateId.South))return false;
        initialized=true;
        if(TryBlock(GateId.West) && TryBlock(GateId.South))return true;
        Suspended=true;
        return false;
    }

    public bool TryBlock(GateId id)
    {
        var b=Current();
        if(!initialized || b==null || !Enum.IsDefined(id) || IsOccupied(id))return false;
        var lane=lanes[(int)id];
        if(lane.Status!=Stage.Clear || !CheckSamples(b,id,false))return false;
        var nav=b._navigationSystem;
        var verts=Vertices(Survey.Aperture(id).Blocker);
        if(!nav.ValidateCollider(verts,out _))return false;
        lane.PriorRevision=nav.GetMeshRevision(NavMeshType.Ground);
        // The adapter never forces an UpdateMesh during an arbitrary callback.
        try
        {
            AddPassage(b,id,verts);
            lane.Status=Stage.Adding;
            return true;
        }
        catch(Exception) { Suspended=true; throw; }
    }

    public bool BlockConfirmed(GateId id)
    {
        var b=Current();
        if(b==null || !Enum.IsDefined(id))return false;
        var lane=lanes[(int)id];
        if(lane.Status!=Stage.Adding && lane.Status!=Stage.Closed)return false;
        var nav=b._navigationSystem;
        long revision=nav.GetMeshRevision(NavMeshType.Ground);
        if(revision==lane.PriorRevision ||
           !nav.TryGetShapeMeshId(lane.Handle,out _,NavMeshType.Ground) ||
           !CheckSamples(b,id,true) || !confirmed(id,true,revision))return false;
        lane.Status=Stage.Closed;
        return true;
    }

    public bool TryClear(GateId id)
    {
        var b=Current();
        if(b==null || !Enum.IsDefined(id))return false;
        var lane=lanes[(int)id];
        var nav=b._navigationSystem;
        if(lane.Status==Stage.Closed)
        {
            if(!nav.TryGetShapeMeshId(lane.Handle,out _,NavMeshType.Ground))return false;
            lane.PriorRevision=nav.GetMeshRevision(NavMeshType.Ground);
            try { RemoveOwned(b,(int)id); lane.Status=Stage.Removing; }
            catch(Exception) { Suspended=true; throw; }
        }
        if(lane.Status!=Stage.Removing)return false;
        long revision=nav.GetMeshRevision(NavMeshType.Ground);
        if(revision==lane.PriorRevision || !CheckSamples(b,id,false) ||
           !confirmed(id,false,revision))return false;
        lane.Status=Stage.Clear;
        return true;
    }
}
