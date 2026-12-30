// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
using System.IO;
namespace Demeisen.Chaos;

// Only a renderer instance is assigned. Neither the host's shared materials
// nor cached donor objects are mutated. A newer renderer assignment wins.
internal sealed class Uniform<T> where T:class {
    readonly Func<T[]> read;
    readonly Action<T[]> write;
    readonly Func<string,T[]> resolve;
    readonly Func<T,bool> valid;
    readonly Func<T,T,bool> same;
    T[] original,applied;
    internal string Current {get;private set;}="";
    internal Uniform(Func<T[]> read,Action<T[]> write,Func<string,T[]> resolve,Func<T,bool> valid,Func<T,T,bool> same=null){
        this.read=read;this.write=write;this.resolve=resolve;this.valid=valid;
        this.same=same??EqualityComparer<T>.Default.Equals;
    }
    bool Equal(T[] a,T[] b){
        if(a==null||b==null||a.Length!=b.Length)return false;
        for(int i=0;i<a.Length;i++)if(!same(a[i],b[i]))return false;
        return true;
    }
    internal bool Matches(string key){
        if(key!=Current)return false;
        if(string.IsNullOrEmpty(key))return applied==null;
        var actual=read();
        return Equal(actual,applied)&&!Array.Exists(actual,x=>!valid(x));
    }
    internal void Set(string key){
        if(key==Current){
            if(!Matches(key))throw new InvalidDataException("renderer reassigned");
            return;
        }
        if(string.IsNullOrEmpty(key)){Release();return;}
        var next=resolve(key);
        var before=read();
        if(next==null||next.Length!=2||before==null||before.Length!=2||
            Array.Exists(next,x=>!valid(x))||Array.Exists(before,x=>!valid(x)))
            throw new InvalidDataException("Horror surface layout");
        if(applied!=null&&!Equal(applied,before))throw new InvalidDataException("renderer reassigned");
        try{
            write(next);
            if(!Equal(read(),next))throw new InvalidDataException("renderer refused surface");
        }catch{
            // Roll back our write only. A newer owner retains its surfaces.
            if(Equal(read(),next))write(before);
            throw;
        }
        original??=before;applied=next;Current=key;
    }
    internal void Release(){
        if(original!=null&&Equal(read(),applied))write(original);
        original=null;applied=null;Current="";
    }
}
