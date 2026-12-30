using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace Princeps.Field;

// Positions below are in millimetres from the centre of the new cabin deck.
// Separate renderers keep each section inside the 16-bit vertex limit.
public sealed partial class Furniture
{
    public int CabinSection {get;private set;}=-1;
    public static Furniture Hold(int section)
    {
        var f=new Furniture(Weapon.Vehicle){CabinSection=section};
        f.Palette[0]=new("Pitted hull green",67,79,70,.59f,.42f);
        f.Palette[1]=new("Rubbed steel",144,149,142,.73f,.55f);
        f.Palette[2]=new("Manganese black",32,37,35,.46f,.39f);
        f.Palette[3]=new("Brass tread",178,134,67,.64f,.54f);
        f.Palette[4]=new("Caged lamp",184,228,216,.1f,.67f);
        f.Palette[5]=new("Stitched hide",113,48,36,.22f,.31f);
        switch(section)
        {
            case 0: f.DeckPlating();break;
            case 1: f.PortBench(-1);break;
            case 2: f.PortBench(1);break;
            case 3: f.Access(1);break;
            case 4: f.Access(-1);break;
            case 5: f.PipeWork();break;
            default:throw new ArgumentOutOfRangeException(nameof(section));
        }
        if(f.Points.Count is <72 or >=64000)throw new InvalidOperationException("Cabin part count");
        return f;
    }
    void PlateAt(float x,float y,float z,float w,float h,float d,int metal,Quaternion rotation=default)
        =>Panel(new(x,y,z),new(w,h,d),rotation==default?Quaternion.Identity:rotation,metal);
    static Quaternion Twist(Vector3 axis,float degrees)=>Quaternion.CreateFromAxisAngle(axis,degrees*Runner.Rad);
    void Fastener(Vector3 spot,Quaternion axis,float radius,int metal=1)
    {
        float r=radius;
        Revolve(spot,axis,6,(-.49f*r,.01f*r,metal),(-.49f*r,.72f*r,metal),
            (-.34f*r,r,0),(.18f*r,r,2));
    }
    void Tube(Vector3 a,Vector3 b,float r,int metal,int edges=10)
    {
        var delta=b-a;
        var axis=Normalize(delta);
        var turn=axis.Z<-.99998f?Twist(UnitY,180):
            Quaternion.Normalize(new Quaternion(Cross(UnitZ,axis),1+axis.Z));
        float e=delta.Length()*.5f;
        Revolve((a+b)*.5f,turn,edges,(-e,.25f,metal),(-e,r,metal),(e,r,metal),(e,.25f,metal));
    }
    void DeckPlating()
    {
        PlateAt(0,-34,0,3310,46,5570,2);
        PlateAt(0,1954,0,3320,27,5580,2);
        for(int k=-4;k<=4;k++)
        {
            int z=k*600;
            for(int side=-1;side<=1;side+=2)
            {
                PlateAt(side*971,-9,z,1241,18,591,0);
                PlateAt(side*728,1,z,7,6,585,3);
                PlateAt(side*746,1,z,15,6,585,2);
                PlateAt(side*976,1929,z,1245,40,589,0);
                PlateAt(side*352,1920,z,23,34,598,1);
                for(int a=-1;a<=1;a+=2)
                    Fastener(new(side*421,0,z+a*241),Twist(UnitX,90),15);
            }
            PlateAt(0,-11,z,667,17,581,2);
            PlateAt(0,1926,z,660,42,590,0);
            for(int j=-5;j<=5;j++)
            {
                float y=z+50*j;
                PlateAt(0,0,y,620,8,21,0);
                PlateAt(0,3,y-10,620,5,2,1);
            }
            foreach(int side in new[]{-1,1})
            {
                PlateAt(side*321,2,z,38,12,578,0);
                PlateAt(side*300,4,z,6,6,578,1);
                PlateAt(side*748,1888,z+292,1485,48,41,2);
                PlateAt(side*752,1860,z+292,1498,11,68,1);
            }
        }
        for(int s=-1;s<=1;s+=2)
        {
            var spin=Twist(UnitY,s*32);
            for(int k=-7;k<=7;k++)
            {
                PlateAt(s*885,1,k*351,185,10,306,2);
                for(int t=-1;t<=1;t++)
                    PlateAt(s*885,7,k*351+t*91,153,4,39,3,spin);
            }
        }
    }
    void PortBench(int s)
    {
        var face=Twist(UnitY,s*90);
        // Hull liner, continuous lower sill and recessed window shutters.
        PlateAt(1633*s,959,0,51,1924,5550,2);
        PlateAt(1482*s,145,0,272,274,5460,0);
        PlateAt(1489*s,1712,0,294,172,5454,0,Twist(UnitZ,-s*33));
        for(int i=-2;i<=2;i++)
        {
            int z=i*1000;
            PlateAt(1588*s,949,z,58,1530,973,0);
            PlateAt(1545*s,1421,z,37,318,828,1);
            PlateAt(1521*s,1421,z,29,297,804,2);
            PlateAt(1508*s,1421,z,24,242,754,0);
            for(int j=-3;j<=3;j++)
            {
                PlateAt(1488*s,1421+j*30,z,18,22,672,2,Twist(UnitZ,s*15));
                PlateAt(1476*s,1429+j*30,z,7,6,674,1);
            }
            for(int end=-1;end<=1;end+=2)
            {
                Fastener(new(1505*s,1421,z+end*373),face,22);
                PlateAt(1520*s,970,z+end*484,135,1443,47,2);
                PlateAt(1445*s,1080,z+end*481,41,1080,52,0);
                PlateAt(1422*s,1171,z+end*485,13,846,9,1);
            }
            // The forward port station is open for a guardsman.
            if(i==2 && s<0)
            {
                PlateAt(1556*s,805,z,68,774,807,2);
                PlateAt(1499*s,805,z,81,620,728,0);
                for(int k=-3;k<=3;k++) PlateAt(1453*s,814+k*72,z,18,51,607,5);
                continue;
            }
            // Steel seat pan and rolled leather cushions. Rails tie the seats to the sills.
            PlateAt(1265*s,389,z,587,65,898,2);
            PlateAt(1244*s,421,z,558,27,875,1);
            PlateAt(1253*s,459,z,521,68,841,5);
            PlateAt(1457*s,833,z,122,746,844,2,Twist(UnitZ,-s*5));
            PlateAt(1411*s,839,z,104,716,798,5,Twist(UnitZ,-s*5));
            for(int k=-2;k<=2;k++)
            {
                PlateAt(1355*s,834,z+149*k,58,637,130,5,Twist(UnitZ,-s*5));
                PlateAt(1239*s,495,z+149*k,414,26,137,5);
            }
            foreach(int end in new[]{-1,1})
            {
                PlateAt(1200*s,196,z+end*321,84,389,105,2,Twist(UnitZ,-s*21));
                PlateAt(1304*s,814,z+end*304,18,669,41,2,Twist(UnitZ,-s*5));
                PlateAt(1299*s,652,z+end*304,38,81,66,1);
                PlateAt(1274*s,652,z+end*304,13,55,41,2);
                PlateAt(1260*s,655,z+end*304,16,9,31,3);
                PlateAt(1276*s,534,z+end*304,217,51,44,2,Twist(UnitZ,s*25));
                Fastener(new(972*s,389,z+end*390),face,21);
            }
            PlateAt(s*1272,1194,z,114,58,776,2);
            PlateAt(s*1240,1193,z,65,25,579,0);
            PlateAt(s*1198,1190,z,14,12,291,4);
        }
    }
    void Access(int s)
    {
        var face=Twist(UnitY,s==1?0:180);
        PlateAt(0,931,s*2728,3290,1972,89,2);
        PlateAt(0,927,s*2675,3150,1917,55,0);
        foreach(int side in new[]{-1,1})
        {
            void Door(float x,float y,float z,float w,float h,float d,int col,Quaternion rotation=default)=>
                PlateAt(side*x,y,s*z,w,h,d,col,rotation);
            Door(1174,929,2629,693,1637,86,2);
            Door(1174,929,2573,624,1565,66,0);
            Door(1194,1380,2513,481,380,94,2);
            Door(1194,1380,2464,426,323,39,1);
            Door(1194,1380,2432,403,301,43,2);
            for(int j=-2;j<=2;j++)
                Door(1194,1380+j*45,2409,336,28,24,0);
            Door(1194,1397,2392,300,6,8,4);
            Door(1165,640,2513,524,871,45,2);
            for(int j=-1;j<=1;j++)
            {
                Door(1165,653+238*j,2471,482,211,63,0);
                Door(1165,648+238*j,2430,350,120,30,2);
                Door(1165,646+238*j,2407,279,56,19,1);
                Door(1165,646+238*j,2393,261,43,9,2);
                Door(1165,646+238*j,2375,234,26,29,0);
            }
            Door(785,852,2574,126,1682,195,2);
            Door(785,829,2469,104,1547,56,0);
            Door(750,819,2436,26,1497,22,1);
            Door(706,825,2511,18,1555,49,s==1?3:5);
            Door(378,884,2604,660,1687,125,0);
            Door(322,907,2528,569,1513,148,2);
            Door(322,900,2464,518,1461,74,0);
            Door(304,467,2404,459,486,45,2);
            Door(304,467,2374,424,442,52,0);
            for(int j=-3;j<=3;j++)Door(309,465+j*48,2342,329,27,25,2);
            Door(565,1095,2404,91,832,115,1);
            Door(553,1148,2327,76,663,70,2);
            for(int j=-1;j<=1;j++)
            {
                Door(652,868+j*622,2389,169,111,84,2);
                Door(639,869+j*622,2328,145,86,46,0);
                Fastener(new(639*side,869+j*622,2305*s),face,31);
            }
            Door(24,853,2429,38,1496,149,2);
            Door(32,865,2342,6,1487,29,1);
            Door(524,1694,2480,618,142,100,2,Twist(UnitZ,-side*16));
            Door(516,1661,2415,609,51,89,1,Twist(UnitZ,-side*16));
            Door(307,1354,2400,403,48,56,3,Twist(UnitZ,side*12));
            for(int j=0;j<5;j++)Door(150+j*68,1257+j*20,2402,42,125-j*9,43,3,Twist(UnitZ,side*15));
            Door(310,121,2290,592,122,124,2);
            for(int j=0;j<=5;j++)Door(88+90*j,124,2222,53,126,8,3,Twist(UnitZ,side*28));
        }
        PlateAt(0,1713,2401*s,712,186,112,2);
        PlateAt(0,1713,2334*s,601,112,33,1);
        PlateAt(0,1713,2309*s,536,67,26,s>0?4:5);
        for(int i=-4;i<=4;i++)PlateAt(i*55,1713,2290*s,12,116,17,2);
        Vector3 heart=new(0,965,2271*s);
        Revolve(heart,face,32,(-56,1,0),(-56,70,1),(-36,105,0),(-8,127,2),(73,127,2));
        Ring(heart,face,-39,218,47,5,40);
        for(int i=0;i<6;i++)
        {
            var q=Twist(UnitZ,i*60);
            var to=Transform(UnitY,q);
            Panel(heart+to*132-UnitZ*(39*s),new(23,148,30),q,1);
            Fastener(heart+to*44-UnitZ*(54*s),face,12);
        }
        Fastener(heart-UnitZ*(60*s),face,32,3);
    }
    void PipeWork()
    {
        foreach(int s in new[]{-1,1})
        {
            for(int k=0;k<4;k++)
            {
                float x=s*(992+92*k),y=1795-k*17;
                // Terminate the port bundle at a sealed return behind the standing passenger.
                bool end=s==-1;
                float last=end?1312:2597;
                Tube(new(x,y,-2597),new(x,y,last),37,k==1?3:k%2==0?2:0,12);
                if(end)
                {
                    Tube(new(x,y,last),new(x,1898,last),37,2,12);
                    Ring(new(x,y,last-42),Flat,0,43,37,1,12);
                }
                for(int i=-2;i<=(end?1:2);i++)
                    Ring(new(x,y,i*1050),Flat,0,43,37,1,12);
            }
            float hand=s*1017;
            Tube(new(hand,1689,-2277),new(hand,1689,s<0?1370:2277),24,1,14);
            if(s<0)Tube(new(hand,1678,1340),new(-1106,1850,1340),17,1);
            for(int k=-2;k<=2;k++)
            {
                float z=k*990;
                if(s>0 || k<2)
                {
                    Tube(new(hand,1678,z),new(s*1106,1850,z),17,1);
                    Tube(new(hand,1680,z-32),new(hand,1680,z-202),33,2);
                    Tube(new(hand,1693,z+101),new(hand,1440,z+101),14,3);
                    Tube(new(hand,1693,z+277),new(hand,1440,z+277),14,3);
                    Tube(new(hand,1440,z+91),new(hand,1440,z+287),1000*Bay.GrabRadius,2);
                }
                if(k==2 && s<0)continue;
                PlateAt(s*848,1883,z,285,88,666,2);
                PlateAt(s*848,1840,z,255,40,601,1);
                PlateAt(s*848,1819,z,199,24,542,4);
                for(int m=-2;m<=2;m++)PlateAt(s*848,1801,z+m*101,247,18,19,2);
            }
        }
    }
}
