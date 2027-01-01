using System;
using System.Buffers.Binary;

namespace BifrostReceiver.Protocol;

public static class ProtocolConstants
{
    public const int FrameSize = 38;
    public const int DefaultPort = 7878;
    public const byte Version = 1;
}

/// <summary>Frame kinds shared with Bifrost/PencilSample.swift.</summary>
public enum FrameKind : byte
{
    Unknown = 0,
    Touch = 1,
    Hover = 2,
    Shortcut = 3,
    Hello = 4,
}

public enum TouchPhase : byte
{
    Began = 1,
    Moved = 2,
    Ended = 3,
    Cancelled = 4,
}

/// <summary>
/// One 38-byte little-endian wire frame.
/// Keep in sync with Bifrost/PencilSample.swift on the iPad side.
/// </summary>
public struct PenFrame
{
    public FrameKind Kind;
    public TouchPhase Phase;
    public byte Action;

    public float X;
    public float Y;
    public float Pressure;
    public float Altitude;
    public float Azimuth;
    public float Roll;
    public float ZOffset;
    public double Timestamp;

    public ushort Modifiers;
    public ushort KeyCode;

    public float HelloWidth;
    public float HelloHeight;

    public static bool TryParse(ReadOnlySpan<byte> frame, out PenFrame parsed)
    {
        parsed = default;
        if (frame.Length < ProtocolConstants.FrameSize)
        {
            return false;
        }

        byte kindByte = frame[0];
        switch (kindByte)
        {
            case (byte)FrameKind.Touch:
            case (byte)FrameKind.Hover:
            {
                byte phaseByte = frame[1];
                if (phaseByte < (byte)TouchPhase.Began || phaseByte > (byte)TouchPhase.Cancelled)
                {
                    return false;
                }

                float x = BinaryPrimitives.ReadSingleLittleEndian(frame.Slice(2));
                float y = BinaryPrimitives.ReadSingleLittleEndian(frame.Slice(6));
                float pressure = BinaryPrimitives.ReadSingleLittleEndian(frame.Slice(10));
                float altitude = BinaryPrimitives.ReadSingleLittleEndian(frame.Slice(14));
                float azimuth = BinaryPrimitives.ReadSingleLittleEndian(frame.Slice(18));
                float roll = BinaryPrimitives.ReadSingleLittleEndian(frame.Slice(22));
                float zOffset = BinaryPrimitives.ReadSingleLittleEndian(frame.Slice(26));
                if (!IsFinite(x) || !IsFinite(y) || !IsFinite(pressure) || !IsFinite(altitude) ||
                    !IsFinite(azimuth) || !IsFinite(roll) || !IsFinite(zOffset))
                {
                    return false;
                }

                parsed = new PenFrame
                {
                    Kind = (FrameKind)kindByte,
                    Phase = (TouchPhase)phaseByte,
                    X = x,
                    Y = y,
                    Pressure = pressure,
                    Altitude = altitude,
                    Azimuth = azimuth,
                    Roll = roll,
                    ZOffset = zOffset,
                    Timestamp = BinaryPrimitives.ReadDoubleLittleEndian(frame.Slice(30)),
                };
                return true;
            }

            case (byte)FrameKind.Shortcut:
            {
                parsed = new PenFrame
                {
                    Kind = FrameKind.Shortcut,
                    Action = frame[1],
                    Modifiers = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(2)),
                    KeyCode = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(4)),
                };
                return true;
            }

            case (byte)FrameKind.Hello:
            {
                float width = BinaryPrimitives.ReadSingleLittleEndian(frame.Slice(2));
                float height = BinaryPrimitives.ReadSingleLittleEndian(frame.Slice(6));
                if (!IsFinite(width) || !IsFinite(height))
                {
                    return false;
                }

                parsed = new PenFrame
                {
                    Kind = FrameKind.Hello,
                    Action = frame[1],
                    HelloWidth = width,
                    HelloHeight = height,
                };
                return true;
            }

            default:
                // Future frame kinds still occupy a full 38-byte slot. Skipping
                // them keeps the stream aligned instead of disconnecting.
                parsed = new PenFrame { Kind = FrameKind.Unknown };
                return true;
        }
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}

/// <summary>Builds frames for tests, a fake iPad server, and the hello handshake.</summary>
public static class WireProtocol
{
    public static byte[] BuildHello(float width, float height)
    {
        var frame = new byte[ProtocolConstants.FrameSize];
        frame[0] = (byte)FrameKind.Hello;
        frame[1] = ProtocolConstants.Version;
        BinaryPrimitives.WriteSingleLittleEndian(frame.AsSpan(2), width);
        BinaryPrimitives.WriteSingleLittleEndian(frame.AsSpan(6), height);
        return frame;
    }

    public static byte[] BuildTouch(
        TouchPhase phase,
        float x,
        float y,
        float pressure,
        float altitude = 0,
        float azimuth = 0,
        float roll = 0,
        float zOffset = 0,
        double timestamp = 0)
    {
        return BuildPen(FrameKind.Touch, phase, x, y, pressure, altitude, azimuth, roll, zOffset, timestamp);
    }

    public static byte[] BuildHover(
        TouchPhase phase,
        float x,
        float y,
        float altitude = 0,
        float azimuth = 0,
        float roll = 0,
        float zOffset = 0,
        double timestamp = 0)
    {
        return BuildPen(FrameKind.Hover, phase, x, y, 0, altitude, azimuth, roll, zOffset, timestamp);
    }

    private static byte[] BuildPen(
        FrameKind kind,
        TouchPhase phase,
        float x,
        float y,
        float pressure,
        float altitude,
        float azimuth,
        float roll,
        float zOffset,
        double timestamp)
    {
        var frame = new byte[ProtocolConstants.FrameSize];
        frame[0] = (byte)kind;
        frame[1] = (byte)phase;
        BinaryPrimitives.WriteSingleLittleEndian(frame.AsSpan(2), x);
        BinaryPrimitives.WriteSingleLittleEndian(frame.AsSpan(6), y);
        BinaryPrimitives.WriteSingleLittleEndian(frame.AsSpan(10), pressure);
        BinaryPrimitives.WriteSingleLittleEndian(frame.AsSpan(14), altitude);
        BinaryPrimitives.WriteSingleLittleEndian(frame.AsSpan(18), azimuth);
        BinaryPrimitives.WriteSingleLittleEndian(frame.AsSpan(22), roll);
        BinaryPrimitives.WriteSingleLittleEndian(frame.AsSpan(26), zOffset);
        BinaryPrimitives.WriteDoubleLittleEndian(frame.AsSpan(30), timestamp);
        return frame;
    }

    public static byte[] BuildShortcut(ushort modifiers, ushort keyCode)
    {
        var frame = new byte[ProtocolConstants.FrameSize];
        frame[0] = (byte)FrameKind.Shortcut;
        frame[1] = 1; // press
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(2), modifiers);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4), keyCode);
        return frame;
    }
}
