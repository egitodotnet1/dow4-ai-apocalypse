// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
namespace NorthVandea;

// The old flat conversion and this map share an identifier. A name alone does not
// grant the latter's asymmetric slots, route data, seats or moving gates.
internal sealed class FieldIdentity {
    internal const string Token="aia.north-vandea.survey";
    internal const int Orders=73;
    internal const string Copy="One commander defends the citadel against three. Take a gold site to order Titans. Use infantry at the controls on the wall walk. Link Temple to west or Snowfield to south, or break a gate with artillery.";
    internal static bool Matches(string id)=>string.Equals(id,Survey.Map,StringComparison.Ordinal);
    private readonly byte[] sight;
    internal int Length=>sight.Length;
    private FieldIdentity(int size){ sight=new byte[size]; }
    internal byte At(int i) => sight[i];

    private static void Need(bool yes,string key){
        if(!yes)throw new InvalidDataException("North Vandea • "+key);
    }
    private static void CheckFile(string dir,string file,string hash,int maximum){
        using var input=new FileStream(Path.Combine(dir,file),FileMode.Open,FileAccess.Read,FileShare.Read);
        Need(input.Length>0&&input.Length<=maximum,file+" size");
        using var sha=SHA256.Create();
        Need(hash.Equals(Convert.ToHexString(sha.ComputeHash(input)),StringComparison.OrdinalIgnoreCase),file+" belongs to another build");
    }
    private void Fill(JsonElement root,string field,byte value){
        int prior=-1;
        foreach(var e in root.GetProperty(field).EnumerateArray()){
            var i=e.GetInt32();
            Need(i>prior&&i>=0&&i<sight.Length&&sight[i]==0,"barrier "+i);
            sight[i]=value; prior=i;
        }
    }
    internal static FieldIdentity Read(string dir,JsonElement root,string id,string title,int players){
        Need(Matches(id)&&players==4&&title==Edition.Title,"entry");
        Need(root.GetProperty("entry_id").GetString()==id&&root.GetProperty("title").GetString()==title&&
            Path.GetFileName(dir)=="NorthVandea"&&root.GetProperty("allies").GetInt32()==1&&
            root.GetProperty("players").GetInt32()==players,"identity");
        Need(root.GetProperty("teams").EnumerateArray().Select(v=>v.GetInt32()).SequenceEqual(new[]{1,2,2,2}),"teams");
        CheckFile(dir,"movement.json",Survey.Geometry,2097152);
        CheckFile(dir,"ua8_ground.bin",Edition.Ground,1500000);
        CheckFile(dir,"layout.json",Edition.Layout,4194304);
        Need(root.GetProperty("survey").GetString()==Survey.Geometry&&root.GetProperty("ground").GetString()==Edition.Ground,"attestation");
        Need(root.GetProperty("strategic_points").GetArrayLength()==28&&
             root.GetProperty("critical_locations").GetArrayLength()==Survey.SiteCount&&
             root.GetProperty("slag_deposits").GetArrayLength()==14&&
             root.GetProperty("relics").GetArrayLength()==0,"objective inventory");
        Need(root.GetProperty("base_plots").EnumerateObject().Count()==132,"base plots");
        Need(Math.Abs(root.GetProperty("world_border")[2].GetDouble()-Survey.FieldMetres)<.001,"field size");
        for(int i=1;i<=4;i++){
            Need(root.GetProperty("starts")[i-1].GetProperty("slot").GetInt32()==i,"spawn "+i);
            var sp=root.GetProperty("placements")[i-1];
            Need(sp.GetProperty("slot").GetInt32()==i&&sp.EnumerateObject().Count()==7,"role "+i);
        }
        for(int j=1;j<=Survey.SiteCount;j++){
            var site=Survey.Site(j);var xy=root.GetProperty("critical_locations")[j-1];
            Need(Math.Abs(xy.GetProperty("x").GetDouble()-site.X)<.001&&
                 Math.Abs(xy.GetProperty("z").GetDouble()-site.Z)<.001,"control site "+j);
        }
        int size=root.GetProperty("holes_convex").GetArrayLength();
        Need(size==Edition.Solids&&size<=4000&&root.GetProperty("void_convex").GetArrayLength()==0,"convex geometry");
        var result=new FieldIdentity(size);
        result.Fill(root,"defence_walls",2);
        result.Fill(root,"screen_walls",1);
        return result;
    }
}
