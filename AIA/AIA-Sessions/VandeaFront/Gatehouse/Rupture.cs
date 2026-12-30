// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// The drawing clock follows the accepted simulation event. No shell, attacker
// or target information is queried by the renderer. Local geometry is shared
// by the player and the offline Vandea fly-through.
using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Numerics;
using V=System.Numerics.Vector3;
using Q=System.Numerics.Quaternion;
using static System.MathF;
namespace NorthVandea;
internal sealed record Casting(int Gate,int Index,int Sheet,V Pivot,LockPlate Plate);
internal static class SectionBook {
    internal const string Key="NorthVandea.Sections";
    internal const int Sets=2,PerSet=24,Actors=20;
    static void Need(bool condition){if(!condition)throw new InvalidDataException("Independent gate sections");}
    internal static Casting[] Open(Stream raw){
        Need(raw!=null&&raw.CanRead&&(!raw.CanSeek||raw.Length is >1000 and <=832000));
        using var zip=new GZipStream(raw,CompressionMode.Decompress,true);
        using var src=new BinaryReader(zip);
        V Vector()=>new(src.ReadSingle(),src.ReadSingle(),src.ReadSingle());
        Need(src.ReadInt32()==0x3344474e&&src.ReadInt32()==Sets);
        var result=new Casting[Sets*PerSet];
        int vertices=0,indices=0;
        for(int gate=0;gate<Sets;gate++){
            Need(src.ReadInt32()==PerSet);
            V[] badges=new V[4];
            for(int i=0;i<PerSet;i++){
                int part=src.ReadInt32(),sheet=src.ReadInt32(),n=src.ReadInt32(),k=src.ReadInt32();
                Need(sheet==(i<16?0:i<20?1:2)&&part==(i<20?i:i-4));
                Need(n>=3&&n<=7500&&k>0&&k<6500&&(vertices+=n)<73000&&(indices+=k*3)<160000);
                V pivot=Vector();
                Need(pivot.LengthSquared()<4200&&pivot.Y>1);
                if(sheet==1)badges[part-16]=pivot;
                if(sheet==2)Need(pivot==badges[part-16]);
                var model=new LockPlate();
                model.Vertices.Capacity=n;model.Triangles.Capacity=k*3;
                for(int j=0;j<n;j++){
                    var point=Vector();var normal=Vector();var uv=new Vector2(src.ReadSingle(),src.ReadSingle());
                    Need(point.LengthSquared()<1200&&Abs(normal.LengthSquared()-1)<.01f&&uv.LengthSquared()<65536);
                    model.Vertices.Add(new(point,normal,uv));
                }
                for(int j=0;j<k*3;j++){
                    int v=src.ReadUInt16();
                    Need(v<n);model.Triangles.Add(v);
                }
                result[gate*PerSet+i]=new(gate,part,sheet,pivot,model);
            }
        }
        Need(zip.ReadByte()==-1);
        return result;
    }
}
internal readonly record struct PanelFlight(V Centre,Q Rotation,bool Shown);
internal readonly record struct Alarm(V Centre,Q Rotation,V Scale,bool Shown);
internal readonly struct Tear {
    internal const float Life=1.32f,FlashTime=.29f;
    internal readonly V X,Z,Origin;
    internal readonly float Along,Floor,Face;
    internal Tear(GateId gate,GroundMark strike,float shift){
        var m=Lever.Along(gate,0,0);
        bool west=gate==GateId.West;
        X=west?V.UnitZ:V.UnitX;
        Z=west?V.UnitX:V.UnitZ;
        Origin=new(m.X,0,-m.Z);
        var hit=new V(strike.X,0,-strike.Z)-Origin;
        Along=Math.Clamp(V.Dot(X,hit),-49.85f,49.85f);
        Face=V.Dot(Z,hit)>0?1:-1;
        Floor=Math.Clamp(shift,-50.25f,0);
    }
    internal PanelFlight Piece(Casting part,float seconds){
        if(!float.IsFinite(seconds)||seconds<0||seconds>=Life||Floor<=-49.99f)return default;
        int slot=part.Index;
        bool medal=slot>=16;
        bool top=!medal&&(slot&1)!=0;
        var centre=part.Pivot;
        float lateral=V.Dot(centre,X);
        float side=lateral-Along;
        // The shutters already run into a shaft. Split the rib welds in a
        // wave from the impact and let the surviving ends fall back into it.
        float gap=Abs(side);
        float push=1f/(1+gap*gap/780f);
        float t=Max(0,seconds-gap*.00163f);
        float t2=t*t;
        float variation=Sin(6.32f*slot+2.368f*slot+.49f);
        float toward=side>0?1:-1;
        float spread=MathF.CopySign(Min(6f,Abs(side)*.33f+2f),toward);
        float speed=(medal?39f:top?22.5f:15.8f)*(.42f+.58f*push)*(1f+.12f*variation);
        float friction=1f-Exp(-t*2.35f);
        float dx=Math.Clamp(lateral+spread*friction*(medal?2.5f:1f),-44.6f,44.6f)-lateral;
        float lift=(medal?24f:top?15.8f:4.8f)*(.2f+.8f*push)+2.7f*variation;
        float depth=-Face*speed*friction*.72f;
        float down=(medal?81f:top?94f:86f)*t2;
        float y=Floor+lift*t-down;
        float roll=(medal?2.8f:.71f)*variation+(top?.16f:-.14f);
        float flip=-Face*(medal?4.1f:top?1.4f:1.95f)*(.67f+.33f*push);
        float turn=medal?1.74f:1.06f;
        var rotation=Q.Normalize(Q.CreateFromAxisAngle(V.UnitY,t*turn*variation)*
            Q.CreateFromAxisAngle(X,flip*t)*Q.CreateFromAxisAngle(Z,roll*t));
        V anchor=Origin+centre+X*dx+Z*depth+V.UnitY*y;
        return new(anchor,rotation,anchor.Y> -24f);
    }
    // A short armoured-surface flash, using only the local gate hit point.
    // Triggered once on a counted event, independent of weapon effects.
    internal Alarm Flare(int index,float seconds,bool destroyed){
        bool hot=index==0;
        float duration=(destroyed?.52f:FlashTime)*(hot?.46f:1f);
        if(index<0||index>15||!float.IsFinite(seconds)||seconds<0||seconds>=duration||Floor<=-49.99f)return default;
        float t=seconds/duration;
        float near=Face*(destroyed&&index%3==1?-1:1);
        float eye=Min(12.4f,Max(1,(50+Floor)*.57f));
        var anchor=Origin+X*Along+Z*near*6.86f+V.UnitY*eye;
        float power=destroyed?1.58f:.84f;
        if(hot){
            float span=(1-t*t)*power;
            return new(anchor,Q.Identity,new(1.9f*span,1.13f*span,1.9f*span),true);
        }
        float u=index*.6180339f;u-=MathF.Floor(u);
        float speed=power*(.7f+u*.55f);
        var velocity=speed*(X*(19.3f*Cos(index*2.4f))+Z*near*(8+19*u)+V.UnitY*(6f+23*Sin(index*1.38f)));
        V centre=anchor+velocity*seconds-44f*seconds*seconds*V.UnitY;
        if(centre.Y<.15f)return default;
        V forward=V.Normalize(velocity-88*seconds*V.UnitY);
        V axis=V.Cross(V.UnitZ,forward);
        var rotation=axis.LengthSquared()<.000001f?Q.Identity:
            Q.CreateFromAxisAngle(V.Normalize(axis),Acos(Math.Clamp(forward.Z,-1,1)));
        float r=.084f*power*(1-t*.89f);
        return new(centre,rotation,new(r,r,1.90f*power*(1-t)),true);
    }
}
