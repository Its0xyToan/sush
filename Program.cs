using Microsoft.UI.Xaml;

namespace QuickLauncher;

/// <summary>
/// Custom entry point so we can wrap the entire startup in a try/catch
/// and write to a log file before WinUI even initializes.
/// </summary>
public static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        SushLog.Write($"=== Sush starting === PID={Environment.ProcessId}");
        SushLog.Write($"BaseDir={AppContext.BaseDirectory}");
        SushLog.Write($"CWD={Directory.GetCurrentDirectory()}");
        SushLog.Write($"Args=[{string.Join(", ", args)}]");
        SushLog.Write($"Log file: {SushLog.GetLogPath()}");

        // Catch crashes before WinUI bootstraps
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            SushLog.Write($"FATAL AppDomain exception (terminating={e.IsTerminating}): {e.ExceptionObject}");
        };

        try
        {
            SushLog.Write("Calling WinRT.ComWrappersSupport.InitializeComWrappers...");
            WinRT.ComWrappersSupport.InitializeComWrappers();
            SushLog.Write("Done. Calling Application.Start...");

            Application.Start(p =>
            {
                SushLog.Write("Inside Application.Start callback — creating App object...");
                try
                {
                    var context = new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(
                        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
                    System.Threading.SynchronizationContext.SetSynchronizationContext(context);
                }
                catch (Exception ex)
                {
                    SushLog.Write($"DispatcherQueue setup failed (non-fatal): {ex.Message}");
                }

                try
                {
                    SushLog.Write("new App()...");
                    _ = new App();
                    SushLog.Write("App() constructed OK.");
                }
                catch (Exception ex)
                {
                    SushLog.Ex(ex, "new App()");
                }
            });

            SushLog.Write("Application.Start returned normally.");
        }
        catch (Exception ex)
        {
            SushLog.Ex(ex, "Main outer try");
        }

        SushLog.Write("=== Sush exiting ===");
    }
}
