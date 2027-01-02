// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;
using N=System.Numerics.Vector3;
namespace Demeisen.F30.Interior;

// Native movement, idle and alarm poses are sampled on the visual's local transform tree.
// Preserve its bind lengths: the default movement resource is shared with a different chassis.
internal sealed class Posture
{
    sealed class Rest
    {
        internal readonly Transform Node;
        internal readonly V Local,Size;
        internal readonly Q Neutral,InBody;
        internal readonly float Swing;
        internal readonly Follow Ease;
        static System.Numerics.Quaternion AsRotation(Q v)=>new(v.x,v.y,v.z,v.w);
        internal Q First,Next;
        Q initial,previous;
        internal int Draws;
        internal float SwingRange,MaxChange,Peak;
        internal void Track()
        {
            var q=Node.localRotation;
            if(Draws==0)initial=previous=q;
            SwingRange=Math.Max(SwingRange,Q.Angle(initial,q));
            MaxChange=Math.Max(MaxChange,Q.Angle(previous,q));
            Peak=Math.Max(Peak,Q.Angle(Neutral,q));
            previous=q;
            ++Draws;
        }
        internal Rest(Transform node,Transform body,float swing)
        {
            Node=node;
            Local=node.localPosition;
            Size=node.localScale;
            Neutral=node.localRotation;
            InBody=Q.Inverse(body.rotation)*node.rotation;
            Swing=swing;
            if(swing>0)Ease=new Follow(AsRotation(Neutral),swing);
        }

        internal void Restore()
        {
            if(!Node)return;
            Node.localPosition=Local;
            Node.localScale=Size;
            Node.localRotation=Neutral;
        }

        internal void Apply(float f,double stamp)
        {
            if(!Node)throw new InvalidOperationException("Native joint lost");
            Node.localPosition=Local;
            Node.localScale=Size;
            if(Ease==null){Node.localRotation=Neutral;return;}
            var goal=System.Numerics.Quaternion.Slerp(AsRotation(First),AsRotation(Next),f);
            var pose=Ease.Step(goal,stamp);
            Node.localRotation=new Q(pose.X,pose.Y,pose.Z,pose.W);
        }
    }

    sealed class Branch
    {
        internal readonly Rest[] Parts;
        internal readonly V[] Segments;
        internal readonly N Lengths;
        internal Branch(Transform body,Dictionary<string,Rest> all,string stem,int count)
        {
            Parts=new Rest[count];
            Segments=new V[count-1];
            for(int i=0;i<count;i++)
            {
                string joint=stem+"_"+(i+1).ToString("00")+"_JNT";
                if(!all.TryGetValue(joint,out var part))
                    throw new InvalidDataException("Missing native fitting "+joint);
                Parts[i]=part;
                if(i==0)continue;
                if(!part.Node.IsChildOf(Parts[i-1].Node))
                    throw new InvalidDataException("Disconnected native fitting "+joint);
                Segments[i-1]=Relative(body,part.Node)-Relative(body,Parts[i-1].Node);
                float metres=Segments[i-1].magnitude;
                if(metres<.19f||metres>.58f)throw new InvalidDataException("Native rig scale "+joint);
            }
            Lengths=new N(Segments[0].magnitude,Segments[1].magnitude,Segments[2].magnitude);
        }
        internal void Aim(int link,Q body,N next)
        {
            var part=Parts[link];
            part.Node.rotation=body*Q.FromToRotation(Segments[link],ToUnity(next))*part.InBody;
        }
        internal void Terminal(Q body,Q offset)
        {
            var part=Parts[Parts.Length-1];
            part.Node.rotation=body*offset*part.InBody;
        }
    }

    readonly AnimationClip rest,move,alert;
    readonly float travelSpeed;
    readonly GameObject actor;
    readonly Vestment reference;
    internal void Release()
    {
        try
        {
            foreach(var joint in animated)
                Demeisen.F30.Lander.Session.NoteCrew(FormattableString.Invariant(
                    $"applied={joint.Node.name} draws={joint.Draws} fromFirst={joint.SwingRange:R} step={joint.MaxChange:R} peak={joint.Peak:R} bound={joint.Swing:R}"));
        }
        finally
        {
            try
            {
                foreach(var joint in animated)
                    Demeisen.F30.Lander.Session.NoteCrew(FormattableString.Invariant(
                        $"follow={joint.Node.name} step={joint.Ease.PeakStep:R} rate={joint.Ease.PeakSpeed:R} limited={joint.Ease.Limited}"));
            }
            finally {reference?.Dispose();}
        }
    }
    readonly Transform origin;
    readonly Rest[] keep,animated;
    readonly Branch[] supports;
    readonly Branch servo;
    readonly Transform head;
    readonly Q neutralHead;
    internal int Addressed=>animated.Length;
    internal float MaxPlantResidual {get;private set;}
    internal float LastHeadChange {get;private set;}
    internal float LastServoHeight {get;private set;}
    internal float LastNativeAngle {get;private set;}
    static V Relative(Transform root,Transform node)=>root.InverseTransformPoint(node.position);
    internal static V ToUnity(N v)=>new(v.X,v.Y,v.Z);
    static N Local(V v)=>new(v.x,v.y,v.z);

    static float TravelArc(string key)
    {
        if(!key.EndsWith("_JNT",StringComparison.Ordinal))return 0;
        if(key=="head_JNT")return 19;
        if(key=="neck_JNT")return 9;
        if(key.Length<3||(key[0]!='L'&&key[0]!='R')||key[1]!='_')return 0;
        return key.Substring(2) switch
        {
            "shoulder_JNT"=>13, "arm_JNT"=>31, "elbow_JNT"=>24,
            "hand_JNT"=>21, "handTwist_JNT"=>14, "forearmTwist_JNT"=>12,
            _=>0
        };
    }

    internal Posture(Library library,Transform root)
    {
        origin=root;
        rest=library.Idle;
        move=library.Move;
        alert=library.Alert;
        travelSpeed=library.TravelSpeed;
        actor=origin.gameObject;
        var table=new Dictionary<string,Rest>(StringComparer.Ordinal);
        var children=new List<Rest>();
        var motions=new List<Rest>();
        foreach(var node in actor.GetComponentsInChildren<Transform>(true))
        {
            if(node.Pointer==origin.Pointer)continue;
            string name=node.name;
            if(!(name.EndsWith("_JNT",StringComparison.Ordinal)||name.EndsWith("_GRP",StringComparison.Ordinal)||
                name=="ROOT"))continue;
            var bone=new Rest(node,origin,TravelArc(name));
            children.Add(bone);
            if(bone.Swing>0)motions.Add(bone);
            if(name.EndsWith("_JNT",StringComparison.Ordinal)&&!table.TryAdd(name,bone))
                throw new InvalidDataException("Repeated joint "+name);
        }
        if(motions.Count<7||!table.TryGetValue("head_JNT",out var skull))
            throw new InvalidDataException("Review native rig revision");
        head=skull.Node;
        neutralHead=skull.Neutral;
        animated=motions.ToArray();
        keep=children.ToArray();
        supports=new Branch[Stride.Count];
        for(int i=0;i<supports.Length;i++)supports[i]=new Branch(origin,table,Stride.Name(i),4);
        servo=new Branch(origin,table,"servoskull",10);
        reference=new Vestment(origin,Array.ConvertAll(animated,p=>p.Node),rest,move,alert);
    }

    void Sample(AnimationClip clip,double elapsed,bool first)
    {
        reference.Read(clip,elapsed);
        for(int j=0;j<animated.Length;j++)
        {
            var node=animated[j];
            var sample=reference.Rotation(j);
            if(first)node.First=sample;
            else node.Next=sample;
        }
    }

    void Pose(Mark m)
    {
        float walking=Math.Clamp((float)m.Speed/.92f,0f,1f);
        walking=walking*walking*(3-2*walking);
        Sample(rest,m.Elapsed,true);
        Sample(move,m.Travel/travelSpeed,false);
        float weight=Math.Clamp((float)m.Lean*1.32f,0,1);
        if(weight>.002f)
        {
            foreach(var r in animated)r.First=Q.Slerp(r.First,r.Next,walking);
            Sample(alert,m.Elapsed,false);
            walking=weight;
        }
        LastNativeAngle=0;
        foreach(var r in keep)
        {
            r.Apply(walking,m.Elapsed);
            if(r.Swing>0)LastNativeAngle=Math.Max(LastNativeAngle,Q.Angle(r.Node.localRotation,r.Neutral));
        }
        LastHeadChange=Q.Angle(head.localRotation,neutralHead);
        foreach(var joint in animated)joint.Track();
    }

    internal void Place(Course course,Stride stride,int level)
    {
        Mark m=course.Display;
        Pose(m);
        var offset=Articulation.Body(m);
        var turn=Q.AngleAxis((float)m.Yaw,V.up);
        origin.localPosition=new V(0,0,(float)m.Z)+turn*ToUnity(offset);
        origin.localRotation=turn;
        origin.localScale=V.one;
        var rot=origin.rotation;
        for(int i=0;i<Stride.Count;i++)
        {
            var limb=supports[i];
            var goal=stride.Relative(course,level,i);
            var first=Local(Relative(origin,limb.Parts[0].Node))+offset;
            var fit=Articulation.Meet(first,goal.Pivot,limb.Lengths,i);
            limb.Aim(0,rot,fit.A-first);
            limb.Aim(1,rot,fit.B-fit.A);
            limb.Aim(2,rot,fit.End-fit.B);
            limb.Terminal(rot,Q.AngleAxis(goal.Heading,V.up));
            var observed=Local(Relative(origin,limb.Parts[3].Node))+offset;
            float error=N.Distance(observed,goal.Pivot);
            if(!float.IsFinite(error)||error>.004f)throw new InvalidOperationException("Missed deck contact "+i);
            MaxPlantResidual=Math.Max(MaxPlantResidual,error);
        }
        for(int j=0;j<servo.Segments.Length;j++)servo.Aim(j,rot,Articulation.Crown(m,j));
        servo.Terminal(rot,Q.AngleAxis(Articulation.SkullYaw(m),V.up)*
                           Q.AngleAxis(Articulation.SkullPitch(m),V.right));
        LastServoHeight=Relative(origin,servo.Parts[9].Node).y+offset.Y;
        if(!(LastServoHeight>1.92f&&LastServoHeight<3.61f))throw new InvalidDataException("Check tether motion");
    }

    internal void Restore()
    {
        foreach(var r in keep)r.Restore();
    }
}
