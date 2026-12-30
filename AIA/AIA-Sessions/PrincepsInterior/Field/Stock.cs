using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

public sealed partial class Runner
{
    // The stock retracts through the receiver collar. The butt returns to the
    // shoulder on aim and locks at full extension before the eye reaches glass.
    public const float ExitusTravel=.109f;
    float stockSlide;
    public float StockClosure=>Gun==Weapon.Sniper?Ease(stockSlide):0;
    public float StockStroke=>ExitusTravel*StockClosure;
    void FitStock(float dt)
    {
        if(Gun!=Weapon.Sniper){stockSlide=0;return;}
        float goal=Equipped?Math.Max(Math.Max(Run,Slide),Math.Max(Obstruction,Math.Max(DashWeight,Mantle))):1;
        if(Servicing)goal=Math.Max(goal,.52f*ActionParts.Raise);
        if(Aim>.025f || Kick>.012f || trigger>0)goal=0;
        stockSlide=Approach(stockSlide,goal,dt*(goal>stockSlide?4.8f:7.5f));
    }
}

public sealed partial class Furniture
{
    void Butt()
    {
        // The rear stays broad. The inner cheek slides into the throat under
        // the receiver instead of exposing a length of thin tube at full draw.
        var flat=Quaternion.Identity;
        Housing(0,5,7,(-334,17,9,20,4),(-325,24,0,44,6),(-309,30,-11,88,7),
            (-293,32,2,134,9),(-285,33,8,146,8),(-273,33,16,149,8),
            (-248,33,31,149,8),(-226,33,43,149,8),(-195,33,52,149,8),
            (-165,33,60,149,8),(-136,33,63,149,8),(-100,32,64,149,8),(-93,27,65,142,7));
        Housing(2,2,0,(-350,21,23,34,4),(-345,28,17,52,6),
            (-313,34,-14,136,7),(-305,35,-12,146,8),(-297,35,-5,146,8));
        Housing(7,7,1,(-307,35,-8,144,7),(-303,36,-3,146,7),(-299,35,0,143,7));
        // Raised slotted comb. Only the rear bosses protrude above the guides.
        Housing(7,5,1,(-285,21,155,163,3),(-281,24,155,165,3),(-203,24,155,165,3),
            (-147,24,156,166,3),(-112,24,157,166,3),(-107,19,156,164,3));
        for(int i=0;i<5;i++)Panel(new(0,152,-277+41*i),new(40,14,10),flat,0);
        Housing(0,0,7,(-103,25,71,138,6),(-94,26,72,138,6),(-82,26,72,138,6),(-33,23,73,137,7));
        foreach(int side in new[]{-1,1})
        {
            var axle=new Vector3(side*15,96,-97);
            Revolve(axle,flat,18,(-6,11,0),(5,12,7),(9,10,1),(37,10,7),(38,8,2));
            Relief(side,32,34.6f,5,0,(-274,136),(-287,128),(-292,39),(-253,51),
                (-210,65),(-149,74),(-108,80),(-108,136));
            Relief(side,32,35,0,7,(-337,18),(-314,-6),(-293,14),(-323,43));
            Fastener(side,34.7f,19,-321,5,true);
            Fastener(side,34.4f,132,-276,4.2f,true);
            Fastener(side,34.4f,132,-126,4.2f);
            // Rubber tread follows the sloping butt plate.
            for(int j=0;j<10;j++)Panel(new(side*9,41+j*9,-346+j*3.32f),
                new(17,4,5.1f),Quaternion.CreateFromAxisAngle(UnitX,.34f),2);
        }
    }
}
