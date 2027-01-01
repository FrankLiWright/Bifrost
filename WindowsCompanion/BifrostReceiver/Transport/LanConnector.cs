using System;
using System.Net.Sockets;
using System.Threading;

namespace BifrostReceiver.Transport;

/// <summary>Direct TCP connection to the iPad's listener over Wi-Fi/LAN.</summary>
public static class LanConnector
{
    public static ReceiverConnection Connect(
        string host,
        int port,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new InvalidOperationException(
                "未填写 iPad 的局域网地址。请在 iPad 的 Bifröst 界面查看 192.168.x.x:7878 并填入。");
        }

        host = host.Trim();
        if (port < 1 || port > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "端口必须在 1..65535 之间。");
        }

        var client = new TcpClient { NoDelay = true };
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);
            try
            {
                client.ConnectAsync(host, port, timeoutCts.Token)
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"连接 {host}:{port} 超时（{timeout.TotalSeconds:0.#} 秒）。");
            }

            SocketHelper.EnableKeepAlive(client);

            string endpoint = host;
            if (client.Client.RemoteEndPoint is System.Net.IPEndPoint remote)
            {
                endpoint = remote.Address.ToString();
            }

            NetworkStream stream = client.GetStream();
            return new ReceiverConnection(stream, "局域网", $"{endpoint}:{port}", endpoint, client);
        }
        catch (OperationCanceledException)
        {
            client.Dispose();
            throw;
        }
        catch (SocketException ex)
        {
            client.Dispose();
            throw new InvalidOperationException($"无法连接 {host}:{port}：{ex.Message}", ex);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}
