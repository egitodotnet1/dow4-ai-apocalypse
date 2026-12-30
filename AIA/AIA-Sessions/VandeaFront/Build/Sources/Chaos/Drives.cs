// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Numerics;
namespace Demeisen.Chaos;

// Distance and yaw are observed from the accepted model. They never change battle state.
internal sealed class Drive {
    public readonly int First,Count;
    public readonly float Span,Side;
    public readonly Vector4[] Path;
    public Drive(BinaryReader f,int bones,bool[] owned){
        First=f.ReadInt32();Count=f.ReadInt32();int n=f.ReadInt32();
        Span=f.ReadSingle();Side=f.ReadSingle();
        if(First<0||Count<1||Count>bones||First>bones-Count||n<0||n>4096||
           !(Span>.03f&&Span<150f&&MathF.Abs(Side)<25f)||(n==0?Count!=1:n<64))
            throw new InvalidDataException("road contact dimensions");
        for(int i=First;i<First+Count;i++){
            if(owned[i])throw new InvalidDataException("shared drive channel");
            owned[i]=true;
        }
        Path=new Vector4[n];
        for(int i=0;i<n;i++){
            var v=new Vector4(f.ReadSingle(),f.ReadSingle(),f.ReadSingle(),f.ReadSingle());
            if(!(v.LengthSquared()<5000f&&MathF.Abs(v.Z*v.Z+v.W*v.W-1)<.0005f))
                throw new InvalidDataException("drive curve");
            Path[i]=v;
        }
        if(n>0){
            for(int i=0;i<n;i++){
                Vector4 a=Path[i],b=Path[(i+1)%n];
                var diff=new Vector2(b.X-a.X,b.Y-a.Y);
                if(!(Math.Abs(diff.Length()*n/Span-1)<.11f&&Vector2.Dot(diff,new Vector2(a.Z,a.W))>0))
                    throw new InvalidDataException("discontinuous drive curve");
            }
        }
    }
    public void Apply(Pose[] dst,float s){
        if(Path.Length==0){
            ref Pose p=ref dst[First];
            p=new Pose(p.P,Quaternion.Normalize(p.Q*Quaternion.CreateFromAxisAngle(Vector3.UnitX,s/Span)),p.S);
            return;
        }
        int N=Path.Length;
        for(int i=0;i<Count;i++){
            float phase=s/Span+(float)i/Count;
            float t=(phase-MathF.Floor(phase))*N;
            int a=Math.Min((int)t,N-1),b=a+1;if(b==N)b=0;
            var q=Vector4.Lerp(Path[a],Path[b],t-a);
            var rot=Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.Atan2(-q.Z,q.W));
            dst[First+i]=new Pose(new Vector3(Side,q.X,q.Y),rot,Vector3.One);
        }
    }
    public float Advance(float value,float metres,float radians){
        if(!float.IsFinite(metres)||!float.IsFinite(radians))return value;
        float period=Path.Length==0?Span*2f*MathF.PI:Span;
        return (value+metres-radians*Side)%period;
    }
}
