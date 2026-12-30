using System;
using System.Collections.Generic;
using System.IO;
using Princeps.Field;

namespace Princeps.Ground;

// The same infantry assets have two published names. A name and size select
// the path. Model.Pinned still checks every byte before parsing or decoding it.
internal static class GuardFiles
{
    internal static string Pack(string folder)=>Path.Combine(folder,"Crew","Guard");
    static Item FileItem(string pack,string digest,int size,params string[] local)
    {
        foreach(var entry in local)
        {
            string path=Path.Combine(pack,entry);
            var f=new FileInfo(path);
            if(f.Exists && f.Length==size)return new Item(path,digest);
        }
        throw new FileNotFoundException("Restore the complete AIA.Sunreach folder. Expected "+local[0]);
    }

    internal static string Body(string folder)
    {
        string pack=Pack(folder);
        return FileItem(pack,"4a8a29c3330d0b5f8e808a2ca160a649644181d94efcfda5d9280ffa710ac60f",303752,"infantry/vindicare_temple_assassin/spm_eliminator_boltsniper.mkskin").Path;
    }
    internal static string Paint(string folder,string name,string digest)
    {
        if(Path.IsPathRooted(name))return name;
        var pack=Pack(folder);
        if(digest==Model.Coat)return FileItem(pack,"afac3dec087e0069cef6c0d399604ddf81f09f48d85704a5e47db583e9507679",397000,"infantry/textures/vindicare_temple_assassin__ig_vindicare_assassin.png").Path;
        if(digest==Model.Stock)return FileItem(pack,"f93a05bbc2fcee758bc12abc147f140436c55ac2495486e2ddc1c34332505afc",7105374,"infantry/equipment/spm_eliminator_LOD0.png").Path;
        if(digest==Paired.Color)return FileItem(pack,"78b1362c467c5b172d0ab2e355ad582d79aa6a1efbdd752ffeb384908dd80e23",6819999,"infantry/equipment/spm_asintercessor_LOD0.png").Path;
        throw new InvalidDataException("Unrecognised equipment finish");
    }
    internal static string Weapons(string pack)=>FileItem(pack,"aa4d050ccda103eada4514a07e2e1c57f3d10135f6920243c5e5fc0774e09d0c",248955,"infantry/ogryn/spm_asintercessor_chainswd.mkskin").Path;
}
