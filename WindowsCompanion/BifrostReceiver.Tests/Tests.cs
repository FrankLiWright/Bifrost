using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using BifrostReceiver.Core;
using BifrostReceiver.Display;
using BifrostReceiver.Input;
using BifrostReceiver.Protocol;
using BifrostReceiver.Transport;

namespace BifrostReceiver.Tests;

internal static class Tests
{
    // ---------------------------------------------------------------- protocol

    public static void FrameRoundTrip()
    {
        byte[] touchBytes = WireProtocol.BuildTouch(
            TouchPhase.Moved, 0.25f, 0.5f, 0.3f, 0.7f, 1.1f, 2.2f, 0.15f, 123.5);
        AssertTrue(PenFrame.TryParse(touchBytes, out PenFrame touch), "touch frame parses");
        AssertEqual(FrameKind.Touch, touch.Kind, "touch kind");
        AssertEqual(TouchPhase.Moved, touch.Phase, "touch phase");
        AssertNear(0.25, touch.X, 1e-6, "touch x");
        AssertNear(0.5, touch.Y, 1e-6, "touch y");
        AssertNear(0.3, touch.Pressure, 1e-6, "touch pressure");
        AssertNear(0.7, touch.Altitude, 1e-6, "touch altitude");
        AssertNear(1.1, touch.Azimuth, 1e-6, "touch azimuth");
        AssertNear(2.2, touch.Roll, 1e-6, "touch roll");
        AssertNear(0.15, touch.ZOffset, 1e-6, "touch z");
        AssertNear(123.5, touch.Timestamp, 1e-9, "touch timestamp");

        AssertTrue(PenFrame.TryParse(WireProtocol.BuildHover(TouchPhase.Began, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f), out PenFrame hover), "hover frame parses");
        AssertEqual(FrameKind.Hover, hover.Kind, "hover kind");
        AssertEqual(TouchPhase.Began, hover.Phase, "hover phase");
        AssertNear(0.5, hover.Roll, 1e-6, "hover roll");
        AssertNear(0.6f, hover.ZOffset, 1e-6, "hover z");

        AssertTrue(PenFrame.TryParse(WireProtocol.BuildShortcut(0x3, 0xDB), out PenFrame shortcut), "shortcut frame parses");
        AssertEqual(FrameKind.Shortcut, shortcut.Kind, "shortcut kind");
        AssertEqual((ushort)0x3, shortcut.Modifiers, "shortcut modifiers");
        AssertEqual((ushort)0xDB, shortcut.KeyCode, "shortcut key");

        AssertTrue(PenFrame.TryParse(WireProtocol.BuildHello(2560, 1600), out PenFrame hello), "hello frame parses");
        AssertEqual(FrameKind.Hello, hello.Kind, "hello kind");
        AssertEqual(2560f, hello.HelloWidth, "hello width");
        AssertEqual(1600f, hello.HelloHeight, "hello height");

        var unknown = new byte[ProtocolConstants.FrameSize];
        unknown[0] = 9;
        AssertTrue(PenFrame.TryParse(unknown, out PenFrame ignored), "unknown frame is skipped");
        AssertEqual(FrameKind.Unknown, ignored.Kind, "unknown kind");

        var badPhase = (byte[])WireProtocol.BuildTouch(TouchPhase.Moved, 0, 0, 0).Clone();
        badPhase[1] = 9;
        AssertFalse(PenFrame.TryParse(badPhase, out _), "invalid phase rejected");

        var nan = (byte[])WireProtocol.BuildTouch(TouchPhase.Moved, 0, 0, 0).Clone();
        BinaryPrimitives.WriteSingleLittleEndian(nan.AsSpan(2), float.NaN);
        AssertFalse(PenFrame.TryParse(nan, out _), "NaN rejected");
    }

    public static void FrameReaderHandlesPartialReadsAndErrors()
    {
        byte[] first = WireProtocol.BuildTouch(TouchPhase.Began, 0.1f, 0.2f, 0.3f);
        byte[] second = WireProtocol.BuildHover(TouchPhase.Moved, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f);
        var data = new byte[first.Length + second.Length];
        first.CopyTo(data, 0);
        second.CopyTo(data, first.Length);

        using (var stream = new ChunkedReadStream(data, 1))
        {
            var reader = new FrameReader(stream);
            AssertEqual(FrameReadStatus.Frame, reader.ReadNext(out PenFrame frame1), "first frame");
            AssertEqual(TouchPhase.Began, frame1.Phase, "first frame phase");
            AssertEqual(FrameReadStatus.Frame, reader.ReadNext(out PenFrame frame2), "second frame");
            AssertEqual(TouchPhase.Moved, frame2.Phase, "second frame phase");
            AssertEqual(FrameReadStatus.EndOfStream, reader.ReadNext(out _), "EOF");
        }

        var malformed = (byte[])WireProtocol.BuildTouch(TouchPhase.Moved, 0, 0, 0).Clone();
        malformed[1] = 200;
        var mixed = new byte[malformed.Length + second.Length];
        malformed.CopyTo(mixed, 0);
        second.CopyTo(mixed, malformed.Length);

        using (var stream = new MemoryStream(mixed))
        {
            var reader = new FrameReader(stream);
            AssertEqual(FrameReadStatus.ParseError, reader.ReadNext(out _), "malformed frame reports ParseError");
            AssertEqual(FrameReadStatus.Frame, reader.ReadNext(out PenFrame frame), "stream stays aligned");
            AssertEqual(FrameKind.Hover, frame.Kind, "frame after bad frame");
        }
    }

    // ---------------------------------------------------------------- math

    public static void PenMathConversions()
    {
        const float halfPi = (float)(Math.PI / 2.0);
        const float quarterPi = (float)(Math.PI / 4.0);
        const float sixthPi = (float)(Math.PI / 6.0);

        (int tx, int ty) = PenMath.TiltFromApple(halfPi, 0.7f);
        AssertEqual(0, tx, "vertical pen tilt x");
        AssertEqual(0, ty, "vertical pen tilt y");

        (tx, ty) = PenMath.TiltFromApple(quarterPi, 0f);
        AssertEqual(45, tx, "45 deg tilt x");
        AssertEqual(0, ty, "45 deg tilt y");

        (tx, ty) = PenMath.TiltFromApple(quarterPi, halfPi);
        AssertEqual(0, tx, "tilt x at azimuth 90");
        AssertEqual(45, ty, "tilt y at azimuth 90");

        (double dx, double dy) = PenMath.TiltFromAppleDegrees(sixthPi, quarterPi);
        double expected = Math.Atan(Math.Cos(Math.PI / 4) / Math.Tan(Math.PI / 6)) * 180 / Math.PI;
        AssertNear(expected, dx, 1e-4, "spherical tilt x");
        AssertNear(expected, dy, 1e-4, "spherical tilt y");

        (dx, dy) = PenMath.TiltFromAppleDegrees(0f, 0f);
        AssertNear(90, dx, 1e-9, "flat pen +X");
        AssertNear(0, dy, 1e-9, "flat pen +Y");
        (dx, dy) = PenMath.TiltFromAppleDegrees(0f, halfPi);
        AssertNear(0, dx, 1e-9, "flat pen azimuth 90 x");
        AssertNear(90, dy, 1e-9, "flat pen azimuth 90 y");
        (dx, dy) = PenMath.TiltFromAppleDegrees(0f, quarterPi);
        AssertNear(90, dx, 1e-9, "flat pen diagonal x");
        AssertNear(90, dy, 1e-9, "flat pen diagonal y");

        AssertNear(0.25, PenMath.ApplyPressureCurve(0.25f, 1.0), 1e-6, "linear pressure");
        AssertNear(0.0625, PenMath.ApplyPressureCurve(0.25f, 2.0), 1e-6, "quadratic pressure");
        AssertNear(0.5, PenMath.ApplyPressureCurve(0.25f, 0.5), 1e-6, "soft pressure");
        AssertEqual((ushort)512, PenMath.PressureToWindows(0.5f, 1.0), "0.5 -> 512");
        AssertEqual((ushort)1024, PenMath.PressureToWindows(1.0f, 1.0), "1.0 -> 1024");
        AssertEqual((ushort)0, PenMath.PressureToWindows(-1.0f, 1.0), "negative pressure clamped");
        AssertEqual((ushort)256, PenMath.PressureToWindows(0.5f, 2.0), "gamma pressure to windows");

        AssertEqual((ushort)0, PenMath.RotationToWindows(0f), "rotation zero");
        AssertEqual((ushort)90, PenMath.RotationToWindows(halfPi), "rotation 90");
        AssertEqual((ushort)270, PenMath.RotationToWindows(-halfPi), "rotation -90");
        AssertEqual((ushort)0, PenMath.RotationToWindows((float)(2 * Math.PI)), "rotation 360");
    }

    // ---------------------------------------------------------------- display mapping

    public static void ScreenMapping()
    {
        var monitors = new[]
        {
            new MonitorInfo(@"\\.\DISPLAY1", new Rectangle(0, 0, 1920, 1080), true),
            new MonitorInfo(@"\\.\DISPLAY2", new Rectangle(-1920, 0, 1920, 1080), false),
            new MonitorInfo(@"\\.\DISPLAY3", new Rectangle(1920, 0, 2560, 1440), false),
        };

        AssertEqual(new Rectangle(0, 0, 1920, 1080), ScreenMap.ResolveTarget(monitors, DisplayMappingMode.PrimaryDisplay, null), "primary target");
        AssertEqual(new Rectangle(-1920, 0, 6400, 1440), ScreenMap.ResolveTarget(monitors, DisplayMappingMode.AllDisplays, null), "all displays target");
        AssertEqual(new Rectangle(1920, 0, 2560, 1440), ScreenMap.ResolveTarget(monitors, DisplayMappingMode.SpecificDisplay, @"\\.\DISPLAY3"), "specific target");
        AssertEqual(new Rectangle(0, 0, 1920, 1080), ScreenMap.ResolveTarget(monitors, DisplayMappingMode.SpecificDisplay, @"\\.\MISSING"), "missing monitor fallback");
        AssertEqual(Rectangle.Empty, ScreenMap.ResolveTarget(Array.Empty<MonitorInfo>(), DisplayMappingMode.PrimaryDisplay, null), "no monitors");

        var target = new Rectangle(100, 200, 1920, 1080);
        AssertEqual((100, 200), ScreenMap.MapNormalized(target, 0f, 0f), "map top-left");
        AssertEqual((2019, 1279), ScreenMap.MapNormalized(target, 1f, 1f), "map bottom-right");
        AssertEqual((100, 200), ScreenMap.MapNormalized(target, -1f, -1f), "map clamps low");
        AssertEqual((2019, 1279), ScreenMap.MapNormalized(target, 5f, 5f), "map clamps high");

        var negative = new Rectangle(-1920, 0, 1920, 1080);
        AssertEqual((-1920, 0), ScreenMap.MapNormalized(negative, 0f, 0f), "negative monitor left");
        AssertEqual((-1, 1079), ScreenMap.MapNormalized(negative, 1f, 1f), "negative monitor right");

        var empty = new Rectangle(7, 9, 0, 0);
        AssertEqual((7, 9), ScreenMap.MapNormalized(empty, 1f, 1f), "empty target");

        IReadOnlyList<MonitorInfo> actual = ScreenMap.EnumerateMonitors();
        AssertTrue(actual.Count >= 1, "at least one real monitor");
        AssertTrue(actual.Any(m => m.IsPrimary), "one monitor is primary");
    }

    // ---------------------------------------------------------------- input router: pen

    public static void RouterPenPressureTiltRotationHover()
    {
        var output = new TestInputOutput();
        using var router = new InputRouter(output);
        var rect = new Rectangle(100, 200, 1000, 500);
        var settings = new ReceiverSettings
        {
            InputMode = PointerInputMode.WindowsInkPen,
            PressureGamma = 2.0,
        };
        router.BeginConnection(rect, settings);
        output.Calls.Clear();

        const float quarterPi = (float)(Math.PI / 4.0);

        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Began, 0f, 0f, quarterPi, 0f, 1.0f)), settings);
        CallRecord hover = Last(output);
        AssertEqual("PenHover", hover.Method, "hover call");
        AssertEqual((100, 200), (hover.X, hover.Y), "hover position");
        AssertEqual((ushort)0, hover.Values.Pressure, "hover pressure");
        AssertEqual((short)45, hover.Values.TiltX, "hover tilt x");
        AssertEqual((short)0, hover.Values.TiltY, "hover tilt y");
        AssertEqual(PenMath.RotationToWindows(1.0f), hover.Values.Rotation, "hover rotation");

        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Moved, 0.2f, 0.4f, quarterPi, 0f, 1.0f)), settings);
        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Began, 0.25f, 0.5f, 0.5f, quarterPi, 0f, 0f)), settings);
        CallRecord down = Last(output);
        AssertEqual("PenDown", down.Method, "pen down call");
        AssertEqual(ScreenMap.MapNormalized(rect, 0.25f, 0.5f), (down.X, down.Y), "pen down position");
        AssertEqual((ushort)256, down.Values.Pressure, "pen pressure with gamma 2");
        AssertEqual((short)45, down.Values.TiltX, "pen tilt x");
        AssertEqual((short)0, down.Values.TiltY, "pen tilt y");
        AssertEqual(PenMath.RotationToWindows(1.0f), down.Values.Rotation, "hover roll carried into contact");
        AssertTrue(router.LastPenValuesValid, "last pen values are tracked");
        AssertEqual((ushort)256, router.LastPenValues.Pressure, "tracked pen pressure");
        AssertEqual((short)45, router.LastPenValues.TiltX, "tracked pen tilt x");
        AssertEqual((short)0, router.LastPenValues.TiltY, "tracked pen tilt y");

        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Moved, 0.3f, 0.6f, 0.9f, quarterPi, 0f, 0f)), settings);
        CallRecord move = Last(output);
        AssertEqual("PenMove", move.Method, "pen move call");
        AssertEqual((ushort)829, move.Values.Pressure, "moved pressure");
        AssertEqual(PenMath.RotationToWindows(1.0f), move.Values.Rotation, "moved rotation carried");

        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Ended, 0.3f, 0.6f, 0.2f, quarterPi, 0f, 0f)), settings);
        AssertEqual("PenUp", Last(output).Method, "pen up call");
        AssertFalse(Last(output).Cancelled, "normal pen up is not cancelled");
        AssertEqual("PenUp", Last(output).Method, "pen up method");

        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Ended, 0.3f, 0.6f)), settings);
        AssertEqual("PenOutOfRange", Last(output).Method, "hover end leaves range");

        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Cancelled, 0.3f, 0.6f, 0.1f)), settings);
        // No contact is down after End; the cancelled frame must not synthesize a stroke.

        // Cancellation while down marks the up as cancelled.
        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Began, 0.3f, 0.6f, 0.1f, quarterPi, 0f, 0f)), settings);
        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Cancelled, 0.3f, 0.6f, 0.1f, quarterPi, 0f, 0f)), settings);
        AssertEqual("PenUp", Last(output).Method, "cancelled pen up");
        AssertTrue(Last(output).Cancelled, "cancelled flag set");
    }

    public static void RouterHoverMetricsUnavailableAndRecovery()
    {
        var output = new TestInputOutput();
        using var router = new InputRouter(output);
        var settings = new ReceiverSettings { InputMode = PointerInputMode.WindowsInkPen };
        router.BeginConnection(new Rectangle(0, 0, 1000, 500), settings);
        output.Calls.Clear();

        // Older iPadOS hover reports 0/0/0 even though it has no attitude APIs.
        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Began, 0.5f, 0.5f)), settings);
        CallRecord hover = Last(output);
        AssertEqual("PenHover", hover.Method, "hover call");
        AssertEqual((short)0, hover.Values.TiltX, "unknown hover tilt x is zero");
        AssertEqual((short)0, hover.Values.TiltY, "unknown hover tilt y is zero");
        AssertEqual((ushort)0, hover.Values.Rotation, "unknown hover rotation is zero");
        AssertTrue(router.LastPenValuesValid, "unsupported hover still records zero pen values");
        AssertEqual((short)0, router.LastPenValues.TiltX, "tracked unsupported hover tilt");
        AssertEqual((ushort)0, router.LastPenValues.Rotation, "tracked unsupported hover rotation");

        // Once a non-zero attitude appears the receiver trusts hover attitude,
        // including values that later return to zero.
        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Moved, 0.5f, 0.5f, (float)(Math.PI / 4), 0f, 0.5f)), settings);
        AssertEqual((short)45, Last(output).Values.TiltX, "hover tilt becomes available");
        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Moved, 0.5f, 0.5f, 0f, 0f, 0f)), settings);
        AssertEqual((short)90, Last(output).Values.TiltX, "flat hover after support seen is 90 degrees");
        AssertEqual((ushort)0, Last(output).Values.Rotation, "hover roll updates to zero");
    }

    public static void RouterTouchWithoutBeginRecoversAndModeSwitchReleases()
    {
        var output = new TestInputOutput();
        using var router = new InputRouter(output);
        var rect = new Rectangle(0, 0, 1000, 500);
        var penSettings = new ReceiverSettings { InputMode = PointerInputMode.WindowsInkPen };
        router.BeginConnection(rect, penSettings);
        output.Calls.Clear();

        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Moved, 0.5f, 0.5f, 0.4f)), penSettings);
        AssertEqual("PenDown", Last(output).Method, "missing began recovers with pen down");

        var mouseSettings = penSettings.Clone();
        mouseSettings.InputMode = PointerInputMode.MouseAbsolute;
        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Moved, 0.6f, 0.6f, 0.4f)), mouseSettings);
        CallRecord[] tail = output.Calls.Skip(Math.Max(0, output.Calls.Count - 3)).ToArray();
        AssertEqual("ReleaseAll", tail[0].Method, "mode switch releases pen");
        AssertEqual("MouseMoveAbsolute", tail[1].Method, "mode switch moves mouse");
        AssertEqual("LeftDown", tail[2].Method, "mouse mode presses left button");
        AssertTrue(router.ActiveBackend.Contains("鼠标"), "active backend changes to mouse");
        AssertFalse(router.LastPenValuesValid, "mouse mode clears tracked pen values");

        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Ended, 0.6f, 0.6f, 0.4f)), mouseSettings);
        AssertEqual("LeftUp", Last(output).Method, "mouse releases on end");

        // Switching back to pen releases whatever mouse state is active.
        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Began, 0.5f, 0.5f, 0.4f)), mouseSettings);
        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Began, 0.5f, 0.5f, 0.7f, 0f, 0f)), penSettings);
        AssertTrue(output.Calls.Any(c => c.Method == "ReleaseAll"), "switch back releases mouse");
        AssertEqual("PenHover", Last(output).Method, "pen mode resumes");
        AssertTrue(router.ActiveBackend.Contains("Windows Ink"), "active backend changes to pen");
    }

    public static void RouterFallsBackToMouseWhenPenUnavailable()
    {
        var output = new TestInputOutput { PenDeviceAvailable = false };
        using var router = new InputRouter(output);
        var settings = new ReceiverSettings { InputMode = PointerInputMode.WindowsInkPen };
        router.BeginConnection(new Rectangle(10, 20, 1000, 500), settings);
        output.Calls.Clear();

        AssertTrue(router.ActiveBackend.Contains("回退"), "backend reports fallback");

        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Moved, 0.5f, 0.5f)), settings);
        AssertEqual("MouseMoveAbsolute", Last(output).Method, "fallback hover moves mouse");
        AssertEqual(ScreenMap.MapNormalized(new Rectangle(10, 20, 1000, 500), 0.5f, 0.5f), (Last(output).X, Last(output).Y), "fallback hover position");

        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Began, 0.5f, 0.5f, 0.5f)), settings);
        AssertEqual("LeftDown", Last(output).Method, "fallback touch clicks left");
        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Ended, 0.5f, 0.5f, 0.5f)), settings);
        AssertEqual("LeftUp", Last(output).Method, "fallback touch releases left");
    }

    public static void RouterShortcut()
    {
        var output = new TestInputOutput();
        using var router = new InputRouter(output);
        var settings = new ReceiverSettings();
        router.BeginConnection(new Rectangle(0, 0, 1000, 500), settings);
        output.Calls.Clear();

        router.Handle(Parse(WireProtocol.BuildShortcut(1, 0x5A)), settings);
        CallRecord shortcut = Last(output);
        AssertEqual("Shortcut", shortcut.Method, "shortcut injected");
        AssertEqual((ushort)1, shortcut.Modifiers, "shortcut modifiers");
        AssertEqual((ushort)0x5A, shortcut.KeyCode, "shortcut key");
    }

    // ---------------------------------------------------------------- input router: mouse modes

    public static void RouterMouseAbsolute()
    {
        var output = new TestInputOutput();
        using var router = new InputRouter(output);
        var rect = new Rectangle(100, 200, 1000, 500);
        var settings = new ReceiverSettings { InputMode = PointerInputMode.MouseAbsolute };
        router.BeginConnection(rect, settings);
        output.Calls.Clear();

        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Moved, 0.5f, 0.5f)), settings);
        AssertEqual("MouseMoveAbsolute", Last(output).Method, "hover moves absolute mouse");
        AssertEqual(ScreenMap.MapNormalized(rect, 0.5f, 0.5f), (Last(output).X, Last(output).Y), "absolute hover coordinates");

        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Began, 0.25f, 0.5f, 0.5f)), settings);
        AssertEqual("LeftDown", Last(output).Method, "absolute touch presses left");
        int afterDown = output.Calls.Count;
        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Moved, 0.5f, 0.5f, 0.5f)), settings);
        AssertEqual(afterDown + 1, output.Calls.Count, "mouse move adds one call");
        AssertEqual("MouseMoveAbsolute", Last(output).Method, "mouse moved");
        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Ended, 0.5f, 0.5f, 0.5f)), settings);
        AssertEqual("LeftUp", Last(output).Method, "absolute touch releases left");
    }

    public static void RouterMouseRelative()
    {
        var output = new TestInputOutput();
        using var router = new InputRouter(output);
        var rect = new Rectangle(0, 0, 1001, 501);
        var settings = new ReceiverSettings
        {
            InputMode = PointerInputMode.MouseRelative,
            RelativeSpeed = 1.0,
        };
        router.BeginConnection(rect, settings);
        output.Calls.Clear();

        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Began, 0.25f, 0.25f)), settings);
        AssertEqual(0, output.Calls.Count, "hover enter does not move relative cursor");

        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Moved, 0.375f, 0.5f)), settings);
        CallRecord move = Last(output);
        AssertEqual("MouseMoveRelative", move.Method, "relative hover move");
        AssertEqual((125, 125), (move.X, move.Y), "relative pixel deltas");

        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Ended, 0.375f, 0.5f)), settings);
        int afterEnd = output.Calls.Count;
        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Began, 0.5f, 0.5f, 0.5f)), settings);
        AssertEqual(afterEnd + 1, output.Calls.Count, "relative touch began only presses");
        AssertEqual("LeftDown", Last(output).Method, "relative touch presses");
        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Moved, 0.625f, 0.75f, 0.5f)), settings);
        AssertEqual("MouseMoveRelative", Last(output).Method, "relative touch moves");
        AssertEqual((125, 125), (Last(output).X, Last(output).Y), "relative touch deltas");
        router.Handle(Parse(WireProtocol.BuildTouch(TouchPhase.Ended, 0.625f, 0.75f, 0.5f)), settings);
        AssertEqual("LeftUp", Last(output).Method, "relative touch releases");

        settings.RelativeSpeed = 2.0;
        router.BeginConnection(rect, settings);
        output.Calls.Clear();
        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Began, 0.25f, 0.25f)), settings);
        router.Handle(Parse(WireProtocol.BuildHover(TouchPhase.Moved, 0.375f, 0.5f)), settings);
        AssertEqual((250, 250), (Last(output).X, Last(output).Y), "relative speed multiplier");
    }

    // ---------------------------------------------------------------- usb mux

    public static void UsbMuxListDevicesWithMock()
    {
        using var server = new MockUsbMuxServer();
        IReadOnlyList<UsbDevice> devices = UsbMuxClient.ListDevices(
            muxPort: server.Port,
            timeoutMs: 2000);
        AssertEqual(1, devices.Count, "one usb device listed");
        AssertEqual(7u, devices[0].DeviceId, "device id");
        AssertEqual("USB", devices[0].ConnectionType, "connection type");
        AssertEqual("TESTIPAD123", devices[0].SerialNumber, "serial");
    }

    public static void UsbMuxConnectThroughMock()
    {
        using var server = new MockUsbMuxServer();
        using UsbMuxClient mux = UsbMuxClient.ConnectThroughUsb(
            serialFilter: null,
            devicePort: 7878,
            cancellationToken: CancellationToken.None,
            muxPort: server.Port,
            timeoutMs: 2000);

        AssertEqual("TESTIPAD123", mux.Device.SerialNumber, "connected device serial");
        AssertTrue(server.ConnectRequest.Task.Wait(2000), "mock saw connect");
        UsbConnectRequest request = server.ConnectRequest.Task.Result;
        AssertEqual(7u, request.DeviceId, "connect device id");
        AssertEqual((ushort)0xC61E, request.PortNumber, "port 7878 is sent network byte order");

        // The returned stream is the tunnel; write a hello to prove it stayed open.
        byte[] hello = WireProtocol.BuildHello(1920, 1080);
        mux.Stream.Write(hello, 0, hello.Length);
        mux.Stream.Flush();
    }

    // ---------------------------------------------------------------- engine

    public static void EngineLanEndToEnd()
    {
        var frames = new List<byte[]>
        {
            WireProtocol.BuildHover(TouchPhase.Began, 0.1f, 0.2f, (float)(Math.PI / 4), 0f, 1.0f),
            WireProtocol.BuildHover(TouchPhase.Moved, 0.2f, 0.3f, (float)(Math.PI / 4), 0f, 1.0f),
            WireProtocol.BuildTouch(TouchPhase.Began, 0.3f, 0.4f, 0.5f, (float)(Math.PI / 4), 0f, 0f),
            WireProtocol.BuildTouch(TouchPhase.Moved, 0.4f, 0.5f, 0.8f, (float)(Math.PI / 4), 0f, 0f),
            WireProtocol.BuildTouch(TouchPhase.Ended, 0.4f, 0.5f, 0.2f, (float)(Math.PI / 4), 0f, 0f),
            WireProtocol.BuildShortcut(1, 0x5A),
            WireProtocol.BuildTouch(TouchPhase.Began, 0.5f, 0.5f, 0.3f, (float)(Math.PI / 4), 0f, 0f),
        };

        using var server = new FakeIpadServer(frames);
        var settings = new ReceiverSettings
        {
            ConnectionMode = ConnectionMode.LanOnly,
            LanHost = "127.0.0.1",
            LanPort = server.Port,
            InputMode = PointerInputMode.WindowsInkPen,
            MappingMode = DisplayMappingMode.PrimaryDisplay,
            PressureGamma = 1.0,
            TransferHoverRotationToContact = true,
        };

        Rectangle target = ScreenMap.TargetForSettings(settings);
        var output = new TestInputOutput { PenDeviceAvailable = true };
        using var engine = new ReceiverEngine(
            settings,
            outputFactory: () => output);

        engine.Start();

        AssertTrue(
            TestWait.For(() =>
            {
                ReceiverStatusSnapshot s = engine.GetStatus();
                return s.Connected && s.Samples >= 6;
            }, 5000),
            "engine connected and received frames");

        AssertTrue(server.HelloReceived.Task.Wait(3000), "iPad side received hello");
        (float width, float height) = server.HelloReceived.Task.Result;
        AssertEqual((float)target.Width, width, "hello width");
        AssertEqual((float)target.Height, height, "hello height");

        ReceiverStatusSnapshot status = engine.GetStatus();
        AssertEqual(true, status.Connected, "connected status");
        AssertEqual("局域网", status.Transport, "LAN transport label");
        AssertEqual(target.Width, status.MappingWidth, "mapped width");
        AssertEqual(target.Height, status.MappingHeight, "mapped height");
        AssertEqual("Windows Ink 笔", status.InputBackend, "pen backend");
        AssertTrue(status.WindowsPenValuesValid, "windows pen telemetry active");
        AssertEqual(307, status.WindowsPressure, "windows pressure from last contact sample");
        AssertEqual(45, status.WindowsTiltX, "windows tilt x from last contact sample");
        AssertEqual(0, status.WindowsTiltY, "windows tilt y from last contact sample");
        AssertEqual(
            (int)PenMath.RotationToWindows(1.0f),
            status.WindowsRotation,
            "windows rotation carried from hover");

        CallRecord firstDown = output.Calls.First(c => c.Method == "PenDown");
        AssertEqual((ushort)512, firstDown.Values.Pressure, "first pen pressure");
        AssertEqual((short)45, firstDown.Values.TiltX, "first pen tilt");
        AssertEqual(PenMath.RotationToWindows(1.0f), firstDown.Values.Rotation, "hover roll carried into stroke");
        AssertEqual(
            ScreenMap.MapNormalized(target, 0.3f, 0.4f),
            (firstDown.X, firstDown.Y),
            "first pen down screen position");

        AssertTrue(
            output.Calls.Any(c => c.Method == "PenHover" && c.Values.TiltX == 45 && c.Values.Rotation == PenMath.RotationToWindows(1.0f)),
            "hover with tilt and rotation injected");
        AssertTrue(
            output.Calls.Any(c => c.Method == "Shortcut" && c.Modifiers == 1 && c.KeyCode == 0x5A),
            "Ctrl+Z shortcut injected");

        engine.Stop(2000);
        AssertTrue(TestWait.For(() => !engine.GetStatus().Running, 2000), "engine stopped");
        AssertEqual("ReleaseAll", output.Calls[^1].Method, "stop lifts held pen");
    }

    public static void EngineAutoFallsBackToLan()
    {
        var lanStream = new BlockingStream();
        var connector = new FakeTransportConnector
        {
            Usb = (_, _) => throw new InvalidOperationException("usb down"),
            Lan = (_, _) => new ReceiverConnection(
                lanStream,
                "fake-lan",
                "fake:1",
                "fake-device"),
        };

        var settings = new ReceiverSettings
        {
            ConnectionMode = ConnectionMode.Auto,
            LanHost = "fake-lan-host",
            InputMode = PointerInputMode.WindowsInkPen,
        };
        var output = new TestInputOutput { PenDeviceAvailable = true };
        using var engine = new ReceiverEngine(
            settings,
            connector: connector,
            outputFactory: () => output);

        engine.Start();

        AssertTrue(
            TestWait.For(() => engine.GetStatus().Connected, 3000),
            "engine connected through LAN fallback");
        AssertTrue(connector.UsbAttempts >= 1, "USB was tried first");
        AssertTrue(connector.LanAttempts == 1, "LAN was tried once");
        AssertEqual("fake-lan", engine.GetStatus().Transport, "fallback transport label");

        engine.Stop(1000);
        AssertTrue(TestWait.For(() => !engine.GetStatus().Running, 2000), "fallback engine stopped");
    }

    // ---------------------------------------------------------------- settings

    public static void SettingsNormalizeAndComparison()
    {
        var settings = new ReceiverSettings
        {
            LanHost = "  192.168.1.23  ",
            LanPort = 0,
            PressureGamma = 99,
            RelativeSpeed = 0,
            UsbSerialFilter = "   ",
            MonitorDevice = "  ",
        };
        settings.Normalize();
        AssertEqual("192.168.1.23", settings.LanHost, "lan host trimmed");
        AssertEqual(7878, settings.LanPort, "invalid port defaulted");
        AssertEqual(4.0, settings.PressureGamma, "gamma clamped");
        AssertEqual(0.1, settings.RelativeSpeed, "speed clamped");
        AssertEqual<string?>(null, settings.UsbSerialFilter, "empty serial filter cleared");
        AssertEqual<string?>(null, settings.MonitorDevice, "empty monitor cleared");

        var baseSettings = new ReceiverSettings { LanHost = "a", LanPort = 7878 };
        var clone = baseSettings.Clone();
        AssertFalse(baseSettings.ConnectionAffectingChanged(clone), "identical clone");
        clone.PressureGamma = 0.5;
        AssertFalse(baseSettings.ConnectionAffectingChanged(clone), "input setting does not reconnect");
        clone.LanPort = 7879;
        AssertTrue(baseSettings.ConnectionAffectingChanged(clone), "port change reconnects");
        var mappingChange = baseSettings.Clone();
        mappingChange.MappingMode = DisplayMappingMode.AllDisplays;
        AssertTrue(baseSettings.ConnectionAffectingChanged(mappingChange), "mapping change reconnects");
    }

    // ---------------------------------------------------------------- helpers

    private static PenFrame Parse(byte[] bytes)
    {
        if (!PenFrame.TryParse(bytes, out PenFrame frame))
        {
            throw new InvalidOperationException("frame did not parse");
        }

        return frame;
    }

    private static CallRecord Last(TestInputOutput output) => output.Calls[^1];

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    private static void AssertFalse(bool condition, string message) => AssertTrue(!condition, message);

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"{message}: expected {expected}, got {actual}");
        }
    }

    private static void AssertEqual((int X, int Y) expected, (int X, int Y) actual, string message)
    {
        if (expected != actual)
        {
            throw new Exception($"{message}: expected {expected}, got {actual}");
        }
    }

    private static void AssertNear(double expected, double actual, double tolerance, string message)
    {
        if (Math.Abs(expected - actual) > tolerance)
        {
            throw new Exception($"{message}: expected {expected}, got {actual}");
        }
    }
}
