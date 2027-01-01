using System;
using System.Threading;
using BifrostReceiver.Core;
using BifrostReceiver.Protocol;

namespace BifrostReceiver.Transport;

public sealed class DefaultTransportConnector : ITransportConnector
{
    public ReceiverConnection ConnectUsb(ReceiverSettings settings, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        UsbMuxClient mux = UsbMuxClient.ConnectThroughUsb(
            settings.UsbSerialFilter,
            ProtocolConstants.DefaultPort,
            cancellationToken);
        string serial = string.IsNullOrWhiteSpace(mux.Device.SerialNumber)
            ? $"设备 {mux.Device.DeviceId}"
            : mux.Device.SerialNumber;
        return new ReceiverConnection(mux.Stream, "USB", serial, serial, mux);
    }

    public ReceiverConnection ConnectLan(ReceiverSettings settings, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return LanConnector.Connect(
            settings.LanHost,
            settings.LanPort,
            TimeSpan.FromSeconds(3),
            cancellationToken);
    }
}
