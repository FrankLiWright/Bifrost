using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BifrostReceiver.Core;

/// <summary>How the receiver should reach the iPad app.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ConnectionMode
{
    /// <summary>Try USB first, fall back to the configured LAN address.</summary>
    Auto,
    UsbOnly,
    LanOnly,
}

/// <summary>What kind of pointer the legacy applications see.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PointerInputMode
{
    /// <summary>Real Windows Ink pen input: pressure, tilt, rotation, hover.</summary>
    WindowsInkPen,
    /// <summary>Absolute mouse input; no pressure/tilt. Compatibility fallback.</summary>
    MouseAbsolute,
    /// <summary>Relative mouse input (classic "mouse mode"); pressure is unavailable.</summary>
    MouseRelative,
}

/// <summary>Which desktop area the iPad's active surface maps to.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DisplayMappingMode
{
    PrimaryDisplay,
    AllDisplays,
    SpecificDisplay,
}

/// <summary>All user-configurable receiver options. Stored as JSON.</summary>
public sealed class ReceiverSettings
{
    public ConnectionMode ConnectionMode { get; set; } = ConnectionMode.Auto;

    /// <summary>IPv4 address or host name of the iPad (shown in the iPad app).</summary>
    public string LanHost { get; set; } = string.Empty;

    public int LanPort { get; set; } = 7878;

    /// <summary>Optional usbmuxd serial-number filter (CLI: "usb &lt;serial-part&gt;").</summary>
    public string? UsbSerialFilter { get; set; }

    public PointerInputMode InputMode { get; set; } = PointerInputMode.WindowsInkPen;

    public DisplayMappingMode MappingMode { get; set; } = DisplayMappingMode.PrimaryDisplay;

    /// <summary>Monitor device name such as \\.\DISPLAY5, used with SpecificDisplay.</summary>
    public string? MonitorDevice { get; set; }

    /// <summary>Pressure response curve: 1 = linear, &lt;1 = softer, &gt;1 = harder.</summary>
    public double PressureGamma { get; set; } = 1.0;

    /// <summary>Pointer speed in MouseRelative mode (1 = full tablet width across the mapping area).</summary>
    public double RelativeSpeed { get; set; } = 1.0;

    public bool AutoConnectOnStart { get; set; } = true;

    public bool MinimizeToTrayOnClose { get; set; } = true;

    /// <summary>On later launches, start in the notification area instead of opening the control panel.</summary>
    public bool StartMinimizedToTray { get; set; } = true;

    /// <summary>
    /// The current iPad app reports barrel roll only while hovering. When a contact
    /// sample carries roll = 0, carry the last hover roll over so brushes do not
    /// snap back to 0 when the pen touches the glass.
    /// </summary>
    public bool TransferHoverRotationToContact { get; set; } = true;

    public ReceiverSettings Clone() => (ReceiverSettings)MemberwiseClone();

    /// <summary>Fixes values loaded from disk or entered through the UI.</summary>
    public void Normalize()
    {
        LanHost = (LanHost ?? string.Empty).Trim();
        UsbSerialFilter = string.IsNullOrWhiteSpace(UsbSerialFilter) ? null : UsbSerialFilter.Trim();
        MonitorDevice = string.IsNullOrWhiteSpace(MonitorDevice) ? null : MonitorDevice.Trim();

        if (LanPort < 1 || LanPort > 65535)
        {
            LanPort = 7878;
        }

        PressureGamma = double.IsFinite(PressureGamma)
            ? Math.Clamp(PressureGamma, 0.2, 4.0)
            : 1.0;
        RelativeSpeed = double.IsFinite(RelativeSpeed)
            ? Math.Clamp(RelativeSpeed, 0.1, 5.0)
            : 1.0;
    }

    /// <summary>True when changing to <paramref name="other"/> requires reconnecting.</summary>
    public bool ConnectionAffectingChanged(ReceiverSettings other)
    {
        return ConnectionMode != other.ConnectionMode
            || !string.Equals(LanHost, other.LanHost, StringComparison.OrdinalIgnoreCase)
            || LanPort != other.LanPort
            || !string.Equals(UsbSerialFilter, other.UsbSerialFilter, StringComparison.Ordinal)
            || MappingMode != other.MappingMode
            || !string.Equals(MonitorDevice, other.MonitorDevice, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Loads/saves <see cref="ReceiverSettings"/> under %LocalAppData%.</summary>
public static class SettingsStore
{
    public static string SettingsDirectory
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(root, "Bifrost");
        }
    }

    public static string SettingsPath => Path.Combine(SettingsDirectory, "receiver.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static ReceiverSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new ReceiverSettings();
            }

            string json = File.ReadAllText(SettingsPath, Encoding.UTF8);
            ReceiverSettings? loaded = JsonSerializer.Deserialize<ReceiverSettings>(json, JsonOptions);
            if (loaded is null)
            {
                return new ReceiverSettings();
            }

            loaded.Normalize();
            return loaded;
        }
        catch (Exception ex)
        {
            Log.Warn($"读取设置失败，使用默认设置: {ex.Message}");
            return new ReceiverSettings();
        }
    }

    public static void Save(ReceiverSettings settings)
    {
        try
        {
            settings.Normalize();
            Directory.CreateDirectory(SettingsDirectory);
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            string tempPath = SettingsPath + ".tmp";
            File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, SettingsPath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Warn($"保存设置失败: {ex.Message}");
        }
    }
}
