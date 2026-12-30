// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Share immutable, identical source buffers only. Separate rules, paint, bones,
// muzzle bindings, material references and per-renderer Unity meshes stay local.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Demeisen.Chaos;

internal static class SkinSources {
    const BindingFlags Local=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.DeclaredOnly;
    internal readonly record struct Totals(int Seen,int Shared,long Bytes);
    static FieldInfo Field(Type t,string name,Type expected){
        var f=t.GetField(name,Local);
        if(f==null||f.FieldType!=expected)throw new InvalidOperationException(t.Name+"."+name);
        return f;
    }
    sealed class BufferLayout{
        readonly FieldInfo pos,normal,uv,weights,triangles;
        internal BufferLayout(Type t){
            pos=Field(t,"vertices",typeof(Vector3[]));
            normal=Field(t,"normals",typeof(Vector3[]));
            uv=Field(t,"uv",typeof(Vector2[]));
            weights=Field(t,"weights",typeof(BoneWeight[]));
            triangles=Field(t,"triangles",typeof(int[][]));
        }
        static long Equal<T>(T[] a,T[] b) where T:struct{
            if(a==null||b==null||a.Length!=b.Length)return -1;
            if(ReferenceEquals(a,b))return 0;
            var bytes=MemoryMarshal.AsBytes(a.AsSpan());
            return bytes.SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()))?bytes.Length:-1;
        }
        long Compare<T>(FieldInfo f,object a,object b) where T:struct =>
            Equal((T[])f.GetValue(a),(T[])f.GetValue(b));
        internal long Bytes(object first,object other){
            if(ReferenceEquals(first,other))return 0;
            long vert=Compare<Vector3>(pos,first,other),norm=Compare<Vector3>(normal,first,other);
            long tex=Compare<Vector2>(uv,first,other),bones=Compare<BoneWeight>(weights,first,other);
            if(vert<0||norm<0||tex<0||bones<0)return -1;
            var x=(int[][])triangles.GetValue(first);
            var y=(int[][])triangles.GetValue(other);
            if(x==null||y==null||x.Length!=y.Length)return -1;
            long total=vert+norm+tex+bones;
            for(int i=0;i<x.Length;i++){
                long face=Equal(x[i],y[i]);
                if(face<0)return -1;
                total+=face;
            }
            return total;
        }
        internal void Collect(List<Swap> plan,object first,object other){
            foreach(var key in new[]{pos,normal,uv,weights,triangles}){
                var have=key.GetValue(other);var want=key.GetValue(first);
                if(!ReferenceEquals(have,want))plan.Add(new Swap(key,other,have,want));
            }
        }
    }
    internal readonly record struct Swap(FieldInfo Key,object Target,object Before,object After);
    internal static void Commit(List<Swap> plan,Action<FieldInfo,object,object> write){
        foreach(var s in plan)
            if(!ReferenceEquals(s.Key.GetValue(s.Target),s.Before))throw new InvalidOperationException("skin source changed");
        int touched=0;
        try{
            foreach(var s in plan){
                touched++;
                write(s.Key,s.Target,s.After);
                if(!ReferenceEquals(s.Key.GetValue(s.Target),s.After))throw new InvalidOperationException("buffer write refused");
            }
        }catch{
            while(touched>0){
                var s=plan[--touched];
                if(ReferenceEquals(s.Key.GetValue(s.Target),s.After))s.Key.SetValue(s.Target,s.Before);
            }
            throw;
        }
    }
    internal readonly record struct Entry(string Unit,string Avatar,string Path);
    internal static Totals Bind(Type rule,Type data,IDictionary registry,IEnumerable<Entry> rows){
        var plan=new List<Swap>();
        var field=Field(rule,"Skin",data);
        var unitName=Field(rule,"Unit",typeof(string));
        var layout=new BufferLayout(data);
        var sources=new Dictionary<string,object>(StringComparer.Ordinal);
        var targets=new HashSet<object>(ReferenceEqualityComparer.Instance);
        int seen=0,shared=0;
        long bytes=0;
        foreach(var e in rows){
            if(!(e.Unit.StartsWith("unit_cha_",StringComparison.Ordinal)||e.Unit.StartsWith("unit_dae_",StringComparison.Ordinal))
                ||string.IsNullOrEmpty(e.Path)||string.IsNullOrEmpty(e.Avatar))throw new InvalidOperationException("foreign entry");
            if(registry[e.Unit] is not IDictionary avatars||avatars[e.Avatar] is not object binding
                ||binding.GetType()!=rule||!string.Equals(e.Unit,(string)unitName.GetValue(binding),StringComparison.Ordinal))
                throw new InvalidOperationException("rule mismatch "+e.Unit);
            object value=field.GetValue(binding);
            if(value==null||value.GetType()!=data)throw new InvalidOperationException("missing geometry");
            seen++;
            if(!targets.Add(value))continue;
            if(sources.TryAdd(e.Path,value))continue;
            var first=sources[e.Path];
            long size=layout.Bytes(first,value);
            if(size<0)throw new InvalidOperationException("nonidentical source "+e.Unit);
            if(size==0)continue;
            layout.Collect(plan,first,value);
            bytes+=size;shared++;
        }
        Commit(plan,static (f,target,src)=>f.SetValue(target,src));
        return new Totals(seen,shared,bytes);
    }
}
