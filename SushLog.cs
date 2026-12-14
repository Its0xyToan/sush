using System.Runtime.CompilerServices;

namespace QuickLauncher;

/// <summary>
/// Ultra-early file logger. Writes to %LOCALAPPDATA%\Sush\sush.log.
/// Safe to call before WinUI or the XAML runtime is initialized.
/// </summary>
public static class SushLog
{
    private static readonly string LogPath;
    private static readonly object _lock = new();

    static SushLog()
    {
        // Use LOCALAPPDATA so it works from any install location
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Sush");
        Directory.CreateDirectory(dir);
        LogPath = Path.Combine(dir, "sush.log");

        // Rotate: keep last 500 KB
        try
        {
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 512_000)
                File.Delete(LogPath);
        }
        catch { }
    }

    public static string GetLogPath() => LogPath;

    public static void Write(string message,
        [CallerMemberName] string member = "",
        [CallerFilePath]   string file   = "",
        [CallerLineNumber] int    line    = 0)
    {
        var shortFile = Path.GetFileNameWithoutExtension(file);
        var entry = $"[{DateTime.Now:HH:mm:ss.fff}] [{shortFile}.{member}:{line}] {message}";
        lock (_lock)
        {
            try { File.AppendAllText(LogPath, entry + Environment.NewLine); }
            catch { }
        }
        System.Diagnostics.Debug.WriteLine(entry);
    }

    public static void Ex(Exception ex, string context = "",
        [CallerMemberName] string member = "",
        [CallerFilePath]   string file   = "",
        [CallerLineNumber] int    line    = 0)
    {
        Write($"EXCEPTION {context}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}", member, file, line);
    }
}
