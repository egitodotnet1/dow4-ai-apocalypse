using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace Princeps.Ground;

// An action enabled by a native menu while the operator is in first person
// belongs to that menu. Never write it or infer its identity from a count.
// The original map equality remains available separately on every handoff.
internal sealed partial class Lease
{
    Action captureHandoff;
    internal bool ExactInputs {get;private set;}

    sealed class CommandReturn
    {
        readonly HashSet<IntPtr> original=new();
        readonly HashSet<IntPtr> independent=new();
        readonly InputActionAsset asset;
        bool captured;

        internal CommandReturn(InputActionAsset owner,List<InputAction> commands)
        {
            asset=owner;
            foreach(var command in commands)original.Add(command.Pointer);
        }

        // Only inspect action identities and state. No input values or bindings.
        void OtherActions(HashSet<IntPtr> result)
        {
            var maps=asset.actionMaps;
            for(int i=0;i<maps.Count;i++)
            {
                var group=maps[i].actions;
                for(int j=0;j<group.Count;j++)
                {
                    var action=group[j];
                    if(action.enabled&&!original.Contains(action.Pointer))result.Add(action.Pointer);
                }
            }
        }

        internal void Capture()
        {
            if(captured)return;
            OtherActions(independent);
            captured=true;
        }

        internal bool Unchanged(int saved,int restored,int live)
        {
            if(!captured||original.Count!=saved||restored!=saved)return false;
            if(live==saved&&independent.Count==0)return true;
            var after=new HashSet<IntPtr>();
            OtherActions(after);
            bool preserved=live==saved+independent.Count&&independent.SetEquals(after);
            Record.Event("moreActions",$"beforeUndo={independent.Count} afterUndo={after.Count} same={preserved}");
            return preserved;
        }
    }
}
