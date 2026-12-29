// Chapter colours from narfman0/dow4-chaos, pack/schemes.json
// Copyright (c) 2026 narfman0. MIT license included in narfman0-MIT.txt.
using System;
using System.Collections.Generic;
namespace DoW4UAPort;
internal static partial class ChaosPolicy
{
    internal static readonly Dictionary<string,int[]> Profiles=new(StringComparer.Ordinal) {
        ["blacklegion"]=new[]{0x2a2a2a,0x2a2a2a,0xd09b45},
        ["alphalegion"]=new[]{0x001f2e,0x024674,0xbdbdbd},
        ["deathguard"]=new[]{0x78846c,0x78846c,0xb7b7b7},
        ["emperorschildren"]=new[]{0x212121,0xf37bb6,0x414141},
        ["ironwarriors"]=new[]{0x8d8d8d,0x3a3a3a,0xcaa037},
        ["nightlords"]=new[]{0x181a44,0x181a44,0xb7872f},
        ["thousandsons"]=new[]{0x0e4e7a,0x14688c,0xdeac3e},
        ["wordbearers"]=new[]{0x7a1a1c,0x7a1a1c,0xd0d0d0},
        ["worldeaters"]=new[]{0xaa000a,0xaa000a,0xcaad2f},
    };
}
