using System;
using System.Numerics;
using Princeps.Field;
using static Princeps.Sunreach.Footways;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Princeps.Sunreach;

// A gap between two walk cells could be a low obstruction, a window,
// the edge of the city, or the same deck viewed through a floor. A jump
// needs a real low face, support at both ends and room for the whole suit.
internal sealed partial class Motor : ILipRoute
{
    const float Stride=.049f;
    const float Apron=.083f;
    internal int Routes,Starts,ClearTrips,PeopleWait;

    int SiteAt(Vector3 point,float level,float span,float height)
    {
        int index=Map.Near(Pixel(point.X/Scale),Pixel(point.Z/Scale),level/Scale,span/Scale);
        return index!=0&&Map[index].Able(height)?index:0;
    }
    bool Room(Vector3 basePoint,float top,float height,float width)
    {
        float start=basePoint.Y+width+Apron;
        float end=top+height-width;
        if(end<=start)return false;
        var from=new Vector3(basePoint.X,start,basePoint.Z);
        return Hull.Trace(from,UnitY,end-start,width)>=end-start-.0002f;
    }

    // Overlapping spheres conservatively bound the torso at every point
    // of the horizontal pass. A contact at either end invalidates the route.
    bool Across(Vector3 from,Vector3 to,float height,float radius)
    {
        float length=Distance(from,to);
        if(length<.03f)return false;
        var axis=(to-from)/length;
        float span=height-2*radius;
        int steps=Math.Max(2,(int)Ceiling(span/.19f));
        float pad=Sqrt(radius*radius+.25f*span*span/(steps*steps));
        for(int i=0;i<=steps;i++)
        {
            var origin=from+UnitY*(radius+span*(i/(float)steps));
            if(Hull.Trace(origin,axis,length,pad)<length-.0002f)return false;
        }
        return true;
    }

    // Return the highest solid along a narrow vertical pencil. The ceiling,
    // if any, is checked separately. A missing face never produces a foothold.
    bool Cap(Vector3 point,float lift,out float y)
    {
        const float pad=.048f;
        float reach=lift+1.12f;
        float length=Hull.Trace(point+UnitY*lift,-UnitY,reach,pad);
        y=point.Y+lift-length-pad;
        return length<reach&&float.IsFinite(y);
    }

    public bool ClearStep(Vector3 a,Vector3 b,float height)
    {
        if(!OnDeck||!Priest.Allows(a,b))return false;
        if(People!=null&&!People(a,b-a,height)){PeopleWait++;return false;}
        return true;
    }

    public bool Lip(Vector3 from,Vector3 dir,float height,float radius,float rise,out LipRoute route)
    {
        route=default;
        if(!OnDeck||Hull==null||!float.IsFinite(height+radius+rise+from.LengthSquared()+dir.LengthSquared())||
           Abs(dir.Y)>.0001f||Abs(dir.LengthSquared()-1)>.001f)return false;
        int here=SiteAt(from,from.Y,.145f,height);
        if(here==0)return false;
        Routes++;
        // Limit the reach of the hands to the near edge of the approach.
        int first=0,id=here;
        for(int k=1;k<=20;k++)
        {
            Vector3 cur=(from+dir*(k*Stride))/Scale;
            if(!Map.Step(ref cur,id,height,out var after)){first=k;break;}
            id=after;
        }
        if(first==0)return false;
        Starts++;
        Vector3 right=Cross(UnitY,dir);
        float front=0,stats=0,span=0,top=from.Y;
        float r=Max(Radius,Min(.367f,radius*.83f));
        float previous=0;
        bool found=false;
        for(int k=1;k<=49;k++)
        {
            float x=Stride*k;
            Vector3 sample=from+dir*x;
            // Sampling ahead of the first lost walk cell includes the
            // safety border around an obstruction in the navigation data.
            if((k&1)!=0)
            {
                bool hit=Cap(sample,rise+.23f,out float y);
                if(!hit||y<from.Y-1.01f)
                {
                    span+=2*Stride;
                    if(span>.394f)return false;
                }
                else
                {
                    span=0;
                    float level=y-from.Y;
                    if(level>rise+.004f)return false;
                    if(level>.19f&&level-previous>.082f)
                    {
                        if(!found)front=x;
                        found=true;
                    }
                    if(level>stats)stats=level;
                    previous=level;
                    top=Max(top,y);
                }
                if(!found&&x>1.22f)return false;
            }
            if(!found||stats<.22f||front>1.205f||x<front+r+.075f||k<=first+3||span>0)continue;
            int landing=SiteAt(sample,from.Y,Max(rise,1),height);
            if(landing==0)continue;
            sample.Y=Map.Ground(sample/Scale,landing)*Scale;
            float delta=sample.Y-from.Y;
            if(delta>rise||delta<-.93f||sample.Y>top+.138f)continue;
            bool firm=true;
            for(int i=-1;i<=1;i++)
            {
                var toe=sample+right*(i*.145f)+dir*.086f;
                if(SiteAt(toe,sample.Y,.13f,height)==0){firm=false;break;}
            }
            if(!firm||!Cap(sample,.215f,out float h)||Abs(h-sample.Y)>.116f)continue;
            float crest=Max(top,sample.Y)+.139f;
            if(!Room(from,crest,height,r))return false;
            if(!Room(sample,crest,height,r))continue;
            var start=new Vector3(from.X,crest,from.Z);
            var end=new Vector3(sample.X,crest,sample.Z);
            if(!Across(start,end,height,r))return false;
            // Conservatively clear nearby people over the entire move before
            // starting. Check their motion again for each real substep.
            var prev=from;
            for(int i=1;i<=k;i++)
            {
                Vector3 next=Lerp(from,sample,i/(float)k);
                if(!ClearStep(prev,next,height))return false;
                prev=next;
            }
            route=new LipRoute(sample,front,top,crest);
            ClearTrips++;
            return true;
        }
        return false;
    }
}
