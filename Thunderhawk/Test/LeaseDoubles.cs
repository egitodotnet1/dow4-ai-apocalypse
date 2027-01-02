// Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Minimal Unity and battle objects for the isolated C# tests. No game or GPU required.
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Slot=KingArt.BattleLib.Factions.BattleSlotId;
using UnityEngine;

namespace BepInEx{static class Paths{internal static string PluginPath;}}
namespace KingArt.BattleLib.Entities
{
    class Unit{public string Identifier;public int BattleSlotId;}
    class UnitTable
    {
        internal readonly Dictionary<int,Unit> Actors=new();
        public bool TryGetUnit(int id,out Unit actor)=>Actors.TryGetValue(id,out actor);
    }
}
namespace UnityEngine
{
    class Object:DoW4UAPort.Token
    {
        internal bool closed,retained;
        public static implicit operator bool(Object obj)=>obj!=null&&!obj.closed;
        public static void Destroy(Object obj)=>obj.closed=true;
        public static void DontDestroyOnLoad(Object obj)=>obj.retained=true;
    }
    struct Color32
    {
        public byte r,g,b,a;
        public Color32(byte red,byte green,byte blue,byte alpha){r=red;g=green;b=blue;a=alpha;}
    }
    enum TextureFormat{RGBA32}
    class Texture2D:Object
    {
        internal Color32[] pixels;
        internal int width,height;
        internal string name;
        internal long changed,opaqueChanged,alphaChanged;
        internal bool applied;
        public Texture2D(int w,int h,TextureFormat f,bool mip,bool linear){width=w;height=h;}
        public Color32[] GetPixels32(int index)=>(Color32[])pixels.Clone();
        public void SetPixels32(Color32[] next,int index)
        {
            if(index!=0||next.Length!=pixels.Length)throw new InvalidDataException();
            for(int i=0;i<next.Length;i++)
            {
                Color32 a=pixels[i],b=next[i];
                if(a.a!=b.a)alphaChanged++;
                if(a.r!=b.r||a.g!=b.g||a.b!=b.b){changed++;if(a.a==255)opaqueChanged++;}
            }
            pixels=next;
        }
        public void Apply(bool mip,bool discard)=>applied=mip&&discard;
    }
    static class ImageConversion
    {
        public static bool LoadImage(Texture2D texture,byte[] bytes,bool discard)
        {
            using var stream=new MemoryStream(bytes);
            using var image=new System.Drawing.Bitmap(stream);
            int w=texture.width=image.Width,h=texture.height=image.Height;
            var data=image.LockBits(new System.Drawing.Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try
            {
                if(data.Stride!=w*4)return false;
                var bytes32=new byte[4*w*h];
                Marshal.Copy(data.Scan0,bytes32,0,bytes32.Length);
                texture.pixels=new Color32[w*h];
                for(int i=0;i<w*h;i++)texture.pixels[i]=new Color32(bytes32[4*i+2],bytes32[4*i+1],bytes32[4*i],bytes32[4*i+3]);
            }
            finally{image.UnlockBits(data);}
            return true;
        }
    }
    class Material:Object
    {
        public Texture2D Texture;
        public string Map="_BaseColorMap";
        public Material(){}
        public Material(Material m){Map=m.Map;Texture=m.Texture;}
        public bool HasProperty(string name)=>Map==name;
        public void SetTexture(string key,Texture2D value){if(!HasProperty(key))throw new InvalidOperationException();Texture=value;}
    }
    class SkinnedMeshRenderer:Object
    {
        internal Material sharedMaterial=new();
        internal bool Multiple;
        internal Material[] sharedMaterials=>Multiple?new[]{sharedMaterial,sharedMaterial}:new[]{sharedMaterial};
    }
}
namespace DoW4UAPort
{
    class Lease
    {
        public class Visual{public string Unit="unit_cha_thunderhawk";}
        public Visual Rule=new();
        public int Owner=71;
        public SkinnedMeshRenderer explicitSkin=new();
    }
}
