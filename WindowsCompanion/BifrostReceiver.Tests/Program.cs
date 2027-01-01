using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace BifrostReceiver.Tests;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var tests = new List<(string Name, Action Test)>
        {
            ("protocol: frame roundtrip", Tests.FrameRoundTrip),
            ("protocol: partial reads and parse errors", Tests.FrameReaderHandlesPartialReadsAndErrors),
            ("math: pressure / tilt / rotation", Tests.PenMathConversions),
            ("display: target resolution and normalized mapping", Tests.ScreenMapping),
            ("router: pen pressure, tilt, rotation, hover", Tests.RouterPenPressureTiltRotationHover),
            ("router: hover metrics unavailable then available", Tests.RouterHoverMetricsUnavailableAndRecovery),
            ("router: missing begin and mode switch release", Tests.RouterTouchWithoutBeginRecoversAndModeSwitchReleases),
            ("router: mouse fallback when pen is unavailable", Tests.RouterFallsBackToMouseWhenPenUnavailable),
            ("router: express key shortcut", Tests.RouterShortcut),
            ("router: mouse absolute mode", Tests.RouterMouseAbsolute),
            ("router: mouse relative mode", Tests.RouterMouseRelative),
            ("transport: usbmux ListDevices over mock", Tests.UsbMuxListDevicesWithMock),
            ("transport: usbmux Connect over mock", Tests.UsbMuxConnectThroughMock),
            ("engine: LAN end to end", Tests.EngineLanEndToEnd),
            ("engine: auto USB->LAN fallback", Tests.EngineAutoFallsBackToLan),
            ("settings: normalize and reconnect comparison", Tests.SettingsNormalizeAndComparison),
        };

        int failed = 0;
        foreach ((string name, Action test) in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS  {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"FAIL  {name}");
                Console.WriteLine($"      {ex.GetType().Name}: {ex.Message}");
                if (ex.InnerException is not null)
                {
                    Console.WriteLine($"      inner: {ex.InnerException.Message}");
                }
            }
        }

        int probeFailed = 0;
        if (args.Contains("--probe", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine();
            Console.WriteLine("---- synthetic pen injection probe ----");
            InjectionProbeResult probe = InjectionProbe.Run();
            if (probe.Error is not null)
            {
                Console.WriteLine($"probe error: {probe.Error}");
            }

            if (probe.KeyboardError is not null)
            {
                Console.WriteLine($"probe keyboard error: {probe.KeyboardError}");
            }

            ProbeRecord[] penRecords = probe.Records.Where(r => r.PointerType == 3).ToArray();
            Console.WriteLine(
                $"pointer records: total={probe.Records.Count} pen={penRecords.Length} " +
                $"mouse={probe.Records.Count - penRecords.Length}");
            foreach (ProbeRecord record in penRecords)
            {
                Console.WriteLine(
                    $"  {record.MessageName,-24} id={record.PointerId} " +
                    $"flags=0x{record.PointerFlags:X8} pos={record.X},{record.Y} " +
                    $"pressure={record.Pressure} tilt={record.TiltX},{record.TiltY} " +
                    $"rotation={record.Rotation} penFlags=0x{record.PenFlags:X}");
            }

            Console.WriteLine(
                $"mouse messages: move={probe.MouseMessages.Count(m => m == 0x0200)}, " +
                $"ldown={probe.MouseMessages.Count(m => m == 0x0201)}, " +
                $"lup={probe.MouseMessages.Count(m => m == 0x0202)}");
            Console.WriteLine(
                $"keyboard: success={probe.KeyboardSuccess}, key-downs=[" +
                string.Join(", ", probe.KeyDowns.Select(k => $"{k.Vk:X2}{(k.Control ? "+Ctrl" : string.Empty)}")) +
                "]");

            if (!probe.Success)
            {
                probeFailed = 1;
                Console.WriteLine("FAIL  synthetic pen injection probe");
            }
            else
            {
                Console.WriteLine("PASS  synthetic pen injection probe");
            }
        }

        Console.WriteLine();
        Console.WriteLine(
            $"unit tests: {tests.Count - failed}/{tests.Count} passed" +
            (args.Contains("--probe") ? $", injection probe: {(probeFailed == 0 ? "passed" : "failed")}" : string.Empty));
        return failed == 0 && probeFailed == 0 ? 0 : 1;
    }
}
