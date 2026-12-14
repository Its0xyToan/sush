using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace QuickLauncher;

/// <summary>
/// A compact, keyboard-first application launcher.
/// </summary>
public sealed partial class MainWindow : Window
{
    private static readonly HashSet<string> IgnoredSystemProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "smss", "csrss", "wininit", "services", "lsass",
        "svchost", "fontdrvhost", "dwm", "sihost", "taskhostw", "explorer", "shellexperiencehost",
        "searchhost", "startmenuexperiencehost", "lockapp", "textinputhost", "ctfmon", "spoolsv",
        "runtimebroker", "applicationframehost", "audiodg", "wlanext", "conhost", "QuickLauncher", "Sush",
        "cmd", "powershell", "pwsh", "wsl", "wslhost"
    };

    private static readonly HashSet<string> CommonTrayApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "discord", "spotify", "steam", "slack", "teams", "telegram", "epicgameslauncher",
        "battle.net", "riotclientux", "origin", "lghub", "vanguard"
    };

    private static readonly HashSet<string> TextFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".json", ".jsonc", ".xml", ".xaml", ".axaml",
        ".yaml", ".yml", ".toml", ".ini", ".cfg", ".conf", ".env", ".properties",
        ".log", ".csv", ".tsv", ".cs", ".csx", ".csproj", ".props", ".targets",
        ".sln", ".slnx", ".fs", ".fsx", ".vb", ".c", ".h", ".cpp", ".hpp", ".cc",
        ".py", ".pyw", ".js", ".mjs", ".cjs", ".jsx", ".ts", ".tsx", ".mts", ".cts",
        ".html", ".htm", ".css", ".scss", ".sass", ".less", ".vue", ".svelte",
        ".sql", ".rs", ".go", ".java", ".kt", ".kts", ".gradle", ".php", ".rb",
        ".lua", ".r", ".swift", ".dart", ".sh", ".bash", ".zsh", ".fish",
        ".ps1", ".psm1", ".psd1", ".bat", ".cmd", ".wxs", ".wxi", ".rtf",
        ".gitignore", ".gitattributes", ".gitmodules", ".editorconfig", ".npmrc",
        ".dockerfile", ".svg"
    };

    private static readonly HashSet<string> BinaryFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".sys", ".msi", ".msix", ".cab", ".pdb", ".lib", ".obj", ".bin", ".dat", ".iso",
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".webp", ".tiff", ".tif", ".psd", ".heic",
        ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma",
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv",
        ".zip", ".7z", ".rar", ".tar", ".gz", ".bz2", ".xz", ".zst",
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx",
        ".ttf", ".otf", ".woff", ".woff2", ".eot", ".sqlite", ".db"
    };

    private const string DefaultPlaceholder = "Search apps, games, or the web...";

    private readonly ObservableCollection<LauncherItem> _allItems = [];
    private readonly ObservableCollection<LauncherItem> _filteredItems = [];
    private readonly GlobalHotkeyService _hotkeyService;
    private readonly LauncherCatalog _catalog;
    private readonly TrayIconService _trayService;
    private bool _isBrowsingFiles;
    private string? _currentBrowsePath;

    public MainWindow(bool startMinimized = false)
    {
        SushLog.Write($"MainWindow(startMinimized={startMinimized}) start");
        InitializeComponent();
        SushLog.Write("MainWindow InitializeComponent OK");
        ConfigureWindow(startMinimized);
        SushLog.Write("MainWindow ConfigureWindow OK");
        ResultsList.ItemsSource = _filteredItems;
        Activated += MainWindow_Activated;
        Closed += MainWindow_Closed;

        _catalog = new LauncherCatalog(OnCatalogUpdated);
        SushLog.Write("MainWindow LauncherCatalog created");

        _hotkeyService = new GlobalHotkeyService(() =>
        {
            DispatcherQueue.TryEnqueue(ToggleLauncher);
        });
        SushLog.Write("MainWindow GlobalHotkeyService created");

        var hWnd = WindowNative.GetWindowHandle(this);
        _trayService = new TrayIconService(
            hWnd,
            () => DispatcherQueue.TryEnqueue(ToggleLauncher),
            () => DispatcherQueue.TryEnqueue(ExitApplication));
        SushLog.Write("MainWindow TrayIconService created");
    }

    /// <summary>
    /// Cleanly exits the entire application from the tray icon or exit command.
    /// </summary>
    public void ExitApplication()
    {
        try
        {
            _trayService?.Dispose();
            _hotkeyService?.Dispose();
            _catalog?.Dispose();
        }
        catch { }
        finally
        {
            Environment.Exit(0);
        }
    }

    private void OnCatalogUpdated(IReadOnlyList<LauncherItem> items)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _allItems.Clear();
            foreach (var item in items)
            {
                _allItems.Add(item);
            }
            FilterResults(SearchTextBox.Text);
        });
    }

    /// <summary>
    /// Removes window chrome and configures the launcher as a small floating window.
    /// </summary>
    private void ConfigureWindow(bool startMinimized)
    {
        ExtendsContentIntoTitleBar = true;
        AppWindow.Resize(new SizeInt32(680, 440));
        try
        {
            AppWindow.IsShownInSwitchers = false;
        }
        catch (Exception ex)
        {
            SushLog.Write($"IsShownInSwitchers not supported: {ex.Message}");
        }

        // Prevent Alt+F4 or system close from terminating the background tray process
        AppWindow.Closing += (sender, args) =>
        {
            args.Cancel = true;
            AppWindow.Hide();
        };

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        try
        {
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            AppWindow.Move(new PointInt32(
                area.X + ((area.Width - 680) / 2),
                area.Y + ((area.Height - 440) / 2)));
        }
        catch
        {
            // Window retains the system position if display information is unavailable.
        }

        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(iconPath))
            {
                AppWindow.SetIcon(iconPath);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to set window icon: {ex.Message}");
        }

        if (startMinimized)
        {
            AppWindow.Hide();
        }
    }

    private void ToggleLauncher()
    {
        GlobalHotkeyService.ReleaseStuckKeys();
        var hWnd = WindowNative.GetWindowHandle(this);
        var foregroundHwnd = GetForegroundWindow();

        if (AppWindow.IsVisible && foregroundHwnd == hWnd)
        {
            AppWindow.Hide();
        }
        else
        {
            ShowAndFocus();
        }
    }

    /// <summary>
    /// Shows the launcher window, brings it to the foreground, and focuses the search box.
    /// </summary>
    public void ShowAndFocus()
    {
        GlobalHotkeyService.ReleaseStuckKeys();
        var hWnd = WindowNative.GetWindowHandle(this);

        AppWindow.Show(activateWindow: true);
        BringToForeground(hWnd);
        Activate();

        LaunchingOverlay.Visibility = Visibility.Collapsed;
        ExitFileBrowser(refresh: false);
        SearchTextBox.Text = string.Empty;
        SearchTextBox.Focus(FocusState.Programmatic);
        UpdateGameBanner(ResultsList.SelectedItem as LauncherItem);
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _trayService?.Dispose();
        _hotkeyService.Dispose();
        _catalog.Dispose();
    }

    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            if (LaunchingOverlay.Visibility != Visibility.Visible)
            {
                AppWindow.Hide();
            }
        }
        else
        {
            SearchTextBox.Focus(FocusState.Programmatic);
            SearchTextBox.SelectAll();
        }
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        FilterResults(SearchTextBox.Text);
    }

    private void FilterResults(string query)
    {
        foreach (var item in _filteredItems)
        {
            item.IsSelected = false;
        }

        _filteredItems.Clear();
        var search = query.Trim();

        if (_isBrowsingFiles)
        {
            PopulateFileBrowserResults(search);
            if (_filteredItems.Count > 0)
            {
                ResultsList.SelectedIndex = 0;
            }
            UpdateGameBanner(null);
            return;
        }

        // 1. Process kill matches
        if (!string.IsNullOrWhiteSpace(search))
        {
            AddKillProcessMatches(search);
        }

        // 2. Open File or Folder action
        if (string.IsNullOrWhiteSpace(search) ||
            "open file or folder".Contains(search, StringComparison.OrdinalIgnoreCase) ||
            "browse".Contains(search, StringComparison.OrdinalIgnoreCase) ||
            "vscode".Contains(search, StringComparison.OrdinalIgnoreCase) ||
            "code".Contains(search, StringComparison.OrdinalIgnoreCase) ||
            "project".Contains(search, StringComparison.OrdinalIgnoreCase))
        {
            var browseItem = new LauncherItem(
                "Open File or Folder",
                "Browse folders and open files or projects in VS Code",
                "action:browse",
                "Action",
                "\uE8B7");

            if (string.IsNullOrWhiteSpace(search))
            {
                _filteredItems.Add(browseItem);
            }
            else
            {
                _filteredItems.Insert(0, browseItem);
            }
        }

        // 3. Windows startup setting option
        if (string.IsNullOrWhiteSpace(search) ||
            "startup".Contains(search, StringComparison.OrdinalIgnoreCase) ||
            "start with windows".Contains(search, StringComparison.OrdinalIgnoreCase) ||
            "settings".Contains(search, StringComparison.OrdinalIgnoreCase) ||
            search.StartsWith("boot", StringComparison.OrdinalIgnoreCase) ||
            search.StartsWith("run", StringComparison.OrdinalIgnoreCase))
        {
            bool isStartup = StartupService.IsStartupEnabled();
            var startupItem = new LauncherItem(
                "Start with Windows",
                isStartup ? "Currently enabled • Press Enter to disable" : "Currently disabled • Press Enter to enable",
                "setting:startup",
                "Setting",
                "\uE713");

            if (string.IsNullOrWhiteSpace(search))
            {
                _filteredItems.Add(startupItem);
            }
            else
            {
                _filteredItems.Insert(0, startupItem);
            }
        }

        if (string.IsNullOrWhiteSpace(search))
        {
            foreach (var item in _allItems)
            {
                _filteredItems.Add(item);
            }
        }
        else
        {
            var matches = _allItems
                .Where(item =>
                    item.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                    || item.Subtitle.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                    || item.Category.Contains(search, StringComparison.CurrentCultureIgnoreCase))
                .OrderByDescending(item => item.Title.StartsWith(search, StringComparison.CurrentCultureIgnoreCase))
                .ThenByDescending(item => item.Category.Equals("Custom", StringComparison.OrdinalIgnoreCase) || item.Category.Equals("App", StringComparison.OrdinalIgnoreCase));

            foreach (var item in matches)
            {
                _filteredItems.Add(item);
            }

            if (_filteredItems.Count == 0)
            {
                _filteredItems.Add(new LauncherItem(
                    $"Search the web for '{search}'",
                    "Open this search in your default browser",
                    "https://www.google.com/search?q=" + Uri.EscapeDataString(search),
                    "Web",
                    "\uE721"));
            }
        }

        if (_filteredItems.Count > 0)
        {
            ResultsList.SelectedIndex = 0;
        }

        UpdateGameBanner(ResultsList.SelectedItem as LauncherItem);
    }

    private void AddKillProcessMatches(string search)
    {
        try
        {
            string query = search.StartsWith("kill ", StringComparison.OrdinalIgnoreCase)
                ? search.Substring(5).Trim()
                : (search.Equals("kill", StringComparison.OrdinalIgnoreCase) ? string.Empty : search);

            int currentPid = Environment.ProcessId;

            var runningProcesses = Process.GetProcesses()
                .Where(p => p.Id != currentPid && !IgnoredSystemProcesses.Contains(p.ProcessName))
                .Where(p =>
                {
                    try
                    {
                        return (p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrWhiteSpace(p.MainWindowTitle))
                            || CommonTrayApps.Contains(p.ProcessName);
                    }
                    catch
                    {
                        return false;
                    }
                })
                .GroupBy(p => p.ProcessName, StringComparer.OrdinalIgnoreCase);

            foreach (var group in runningProcesses)
            {
                string procName = group.Key;
                var sample = group.First();
                string windowTitle = string.Empty;
                try { windowTitle = sample.MainWindowTitle; } catch { }

                bool isMatch = string.IsNullOrEmpty(query)
                    || procName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(windowTitle) && windowTitle.Contains(query, StringComparison.OrdinalIgnoreCase));

                if (isMatch)
                {
                    int count = group.Count();
                    string subtitle = !string.IsNullOrWhiteSpace(windowTitle) && !windowTitle.Equals(procName, StringComparison.OrdinalIgnoreCase)
                        ? $"Force close: {windowTitle}"
                        : $"Force close {count} running process{(count > 1 ? "es" : "")}";

                    _filteredItems.Add(new LauncherItem(
                        $"Kill {procName}",
                        subtitle,
                        $"kill:{procName}",
                        "Kill",
                        "\uE711"));
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to enumerate running processes: {ex.Message}");
        }
    }

    private void SearchTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Down)
        {
            MoveSelection(1);
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Up)
        {
            MoveSelection(-1);
            e.Handled = true;
        }
        else if (_isBrowsingFiles && e.Key == VirtualKey.Left &&
                 SearchTextBox.SelectionStart == 0 && SearchTextBox.SelectionLength == 0)
        {
            NavigateBrowseUp();
            e.Handled = true;
        }
        else if (_isBrowsingFiles && e.Key == VirtualKey.Right &&
                 SearchTextBox.SelectionStart == SearchTextBox.Text.Length &&
                 ResultsList.SelectedItem is LauncherItem rightItem &&
                 rightItem.Target.StartsWith("dir:", StringComparison.OrdinalIgnoreCase))
        {
            NavigateToFolder(rightItem.Target.Substring(4));
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Enter)
        {
            if (ResultsList.SelectedItem is LauncherItem item)
            {
                bool ctrlDown = Microsoft.UI.Input.InputKeyboardSource
                    .GetKeyStateForCurrentThread(VirtualKey.Control)
                    .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

                if (ctrlDown && item.Target.StartsWith("dir:", StringComparison.OrdinalIgnoreCase))
                {
                    OpenPathInVsCodeAndHide(item.Target.Substring(4));
                }
                else
                {
                    LaunchItem(item);
                }
            }

            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Escape)
        {
            if (!string.IsNullOrEmpty(SearchTextBox.Text))
            {
                SearchTextBox.Text = string.Empty;
            }
            else if (_isBrowsingFiles)
            {
                ExitFileBrowser(refresh: true);
            }
            else
            {
                AppWindow.Hide();
            }

            e.Handled = true;
        }
    }

    private void MoveSelection(int change)
    {
        if (_filteredItems.Count == 0)
        {
            return;
        }

        var next = ResultsList.SelectedIndex + change;
        if (next < 0)
        {
            next = _filteredItems.Count - 1;
        }
        else if (next >= _filteredItems.Count)
        {
            next = 0;
        }

        ResultsList.SelectedIndex = next;
        try
        {
            ResultsList.ScrollIntoView(_filteredItems[next]);
        }
        catch
        {
        }
    }

    private void ResultsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var item in _filteredItems)
        {
            item.IsSelected = item == ResultsList.SelectedItem;
        }

        UpdateGameBanner(ResultsList.SelectedItem as LauncherItem);
    }

    private void UpdateGameBanner(LauncherItem? item)
    {
        if (item != null && !string.IsNullOrWhiteSpace(item.BannerUrl))
        {
            try
            {
                var uri = item.BannerUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? new Uri(item.BannerUrl)
                    : new Uri(Path.GetFullPath(item.BannerUrl));

                GameBannerImage.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(uri);
                GameBannerImage.Opacity = 0.50;
                BannerDimmer.Opacity = 0.65;
                return;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to load banner: {ex.Message}");
            }
        }

        GameBannerImage.Opacity = 0;
        BannerDimmer.Opacity = 0;
    }

    private void ResultsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LauncherItem item)
        {
            LaunchItem(item);
        }
    }

    /// <summary>
    /// Launches an item or terminates a process. The loading spinner is only shown when launching games.
    /// </summary>
    private async void LaunchItem(LauncherItem item)
    {
        bool keepWindowOpen = false;
        try
        {
            if (item.Target.Equals("action:browse", StringComparison.OrdinalIgnoreCase))
            {
                keepWindowOpen = true;
                EnterFileBrowser(null);
                return;
            }

            if (item.Target.Equals("browse:up", StringComparison.OrdinalIgnoreCase))
            {
                keepWindowOpen = true;
                NavigateBrowseUp();
                return;
            }

            if (item.Target.StartsWith("dir:", StringComparison.OrdinalIgnoreCase))
            {
                keepWindowOpen = true;
                NavigateToFolder(item.Target.Substring(4));
                return;
            }

            if (item.Target.StartsWith("openpath:", StringComparison.OrdinalIgnoreCase))
            {
                string path = item.Target.Substring(9);
                await Task.Run(() => OpenPathSmart(path));
                return;
            }

            if (item.Target.Equals("setting:startup", StringComparison.OrdinalIgnoreCase))
            {
                keepWindowOpen = true;
                StartupService.ToggleStartup();
                FilterResults(SearchTextBox.Text);
                return;
            }

            if (item.Target.StartsWith("kill:", StringComparison.OrdinalIgnoreCase))
            {
                string procName = item.Target.Substring(5);
                await Task.Run(() =>
                {
                    try
                    {
                        foreach (var proc in Process.GetProcessesByName(procName))
                        {
                            try
                            {
                                proc.Kill(entireProcessTree: true);
                            }
                            catch { }
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Failed to kill {procName}: {ex.Message}");
                    }
                });
            }
            else
            {
                bool isGame = item.Category.Equals("Game", StringComparison.OrdinalIgnoreCase)
                    || !string.IsNullOrWhiteSpace(item.BannerUrl)
                    || item.Target.StartsWith("steam://rungameid", StringComparison.OrdinalIgnoreCase)
                    || item.Target.StartsWith("com.epicgames.launcher", StringComparison.OrdinalIgnoreCase);

                if (isGame)
                {
                    LaunchingStatusText.Text = $"Starting {item.Title}...";
                    LaunchingOverlay.Visibility = Visibility.Visible;

                    await Task.Run(() =>
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo
                            {
                                FileName = item.Target,
                                UseShellExecute = true
                            });
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"Could not launch game '{item.Title}': {ex.Message}");
                        }
                    });

                    await Task.Delay(400);
                }
                else
                {
                    await Task.Run(() =>
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo
                            {
                                FileName = item.Target,
                                UseShellExecute = true
                            });
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"Could not launch '{item.Title}': {ex.Message}");
                        }
                    });
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Launch error: {ex.Message}");
        }
        finally
        {
            if (!keepWindowOpen)
            {
                AppWindow.Hide();
            }
            LaunchingOverlay.Visibility = Visibility.Collapsed;
        }
    }

    #region File & Folder Browser (VS Code)

    private void EnterFileBrowser(string? path)
    {
        _isBrowsingFiles = true;
        if (WindowFrame.Resources.TryGetValue("CompactListItemStyle", out var styleObj) && styleObj is Style compactStyle)
        {
            ResultsList.ItemContainerStyle = compactStyle;
        }
        NavigateToFolder(path);
    }

    private void ExitFileBrowser(bool refresh)
    {
        _isBrowsingFiles = false;
        _currentBrowsePath = null;
        SearchTextBox.PlaceholderText = DefaultPlaceholder;
        if (WindowFrame.Resources.TryGetValue("DefaultListItemStyle", out var styleObj) && styleObj is Style defaultStyle)
        {
            ResultsList.ItemContainerStyle = defaultStyle;
        }

        if (refresh)
        {
            if (!string.IsNullOrEmpty(SearchTextBox.Text))
            {
                SearchTextBox.Text = string.Empty;
            }
            else
            {
                FilterResults(string.Empty);
            }
        }
    }

    private void NavigateToFolder(string? path)
    {
        _currentBrowsePath = string.IsNullOrWhiteSpace(path) ? null : path;
        bool hasCode = FindCodeInPath() != null;
        SearchTextBox.PlaceholderText = _currentBrowsePath == null
            ? "Filter drives & quick folders... (← back, Enter open)"
            : $"Filter in {_currentBrowsePath} (← back, Ctrl+Enter {(hasCode ? "VS Code" : "Explorer")})";

        if (!string.IsNullOrEmpty(SearchTextBox.Text))
        {
            SearchTextBox.Text = string.Empty;
        }
        else
        {
            FilterResults(string.Empty);
        }

        SearchTextBox.Focus(FocusState.Programmatic);
    }

    private void NavigateBrowseUp()
    {
        if (string.IsNullOrWhiteSpace(_currentBrowsePath))
        {
            ExitFileBrowser(refresh: true);
            return;
        }

        var parent = Directory.GetParent(_currentBrowsePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (parent == null)
        {
            // At drive root (e.g. C:\) -> go back to Drives & Quick Folders view
            NavigateToFolder(null);
        }
        else
        {
            NavigateToFolder(parent.FullName);
        }
    }

    private void PopulateFileBrowserResults(string search)
    {
        if (string.IsNullOrWhiteSpace(_currentBrowsePath))
        {
            _filteredItems.Add(new LauncherItem(
                "...",
                "Back to launcher (or press ←)",
                "browse:up",
                "Back",
                "\uE72B",
                isCompact: true));

            var quickFolders = new (string Name, Environment.SpecialFolder Folder)[]
            {
                ("Desktop", Environment.SpecialFolder.DesktopDirectory),
                ("Documents", Environment.SpecialFolder.MyDocuments),
                ("Downloads", Environment.SpecialFolder.UserProfile),
                ("User Profile", Environment.SpecialFolder.UserProfile)
            };

            foreach (var (name, folder) in quickFolders)
            {
                string fullPath = name == "Downloads"
                    ? Path.Combine(Environment.GetFolderPath(folder), "Downloads")
                    : Environment.GetFolderPath(folder);

                if (Directory.Exists(fullPath) &&
                    (string.IsNullOrEmpty(search) || name.Contains(search, StringComparison.OrdinalIgnoreCase)))
                {
                    _filteredItems.Add(new LauncherItem(
                        name,
                        fullPath,
                        $"dir:{fullPath}",
                        "Folder",
                        "\uE8B7",
                        isCompact: true));
                }
            }

            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady)
                {
                    continue;
                }

                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? drive.Name
                    : $"{drive.Name} ({drive.VolumeLabel})";

                if (string.IsNullOrEmpty(search) || label.Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    _filteredItems.Add(new LauncherItem(
                        label,
                        $"Drive • {FormatFileSize(drive.AvailableFreeSpace)} free",
                        $"dir:{drive.RootDirectory.FullName}",
                        "Drive",
                        "\uEDA2",
                        isCompact: true));
                }
            }

            return;
        }

        var parentDir = Directory.GetParent(_currentBrowsePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        _filteredItems.Add(new LauncherItem(
            "...",
            parentDir != null ? $"Go back to {parentDir.FullName}" : "Go back to Drives & Quick Folders",
            "browse:up",
            "Back",
            "\uE72B",
            isCompact: true));

        string currentName = Path.GetFileName(_currentBrowsePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(currentName))
        {
            currentName = _currentBrowsePath;
        }

        bool hasCode = FindCodeInPath() != null;

        if (string.IsNullOrEmpty(search) ||
            $"open {currentName} in vs code".Contains(search, StringComparison.OrdinalIgnoreCase) ||
            $"open {currentName} in explorer".Contains(search, StringComparison.OrdinalIgnoreCase))
        {
            _filteredItems.Add(new LauncherItem(
                hasCode ? $"Open \"{currentName}\" in VS Code" : $"Open \"{currentName}\" in Explorer",
                hasCode ? $"Open folder as project • {_currentBrowsePath}" : $"Open folder • {_currentBrowsePath}",
                $"openpath:{_currentBrowsePath}",
                hasCode ? "VS Code" : "Folder",
                "\uE943",
                isCompact: true));
        }

        try
        {
            var dirInfo = new DirectoryInfo(_currentBrowsePath);

            var subDirs = dirInfo.EnumerateDirectories()
                .Where(d => (d.Attributes & FileAttributes.System) == 0)
                .Where(d => string.IsNullOrEmpty(search) || d.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
                .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase);

            foreach (var dir in subDirs)
            {
                _filteredItems.Add(new LauncherItem(
                    dir.Name,
                    hasCode ? "Enter / → to open folder • Ctrl+Enter for VS Code" : "Enter / → to open folder • Ctrl+Enter for Explorer",
                    $"dir:{dir.FullName}",
                    "Folder",
                    "\uE8B7",
                    isCompact: true));
            }

            var files = dirInfo.EnumerateFiles()
                .Where(f => (f.Attributes & FileAttributes.System) == 0)
                .Where(f => string.IsNullOrEmpty(search) || f.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase);

            foreach (var file in files)
            {
                bool openWithCode = hasCode && IsTextFile(file.FullName);
                _filteredItems.Add(new LauncherItem(
                    file.Name,
                    $"{(openWithCode ? "Open in VS Code" : "Open with default app")} • {FormatFileSize(file.Length)}",
                    $"openpath:{file.FullName}",
                    "File",
                    "\uE8A5",
                    isCompact: true));
            }
        }
        catch (Exception ex)
        {
            _filteredItems.Add(new LauncherItem(
                "Unable to read folder",
                ex.Message,
                "browse:up",
                "Error",
                "\uE783",
                isCompact: true));
        }
    }

    private async void OpenPathInVsCodeAndHide(string path)
    {
        await Task.Run(() => OpenPathSmart(path));
        AppWindow.Hide();
    }

    private static void OpenPathSmart(string path)
    {
        try
        {
            string? codeCommand = FindCodeInPath();
            bool isDirectory = Directory.Exists(path);
            bool shouldUseVsCode = codeCommand != null && (isDirectory || IsTextFile(path));

            if (shouldUseVsCode)
            {
                string? codeExe = ResolveCodeExeFromPathEntry(codeCommand!);
                if (codeExe != null)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = codeExe,
                        Arguments = $"\"{path}\"",
                        UseShellExecute = false
                    });
                    return;
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = codeCommand!,
                    Arguments = $"\"{path}\"",
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
                return;
            }

            // Fallback: open with Windows default app (for non-text files or when 'code' is not in PATH)
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            SushLog.Ex(ex, $"OpenPathSmart({path})");
        }
    }

    private static string? FindCodeInPath()
    {
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        string[] candidates = ["code.cmd", "code.exe", "code.bat", "code"];
        foreach (var rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string dir = rawDir.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            foreach (var name in candidates)
            {
                try
                {
                    string full = Path.Combine(dir, name);
                    if (File.Exists(full))
                    {
                        return full;
                    }
                }
                catch { }
            }
        }

        return null;
    }

    private static string? ResolveCodeExeFromPathEntry(string codeCommand)
    {
        if (codeCommand.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return codeCommand;
        }

        try
        {
            string? binDir = Path.GetDirectoryName(codeCommand);
            string? installDir = binDir != null ? Path.GetDirectoryName(binDir) : null;
            if (installDir != null)
            {
                string exe = Path.Combine(installDir, "Code.exe");
                if (File.Exists(exe))
                {
                    return exe;
                }
            }
        }
        catch { }

        return null;
    }

    private static bool IsTextFile(string filePath)
    {
        string ext = Path.GetExtension(filePath);
        if (!string.IsNullOrEmpty(ext))
        {
            if (TextFileExtensions.Contains(ext))
            {
                return true;
            }
            if (BinaryFileExtensions.Contains(ext))
            {
                return false;
            }
        }

        // Extensionless or unknown extension: sniff up to 4 KB for null/control bytes
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] buffer = new byte[4096];
            int read = fs.Read(buffer, 0, buffer.Length);
            for (int i = 0; i < read; i++)
            {
                byte b = buffer[i];
                if (b == 0)
                {
                    return false;
                }
                if (b < 0x20 && b != '\r' && b != '\n' && b != '\t' && b != '\f' && b != '\b')
                {
                    return false;
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string FormatFileSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        int unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} B" : $"{size:0.#} {units[unit]}";
    }

    #endregion

    #region Win32 Window Focus Helpers

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private const int SW_RESTORE = 9;

    private static void BringToForeground(IntPtr hWnd)
    {
        IntPtr foregroundHwnd = GetForegroundWindow();
        if (foregroundHwnd == hWnd)
        {
            return;
        }

        uint foregroundThreadId = GetWindowThreadProcessId(foregroundHwnd, IntPtr.Zero);
        uint currentThreadId = GetCurrentThreadId();

        if (foregroundThreadId != currentThreadId && foregroundThreadId != 0)
        {
            AttachThreadInput(currentThreadId, foregroundThreadId, true);
            ShowWindow(hWnd, SW_RESTORE);
            BringWindowToTop(hWnd);
            SetForegroundWindow(hWnd);
            AttachThreadInput(currentThreadId, foregroundThreadId, false);
        }
        else
        {
            ShowWindow(hWnd, SW_RESTORE);
            BringWindowToTop(hWnd);
            SetForegroundWindow(hWnd);
        }
    }

    #endregion
}

/// <summary>
/// A row shown in the launcher results list.
/// </summary>
public sealed class LauncherItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public LauncherItem(string title, string subtitle, string target, string category, string glyph, string? bannerUrl = null, bool isCompact = false)
    {
        Title = title;
        Subtitle = subtitle;
        Target = target;
        Category = category;
        Glyph = glyph;
        BannerUrl = bannerUrl;
        IsCompact = isCompact;
    }

    public string Title { get; }
    public string Subtitle { get; }
    public string Target { get; }
    public string Category { get; }
    public string Glyph { get; }
    public string? BannerUrl { get; }
    public bool IsCompact { get; }

    public double IconSize => IsCompact ? 26 : 40;
    public double IconFontSize => IsCompact ? 13 : 19;
    public double TitleFontSize => IsCompact ? 13 : 15;
    public Visibility SubtitleVisibility => IsCompact ? Visibility.Collapsed : Visibility.Visible;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EnterHintVisibility)));
            }
        }
    }

    public Visibility EnterHintVisibility =>
        IsSelected ? Visibility.Visible : Visibility.Collapsed;

    public event PropertyChangedEventHandler? PropertyChanged;
}
