using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using U=UnityEngine.Object;

namespace Princeps.Transit;

public sealed class SoundBank : IDisposable
{
    public const string Key="Transit.sfx";
    readonly AudioClip[] clips=new AudioClip[(int)Cue.End];
    bool disposed;
    public int Samples {get; private set;}
    internal AudioClip this[Cue cue] => disposed ? null : clips[(int)cue];

    public SoundBank(Func<string,Stream> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        try
        {
            using var packed=load(Key);
            using var zip=new ZLibStream(packed,CompressionMode.Decompress);
            using var data=new BinaryReader(zip,Encoding.UTF8,true);
            if (Encoding.ASCII.GetString(data.ReadBytes(8))!="AIAFX003" ||
                data.ReadInt32()!=32000 || data.ReadInt32()!=clips.Length)
                throw new InvalidDataException("Vehicle sound header");
            for (int i=0;i<clips.Length;i++)
            {
                if (data.ReadInt32()!=i) throw new InvalidDataException("Sound index");
                int n=data.ReadInt32();
                if (n<1024 || n>200000 || (Samples+=n)>3750000)
                    throw new InvalidDataException("Vehicle sound length");
                byte[] wave=data.ReadBytes(2*n);
                if (wave.Length!=2*n) throw new EndOfStreamException("Vehicle sound data");
                var pcm=new Il2CppStructArray<float>(n);
                var dst=pcm.AsSpan();
                for (int j=0;j<n;j++) dst[j]=BitConverter.ToInt16(wave,2*j)/32768f;
                var take=clips[i]=AudioClip.Create("Transit "+(Cue)i,n,1,32000,false);
                if (!take || !take.SetData(pcm,0)) throw new InvalidDataException("Vehicle sound "+i);
                take.hideFlags=HideFlags.HideAndDontSave;
            }
            if (zip.ReadByte()!=-1) throw new InvalidDataException("Unclaimed sound data");
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed=true;
        foreach (var c in clips) if (c) U.Destroy(c);
    }
}
