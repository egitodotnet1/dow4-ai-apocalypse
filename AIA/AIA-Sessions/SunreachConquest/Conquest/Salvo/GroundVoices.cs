using System;
using System.IO;
using static System.MathF;

namespace Princeps.Sunreach;

// A private bank for the open field. Only the Titan's already public foot
// positions and its gun report are sources. No target-dependent sound here.
internal sealed class GroundVoices
{
    internal const int Rate=48000;
    internal const int Soil=3, Sand=4;
    internal readonly float[][] Clips=new float[5][];
    internal static GroundVoices Prepare()
    {
        var bank=new GroundVoices();
        using var reader=new BinaryReader(District.Resonance());
        if(System.Text.Encoding.ASCII.GetString(reader.ReadBytes(8))!="F30KEEL1"||
           reader.ReadInt32()!=Rate||reader.ReadInt32()!=8)throw new InvalidDataException("Step sound");
        for(int k=0;k<8;k++)
        {
            int n=reader.ReadInt32();
            if(n<2048||n>480000)throw new InvalidDataException("Step length");
            if((k&1)==1||k>=6){reader.BaseStream.Seek(2L*n,SeekOrigin.Current);continue;}
            var b=reader.ReadBytes(2*n);
            if(b.Length!=2*n)throw new EndOfStreamException();
            float[] wave=new float[n];
            for(int i=0;i<n;i++)wave[i]=BitConverter.ToInt16(b,i*2)/32768f;
            // Keep both original heel takes. The open valley paths lose
            // high end on the way out, with one short broken reflection.
            float a=0,c=0,tail=0;
            var outField=new float[n+19360];
            for(int i=0;i<outField.Length;i++)
            {
                float u=i<n?wave[i]:0;
                a+=.284f*(u-a);c+=.162f*(a-c);
                float reflected=0;
                if(i>=5232&&i<n+5232)reflected+=.171f*wave[i-5232];
                if(i>=9098&&i<n+9098)reflected-=.116f*wave[i-9098];
                if(i>=16983&&i<n+16983)reflected+=.081f*wave[i-16983];
                tail+=.057f*(reflected-tail);
                outField[i]=.156f*u+.593f*c+.251f*a+tail;
            }
            bank.Clips[k/2]=outField;
        }
        if(reader.BaseStream.Position!=reader.BaseStream.Length)throw new InvalidDataException("Extra steps");
        bank.Clips[Soil]=Bed();
        bank.Clips[Sand]=Cascade();
        return bank;
    }
    struct Noise
    {
        internal uint Bits;
        internal float Take()
        {
            uint u=Bits;
            u^=u<<13;u^=u>>17;u^=u<<5;
            Bits=u;
            return (int)u/2147483648f;
        }
    }
    static float[] Bed()
    {
        var noise=new Noise{Bits=0x57a3d42};
        var wave=new float[Rate*3];
        float sub=0,low=0,mid=0,drift=0,baseLine=0;
        float phase=0;
        for(int i=0;i<wave.Length;i++)
        {
            float t=(float)i/Rate;
            float u=noise.Take();
            mid+=.0459f*(u-mid);low+=.0121f*(mid-low);
            sub+=.00351f*(low-sub);
            drift+=.000334f*(noise.Take()-drift);
            phase+=Tau*(32f+19*Exp(-8.2f*t)+94*drift)/Rate;
            float r=.233f*Sin(phase)*Exp(-4.2f*t)+.91f*(mid-low)*Exp(-6*t)
                +5.7f*sub+3.1f*(low-sub)+.221f*(mid-sub);
            baseLine+=.0029f*(r-baseLine);
            float env=Min(1,t*39)*Exp(-1.19f*t)*(1+.265f*Sin(37*t)+.14f*Sin(16.64f*t))*
                Min(1,(3-t)*8);
            wave[i]=Tanh(1.07f*(r-baseLine)*env);
        }
        return wave;
    }
    static float[] Cascade()
    {
        // Broadband rush along the ground, followed by short irregular
        // stone ticks. No delayed copy of the actual firing transient.
        var noise=new Noise{Bits=0xbd207ab};
        var wave=new float[Rate*4];
        float a=0,b=0,c=0,h=0;
        for(int i=0;i<wave.Length;i++)
        {
            float t=(float)i/Rate;
            float u=noise.Take();
            a+=(.11f+.27f*Exp(-2.4f*t))*(u-a);
            b+=.037f*(a-b);c+=.0089f*(b-c);h+=.00183f*(noise.Take()-h);
            float breath=Min(1,t*17)*Exp(-1.64f*t)*Min(1,(4-t)*6);
            wave[i]=breath*(1+.38f*Tanh(17*h))*(.239f*(a-b)+1.39f*(b-c)+1.1f*c);
        }
        for(int k=0;k<129;k++)
        {
            float x=(noise.Take()+1)*.5f;
            float t=.078f+3.68f*x*x;
            int j=(int)(t*Rate);
            float amp=(.062f+.055f*noise.Take())*Exp(-.44f*t);
            float g=.029f*(1+.66f*noise.Take());
            float r=0;
            for(int i=0;i<1440;i++)
            {
                r+=.613f*(noise.Take()-r);
                wave[j+i]+=r*amp;
                amp*=1-g;
            }
        }
        return wave;
    }
}
