using System;
using System.IO;

namespace BifrostReceiver.Protocol;

public enum FrameReadStatus
{
    Frame,
    ParseError,
    EndOfStream,
}

/// <summary>Reads exact 38-byte frames from a blocking stream.</summary>
public sealed class FrameReader
{
    private readonly Stream _stream;
    private readonly byte[] _buffer = new byte[ProtocolConstants.FrameSize];

    public FrameReader(Stream stream)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
    }

    public FrameReadStatus ReadNext(out PenFrame frame)
    {
        frame = default;

        int read = 0;
        while (read < _buffer.Length)
        {
            int count = _stream.Read(_buffer, read, _buffer.Length - read);
            if (count <= 0)
            {
                return FrameReadStatus.EndOfStream;
            }

            read += count;
        }

        return PenFrame.TryParse(_buffer, out frame)
            ? FrameReadStatus.Frame
            : FrameReadStatus.ParseError;
    }
}
