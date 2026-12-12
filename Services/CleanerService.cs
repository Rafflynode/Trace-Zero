using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using LNX.Models;
using Microsoft.Win32;

namespace LNX.Services;

public record CleanupResult(int RemovedItems, int FailedItems, string Summary);

public static class CleanerService
{
    private const uint SHERB_NOCONFIRMATION = 0x00000001;
    private const uint SHERB_NOPROGRESSUI = 0x00000002;
    private const uint SHERB_NOSOUND = 0x00000004;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static CleanupResult Execute(
        CleanupCategory category,
        string selectedBrowserTag,
        BrowserHistoryMode historyMode,
        Action<string> log)
    {
        return category switch
        {
            CleanupCategory.ExecutedProgramsList => CleanExecutedProgramsList(log),
            CleanupCategory.Shellbags => CleanShellbags(log),
            CleanupCategory.Recent => CleanRecent(log),
            CleanupCategory.Prefetch => CleanPrefetch(log),
            CleanupCategory.BrowserHistory => CleanBrowserHistory(selectedBrowserTag, historyMode, log),
            CleanupCategory.LastActivityView => CleanLastActivityView(log),
            CleanupCategory.RecycleBin => EmptyRecycleBin(log),
            _ => new CleanupResult(0, 0, "Unknown")
        };
    }

    public static CleanupResult RunBasicCleanup(
        string selectedBrowserTag,
        BrowserHistoryMode historyMode,
        Action<string> log)
    {
        log(Loc.T("=== Запуск базовой очистки (Корзина + History) ===",
                  "=== Starting basic cleanup (Recycle Bin + History) ==="));
        var bin = EmptyRecycleBin(log);
        var hist = CleanBrowserHistory(selectedBrowserTag, historyMode, log);
        int removed = bin.RemovedItems + hist.RemovedItems;
        int failed = bin.FailedItems + hist.FailedItems;
        return new CleanupResult(
            removed,
            failed,
            Loc.T($"Удалено: {removed}, ошибок: {failed}", $"Removed: {removed}, errors: {failed}"));
    }

    public static List<string> GetRunningTargetBrowsers(string browserTag)
    {
        var map = new (string Tag, string ProcName, string DisplayName)[]
        {
            ("Chrome", "chrome", "Google Chrome"),
            ("Edge", "msedge", "Microsoft Edge"),
            ("Brave", "brave", "Brave"),
            ("Yandex", "browser", "Yandex Browser"),
            ("Opera", "opera", "Opera"),
            ("Firefox", "firefox", "Mozilla Firefox")
        };

        var running = new List<string>();
        foreach (var (tag, procName, display) in map)
        {
            if (browserTag != "All" && browserTag != tag) continue;

            var procs = Process.GetProcessesByName(procName);
            bool any = procs.Length > 0;
            foreach (var p in procs) p.Dispose();

            if (any)
                running.Add(display);
        }

        return running;
    }

    public static void CloseBrowserProcesses(string browserTag, Action<string> log)
    {
        var procNames = new List<string>();
        if (browserTag is "All" or "Chrome") procNames.Add("chrome");
        if (browserTag is "All" or "Edge") procNames.Add("msedge");
        if (browserTag is "All" or "Brave") procNames.Add("brave");
        if (browserTag is "All" or "Yandex") procNames.Add("browser");
        if (browserTag is "All" or "Opera") procNames.Add("opera");
        if (browserTag is "All" or "Firefox") procNames.Add("firefox");

        foreach (string name in procNames)
        {
            foreach (var proc in Process.GetProcessesByName(name))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(2500);
                    log($"[History] {Loc.T("Закрыт процесс", "Closed process")} {name}.exe");
                }
                catch
                {
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
    }

    private static CleanupResult CleanExecutedProgramsList(Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        string[] hkcuPaths =
        [
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache",
            @"Software\Microsoft\Windows\ShellNoRoam\MUICache",
            @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store",
            @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Persisted",
            @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU"
        ];

        foreach (string path in hkcuPaths)
        {
            var (ok, err) = ClearRegistryValues(Registry.CurrentUser, path, log);
            removed += ok;
            failed += err;
        }

        try
        {
            using var uaKey = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist", writable: true);
            if (uaKey != null)
            {
                foreach (string guidSub in uaKey.GetSubKeyNames())
                {
                    var (ok, err) = ClearRegistryValues(uaKey, $@"{guidSub}\Count", log);
                    removed += ok;
                    failed += err;
                }
            }
        }
        catch (Exception ex)
        {
            failed++;
            log($"[ExecutedProgramsList] UserAssist: {ex.Message}");
        }

        if (IsAdministrator())
        {
            try
            {
                string? sid = WindowsIdentity.GetCurrent().User?.Value;
                if (!string.IsNullOrEmpty(sid))
                {
                    var (ok, err) = ClearRegistryValues(
                        Registry.LocalMachine,
                        $@"SYSTEM\CurrentControlSet\Services\bam\State\UserSettings\{sid}",
                        log);
                    removed += ok;
                    failed += err;
                }
            }
            catch (Exception ex)
            {
                failed++;
                log($"[ExecutedProgramsList] BAM: {ex.Message}");
            }
        }
        else
        {
            log(Loc.T("[ExecutedProgramsList] BAM пропущен (нужны права администратора).",
                      "[ExecutedProgramsList] BAM skipped (admin rights required)."));
        }

        return new CleanupResult(removed, failed, Loc.T($"Записей: {removed}", $"Entries: {removed}"));
    }

    private static CleanupResult CleanShellbags(Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        string[] shellbagPaths =
        [
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\BagMRU",
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags",
            @"Software\Microsoft\Windows\Shell\BagMRU",
            @"Software\Microsoft\Windows\Shell\Bags",
            @"Software\Microsoft\Windows\ShellNoRoam\BagMRU",
            @"Software\Microsoft\Windows\ShellNoRoam\Bags"
        ];

        foreach (string path in shellbagPaths)
        {
            try
            {
                using var existing = Registry.CurrentUser.OpenSubKey(path);
                if (existing == null) continue;

                Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
                removed++;
                log($"[Shellbags] HKCU\\{path}");
            }
            catch (Exception ex)
            {
                failed++;
                log($"[Shellbags] {path}: {ex.Message}");
            }
        }

        return new CleanupResult(removed, failed,
            removed > 0
                ? Loc.T($"Веток: {removed}", $"Keys: {removed}")
                : Loc.T("Пусто", "Empty"));
    }

    private static CleanupResult CleanRecent(Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        string recentDir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        string[] directories =
        [
            recentDir,
            Path.Combine(recentDir, "AutomaticDestinations"),
            Path.Combine(recentDir, "CustomDestinations")
        ];

        foreach (string dir in directories)
        {
            if (!Directory.Exists(dir)) continue;

            foreach (string file in Directory.EnumerateFiles(dir))
            {
                try
                {
                    File.Delete(file);
                    removed++;
                }
                catch (Exception ex)
                {
                    failed++;
                    log($"[Recent] {Path.GetFileName(file)}: {ex.Message}");
                }
            }
        }

        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs",
                throwOnMissingSubKey: false);
            removed++;
            log("[Recent] Explorer\\RecentDocs");
        }
        catch (Exception ex)
        {
            failed++;
            log($"[Recent] RecentDocs: {ex.Message}");
        }

        return new CleanupResult(removed, failed, Loc.T($"Объектов: {removed}", $"Items: {removed}"));
    }

    private static CleanupResult CleanPrefetch(Action<string> log)
    {
        if (!IsAdministrator())
        {
            log(Loc.T("[Prefetch] Требуются права администратора.", "[Prefetch] Administrator privileges required."));
            return new CleanupResult(0, 1, Loc.T("Нужен админ", "Admin required"));
        }

        string prefetchDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Prefetch");

        if (!Directory.Exists(prefetchDir))
            return new CleanupResult(0, 0, Loc.T("Не найдено", "Not found"));

        int removed = 0;
        int failed = 0;

        foreach (string file in Directory.EnumerateFiles(prefetchDir, "*.pf"))
        {
            try
            {
                File.Delete(file);
                removed++;
            }
            catch (Exception ex)
            {
                failed++;
                log($"[Prefetch] {Path.GetFileName(file)}: {ex.Message}");
            }
        }

        log($"[Prefetch] .pf: {removed}");
        return new CleanupResult(removed, failed, Loc.T($"Файлов .pf: {removed}", $".pf files: {removed}"));
    }

    private static CleanupResult CleanLastActivityView(Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        // 1. Ветки реестра MRU / OpenSave / Search / Direct3D (запуск игр и программ)
        string[] subKeyTrees =
        [
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\OpenSavePidlMRU",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\LastVisitedPidlMRU",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\CIDSizeMRU",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\FirstFolder",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\WordWheelQuery",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs",
            @"Software\Microsoft\Windows\CurrentVersion\Search\RecentApps",
            @"Software\Microsoft\Direct3D\MostRecentApplication",
            @"Software\Wow6432Node\Microsoft\Direct3D\MostRecentApplication",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\FeatureUsage\AppSwitched",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\FeatureUsage\AppLaunch",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\FeatureUsage\ShowJumpView",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\FeatureUsage\TrayNotify"
        ];

        foreach (string tree in subKeyTrees)
        {
            try
            {
                using var check = Registry.CurrentUser.OpenSubKey(tree);
                if (check == null) continue;
                Registry.CurrentUser.DeleteSubKeyTree(tree, throwOnMissingSubKey: false);
                removed++;
                log($"[LastActivityView] HKCU\\{tree}");
            }
            catch (Exception ex)
            {
                failed++;
                log($"[LastActivityView] {tree}: {ex.Message}");
            }
        }

        string[] valueKeys =
        [
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\TypedPaths",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU",
            @"Software\Microsoft\Internet Explorer\TypedURLs"
        ];

        foreach (string keyPath in valueKeys)
        {
            var (ok, err) = ClearRegistryValues(Registry.CurrentUser, keyPath, log);
            removed += ok;
            failed += err;
        }

        // 2. Папка Recent + Jump Lists + CrashDumps + WER
        var rec = CleanRecent(log);
        removed += rec.RemovedItems;
        failed += rec.FailedItems;

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string crashDumps = Path.Combine(localAppData, "CrashDumps");
        if (Directory.Exists(crashDumps))
        {
            foreach (string f in Directory.EnumerateFiles(crashDumps))
            {
                try { File.Delete(f); removed++; } catch { failed++; }
            }
        }

        string localWer = Path.Combine(localAppData, "Microsoft", "Windows", "WER");
        string progWer = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Microsoft", "Windows", "WER");

        foreach (string werRoot in new[] { localWer, progWer })
        {
            foreach (string sub in new[] { "ReportArchive", "ReportQueue" })
            {
                string target = Path.Combine(werRoot, sub);
                if (!Directory.Exists(target)) continue;

                foreach (string dir in Directory.EnumerateDirectories(target))
                {
                    try { Directory.Delete(dir, recursive: true); removed++; } catch { failed++; }
                }
            }
        }

        // 3. ExecutedProgramsList (UserAssist, MUICache, AppCompatFlags, BAM) + Shellbags
        var ua = CleanExecutedProgramsList(log);
        var sb = CleanShellbags(log);
        removed += ua.RemovedItems + sb.RemovedItems;
        failed += ua.FailedItems + sb.FailedItems;

        // 4. Prefetch и EventLog (при наличии прав администратора — главный источник запуска игр в LastActivityView)
        if (IsAdministrator())
        {
            var pf = CleanPrefetch(log);
            removed += pf.RemovedItems;
            failed += pf.FailedItems;

            foreach (string evLog in new[] { "Application", "System" })
            {
                try
                {
                    using var proc = Process.Start(new ProcessStartInfo
                    {
                        FileName = "wevtutil.exe",
                        Arguments = $"cl {evLog}",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    proc?.WaitForExit(5000);
                    removed++;
                    log($"[LastActivityView] EventLog cleared: {evLog}");
                }
                catch (Exception ex)
                {
                    failed++;
                    log($"[LastActivityView] EventLog {evLog}: {ex.Message}");
                }
            }
        }
        else
        {
            log(Loc.T("[LastActivityView] Prefetch и EventLog пропущены без прав админа.",
                      "[LastActivityView] Prefetch and EventLog skipped without admin rights."));
        }

        return new CleanupResult(removed, failed, Loc.T($"Очищено: {removed}", $"Cleaned: {removed}"));
    }

    private static CleanupResult CleanBrowserHistory(
        string selectedBrowserTag,
        BrowserHistoryMode mode,
        Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        var targets = GetBrowserHistoryTargets(selectedBrowserTag);
        if (targets.Count == 0)
        {
            log(Loc.T("[History] Файлы истории не найдены.", "[History] No browser history files found."));
            return new CleanupResult(0, 0, Loc.T("Не найдено", "Not found"));
        }

        foreach (var (browserName, filePath, isFirefox) in targets)
        {
            try
            {
                if (!File.Exists(filePath)) continue;

                if (mode == BrowserHistoryMode.All)
                {
                    File.Delete(filePath);
                    foreach (string suffix in new[] { "-journal", "-wal", "-shm" })
                    {
                        string aux = filePath + suffix;
                        if (File.Exists(aux))
                            File.Delete(aux);
                    }
                    removed++;
                    log($"[History: All] {browserName}: {filePath}");
                }
                else
                {
                    string[] sql = GetSelectiveSql(mode, isFirefox);
                    var (ok, err) = SqliteNative.ExecuteStatements(filePath, sql);
                    if (ok)
                    {
                        removed++;
                        log($"[History: {mode}] {browserName}: {filePath}");
                    }
                    else
                    {
                        failed++;
                        log($"[History] {browserName}: {err}");
                    }
                }
            }
            catch (IOException)
            {
                failed++;
                log(Loc.T($"[History] Файл занят ({browserName}): закройте браузер.",
                          $"[History] File in use ({browserName}): close the browser."));
            }
            catch (Exception ex)
            {
                failed++;
                log($"[History] {browserName}: {ex.Message}");
            }
        }

        return new CleanupResult(removed, failed, Loc.T($"Баз: {removed}", $"Databases: {removed}"));
    }

    private static string[] GetSelectiveSql(BrowserHistoryMode mode, bool isFirefox)
    {
        if (isFirefox)
        {
            return mode == BrowserHistoryMode.HistoryOnly
                ? [
                    "DELETE FROM moz_historyvisits;",
                    "DELETE FROM moz_places WHERE id NOT IN (SELECT fk FROM moz_bookmarks WHERE fk IS NOT NULL);",
                    "VACUUM;"
                  ]
                : [
                    "DELETE FROM moz_annos WHERE anno_attribute_id IN (SELECT id FROM moz_anno_attributes WHERE name LIKE 'downloads/%');",
                    "VACUUM;"
                  ];
        }

        return mode == BrowserHistoryMode.HistoryOnly
            ? [
                "DELETE FROM visits;",
                "DELETE FROM visit_source;",
                "DELETE FROM keyword_search_terms;",
                "DELETE FROM segment_usage;",
                "DELETE FROM segments;",
                "DELETE FROM urls;",
                "VACUUM;"
              ]
            : [
                "DELETE FROM downloads_url_chains;",
                "DELETE FROM downloads_slices;",
                "DELETE FROM downloads;",
                "VACUUM;"
              ];
    }

    public static List<(string BrowserName, string FilePath, bool IsFirefox)> GetBrowserHistoryTargets(string browserTag)
    {
        var results = new List<(string, string, bool)>();
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        void ScanChromium(string name, string userDataDir)
        {
            if (!Directory.Exists(userDataDir)) return;
            foreach (string profileDir in Directory.EnumerateDirectories(userDataDir))
            {
                string dirName = Path.GetFileName(profileDir);
                if (dirName.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                    dirName.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
                {
                    string historyFile = Path.Combine(profileDir, "History");
                    if (File.Exists(historyFile))
                        results.Add((name, historyFile, false));
                }
            }
        }

        if (browserTag is "All" or "Chrome")
            ScanChromium("Google Chrome", Path.Combine(localAppData, "Google", "Chrome", "User Data"));

        if (browserTag is "All" or "Edge")
            ScanChromium("Microsoft Edge", Path.Combine(localAppData, "Microsoft", "Edge", "User Data"));

        if (browserTag is "All" or "Brave")
            ScanChromium("Brave", Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data"));

        if (browserTag is "All" or "Yandex")
            ScanChromium("Yandex Browser", Path.Combine(localAppData, "Yandex", "YandexBrowser", "User Data"));

        if (browserTag is "All" or "Opera")
        {
            string[] operaDirs =
            [
                Path.Combine(appData, "Opera Software", "Opera Stable"),
                Path.Combine(appData, "Opera Software", "Opera GX Stable")
            ];
            foreach (string dir in operaDirs)
            {
                string hist = Path.Combine(dir, "History");
                if (File.Exists(hist))
                    results.Add(("Opera", hist, false));
            }
        }

        if (browserTag is "All" or "Firefox")
        {
            string ffProfiles = Path.Combine(appData, "Mozilla", "Firefox", "Profiles");
            if (Directory.Exists(ffProfiles))
            {
                foreach (string profile in Directory.EnumerateDirectories(ffProfiles))
                {
                    string places = Path.Combine(profile, "places.sqlite");
                    if (File.Exists(places))
                        results.Add(("Mozilla Firefox", places, true));
                }
            }
        }

        return results;
    }

    private static CleanupResult EmptyRecycleBin(Action<string> log)
    {
        try
        {
            uint result = SHEmptyRecycleBin(
                IntPtr.Zero,
                null,
                SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);

            if (result == 0)
            {
                log(Loc.T("[Корзина] Очищена.", "[Recycle Bin] Emptied."));
                return new CleanupResult(1, 0, Loc.T("Очищена", "Emptied"));
            }

            log(Loc.T("[Корзина] Уже пуста.", "[Recycle Bin] Already empty."));
            return new CleanupResult(0, 0, Loc.T("Пусто", "Empty"));
        }
        catch (Exception ex)
        {
            log($"[RecycleBin] {ex.Message}");
            return new CleanupResult(0, 1, Loc.T("Ошибка", "Error"));
        }
    }

    private static (int Removed, int Failed) ClearRegistryValues(RegistryKey root, string subKeyPath, Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        try
        {
            using var key = root.OpenSubKey(subKeyPath, writable: true);
            if (key == null) return (0, 0);

            foreach (string valueName in key.GetValueNames())
            {
                if (string.IsNullOrEmpty(valueName)) continue;
                try
                {
                    key.DeleteValue(valueName, throwOnMissingValue: false);
                    removed++;
                }
                catch
                {
                    failed++;
                }
            }

            if (removed > 0)
                log($"[Reg] {subKeyPath}: -{removed}");
        }
        catch (Exception ex)
        {
            failed++;
            log($"[Reg] {subKeyPath}: {ex.Message}");
        }

        return (removed, failed);
    }
}