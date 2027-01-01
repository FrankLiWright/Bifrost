using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Xml;

namespace BifrostReceiver.Transport;

public sealed record UsbDevice(uint DeviceId, string SerialNumber, string ConnectionType);

/// <summary>
/// Minimal usbmuxd client. Windows' Apple Mobile Device Service (installed with
/// iTunes or the Apple Devices app) exposes usbmuxd on 127.0.0.1:27015. The
/// Connect request turns a fresh mux connection into a raw TCP tunnel to a port
/// on the iPad — here Bifrost's listener on 7878.
/// </summary>
public sealed class UsbMuxClient : IDisposable
{
    public const int DefaultMuxPort = 27015;
    public const int DefaultTimeoutMs = 2000;

    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private int _disposed;

    public Stream Stream => _stream;

    public UsbDevice Device { get; }

    private UsbMuxClient(TcpClient client, UsbDevice device)
    {
        _client = client;
        _stream = client.GetStream();
        Device = device;
    }

    /// <summary>Lists devices known to usbmuxd.</summary>
    public static IReadOnlyList<UsbDevice> ListDevices(
        int muxPort = DefaultMuxPort,
        int timeoutMs = DefaultTimeoutMs,
        CancellationToken cancellationToken = default)
    {
        TcpClient tcp = OpenTcp(muxPort, timeoutMs, cancellationToken);
        using var socket = new MuxSocket(tcp);
        using var registration = cancellationToken.Register(static state => ((TcpClient)state!).Dispose(), tcp);
        socket.SendPlist(BuildPlist("ListDevices"));
        XmlDocument response = socket.ReceivePlist();
        return ParseDevices(response);
    }

    /// <summary>
    /// Finds a USB-connected iPad (optionally by serial substring) and opens a
    /// tunnel to <paramref name="devicePort"/>. Tries every matching device so
    /// a connected iPhone does not prevent picking the iPad.
    /// </summary>
    public static UsbMuxClient ConnectThroughUsb(
        string? serialFilter,
        int devicePort = 7878,
        CancellationToken cancellationToken = default,
        int muxPort = DefaultMuxPort,
        int timeoutMs = DefaultTimeoutMs)
    {
        IReadOnlyList<UsbDevice> allDevices = ListDevices(muxPort, timeoutMs, cancellationToken);
        var usbDevices = new List<UsbDevice>();
        foreach (UsbDevice device in allDevices)
        {
            if (!string.Equals(device.ConnectionType, "USB", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(serialFilter) &&
                device.SerialNumber.IndexOf(serialFilter, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            usbDevices.Add(device);
        }

        if (usbDevices.Count == 0)
        {
            if (allDevices.Count == 0)
            {
                throw new InvalidOperationException(
                    "未找到 USB 连接的 iOS 设备。请确认：\n" +
                    "1. iPad 已用 USB 线连接电脑并解锁、点过「信任此电脑」\n" +
                    "2. 已安装 iTunes 或「Apple Devices」应用（提供苹果 USB 驱动）\n" +
                    "3. 未设置序列号筛选，或筛选值正确");
            }

            if (!string.IsNullOrWhiteSpace(serialFilter))
            {
                throw new InvalidOperationException(
                    $"找到 {allDevices.Count} 台 iOS 设备，但没有序列号包含「{serialFilter}」的 USB 设备。");
            }

            throw new InvalidOperationException(
                $"找到 {allDevices.Count} 台 iOS 设备，但没有通过 USB 连接的设备。请用数据线连接 iPad 并解锁。");
        }

        string? lastError = null;
        foreach (UsbDevice device in usbDevices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TcpClient? tcp = null;
            try
            {
                tcp = OpenTcp(muxPort, timeoutMs, cancellationToken);
                using var socket = new MuxSocket(tcp);
                using var registration = cancellationToken.Register(
                    static state => ((TcpClient)state!).Dispose(),
                    tcp);

                socket.SendConnect(device.DeviceId, devicePort);
                XmlDocument result = socket.ReceivePlist();
                string messageType = ReadString(result, "MessageType") ?? string.Empty;
                long number = ReadInteger(result, "Number") ?? -1;
                if (messageType != "Result" || number != 0)
                {
                    throw new InvalidOperationException(
                        $"usbmuxd 返回失败（Result={number}）。请确认 iPad 已解锁并打开 Bifröst 应用。");
                }

                socket.Detach();
                SocketHelper.ClearTimeouts(tcp);
                return new UsbMuxClient(tcp, device);
            }
            catch (OperationCanceledException)
            {
                tcp?.Dispose();
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
                tcp?.Dispose();
            }
        }

        throw new InvalidOperationException(
            "找到了 USB 设备，但无法进入 iPad 的 7878 端口。请确认 iPad 已解锁并打开 Bifröst 应用。" +
            (lastError is null ? string.Empty : $"\n最后一次错误: {lastError}"));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _stream.Dispose();
        }
        catch
        {
            // best effort
        }

        try
        {
            _client.Dispose();
        }
        catch
        {
            // best effort
        }
    }

    // MARK: - usbmuxd plumbing

    private static TcpClient OpenTcp(int muxPort, int timeoutMs, CancellationToken cancellationToken)
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(timeoutMs > 0 ? timeoutMs : DefaultTimeoutMs);
            try
            {
                client.ConnectAsync(IPAddress.Loopback, muxPort, timeout.Token)
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"连接 Apple Mobile Device Service（127.0.0.1:{muxPort}）超时。");
            }

            SocketHelper.SetHandshakeTimeouts(client, timeoutMs > 0 ? timeoutMs : DefaultTimeoutMs);
            SocketHelper.EnableKeepAlive(client);
            return client;
        }
        catch (SocketException ex)
        {
            client.Dispose();
            throw new InvalidOperationException(
                $"无法连接 Apple Mobile Device Service（127.0.0.1:{muxPort}）。\n" +
                "请安装 iTunes 或「Apple Devices」应用，它提供苹果 USB 驱动。\n" +
                $"原始错误: {ex.Message}", ex);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static byte[] BuildPlist(string messageType, uint? deviceId = null, ushort? portNumber = null)
    {
        var sb = new StringBuilder(512);
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.Append("<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">");
        sb.Append("<plist version=\"1.0\"><dict>");
        sb.Append("<key>BundleID</key><string></string>");
        sb.Append("<key>ClientVersionString</key><string>BifrostReceiver 2.1</string>");
        sb.Append("<key>MessageType</key><string>").Append(messageType).Append("</string>");
        sb.Append("<key>ProgName</key><string>BifrostReceiver</string>");
        sb.Append("<key>kLibUSBMuxVersion</key><integer>3</integer>");
        if (deviceId.HasValue)
        {
            sb.Append("<key>DeviceID</key><integer>").Append(deviceId.Value).Append("</integer>");
        }

        if (portNumber.HasValue)
        {
            sb.Append("<key>PortNumber</key><integer>").Append(portNumber.Value).Append("</integer>");
        }

        sb.Append("</dict></plist>");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static List<UsbDevice> ParseDevices(XmlDocument response)
    {
        var devices = new List<UsbDevice>();
        XmlNode? listNode = response.SelectSingleNode(
            "//key[.='DeviceList']/following-sibling::array[1]");
        if (listNode is null)
        {
            return devices;
        }

        foreach (XmlNode dictNode in listNode.ChildNodes)
        {
            if (dictNode.Name != "dict")
            {
                continue;
            }

            Dictionary<string, object> dict = ParseDict(dictNode);
            uint deviceId = 0;
            if (dict.TryGetValue("DeviceID", out object? id))
            {
                uint.TryParse(id.ToString(), out deviceId);
            }

            string connectionType = string.Empty;
            string serial = string.Empty;
            if (dict.TryGetValue("Properties", out object? propsObj) &&
                propsObj is Dictionary<string, object> props)
            {
                if (props.TryGetValue("ConnectionType", out object? ct))
                {
                    connectionType = ct.ToString() ?? string.Empty;
                }

                if (props.TryGetValue("SerialNumber", out object? sn))
                {
                    serial = sn.ToString() ?? string.Empty;
                }

                if (deviceId == 0 && props.TryGetValue("DeviceID", out object? propId))
                {
                    uint.TryParse(propId.ToString(), out deviceId);
                }
            }

            if (deviceId != 0)
            {
                devices.Add(new UsbDevice(deviceId, serial, connectionType));
            }
        }

        return devices;
    }

    private static Dictionary<string, object> ParseDict(XmlNode dictNode)
    {
        var result = new Dictionary<string, object>();
        XmlNode? keyNode = null;
        foreach (XmlNode node in dictNode.ChildNodes)
        {
            if (node.Name == "key")
            {
                keyNode = node;
            }
            else if (keyNode is not null)
            {
                string key = keyNode.InnerText;
                switch (node.Name)
                {
                    case "dict":
                        result[key] = ParseDict(node);
                        break;
                    case "true":
                        result[key] = "true";
                        break;
                    case "false":
                        result[key] = "false";
                        break;
                    default:
                        result[key] = node.InnerText;
                        break;
                }

                keyNode = null;
            }
        }

        return result;
    }

    private static string? ReadString(XmlDocument doc, string key)
    {
        XmlNode? node = doc.SelectSingleNode($"//key[.='{key}']/following-sibling::*[1]");
        return node?.InnerText;
    }

    private static long? ReadInteger(XmlDocument doc, string key)
    {
        string? text = ReadString(doc, key);
        return long.TryParse(text, out long value) ? value : null;
    }

    /// <summary>One short-lived usbmuxd control connection.</summary>
    private sealed class MuxSocket : IDisposable
    {
        private TcpClient? _client;
        private NetworkStream? _stream;
        private uint _tag = 1;

        public MuxSocket(TcpClient client)
        {
            _client = client;
            _stream = client.GetStream();
        }

        public void SendPlist(byte[] plist)
        {
            var header = new byte[16];
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0), (uint)(16 + plist.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), 8); // plist message
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), _tag++);
            _stream!.Write(header, 0, header.Length);
            _stream.Write(plist, 0, plist.Length);
        }

        public void SendConnect(uint deviceId, int devicePort)
        {
            // usbmuxd expects the port in network byte order inside the plist.
            ushort port = (ushort)((devicePort << 8) | (devicePort >> 8));
            SendPlist(BuildPlist("Connect", deviceId, port));
        }

        public XmlDocument ReceivePlist()
        {
            byte[] header = ReadExact(16);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0));
            if (length <= 16 || length > 10 * 1024 * 1024)
            {
                throw new InvalidDataException($"usbmuxd 响应长度异常: {length}");
            }

            byte[] payload = ReadExact((int)length - 16);
            var doc = new XmlDocument();
            doc.LoadXml(Encoding.UTF8.GetString(payload));
            return doc;
        }

        private byte[] ReadExact(int count)
        {
            var buffer = new byte[count];
            int read = 0;
            while (read < count)
            {
                int n = _stream!.Read(buffer, read, count - read);
                if (n <= 0)
                {
                    throw new EndOfStreamException("usbmuxd 连接被关闭");
                }

                read += n;
            }

            return buffer;
        }

        /// <summary>Hands the socket to a long-lived tunnel; Dispose becomes a no-op.</summary>
        public void Detach()
        {
            _client = null;
            _stream = null;
        }

        public void Dispose()
        {
            try
            {
                _stream?.Dispose();
            }
            catch
            {
                // best effort
            }

            try
            {
                _client?.Dispose();
            }
            catch
            {
                // best effort
            }

            _stream = null;
            _client = null;
        }
    }
}
