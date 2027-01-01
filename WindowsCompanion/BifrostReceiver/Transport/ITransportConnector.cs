using System.Threading;
using BifrostReceiver.Core;

namespace BifrostReceiver.Transport;

/// <summary>Transport abstraction so connection/fallback logic can be tested.</summary>
public interface ITransportConnector
{
    ReceiverConnection ConnectUsb(ReceiverSettings settings, CancellationToken cancellationToken);

    ReceiverConnection ConnectLan(ReceiverSettings settings, CancellationToken cancellationToken);
}
