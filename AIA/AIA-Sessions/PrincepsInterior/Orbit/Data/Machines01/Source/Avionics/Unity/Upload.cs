using System;
using System.IO;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Princeps.Transit;
using U=UnityEngine.Object;

namespace Princeps.Sunreach;

// The host keeps its existing Paint materials, settings and lifetime list.
// This additional partial supplies only the upload. Missing data or hardware
// hands the original Coat back to the normal RGBA path, including panel 9.
internal sealed partial class LandingCraft
{
    internal FerryPaint PaintBook {get;set;}

    Texture2D TryPaint(int slot,TransportData.Coat a)
    {
        var book=PaintBook;
        if(book==null)return null;
        TextureFormat format=slot==9?TextureFormat.RGBA32:TextureFormat.BC7;
        bool supported=SystemInfo.SupportsTextureFormat(format)&&
                       a.Size<=SystemInfo.maxTextureSize&&a.Height<=SystemInfo.maxTextureSize;
        var page=book.Take(slot,a,supported);
        if(page==null)return null;
        Texture2D tex=null;
        try
        {
            tex=new Texture2D(a.Size,a.Height,format,true,false);
            if(!tex||tex.format!=format||tex.mipmapCount!=page.Levels)
                throw new InvalidDataException("Ferry texture format");
            Il2CppStructArray<byte> mip=page.Payload;
            if(page.Compressed)
            {
                tex.LoadRawTextureData(mip);
            }
            else
            {
                // Panel level zero is the exact delivered map, not recompressed.
                Il2CppStructArray<byte> original=a.Rgba;
                tex.SetPixelData<byte>(original,0,0);
                int offset=0;
                for(int k=1;k<page.Levels;k++)
                {
                    tex.SetPixelData<byte>(mip,k,offset);
                    offset+=FerryPaint.BytesAt(Math.Max(1,page.Width>>k),Math.Max(1,page.Height>>k),false);
                }
                if(offset!=page.Payload.Length)throw new InvalidDataException("Ferry panel mips");
            }
            tex.Apply(false,true);
            book.Result(true);
            return tex;
        }
        catch(Exception error) when (error is not OutOfMemoryException)
        {
            if(tex)U.Destroy(tex);
            book.Result(false);
            return null;
        }
    }
}
