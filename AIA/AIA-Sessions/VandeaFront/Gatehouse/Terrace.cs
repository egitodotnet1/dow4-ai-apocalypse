// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Hidden sampling tiles only. The visible rampart and its steel walk already exist.
// Do not flatten the road below or move the neighbouring gun emplacements.
using System;
using System.IO;
namespace NorthVandea;
internal static class Terrace {
    internal static int Fit(float[] pixels,float low,float span) {
        const int n=TileSurface.Size,c=n/2;
        const float pitch=WallSurface.Pitch;
        if(!(pixels?.Length==n*n&&low<=0&&float.IsFinite(low)&&float.IsFinite(span)&&span+low>=Gallery.Up))
            throw new InvalidDataException("Terrace surface");
        float value=(Gallery.Up-low)*.5f/span;
        Span<int> write=stackalloc int[768];
        int count=0;
        for(int k=0;k<2;k++){
            var gate=(GateId)k;
            int begin=count;
            var (x,z)=Gallery.Point(gate,Gallery.Depth,Gallery.Across);
            int u=(int)Math.Round(x/pitch),v=(int)Math.Round(z/pitch);
            for(int j=v-13;j<=v+13;j++)for(int i=u-13;i<=u+13;i++){
                if(!Gallery.Covers(gate,i*pitch,j*pitch))continue;
                int cell=(c-j)*n+c+i;
                float h=low+2*span*pixels[cell];
                if(!(h>=-1.1f&&h<=Gallery.Up+.004f)||count==write.Length)
                    throw new InvalidDataException("Terrace intersects an unrelated structure");
                if(h<Gallery.Up-.0001f)write[count++]=cell;
            }
            if(count-begin<120||count-begin>350)throw new InvalidDataException("Terrace plate alignment");
        }
        for(int i=0;i<count;i++)pixels[write[i]]=value;
        return count;
    }
}
