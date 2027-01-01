namespace BifrostReceiver.Input;

/// <summary>Pen attributes already converted to Windows pointer units.</summary>
public readonly record struct PenValues(
    ushort Pressure,
    ushort Rotation,
    short TiltX,
    short TiltY,
    bool Barrel = false,
    bool Eraser = false);
