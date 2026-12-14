using System.Diagnostics;
using Microsoft.UI.Xaml;

namespace QuickLauncher;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private Window? _window;
    private static Mutex? _instanceMutex;
    private static EventWaitHandle? _showEvent;
    private const string MutexName = "Sush_SingleInstance_Mutex_681B4332";
    private const string EventName = "Sush_ShowEvent_681B4332";

    /// <summary>
    /// Initializes the singleton application object.
    /// </summary>
    public App()
    {
        SushLog.Write("App() constructor start");

        try
        {
            Environment.CurrentDirectory = AppContext.BaseDirectory;
            SushLog.Write($"CWD set to {AppContext.BaseDirectory}");
        }
        catch (Exception ex) { SushLog.Ex(ex, "SetCWD"); }

        try
        {
            SushLog.Write("Calling InitializeComponent...");
            InitializeComponent();
            SushLog.Write("InitializeComponent OK");
        }
        catch (Exception ex)
        {
            SushLog.Ex(ex, "InitializeComponent");
            throw; // re-throw so Program.cs catches it
        }

        UnhandledException += (sender, e) =>
        {
            SushLog.Write($"Unhandled XAML exception (handled=true): {e.Message}\n{e.Exception?.StackTrace}");
            e.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
        {
            SushLog.Write($"Unhandled AppDomain exception (terminating={e.IsTerminating}): {e.ExceptionObject}");
        };

        SushLog.Write("App() constructor done");
    }

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        SushLog.Write("OnLaunched start");

        bool isNewInstance;
        _instanceMutex = new Mutex(true, MutexName, out isNewInstance);
        SushLog.Write($"Mutex acquired, isNewInstance={isNewInstance}");

        if (!isNewInstance)
        {
            SushLog.Write("Another instance running — signalling show event and exiting.");
            try
            {
                using var evt = EventWaitHandle.OpenExisting(EventName);
                evt.Set();
            }
            catch { }
            Environment.Exit(0);
            return;
        }

        try
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
            SushLog.Write("ShowEvent created OK");
        }
        catch (Exception ex) { SushLog.Ex(ex, "CreateShowEvent"); }

        bool startMinimized = Environment.GetCommandLineArgs()
            .Any(arg => arg.Equals("--startup", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("--silent", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("-minimized", StringComparison.OrdinalIgnoreCase));
        SushLog.Write($"startMinimized={startMinimized}");

        try
        {
            SushLog.Write("Creating MainWindow...");
            var mainWindow = new MainWindow(startMinimized);
            _window = mainWindow;
            SushLog.Write("MainWindow created OK");

            if (!startMinimized)
            {
                SushLog.Write("Calling ShowAndFocus...");
                mainWindow.ShowAndFocus();
                SushLog.Write("ShowAndFocus done");
            }

            if (_showEvent != null)
            {
                Task.Run(() =>
                {
                    while (true)
                    {
                        try
                        {
                            _showEvent.WaitOne();
                            mainWindow.DispatcherQueue.TryEnqueue(() =>
                            {
                                mainWindow.ShowAndFocus();
                            });
                        }
                        catch { break; }
                    }
                });
            }
        }
        catch (Exception ex)
        {
            SushLog.Ex(ex, "OnLaunched — MainWindow creation");
        }

        SushLog.Write("OnLaunched done");
    }
}
