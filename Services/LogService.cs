using System;
using System.IO;
using System.Text;

namespace DeskBox.Services;

/// <summary>
/// Lightweight, thread-safe file logger with a 1 MB single-file cap.
/// Failures while writing logs are swallowed so they never impact the app.
/// </summary>
public static class LogService
{
    private const long MaxLogBytes = 1024 * 1024; // 1 MB
    private static readonly object SyncRoot = new();

    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DeskBox");

    public static string LogPath { get; } = Path.Combine(LogDirectory, "deskbox.log");

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            var sb = new StringBuilder();
            sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
            sb.Append(" [").Append(level).Append("] ");
            sb.AppendLine(message);
            if (ex != null)
            {
                sb.AppendLine(ex.ToString());
            }

            string entry = sb.ToString();

            lock (SyncRoot)
            {
                Directory.CreateDirectory(LogDirectory);
                RotateIfNeeded(Encoding.UTF8.GetByteCount(entry));
                File.AppendAllText(LogPath, entry, Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never crash or block the main application.
        }
    }

    private static void RotateIfNeeded(int incomingBytes)
    {
        try
        {
            if (!File.Exists(LogPath))
                return;

            var info = new FileInfo(LogPath);
            if (info.Length + incomingBytes <= MaxLogBytes)
                return;

            string backupPath = LogPath + ".old";
            try
            {
                File.Move(LogPath, backupPath, overwrite: true);
            }
            catch
            {
                // Fallback: truncate current file if move fails (e.g. external lock).
                File.WriteAllText(LogPath, string.Empty, Encoding.UTF8);
            }
        }
        catch
        {
            // Ignore rotation errors.
        }
    }
}
