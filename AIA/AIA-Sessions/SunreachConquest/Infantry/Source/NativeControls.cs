using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace Princeps.Ground;

internal sealed partial class Lease
{
    // DW4 owns text entry. Inspect only enabled action names and binding paths.
    // Never subscribe to text input, send a message, or enable a disabled map.
    internal int NativeKept {get;private set;}
    internal int NativeActive {get;private set;}
    static bool IsConversation(string name)=>
        name?.IndexOf("chat",StringComparison.OrdinalIgnoreCase)>=0;

    static bool NativeCommand(InputAction action)
    {
        if(IsConversation(action.name) || IsConversation(action.actionMap?.name))return true;
        var bindings=action.bindings;
        for(int i=0;i<bindings.Count;i++)
        {
            var path=bindings[i].effectivePath;
            if(string.Equals(path,"<Keyboard>/enter",StringComparison.OrdinalIgnoreCase) ||
               string.Equals(path,"<Keyboard>/numpadEnter",StringComparison.OrdinalIgnoreCase))return true;
        }
        return false;
    }
    void SuspendCommands(List<InputAction> actions)
    {
        var native=new List<InputAction>();
        foreach(var action in actions)
        {
            if(NativeCommand(action))native.Add(action);
            else action.Disable();
        }
        NativeKept=native.Count;
        foreach(var action in native)if(action.enabled)NativeActive++;
    }

    internal static bool NativeTextFocus()
    {
        var ui=EventSystem.current;
        if(!ui)return false;
        var item=ui.currentSelectedGameObject;
        if(!item)return false;
        var field=item.GetComponent<TMP_InputField>();
        return field && field.isFocused;
    }
}

internal sealed partial class Session
{
    Button heldForText;

    // Letters like H and W belong to the focused field through key-up.
    // Preserve a genuine new press even if the user retypes between frames.
    Pad RespectTextField(Pad pad)
    {
        if(Lease.NativeTextFocus())
        {
            heldForText=pad.Held;
            return default;
        }
        if(heldForText==0)return pad;
        heldForText&=pad.Held & ~pad.Pressed;
        return pad with { Held=pad.Held & ~heldForText };
    }
}
