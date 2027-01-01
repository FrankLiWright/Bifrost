using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using BifrostReceiver.Core;

namespace BifrostReceiver.Display;

/// <summary>One physical display in desktop pixel coordinates.</summary>
public readonly record struct MonitorInfo(string DeviceName, Rectangle Bounds, bool IsPrimary);

/// <summary>
/// Physical monitor enumeration and mapping. The process is DPI aware (see
/// app.manifest), so these rectangles are physical pixels and match what
/// InjectSyntheticPointerInput and SendInput expect.
/// </summary>
public static class ScreenMap
{
    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const uint MONITORINFOF_PRIMARY = 0x00000001;

    public static IReadOnlyList<MonitorInfo> EnumerateMonitors()
    {
        var monitors = new List<MonitorInfo>();
        MonitorEnumProc callback = (hMonitor, _, _, _) =>
        {
            var info = new MONITORINFOEX
            {
                cbSize = Marshal.SizeOf<MONITORINFOEX>(),
                szDevice = string.Empty,
            };

            if (GetMonitorInfo(hMonitor, ref info))
            {
                var bounds = Rectangle.FromLTRB(
                    info.rcMonitor.Left,
                    info.rcMonitor.Top,
                    info.rcMonitor.Right,
                    info.rcMonitor.Bottom);
                if (bounds.Width > 0 && bounds.Height > 0)
                {
                    monitors.Add(new MonitorInfo(
                        info.szDevice ?? string.Empty,
                        bounds,
                        (info.dwFlags & MONITORINFOF_PRIMARY) != 0));
                }
            }

            return true;
        };

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);

        if (monitors.Count == 0)
        {
            // Extremely defensive fallback; desktop Windows always reports at
            // least one monitor through EnumDisplayMonitors.
            int width = GetSystemMetrics(SM_CXSCREEN);
            int height = GetSystemMetrics(SM_CYSCREEN);
            monitors.Add(new MonitorInfo(
                @"\\.\DISPLAY1",
                new Rectangle(0, 0, Math.Max(1, width), Math.Max(1, height)),
                true));
        }

        if (!monitors.Exists(m => m.IsPrimary))
        {
            var first = monitors[0];
            monitors[0] = first with { IsPrimary = true };
        }

        return monitors;
    }

    /// <summary>Chooses the target rectangle for the configured mapping mode.</summary>
    public static Rectangle ResolveTarget(
        IReadOnlyList<MonitorInfo> monitors,
        DisplayMappingMode mode,
        string? deviceName)
    {
        if (monitors.Count == 0)
        {
            return Rectangle.Empty;
        }

        if (mode == DisplayMappingMode.AllDisplays)
        {
            MonitorInfo first = monitors[0];
            int left = first.Bounds.Left;
            int top = first.Bounds.Top;
            int right = first.Bounds.Right;
            int bottom = first.Bounds.Bottom;

            for (int i = 1; i < monitors.Count; i++)
            {
                Rectangle bounds = monitors[i].Bounds;
                left = Math.Min(left, bounds.Left);
                top = Math.Min(top, bounds.Top);
                right = Math.Max(right, bounds.Right);
                bottom = Math.Max(bottom, bounds.Bottom);
            }

            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        MonitorInfo? chosen = null;
        if (mode == DisplayMappingMode.SpecificDisplay && !string.IsNullOrWhiteSpace(deviceName))
        {
            for (int i = 0; i < monitors.Count; i++)
            {
                if (string.Equals(monitors[i].DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
                {
                    chosen = monitors[i];
                    break;
                }
            }
        }

        if (chosen is null)
        {
            for (int i = 0; i < monitors.Count; i++)
            {
                if (monitors[i].IsPrimary)
                {
                    chosen = monitors[i];
                    break;
                }
            }
        }

        chosen ??= monitors[0];
        return chosen.Value.Bounds;
    }

    public static Rectangle TargetForSettings(ReceiverSettings settings)
    {
        IReadOnlyList<MonitorInfo> monitors = EnumerateMonitors();
        Rectangle target = ResolveTarget(monitors, settings.MappingMode, settings.MonitorDevice);
        if (target.Width <= 0 || target.Height <= 0)
        {
            target = new Rectangle(0, 0, 1920, 1080);
            Log.Warn("未能枚举显示器，使用 1920x1080 兜底映射。");
        }

        return target;
    }

    /// <summary>Maps a normalized iPad canvas position onto a desktop rectangle.</summary>
    public static (int X, int Y) MapNormalized(Rectangle target, float normalizedX, float normalizedY)
    {
        if (target.Width <= 0 || target.Height <= 0)
        {
            return (target.X, target.Y);
        }

        float nx = Math.Clamp(normalizedX, 0f, 1f);
        float ny = Math.Clamp(normalizedY, 0f, 1f);

        int x = target.Left + (int)Math.Round((double)nx * (target.Width - 1));
        int y = target.Top + (int)Math.Round((double)ny * (target.Height - 1));

        x = Math.Clamp(x, target.Left, target.Right - 1);
        y = Math.Clamp(y, target.Top, target.Bottom - 1);
        return (x, y);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    private delegate bool MonitorEnumProc(
        IntPtr hMonitor,
        IntPtr hdcMonitor,
        IntPtr lprcMonitor,
        IntPtr dwData);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(
        IntPtr hdc,
        IntPtr lprcClip,
        MonitorEnumProc lpfnEnum,
        IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);
}
