// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;
namespace Demeisen.Chaos;

// Sources are fixed by the build-time ledger. No profile text becomes a path.
internal readonly record struct RankPortrait(string Unit){
    internal bool Face=>Unit=="dies_irae";
    internal bool Full=>Unit=="dies_irae_full";
    internal bool Dies=>Face||Full;
    internal string FileName=>Path.Combine(Plugin.Pack,"portraits",PlateBank.Figure(Unit)+".png");
    internal static RankPortrait Select(int rank,string fallback){
        if(rank<1||rank>RankBook.Last)return new(fallback);
        return new(PortraitKeys.For(rank));
    }
    internal Texture2D Load(){
        var bytes=File.ReadAllBytes(FileName);
        var image=new Texture2D(2,2,TextureFormat.RGBA32,false);
        try{
            image.hideFlags=HideFlags.HideAndDontSave;image.name="Chaos result "+Unit;
            if(!ImageConversion.LoadImage(image,bytes,true)||
               image.width!=(Face?1068:Full?2000:TraitorEngines.Is(Unit)?248:PlateBank.Portrait(PlateBank.Figure(Unit))?124:372)||image.height!=(Face?750:Full?2000:TraitorEngines.Is(Unit)?412:PlateBank.Portrait(PlateBank.Figure(Unit))?206:618))
                throw new InvalidDataException(Unit+" portrait");
            image.wrapMode=TextureWrapMode.Clamp;
            image.filterMode=FilterMode.Bilinear;
            return image;
        }catch{Object.Destroy(image);throw;}
    }
    internal void Fit(RawImage art,float aspect){
        var box=PortraitFit.At(aspect,Face,Full);
        art.uvRect=new Rect(box.U,box.V,box.Width,box.Height);
        var frame=art.rectTransform;
        frame.anchorMin=new Vector2(.5f-.5f*box.TargetWidth,.5f-.5f*box.TargetHeight);
        frame.anchorMax=new Vector2(.5f+.5f*box.TargetWidth,.5f+.5f*box.TargetHeight);
        frame.offsetMin=frame.offsetMax=Vector2.zero;
    }
}
