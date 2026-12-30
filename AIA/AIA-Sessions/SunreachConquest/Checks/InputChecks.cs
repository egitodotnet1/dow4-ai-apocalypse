// Copyright (c) 2026 Demeisen. See LICENSE.
// A keyboard and mouse double for the actual Desktop.Read and ConquestControls code.
using System;
using Princeps.Ground;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace UnityEngine.InputSystem.Controls
{
    public class ButtonControl
    {
        public bool isPressed;
        public bool wasPressedThisFrame;
    }
}
namespace UnityEngine.InputSystem
{
    public class Keyboard
    {
        public static Keyboard current;
        public readonly ButtonControl wKey = new();
        public readonly ButtonControl sKey = new();
        public readonly ButtonControl aKey = new();
        public readonly ButtonControl dKey = new();
        public readonly ButtonControl leftShiftKey = new();
        public readonly ButtonControl rightShiftKey = new();
        public readonly ButtonControl leftCtrlKey = new();
        public readonly ButtonControl cKey = new();
        public readonly ButtonControl spaceKey = new();
        public readonly ButtonControl leftAltKey = new();
        public readonly ButtonControl fKey = new();
        public readonly ButtonControl rKey = new();
        public readonly ButtonControl qKey = new();
        public readonly ButtonControl lKey = new();
        public readonly ButtonControl digit7Key = new();
        public readonly ButtonControl numpad8Key = new();
        public readonly ButtonControl digit8Key = new();
        public readonly ButtonControl numpad2Key = new();
        public readonly ButtonControl digit9Key = new();
        public readonly ButtonControl numpad4Key = new();
        public readonly ButtonControl digit0Key = new();
        public readonly ButtonControl numpad6Key = new();
        public readonly ButtonControl digit3Key = new();
        public readonly ButtonControl zKey = new();
        public readonly ButtonControl vKey = new();
        public readonly ButtonControl f6Key = new();
        public readonly ButtonControl escapeKey = new();
        public readonly ButtonControl tabKey = new();
        public readonly ButtonControl jKey = new();
        public readonly ButtonControl f8Key = new();
        public readonly ButtonControl eKey = new();
        public readonly ButtonControl gKey = new();
        public readonly ButtonControl tKey = new();
        public readonly ButtonControl nKey = new();
        public readonly ButtonControl f9Key = new();
        public readonly ButtonControl f5Key = new();
        public readonly ButtonControl f7Key = new();
        public readonly ButtonControl digit1Key = new();
        public readonly ButtonControl digit2Key = new();
        public readonly ButtonControl hKey = new();
        public readonly ButtonControl leftArrowKey = new();
        public readonly ButtonControl rightArrowKey = new();
        public readonly ButtonControl downArrowKey = new();
        public readonly ButtonControl upArrowKey = new();
        public readonly ButtonControl rightBracketKey = new();
        public readonly ButtonControl leftBracketKey = new();
        public readonly ButtonControl equalsKey = new();
        public readonly ButtonControl minusKey = new();
        public readonly ButtonControl xKey = new();
        public readonly ButtonControl uKey = new();
    }
    public class Mouse
    {
        public static Mouse current;
        public class Axis
        {
            public (float x, float y) ReadValue() => (1.25f, -2.5f);
        }
        public readonly Axis delta = new(), scroll = new();
        public readonly ButtonControl leftButton = new();
        public readonly ButtonControl rightButton = new();
        public readonly ButtonControl middleButton = new();
        public readonly ButtonControl backButton = new();
    }
}
namespace Princeps.Field
{
    public static class Footwork { public static bool ToggleCrouch => false; }
}
namespace Princeps.Ground
{
    internal class PilotPad
    {
        internal const Button PanLeft=(Button)(1UL<<43), PanRight=(Button)(1UL<<44),
            PanUp=(Button)(1UL<<45), PanDown=(Button)(1UL<<46);
    }
    internal static class InputChecks
    {
        internal static int Run()
        {
            Mouse.current = new Mouse();
            Keyboard.current = null;
            if (Desktop.Read(out _)) throw new Exception("Keyboard missing");
            int checks = 0;
            foreach (var expert in new[] { false, true })
            foreach (var active in new[] { false, true })
            foreach (var edge in new[] { false, true })
            foreach (var held in new[] { false, true })
            for (int shift = 0; shift < 4; shift++)
            {
                var keys = Keyboard.current = new Keyboard();
                keys.leftShiftKey.isPressed = (shift & 1) != 0;
                keys.rightShiftKey.isPressed = (shift & 2) != 0;
                keys.vKey.isPressed = held;
                keys.vKey.wasPressedThisFrame = edge;
                Mouse.current.leftButton.wasPressedThisFrame = true;
                if (!Desktop.Read(out var pad, expert)) throw new Exception("Input unavailable");
                var routed = ConquestControls.Route(pad, active, out var result);
                var expected = !edge ? ViewCommand.None : shift != 0 ? ViewCommand.Return :
                    active ? ViewCommand.Rotate : ViewCommand.Enter;
                var primed = ConquestControls.Primed(routed);
                if (result != expected || routed.Tap(Button.Switch) ||
                    routed.Tap(Button.View) != (expected == ViewCommand.Rotate) ||
                    !routed.Tap(Button.Fire) || routed.LookX != 1.25f || routed.LookY != -2.5f ||
                    primed.Tap(Button.View) != routed.Tap(Button.View) ||
                    primed.Tap(Button.Fire) || primed.Held != Button.None)
                    throw new Exception("Wrong camera edge or lost input");
                ++checks;
            }
            return checks;
        }
    }
}
