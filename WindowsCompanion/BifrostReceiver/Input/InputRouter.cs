using System;
using System.Drawing;
using BifrostReceiver.Core;
using BifrostReceiver.Display;
using BifrostReceiver.Protocol;

namespace BifrostReceiver.Input;

/// <summary>
/// Turns protocol frames into window-pointer operations. Handles:
///   * absolute mapping onto the selected desktop rectangle
///   * Windows Ink pen (pressure curve, exact tilt, rotation, hover)
///   * absolute mouse fallback
///   * relative "mouse mode"
///   * express-key keystrokes
/// All state transitions are performed here so a lost UP frame can never leave
/// the desktop with a stuck button.
/// </summary>
public sealed class InputRouter : IDisposable
{
    private readonly IInputOutput _output;

    private Rectangle _mappingRect = new(0, 0, 1, 1);
    private PointerInputMode _activeMode = PointerInputMode.WindowsInkPen;
    private bool _modeInitialized;

    private bool _penInRange;
    private bool _contactDown;
    private bool _mouseDown;
    private bool _relativeInRange;

    private bool _hoverMetricsSeen;
    private float _lastHoverRollRadians;

    private float _lastNormalizedX;
    private float _lastNormalizedY;
    private double _relativeAccumX;
    private double _relativeAccumY;

    private int _lastScreenX;
    private int _lastScreenY;

    private bool _penFallbackLogged;
    private string _activeBackend = "—";
    private bool _disposed;

    public InputRouter(IInputOutput output)
    {
        _output = output ?? throw new ArgumentNullException(nameof(output));
    }

    public string ActiveBackend => _activeBackend;

    public bool PenDeviceAvailable => _output.PenDeviceAvailable;

    /// <summary>Last values actually placed in POINTER_PEN_INFO (pressure 0..1024, tilt degrees, rotation).</summary>
    public PenValues LastPenValues { get; private set; }

    public bool LastPenValuesValid { get; private set; }

    /// <summary>Initialises a fresh connection and clears all input state.</summary>
    public void BeginConnection(Rectangle mappingRect, ReceiverSettings settings)
    {
        ThrowIfDisposed();

        _mappingRect = mappingRect.Width > 0 && mappingRect.Height > 0
            ? mappingRect
            : new Rectangle(mappingRect.X, mappingRect.Y, 1, 1);

        ReleaseInteraction();

        _hoverMetricsSeen = false;
        _lastHoverRollRadians = 0;
        _lastNormalizedX = 0;
        _lastNormalizedY = 0;
        _relativeAccumX = 0;
        _relativeAccumY = 0;
        _modeInitialized = false;

        PointerInputMode actual = ResolveMode(settings);
        _activeMode = actual;
        _modeInitialized = true;
        _activeBackend = DescribeBackend(settings.InputMode, actual);
    }

    /// <summary>Consumes one decoded frame using the latest settings snapshot.</summary>
    public void Handle(in PenFrame frame, ReceiverSettings settings)
    {
        ThrowIfDisposed();

        if (frame.Kind == FrameKind.Shortcut)
        {
            if (frame.Action == 1)
            {
                _output.SendShortcut(frame.Modifiers, frame.KeyCode);
            }

            return;
        }

        if (frame.Kind != FrameKind.Touch && frame.Kind != FrameKind.Hover)
        {
            return;
        }

        PointerInputMode actual = ResolveMode(settings);
        if (!_modeInitialized || actual != _activeMode)
        {
            if (_modeInitialized)
            {
                ReleaseInteraction();
            }

            _activeMode = actual;
            _modeInitialized = true;
        }

        _activeBackend = DescribeBackend(settings.InputMode, actual);

        if (frame.Kind == FrameKind.Hover)
        {
            HandleHover(frame, settings, actual);
        }
        else
        {
            HandleTouch(frame, settings, actual);
        }
    }

    /// <summary>Lifts any active contact/button without tearing down the backend.</summary>
    public void Release()
    {
        if (_disposed)
        {
            return;
        }

        ReleaseInteraction();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _output.ReleaseAll();
        }
        catch
        {
            // The process is going away; never let cleanup throw.
        }

        _output.Dispose();
    }

    // MARK: - Mode

    private PointerInputMode ResolveMode(ReceiverSettings settings)
    {
        if (settings.InputMode == PointerInputMode.WindowsInkPen && !_output.PenDeviceAvailable)
        {
            if (!_penFallbackLogged)
            {
                _penFallbackLogged = true;
                Log.Warn("Windows Ink 合成笔设备不可用，已自动降级为鼠标绝对模式（无压感/倾斜）。");
            }

            return PointerInputMode.MouseAbsolute;
        }

        return settings.InputMode;
    }

    private static string DescribeBackend(PointerInputMode requested, PointerInputMode actual)
    {
        return actual switch
        {
            PointerInputMode.WindowsInkPen => "Windows Ink 笔",
            PointerInputMode.MouseRelative => "鼠标（相对模式）",
            _ => requested == PointerInputMode.WindowsInkPen
                ? "鼠标（绝对，回退）"
                : "鼠标（绝对）",
        };
    }

    private void ReleaseInteraction()
    {
        _output.ReleaseAll();
        _contactDown = false;
        _mouseDown = false;
        _penInRange = false;
        _relativeInRange = false;
        _relativeAccumX = 0;
        _relativeAccumY = 0;
        LastPenValues = default;
        LastPenValuesValid = false;
    }

    // MARK: - Hover

    private void HandleHover(in PenFrame frame, ReceiverSettings settings, PointerInputMode mode)
    {
        if (frame.Phase == TouchPhase.Began || frame.Phase == TouchPhase.Moved)
        {
            UpdateHoverMetrics(frame);
        }

        switch (mode)
        {
            case PointerInputMode.WindowsInkPen:
                HandlePenHover(frame);
                break;
            case PointerInputMode.MouseAbsolute:
                HandleMouseAbsoluteHover(frame);
                break;
            case PointerInputMode.MouseRelative:
                HandleMouseRelativeHover(frame, settings);
                break;
        }
    }

    private void HandlePenHover(in PenFrame frame)
    {
        if (frame.Phase == TouchPhase.Ended || frame.Phase == TouchPhase.Cancelled)
        {
            if (_contactDown)
            {
                // The iPad reports touch cancellation separately, but if the
                // hover stream vanishes while touching we must still lift.
                _output.PenUp(_lastScreenX, _lastScreenY, cancelled: true);
                _contactDown = false;
            }

            if (_penInRange)
            {
                _output.PenOutOfRange();
                _penInRange = false;
            }

            LastPenValues = default;
            LastPenValuesValid = true;
            return;
        }

        if (_contactDown)
        {
            return;
        }

        (int x, int y) = MapPoint(frame.X, frame.Y);
        _lastScreenX = x;
        _lastScreenY = y;

        var values = BuildHoverValues(frame);
        _output.PenHover(x, y, values);
        _penInRange = true;
    }

    private void HandleMouseAbsoluteHover(in PenFrame frame)
    {
        if (frame.Phase == TouchPhase.Ended || frame.Phase == TouchPhase.Cancelled)
        {
            return;
        }

        (int x, int y) = MapPoint(frame.X, frame.Y);
        _lastScreenX = x;
        _lastScreenY = y;
        _output.MouseMoveAbsolute(x, y);
    }

    private void HandleMouseRelativeHover(in PenFrame frame, ReceiverSettings settings)
    {
        switch (frame.Phase)
        {
            case TouchPhase.Began:
                _relativeInRange = true;
                SetRelativeReference(frame.X, frame.Y);
                break;
            case TouchPhase.Moved:
                if (!_relativeInRange)
                {
                    _relativeInRange = true;
                    SetRelativeReference(frame.X, frame.Y);
                }
                else
                {
                    ApplyRelativeDelta(frame.X, frame.Y, settings.RelativeSpeed);
                }

                break;
            case TouchPhase.Ended:
            case TouchPhase.Cancelled:
                _relativeInRange = false;
                _relativeAccumX = 0;
                _relativeAccumY = 0;
                break;
        }
    }

    private void UpdateHoverMetrics(in PenFrame frame)
    {
        bool nonZero = frame.Altitude != 0f || frame.Azimuth != 0f || frame.Roll != 0f;
        if (_hoverMetricsSeen || nonZero)
        {
            _hoverMetricsSeen = true;
            _lastHoverRollRadians = frame.Roll;
        }
    }

    // MARK: - Contact

    private void HandleTouch(in PenFrame frame, ReceiverSettings settings, PointerInputMode mode)
    {
        switch (mode)
        {
            case PointerInputMode.WindowsInkPen:
                HandlePenTouch(frame, settings);
                break;
            case PointerInputMode.MouseAbsolute:
                HandleMouseAbsoluteTouch(frame);
                break;
            case PointerInputMode.MouseRelative:
                HandleMouseRelativeTouch(frame, settings);
                break;
        }
    }

    private void HandlePenTouch(in PenFrame frame, ReceiverSettings settings)
    {
        (int x, int y) = MapPoint(frame.X, frame.Y);

        switch (frame.Phase)
        {
            case TouchPhase.Began:
                if (_contactDown)
                {
                    _output.PenUp(_lastScreenX, _lastScreenY, cancelled: false);
                    _contactDown = false;
                }

                _output.PenDown(x, y, BuildContactValues(frame, settings));
                _contactDown = true;
                _penInRange = true;
                break;

            case TouchPhase.Moved:
                if (!_contactDown)
                {
                    // A missing DOWN (for example the first frame after the
                    // receiver reconnects mid-stroke) must not turn into a
                    // dangling update; recover with a fresh pen down.
                    _output.PenDown(x, y, BuildContactValues(frame, settings));
                    _contactDown = true;
                    _penInRange = true;
                }
                else
                {
                    _output.PenMove(x, y, BuildContactValues(frame, settings));
                }

                break;

            case TouchPhase.Ended:
                if (_contactDown)
                {
                    _output.PenUp(x, y, cancelled: false);
                    _contactDown = false;
                    _penInRange = true;
                }

                LastPenValues = default;
                LastPenValuesValid = true;
                break;

            case TouchPhase.Cancelled:
                if (_contactDown)
                {
                    _output.PenUp(x, y, cancelled: true);
                    _contactDown = false;
                    _penInRange = true;
                }

                LastPenValues = default;
                LastPenValuesValid = true;
                break;
        }

        _lastScreenX = x;
        _lastScreenY = y;
    }

    private void HandleMouseAbsoluteTouch(in PenFrame frame)
    {
        (int x, int y) = MapPoint(frame.X, frame.Y);

        switch (frame.Phase)
        {
            case TouchPhase.Began:
                _output.MouseMoveAbsolute(x, y);
                if (!_mouseDown)
                {
                    _output.MouseLeft(true);
                    _mouseDown = true;
                }

                break;

            case TouchPhase.Moved:
                _output.MouseMoveAbsolute(x, y);
                if (!_mouseDown)
                {
                    _output.MouseLeft(true);
                    _mouseDown = true;
                }

                break;

            case TouchPhase.Ended:
            case TouchPhase.Cancelled:
                _output.MouseMoveAbsolute(x, y);
                if (_mouseDown)
                {
                    _output.MouseLeft(false);
                    _mouseDown = false;
                }

                break;
        }

        _lastScreenX = x;
        _lastScreenY = y;
    }

    private void HandleMouseRelativeTouch(in PenFrame frame, ReceiverSettings settings)
    {
        switch (frame.Phase)
        {
            case TouchPhase.Began:
                _relativeInRange = true;
                SetRelativeReference(frame.X, frame.Y);
                if (!_mouseDown)
                {
                    _output.MouseLeft(true);
                    _mouseDown = true;
                }

                break;

            case TouchPhase.Moved:
                if (!_relativeInRange)
                {
                    _relativeInRange = true;
                    SetRelativeReference(frame.X, frame.Y);
                }
                else
                {
                    ApplyRelativeDelta(frame.X, frame.Y, settings.RelativeSpeed);
                }

                if (!_mouseDown)
                {
                    _output.MouseLeft(true);
                    _mouseDown = true;
                }

                break;

            case TouchPhase.Ended:
            case TouchPhase.Cancelled:
                if (_mouseDown)
                {
                    _output.MouseLeft(false);
                    _mouseDown = false;
                }

                break;
        }
    }

    private PenValues BuildContactValues(in PenFrame frame, ReceiverSettings settings)
    {
        float roll = frame.Roll;
        if (settings.TransferHoverRotationToContact &&
            roll == 0f &&
            _lastHoverRollRadians != 0f)
        {
            roll = _lastHoverRollRadians;
        }

        (int tiltX, int tiltY) = PenMath.TiltFromApple(frame.Altitude, frame.Azimuth);
        var values = new PenValues(
            Pressure: PenMath.PressureToWindows(frame.Pressure, settings.PressureGamma),
            Rotation: PenMath.RotationToWindows(roll),
            TiltX: (short)tiltX,
            TiltY: (short)tiltY);
        LastPenValues = values;
        LastPenValuesValid = true;
        return values;
    }

    private PenValues BuildHoverValues(in PenFrame frame)
    {
        if (!_hoverMetricsSeen)
        {
            // The app compiled against the 16.2 SDK reports 0/0/0 when the
            // hover attitude APIs are unavailable. Sending altitude = 0 would
            // otherwise mean a perfectly flat pen and 90 degrees of tilt.
            var unsupported = new PenValues(0, 0, 0, 0);
            LastPenValues = unsupported;
            LastPenValuesValid = true;
            return unsupported;
        }

        (int tiltX, int tiltY) = PenMath.TiltFromApple(frame.Altitude, frame.Azimuth);
        var values = new PenValues(
            Pressure: 0,
            Rotation: PenMath.RotationToWindows(frame.Roll),
            TiltX: (short)tiltX,
            TiltY: (short)tiltY);
        LastPenValues = values;
        LastPenValuesValid = true;
        return values;
    }

    // MARK: - Relative movement

    private void SetRelativeReference(float normalizedX, float normalizedY)
    {
        _lastNormalizedX = Math.Clamp(normalizedX, 0f, 1f);
        _lastNormalizedY = Math.Clamp(normalizedY, 0f, 1f);
        _relativeAccumX = 0;
        _relativeAccumY = 0;
    }

    private void ApplyRelativeDelta(float normalizedX, float normalizedY, double speed)
    {
        float nx = Math.Clamp(normalizedX, 0f, 1f);
        float ny = Math.Clamp(normalizedY, 0f, 1f);

        double scaleX = Math.Max(1, _mappingRect.Width - 1) * speed;
        double scaleY = Math.Max(1, _mappingRect.Height - 1) * speed;

        _relativeAccumX += (nx - _lastNormalizedX) * scaleX;
        _relativeAccumY += (ny - _lastNormalizedY) * scaleY;
        _lastNormalizedX = nx;
        _lastNormalizedY = ny;

        int dx = (int)_relativeAccumX;
        int dy = (int)_relativeAccumY;
        if (dx == 0 && dy == 0)
        {
            return;
        }

        _relativeAccumX -= dx;
        _relativeAccumY -= dy;
        _output.MouseMoveRelative(dx, dy);
    }

    // MARK: - Mapping helpers

    private (int X, int Y) MapPoint(float normalizedX, float normalizedY)
    {
        return ScreenMap.MapNormalized(_mappingRect, normalizedX, normalizedY);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(InputRouter));
        }
    }
}
