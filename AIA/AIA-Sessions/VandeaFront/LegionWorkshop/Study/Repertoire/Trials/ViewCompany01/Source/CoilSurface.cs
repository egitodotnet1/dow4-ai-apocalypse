// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

internal sealed partial class HeraldFlow {
    // Rotate only the curved part nearest the floor. A counterrotation on each
    // child restores its authored frame. The actual translation and scale on
    // every link stay unchanged. Unit-speed observations use the original pads.
    struct Bend {
        public Vector3 Pivot,Vertical,Tangent,Segment;
        public float Gain;
        public Vector4 Moved,Rate;

        public void Height(float amount,ref float rise,ref float slope) {
            var (sn,cs)=MathF.SinCos(Gain*amount);
            var up=Vertical*cs+Tangent*sn;
            var du=Gain*(Tangent*cs-Vertical*sn);
            Moved=new Vector4(up,rise);
            Rate=new Vector4(du,slope);
            rise+=Vector3.Dot(up-Vertical,Segment);
            slope+=Vector3.Dot(du,Segment);
        }
    }

    void RollContact(Pose[] pose,ReadOnlySpan<Vector4> heights,float distance){
        Span<Bend> curve=stackalloc Bend[12];
        for(int i=0;i<curve.Length;i++){
            ref Bend b=ref curve[i];
            var frame=heights[joint+i];
            b.Vertical=new Vector3(frame.X,frame.Y,frame.Z);
            b.Segment=i+1<curve.Length?pose[joint+i+1].P:Vector3.Zero;
            var axis=Vector3.Cross(b.Segment,b.Vertical);
            float len=axis.Length();
            b.Pivot=len>.00001f?axis/len:Vector3.UnitX;
            b.Tangent=Vector3.Cross(b.Vertical,b.Pivot);
            b.Gain=Ease(i*.36f)*Ease((7-i)*.34f)*Ease(len/.312f);
        }

        // The final stage grounds the whole actor. Replicate the original
        // capped displacement at the lowest support, to keep the rider steady.
        float target=99,origin=0,mobility=0;
        foreach(ref readonly var pin in PearlPads.AsSpan()){
            origin+=Vector4.Dot(heights[pin.At],pin.Point);
            mobility+=Hold(pin.At-joint)*pin.Point.W;
            if(!pin.End)continue;
            if(mobility>.17f)target=MathF.Min(target,origin+distance*mobility);
            origin=mobility=0;
        }
        float pitch=0;
        for(int n=0;n<5;n++){
            float rise=0,derivative=0;
            for(int i=0;i<curve.Length;i++)curve[i].Height(pitch,ref rise,ref derivative);
            float sum=0,weight=0,next=-.30f;
            foreach(ref readonly var pin in PearlPads.AsSpan()){
                int idx=pin.At-joint;
                if((uint)idx<(uint)curve.Length){
                    ref var m=ref curve[idx];
                    sum+=Vector4.Dot(m.Moved,pin.Point)+heights[pin.At].W*pin.Point.W;
                    weight+=Vector4.Dot(m.Rate,pin.Point);
                }else{
                    // First pads share the unaltered pelvis.
                    sum+=Vector4.Dot(heights[pin.At],pin.Point);
                }
                if(!pin.End)continue;
                if(weight>.06f)next=MathF.Max(next,(target-sum)/weight);
                sum=weight=0;
            }
            float resolved=Math.Clamp(pitch+next,-.265f,.414f);
            if(MathF.Abs(resolved-pitch)<.00008f)break;
            pitch=resolved;
        }
        var inverse=Quaternion.Identity;
        for(int i=0;i<curve.Length;i++){
            ref readonly var m=ref curve[i];
            var fix=Quaternion.CreateFromAxisAngle(m.Pivot,m.Gain*pitch);
            ref var p=ref pose[joint+i];
            p=new Pose(p.P,Quaternion.Normalize(inverse*p.Q*fix),p.S);
            inverse=Quaternion.Conjugate(fix);
        }
    }
}
