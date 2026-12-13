using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace LNX.Services;

public enum LogsTargetLevel
{
    BamDam = 0,
    UserAssist = 1,
    Shimcache = 2,
    Amcache = 3,
    All = 4
}

public static class TestToolsService
{
    public static (int Removed, int Failed, string Summary) CleanLogsTargets(
        IEnumerable<LogsTargetLevel> targets,
        Action<string> log)
    {
        int totalR = 0;
        int totalF = 0;

        foreach (var target in targets.Distinct())
        {
            var (r, f, _) = CleanLogsByLevel(target, log);
            totalR += r;
            totalF += f;
        }

        return (totalR, totalF, Loc.T($"Удалено: {totalR}, ошибок: {totalF}", $"Removed: {totalR}, errors: {totalF}"));
    }

    public static (int Removed, int Failed, string Summary) CleanLogsByLevel(
        LogsTargetLevel level,
        Action<string> log)
    {
        if (level == LogsTargetLevel.All)
        {
            int totalR = 0;
            int totalF = 0;
            foreach (var sub in new[]
            {
                LogsTargetLevel.BamDam,
                LogsTargetLevel.UserAssist,
                LogsTargetLevel.Shimcache,
                LogsTargetLevel.Amcache
            })
            {
                var (r, f, _) = CleanLogsByLevel(sub, log);
                totalR += r;
                totalF += f;
            }

            return (totalR, totalF, Loc.T($"Удалено: {totalR}, ошибок: {totalF}", $"Removed: {totalR}, errors: {totalF}"));
        }

        return level switch
        {
            LogsTargetLevel.BamDam => CleanBamDam(log),
            LogsTargetLevel.UserAssist => CleanUserAssist(log),
            LogsTargetLevel.Shimcache => CleanShimcache(log),
            LogsTargetLevel.Amcache => CleanAmcache(log),
            _ => (0, 0, "Unknown")
        };
    }

    private static (int Removed, int Failed, string Summary) CleanBamDam(Action<string> log)
    {
        if (!CleanerService.IsAdministrator())
        {
            log(Loc.T("[Logs: BAM/DAM] Нужны права администратора.", "[Logs: BAM/DAM] Administrator privileges required."));
            return (0, 1, Loc.T("Нужен админ", "Admin required"));
        }

        int removed = 0;
        int failed = 0;
        string? sid = WindowsIdentity.GetCurrent().User?.Value;
        if (string.IsNullOrEmpty(sid))
            return (0, 1, Loc.T("SID не найден", "SID not found"));

        foreach (string svc in new[] { "bam", "dam" })
        {
            string path = $@"SYSTEM\CurrentControlSet\Services\{svc}\State\UserSettings\{sid}";
            try
            {
                using var key = OpenWritableWithElevationFallback(Registry.LocalMachine, path);
                if (key == null) continue;

                foreach (string val in key.GetValueNames())
                {
                    if (string.IsNullOrEmpty(val)) continue;
                    try
                    {
                        key.DeleteValue(val, throwOnMissingValue: false);
                        removed++;
                    }
                    catch
                    {
                        failed++;
                    }
                }
                log($"[Logs: {svc.ToUpperInvariant()}] Cleaned {path}");
            }
            catch (Exception ex)
            {
                failed++;
                log($"[Logs: {svc.ToUpperInvariant()}] {ex.Message}");
            }
        }

        return (removed, failed, Loc.T($"BAM/DAM записей: {removed}", $"BAM/DAM entries: {removed}"));
    }

    private static (int Removed, int Failed, string Summary) CleanUserAssist(Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        try
        {
            using var uaKey = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist", writable: true);
            if (uaKey != null)
            {
                foreach (string guidSub in uaKey.GetSubKeyNames())
                {
                    using var countKey = uaKey.OpenSubKey($@"{guidSub}\Count", writable: true);
                    if (countKey == null) continue;

                    foreach (string val in countKey.GetValueNames())
                    {
                        if (string.IsNullOrEmpty(val)) continue;
                        try
                        {
                            countKey.DeleteValue(val, throwOnMissingValue: false);
                            removed++;
                        }
                        catch
                        {
                            failed++;
                        }
                    }
                }
                log($"[Logs: UserAssist] Removed {removed} entries.");
            }
        }
        catch (Exception ex)
        {
            failed++;
            log($"[Logs: UserAssist] {ex.Message}");
        }

        return (removed, failed, Loc.T($"UserAssist записей: {removed}", $"UserAssist entries: {removed}"));
    }

    private static (int Removed, int Failed, string Summary) CleanShimcache(Action<string> log)
    {
        if (!CleanerService.IsAdministrator())
        {
            log(Loc.T("[Logs: Shimcache] Нужны права администратора.", "[Logs: Shimcache] Administrator privileges required."));
            return (0, 1, Loc.T("Нужен админ", "Admin required"));
        }

        int removed = 0;
        int failed = 0;
        const string path = @"SYSTEM\CurrentControlSet\Control\Session Manager\AppCompatCache";

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(path, writable: true);
            if (key != null)
            {
                foreach (string val in key.GetValueNames())
                {
                    try
                    {
                        key.DeleteValue(val, throwOnMissingValue: false);
                        removed++;
                    }
                    catch
                    {
                        failed++;
                    }
                }
                log($"[Logs: Shimcache] AppCompatCache cleared ({removed}).");
            }
        }
        catch (Exception ex)
        {
            failed++;
            log($"[Logs: Shimcache] {ex.Message}");
        }

        return (removed, failed, Loc.T($"Shimcache: {removed}", $"Shimcache: {removed}"));
    }

    private static (int Removed, int Failed, string Summary) CleanAmcache(Action<string> log)
    {
        if (!CleanerService.IsAdministrator())
        {
            log(Loc.T("[Logs: Amcache] Нужны права администратора.", "[Logs: Amcache] Administrator privileges required."));
            return (0, 1, Loc.T("Нужен админ", "Admin required"));
        }

        string programsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "AppCompat", "Programs");

        if (!Directory.Exists(programsDir))
            return (0, 0, Loc.T("Не найдено", "Not found"));

        int removed = 0;
        int failed = 0;

        foreach (string file in Directory.EnumerateFiles(programsDir, "Amcache.hve*"))
        {
            try
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
                removed++;
                log($"[Logs: Amcache] Deleted {Path.GetFileName(file)}");
            }
            catch (Exception ex)
            {
                failed++;
                log($"[Logs: Amcache] {Path.GetFileName(file)}: {ex.Message}");
            }
        }

        return (removed, failed, Loc.T($"Amcache файлов: {removed}", $"Amcache files: {removed}"));
    }

    public static (int Removed, int Failed, string Summary) CleanEvents(Action<string> log)
    {
        if (!CleanerService.IsAdministrator())
        {
            log(Loc.T("[Events] Требуются права администратора.", "[Events] Administrator privileges required."));
            return (0, 1, Loc.T("Нужен админ", "Admin required"));
        }

        int cleared = 0;
        int failed = 0;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "wevtutil.exe",
                Arguments = "el",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc != null)
            {
                string output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(10000);

                var channels = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string channel in channels)
                {
                    if (RunHidden("wevtutil.exe", $"cl \"{channel}\""))
                        cleared++;
                    else
                        failed++;
                }
            }
        }
        catch (Exception ex)
        {
            failed++;
            log($"[Events] {ex.Message}");
        }

        log($"[Events] Cleared channels: {cleared}, skipped/failed: {failed}");
        return (cleared, failed, Loc.T($"Журналов очищено: {cleared}", $"Logs cleared: {cleared}"));
    }

    public static (int Removed, int Failed, string Summary) RunInterfile(
        InterfileWindow window,
        bool cleanEtw,
        bool cleanWindowsSearch,
        Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        // 1. ActivitiesCache.db за выбранный период
        TimeSpan span = AppSettingsService.GetTimeSpan(window);
        long cutoffUnix = DateTimeOffset.UtcNow.Subtract(span).ToUnixTimeSeconds();

        string cdpRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ConnectedDevicesPlatform");

        if (Directory.Exists(cdpRoot))
        {
            try
            {
                var enumOpts = new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = true
                };

                foreach (string dbFile in Directory.EnumerateFiles(cdpRoot, "ActivitiesCache.db", enumOpts))
                {
                    try
                    {
                        var (ok, err) = SqliteNative.ExecuteStatements(dbFile,
                        [
                            $"DELETE FROM Activity WHERE LastModifiedTime >= {cutoffUnix} OR StartTime >= {cutoffUnix};",
                            $"DELETE FROM ActivityOperation WHERE LastModifiedTime >= {cutoffUnix} OR StartTime >= {cutoffUnix};",
                            "VACUUM;"
                        ]);

                        if (ok)
                        {
                            removed++;
                            log($"[Interfile] Timeline cleared ({span.TotalHours:0}h) in {dbFile}");
                        }
                        else
                        {
                            failed++;
                            log($"[Interfile] {dbFile}: {err}");
                        }
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        log($"[Interfile] {dbFile}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                failed++;
                log($"[Interfile] {ex.Message}");
            }
        }
        else
        {
            log("[Interfile] ConnectedDevicesPlatform not found.");
        }

        // 2. ETW (Event Tracing for Windows)
        if (cleanEtw)
        {
            var (r, f) = CleanEtwTraces(log);
            removed += r;
            failed += f;
        }

        // 3. Windows Search Index (Windows.edb / Windows.db)
        if (cleanWindowsSearch)
        {
            var (r, f) = CleanWindowsSearchCache(log);
            removed += r;
            failed += f;
        }

        return (removed, failed, Loc.T($"Очищено: {removed}, ошибок: {failed}", $"Cleaned: {removed}, errors: {failed}"));
    }

    private static (int Removed, int Failed) CleanEtwTraces(Action<string> log)
    {
        int removed = 0;
        int failed = 0;

        var enumOpts = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = true
        };

        string wmiLogsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "LogFiles", "WMI");

        if (Directory.Exists(wmiLogsDir))
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(wmiLogsDir, "*.etl*", enumOpts))
                {
                    try
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                        File.Delete(file);
                        removed++;
                    }
                    catch
                    {
                        failed++;
                    }
                }
            }
            catch
            {
                failed++;
            }
        }

        string diagDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Windows", "Diagnostics");
        if (Directory.Exists(diagDir))
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(diagDir, "*.etl*", enumOpts))
                {
                    try
                    {
                        File.Delete(file);
                        removed++;
                    }
                    catch
                    {
                        failed++;
                    }
                }
            }
            catch
            {
                failed++;
            }
        }

        log($"[ETW] ETL traces removed: {removed}, locked: {failed}");
        return (removed, failed);
    }

    private static (int Removed, int Failed) CleanWindowsSearchCache(Action<string> log)
    {
        if (!CleanerService.IsAdministrator())
        {
            log(Loc.T("[Windows Search] Требуются права администратора.", "[Windows Search] Administrator privileges required."));
            return (0, 1);
        }

        int removed = 0;
        int failed = 0;

        string searchDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Microsoft", "Search", "Data", "Applications", "Windows");

        if (!Directory.Exists(searchDataDir))
        {
            log("[Windows Search] Search index directory not found.");
            return (0, 0);
        }

        RunHidden("sc.exe", "stop WSearch", timeoutMs: 8000);
        Thread.Sleep(1000);

        try
        {
            foreach (string targetName in new[] { "Windows.edb", "Windows.db", "Windows-gather.db" })
            {
                string fullPath = Path.Combine(searchDataDir, targetName);
                if (!File.Exists(fullPath)) continue;

                try
                {
                    File.SetAttributes(fullPath, FileAttributes.Normal);
                    File.Delete(fullPath);
                    removed++;
                    log($"[Windows Search] Deleted {targetName}");
                }
                catch (Exception ex)
                {
                    failed++;
                    log($"[Windows Search] {targetName}: {ex.Message}");
                }
            }
        }
        finally
        {
            RunHidden("sc.exe", "start WSearch", timeoutMs: 5000);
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

    private static RegistryKey? OpenWritableWithElevationFallback(RegistryKey root, string subKeyPath)
    {
        try
        {
            return root.OpenSubKey(subKeyPath, writable: true);
        }
        catch (UnauthorizedAccessException)
        {
            TryGrantAdminRegistryAccess(root, subKeyPath);
            return root.OpenSubKey(subKeyPath, writable: true);
        }
        catch (System.Security.SecurityException)
        {
            TryGrantAdminRegistryAccess(root, subKeyPath);
            return root.OpenSubKey(subKeyPath, writable: true);
        }
    }

    private static void TryGrantAdminRegistryAccess(RegistryKey root, string subKeyPath)
    {
        try
        {
            EnablePrivilege("SeTakeOwnershipPrivilege");
            EnablePrivilege("SeRestorePrivilege");

            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

            using (var ownerKey = root.OpenSubKey(subKeyPath, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.TakeOwnership))
            {
                if (ownerKey == null) return;
                var sec = ownerKey.GetAccessControl(AccessControlSections.Owner);
                sec.SetOwner(admins);
                ownerKey.SetAccessControl(sec);
            }

            using (var aclKey = root.OpenSubKey(subKeyPath, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.ChangePermissions | RegistryRights.ReadPermissions))
            {
                if (aclKey == null) return;
                var sec = aclKey.GetAccessControl(AccessControlSections.Access);
                sec.AddAccessRule(new RegistryAccessRule(
                    admins,
                    RegistryRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
                aclKey.SetAccessControl(sec);
            }
        }
        catch
        {
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? lpSystemName, string lpName, out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAllPrivileges, ref TOKEN_PRIVILEGES newState, uint bufferLength, IntPtr previousState, IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public LUID Luid;
        public uint Attributes;
    }

    private static void EnablePrivilege(string privilegeName)
    {
        const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
        const uint TOKEN_QUERY = 0x0008;
        const uint SE_PRIVILEGE_ENABLED = 0x00000002;

        if (!OpenProcessToken(Process.GetCurrentProcess().Handle, TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out IntPtr token))
            return;

        try
        {
            if (LookupPrivilegeValue(null, privilegeName, out LUID luid))
            {
                var tp = new TOKEN_PRIVILEGES
                {
                    PrivilegeCount = 1,
                    Luid = luid,
                    Attributes = SE_PRIVILEGE_ENABLED
                };
                AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
            }
        }
        finally
        {
            CloseHandle(token);
        }
    }
}
