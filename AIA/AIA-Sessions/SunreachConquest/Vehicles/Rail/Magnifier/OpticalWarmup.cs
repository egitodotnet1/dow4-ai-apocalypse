using System;
using System.IO;
using System.Numerics;

namespace Princeps.Transit;

// Pure managed worker. Runs all first-use math, texture transfer and geometry
// against a synthetic observer. No game clock, renderer, listener or native data.
internal static class OpticalWarmup
{
    internal static RailProjection Prepare(Func<string,Stream> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        RailProjection p;
        using(var input=load(RailBank.Key))p=new RailProjection(new RailBank(input));
        var storage=new byte[RailBank.Width*RailBank.Height*8];
        var z=Vector3.UnitZ;
        var y=Vector3.UnitY;
        var view=new RailExposurePose(0,default,z,y,-z*116,Quaternion.Identity,true);
        if(!p.Tick(view with{Age=-.001f},false)||p.Emitting||p.Bank.NewRound)
            throw new InvalidDataException("Pre-release light");
        void Prime(bool low,in RailExposurePose camera)
        {
            if(!p.Tick(camera,low)||!p.Emitting)throw new InvalidDataException("Empty exposure");
            int size=p.Plate?RailBank.Width*RailBank.Height:RailField.Full;
            p.Paint(storage.AsSpan(0,size*8));
            if(p.Magnified)p.PaintFine(storage.AsSpan(0,RailLens.Bytes));
            RailProjection.RGB(p.Bank.PortPixels,storage.AsSpan(0,4*RailBank.PortWidth*RailBank.PortHeight));
            RailProjection.RGB(p.Bank.ReflectionPixels,storage.AsSpan(0,4*RailBank.StripLength));
            var point=p.Point(1,1);
            var uv=RailProjection.UV(p.Plate,1,1);
            var basis=RailProjection.Basis(camera);
            if(!float.IsFinite(point.LengthSquared()+uv.LengthSquared()+basis.LengthSquared()))
                throw new InvalidDataException("Invalid optical frame");
            if(!p.Tick(camera,low)||p.Repaint||p.Moved)throw new InvalidDataException("Unstable light");
        }
        Prime(false,view);
        Prime(true,view with{Age=.036f,VerticalFov=29});
        Prime(false,view with{Eye=-125*Vector3.UnitX,View=Quaternion.CreateFromAxisAngle(y,MathF.PI/2),
            OrthoHeight=58,Age=.282f});
        p.Clear();
        return p;
    }
}
