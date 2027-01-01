using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using BifrostReceiver.Core;
using BifrostReceiver.Input;
using BifrostReceiver.Protocol;
using BifrostReceiver.Transport;

namespace BifrostReceiver.Tests;

internal sealed record CallRecord(
    string Method,
    int X = 0,
    int Y = 0,
    PenValues Values = default,
    bool Cancelled = false,
    ushort Modifiers = 0,
    ushort KeyCode = 0);

internal sealed class TestInputOutput : IInputOutput
{
    public bool PenDeviceAvailable { get; set; } = true;
    public List<CallRecord> Calls { get; } = new();
    public int DisposeCount { get; private set; }

    public void PenDown(int x, int y, PenValues values) =>
        Calls.Add(new CallRecord("PenDown", x, y, values));

    public void PenMove(int x, int y, PenValues values) =>
        Calls.Add(new CallRecord("PenMove", x, y, values));

    public void PenUp(int x, int y, bool cancelled) =>
        Calls.Add(new CallRecord("PenUp", x, y, Cancelled: cancelled));

    public void PenHover(int x, int y, PenValues values) =>
        Calls.Add(new CallRecord("PenHover", x, y, values));

    public void PenOutOfRange() => Calls.Add(new CallRecord("PenOutOfRange"));

    public void MouseMoveAbsolute(int x, int y) => Calls.Add(new CallRecord("MouseMoveAbsolute", x, y));

    public void MouseMoveRelative(int dx, int dy) => Calls.Add(new CallRecord("MouseMoveRelative", dx, dy));

    public void MouseLeft(bool down) => Calls.Add(new CallRecord(down ? "LeftDown" : "LeftUp"));

    public void SendShortcut(ushort modifiers, ushort keyCode) =>
        Calls.Add(new CallRecord("Shortcut", Modifiers: modifiers, KeyCode: keyCode));

    public void ReleaseAll() => Calls.Add(new CallRecord("ReleaseAll"));

    public void Dispose() => DisposeCount++;
}

internal sealed class FakeTransportConnector : ITransportConnector
{
    public Func<ReceiverSettings, CancellationToken, ReceiverConnection>? Usb { get; set; }
    public Func<ReceiverSettings, CancellationToken, ReceiverConnection>? Lan { get; set; }

    public int UsbAttempts;
    public int LanAttempts;

    public ReceiverConnection ConnectUsb(ReceiverSettings settings, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref UsbAttempts);
        if (Usb is null)
        {
            throw new InvalidOperationException("USB unavailable");
        }

        return Usb(settings, cancellationToken);
    }

    public ReceiverConnection ConnectLan(ReceiverSettings settings, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref LanAttempts);
        if (Lan is null)
        {
            throw new InvalidOperationException("LAN unavailable");
        }

        return Lan(settings, cancellationToken);
    }
}

/// <summary>A stream whose Read blocks until the stream is disposed.</summary>
internal sealed class BlockingStream : Stream
{
    private readonly ManualResetEventSlim _closed = new(false);

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        _closed.Wait();
        return 0;
    }

    public override int Read(Span<byte> buffer)
    {
        _closed.Wait();
        return 0;
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closed.Set();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Returns at most <c>chunkSize</c> bytes per Read to exercise partial reads.</summary>
internal sealed class ChunkedReadStream : MemoryStream
{
    private readonly int _chunkSize;

    public ChunkedReadStream(byte[] data, int chunkSize)
        : base(data, writable: false)
    {
        _chunkSize = Math.Max(1, chunkSize);
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        return base.Read(buffer, offset, Math.Min(count, _chunkSize));
    }
}

internal sealed class FakeIpadServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _task;
    private readonly IReadOnlyList<byte[]> _frames;

    public int Port { get; }

    public TaskCompletionSource<(float Width, float Height)> HelloReceived { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Exception? ServerError { get; private set; }

    public FakeIpadServer(IReadOnlyList<byte[]> frames)
    {
        _frames = frames;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _task = Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        try
        {
            using TcpClient client = await _listener.AcceptTcpClientAsync(_cts.Token);
            using NetworkStream stream = client.GetStream();

            var hello = new byte[ProtocolConstants.FrameSize];
            await stream.ReadExactlyAsync(hello.AsMemory(), _cts.Token);
            if (PenFrame.TryParse(hello, out PenFrame parsed) && parsed.Kind == FrameKind.Hello)
            {
                HelloReceived.TrySetResult((parsed.HelloWidth, parsed.HelloHeight));
            }
            else
            {
                HelloReceived.TrySetException(new InvalidOperationException("first frame was not a hello frame"));
            }

            foreach (byte[] frame in _frames)
            {
                await stream.WriteAsync(frame, _cts.Token);
            }

            await stream.FlushAsync(_cts.Token);

            // Keep the fake connection open until the receiver disconnects.
            var buffer = new byte[ProtocolConstants.FrameSize];
            while (true)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(), _cts.Token);
                if (read <= 0)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ServerError = ex;
            HelloReceived.TrySetException(ex);
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        try
        {
            _task.Wait(2000);
        }
        catch
        {
            // Test teardown.
        }

        _cts.Dispose();
    }
}

internal sealed record UsbConnectRequest(uint DeviceId, ushort PortNumber);

/// <summary>Fake usbmuxd for exercising ListDevices / Connect without hardware.</summary>
internal sealed class MockUsbMuxServer : IDisposable
{
    private const int DeviceId = 7;
    private const string Serial = "TESTIPAD123";
    private const int DevicePort = 7878;

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptTask;
    private readonly List<Task> _handlers = new();

    public int Port { get; }

    public TaskCompletionSource<UsbConnectRequest> ConnectRequest { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public MockUsbMuxServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptTask = Task.Run(AcceptLoopAsync);
    }

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_cts.Token);
                Task handler = Task.Run(() => HandleAsync(client));
                lock (_handlers)
                {
                    _handlers.Add(handler);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (SocketException)
        {
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                using NetworkStream stream = client.GetStream();

                var header = new byte[16];
                await stream.ReadExactlyAsync(header.AsMemory(), _cts.Token);
                uint length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0));
                if (length <= 16 || length > 1024 * 1024)
                {
                    return;
                }

                var payload = new byte[length - 16];
                await stream.ReadExactlyAsync(payload.AsMemory(), _cts.Token);

                var doc = new XmlDocument();
                doc.LoadXml(Encoding.UTF8.GetString(payload));
                string messageType = doc.SelectSingleNode("//key[.='MessageType']/following-sibling::*[1]")?.InnerText ?? string.Empty;

                if (messageType == "ListDevices")
                {
                    await WritePlistAsync(stream, BuildDeviceListPlist());
                    return;
                }

                if (messageType == "Connect")
                {
                    uint deviceId = uint.Parse(doc.SelectSingleNode("//key[.='DeviceID']/following-sibling::*[1]")!.InnerText);
                    ushort portNumber = ushort.Parse(doc.SelectSingleNode("//key[.='PortNumber']/following-sibling::*[1]")!.InnerText);
                    ConnectRequest.TrySetResult(new UsbConnectRequest(deviceId, portNumber));
                    await WritePlistAsync(stream, BuildResultPlist());

                    // This connection is now the tunnel; keep it alive until the
                    // test (or rc) closes it.
                    var buffer = new byte[ProtocolConstants.FrameSize];
                    while (true)
                    {
                        int read = await stream.ReadAsync(buffer.AsMemory(), _cts.Token);
                        if (read <= 0)
                        {
                            break;
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // Tests assert success through the client side; a tear-down race is fine.
        }
    }

    private static async Task WritePlistAsync(Stream stream, string plist)
    {
        byte[] payload = Encoding.UTF8.GetBytes(plist);
        var header = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0), (uint)(16 + payload.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), 8);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), 1);
        await stream.WriteAsync(header);
        await stream.WriteAsync(payload);
        await stream.FlushAsync();
    }

    private static string BuildDeviceListPlist()
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
               "<plist version=\"1.0\"><dict><key>DeviceList</key><array><dict>" +
               $"<key>DeviceID</key><integer>{DeviceId}</integer>" +
               "<key>MessageType</key><string>Attached</string>" +
               "<key>Properties</key><dict>" +
               "<key>ConnectionType</key><string>USB</string>" +
               $"<key>DeviceID</key><integer>{DeviceId}</integer>" +
               $"<key>SerialNumber</key><string>{Serial}</string>" +
               "</dict></dict></array></dict></plist>";
    }

    private static string BuildResultPlist()
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
               "<plist version=\"1.0\"><dict>" +
               "<key>MessageType</key><string>Result</string>" +
               "<key>Number</key><integer>0</integer>" +
               "</dict></plist>";
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();

        try
        {
            _acceptTask.Wait(2000);
        }
        catch
        {
            // Test teardown.
        }

        Task[] snapshot;
        lock (_handlers)
        {
            snapshot = _handlers.ToArray();
        }

        try
        {
            Task.WaitAll(snapshot, 2000);
        }
        catch
        {
            // Test teardown.
        }

        _cts.Dispose();
    }
}

internal static class TestWait
{
    public static bool For(Func<bool> condition, int timeoutMs = 5000)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < timeoutMs)
        {
            if (condition())
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return condition();
    }
}
