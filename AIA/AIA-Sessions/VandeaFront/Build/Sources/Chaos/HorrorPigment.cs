// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
namespace Demeisen.Chaos;

// The black Horror WTP layers were authored as nearly black single-channel
// masks. Remap just the pigment on a private material, keeping the artist's
// shading and untouched teeth, ornaments and eyes. Values here are sRGB.
internal readonly record struct HorrorPigment(int Peak,int Red,int Green,int Blue){
    internal static HorrorPigment Tone(string file)=>file switch{
        "Followers/purple/donor.mkmesh"=>new(55,124,68,167),
        "Followers/green/donor.mkmesh"=>new(39,52,133,82),
        "Followers/red/donor.mkmesh"=>new(55,172,55,61),
        "Followers/yellow/donor.mkmesh"=>new(57,161,133,46),
        _=>default
    };
    static byte Channel(int goal,float factor)=> (byte)Math.Clamp((int)(goal*factor+.5f),0,255);
    internal (byte r,byte g,byte b) Skin(byte r,byte g,byte b){
        int v=Math.Max(r,Math.Max(g,b));
        if(Peak==0||v==0||v>=180)return (r,g,b);
        bool marked=Blue>Red&&Blue>Green ? b>=r&&r>=g*3+2 :
            Green>Red ? g>=3*r+1&&g>=3*b+1 :
            Green>Red*.6f ? r>=g&&g>=3*b+2&&g>=r*.65f :
            r>=3*g+2&&r>=3*b+1;
        if(!marked)return (r,g,b);
        // Protect the shadows and roll off the brightest ridges gently.
        float x=(float)v/Peak;
        float factor=x<=1?x:1+(x-1)/(1+1.45f*(x-1));
        return (Channel(Red,factor),Channel(Green,factor),Channel(Blue,factor));
    }
}
