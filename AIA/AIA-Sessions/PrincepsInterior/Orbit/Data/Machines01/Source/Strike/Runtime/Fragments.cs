using System;
using System.Numerics;
using static System.Numerics.Vector3;
using static System.MathF;

namespace Princeps.Transit;

internal sealed partial class StrikeDisplay
{
    static float Sample(ref uint state)
    {
        state=unchecked(1664525*state+1013904223);
        return (state>>8)*(1f/16777216f);
    }
    static Vector3 Axis(Vector3 v,Vector3 fallback)=>v.LengthSquared()>.000001f ? Normalize(v) : fallback;
    static int Page(int first,int size,float age)=>first+Math.Clamp((int)(age*size),0,size-1);

    void Muzzle(in Pulse p)
    {
        var t=p.Age;
        var large=p.Gun is 1 or 2 or 3;
        float cycle=t/(large?.118f:.061f);
        float size=p.Scale;
        var origin=p.Origin;
        uint state=p.Noise;
        float a=Sample(ref state)*Tau;
        if(cycle<1)
        {
            float r=Min((1-cycle*.77f)*size*1.32f,Distance(eye,origin)*.21f);
            float reach=Min(p.Range,r*2);
            int face=p.Ork ? Page(3,4,cycle) : p.Gun==4 ? Page(7,4,cycle) : Page(0,3,cycle);
            var u=right*Cos(a)+up*Sin(a);
            var v=up*Cos(a)-right*Sin(a);
            Card(p,Signs.Muzzle,face,origin+p.Dir*(reach*.25f),u*r,v*r);
            var side=Cross(p.Dir,Axis(origin-eye,forward));
            float width=side.Length();
            if(width>.26f && reach>.07f)
            {
                Card(p,Signs.Muzzle,large?11:16,origin+p.Dir*(reach*.49f),
                    p.Dir*(reach*.49f),side*(r*.60f));
            }
        }
        if(!large || t>.58f)return;
        // The pale puff separates from the muzzle as the gun recoils.
        float q=t/.58f;
        var centre=origin+p.Dir*Min(p.Range,size*(.22f+q*.84f))+UnitY*(.56f*q);
        float cloud=Min(size*(.44f+q*1.38f),Distance(eye,centre)*.14f);
        Card(p,Signs.Muzzle,Page(48,31,q),centre,right*cloud,up*(cloud*.5f));
    }

    void Flight(in Pulse p)
    {
        // The game has already resolved the discharge. Fade a short streak
        // at the resolved point immediately, without inventing travel time.
        float fade=1-p.Age/(p.Gun==0?.066f:.053f);
        if(fade<=0 || p.Range<2)return;
        var beam=p.Dir;
        var across=Cross(beam,Axis(p.Point-eye,forward));
        if(across.LengthSquared()<.0012f)return;
        float width=(.054f+.067f*p.Scale)*fade;
        float half=Min(p.Range*.48f,(p.Gun==0?76:18)*fade);
        var at=p.Point-beam*(half+.035f);
        int tile=p.Ork ? Page(125,4,1-fade) : p.Gun==0 ? 15 : 14;
        Card(p,Signs.Path,tile,at,beam*half,Normalize(across)*width);
    }

    void Contact(in Pulse p)
    {
        bool armour=p.Kind is ImpactKind.Metal or ImpactKind.Track;
        bool dirt=p.Kind is ImpactKind.Earth or ImpactKind.Track;
        bool rocket=p.Gun==1;
        float t=p.Age,s=p.Scale,u=t/p.Life;
        var at=p.Point+p.Normal*.06f;
        float size=Min(s,Distance(eye,at)*.065f);
        float hot=t/(.047f+.087f*s);
        if(hot<1)
        {
            float w=size*(armour ? 1.36f : .92f)*(1-hot*.82f);
            Card(p,Signs.Hit,Page(7,4,hot),at,right*w,up*w);
        }
        if(armour || p.Kind==ImpactKind.Stone)Bounce(p,at,size,armour);
        if(rocket || p.Gun is 2 or 3)
        {
            float life=t/(rocket ? .78f : .49f);
            if(life<1)
            {
                float w=size*(rocket ? 2.24f : 1.35f)*(1+.45f*life);
                var flame=at+UnitY*(w*life*.68f)+p.Normal*(w*.22f);
                Card(p,Signs.Hit,Page(79,42,life),flame,right*w,up*w);
            }
        }
        var sky=Axis(UnitY+up*.18f,up);
        if(dirt)
        {
            // The surface plume stays upright as the player banks or changes camera.
            var lateral=Axis(Cross(sky,Axis(at-eye,forward)),right);
            float q=t/(p.Life*.73f);
            if(q<1)
            {
                float spread=size*(1.51f+q*1.43f);
                if(armour)spread*=.61f;
                var lift=sky*(spread*.355f);
                Card(p,Signs.Hit,Page(17,31,q),at+lift,lateral*spread,sky*(spread*.5f));
                if(!armour && size>.65f && q<.29f)
                {
                    float column=size*(.84f+1.3f*q);
                    Card(p,Signs.Hit,Page(121,4,q/.29f),at+sky*(column*.78f),lateral*column*.58f,sky*column*1.16f);
                }
            }
        }
        float age=t/p.Life;
        float cloud=size*(.66f+2.14f*age)*(armour?.69f:1);
        var centre=at+UnitY*(u*size*1.48f)+p.Normal*size*(.3f+u*.48f);
        Card(p,Signs.Hit,Page(48,31,age),centre,right*cloud,up*cloud*.5f);
    }

    void Bounce(in Pulse p,Vector3 at,float size,bool steel)
    {
        float clock=p.Age;
        if(clock>.51f || size<.04f)return;
        uint random=p.Noise;
        var n=p.Normal;
        var u=Axis(Cross(n,Abs(n.Y)<.89f?UnitY:UnitX),right);
        var v=Cross(n,u);
        var reflect=Reflect(p.Dir,n);
        int count=steel ? p.Gun is 1 or 2 or 3 ? 11 : 4 : 3;
        for(int i=0;i<count;i++)
        {
            float a=Sample(ref random)*Tau;
            float speed=(4.6f+Sample(ref random)*12.2f)*Sqrt(size);
            float travel=(.12f+.33f*Sample(ref random))*(steel?1:.71f);
            float width=.022f+.021f*Sample(ref random);
            float side=.26f+Sample(ref random);
            if(clock>=travel)continue;
            var initial=Normalize(reflect*.48f+n*.53f+(u*Cos(a)+v*Sin(a))*side)*speed;
            float t=clock+.009f;
            var pos=at+initial*t-UnitY*(4.905f*t*t);
            var line=initial-UnitY*(9.81f*t);
            if(Dot(pos-p.Point,n)<.02f)continue;
            var across=Axis(Cross(line,Axis(pos-eye,forward)),right);
            float fade=1-clock/travel;
            Card(p,Signs.Hit,13,pos,across*(width*fade),line*(.013f*fade));
        }
    }
}
