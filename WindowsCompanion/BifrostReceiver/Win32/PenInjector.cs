using System;
using System.Runtime.InteropServices;
using BifrostReceiver.Core;
using BifrostReceiver.Input;

namespace BifrostReceiver.Win32;

/// <summary>
/// Injects real pen input through the synthetic pointer device API
/// (user32, Windows 10 1809+). Windows Ink applications (Photoshop, Krita,
/// Clip Studio, OneNote, ...) receive a PT_PEN pointer with pressure, tilt,
/// rotation and hover state.
/// </summary>
public sealed class PenInjector : IDisposable
{
    private const int PT_PEN = 3;
    private const int POINTER_FEEDBACK_DEFAULT = 1;

    // Correct POINTER_FLAGS values (winuser.h). Earlier revisions of this
    // project used the button-flag values (0x10/0x20/0x40) for DOWN/UPDATE/UP,
    // which Windows Ink applications ignored.
    private const uint POINTER_FLAG_NONE = 0x00000000;
    private const uint POINTER_FLAG_NEW = 0x00000001;
    private const uint POINTER_FLAG_INRANGE = 0x00000002;
    private const uint POINTER_FLAG_INCONTACT = 0x00000004;
    private const uint POINTER_FLAG_FIRSTBUTTON = 0x00000010;
    private const uint POINTER_FLAG_SECONDBUTTON = 0x00000020;
    private const uint POINTER_FLAG_PRIMARY = 0x00002000;
    private const uint POINTER_FLAG_CANCELED = 0x00008000;
    private const uint POINTER_FLAG_DOWN = 0x00010000;
    private const uint POINTER_FLAG_UPDATE = 0x00020000;
    private const uint POINTER_FLAG_UP = 0x00040000;

    private const uint PEN_MASK_PRESSURE = 0x00000001;
    private const uint PEN_MASK_ROTATION = 0x00000002;
    private const uint PEN_MASK_TILT_X = 0x00000004;
    private const uint PEN_MASK_TILT_Y = 0x00000008;

    private const uint PEN_FLAG_BARREL = 0x00000001;
    private const uint PEN_FLAG_INVERTED = 0x00000002;
    private const uint PEN_FLAG_ERASER = 0x00000004;

    private IntPtr _device;
    private bool _hasInjected;
    private bool _inContact;
    private bool _inRange;
    private int _lastX;
    private int _lastY;
    private long _lastErrorLogTick;
    private int _creationError;
    private bool _disposed;

    public PenInjector()
    {
        try
        {
            _device = CreateSyntheticPointerDevice(PT_PEN, 1, POINTER_FEEDBACK_DEFAULT);
            if (_device == IntPtr.Zero)
            {
                _creationError = Marshal.GetLastWin32Error();
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _device = IntPtr.Zero;
            _creationError = 120; // ERROR_CALL_NOT_IMPLEMENTED
            Log.Warn($"当前 Windows 不支持合成笔输入（{ex.GetType().Name}），将使用鼠标回退。");
        }
    }

    public bool IsAvailable => _device != IntPtr.Zero;

    /// <summary>Win32 error from CreateSyntheticPointerDevice (0 when it worked).</summary>
    public int CreationError => _creationError;

    public bool PenDown(int x, int y, PenValues values)
    {
        if (_disposed || _device == IntPtr.Zero)
        {
            return false;
        }

        uint flags = POINTER_FLAG_INRANGE
            | POINTER_FLAG_INCONTACT
            | POINTER_FLAG_DOWN
            | POINTER_FLAG_PRIMARY
            | ButtonFlag(values);

        bool ok = Emit(flags, x, y, values, PenFlags(values));
        if (!ok)
        {
            ok = Emit(flags, x, y, values, PenFlags(values));
        }

        if (ok)
        {
            _inContact = true;
            _inRange = true;
            _lastX = x;
            _lastY = y;
        }

        return ok;
    }

    public bool PenMove(int x, int y, PenValues values)
    {
        if (_disposed || _device == IntPtr.Zero)
        {
            return false;
        }

        uint flags = POINTER_FLAG_INRANGE
            | POINTER_FLAG_INCONTACT
            | POINTER_FLAG_UPDATE
            | POINTER_FLAG_PRIMARY
            | ButtonFlag(values);

        bool ok = Emit(flags, x, y, values, PenFlags(values));
        if (ok)
        {
            _inContact = true;
            _inRange = true;
            _lastX = x;
            _lastY = y;
        }

        return ok;
    }

    public bool PenUp(int x, int y, bool cancelled)
    {
        if (_disposed || _device == IntPtr.Zero)
        {
            return false;
        }

        uint flags = POINTER_FLAG_INRANGE | POINTER_FLAG_UP | POINTER_FLAG_PRIMARY;
        if (cancelled)
        {
            flags |= POINTER_FLAG_CANCELED;
        }

        bool ok = Emit(flags, x, y, default, 0);
        if (!ok)
        {
            ok = Emit(flags, x, y, default, 0);
        }

        if (ok)
        {
            _inContact = false;
            _inRange = true;
            _lastX = x;
            _lastY = y;
        }

        return ok;
    }

    public bool PenHover(int x, int y, PenValues values)
    {
        if (_disposed || _device == IntPtr.Zero)
        {
            return false;
        }

        if (_inContact)
        {
            // Never turn a hovering report into a lift while the pen is down.
            return false;
        }

        uint flags = POINTER_FLAG_INRANGE | POINTER_FLAG_UPDATE | POINTER_FLAG_PRIMARY;
        bool ok = Emit(flags, x, y, values, PenFlags(values));
        if (ok)
        {
            _inRange = true;
            _lastX = x;
            _lastY = y;
        }

        return ok;
    }

    /// <summary>Signals that the pen has left hover detection range.</summary>
    public void PenOutOfRange()
    {
        if (_disposed || _device == IntPtr.Zero)
        {
            return;
        }

        if (_inContact)
        {
            // Contact leaving range is an UP without INRANGE.
            Emit(POINTER_FLAG_UP, _lastX, _lastY, default, 0);
        }
        else if (_inRange)
        {
            // Hover leaving range is an UPDATE without INRANGE.
            Emit(POINTER_FLAG_UPDATE, _lastX, _lastY, default, 0);
        }

        _inContact = false;
        _inRange = false;
    }

    /// <summary>Lifts contact and leaves range, e.g. on disconnect or mode switch.</summary>
    public void ReleaseAll()
    {
        if (_disposed || _device == IntPtr.Zero)
        {
            return;
        }

        if (_inContact)
        {
            Emit(POINTER_FLAG_UP, _lastX, _lastY, default, 0);
        }
        else if (_inRange)
        {
            Emit(POINTER_FLAG_UPDATE, _lastX, _lastY, default, 0);
        }

        _inContact = false;
        _inRange = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            ReleaseAll();
        }
        catch
        {
            // best effort
        }

        _disposed = true;
        if (_device != IntPtr.Zero)
        {
            DestroySyntheticPointerDevice(_device);
            _device = IntPtr.Zero;
        }
    }

    // MARK: - Win32 plumbing

    private bool Emit(uint flags, int x, int y, PenValues values, uint penFlags)
    {
        if (_device == IntPtr.Zero)
        {
            return false;
        }

        bool ok = InjectOnce(flags, x, y, values, penFlags);
        if (!ok && !_hasInjected)
        {
            // Some Windows builds want the synthetic pointer to be introduced
            // once with POINTER_FLAG_NEW before updates are accepted.
            InjectOnce(POINTER_FLAG_NEW, x, y, default, 0);
            ok = InjectOnce(flags, x, y, values, penFlags);
        }

        if (ok)
        {
            _hasInjected = true;
        }
        else
        {
            LogFailure(flags);
        }

        return ok;
    }

    private bool InjectOnce(uint flags, int x, int y, PenValues values, uint penFlags)
    {
        var penInfo = new POINTER_PEN_INFO
        {
            pointerInfo = new POINTER_INFO
            {
                pointerType = PT_PEN,
                pointerId = 0,
                pointerFlags = flags,
                ptPixelLocation = new POINT { X = x, Y = y },
            },
            penFlags = penFlags,
            penMask = PEN_MASK_PRESSURE | PEN_MASK_ROTATION | PEN_MASK_TILT_X | PEN_MASK_TILT_Y,
            pressure = values.Pressure,
            rotation = values.Rotation,
            tiltX = values.TiltX,
            tiltY = values.TiltY,
        };

        var typeInfo = new POINTER_TYPE_INFO
        {
            type = PT_PEN,
            penInfo = penInfo,
        };

        return InjectSyntheticPointerInput(_device, ref typeInfo, 1);
    }

    private void LogFailure(uint flags)
    {
        long now = Environment.TickCount64;
        if (now - _lastErrorLogTick < 2000)
        {
            return;
        }

        _lastErrorLogTick = now;
        int error = Marshal.GetLastWin32Error();
        Log.Warn($"Windows Ink 笔注入失败（flags=0x{flags:X}，错误 {error}）。");
    }

    private static uint ButtonFlag(in PenValues values)
    {
        // For a pen pointer: FIRSTBUTTON while in contact without barrel,
        // SECONDBUTTON while the barrel button is held.
        return values.Barrel ? POINTER_FLAG_SECONDBUTTON : POINTER_FLAG_FIRSTBUTTON;
    }

    private static uint PenFlags(in PenValues values)
    {
        uint flags = 0;
        if (values.Barrel)
        {
            flags |= PEN_FLAG_BARREL;
        }

        if (values.Eraser)
        {
            flags |= PEN_FLAG_INVERTED | PEN_FLAG_ERASER;
        }

        return flags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateSyntheticPointerDevice(
        int pointerType,
        int maxCount,
        int feedbackMode);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InjectSyntheticPointerInput(
        IntPtr device,
        ref POINTER_TYPE_INFO pointerInfo,
        uint count);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern void DestroySyntheticPointerDevice(IntPtr device);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINTER_INFO
    {
        public int pointerType;
        public uint pointerId;
        public uint frameId;
        public uint pointerFlags;
        public IntPtr sourceDevice;
        public IntPtr hwndTarget;
        public POINT ptPixelLocation;
        public POINT ptHimetricLocation;
        public POINT ptPixelLocationRaw;
        public POINT ptHimetricLocationRaw;
        public uint dwTime;
        public uint historyCount;
        public int InputData;
        public uint dwKeyStates;
        public ulong PerformanceCount;
        public int ButtonChangeType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINTER_PEN_INFO
    {
        public POINTER_INFO pointerInfo;
        public uint penFlags;
        public uint penMask;
        public uint pressure;
        public uint rotation;
        public int tiltX;
        public int tiltY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINTER_TYPE_INFO
    {
        public int type;
        public POINTER_PEN_INFO penInfo;
    }
}
