using System;
using System.Collections.Generic;
using System.IO;
using Princeps.Field;

namespace Princeps.Ground;

internal sealed class Wardrobe
{
    readonly Objects assets;
    readonly string dir;
    readonly Dictionary<string,Puppet> cache=new();
    readonly Dictionary<string,Outfit> kit=new();
    readonly List<string> names=new(){"unit_am_assassin"};
    readonly Puppet original;
    internal int Count=>names.Count;
    internal Wardrobe(Objects owned,string folder,int layer)
    {
        assets=owned; dir=folder;
        original=new Puppet(owned,dir,layer);
        cache.Add(names[0],original);

    }
    // Display only, via the exact lasgun donor templates from this Guard profile. Keep the native entity and stats.
    static string Fitted(string identifier)=>identifier switch
    {
        "unit_imp_guardsman_shocktroop-lasgun"=>"unit_am_kasrkin",
        "unit_imp_guardsman_lasgun_default"=>"unit_am_guardsmen",
        "unit_imp_guardsman_plasmagun-max"=>"unit_am_guardsmen_specialweapons",
        _=>identifier
    };
    internal bool Has(string name)=>name!=null && names.Contains(Fitted(name));
    internal Puppet Armed(string unit,string gun)
    {
        var wearer=Take(unit);
        if(gun==null || gun==unit) return wearer;
        var stock=Take(gun);
        // Several soldiers carry a lasgun. Preserve the actual fallen donor's mesh and finish.
        if(stock==wearer) return wearer;
        string pairing=Fitted(unit)+"+"+Fitted(gun);
        if(cache.TryGetValue(pairing,out var saved)) return saved;
        var result=new Puppet(assets,dir,original.Layer,wearer:wearer,equipment:stock);
        cache.Add(pairing,result);
        return result;
    }
    internal string Next(string id)=>names[(names.IndexOf(id)+1)%names.Count];
    internal Puppet Take(string id)
    {
        string sourceId=Fitted(id);
        if(sourceId!=id) Record.Event("kitAlias",$"native={id} appearance={sourceId} simulation=unchanged");
        id=sourceId;
        if(cache.TryGetValue(id,out var actor)) return actor;
        if(!kit.TryGetValue(id,out var source)) throw new InvalidOperationException("No supplied body for "+id);
        var result=new Puppet(assets,dir,original.Layer,original.Body.Source,source);
        cache.Add(id,result);
        return result;
    }
}
