// Generated from the local terrain and its two uncompressed linear data files.
using System;
using System.Security.Cryptography;

namespace NorthVandea;

internal static class SnowData
{
    public const int Tile=2048, Mask=1024;
    public const float Repeats=235.3198190769f;
    public const float Albedo=0.69f, Normal=0.89f, Smoothness=0.4f;
    private const string TileHash="3F1153FF568FFB3FD75AF8AEED8C4DB1B4220786B4D51742A5DC3C27F85E9718";
    private const string MaskHash="D4ADAE73E5F192BA53AB47B2A3ABECD81264138A6CF8862A6FE3BBFDAC897C53";

    private static bool Valid(byte[] pixels,int size,string expected) =>
        pixels!=null && pixels.Length==4*((4*size*size-1)/3) &&
        Convert.ToHexString(SHA256.HashData(pixels))==expected;

    public static bool Matches(string entry,string geometry,byte[] tile,byte[] mask) =>
        entry==Survey.Map && geometry==Survey.Geometry &&
        Valid(tile,Tile,TileHash) && Valid(mask,Mask,MaskHash);
}
