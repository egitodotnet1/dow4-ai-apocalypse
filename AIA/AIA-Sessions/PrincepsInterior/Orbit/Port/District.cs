using System;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using Demeisen.F30.Rig;

namespace Princeps.Sunreach;

// Disk IO and decompression stay separate from the main-thread Unity uploads.
// Charter is compiled from the immutable private build and survey receipts.
internal sealed class District
{
    internal readonly Payload Body;
    internal readonly Parade Route;
    internal readonly Footways Map;
    internal readonly Screen Hull;
    internal readonly Works Water=new();
    internal readonly DeckFrame Frame;
    internal double Clock {get;private set;}
    internal static Vector3 Home=>new(19,78.772f,-12.56f);

    public District()
    {
        Body=new Payload(Charter.Base,Charter.Assembly);
        using var feet=Checked(Charter.Heels,Charter.Steps);
        Route=new Parade(Body.Skeleton,feet);
        Frame=new DeckFrame(Body.Skeleton);
        using var field=Checked(Charter.Floor,Charter.Cells);
        Map=new Footways(field);
        using var mesh=Checked(Charter.Mask,Charter.Faces);
        Hull=new Screen(mesh);
        Update(0);
    }

    internal static Stream Checked(string path,string receipt)
    {
        if(!Path.IsPathFullyQualified(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("City files must be local");
        var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,256*1024,FileOptions.SequentialScan);
        try
        {
            using var sha=SHA256.Create();
            if(!string.Equals(Convert.ToHexString(sha.ComputeHash(stream)),receipt,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Changed private geometry "+Path.GetFileName(path));
            stream.Position=0;
            return stream;
        }
        catch{stream.Dispose();throw;}
    }

    internal static Stream Enamel()=>Checked(Charter.Alloys,Charter.Pigment);
    internal static Stream Resonance()=>Checked(Charter.Sound,Charter.Pulses);
    internal static StreetFile Streets()=>new(Checked(Charter.City,Charter.Masonry));

    internal void Update(float dt)
    {
        if(!float.IsFinite(dt)||dt<0||dt>.4f)throw new ArgumentOutOfRangeException(nameof(dt));
        Clock+=dt;
        Route.Sample(Clock);
        Frame.Update(Route.Model,Route.Root,Hull);
        Water.Update(Route,Frame,Hull,Clock,dt);
    }

    internal Motor Join(Acolyte priest)=>new(Map,Hull,priest,Home,0);
}
