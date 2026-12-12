using System.Diagnostics;
using Microsoft.Win32;

namespace LNX.Services;

public static class SystemSettingsService
{
    private const string ExplorerPoliciesPath = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
    private const string ExplorerAdvancedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string PrefetchParamsPath = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters";

    public static bool IsRecentDisabled()
    {
        try
        {
            using var policyKey = Registry.CurrentUser.OpenSubKey(ExplorerPoliciesPath);
            if (policyKey?.GetValue("NoRecentDocsHistory") is int noRecent && noRecent == 1)
                return true;

            using var advKey = Registry.CurrentUser.OpenSubKey(ExplorerAdvancedPath);
            if (advKey?.GetValue("Start_TrackDocs") is int trackDocs && trackDocs == 0)
                return true;
        }
        catch
        {
        }

        return false;
    }

    public static (bool Success, string Message) SetRecentDisabled(bool disable)
    {
        try
        {
            using var policyKey = Registry.CurrentUser.CreateSubKey(ExplorerPoliciesPath);
            policyKey.SetValue("NoRecentDocsHistory", disable ? 1 : 0, RegistryValueKind.DWord);

            using var advKey = Registry.CurrentUser.CreateSubKey(ExplorerAdvancedPath);
            advKey.SetValue("Start_TrackDocs", disable ? 0 : 1, RegistryValueKind.DWord);

            return (true, disable
                ? Loc.T("Recent отключён.", "Recent disabled.")
                : Loc.T("Recent включён.", "Recent enabled."));
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public static bool IsPrefetchDisabled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(PrefetchParamsPath);
            if (key?.GetValue("EnablePrefetcher") is int val)
                return val == 0;
        }
        catch
        {
        }

        return false;
    }

    public static (bool Success, string Message) SetPrefetchDisabled(bool disable)
    {
        if (!CleanerService.IsAdministrator())
            return (false, Loc.T("Нужны права администратора.", "Administrator privileges required."));

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(PrefetchParamsPath, writable: true);
            if (key == null)
                return (false, "PrefetchParameters key not found.");

            key.SetValue("EnablePrefetcher", disable ? 0 : 3, RegistryValueKind.DWord);
            key.SetValue("EnableSuperfetch", disable ? 0 : 3, RegistryValueKind.DWord);

            RunHiddenCommand("sc.exe", disable ? "config SysMain start= disabled" : "config SysMain start= auto");
            RunHiddenCommand("sc.exe", disable ? "stop SysMain" : "start SysMain");

            return (true, disable
                ? Loc.T("Prefetch отключён.", "Prefetch disabled.")
                : Loc.T("Prefetch включён.", "Prefetch enabled."));
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static void RunHiddenCommand(string fileName, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true
        });
        process?.WaitForExit(5000);
    }
}