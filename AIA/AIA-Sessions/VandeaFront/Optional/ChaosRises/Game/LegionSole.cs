// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.Numerics;
using System.IO;
using System.Runtime.CompilerServices;

namespace Demeisen.Chaos;

// Local visual contact only. Evaluate the same skinned witnesses after all pose
// blends. Preserve the moving feet and body sway between real support frames.
// Boots and lower leg armour share support. Flexible hems and the left
// cleaver yield on their own controls, without translating either foot.
internal sealed partial class LegionSole {
    readonly struct Pin {
        internal readonly Vector4 At;
        internal readonly int Joint,Last;
        internal Pin(BinaryReader b,int count,int last){
            Joint=b.ReadByte();
            At=new Vector4(b.ReadSingle(),b.ReadSingle(),b.ReadSingle(),b.ReadSingle());
            if(Joint>=count||!(At.W>0&&At.W<=1.001f&&At.LengthSquared()<4096))
                throw new InvalidDataException("Sole vertex");
            Last=last;
        }
    }
    sealed partial class Set {
        readonly Pin[] rigid,blend;
        internal Set(BinaryReader stream,int count){
            int n=stream.ReadUInt16();
            if(n<3||n>1024)throw new InvalidDataException("Sole size");
            var one=new List<Pin>(n);
            var few=new List<Pin>();
            for(int i=0;i<n;i++){
                int k=stream.ReadByte();
                if(k<1||k>4)throw new InvalidDataException("Sole group");
                float total=0;
                var app=k==1?one:few;
                for(int j=0;j<k;j++){
                    var v=new Pin(stream,count,k-1-j);
                    app.Add(v);total+=v.At.W;
                }
                if(Math.Abs(1-total)>.0002f)throw new InvalidDataException("Sole weights");
            }
            rigid=one.ToArray();blend=few.ToArray();
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal float Low(ReadOnlySpan<Vector4> height){
            float y=100;
            foreach(ref readonly var p in rigid.AsSpan())
                y=MathF.Min(y,Vector4.Dot(p.At,height[p.Joint]));
            float sum=0;
            foreach(ref readonly var p in blend.AsSpan()){
                sum+=Vector4.Dot(p.At,height[p.Joint]);
                if(p.Last==0){y=MathF.Min(y,sum);sum=0;}
            }
            return y;
        }
    }
    readonly int count;
    readonly Set boots,rear,front;
    readonly byte edge;
    readonly float flight;
    LegionSole(string b64){
        using var f=new MemoryStream(Convert.FromBase64String(b64),false);
        using var b=new BinaryReader(f);
        count=b.ReadUInt16();
        if(count<20||count>72)throw new InvalidDataException("Sole rig");
        boots=new Set(b,count);
        edge=b.ReadByte();
        if(edge!=0){
            if(count!=(edge switch {1=>71,2=>47,3=>56,4=>22,_=>0}))throw new InvalidDataException("Panel joints");
            rear=new Set(b,count);
            if(edge==1)front=new Set(b,count);
        }
        if(f.Position!=f.Length)throw new InvalidDataException("Foot extent");
        // Heavy chassis maintain a planted gait. Faster infantry have a
        // short airborne interval between heels at full stride.
        flight=count<=23?.016f:count==39?.043f:.078f;
    }
    static class Index {internal static readonly Dictionary<string,LegionSole> Keys=Build();}
    internal static LegionSole Get(Recipe d) {
        if(d?.Key==null||!d.Key.StartsWith("cr_",StringComparison.Ordinal))return null;
        if(!Index.Keys.TryGetValue(d.Key,out var sole)||sole.count!=d.Bones)
            throw new InvalidDataException("Mismatched Legion foot");
        return sole;
    }
    static void Shift(Pose[] pose,int j,Vector3 delta){
        ref var p=ref pose[j];
        p=new Pose(p.P+delta,p.Q,p.S);
    }
    // In this rig every cloth control has the hip as its direct parent.
    // Keep the buckle anchored, bend the two moving hems apart along the
    // actor's own forward axis. Move only the five named controls per strip.
    static void Strip(Pose[] pose,int index,Vector3 up,Vector3 outwards,float offset){
        Shift(pose,index+1,.05f*offset*up);
        Shift(pose,index+2,offset*(.30f*up+.18f*outwards));
        Shift(pose,index+3,offset*(.82f*up+.64f*outwards));
        Shift(pose,index+4,offset*(up+1.05f*outwards));
    }
    static float Tuck(float baseY){
        float depth=.019f-baseY;
        if(depth<=0)return 0;
        const float soft=.018f;
        if(depth<soft)depth=.5f*depth*depth/soft;
        else depth-=soft*.5f;
        return Math.Min(.48f,depth/.854f);
    }
    static void Lift(Pose[] pose,int[] parents,int index,Vector3 delta){
        // A weighted edge needs the same vertical displacement in every
        // parent space, even while the hips and knees turn independently.
        var q=Quaternion.Identity;
        for(int j=parents[index];j>=0;j=parents[j])q=pose[j].Q*q;
        Shift(pose,index,Vector3.Transform(delta,Quaternion.Conjugate(Quaternion.Normalize(q))));
    }
    void Drape(Pose[] pose,int[] parents,float level){
        float soft=edge==4?.062f:.035f;
        float amount=.009f+soft*.5f-level;
        if(amount<=0)return;
        amount=Math.Min(.24f,(amount<soft?.5f*amount*amount/soft:amount-soft*.5f)/.94f);
        if(edge==2){
            var offset=new Vector3(0,amount,-.21f*amount);
            for(int j=43;j<47;j++)Lift(pose,parents,j,offset);
        }else if(edge==3){
            // The two lower cape bones have their own descendants, so
            // move each chain once. The mantle and belt stay attached.
            var offset=new Vector3(0,amount,-.81f*amount);
            Lift(pose,parents,9,offset);
            Lift(pose,parents,12,offset);
        }else if(edge==4){
            // The Butcher has no gun on this side. Clear the descending
            // edge at the end of its strike. Damage is wholly native.
            Lift(pose,parents,10,new Vector3(0,amount,0));
        }
    }
    internal void Place(Pose[] pose,int[] parents,float travelling){
        Span<Vector4> h=stackalloc Vector4[count];
        for(int i=0;i<count;i++){
            ref readonly var q=ref pose[i];
            int j=parents[i];
            var ht=j<0?new Vector4(0,1,0,0):h[j];
            var up=new Vector3(ht.X,ht.Y,ht.Z);
            h[i]=new Vector4(Vector3.Transform(up,Quaternion.Conjugate(q.Q)),ht.W+Vector3.Dot(up,q.P));
        }
        float lowest=boots.Low(h);
        // Respect an unrelated state (transport, knockout pose) outside the fitted envelope.
        if(!float.IsFinite(lowest)||lowest<-.48f||lowest>.52f)return;
        float dy=Math.Clamp(lowest,.004f,.004f+travelling*flight)-lowest;
        if(Math.Abs(dy)>.00002f)Shift(pose,0,new Vector3(0,dy,0));
        if(rear==null)return;
        if(edge!=1){Drape(pose,parents,rear.Low(h)+dy);return;}
        float b=Tuck(rear.Low(h)+dy),f=Tuck(front.Low(h)+dy);
        if(b+f<=0)return;
        var q0=Quaternion.Identity;
        for(int j=6;j>=0;j=parents[j])q0=pose[j].Q*q0;
        q0=Quaternion.Conjugate(Quaternion.Normalize(q0));
        var vertical=Vector3.Transform(Vector3.UnitY,q0);
        var ahead=Vector3.Transform(Vector3.UnitZ,q0);
        if(b>0){
            Strip(pose,7,vertical,-ahead,b);Strip(pose,21,vertical,-ahead,b);Strip(pose,26,vertical,-ahead,b);
        }
        if(f>0){
            Strip(pose,12,vertical,ahead,f);Strip(pose,31,vertical,ahead,f);
        }
    }
}
