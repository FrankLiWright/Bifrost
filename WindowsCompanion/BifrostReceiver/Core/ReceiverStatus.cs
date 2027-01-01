namespace BifrostReceiver.Core;

/// <summary>Thread-safe snapshot consumed by the UI timer.</summary>
public sealed record ReceiverStatusSnapshot(
    bool Running,
    bool Connected,
    string Transport,
    string Endpoint,
    string Device,
    string Message,
    string InputBackend,
    bool PenAvailable,
    int MappingWidth,
    int MappingHeight,
    long Samples,
    float Pressure,
    float AltitudeDegrees,
    float AzimuthDegrees,
    float RollDegrees,
    bool HoverActive,
    int WindowsPressure,
    int WindowsTiltX,
    int WindowsTiltY,
    int WindowsRotation,
    bool WindowsPenValuesValid);

internal sealed class StatusState
{
    public bool Running;
    public bool Connected;
    public string Transport = string.Empty;
    public string Endpoint = string.Empty;
    public string Device = string.Empty;
    public string Message = "未连接";
    public string InputBackend = "—";
    public bool PenAvailable;
    public int MappingWidth;
    public int MappingHeight;
    public long Samples;
    public float Pressure;
    public float AltitudeDegrees;
    public float AzimuthDegrees;
    public float RollDegrees;
    public bool HoverActive;
    public int WindowsPressure;
    public int WindowsTiltX;
    public int WindowsTiltY;
    public int WindowsRotation;
    public bool WindowsPenValuesValid;
}
