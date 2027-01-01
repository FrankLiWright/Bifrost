using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BifrostReceiver.Input;
using BifrostReceiver.Win32;

namespace BifrostReceiver.Tests;

internal sealed record ProbeRecord(
    int Message,
    string MessageName,
    uint PointerId,
    bool GotPointerInfo,
    bool GotPenInfo,
    int PointerType,
    uint PointerFlags,
    int X,
    int Y,
    uint Pressure,
    int TiltX,
    int TiltY,
    uint Rotation,
    uint PenFlags);

internal sealed record InjectionProbeResult(
    bool Success,
    bool KeyboardSuccess,
    IReadOnlyList<ProbeRecord> Records,
    IReadOnlyList<int> MouseMessages,
    IReadOnlyList<(int Vk, bool Control, bool Shift, bool Alt)> KeyDowns,
    string? Error,
    string? KeyboardError);

internal sealed class ProbeForm : Form
{
    private const int WM_POINTERUPDATE = 0x0245;
    private const int WM_POINTERDOWN = 0x0246;
    private const int WM_POINTERUP = 0x0247;
    private const int WM_POINTERENTER = 0x0249;
    private const int WM_POINTERLEAVE = 0x024A;
    private const int WM_POINTERACTIVATE = 0x024B;
    private const int WM_POINTERCAPTURECHANGED = 0x024C;
    private const int WM_POINTERWHEEL = 0x024E;
    private const int WM_POINTERHWHEEL = 0x024F;
    private const int PT_PEN = 3;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;

    private readonly System.Windows.Forms.Timer _closeTimer = new() { Interval = 2800 };
    private readonly System.Windows.Forms.Timer _keyboardTimer = new() { Interval = 1600 };
    private Point _injectPoint;
    private bool _started;

    public List<ProbeRecord> Records { get; } = new();
    public List<int> MouseMessages { get; } = new();
    public List<(int Vk, bool Control, bool Shift, bool Alt)> KeyDowns { get; } = new();
    public bool KeyboardSent { get; private set; }
    public string? KeyboardError { get; private set; }

    public string? Error { get; private set; }

    public ProbeForm()
    {
        Text = "Bifröst pen injection probe";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(520, 360);
        BackColor = Color.White;
        KeyPreview = true;

        // Prefer a secondary display so the probe never steals focus or sits
        // under the user's main application window.
        Screen targetScreen = Screen.AllScreens.LastOrDefault(s => !s.Primary) ??
                              Screen.PrimaryScreen ??
                              Screen.AllScreens[0];
        Location = new Point(
            targetScreen.WorkingArea.Left + Math.Max(0, (targetScreen.WorkingArea.Width - 560) / 2),
            targetScreen.WorkingArea.Top + Math.Max(0, (targetScreen.WorkingArea.Height - 430) / 2));

        Shown += OnShown;
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            Close();
        };
        _keyboardTimer.Tick += OnKeyboardTimerTick;
    }

    private void OnKeyboardTimerTick(object? sender, EventArgs e)
    {
        _keyboardTimer.Stop();

        if (GetForegroundWindow() != Handle)
        {
            Activate();
            BringToFront();
            SetForegroundWindow(Handle);
        }

        if (GetForegroundWindow() != Handle)
        {
            KeyboardError = "probe form is not the foreground window; skipped keyboard injection";
            return;
        }

        KeyboardSent = KeyboardInjector.SendCombo(modifiers: 1, keyCode: 0x5A);
        if (!KeyboardSent)
        {
            KeyboardError = "KeyboardInjector.SendCombo returned false";
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        KeyDowns.Add(((int)e.KeyCode, e.Control, e.Shift, e.Alt));
        base.OnKeyDown(e);
    }

    private void OnShown(object? sender, EventArgs e)
    {
        if (_started)
        {
            return;
        }

        _started = true;
        Activate();
        BringToFront();
        SetForegroundWindow(Handle);

        _injectPoint = PointToScreen(new Point(ClientSize.Width / 2, ClientSize.Height / 2));
        IntPtr under = WindowFromPoint(new POINT { X = _injectPoint.X, Y = _injectPoint.Y });
        Console.WriteLine(
            $"[probe] shown handle=0x{Handle.ToInt64():X} point=({_injectPoint.X},{_injectPoint.Y}) " +
            $"windowUnder=0x{under.ToInt64():X} underClass={GetWindowDescription(under)} " +
            $"self={IsOurWindow(under)} bounds={Bounds}");
        _closeTimer.Start();
        _keyboardTimer.Start();

        Task.Run(() =>
        {
            try
            {
                using var injector = new PenInjector();
                Console.WriteLine(
                    $"[probe] injector available={injector.IsAvailable} creationError={injector.CreationError}");
                if (!injector.IsAvailable)
                {
                    Error = $"CreateSyntheticPointerDevice failed (error {injector.CreationError})";
                    return;
                }

                int x = _injectPoint.X;
                int y = _injectPoint.Y;

                Thread.Sleep(150);
                if (!IsInjectionPointOurs())
                {
                    Error = "probe window is not under the injection point (covered); skipped injection";
                    return;
                }

                bool hover1 = injector.PenHover(x - 40, y, new PenValues(0, 45, 20, -10));
                Console.WriteLine($"[probe] hover1={hover1}");
                Thread.Sleep(50);
                bool hover2 = injector.PenHover(x, y, new PenValues(0, 60, 30, -15));
                Console.WriteLine($"[probe] hover2={hover2}");
                Thread.Sleep(50);
                bool down = injector.PenDown(x, y, new PenValues(512, 90, 30, -20));
                Console.WriteLine($"[probe] down={down}");
                Thread.Sleep(40);
                bool move = injector.PenMove(x + 20, y + 10, new PenValues(900, 120, 40, -25));
                Console.WriteLine($"[probe] move={move}");
                Thread.Sleep(40);
                bool up = injector.PenUp(x + 20, y + 10, cancelled: false);
                Console.WriteLine($"[probe] up={up}");
                Thread.Sleep(50);
                bool hover3 = injector.PenHover(x + 30, y + 10, new PenValues(0, 150, 45, -30));
                Console.WriteLine($"[probe] hover3={hover3}");
                Thread.Sleep(40);
                injector.PenOutOfRange();

                Thread.Sleep(250);
                if (!IsInjectionPointOurs())
                {
                    Error = "probe window lost the injection point before the mouse test";
                    return;
                }

                bool mouseMove = MouseInjector.MoveAbsolute(x, y);
                Thread.Sleep(60);
                bool mouseDown = MouseInjector.LeftDown();
                Thread.Sleep(30);
                bool mouseUp = MouseInjector.LeftUp();
                Console.WriteLine(
                    $"[probe] mouse test move={mouseMove} down={mouseDown} up={mouseUp}");
            }
            catch (Exception ex)
            {
                Error = ex.ToString();
            }
        });
    }

    protected override void WndProc(ref Message m)
    {
        if (IsPointerMessage(m.Msg))
        {
            RecordPointerMessage(m);
        }

        if (m.Msg is WM_MOUSEMOVE or WM_LBUTTONDOWN or WM_LBUTTONUP or WM_RBUTTONDOWN or WM_RBUTTONUP)
        {
            MouseMessages.Add(m.Msg);
        }

        base.WndProc(ref m);
    }

    private bool IsInjectionPointOurs()
    {
        IntPtr under = WindowFromPoint(new POINT { X = _injectPoint.X, Y = _injectPoint.Y });
        return IsOurWindow(under);
    }

    private bool IsOurWindow(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return false;
        }

        if (window == Handle)
        {
            return true;
        }

        IntPtr root = GetAncestor(window, 2); // GA_ROOT
        return root == Handle;
    }

    private static string GetWindowDescription(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return "<none>";
        }

        var className = new System.Text.StringBuilder(256);
        var title = new System.Text.StringBuilder(256);
        GetClassName(window, className, className.Capacity);
        GetWindowText(window, title, title.Capacity);
        GetWindowThreadProcessId(window, out uint processId);

        return $"'{className}'/'{title}' pid={processId}";
    }

    private static bool IsPointerMessage(int msg)
    {
        return msg is WM_POINTERUPDATE or WM_POINTERDOWN or WM_POINTERUP or WM_POINTERENTER
            or WM_POINTERLEAVE or WM_POINTERACTIVATE or WM_POINTERCAPTURECHANGED
            or WM_POINTERWHEEL or WM_POINTERHWHEEL;
    }

    private void RecordPointerMessage(Message m)
    {
        uint pointerId = (uint)(m.WParam.ToInt64() & 0xFFFF);
        bool gotInfo = GetPointerInfo(pointerId, out POINTER_INFO info);
        bool gotPen = GetPointerPenInfo(pointerId, out POINTER_PEN_INFO pen);

        var record = new ProbeRecord(
            Message: m.Msg,
            MessageName: MessageName(m.Msg),
            PointerId: pointerId,
            GotPointerInfo: gotInfo,
            GotPenInfo: gotPen,
            PointerType: gotInfo ? info.pointerType : (gotPen ? pen.pointerInfo.pointerType : 0),
            PointerFlags: gotInfo ? info.pointerFlags : (gotPen ? pen.pointerInfo.pointerFlags : 0),
            X: gotInfo ? info.ptPixelLocation.X : (gotPen ? pen.pointerInfo.ptPixelLocation.X : 0),
            Y: gotInfo ? info.ptPixelLocation.Y : (gotPen ? pen.pointerInfo.ptPixelLocation.Y : 0),
            Pressure: gotPen ? pen.pressure : 0,
            TiltX: gotPen ? pen.tiltX : 0,
            TiltY: gotPen ? pen.tiltY : 0,
            Rotation: gotPen ? pen.rotation : 0,
            PenFlags: gotPen ? pen.penFlags : 0);

        Records.Add(record);
    }

    private static string MessageName(int msg)
    {
        return msg switch
        {
            WM_POINTERUPDATE => "WM_POINTERUPDATE",
            WM_POINTERDOWN => "WM_POINTERDOWN",
            WM_POINTERUP => "WM_POINTERUP",
            WM_POINTERENTER => "WM_POINTERENTER",
            WM_POINTERLEAVE => "WM_POINTERLEAVE",
            WM_POINTERACTIVATE => "WM_POINTERACTIVATE",
            WM_POINTERCAPTURECHANGED => "WM_POINTERCAPTURECHANGED",
            WM_POINTERWHEEL => "WM_POINTERWHEEL",
            WM_POINTERHWHEEL => "WM_POINTERHWHEEL",
            _ => $"0x{msg:X}",
        };
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPointerInfo(uint pointerId, out POINTER_INFO pointerInfo);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPointerPenInfo(uint pointerId, out POINTER_PEN_INFO penInfo);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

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
}

internal static class InjectionProbe
{
    public static InjectionProbeResult Run()
    {
        using var form = new ProbeForm();
        Application.Run(form);

        IReadOnlyList<ProbeRecord> records = form.Records;
        bool hasDown = records.Any(r =>
            r.Message == 0x0246 &&
            r.GotPenInfo &&
            r.PointerType == 3 &&
            r.Pressure == 512 &&
            r.TiltX == 30 &&
            r.TiltY == -20 &&
            r.Rotation == 90);
        bool hasMove = records.Any(r =>
            r.Message == 0x0245 &&
            r.GotPenInfo &&
            r.PointerType == 3 &&
            r.Pressure == 900 &&
            r.TiltX == 40 &&
            r.TiltY == -25 &&
            r.Rotation == 120);
        bool hasUp = records.Any(r => r.Message == 0x0247 && r.GotPenInfo && r.PointerType == 3);
        bool hasHover = records.Any(r =>
            r.GotPenInfo &&
            r.PointerType == 3 &&
            r.Pressure == 0 &&
            (r.Rotation == 45 || r.Rotation == 60 || r.Rotation == 150) &&
            r.Message != 0x0247);

        bool keyboardSuccess = form.KeyboardError is null &&
            form.KeyboardSent &&
            form.KeyDowns.Any(k => k.Vk == 0x5A && k.Control);
        bool success = form.Error is null && hasDown && hasMove && hasUp && hasHover && keyboardSuccess;
        return new InjectionProbeResult(
            success,
            keyboardSuccess,
            records,
            form.MouseMessages,
            form.KeyDowns,
            form.Error,
            form.KeyboardError);
    }
}
