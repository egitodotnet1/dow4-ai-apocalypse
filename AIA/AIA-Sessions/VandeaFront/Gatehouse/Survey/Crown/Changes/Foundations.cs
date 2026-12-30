// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using NorthVandea;
using UnityEngine;

namespace DoW4AIATerrain;
internal static partial class Work {
    static bool stoneReady;
    static void ResetFoundations(){
        stoneReady=false;
        AppDomain.CurrentDomain.SetData(Gallery.Key,null);
        if(AppDomain.CurrentDomain.GetData(WallSurface.Token)!=null)
            AppDomain.CurrentDomain.SetData(WallSurface.Token,null);
    }
    static WallSurface GetFoundations(float[] pixels,float low,float sy){
        if(!VerifiedSnow||_ox!=0||_oz!=0||_half!=560||_s!=2*WallSurface.Pitch)return null;
        try{return WallSurface.Load(pixels,low,sy);}
        catch(Exception e){
            Plugin.L.LogWarning("North Vandea • gun decks unavailable • "+e.Message);
            return null;
        }
    }
    static void CheckFoundations(Terrain[] tiles,WallSurface platforms){
        if(platforms==null||!VerifiedSnow||!stoneReady)return;
        try{
            var roots=new (Vector3 low,Vector3 high)[tiles.Length];
            for(int i=0;i<tiles.Length;i++){
                var p=tiles[i].GetPosition();
                roots[i]=(p,p+tiles[i].terrainData.size);
            }
            float Read(float x,float z){
                for(int i=0;i<roots.Length;i++){
                    var (low,high)=roots[i];
                    if(x>=low.x&&x<high.x&&z>=low.z&&z<high.z)
                        return tiles[i].SampleHeight(new Vector3(x,0,z))+low.y;
                }
                return float.NaN;
            }
            int bits=platforms.Inspect(Read,out float peak);
            var plate=Gallery.Read(Read,out int decks,out float drift);
            if(VerifiedSnow){
                AppDomain.CurrentDomain.SetData(Gallery.Key,decks==3?plate:null);
                if(decks==3)Plugin.L.LogInfo("North Vandea • gate controls on wall walk • drift "+drift.ToString("F3"));
                else Plugin.L.LogWarning("North Vandea • unconfirmed upper floor "+decks+" drift "+drift.ToString("F3"));
            }
            if(VerifiedSnow)AppDomain.CurrentDomain.SetData(WallSurface.Token,bits);
            Plugin.L.LogInfo(FormattableString.Invariant($"North Vandea • deck mask {bits:X6}, {platforms.Samples} supports, sample error {peak:F4} m"));
        }catch(Exception e){
            AppDomain.CurrentDomain.SetData(WallSurface.Token,null);
            Plugin.L.LogWarning("North Vandea • deck readback • "+e.Message);
        }
    }
}
