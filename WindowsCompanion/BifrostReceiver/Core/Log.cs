using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;

namespace BifrostReceiver.Core;

/// <summary>
/// Tiny thread-safe logger. Keeps a bounded queue that the UI drains and also
/// appends to %LocalAppData%\Bifrost\receiver.log so connection problems can
/// be diagnosed after the fact.
/// </summary>
public static class Log
{
    private const int MaxPendingLines = 2000;
    private const long MaxLogBytes = 2 * 1024 * 1024;

    private static readonly object FileGate = new();
    private static readonly ConcurrentQueue<string> Pending = new();
    private static readonly string LogDirectory = SettingsStore.SettingsDirectory;
    private static readonly string LogPath = Path.Combine(LogDirectory, "receiver.log");

    public static string LogFilePath => LogPath;

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERROR", message);

    /// <summary>Returns one pending line for the UI, if any.</summary>
    public static bool TryDequeue(out string line) => Pending.TryDequeue(out line!);

    /// <summary>Drops queued UI lines (used when the window clears its log view).</summary>
    public static void ClearPending()
    {
        while (Pending.TryDequeue(out _))
        {
        }
    }

    private static void Write(string level, string message)
    {
        string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}";
        Pending.Enqueue(line);
        while (Pending.Count > MaxPendingLines && Pending.TryDequeue(out _))
        {
        }

        lock (FileGate)
        {
            try
            {
                Directory.CreateDirectory(LogDirectory);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxLogBytes)
                {
                    string oldPath = LogPath + ".old";
                    File.Delete(oldPath);
                    File.Move(LogPath, oldPath);
                }

                File.AppendAllText(LogPath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Logging must never take down the receiver.
            }
        }
    }
}
