using System;

namespace BifrostReceiver.Input;

/// <summary>
/// Low-level output used by <see cref="InputRouter"/>. Production code injects
/// into Windows; tests substitute a recording implementation.
/// </summary>
public interface IInputOutput : IDisposable
{
    bool PenDeviceAvailable { get; }

    void PenDown(int x, int y, PenValues values);
    void PenMove(int x, int y, PenValues values);
    void PenUp(int x, int y, bool cancelled);
    void PenHover(int x, int y, PenValues values);
    void PenOutOfRange();

    void MouseMoveAbsolute(int x, int y);
    void MouseMoveRelative(int dx, int dy);
    void MouseLeft(bool down);

    void SendShortcut(ushort modifiers, ushort keyCode);

    /// <summary>Lifts any held pen contact / mouse button before switching modes or disconnecting.</summary>
    void ReleaseAll();
}
