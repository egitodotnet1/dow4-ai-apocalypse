// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using NorthVandea;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Obj=UnityEngine.Object;

namespace DoW4AIATerrain;
internal static partial class Work {
    static ColourBank TryPaint(){
        try{
            var path=Path.Combine(Plugin.Dir,"Detail","Winter.bin");
            if(!VerifiedSnow||!File.Exists(path)||!SystemInfo.SupportsTextureFormat(TextureFormat.BC7))return null;
            return new ColourBank(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,8192,FileOptions.RandomAccess));
        }catch(Exception e){
            Plugin.L.LogWarning("Keeping the winter JPEGs • "+e.Message);
            return null;
        }
    }
    static Texture2D WinterSheet(string key,ColourBank book){
        Texture2D texture=null;
        if(book!=null){
            try{
                var plane=book.Read(key,out int w,out int h);
                if(plane!=null){
                    texture=new Texture2D(w,h,TextureFormat.BC7,true,false);
                    if(!texture||texture.format!=TextureFormat.BC7||texture.width!=w||texture.height!=h)
                        throw new InvalidDataException("Unavailable BC7 page");
                    texture.LoadRawTextureData((Il2CppStructArray<byte>)plane);
                    texture.Apply(false,true);
                    book.Uploaded();
                    paint.Add(texture);
                    return texture;
                }
            }catch(Exception missing){
                if(texture)Obj.Destroy(texture);
                Plugin.L.LogWarning("Original albedo "+key+" • "+missing.Message);
            }
        }
        var file=Path.Combine(Plugin.Dir,"obj_"+key+".jpg");
        if(new FileInfo(file).Length is <=0 or >12582912)throw new InvalidDataException("Palette "+key);
        texture=new Texture2D(2,2,TextureFormat.RGB24,true);
        paint.Add(texture);
        if(!ImageConversion.LoadImage(texture,(Il2CppStructArray<byte>)File.ReadAllBytes(file),true))
            throw new InvalidDataException("Bad palette "+key);
        return texture;
    }
}
