using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace BifrostReceiver.Win32;

/// <summary>
/// Injects express-key keystrokes via SendInput. The wire format carries a
/// modifier mask (bit0 Ctrl, bit1 Shift, bit2 Alt, bit3 Win) and a Windows
/// virtual-key code.
/// </summary>
public static class KeyboardInjector
{
    private const ushort VK_SHIFT = 0x10;
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_MENU = 0x12;
    private const ushort VK_LWIN = 0x5B;

    /// <summary>Presses and releases one key combo. Returns false if SendInput rejected it.</summary>
    public static bool SendCombo(ushort modifiers, ushort keyCode)
    {
        // Up to 4 modifiers down + key down + key up + 4 modifiers up = 10 events.
        var inputs = new List<NativeInput.INPUT>(10);

        if ((modifiers & 1) != 0) inputs.Add(NativeInput.Key(VK_CONTROL, up: false));
        if ((modifiers & 2) != 0) inputs.Add(NativeInput.Key(VK_SHIFT, up: false));
        if ((modifiers & 4) != 0) inputs.Add(NativeInput.Key(VK_MENU, up: false));
        if ((modifiers & 8) != 0) inputs.Add(NativeInput.Key(VK_LWIN, up: false));

        inputs.Add(NativeInput.Key(keyCode, up: false));
        inputs.Add(NativeInput.Key(keyCode, up: true));

        if ((modifiers & 8) != 0) inputs.Add(NativeInput.Key(VK_LWIN, up: true));
        if ((modifiers & 4) != 0) inputs.Add(NativeInput.Key(VK_MENU, up: true));
        if ((modifiers & 2) != 0) inputs.Add(NativeInput.Key(VK_SHIFT, up: true));
        if ((modifiers & 1) != 0) inputs.Add(NativeInput.Key(VK_CONTROL, up: true));

        uint sent = NativeInput.SendInput(
            (uint)inputs.Count,
            inputs.ToArray(),
            Marshal.SizeOf<NativeInput.INPUT>());
        return sent == inputs.Count;
    }
}
