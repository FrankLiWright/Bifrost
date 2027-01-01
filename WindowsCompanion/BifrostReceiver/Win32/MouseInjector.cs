using System;
using System.Runtime.InteropServices;

namespace BifrostReceiver.Win32;

/// <summary>Mouse fallback: absolute (digitizer-like) and relative (mouse mode).</summary>
public static class MouseInjector
{
    public static bool MoveAbsolute(int x, int y)
    {
        int left = NativeInput.GetSystemMetrics(NativeInput.SM_XVIRTUALSCREEN);
        int top = NativeInput.GetSystemMetrics(NativeInput.SM_YVIRTUALSCREEN);
        int width = NativeInput.GetSystemMetrics(NativeInput.SM_CXVIRTUALSCREEN);
        int height = NativeInput.GetSystemMetrics(NativeInput.SM_CYVIRTUALSCREEN);

        if (width <= 1 || height <= 1)
        {
            return false;
        }

        int normalizedX = (int)Math.Round((x - left) * 65535.0 / (width - 1));
        int normalizedY = (int)Math.Round((y - top) * 65535.0 / (height - 1));
        normalizedX = Math.Clamp(normalizedX, 0, 65535);
        normalizedY = Math.Clamp(normalizedY, 0, 65535);

        var input = NativeInput.Mouse(
            NativeInput.MOUSEEVENTF_MOVE
            | NativeInput.MOUSEEVENTF_ABSOLUTE
            | NativeInput.MOUSEEVENTF_VIRTUALDESK,
            normalizedX,
            normalizedY);

        return Send(input);
    }

    public static bool MoveRelative(int dx, int dy)
    {
        if (dx == 0 && dy == 0)
        {
            return true;
        }

        var input = NativeInput.Mouse(NativeInput.MOUSEEVENTF_MOVE, dx, dy);
        return Send(input);
    }

    public static bool LeftDown() => Send(NativeInput.Mouse(NativeInput.MOUSEEVENTF_LEFTDOWN));

    public static bool LeftUp() => Send(NativeInput.Mouse(NativeInput.MOUSEEVENTF_LEFTUP));

    private static bool Send(NativeInput.INPUT input)
    {
        var inputs = new[] { input };
        uint sent = NativeInput.SendInput(1, inputs, Marshal.SizeOf<NativeInput.INPUT>());
        return sent == 1;
    }
}
