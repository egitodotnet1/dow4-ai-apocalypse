// Fitted from the owner’s retained machine clips. Rebuild with Tools/breech.py.
using System;

namespace Princeps.Transit;

internal static class Stroke
{
    static readonly ushort[] HeavyKeys =
    {
        0,2985,5388,7239,8576,9439,9886,10000,10000,10000,10000,10000,
        9999,9995,9985,9968,9942,9905,9857,9796,9721,9632,9528,9408,
        9273,9123,8958,8778,8583,8374,8151,7916,7669,7410,7142,6865,
        6580,6288,5991,5690,5386,5080,4773,4468,4165,3866,3571,3282,
        3001,2728,2464,2211,1970,1741,1524,1322,1134,961,803,660,
        533,421,324,241,173,118,76,44,23,10,3,0,
    };
    internal static float Heavy(float seconds) => At(HeavyKeys,seconds*36f);

    static readonly ushort[] CoaxKeys =
    {
        0,6821,10000,7429,5323,3814,2733,1958,1403,1005,720,516,
        370,0,
    };
    internal static float Coax(float seconds) => At(CoaxKeys,seconds*60f);

    static readonly ushort[] SiegeKeys =
    {
        0,3425,6065,7969,9201,9838,10000,10000,10000,10000,10000,9998,
        9988,9967,9931,9876,9799,9699,9575,9424,9247,9044,8815,8561,
        8283,7983,7662,7322,6965,6594,6212,5821,5424,5024,4624,4226,
        3834,3451,3079,2720,2378,2055,1752,1471,1214,982,776,596,
        442,314,212,132,75,36,13,0,
    };
    internal static float Siege(float seconds) => At(SiegeKeys,seconds*36f);

    static readonly ushort[] BurstaKeys =
    {
        0,4656,10000,9281,7712,6034,4446,3009,1785,834,219,0,
    };
    internal static float Bursta(float seconds) => At(BurstaKeys,seconds*30f);

    static float At(ushort[] values,float frame)
    {
        if (frame<0 || frame>=values.Length-1) return 0;
        int i=(int)frame;
        return (values[i]+(values[i+1]-values[i])*(frame-i))*.0001f;
    }
}
