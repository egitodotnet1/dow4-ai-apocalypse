// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.Chaos;

// Supplement the existing authored arm tracks. Clock, release markers, iris and target stay authoritative.
internal sealed partial class OracleArms {
    static Vector3 Breathe(int palm,int field,float seconds){
        float f=Math.Clamp(seconds*Feathers.Rate,0,Feathers.Width-1);
        int j=(int)MathF.Min(f,Feathers.Width-2);
        int p=((palm*Feathers.Width+j)*Feathers.Channels+field)*3;
        int n=p+3*Feathers.Channels;
        var a=Feathers.Motion;
        return Vector3.Lerp(new Vector3(a[p],a[p+1],a[p+2]),
            new Vector3(a[n],a[n+1],a[n+2]),f-j)*(MathF.PI/18000f);
    }
    static float Slip(float x,float start,float end){
        var w=Math.Clamp((x-start)/(end-start),0,1);
        return w*w*(3-2*w);
    }
    static void Cant(Pose[] p,int j,Quaternion above,Vector3 axis){
        var v=p[j];
        var delta=Quaternion.CreateFromYawPitchRoll(axis.Y,axis.X,axis.Z);
        var q=Quaternion.Conjugate(above)*delta*above*v.Q;
        p[j]=new Pose(v.P,Quaternion.Normalize(q),v.S);
    }
    void WeightShift(Pose[] p){
        float active=0,release=1;
        for(int n=0;n<4;n++){
            var g=hands[n];
            if(g.Amount<=0)continue;
            active+=g.Amount;
            float lag=g.Time-g.Bind.Release;
            release=MathF.Min(release,Slip(MathF.Abs(lag),.068f,lag>0?.315f:.224f));
        }
        if(active<=0)return;
        float total=1/MathF.Max(1,active);
        Vector3 trunk=default,starboard=default,port=default,jaw=default;
        for(int n=0;n<4;n++){
            var g=hands[n];if(g.Amount<=0)continue;
            float mix=total*g.Amount;
            trunk+=Breathe(n,0,g.Time)*mix;
            starboard+=Breathe(n,1,g.Time)*mix;
            port+=Breathe(n,2,g.Time)*mix;
            jaw+=Breathe(n,3,g.Time)*mix;
        }
        var hip=Quaternion.Normalize(p[0].Q*p[1].Q);
        if(release>0)Cant(p,2,hip,trunk*release);
        var body=Quaternion.Normalize(hip*p[2].Q);
        Cant(p,19,Quaternion.Normalize(body*p[18].Q),starboard);
        Cant(p,45,Quaternion.Normalize(body*p[44].Q),port);
        Cant(p,99,body,jaw);
        if(release<=0)return;
        for(int n=0;n<4;n++){
            var g=hands[n];if(g.Amount<=0)continue;
            float w=release*g.Amount;
            int i=g.Bind.A,j=g.Bind.B,k=g.Bind.C;
            Cant(p,i,body,Breathe(n,4,g.Time)*w);
            var arm=Quaternion.Normalize(body*p[i].Q);
            Cant(p,j,arm,Breathe(n,5,g.Time)*w);
            Cant(p,k,Quaternion.Normalize(arm*p[j].Q),Breathe(n,6,g.Time)*w);
        }
    }
}
