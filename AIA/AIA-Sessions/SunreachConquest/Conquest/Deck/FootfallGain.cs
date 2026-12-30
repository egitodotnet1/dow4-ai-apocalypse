namespace Princeps.Field;

// Only the sounds under the local boots. This is a linear per-event gain.
// All transients keep their simulation tick, pitch and natural sample tail.
internal static class FootfallGain
{
    internal static float Adjust(Cue sound,float gain)=>sound switch
    {
        Cue.Boot or Cue.LeftBoot or Cue.Armour=>gain*.39810717f,  // -8 dB
        Cue.Land=>gain*.70794578f,                               // -3 dB
        _=>gain
    };
}
