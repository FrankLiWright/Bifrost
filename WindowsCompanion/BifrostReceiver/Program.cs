using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using BifrostReceiver.Core;
using BifrostReceiver.UI;

namespace BifrostReceiver;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Log.Error("界面异常: " + e.Exception);
            MessageBox.Show(
                "Bifröst 接收端遇到错误：\n" + e.Exception.Message,
                "Bifröst",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        };

        using var mutex = new Mutex(true, @"Local\BifrostReceiver.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "Bifröst 接收端已经在运行。请从系统托盘打开设置窗口。",
                "Bifröst",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        // The first launch shows the control panel so the LAN address can be set.
        // Later launches can start silently in the tray like a driver control panel.
        bool hadSettingsFile = File.Exists(SettingsStore.SettingsPath);
        ReceiverSettings settings = SettingsStore.Load();
        bool autoConnect = ParseArguments(args, settings);
        bool startHidden = hadSettingsFile && settings.StartMinimizedToTray;

        using var form = new MainForm(settings, autoConnect, startHidden);
        Application.Run(form);
    }

    /// <summary>
    /// Backwards-compatible command line:
    ///   usb [UDID部分]       仅 USB
    ///   &lt;iPad-IP&gt; [端口]       仅局域网
    ///   --lan &lt;IP&gt; [端口]     仅局域网
    ///   --auto               自动（USB 优先）
    /// </summary>
    private static bool ParseArguments(string[] args, ReceiverSettings settings)
    {
        bool autoConnect = settings.AutoConnectOnStart;
        bool connectionSpecified = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];

            if (arg.Equals("usb", StringComparison.OrdinalIgnoreCase))
            {
                settings.ConnectionMode = ConnectionMode.UsbOnly;
                if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                {
                    settings.UsbSerialFilter = args[++i];
                }

                connectionSpecified = true;
            }
            else if (arg.Equals("--lan", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < args.Length)
                {
                    settings.ConnectionMode = ConnectionMode.LanOnly;
                    settings.LanHost = args[++i];
                    if (i + 1 < args.Length && int.TryParse(args[i + 1], out int port))
                    {
                        settings.LanPort = port;
                        i++;
                    }

                    connectionSpecified = true;
                }
            }
            else if (arg.Equals("--auto", StringComparison.OrdinalIgnoreCase))
            {
                settings.ConnectionMode = ConnectionMode.Auto;
                connectionSpecified = true;
            }
            else if (!arg.StartsWith("-", StringComparison.Ordinal))
            {
                settings.ConnectionMode = ConnectionMode.LanOnly;
                settings.LanHost = arg;
                if (i + 1 < args.Length && int.TryParse(args[i + 1], out int port))
                {
                    settings.LanPort = port;
                    i++;
                }

                connectionSpecified = true;
            }
        }

        settings.Normalize();

        // A connection given on the command line should connect immediately,
        // regardless of the saved "auto connect at start" preference.
        return connectionSpecified || autoConnect;
    }
}
