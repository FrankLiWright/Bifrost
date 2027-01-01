using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using BifrostReceiver.Display;
using BifrostReceiver.Input;
using BifrostReceiver.Protocol;
using BifrostReceiver.Transport;
using BifrostReceiver.Win32;

namespace BifrostReceiver.Core;

/// <summary>
/// Owns the worker thread that keeps looking for the iPad (USB first, then the
/// configured LAN address), reads frames, and feeds them to the input router.
/// </summary>
public sealed class ReceiverEngine : IDisposable
{
    private const int RetryDelayMs = 1500;

    private readonly object _lifecycleGate = new();
    private readonly object _statusGate = new();
    private readonly object _connectionGate = new();
    private readonly object _settingsGate = new();
    private readonly ITransportConnector _connector;
    private readonly Func<IInputOutput> _outputFactory;
    private readonly StatusState _status = new();

    private volatile ReceiverSettings _settings;
    private Thread? _thread;
    private CancellationTokenSource? _runCts;
    private ReceiverConnection? _activeConnection;
    private int _restartFlag;
    private volatile bool _disposed;

    public ReceiverEngine(
        ReceiverSettings settings,
        ITransportConnector? connector = null,
        Func<IInputOutput>? outputFactory = null)
    {
        if (settings is null)
        {
            throw new ArgumentNullException(nameof(settings));
        }

        _settings = settings.Clone();
        _settings.Normalize();
        _connector = connector ?? new DefaultTransportConnector();
        _outputFactory = outputFactory ?? (() => new Win32InputOutput());
    }

    public bool IsRunning
    {
        get
        {
            lock (_lifecycleGate)
            {
                return _thread is { IsAlive: true };
            }
        }
    }

    public ReceiverStatusSnapshot GetStatus()
    {
        lock (_statusGate)
        {
            return new ReceiverStatusSnapshot(
                Running: _status.Running,
                Connected: _status.Connected,
                Transport: _status.Transport,
                Endpoint: _status.Endpoint,
                Device: _status.Device,
                Message: _status.Message,
                InputBackend: _status.InputBackend,
                PenAvailable: _status.PenAvailable,
                MappingWidth: _status.MappingWidth,
                MappingHeight: _status.MappingHeight,
                Samples: _status.Samples,
                Pressure: _status.Pressure,
                AltitudeDegrees: _status.AltitudeDegrees,
                AzimuthDegrees: _status.AzimuthDegrees,
                RollDegrees: _status.RollDegrees,
                HoverActive: _status.HoverActive,
                WindowsPressure: _status.WindowsPressure,
                WindowsTiltX: _status.WindowsTiltX,
                WindowsTiltY: _status.WindowsTiltY,
                WindowsRotation: _status.WindowsRotation,
                WindowsPenValuesValid: _status.WindowsPenValuesValid);
        }
    }

    public void Start()
    {
        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(ReceiverEngine));
            }

            if (_thread is { IsAlive: true })
            {
                return;
            }

            CleanupDeadThread();

            _runCts = new CancellationTokenSource();
            CancellationToken token = _runCts.Token;
            Interlocked.Exchange(ref _restartFlag, 0);

            var thread = new Thread(() => Run(token))
            {
                IsBackground = true,
                Name = "Bifröst Receiver",
                Priority = ThreadPriority.AboveNormal,
            };
            _thread = thread;

            UpdateStatus(s =>
            {
                s.Running = true;
                s.Connected = false;
                s.Transport = string.Empty;
                s.Endpoint = string.Empty;
                s.Device = string.Empty;
                s.Message = "正在连接…";
                s.InputBackend = "—";
                s.PenAvailable = false;
                s.MappingWidth = 0;
                s.MappingHeight = 0;
                s.Samples = 0;
                s.Pressure = 0;
                s.AltitudeDegrees = 0;
                s.AzimuthDegrees = 0;
                s.RollDegrees = 0;
                s.HoverActive = false;
                s.WindowsPressure = 0;
                s.WindowsTiltX = 0;
                s.WindowsTiltY = 0;
                s.WindowsRotation = 0;
                s.WindowsPenValuesValid = false;
            });

            Log.Info("接收端已启动，正在查找设备…");
            thread.Start();
        }
    }

    /// <summary>Cancels the worker and releases any held pen/button state.</summary>
    public void Stop(int joinMilliseconds = 1500)
    {
        CancellationTokenSource? cts;
        Thread? thread;
        lock (_lifecycleGate)
        {
            cts = _runCts;
            thread = _thread;
        }

        if (cts is null && thread is null)
        {
            return;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The previous worker already ended and cleaned up.
        }

        CloseActiveConnection();

        if (thread is not null)
        {
            try
            {
                if (thread.IsAlive)
                {
                    thread.Join(Math.Max(0, joinMilliseconds));
                }
            }
            catch (ThreadStateException)
            {
                // Thread was already gone.
            }
        }

        bool stillAlive;
        lock (_lifecycleGate)
        {
            stillAlive = thread is not null && thread.IsAlive;
            if (!stillAlive)
            {
                if (ReferenceEquals(_thread, thread))
                {
                    _thread = null;
                }

                if (ReferenceEquals(_runCts, cts))
                {
                    _runCts?.Dispose();
                    _runCts = null;
                }
            }
        }

        if (stillAlive)
        {
            UpdateStatus(s =>
            {
                if (s.Running)
                {
                    s.Message = "正在停止…";
                }
            });
        }
    }

    /// <summary>Applies new settings. Connection/mapping changes reconnect automatically.</summary>
    public void UpdateSettings(ReceiverSettings settings)
    {
        if (settings is null)
        {
            throw new ArgumentNullException(nameof(settings));
        }

        if (_disposed)
        {
            return;
        }

        ReceiverSettings next = settings.Clone();
        next.Normalize();

        bool connectionAffected;
        lock (_settingsGate)
        {
            connectionAffected = _settings.ConnectionAffectingChanged(next);
            _settings = next;
        }

        if (connectionAffected && IsRunning)
        {
            RequestReconnect();
        }
    }

    /// <summary>Drops the current connection and lets the worker reconnect with the latest settings.</summary>
    public void RequestReconnect()
    {
        if (_disposed)
        {
            return;
        }

        Interlocked.Exchange(ref _restartFlag, 1);
        CloseActiveConnection();
        UpdateStatus(s =>
        {
            if (s.Running)
            {
                s.Message = "正在重新连接…";
            }
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop(2000);
    }

    // MARK: - Worker

    private void Run(CancellationToken cancellationToken)
    {
        InputRouter? router = null;
        string stopMessage = "已停止";
        string lastFailureLogged = string.Empty;

        try
        {
            router = new InputRouter(_outputFactory());
            UpdateStatus(s =>
            {
                s.PenAvailable = router.PenDeviceAvailable;
                s.InputBackend = router.ActiveBackend;
            });

            while (!cancellationToken.IsCancellationRequested)
            {
                Interlocked.Exchange(ref _restartFlag, 0);
                ReceiverSettings settings = _settings;

                ReceiverConnection? connection = TryConnect(settings, cancellationToken, out string failure);
                if (connection is null)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    UpdateStatus(s => s.Message = "未连接：" + failure);
                    if (!string.Equals(failure, lastFailureLogged, StringComparison.Ordinal))
                    {
                        lastFailureLogged = failure;
                        Log.Warn("连接失败 - " + failure);
                    }

                    if (cancellationToken.WaitHandle.WaitOne(RetryDelayMs))
                    {
                        break;
                    }

                    continue;
                }

                lastFailureLogged = string.Empty;

                if (Interlocked.Exchange(ref _restartFlag, 0) == 1)
                {
                    connection.Dispose();
                    continue;
                }

                SetActiveConnection(connection);
                try
                {
                    if (Interlocked.Exchange(ref _restartFlag, 0) == 1)
                    {
                        continue;
                    }

                    IReadOnlyList<MonitorInfo> monitors = ScreenMap.EnumerateMonitors();
                    Rectangle target = ScreenMap.ResolveTarget(
                        monitors,
                        settings.MappingMode,
                        settings.MonitorDevice);
                    if (target.Width <= 0 || target.Height <= 0)
                    {
                        target = new Rectangle(0, 0, 1920, 1080);
                        Log.Warn("未能解析显示映射目标，使用 1920x1080 兜底。");
                    }

                    byte[] hello = WireProtocol.BuildHello(target.Width, target.Height);
                    connection.Stream.Write(hello, 0, hello.Length);
                    connection.Stream.Flush();

                    router.BeginConnection(target, settings);
                    UpdateConnectedStatus(connection, target, router);
                    Log.Info(
                        $"已连接（{connection.Transport}）{connection.Device}，映射 {target.Width}×{target.Height}");

                    var reader = new FrameReader(connection.Stream);
                    long lastParseErrorLog = 0;

                    while (!cancellationToken.IsCancellationRequested)
                    {
                        FrameReadStatus readStatus = reader.ReadNext(out PenFrame frame);
                        if (readStatus == FrameReadStatus.EndOfStream)
                        {
                            break;
                        }

                        if (readStatus == FrameReadStatus.ParseError)
                        {
                            long now = Environment.TickCount64;
                            if (now - lastParseErrorLog >= 2000)
                            {
                                lastParseErrorLog = now;
                                Log.Warn("收到无法解析的帧，已跳过。");
                            }

                            continue;
                        }

                        if (frame.Kind is FrameKind.Unknown or FrameKind.Hello)
                        {
                            continue;
                        }

                        ReceiverSettings current = _settings;
                        router.Handle(frame, current);
                        UpdateFrameStatus(frame, router);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // Stop().
                }
                catch (Exception ex)
                {
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        bool wasRestart = Interlocked.Exchange(ref _restartFlag, 0) == 1;
                        if (!wasRestart)
                        {
                            Log.Warn("连接中断: " + CompactMessage(ex.Message));
                        }
                    }
                }
                finally
                {
                    ClearActiveConnection(connection);
                    router.Release();
                    connection.Dispose();

                    if (!cancellationToken.IsCancellationRequested)
                    {
                        bool restarting = Volatile.Read(ref _restartFlag) == 1;
                        UpdateDisconnectedStatus(restarting ? "正在重新连接…" : "连接已断开，正在重连…");
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            stopMessage = "接收端错误：" + CompactMessage(ex.Message);
            Log.Error(stopMessage);
        }
        finally
        {
            if (router is not null)
            {
                try
                {
                    router.Release();
                    router.Dispose();
                }
                catch
                {
                    // best effort
                }
            }

            FinalizeStatus(stopMessage);
            Log.Info(stopMessage);
        }
    }

    private ReceiverConnection? TryConnect(
        ReceiverSettings settings,
        CancellationToken cancellationToken,
        out string failure)
    {
        failure = string.Empty;
        var failures = new List<string>();

        if (settings.ConnectionMode != ConnectionMode.LanOnly)
        {
            try
            {
                return _connector.ConnectUsb(settings, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failures.Add("USB: " + CompactMessage(ex.Message));
            }
        }

        if (settings.ConnectionMode != ConnectionMode.UsbOnly)
        {
            if (string.IsNullOrWhiteSpace(settings.LanHost))
            {
                failures.Add("局域网: 未填写 iPad 的 IP 地址");
            }
            else
            {
                try
                {
                    return _connector.ConnectLan(settings, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failures.Add("局域网: " + CompactMessage(ex.Message));
                }
            }
        }

        failure = failures.Count == 0
            ? "未配置连接方式"
            : string.Join("；", failures);
        return null;
    }

    // MARK: - Status helpers

    private void UpdateStatus(Action<StatusState> update)
    {
        lock (_statusGate)
        {
            update(_status);
        }
    }

    private void UpdateConnectedStatus(ReceiverConnection connection, Rectangle target, InputRouter router)
    {
        lock (_statusGate)
        {
            _status.Running = true;
            _status.Connected = true;
            _status.Transport = connection.Transport;
            _status.Endpoint = connection.Endpoint;
            _status.Device = connection.Device;
            _status.Message = "已连接";
            _status.InputBackend = router.ActiveBackend;
            _status.PenAvailable = router.PenDeviceAvailable;
            _status.MappingWidth = target.Width;
            _status.MappingHeight = target.Height;
            _status.Pressure = 0;
            _status.AltitudeDegrees = 0;
            _status.AzimuthDegrees = 0;
            _status.RollDegrees = 0;
            _status.HoverActive = false;
            _status.WindowsPressure = 0;
            _status.WindowsTiltX = 0;
            _status.WindowsTiltY = 0;
            _status.WindowsRotation = 0;
            _status.WindowsPenValuesValid = false;
        }
    }

    private void UpdateFrameStatus(in PenFrame frame, InputRouter router)
    {
        if (frame.Kind != FrameKind.Touch && frame.Kind != FrameKind.Hover)
        {
            return;
        }

        lock (_statusGate)
        {
            _status.Samples++;
            _status.Pressure = frame.Pressure;
            _status.AltitudeDegrees = frame.Altitude * 180f / MathF.PI;
            _status.AzimuthDegrees = frame.Azimuth * 180f / MathF.PI;
            _status.RollDegrees = frame.Roll * 180f / MathF.PI;
            _status.HoverActive = frame.Kind == FrameKind.Hover &&
                (frame.Phase == TouchPhase.Began || frame.Phase == TouchPhase.Moved);
            _status.InputBackend = router.ActiveBackend;
            _status.PenAvailable = router.PenDeviceAvailable;
            _status.WindowsPenValuesValid = router.LastPenValuesValid;
            if (router.LastPenValuesValid)
            {
                _status.WindowsPressure = router.LastPenValues.Pressure;
                _status.WindowsTiltX = router.LastPenValues.TiltX;
                _status.WindowsTiltY = router.LastPenValues.TiltY;
                _status.WindowsRotation = router.LastPenValues.Rotation;
            }
            else
            {
                _status.WindowsPressure = 0;
                _status.WindowsTiltX = 0;
                _status.WindowsTiltY = 0;
                _status.WindowsRotation = 0;
            }
        }
    }

    private void UpdateDisconnectedStatus(string message)
    {
        lock (_statusGate)
        {
            _status.Connected = false;
            _status.Transport = string.Empty;
            _status.Endpoint = string.Empty;
            _status.Device = string.Empty;
            _status.Message = message;
            _status.InputBackend = "—";
            _status.MappingWidth = 0;
            _status.MappingHeight = 0;
            _status.Pressure = 0;
            _status.AltitudeDegrees = 0;
            _status.AzimuthDegrees = 0;
            _status.RollDegrees = 0;
            _status.HoverActive = false;
            _status.WindowsPressure = 0;
            _status.WindowsTiltX = 0;
            _status.WindowsTiltY = 0;
            _status.WindowsRotation = 0;
            _status.WindowsPenValuesValid = false;
        }
    }

    private void FinalizeStatus(string message)
    {
        lock (_statusGate)
        {
            _status.Running = false;
            _status.Connected = false;
            _status.Transport = string.Empty;
            _status.Endpoint = string.Empty;
            _status.Device = string.Empty;
            _status.Message = message;
            _status.InputBackend = "—";
            _status.PenAvailable = false;
            _status.MappingWidth = 0;
            _status.MappingHeight = 0;
            _status.Pressure = 0;
            _status.AltitudeDegrees = 0;
            _status.AzimuthDegrees = 0;
            _status.RollDegrees = 0;
            _status.HoverActive = false;
            _status.WindowsPressure = 0;
            _status.WindowsTiltX = 0;
            _status.WindowsTiltY = 0;
            _status.WindowsRotation = 0;
            _status.WindowsPenValuesValid = false;
        }
    }

    // MARK: - Connection housekeeping

    private void SetActiveConnection(ReceiverConnection connection)
    {
        lock (_connectionGate)
        {
            _activeConnection = connection;
        }
    }

    private void ClearActiveConnection(ReceiverConnection connection)
    {
        lock (_connectionGate)
        {
            if (ReferenceEquals(_activeConnection, connection))
            {
                _activeConnection = null;
            }
        }
    }

    private void CloseActiveConnection()
    {
        ReceiverConnection? connection;
        lock (_connectionGate)
        {
            connection = _activeConnection;
            _activeConnection = null;
        }

        connection?.Dispose();
    }

    private void CleanupDeadThread()
    {
        if (_thread is not null && !_thread.IsAlive)
        {
            _runCts?.Dispose();
            _runCts = null;
            _thread = null;
        }
    }

    private static string CompactMessage(string? message, int maxLength = 240)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "未知错误";
        }

        string[] pieces = message.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        string text = string.Join(" ", pieces.Select(p => p.Trim()));
        text = text.Replace('\t', ' ');
        while (text.Contains("  ", StringComparison.Ordinal))
        {
            text = text.Replace("  ", " ", StringComparison.Ordinal);
        }

        if (text.Length > maxLength)
        {
            text = text[..(maxLength - 1)] + "…";
        }

        return text;
    }
}
