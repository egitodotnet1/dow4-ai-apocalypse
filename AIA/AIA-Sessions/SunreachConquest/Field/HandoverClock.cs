using System;
using System.Text;
using System.Diagnostics;

namespace Princeps.Ground;

// Only constructed on a private automated entry. Save after the transition so
// timestamps within the switch don't include repeated disk writes.
internal sealed class HandoverClock : IDisposable
{
    readonly string[] tags=new string[32];
    readonly long[] durations=new long[32];
    long start=Stopwatch.GetTimestamp();
    int used;

    internal void Mark(string key)
    {
        long stamp=Stopwatch.GetTimestamp();
        if(used>=tags.Length)return;
        tags[used]=key;
        durations[used++]=stamp-start;
        start=stamp;
    }

    public void Dispose()
    {
        Mark("finish");
        var report=new StringBuilder(400);
        for(int i=0;i<used;i++)
        {
            double ms=durations[i]*1000.0/Stopwatch.Frequency;
            report.Append(tags[i]).Append('=').Append(ms.ToString("f3",System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
        }
        Record.Event("handoverTimes",report.ToString().TrimEnd());
    }
}
