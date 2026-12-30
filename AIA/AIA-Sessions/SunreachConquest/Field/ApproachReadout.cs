using Princeps.Transit;
using static System.MathF;

namespace Princeps.Ground;

internal sealed partial class Display
{
    bool ApproachReadout()
    {
        var panel=Ride.Ferry.Panel;
        var cue=panel.Cue;
        if(cue.Mode==PadMode.None||Ride.Ferry.Air.Landed)return false;
        string pad=panel.City?"F30":"BASE";
        string step=cue.Mode switch
        {
            PadMode.Blocked=>"LANE BLOCKED",
            PadMode.TooFast=>"REDUCE SPEED",
            PadMode.Align=>cue.YawError<0?"TURN LEFT":"TURN RIGHT",
            PadMode.Matching=>"MATCHING SPEED",
            PadMode.Settling when cue.Gap>1.5f=>"DESCENDING",
            PadMode.Settling=>"TOUCHDOWN",
            _ when panel.Enabled&&cue.Gap<=28&&cue.Nudge.Length()<=10=>"HOLD CTRL TO LAND",
            _=>"APPROACH"
        };
        Write(where,$"{pad}    {step}    {Max(0,cue.Gap):0} m");
        string x=Abs(cue.Nudge.X)<.25f?"":(cue.Nudge.X>0?"R ":"L ")+Abs(cue.Nudge.X).ToString("0.0");
        string z=Abs(cue.Nudge.Y)<.25f?"":(cue.Nudge.Y>0?"FWD ":"AFT ")+Abs(cue.Nudge.Y).ToString("0.0");
        Write(verb,$"{x}   {z}    DRIFT {cue.Drift:0.0} m/s    SINK {cue.Sink:0.0} m/s".Trim());
        verb.color=cue.Blocked||cue.Overspeed?lamp:cue.Assisted?azure:muted;
        return true;
    }
}
