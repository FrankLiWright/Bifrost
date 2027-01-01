using System.Net.Sockets;
using System.Threading;

namespace BifrostReceiver.Transport;

internal static class SocketHelper
{
    public static void SetHandshakeTimeouts(TcpClient client, int timeoutMs)
    {
        client.ReceiveTimeout = timeoutMs;
        client.SendTimeout = timeoutMs;
    }

    /// <summary>Long-lived frame tunnel must block until data or close.</summary>
    public static void ClearTimeouts(TcpClient client)
    {
        client.ReceiveTimeout = 0;
        client.SendTimeout = 0;
    }

    public static void EnableKeepAlive(TcpClient client)
    {
        try
        {
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 5);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 1);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
        }
        catch
        {
            // Keep-alive tuning is best effort and unavailable on old Windows builds.
        }
    }
}
