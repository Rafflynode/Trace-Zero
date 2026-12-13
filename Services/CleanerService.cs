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

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    private static extern bool DnsFlushResolverCache();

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
        Action<string> log,
        bool fullBrowserDeleteCookies = true)
    {
        return category switch
        {
            CleanupCategory.ExecutedProgramsList => CleanExecutedProgramsList(log),
            CleanupCategory.Shellbags => CleanShellbags(log),
            CleanupCategory.Recent => CleanRecent(log),
            CleanupCategory.Prefetch => CleanPrefetch(log),
            CleanupCategory.BrowserHistory => CleanBrowserHistory(selectedBrowserTag, historyMode, log),
            CleanupCategory.FullBrowserClear => CleanFullBrowser(selectedBrowserTag, fullBrowserDeleteCookies, log),
            CleanupCategory.LastActivityView => CleanLastActivityView(log),
            CleanupCategory.CliAndRunHistory => CleanCliAndRunHistory(log),
            CleanupCategory.Notifications => CleanNotifications(log),
            CleanupCategory.WindowsTimeline => CleanWindowsTimeline(log),
            CleanupCategory.DnsCache => CleanDnsCache(log),
            CleanupCategory.UsnJournal => CleanUsnJournal(log),
            CleanupCategory.ShadowCopies => CleanShadowCopies(log),
            CleanupCategory.RecycleBin => EmptyRecycleBin(log),
            CleanupCategory.Srum => CleanSrum(log),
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
                    log($"[Browser] {Loc.T("Закрыт процесс", "Closed process")} {name}.exe");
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

        var ua = CleanExecutedProgramsList(log);
        var sb = CleanShellbags(log);
        removed += ua.RemovedItems + sb.RemovedItems;
        failed += ua.FailedItems + sb.FailedItems;

        if (IsAdministrator())
        {
            var pf = CleanPrefetch(log);
            removed += pf.RemovedItems;
            failed += pf.FailedItems;

            foreach (string evLog in new[] { "Application", "System" })
            {
                if (RunHidden("wevtutil.exe", $"cl {evLog}"))
                {
                    removed++;
                    log($"[LastActivityView] EventLog cleared: {evLog}");
                }
                else
                {
                    failed++;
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

    private static CleanupResult CleanCliAndRunHistory(Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        // 1. История PowerShell (PSReadLine)
        string psReadLineDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "PowerShell", "PSReadLine");

        if (Directory.Exists(psReadLineDir))
        {
            foreach (string file in Directory.EnumerateFiles(psReadLineDir, "*_history.txt"))
            {
                try
                {
                    File.Delete(file);
                    removed++;
                    log($"[CLI/Run] Deleted {Path.GetFileName(file)}");
                }
                catch (Exception ex)
                {
                    failed++;
                    log($"[CLI/Run] {Path.GetFileName(file)}: {ex.Message}");
                }
            }
        }

        // 2. Подсказки Win+R (включая \\сетевые пути), TypedPaths, TypedURLs, Map Network Drive MRU
        string[] mruValueKeys =
        [
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\TypedPaths",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Map Network Drive MRU",
            @"Software\Microsoft\Internet Explorer\TypedURLs",
            @"Software\Microsoft\Internet Explorer\TypedURLsTime"
        ];

        foreach (string key in mruValueKeys)
        {
            var (ok, err) = ClearRegistryValues(Registry.CurrentUser, key, log);
            removed += ok;
            failed += err;
        }

        // 3. MountPoints2 (следы подключённых \\UNC-шар и съёмных томов)
        try
        {
            using var mp2 = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\MountPoints2", writable: true);
            if (mp2 != null)
            {
                foreach (string sub in mp2.GetSubKeyNames())
                {
                    if (sub.StartsWith("##", StringComparison.Ordinal) || sub.Length > 2)
                    {
                        try
                        {
                            mp2.DeleteSubKeyTree(sub, throwOnMissingSubKey: false);
                            removed++;
                        }
                        catch
                        {
                            failed++;
                        }
                    }
                }
                log("[CLI/Run] MountPoints2 UNC traces cleaned.");
            }
        }
        catch (Exception ex)
        {
            failed++;
            log($"[CLI/Run] MountPoints2: {ex.Message}");
        }

        // 4. Сетевые ярлыки (NetHood) и кэш автодополнения Win+R
        string netShortcuts = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "Network Shortcuts");
        if (Directory.Exists(netShortcuts))
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(netShortcuts))
            {
                try
                {
                    if (Directory.Exists(entry)) Directory.Delete(entry, true);
                    else File.Delete(entry);
                    removed++;
                }
                catch
                {
                    failed++;
                }
            }
        }

        if (RunHidden("RunDll32.exe", "InetCpl.cpl,ClearMyTracksByProcess 1"))
        {
            removed++;
            log("[CLI/Run] SHAutoComplete / TypedURLs history flushed.");
        }

        if (IsAdministrator())
        {
            foreach (string psLog in new[] { "Windows PowerShell", "Microsoft-Windows-PowerShell/Operational" })
            {
                if (RunHidden("wevtutil.exe", $"cl \"{psLog}\""))
                {
                    removed++;
                    log($"[CLI/Run] EventLog cleared: {psLog}");
                }
            }
        }

        return new CleanupResult(removed, failed, Loc.T($"Очищено: {removed}", $"Cleaned: {removed}"));
    }

    private static CleanupResult CleanNotifications(Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        string notifDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Windows", "Notifications");

        if (!Directory.Exists(notifDir))
            return new CleanupResult(0, 0, Loc.T("Пусто", "Empty"));

        string dbPath = Path.Combine(notifDir, "wpndatabase.db");
        if (File.Exists(dbPath))
        {
            // Сначала пробуем очистить таблицы SQLite (работает даже если файл открыт системой)
            var (sqlOk, _) = SqliteNative.ExecuteStatements(dbPath,
            [
                "DELETE FROM Notification;",
                "DELETE FROM NotificationData;",
                "DELETE FROM NotificationHandler;",
                "VACUUM;"
            ]);

            if (sqlOk)
            {
                removed++;
                log("[Notifications] wpndatabase.db tables cleared.");
            }
            else
            {
                // Пробуем удалить файлы напрямую
                foreach (string file in Directory.EnumerateFiles(notifDir, "wpndatabase.db*"))
                {
                    try
                    {
                        File.Delete(file);
                        removed++;
                        log($"[Notifications] Deleted {Path.GetFileName(file)}");
                    }
                    catch
                    {
                        failed++;
                        log(Loc.T("[Notifications] wpndatabase.db занят службой уведомлений.",
                                  "[Notifications] wpndatabase.db is locked by Windows Notification service."));
                    }
                }
            }
        }

        return new CleanupResult(removed, failed,
            removed > 0 ? Loc.T($"Очищено: {removed}", $"Cleaned: {removed}") : Loc.T("Занято", "Locked"));
    }

    private static CleanupResult CleanWindowsTimeline(Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        string cdpRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ConnectedDevicesPlatform");

        if (!Directory.Exists(cdpRoot))
            return new CleanupResult(0, 0, Loc.T("Не найдено", "Not found"));

        foreach (string dbFile in Directory.EnumerateFiles(cdpRoot, "ActivitiesCache.db*", SearchOption.AllDirectories))
        {
            try
            {
                File.Delete(dbFile);
                removed++;
                log($"[Timeline] Deleted {dbFile}");
            }
            catch (IOException)
            {
                if (dbFile.EndsWith("ActivitiesCache.db", StringComparison.OrdinalIgnoreCase))
                {
                    var (ok, err) = SqliteNative.ExecuteStatements(dbFile,
                    [
                        "DELETE FROM Activity;",
                        "DELETE FROM ActivityOperation;",
                        "DELETE FROM Activity_PackageId;",
                        "DELETE FROM ManualSequence;",
                        "VACUUM;"
                    ]);
                    if (ok)
                    {
                        removed++;
                        log($"[Timeline] Cleared SQLite tables in {dbFile}");
                    }
                    else
                    {
                        failed++;
                        log($"[Timeline] {err}");
                    }
                }
            }
            catch (Exception ex)
            {
                failed++;
                log($"[Timeline] {ex.Message}");
            }
        }

        return new CleanupResult(removed, failed,
            removed > 0 ? Loc.T($"Баз: {removed}", $"Databases: {removed}") : Loc.T("Пусто", "Empty"));
    }

    private static CleanupResult CleanDnsCache(Action<string> log)
    {
        try
        {
            bool flushed = DnsFlushResolverCache();
            if (!flushed)
                flushed = RunHidden("ipconfig.exe", "/flushdns");

            if (flushed)
            {
                log("[DNS] Resolver cache flushed.");
                return new CleanupResult(1, 0, Loc.T("Сброшен", "Flushed"));
            }

            log("[DNS] Failed to flush DNS cache.");
            return new CleanupResult(0, 1, Loc.T("Ошибка", "Error"));
        }
        catch (Exception ex)
        {
            log($"[DNS] {ex.Message}");
            return new CleanupResult(0, 1, Loc.T("Ошибка", "Error"));
        }
    }

    private static CleanupResult CleanUsnJournal(Action<string> log)
    {
        if (!IsAdministrator())
        {
            log(Loc.T("[USN] Требуются права администратора.", "[USN] Administrator privileges required."));
            return new CleanupResult(0, 1, Loc.T("Нужен админ", "Admin required"));
        }

        int removed = 0;
        int failed = 0;

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                continue;

            try
            {
                if (!drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
                    continue;

                string vol = drive.Name.TrimEnd('\\');
                if (RunHidden("fsutil.exe", $"usn deletejournal /d {vol}"))
                {
                    removed++;
                    log($"[USN] Deleted USN journal on {vol}");
                }
                else
                {
                    log($"[USN] No active journal or skipped on {vol}");
                }
            }
            catch (Exception ex)
            {
                failed++;
                log($"[USN] {drive.Name}: {ex.Message}");
            }
        }

        return new CleanupResult(removed, failed, Loc.T($"Томов: {removed}", $"Volumes: {removed}"));
    }

    private static CleanupResult CleanShadowCopies(Action<string> log)
    {
        if (!IsAdministrator())
        {
            log(Loc.T("[VSS] Требуются права администратора.", "[VSS] Administrator privileges required."));
            return new CleanupResult(0, 1, Loc.T("Нужен админ", "Admin required"));
        }

        try
        {
            bool ok = RunHidden("vssadmin.exe", "delete shadows /all /quiet", timeoutMs: 15000);
            if (ok)
            {
                log("[VSS] Shadow copies deleted.");
                return new CleanupResult(1, 0, Loc.T("Удалены", "Deleted"));
            }

            log("[VSS] No shadow copies found or vssadmin returned non-zero.");
            return new CleanupResult(0, 0, Loc.T("Пусто", "Empty"));
        }
        catch (Exception ex)
        {
            log($"[VSS] {ex.Message}");
            return new CleanupResult(0, 1, Loc.T("Ошибка", "Error"));
        }
    }

    private static CleanupResult CleanFullBrowser(string selectedBrowserTag, bool deleteCookies, Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        var profiles = GetBrowserProfileDirs(selectedBrowserTag);
        if (profiles.Count == 0)
        {
            log(Loc.T("[FullBrowser] Профили браузеров не найдены.", "[FullBrowser] No browser profiles found."));
            return new CleanupResult(0, 0, Loc.T("Не найдено", "Not found"));
        }

        List<string> chromiumFiles =
        [
            "History", "History-journal", "History-wal", "History-shm",
            "Top Sites", "Top Sites-journal",
            "Visited Links",
            "Web Data", "Web Data-journal",
            "Favicons", "Favicons-journal",
            "Shortcuts", "Shortcuts-journal",
            "Current Session", "Current Tabs", "Last Session", "Last Tabs"
        ];

        if (deleteCookies)
        {
            chromiumFiles.AddRange([
                "Cookies", "Cookies-journal",
                Path.Combine("Network", "Cookies"),
                Path.Combine("Network", "Cookies-journal")
            ]);
        }

        string[] chromiumDirs =
        [
            "Cache", "Code Cache", "GPUCache", "Sessions", "Session Storage", "Service Worker"
        ];

        List<string> firefoxFiles =
        [
            "formhistory.sqlite", "favicons.sqlite", "webappsstore.sqlite",
            "sessionstore.jsonlz4"
        ];

        if (deleteCookies)
        {
            firefoxFiles.AddRange([
                "cookies.sqlite", "cookies.sqlite-wal", "cookies.sqlite-shm"
            ]);
        }

        if (!deleteCookies)
        {
            log(Loc.T("[FullBrowser] Cookies сохранены (отключено в Настройках).",
                      "[FullBrowser] Cookies preserved (disabled in Settings)."));
        }

        string[] firefoxDirs =
        [
            "cache2", "startupCache", "thumbnails", "sessionstore-backups"
        ];

        foreach (var (browserName, profileDir, isFirefox) in profiles)
        {
            if (isFirefox)
            {
                string placesDb = Path.Combine(profileDir, "places.sqlite");
                if (File.Exists(placesDb))
                {
                    var (ok, _) = SqliteNative.ExecuteStatements(placesDb,
                    [
                        "DELETE FROM moz_historyvisits;",
                        "DELETE FROM moz_places WHERE id NOT IN (SELECT fk FROM moz_bookmarks WHERE fk IS NOT NULL);",
                        "DELETE FROM moz_annos;",
                        "VACUUM;"
                    ]);
                    if (ok) removed++;
                }

                foreach (string rel in firefoxFiles)
                {
                    if (TryDeleteFile(Path.Combine(profileDir, rel))) removed++;
                }
                foreach (string relDir in firefoxDirs)
                {
                    if (TryDeleteDirectory(Path.Combine(profileDir, relDir))) removed++;
                }
            }
            else
            {
                foreach (string rel in chromiumFiles)
                {
                    if (TryDeleteFile(Path.Combine(profileDir, rel))) removed++;
                }
                foreach (string relDir in chromiumDirs)
                {
                    if (TryDeleteDirectory(Path.Combine(profileDir, relDir))) removed++;
                }
            }

            log($"[FullBrowser] Cleaned {browserName}: {profileDir}");
        }

        return new CleanupResult(removed, failed, Loc.T($"Объектов: {removed}", $"Items: {removed}"));
    }

    private static CleanupResult CleanSrum(Action<string> log)
    {
        if (!IsAdministrator())
        {
            log(Loc.T("[SRUM] Требуются права администратора.", "[SRUM] Administrator privileges required."));
            return new CleanupResult(0, 1, Loc.T("Нужен админ", "Admin required"));
        }

        string sruDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "sru");

        if (!Directory.Exists(sruDir))
            return new CleanupResult(0, 0, Loc.T("Не найдено", "Not found"));

        int removed = 0;
        int failed = 0;

        RunHidden("sc.exe", "stop dps", timeoutMs: 8000);
        Thread.Sleep(800);

        try
        {
            foreach (string file in Directory.EnumerateFiles(sruDir))
            {
                if (TryDeleteFile(file))
                {
                    removed++;
                    log($"[SRUM] Deleted {Path.GetFileName(file)}");
                }
                else
                {
                    failed++;
                    log($"[SRUM] Locked/Failed: {Path.GetFileName(file)}");
                }
            }
        }
        catch (Exception ex)
        {
            failed++;
            log($"[SRUM] {ex.Message}");
        }
        finally
        {
            RunHidden("sc.exe", "start dps", timeoutMs: 5000);
        }

        return new CleanupResult(removed, failed, Loc.T($"Файлов: {removed}", $"Files: {removed}"));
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

    public static List<(string BrowserName, string ProfileDir, bool IsFirefox)> GetBrowserProfileDirs(string browserTag)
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
                    results.Add((name, profileDir, false));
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
                if (Directory.Exists(dir))
                    results.Add(("Opera", dir, false));
            }
        }

        if (browserTag is "All" or "Firefox")
        {
            string ffProfiles = Path.Combine(appData, "Mozilla", "Firefox", "Profiles");
            if (Directory.Exists(ffProfiles))
            {
                foreach (string profile in Directory.EnumerateDirectories(ffProfiles))
                    results.Add(("Mozilla Firefox", profile, true));
            }
        }

        return results;
    }

    public static List<(string BrowserName, string FilePath, bool IsFirefox)> GetBrowserHistoryTargets(string browserTag)
    {
        var results = new List<(string, string, bool)>();
        foreach (var (name, dir, isFirefox) in GetBrowserProfileDirs(browserTag))
        {
            string file = Path.Combine(dir, isFirefox ? "places.sqlite" : "History");
            if (File.Exists(file))
                results.Add((name, file, isFirefox));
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

    private static bool RunHidden(string fileName, string arguments, int timeoutMs = 5000)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (proc == null) return false;
            proc.WaitForExit(timeoutMs);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryDeleteDirectory(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return false;
            Directory.Delete(path, recursive: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}