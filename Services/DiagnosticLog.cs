using System.Diagnostics;
using System.IO;

namespace KeyCommandMouse.Services;

/// <summary>
/// Simple file-based diagnostic logger that writes to %TEMP%/KeyCommandMouse.log.
/// Use Dump() to also write to Debug output when a debugger is attached.
/// </summary>
public static class DiagnosticLog
{
    private static readonly string LogPath = Path.Combine(
        Path.GetTempPath(), "KeyCommandMouse.log");

    private static readonly object _lock = new();

    static DiagnosticLog()
    {
        // Clear log on startup
        try { File.WriteAllText(LogPath, $"=== KeyCommandMouse Log {DateTime.Now:yyyy-MM-dd HH:mm:ss} ==={Environment.NewLine}"); }
        catch { }
    }

    public static void Write(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";

        // Write to file
        try
        {
            lock (_lock)
            {
                File.AppendAllText(LogPath, line + Environment.NewLine);
            }
        }
        catch { }

        // Also write to debug output
        Debug.WriteLine(line);
    }
}
