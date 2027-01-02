// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using HarmonyLib;
namespace Demeisen.Chaos;

// UAPort stores each member price as two ints. Keep its time, membership,
// retry, and 3-second refund logic. Use the same exact amount at all six
// arithmetic reads. Positive power guards stay equivalent by construction.
internal static class GrowthPrices {
    internal sealed record Fee(string Unit,int WholeR,int WholeP,float R,float P);
    static Dictionary<string,Fee> declared;
    static Dictionary<object,Fee> terms;
    static FieldInfo r,p;
    static IDictionary units;
    static int announced,waiting;
    internal static Dictionary<string,Fee> Parse(JsonElement doc){
        var rules=doc.GetProperty("chaos_checkout");
        var fees=rules.GetProperty("growth");
        if(doc.GetProperty("faction").GetInt32()!=6||rules.GetProperty("version").GetInt32()!=1||
           rules.GetProperty("percent").GetInt32()!=25||fees.EnumerateObject().Count()!=31)
            throw new InvalidDataException("growth fee contract");
        var result=new Dictionary<string,Fee>(StringComparer.Ordinal);
        foreach(var item in doc.GetProperty("squad_shape").EnumerateObject()){
            var key=item.Name;
            var pair=fees.GetProperty(key);
            if(pair.GetArrayLength()!=2||
               !(key.StartsWith("unit_cha_",StringComparison.Ordinal)||key.StartsWith("unit_dae_",StringComparison.Ordinal)))
                throw new InvalidDataException(key);
            var fee=new Fee(key,item.Value.GetProperty("r").GetInt32(),item.Value.GetProperty("p").GetInt32(),
                pair[0].GetSingle(),pair[1].GetSingle());
            if(!PricePair.Valid(fee.WholeR,fee.R)||!PricePair.Valid(fee.WholeP,fee.P)||
               (fee.WholeP>0)!=(fee.P>0))throw new InvalidDataException(key+" fallback");
            result.Add(key,fee);
        }
        if(result.Count!=31)throw new InvalidDataException("growth count");
        return result;
    }
    internal static void Attach(Harmony h){
        var host=AccessTools.TypeByName("DoW4UAPort.SquadShape");
        if(host==null||!SharedWard.Compatible(host.Assembly.GetName().Name,host.Module.ModuleVersionId))return;
        using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Plugin.Pack,"aia-research-costs.json")));
        Configure(host,Parse(doc.RootElement));
        var load=AccessTools.Method(host,"Load",new[]{typeof(JsonElement)});
        var tick=AccessTools.Method(host,"Tick");
        if(load==null||!load.IsStatic||load.ReturnType!=typeof(void)||tick==null||!tick.IsStatic||tick.ReturnType!=typeof(void))
            throw new MissingMethodException("growth adapter");
        h.Patch(tick,transpiler:new HarmonyMethod(typeof(GrowthPrices),nameof(ExactReads)));
        h.Patch(load,postfix:new HarmonyMethod(typeof(GrowthPrices),nameof(Refresh)));
        Refresh();
    }
    internal static void Configure(Type host,Dictionary<string,Fee> fees){
        var t=host.GetNestedType("Shape",BindingFlags.NonPublic|BindingFlags.Public);
        var f=AccessTools.Field(host,"Units");
        if(t==null||!t.IsClass||f==null||!f.IsStatic||f.FieldType!=typeof(Dictionary<,>).MakeGenericType(typeof(string),t))
            throw new MissingFieldException(host.FullName,"Units");
        static FieldInfo Checking(Type type,string key){
            var field=AccessTools.Field(type,key);
            if(field==null||field.IsStatic||field.FieldType!=typeof(int))
                throw new MissingFieldException(type.FullName,key);
            return field;
        }
        units=(IDictionary)f.GetValue(null);
        r=Checking(t,"R");p=Checking(t,"P");
        terms=null;declared=fees;announced=waiting=0;
    }
    internal static bool Bind(){
        terms=null;
        if(units==null||units.Count==0)return false;
        var fresh=new Dictionary<object,Fee>(ReferenceEqualityComparer.Instance);
        foreach(var row in declared){
            object shape=units[row.Key];var fee=row.Value;
            if(shape==null||(int)r.GetValue(shape)!=fee.WholeR||(int)p.GetValue(shape)!=fee.WholeP)
                throw new InvalidDataException("price readback "+row.Key);
            fresh.Add(shape,fee);
        }
        terms=fresh;
        return true;
    }
    static void Refresh(){
        try{
            if(!Bind()){waiting=1;return;}
            if(announced++==0)foreach(var fee in declared.Values)
                Plugin.Logbook.LogInfo(FormattableString.Invariant($"Chaos checkout | member {fee.Unit} declared={fee.WholeR}/{fee.WholeP} effective={fee.R:0.##}/{fee.P:0.##}"));
        }catch(Exception e){Plugin.Warn("member price readback",e);}
    }
    static float Read(object shape,bool power){
        if(waiting!=0&&terms==null){waiting=0;Refresh();}
        if(terms!=null&&terms.TryGetValue(shape,out var price))return power?price.P:price.R;
        return (int)(power?p:r).GetValue(shape);
    }
    internal static float Requisition(object shape)=>Read(shape,false);
    internal static float Power(object shape)=>Read(shape,true);
    static bool IsCost(CodeInstruction ins)=>ins.opcode==OpCodes.Ldfld&&
        ins.operand is FieldInfo field&&(field.Equals(r)||field.Equals(p));
    static char Site(CodeInstruction next,CodeInstruction op){
        if(next.opcode==OpCodes.Conv_R4){
            if(op.opcode==OpCodes.Add)return '+';
            if(op.opcode==OpCodes.Sub)return '-';
            if(op.opcode.FlowControl==FlowControl.Cond_Branch)return '?';
        }
        if(next.opcode==OpCodes.Ldc_I4_0&&op.opcode.FlowControl==FlowControl.Cond_Branch)return '>';
        if((next.opcode==OpCodes.Call||next.opcode==OpCodes.Callvirt)&&next.operand is MethodInfo m&&
           m.Name=="AppendFormatted"&&m.IsGenericMethod&&m.GetGenericArguments().SequenceEqual(new[]{typeof(int)})&&
           m.ReturnType==typeof(void)&&m.GetParameters().Length==1)return '#';
        throw new InvalidDataException("unexpected growth price use");
    }
    internal static IEnumerable<CodeInstruction> ExactReads(IEnumerable<CodeInstruction> instructions){
        var code=instructions.Select(i=>new CodeInstruction(i)).ToList();
        var sites=new List<(int At,char Kind,bool Power)>();
        for(int i=0;i<code.Count;i++){
            if(!IsCost(code[i]))continue;
            if(i+2>=code.Count)throw new InvalidDataException("incomplete price operation");
            sites.Add((i,Site(code[i+1],code[i+2]),code[i].operand.Equals(p)));
        }
        string signature=string.Concat(sites.Select(a=>(a.Power?"P":"R")+a.Kind));
        if(signature!="R+P>P+R?P?R-P>P-R#P>P#")throw new InvalidDataException("growth host "+signature);
        foreach(var site in sites){
            if(site.Kind=='>')continue;
            var ins=code[site.At];
            ins.opcode=OpCodes.Call;
            ins.operand=AccessTools.Method(typeof(GrowthPrices),site.Power?nameof(Power):nameof(Requisition));
            if(site.Kind=='#'){
                var next=code[site.At+1];
                next.operand=((MethodInfo)next.operand).GetGenericMethodDefinition().MakeGenericMethod(typeof(float));
            }
        }
        return code;
    }
}
