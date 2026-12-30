// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Numerics;
namespace Demeisen.F30.Bore;

internal readonly record struct Plate(Vector3 Span,Vector3 Height);

// In the mirrored Unity world camera right and up point along the projected image axes.
// Bottom left is UV (0,0) in the AIA bank. No extra vertical flip at draw time.
internal static class Plane
{
    internal static Plate Orient(in Lobe part,Vector3 eye,Vector3 right,Vector3 up)
    {
        if(!(part.Radius>0 && float.IsFinite(part.Radius+part.HalfLength.LengthSquared()+part.Turn+
             eye.LengthSquared()+part.Position.LengthSquared()) &&
             MathF.Abs(right.LengthSquared()-1)<.0001f && MathF.Abs(up.LengthSquared()-1)<.0001f &&
             MathF.Abs(Vector3.Dot(right,up))<.0001f))throw new ArgumentException("Invalid surface basis");
        if(part.HalfLength.LengthSquared()>0)
        {
            var axis=Vector3.Normalize(part.HalfLength);
            var look=eye-part.Position;
            if(look.LengthSquared()<1e-12f)throw new ArgumentException("Camera inside muzzle");
            // Mirror the cross product once. An end-on view degenerates to the flash at the lip.
            var width=Vector3.Cross(Vector3.Normalize(look),axis);
            if(width.LengthSquared()<1e-12f)width=Vector3.Cross(up,axis);
            if(width.LengthSquared()<1e-12f)width=Vector3.Cross(right,axis);
            return new(part.HalfLength,part.Radius*Vector3.Normalize(width));
        }
        float a=part.Radius*MathF.Cos(part.Turn),b=part.Radius*MathF.Sin(part.Turn);
        return new(right*a+up*b,up*a-right*b);
    }

    // The studio samples RGB linearly as unorm. Only flash and hot gas have an authored
    // radial feather. Opaque alpha on additive sprites retains the RGB in the supplied sheet.
    internal static byte[] Map(Sheet source)
    {
        int kind=Array.IndexOf(Donors.Requested,source.Name);
        if(kind<0||source.Width<1||source.Height<1||source.Width>2048||source.Height>2048||
             source.Pixels.Length!=4*source.Width*source.Height)
            throw new ArgumentException("Invalid pressure map");
        var result=(byte[])source.Pixels.Clone();
        if(kind==(int)MaterialId.Steam||kind==(int)MaterialId.Smoke)return result;
        bool feather=kind==(int)MaterialId.Ring||kind==(int)MaterialId.Gas;
        for(int j=0;j<source.Height;j++)
        for(int i=0;i<source.Width;i++)
        {
            int n=(j*source.Width+i)*4;
            result[n+3]=255;
            if(!feather)continue;
            double x=(2*i+1)/(double)source.Width-1;
            double y=(2*j+1)/(double)source.Height-1;
            double q=Math.Clamp((x*x+y*y-.45)/.55,0,1);
            double value=1-q*q*(3-2*q);
            for(int c=0;c<3;c++)result[n+c]=(byte)Math.Round(value*source.Pixels[n+c]);
        }
        return result;
    }
}
