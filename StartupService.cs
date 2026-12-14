using System.Diagnostics;
using Microsoft.Win32;

namespace QuickLauncher;

/// <summary>
/// Manages launching Sush automatically when Windows starts.
/// </summary>
public static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "Sush";
    private const string LegacyAppName = "QuickLauncher";

    /// <summary>
    /// Checks whether Sush is currently configured to run at Windows startup.
    /// </summary>
    public static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppName) != null || key?.GetValue(LegacyAppName) != null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Enables or disables Sush at Windows startup in HKCU.
    /// </summary>
    public static bool SetStartup(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key == null)
            {
                return false;
            }

            if (enable)
            {
                var exePath = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exePath))
                {
                    exePath = Process.GetCurrentProcess().MainModule?.FileName;
                }

                if (!string.IsNullOrEmpty(exePath))
                {
                    key.SetValue(AppName, $"\"{exePath}\" --startup");
                    key.DeleteValue(LegacyAppName, throwOnMissingValue: false);
                    return true;
                }

                return false;
            }
            else
            {
                key.DeleteValue(AppName, throwOnMissingValue: false);
                key.DeleteValue(LegacyAppName, throwOnMissingValue: false);
                return true;
            }
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Toggles the startup state and returns the new state.
    /// </summary>
    public static bool ToggleStartup()
    {
        var newState = !IsStartupEnabled();
        SetStartup(newState);
        return newState;
    }
}
