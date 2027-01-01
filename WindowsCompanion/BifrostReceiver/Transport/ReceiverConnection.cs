using System;
using System.IO;
using System.Threading;

namespace BifrostReceiver.Transport;

/// <summary>A live frame stream plus the metadata shown in the UI.</summary>
public sealed class ReceiverConnection : IDisposable
{
    private readonly Stream _stream;
    private readonly IDisposable? _owner;
    private int _disposed;

    public string Transport { get; }
    public string Endpoint { get; }
    public string Device { get; }
    public Stream Stream => _stream;

    public ReceiverConnection(
        Stream stream,
        string transport,
        string endpoint,
        string device,
        IDisposable? owner = null)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        Transport = transport;
        Endpoint = endpoint;
        Device = device;
        _owner = owner;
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
            _owner?.Dispose();
        }
        catch
        {
            // best effort
        }
    }
}
