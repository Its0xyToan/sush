using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;

namespace QuickLauncher;

/// <summary>
/// Loads custom launcher entries from JSON and discovers Windows shortcuts, Steam games, Epic Games, and built-in tools.
/// Automatically detects game banner artwork for Steam and Epic Games to display dynamic backgrounds.
/// </summary>
public sealed class LauncherCatalog : IDisposable
{
    private readonly Action<IReadOnlyList<LauncherItem>> _updated;
    private readonly string _catalogPath;
    private readonly FileSystemWatcher? _watcher;
    private readonly object _lock = new();
    private CancellationTokenSource? _debounceCts;

    public LauncherCatalog(Action<IReadOnlyList<LauncherItem>> updated)
    {
        _updated = updated ?? throw new ArgumentNullException(nameof(updated));
        _catalogPath = CatalogFilePath;
        EnsureCatalogExists();

        try
        {
            var dir = Path.GetDirectoryName(_catalogPath);
            var file = Path.GetFileName(_catalogPath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                _watcher = new FileSystemWatcher(dir, file)
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                    EnableRaisingEvents = true
                };
                _watcher.Changed += (_, _) => ScheduleReload();
                _watcher.Created += (_, _) => ScheduleReload();
                _watcher.Renamed += (_, _) => ScheduleReload();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not start FileSystemWatcher: {ex.Message}");
        }

        Reload();
    }

    /// <summary>
    /// Resolves the catalog file location. Prioritizes the workspace/project file during
    /// development, and falls back to LocalAppData for deployed installations.
    /// </summary>
    public static string CatalogFilePath
    {
        get
        {
            // 1. Current working directory (e.g. when launched from VS Code or terminal)
            string currentDir = Path.Combine(Environment.CurrentDirectory, "launcher-items.json");
            if (File.Exists(currentDir))
            {
                return Path.GetFullPath(currentDir);
            }

            // 2. Project directory during development (bin/Debug/net10.../../../../../launcher-items.json)
            string projectDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "launcher-items.json");
            if (File.Exists(projectDir))
            {
                return Path.GetFullPath(projectDir);
            }

            // 3. Application base directory (next to the executable)
            string appDir = Path.Combine(AppContext.BaseDirectory, "launcher-items.json");
            if (File.Exists(appDir))
            {
                return Path.GetFullPath(appDir);
            }

            // 4. Per-user local application data
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "QuickLauncher",
                "launcher-items.json");
        }
    }

    private void EnsureCatalogExists()
    {
        try
        {
            var dir = Path.GetDirectoryName(_catalogPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (!File.Exists(_catalogPath))
            {
                var bundled = Path.Combine(AppContext.BaseDirectory, "launcher-items.json");
                if (File.Exists(bundled))
                {
                    File.Copy(bundled, _catalogPath, overwrite: false);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not ensure catalog exists: {ex.Message}");
        }
    }

    private void ScheduleReload()
    {
        lock (_lock)
        {
            _debounceCts?.Cancel();
            _debounceCts = new CancellationTokenSource();
            var token = _debounceCts.Token;

            Task.Delay(200, token).ContinueWith(t =>
            {
                if (!t.IsCanceled)
                {
                    Reload();
                }
            }, token, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    public void Reload()
    {
        // 1. Load instant items (custom JSON, config shortcut, built-in tools)
        var instantItems = new List<LauncherItem>();
        AddCustomItems(instantItems);

        instantItems.Add(new LauncherItem(
            "Configure Launcher Items",
            $"Open {Path.GetFileName(_catalogPath)} to add custom items and apps",
            _catalogPath,
            "Config",
            "\uE70F"));

        AddWindowsBuiltInTools(instantItems);

        // Notify with instant items immediately so the launcher opens with zero delay
        _updated(instantItems);

        // 2. Discover Steam games, Epic Games, and Start Menu shortcuts asynchronously in the background
        Task.Run(() =>
        {
            try
            {
                var allItems = new List<LauncherItem>(instantItems);
                AddSteamGames(allItems);
                AddEpicGames(allItems);
                AddDiscoveredShortcuts(allItems);

                var unique = allItems
                    .GroupBy(item => item.Target, StringComparer.OrdinalIgnoreCase)
                    .GroupBy(group => group.First().Title, StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.First().First())
                    .ToList();

                _updated(unique);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Async discovery failed: {ex.Message}");
            }
        });
    }

    private void AddCustomItems(List<LauncherItem> items)
    {
        try
        {
            string? json = null;
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    json = File.ReadAllText(_catalogPath);
                    break;
                }
                catch (IOException)
                {
                    Thread.Sleep(50);
                }
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            var catalog = JsonSerializer.Deserialize<LauncherCatalogFile>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (catalog?.Items is null)
            {
                return;
            }

            foreach (var item in catalog.Items)
            {
                if (!string.IsNullOrWhiteSpace(item.Title)
                    && !string.IsNullOrWhiteSpace(item.Target))
                {
                    items.Add(new LauncherItem(
                        item.Title,
                        item.Subtitle ?? item.Target,
                        item.Target,
                        item.Category ?? "Custom",
                        item.Glyph ?? "\uE71B",
                        item.Banner));
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not read launcher catalog: {ex.Message}");
        }
    }

    private static void AddWindowsBuiltInTools(List<LauncherItem> items)
    {
        items.Add(new LauncherItem("Windows Settings", "System preferences and settings", "ms-settings:", "System", "\uE713"));
        items.Add(new LauncherItem("Task Manager", "Monitor system resources and processes", "taskmgr.exe", "System", "\uE9D9"));
        items.Add(new LauncherItem("Calculator", "Windows Calculator", "calc.exe", "System", "\uE8EF"));
        items.Add(new LauncherItem("Notepad", "Windows Notepad", "notepad.exe", "System", "\uE70F"));
        items.Add(new LauncherItem("File Explorer", "Files and folders", "explorer.exe", "System", "\uEC50"));
        items.Add(new LauncherItem("Snipping Tool", "Capture screenshots and screen recordings", "ms-screenclip:", "System", "\uF406"));
        items.Add(new LauncherItem("Command Prompt", "Windows command prompt", "cmd.exe", "System", "\uE756"));
        items.Add(new LauncherItem("PowerShell", "Windows PowerShell", "powershell.exe", "System", "\uE756"));
    }

    private static void AddDiscoveredShortcuts(List<LauncherItem> items)
    {
        try
        {
            var desktopFolders = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
            };

            foreach (var folder in desktopFolders)
            {
                if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
                {
                    try
                    {
                        foreach (var file in Directory.EnumerateFiles(folder, "*.lnk", SearchOption.TopDirectoryOnly))
                        {
                            AddShortcutFile(items, file);
                        }
                    }
                    catch { }
                }
            }

            var startFolders = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs")
            };

            foreach (var root in startFolders)
            {
                if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
                {
                    ScanStartMenuFolder(items, root, depth: 0, maxDepth: 2);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Shortcut enumeration failed: {ex.Message}");
        }
    }

    private static void ScanStartMenuFolder(List<LauncherItem> items, string folder, int depth, int maxDepth)
    {
        if (depth > maxDepth || !Directory.Exists(folder))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*.lnk"))
            {
                AddShortcutFile(items, file);
            }

            if (depth < maxDepth)
            {
                foreach (var subDir in Directory.EnumerateDirectories(folder))
                {
                    var attr = File.GetAttributes(subDir);
                    if ((attr & FileAttributes.ReparsePoint) == 0)
                    {
                        ScanStartMenuFolder(items, subDir, depth + 1, maxDepth);
                    }
                }
            }
        }
        catch { }
    }

    private static void AddShortcutFile(List<LauncherItem> items, string file)
    {
        var title = Path.GetFileNameWithoutExtension(file);
        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        if (title.Contains("uninstall", StringComparison.OrdinalIgnoreCase)
            || title.Contains("readme", StringComparison.OrdinalIgnoreCase)
            || title.Contains("help", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        items.Add(new LauncherItem(title, "Desktop App", file, "App", "\uE71D"));
    }

    private static void AddSteamGames(List<LauncherItem> items)
    {
        try
        {
            using var localMachine = RegistryKey.OpenBaseKey(
                RegistryHive.LocalMachine,
                RegistryView.Registry64);
            var steamKey = localMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam")
                ?? localMachine.OpenSubKey(@"SOFTWARE\Valve\Steam");

            var steamPath = steamKey?.GetValue("InstallPath") as string;
            steamKey?.Dispose();
            if (string.IsNullOrWhiteSpace(steamPath))
            {
                return;
            }

            var libraryFolders = new List<string> { steamPath };
            var libraryFile = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
            if (File.Exists(libraryFile))
            {
                foreach (var line in File.ReadLines(libraryFile))
                {
                    var match = System.Text.RegularExpressions.Regex.Match(
                        line,
                        "\"path\"\\s+\"(?<path>.+?)\"");
                    if (match.Success)
                    {
                        libraryFolders.Add(match.Groups["path"].Value.Replace("\\\\", "\\"));
                    }
                }
            }

            foreach (var library in libraryFolders.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var steamApps = Path.Combine(library, "steamapps");
                if (!Directory.Exists(steamApps))
                {
                    continue;
                }

                foreach (var manifest in Directory.EnumerateFiles(steamApps, "appmanifest_*.acf"))
                {
                    var name = string.Empty;
                    var appId = string.Empty;
                    foreach (var line in File.ReadLines(manifest))
                    {
                        var nameMatch = System.Text.RegularExpressions.Regex.Match(
                            line,
                            "\"name\"\\s+\"(?<value>.+?)\"");
                        var idMatch = System.Text.RegularExpressions.Regex.Match(
                            line,
                            "\"appid\"\\s+\"(?<value>.+?)\"");
                        if (nameMatch.Success)
                        {
                            name = nameMatch.Groups["value"].Value;
                        }
                        if (idMatch.Success)
                        {
                            appId = idMatch.Groups["value"].Value;
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(appId))
                    {
                        // Official Steam store banner image
                        string? bannerUrl = $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{appId}/header.jpg";

                        // Check if Steam cached artwork locally
                        try
                        {
                            string localCache = Path.Combine(steamPath, "appcache", "librarycache", appId);
                            if (Directory.Exists(localCache))
                            {
                                var localJpg = Directory.EnumerateFiles(localCache, "*.jpg").FirstOrDefault();
                                if (localJpg != null)
                                {
                                    bannerUrl = localJpg;
                                }
                            }
                        }
                        catch { }

                        items.Add(new LauncherItem(
                            name,
                            "Steam game",
                            $"steam://rungameid/{appId}",
                            "Game",
                            "\uE7FC",
                            bannerUrl));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not discover Steam games: {ex.Message}");
        }
    }

    private static void AddEpicGames(List<LauncherItem> items)
    {
        try
        {
            var manifestsPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Epic",
                "EpicGamesLauncher",
                "Data",
                "Manifests");

            if (!Directory.Exists(manifestsPath))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(manifestsPath, "*.item"))
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var manifest = JsonSerializer.Deserialize<EpicManifest>(
                        json,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                    if (manifest is null || manifest.bIsIncompleteInstall)
                    {
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(manifest.LaunchExecutable)
                        || string.IsNullOrWhiteSpace(manifest.AppName)
                        || string.IsNullOrWhiteSpace(manifest.DisplayName))
                    {
                        continue;
                    }

                    var cleanTitle = manifest.DisplayName
                        .Replace("®", "")
                        .Replace("™", "")
                        .Trim();

                    var target = $"com.epicgames.launcher://apps/{Uri.EscapeDataString(manifest.AppName)}?action=launch&silent=true";

                    // Determine Epic Games banner artwork
                    string? banner = null;
                    if (cleanTitle.Contains("Fortnite", StringComparison.OrdinalIgnoreCase))
                    {
                        banner = "https://cdn2.unrealengine.com/fn-social-1920x1080-1920x1080-605809758.jpg";
                    }
                    else if (cleanTitle.Contains("Rocket League", StringComparison.OrdinalIgnoreCase))
                    {
                        banner = "https://cdn2.unrealengine.com/rl-hero-1920x1080-1920x1080-b75d69107ba5.jpg";
                    }
                    else if (cleanTitle.Contains("Unreal Engine", StringComparison.OrdinalIgnoreCase))
                    {
                        banner = "https://cdn2.unrealengine.com/ue-logomark-1920x1080-1920x1080-20220623.jpg";
                    }
                    else if (!string.IsNullOrWhiteSpace(manifest.InstallLocation) && Directory.Exists(manifest.InstallLocation))
                    {
                        try
                        {
                            var splash = Directory.EnumerateFiles(manifest.InstallLocation, "*.*", SearchOption.AllDirectories)
                                .FirstOrDefault(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                                                  || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                                                  || f.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase));
                            if (splash != null)
                            {
                                banner = splash;
                            }
                        }
                        catch { }
                    }

                    items.Add(new LauncherItem(
                        cleanTitle,
                        "Epic Games",
                        target,
                        "Game",
                        "\uE7FC",
                        banner));
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Could not read Epic manifest {file}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not discover Epic Games: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _debounceCts?.Cancel();
        _debounceCts?.Dispose();
        _watcher?.Dispose();
    }

    private sealed class EpicManifest
    {
        public string? DisplayName { get; set; }
        public string? AppName { get; set; }
        public string? LaunchExecutable { get; set; }
        public string? InstallLocation { get; set; }
        public bool bIsIncompleteInstall { get; set; }
    }

    private sealed class LauncherCatalogFile
    {
        public List<LauncherItemDefinition>? Items { get; set; }
    }

    private sealed class LauncherItemDefinition
    {
        public string Title { get; set; } = string.Empty;
        public string? Subtitle { get; set; }
        public string Target { get; set; } = string.Empty;
        public string? Category { get; set; }
        public string? Glyph { get; set; }
        public string? Banner { get; set; }
    }
}
