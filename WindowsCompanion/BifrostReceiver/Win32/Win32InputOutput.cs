using System;
using System.Runtime.InteropServices;
using BifrostReceiver.Core;
using BifrostReceiver.Input;

namespace BifrostReceiver.Win32;

/// <summary>Production <see cref="IInputOutput"/> backed by Windows Ink and SendInput.</summary>
public sealed class Win32InputOutput : IInputOutput
{
    private readonly PenInjector _pen;
    private bool _mouseDown;
    private long _lastMouseErrorTick;
    private long _lastKeyErrorTick;
    private bool _disposed;

    public Win32InputOutput()
    {
        _pen = new PenInjector();
        if (!_pen.IsAvailable)
        {
            Log.Warn($"Windows Ink 合成笔初始化失败（错误 {_pen.CreationError}），笔输入将降级为鼠标。");
        }
    }

    public bool PenDeviceAvailable => _pen.IsAvailable;

    public void PenDown(int x, int y, PenValues values) => _pen.PenDown(x, y, values);

    public void PenMove(int x, int y, PenValues values) => _pen.PenMove(x, y, values);

    public void PenUp(int x, int y, bool cancelled) => _pen.PenUp(x, y, cancelled);

    public void PenHover(int x, int y, PenValues values) => _pen.PenHover(x, y, values);

    public void PenOutOfRange() => _pen.PenOutOfRange();

    public void MouseMoveAbsolute(int x, int y)
    {
        if (!MouseInjector.MoveAbsolute(x, y))
        {
            LogMouseFailure("鼠标绝对移动注入失败");
        }
    }

    public void MouseMoveRelative(int dx, int dy)
    {
        if (!MouseInjector.MoveRelative(dx, dy))
        {
            LogMouseFailure("鼠标相对移动注入失败");
        }
    }

    public void MouseLeft(bool down)
    {
        bool ok = down ? MouseInjector.LeftDown() : MouseInjector.LeftUp();
        if (ok)
        {
            _mouseDown = down;
        }
        else
        {
            LogMouseFailure("鼠标左键注入失败");
        }
    }

    public void SendShortcut(ushort modifiers, ushort keyCode)
    {
        if (!KeyboardInjector.SendCombo(modifiers, keyCode))
        {
            long now = Environment.TickCount64;
            if (now - _lastKeyErrorTick >= 2000)
            {
                _lastKeyErrorTick = now;
                Log.Warn($"快捷键注入失败（mods=0x{modifiers:X} key=0x{keyCode:X}，错误 {Marshal.GetLastWin32Error()}）。");
            }
        }
    }

    public void ReleaseAll()
    {
        _pen.ReleaseAll();
        if (_mouseDown)
        {
            MouseInjector.LeftUp();
            _mouseDown = false;
        }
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
            ReleaseAll();
        }
        catch
        {
            // best effort
        }

        _pen.Dispose();
    }

    private void LogMouseFailure(string message)
    {
        long now = Environment.TickCount64;
        if (now - _lastMouseErrorTick < 2000)
        {
            return;
        }

        _lastMouseErrorTick = now;
        Log.Warn($"{message}（错误 {Marshal.GetLastWin32Error()}）。如果目标程序以管理员身份运行，请用相同权限运行接收端。");
    }
}
