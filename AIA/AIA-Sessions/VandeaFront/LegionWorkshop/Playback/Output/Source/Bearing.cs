// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Collections.Generic;
using System.Numerics;
namespace Demeisen.Chaos;

// The original actor and all weapons still use the game transform. Correct only
// the visible skin, after the attack mask, travel and any track drive have run.
internal sealed partial class Bearing {
    readonly record struct Pin(int Bone,Vector4 Point,bool Last);
    readonly record struct Segment(int Bone,Pin[] Points);
    static class Table {internal static readonly Dictionary<string,Bearing> Rules=Load();}
    readonly int[] bones;
    readonly Segment[] segments;
    readonly int joints;
    readonly float clearance;
    readonly string key;
    readonly bool appendage;
    Bearing(string name,float y,string bin){
        key=name;clearance=y;
        using var file=new MemoryStream(Convert.FromBase64String(bin),false);
        using var r=new BinaryReader(file);
        joints=r.ReadUInt16();
        bones=new int[r.ReadUInt16()];
        segments=new Segment[r.ReadUInt16()];
        if(joints<1||joints>512||bones.Length<1||bones.Length>joints||segments.Length<1||segments.Length>24)
            throw new InvalidDataException("bearing size");
        int prev=-1;
        for(int i=0;i<bones.Length;i++){
            int j=r.ReadUInt16();
            if(j>=joints||j<=prev)throw new InvalidDataException("bearing order");
            bones[i]=prev=j;
        }
        if(bones[0]!=0)throw new InvalidDataException("bearing root");
        for(int i=0;i<segments.Length;i++){
            int j=r.ReadUInt16(),count=r.ReadUInt16();
            if(Array.BinarySearch(bones,j)<0||count<1||count>1536)throw new InvalidDataException("bearing node");
            var group=new List<Pin>(count);
            for(int k=0;k<count;k++){
                int n=r.ReadByte();
                if(n<1||n>4)throw new InvalidDataException("support");
                float sum=0;
                for(int t=0;t<n;t++){
                    int b=r.ReadUInt16();
                    var v=new Vector4(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                    if(Array.BinarySearch(bones,b)<0||!(v.W>0&&v.W<=1.001f&&v.LengthSquared()<16400))
                        throw new InvalidDataException("influence");
                    group.Add(new Pin(b,v,t+1==n));
                    sum+=v.W;
                }
                if(!(MathF.Abs(sum-1)<.006f))throw new InvalidDataException("total");
            }
            segments[i]=new Segment(j,group.ToArray());
        }
        if(file.Position!=file.Length)throw new InvalidDataException("bearing tail");
        appendage=segments[0].Bone!=0;
    }
    internal static void Cover(Recipe d,out Vector3 low,out Vector3 high){
        low=d.Min;high=d.Max;
        // Include the vertical reach after a bank. Keep gameplay footprint,
        // support radius, camera and motion scaling on the original model.
        if(d.Key=="lw_fulgrim"){
            low.Y=MathF.Min(low.Y,-7);
        }else if(d.Key=="lw_crowned"){
            low=Vector3.Min(low,new(-16.8f,-1.0f,-12.7f));
            high=Vector3.Max(high,new(12.70f,19.94f,16.1f));
        }else if(d.Key=="angron"){
            low=Vector3.Min(low,new(-21.15f,-1.0f,-19.65f));
            high=Vector3.Max(high,new(20.95f,34.3f,24.5f));
        }else if(d.Key=="drake"){
            low=Vector3.Min(low,new(-10.42f,0,-9.35f));
            high=Vector3.Max(high,new(11.12f,18.74f,12.81f));
        }else if(d.Key=="tzherald"){
            low=Vector3.Min(low,new(-2.91f,0,-3.67f));
            high=Vector3.Max(high,new(3.48f,9.07f,6.22f));
        }
    }
    internal static Bearing Get(Recipe d){
        if(d==null||!Table.Rules.TryGetValue(d.Key,out var rule))return null;
        if(d.Bones!=rule.joints)throw new InvalidDataException("bearing size changed");
        return rule;
    }
    static float Low(ReadOnlySpan<Vector4> basis,ReadOnlySpan<Pin> pins){
        float lowest=float.MaxValue,value=0;
        foreach(ref readonly var pin in pins){
            value+=Vector4.Dot(basis[pin.Bone],pin.Point);
            if(pin.Last){
                lowest=MathF.Min(lowest,value);
                value=0;
            }
        }
        return lowest;
    }
    internal void Apply(Pose[] p,int[] parent,Lash tether=null,float dt=0){
        if(!appendage)Ground(p,parent);
        if(appendage||segments.Length>1)Articulate(p,parent,tether,dt);
    }
    void Ground(Pose[] p,int[] parent){
        Span<Vector4> row=stackalloc Vector4[joints];
        foreach(int i in bones){
            var b=parent[i]<0?new Vector4(0,1,0,0):row[parent[i]];
            var y=new Vector3(b.X,b.Y,b.Z);
            ref readonly var l=ref p[i];
            row[i]=new Vector4(Vector3.Transform(y,Quaternion.Conjugate(l.Q))*l.S,b.W+Vector3.Dot(y,l.P));
        }
        float lift=clearance-Low(row,segments[0].Points);
        // Existing leaps, flight and the suspension of rolling stock keep their
        // original clearance. A tread is allowed to roll over small raised lugs.
        if(!(lift>0&&lift<5))return;
        for(int i=0;i<p.Length;i++){
            if(parent[i]>=0)continue;
            ref Pose root=ref p[i];
            root=new Pose(root.P+Vector3.UnitY*lift,root.Q,root.S);
            if(key!="rider")break;
        }
    }
    static void Locate(int i,ReadOnlySpan<Pose> p,ReadOnlySpan<int> parent,Span<Matrix4x4> world,Span<Quaternion> q){
        var v=p[i];
        var t=Matrix4x4.CreateFromQuaternion(v.Q);
        if(v.S!=Vector3.One)t=Matrix4x4.CreateScale(v.S)*t;
        t.Translation=v.P;
        world[i]=i==0?t:t*world[parent[i]];
        q[i]=i==0?v.Q:q[parent[i]]*v.Q;
    }
    static Vector3 Point(ReadOnlySpan<Matrix4x4> world,ReadOnlySpan<Pin> shape){
        Vector3 bottom=new(0,1e4f,0),v=default;
        foreach(ref readonly var pin in shape){
            Vector4 a=Vector4.Transform(pin.Point,world[pin.Bone]);
            v+=new Vector3(a.X,a.Y,a.Z);
            if(!pin.Last)continue;
            if(v.Y<bottom.Y)bottom=v;
            v=default;
        }
        return bottom;
    }
    static void Tilt(int bone,Quaternion up,Quaternion correction,Pose[] p){
        ref Pose pose=ref p[bone];
        var delta=Quaternion.Conjugate(up)*correction*up;
        pose=new Pose(pose.P,Quaternion.Normalize(delta*pose.Q),pose.S);
    }
    // Resolve contact over several links. A vertical link has no unique
    // shortest way round its own pivot. Spreading the correction along
    // the hanging arc avoids the half-turn when it crosses that pivot.
    void Drape(Pose[] p,int[] parent,Span<Matrix4x4> world,Span<Quaternion> axes){
        const int root=54,tip=64;
        const float target=.033f;
        Span<Vector3> jacobian=stackalloc Vector3[tip-root+1];
        for(int pass=0;pass<6;pass++){
            bool done=true;
            for(int h=0;h<=tip-root;h++){
                Vector3 c=Point(world,segments[h].Points);
                float rise=target-c.Y;
                if(rise<=.0008f)continue;
                done=false;
                float norm=.0004f;
                for(int i=0;i<=h;i++){
                    Vector3 r=c-world[root+i].Translation;
                    Vector3 v=new(-r.Z,0,r.X);
                    float k=1f/(1f+.165f*(h-i)*(h-i));
                    jacobian[i]=k*v;
                    norm+=k*v.LengthSquared();
                }
                float step=rise/norm;
                for(int i=0;i<=h;i++){
                    Vector3 v=jacobian[i];float length=v.Length();
                    if(length<1e-6f)continue;
                    float angle=MathF.Min(length*step,.34f);
                    Tilt(root+i,axes[parent[root+i]],Quaternion.CreateFromAxisAngle(v/length,angle),p);
                }
                for(int i=root;i<=tip;i++)Locate(i,p,parent,world,axes);
            }
            if(done)break;
        }
    }
    void Articulate(Pose[] p,int[] parent,Lash tether,float dt){
        Span<Matrix4x4> world=stackalloc Matrix4x4[joints];
        Span<Quaternion> axes=stackalloc Quaternion[joints];
        foreach(int i in bones)Locate(i,p,parent,world,axes);
        bool crowned=key=="lw_crowned";
        
        // The whip bends link by link from the grip. The lance and tail
        // pivot at their parent, retaining all authored lengths and roll.
        for(int h=crowned?11:(appendage?0:1);h<segments.Length;h++){
            ref readonly var segment=ref segments[h];int j=segment.Bone;
            int swivel=j;
            for(int iter=0;iter<(crowned||key=="noise"?10:5);iter++){
                var b=Point(world,segment.Points);
                float goal=(key.StartsWith("prince",StringComparison.Ordinal)?.029f:crowned?.014f:key=="noise"?.009f:clearance);
                if(b.Y>=goal-.0008f)break;
                var hub=world[swivel].Translation;
                var r=b-hub;
                float arm=r.Length();
                if(!(arm>.006f))break;
                var normal=new Vector3(-r.Z,0,r.X);
                if(normal.LengthSquared()<.0000001f)normal=new Vector3(-1,0,0);
                float a=MathF.Asin(Math.Clamp((goal-hub.Y)/arm,-1,1))-MathF.Asin(Math.Clamp(r.Y/arm,-1,1));
                if(!(a>.00001f))break;
                var correction=Quaternion.CreateFromAxisAngle(Vector3.Normalize(normal),MathF.Min(a*1.035f,.33f));
                if(key=="obliterator"&&(swivel==11||swivel==12)){
                    // Shoulder, elbow and weapon share the same parent. The
                    // opposite fist stays steady as this one leaves the ground.
                    var delta=Quaternion.Conjugate(axes[1])*correction*axes[1];
                    for(int j2=swivel+2;j2<=swivel+4;j2+=2){
                        ref var o=ref p[j2];
                        var center=p[swivel].P;
                        o=new Pose(center+Vector3.Transform(o.P-center,delta),Quaternion.Normalize(delta*o.Q),o.S);
                    }
                }
                else if((key=="obliterator"&&swivel==5)||key=="scorpion"){
                    // These donors flatten articulated pieces to siblings. Move
                    // the upper body or paired claw together with its mounts.
                    var delta=Quaternion.Conjugate(axes[1])*correction*axes[1];
                    bool torso=key=="obliterator";
                    int past=torso?19:swivel+8;
                    for(int child=torso?2:swivel+2;child<past;child++){
                        if(torso){if(child>=5&&child<=10)continue;}
                        else if(child!=swivel+2&&child!=swivel+5&&child!=swivel+7)continue;
                        ref var o=ref p[child];
                        var center=p[swivel].P;
                        o=new Pose(center+Vector3.Transform(o.P-center,delta),Quaternion.Normalize(delta*o.Q),o.S);
                    }
                }
                Tilt(swivel,axes[parent[swivel]],correction,p);
                foreach(int i in bones)if(i>=swivel||(swivel==5&&key=="obliterator"))Locate(i,p,parent,world,axes);
            }
        }
        if(crowned){
            Drape(p,parent,world,axes);
            if(tether!=null){
                tether.Trail(p,parent,dt,Train(world),world,axes);
                Drape(p,parent,world,axes);
                tether.EndStep(axes);
            }
        }
    }
}
