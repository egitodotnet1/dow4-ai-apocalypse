using System;
using static System.Math;

namespace Princeps.Field;

// Short, original mechanical transients for the listener. The game supplies world weapon and impact audio.
public enum Cue { Rifle,Latch,Boot,Land,Plate,Las,Plasma,Bolt,Chain,Slide,Burst,Grip,LeftBoot,Armour,Impact,Seat,Action,
    Guide,DrawBolt,Contact,Vent,Prime,Slam,Rack,Sidearm,Slash,Thrust }
public static class Foley
{
    public const int Rate=44100;
    public static float[] Render(Cue cue)
    {
        double duration=cue switch
        {
            Cue.Rifle=>1.23,Cue.Plasma=>.69,Cue.Latch=>.16,Cue.Plate=>.47,Cue.Grip=>.34,
            Cue.Boot or Cue.LeftBoot=>.235,Cue.Chain=>.762,Cue.Slide=>.64,Cue.Bolt=>.71,
            Cue.Burst=>.357,Cue.Land=>.43,Cue.Armour=>.333,Cue.Impact=>.102,Cue.Seat=>.221,Cue.Action=>.171,
            Cue.Guide=>.108,Cue.DrawBolt=>.296,Cue.Contact=>.154,Cue.Vent=>.42,Cue.Prime=>.377,
            Cue.Slam=>.343,Cue.Rack=>.314,Cue.Sidearm=>.68,Cue.Slash=>.281,Cue.Thrust=>.319,_=>.36
        };
        var rng=new Random(71227+31*(int)cue);
        var data=new float[(int)(Rate*duration)];
        double low=0,mid=0,hiss=0,previous=0,peak=.001,dc=0;
        for(int i=0;i<data.Length;i++)
        {
            double t=(double)i/Rate;
            double x=rng.NextDouble()*2-1;
            low+=.023*(x-low);mid+=.183*(x-mid);hiss+=.56*(x-hiss);
            double Cycle(double f)=>Sin(2*PI*f*t);
            double D(double k)=>Exp(-k*t);
            double Tail(double start,double k)=>t>=start?Exp(-k*(t-start)):0;
            double Slap(double d,double f)=>(mid*1.58+.29*(hiss-mid))*Tail(d,f);
            double Air(double center,double width)=>Exp(-(t-center)*(t-center)/(width*width));
            double y=cue switch
            {
                Cue.Rifle=>(mid*1.92+x*.43)*D(49)+(low*4.1+.68*Cycle(109/(1+t*1.72)))*D(10)
                    +(x-mid)*D(308)*1.09+mid*D(5.7)*.19+low*D(3.9)
                    +.52*Slap(.031,34)+.32*Slap(.079,20)+.11*Slap(.154,14)
                    +.41*Slap(.188,97)+.45*Slap(.292,134)+.22*Slap(.315,185)
                    +.33*Cycle(68)*D(18),
                Cue.Latch=>(mid*.62+x*.19+Cycle(1720)*.13)*D(91)+
                    (mid*.72+Cycle(780)*.07)*Tail(.041,83),
                Cue.Boot or Cue.LeftBoot=>(mid*.38+low*2.32+Cycle(cue==Cue.Boot?131:119)*.089)*D(37)
                    +(x*.045+mid*.23)*Air(.056,.045)+Slap(.092,56)*.096,
                Cue.Armour=>(low*3.66+Cycle(77)*.43)*D(18)+Slap(.025,71)*.43+.22*Slap(.065,42)
                    +(Cycle(1670)*.065+Cycle(911)*.071)*Tail(.034,24),
                Cue.Land=>(low*3.2+mid*.26+Cycle(89)*.28)*D(18)+Slap(.085,33)*.16,
                Cue.Impact=>((x-mid)*.31+Cycle(1854)*.18)*D(132)+Slap(.014,121)*.36+Cycle(536)*D(73)*.19,
                Cue.Seat=>(low*2.9+Cycle(128)*.39+mid*.49)*D(41)+Slap(.018,101)*.72+
                    (Cycle(927)*.115+.19*x)*Tail(.047,63),
                Cue.Action=>(mid*.24+(hiss-mid)*.62)*Air(.037,.034)+Slap(.052,87)*.38+
                    (Cycle(344)*.128+(x-hiss)*.51)*Tail(.082,55),
                // A light scrape on the guide, then the weight of the
                // corresponding action. Draw and return are a single event.
                Cue.Guide=>(mid*.66+(x-hiss)*.24)*Air(.039,.021)+Slap(.079,138)*.46,
                Cue.DrawBolt=>.36*Slap(0,69)+(hiss-mid)*Air(.051,.041)+Slap(.078,81)*.56+
                    (mid*1.3+low*2.38+.45*x+.19*Cycle(447))*Tail(.216,46)+.36*Slap(.237,109),
                Cue.Contact=>Slap(0,72)*.58+(.36*Cycle(302)+mid*.76)*D(57)+
                    (.26*(x-mid)+.163*Cycle(2233))*Tail(.023,92),
                Cue.Vent=>Slap(0,98)*.75+((x-hiss)*.19+(hiss-mid)*.71)*Air(.118,.102)+
                    .42*Slap(.217,44)+low*Air(.262,.056),
                Cue.Prime=>.62*Slap(0,66)+(x*.05+hiss*.14+.108*Cycle(343+680*t))*Air(.114,.096)+
                    (low*1.71+Cycle(162)*.21)*Tail(.205,25),
                Cue.Slam=>(low*5.7+mid*1.3+.52*Cycle(93))*D(28)+Slap(.021,84)+
                    (.35*Cycle(323)+.32*(x-hiss))*Tail(.048,34)+.18*Slap(.124,67),
                Cue.Rack=>(low*1.52+mid)*D(28)+.73*Slap(.067,62)+
                    (1.1*mid+.21*x)*Air(.117,.024)+(low*3.51+mid+.36*Cycle(119))*Tail(.195,32)+
                    .66*Slap(.219,81),
                Cue.Plate=>(Cycle(1876)*.14+Cycle(3021)*.085+Cycle(722)*.19)*D(10)+x*.19*D(36),
                Cue.Las=>(hiss*.67+mid*1.6)*D(62)+Cycle(2590/(1+18*t))*.53*D(25)+
                    (Cycle(249)*.22+low*2)*D(19)+Slap(.021,21)*.28,
                Cue.Plasma=>(mid*1.35+low*2.7+Cycle(117/(1+t*2))*.45)*D(11)+
                    (hiss*1.7+Cycle(1557/(1+t*7))*.32)*D(25)+
                    (low*.76+mid*.62)*Air(.125,.085)+Slap(.163,15)*.19,
                Cue.Bolt=>(x*.63+mid*1.8)*D(97)+(low*4+Cycle(126/(1+t*3.3))*.73)*D(15)+
                    .72*Slap(.041,58)+.47*Slap(.115,29)+.38*Slap(.151,130),
                Cue.Chain=>(low*2.2+mid*.92+.21*Cycle(126+34*Air(.16,.21))+.082*Cycle(381))*
                    (.49+.51*Abs(Cycle(61+17*Air(.26,.18))))*Air(.271,.236)+
                    (hiss-mid)*Air(.244,.17)*.35+Slap(.012,61)*.55+.45*Slap(.529,35),
                Cue.Slide=>(mid*.86+low*1.75+.16*hiss)*Air(.19,.26)*(.91+.09*Cycle(19))+.28*Slap(.032,54),
                Cue.Burst=>(low*3+mid*.8+(hiss-mid)*.23)*Air(.095,.077)+Slap(.152,39)*.28,
                Cue.Sidearm=>(mid*1.91+1.22*x)*D(86)+(low*3.6+.43*Cycle(178/(1+t*3.2)))*D(17)+
                    .41*Slap(.043,76)+.31*Slap(.086,50)+(hiss*.089+low*.71)*Tail(.11,10),
                Cue.Slash=>(mid*.91+(hiss-mid)*.42+low*1.18)*Air(.114,.064)+.132*Slap(.04,64),
                Cue.Thrust=>(low*2.49+mid*.96+hiss*.19)*Air(.196,.06)+.196*Slap(.048,46),
                Cue.Grip=>.28*Slap(.004,47)+.65*Slap(.073,93)+
                    (.26*Cycle(468)+low*1.89)*Tail(.078,24)+mid*.43*Air(.14,.089),
                _=>throw new ArgumentOutOfRangeException()
            };
            double saturated=Tanh(y);
            dc=saturated-previous+.992*dc;previous=saturated;
            data[i]=(float)(dc*Min(1,t*3100)*Min(1,(data.Length-1-i)/670.0));
            peak=Max(peak,Abs(data[i]));
        }
        for(int i=0;i<data.Length;i++) data[i]*=(float)(.89/peak);
        return data;
    }
}
