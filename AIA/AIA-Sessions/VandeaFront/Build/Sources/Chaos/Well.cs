// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;
internal static class Well {
    public const string Building="bdg_dae_warp_portal_s1",Mobile="unit_dae_rift_portal";
    public static bool Owns(string id)=>id==Building||id==Mobile;
    public static readonly (string key,Surface surface)[] Parts={
        ("vortex",Surface.Well),("breach",Surface.Well),("runes",Surface.Floor),
        ("cerulean",Surface.Eye),("ground",Surface.Stream),("ground",Surface.Stream)
    };
    public static WarpFrame Sample(int layer,float time){
        float t=time;
        float s=.5f+.5f*MathF.Sin(t*2.6f),p=.5f+.5f*MathF.Cos(t*4.76f+.36f);
        WarpFrame F(float r,float h,float y,float angle,float a,float red,float green,float blue)=>
            new WarpFrame(new Vector3(r,h,r),y,angle,new Vector4(red,green,blue,a));
        return layer switch {
            0=>F(2.335f,.293f,.816f,48*t,.58f+.15f*s,.78f,.85f,1.64f),
            1=>F(2.31f,.308f,.839f,91-26*t,.39f+.16f*p,1.35f,.64f,1.45f),
            2=>F(3.016f,.02f,1.306f,-16*t,.60f+.09f*s,1.5f,.79f,1.6f),
            3=>F(1.86f+.19f*p,.42f,1.13f,28*t,.56f+.17f*s,1.11f,1.25f,2.42f),
            _=>F(1.84f-.35f*s,1.71f+.51f*p,.913f,120*t+180*(layer-4),.52f+.12f*s,1.6f,.79f,2.95f)
        };
    }
}
