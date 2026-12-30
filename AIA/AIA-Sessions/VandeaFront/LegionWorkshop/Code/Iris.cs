// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Text;
using System.Numerics;
namespace Demeisen.Chaos;

// Immutable per-model data. A separate instance of EyesOnBody keeps the last
// submitted values for each visible Oracle, even when the mesh is shared.
internal sealed class Iris {
    internal interface ISurface {
        void Begin(int n,int vertices);
        void Put(int index,Vector3 displacement,Vector3 normal);
        void End(int shape);
    }
    readonly int[] starts=new int[6],length=new int[6];
    readonly float[] rates=new float[6];
    readonly ushort[] samples;
    internal readonly int Count;
    internal int Total=>samples.Length/Count;
    static void Check(bool condition){
        if(!condition)throw new InvalidDataException("Oracle surface");
    }
    internal Iris(Stream f,int vertices,Library rig,Library extra,ISurface target){
        using var br=new BinaryReader(f,Encoding.ASCII,true);
        Check(f.CanRead&&f.CanSeek&&f.Position==0&&f.Length<=32000000);
        Check(Encoding.ASCII.GetString(br.ReadBytes(8))=="AIAiris1"&&br.ReadInt32()==vertices&&vertices>0&&vertices<=200000);
        Count=br.ReadInt32();
        Check(Count>0&&Count<=384&&br.ReadInt32()==6);
        int frames=br.ReadInt32(),baseRow=0;
        Check(frames>0&&frames<=8192&&rig.Parent.AsSpan().SequenceEqual(extra.Parent));
        for(int k=0;k<6;k++){
            starts[k]=baseRow;
            length[k]=br.ReadInt32();
            rates[k]=br.ReadSingle();
            var take=k<4?rig.Tracks[k]:extra.Tracks[k-2];
            Check(take!=null&&length[k]==take.Count&&rates[k]==take.Fps);
            baseRow+=length[k];
        }
        Check(baseRow==frames);
        for(int j=0;j<Count;j++){
            int n=br.ReadInt32();
            Check(n>0&&n<=vertices&&f.Length-f.Position>=28L*n);
            target?.Begin(n,vertices);
            int prev=-1;
            for(int i=0;i<n;i++){
                int at=br.ReadInt32();
                var delta=new Vector3(br.ReadSingle(),br.ReadSingle(),br.ReadSingle());
                var normal=new Vector3(br.ReadSingle(),br.ReadSingle(),br.ReadSingle());
                Check(at>prev&&at<vertices&&delta.LengthSquared()<300f&&normal.LengthSquared()<300f);
                target?.Put(at,delta,normal);
                prev=at;
            }
            target?.End(j);
        }
        samples=new ushort[Count*frames];
        Check(f.Length-f.Position==samples.Length*2L);
        for(int j=0;j<samples.Length;j++)samples[j]=br.ReadUInt16();
        Check(f.Position==f.Length);
    }
    readonly struct Row {
        readonly int first,step;
        readonly float weight;
        internal Row(Iris src,int phase,float time){
            float frame=Math.Clamp(time*src.rates[phase],0f,src.length[phase]-1f);
            int a=Math.Min((int)frame,src.length[phase]-2);
            first=(src.starts[phase]+a)*src.Count;
            step=src.Count;weight=frame-a;
        }
        internal float At(ushort[] data,int j){
            int i=first+j;
            return data[i]+(data[i+step]-data[i])*weight;
        }
    }
    internal void Mix(int phase,float time,float weight,int[] channels,Span<float> dst){
        var sample=new Row(this,phase,time);
        foreach(int i in channels){
            float b=sample.At(samples,i)*(100f/65535f);
            dst[i]=Math.Clamp(dst[i]+(b-dst[i])*weight,0,100);
        }
    }
    internal void Sample(float idle,float move,float travel,int act,float time,float amount,Span<float> dst){
        if(dst.Length!=Count||(uint)act>=6)throw new ArgumentOutOfRangeException();
        Row a=new(this,0,idle),b=new(this,1,move),c=new(this,act,time);
        float u=Math.Clamp(travel,0,1),w=act<2?0:Math.Clamp(amount,0,1);
        for(int i=0;i<Count;i++){
            float baseValue=a.At(samples,i)*(1-u)+b.At(samples,i)*u;
            dst[i]=Math.Clamp((baseValue*(1-w)+c.At(samples,i)*w)*(100f/65535f),0,100);
        }
    }
}
