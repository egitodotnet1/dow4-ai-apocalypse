// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;
namespace Demeisen.Chaos;

// The manual launcher is the only owner of the player marker. In a
// supervised trial both the folder and the owner key are independent.
internal sealed record WinScope(string Folder,bool IsTrial) {
    internal const string Stamp="AIA North Vandea | private legion | faction_6 | wins-v1\n";
    internal const string Study="ordinary-wins-v1";
    internal string Key(string user){
        if(string.IsNullOrWhiteSpace(user))return null;
        return IsTrial?WinKeys.Hash("synthetic/anonymous/ordinary-wins-v1"):WinKeys.Owner(user);
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint GetLongPathNameW(string shortName,StringBuilder name,uint length);
    static DirectoryInfo Expand(string path){
        string full=Path.GetFullPath(path);
        if(full.Contains('~')&&OperatingSystem.IsWindows()){
            var name=new StringBuilder(32768);
            uint length=GetLongPathNameW(full,name,(uint)name.Capacity);
            if(length==0||length>=name.Capacity)return null;
            full=name.ToString();
        }
        var folder=new DirectoryInfo(full);
        for(var p=folder;p!=null;p=p.Parent)
            if(!p.Exists||(p.Attributes&FileAttributes.ReparsePoint)!=0)return null;
        return folder;
    }
    static bool Plain(string name){
        var file=new FileInfo(name);
        return file.Exists&&(file.Attributes&FileAttributes.ReparsePoint)==0;
    }
    static bool Small(string name,long max)=>Plain(name)&&new FileInfo(name).Length<=max;
    static bool Named(DirectoryInfo d,string expected)=>d!=null&&string.Equals(d.Name,expected,StringComparison.OrdinalIgnoreCase);
    internal static WinScope Resolve(string assemblyDir,string appData,int pid){
        if(string.IsNullOrWhiteSpace(assemblyDir)||!Path.IsPathFullyQualified(assemblyDir)||pid<=0)return null;
        var dll=Expand(assemblyDir);var plugins=dll?.Parent;
        var bep=plugins?.Parent;var root=bep?.Parent;
        if(root==null||!Named(dll,"AIA.Chaos")||!Named(plugins,"plugins")||!Named(bep,"BepInEx"))return null;
        string marker=Path.Combine(root.FullName,"Vandea.player");
        string rig=Path.Combine(bep.FullName,"testrig");
        string observer=Path.Combine(plugins.FullName,"AIA.ChaosReview.dll");
        string harness=Path.Combine(plugins.FullName,"DoW4TestRig");
        if(!Named(root,"Undivided")||!Named(root.Parent,"LegionWorkshop")||
           !Named(root.Parent?.Parent,"VandeaFront")||!Named(root.Parent?.Parent?.Parent,"AIA-Sessions"))return null;
        if(File.Exists(Path.Combine(plugins.FullName,"AIA.WindowReturn.dll"))||
           File.Exists(Path.Combine(root.FullName,"ChaosWins.player")))return null;
        if(!Small(marker,128)||!File.ReadAllBytes(marker).SequenceEqual(Encoding.ASCII.GetBytes(Stamp))||
            !Plain(Path.Combine(root.FullName,"open_profile.py"))||!Plain(Path.Combine(root.FullName,"profile.json"))||
            Directory.Exists(rig)||Directory.Exists(harness)||File.Exists(observer)||
            File.Exists(Path.Combine(plugins.FullName,"DoW4TestRig.dll"))||
            string.IsNullOrWhiteSpace(appData)||!Path.IsPathFullyQualified(appData))return null;
        return new(Path.Combine(root.FullName,"Record","wins-v1"),false);
    }
}
