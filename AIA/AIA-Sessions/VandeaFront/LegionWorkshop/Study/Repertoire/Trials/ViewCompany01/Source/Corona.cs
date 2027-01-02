// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0

namespace Demeisen.Chaos;

internal sealed partial class OracleArms {
    // The flame meshes and divination rings spin continuously about their own axes. Blending
    // independent phases takes a different shortest arc every half turn.
    // Retain the uninterrupted 36 s spin. Parent, size and offset still move.
    static readonly int[] Coronas={9,10,11,62,63,64,72,73,74};
    internal static void CarrySpin(Pose[] idle,Pose[] moving){
        foreach(int i in Coronas){
            ref var arc=ref moving[i];
            arc=new Pose(arc.P,idle[i].Q,arc.S);
        }
    }
}
