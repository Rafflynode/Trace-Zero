using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using LNX.Models;
using Microsoft.Win32;

namespace LNX.Services;

public static class SteamService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };

    public static string? GetSteamPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string raw && !string.IsNullOrWhiteSpace(raw))
            {
                string normalized = raw.Replace('/', '\\');
                if (Directory.Exists(normalized))
                    return normalized;
            }
        }
        catch
        {
        }

        const string fallback = @"C:\Program Files (x86)\Steam";
        return Directory.Exists(fallback) ? fallback : null;
    }

    public static List<SteamAccountItem> GetAccounts()
    {
        var accounts = new List<SteamAccountItem>();
        string? steamPath = GetSteamPath();
        if (string.IsNullOrEmpty(steamPath))
            return accounts;

        string loginUsersPath = Path.Combine(steamPath, "config", "loginusers.vdf");
        if (!File.Exists(loginUsersPath))
            return accounts;

        string content = File.ReadAllText(loginUsersPath);
        var blockRegex = new Regex(
            @"""(?<id>7656119\d{10})""\s*\{(?<body>[^{}]*)\}",
            RegexOptions.Compiled);

        foreach (Match match in blockRegex.Matches(content))
        {
            string steamId = match.Groups["id"].Value;
            string body = match.Groups["body"].Value;

            string accountName = ExtractVdfValue(body, "AccountName");
            string personaName = ExtractVdfValue(body, "PersonaName");
            if (string.IsNullOrWhiteSpace(personaName))
                personaName = accountName;

            string initials = string.IsNullOrWhiteSpace(personaName)
                ? "ST"
                : personaName.Substring(0, Math.Min(2, personaName.Length)).ToUpperInvariant();

            var item = new SteamAccountItem
            {
                SteamId64 = steamId,
                AccountName = string.IsNullOrWhiteSpace(accountName) ? steamId : accountName,
                PersonaName = string.IsNullOrWhiteSpace(personaName) ? steamId : personaName,
                Initials = initials,
                Avatar = LoadLocalAvatar(steamPath, steamId)
            };

            accounts.Add(item);
        }

        return accounts;
    }

    public static async Task<BitmapImage?> FetchRemoteAvatarAsync(string steamId64)
    {
        try
        {
            string xml = await Http.GetStringAsync($"https://steamcommunity.com/profiles/{steamId64}/?xml=1");
            var urlMatch = Regex.Match(xml, @"<avatarFull><!\[CDATA\[(?<url>https://[^\]]+)\]\]></avatarFull>");
            if (!urlMatch.Success)
                urlMatch = Regex.Match(xml, @"<avatarMedium><!\[CDATA\[(?<url>https://[^\]]+)\]\]></avatarMedium>");

            if (!urlMatch.Success)
                return null;

            byte[] bytes = await Http.GetByteArrayAsync(urlMatch.Groups["url"].Value);
            return LoadImageFromBytes(bytes);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<(bool Ok, string Message)> CleanSteamAsync(Action<string> log)
    {
        string? steamPath = GetSteamPath();
        if (string.IsNullOrEmpty(steamPath))
            return (false, Loc.T("Папка Steam не найдена.", "Steam folder not found."));

        // 1. Завершение процессов Steam
        string[] processes = ["steam", "steamwebhelper", "steamservice", "gameoverlayui"];
        foreach (string procName in processes)
        {
            foreach (var proc in Process.GetProcessesByName(procName))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(2000);
                    log($"[Steam] Killed {procName}.exe");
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

        await Task.Delay(1500);

        int removed = 0;

        // 2. Реестр Steam
        try
        {
            using var steamKey = Registry.CurrentUser.CreateSubKey(@"Software\Valve\Steam");
            steamKey.SetValue("AutoLoginUser", "", RegistryValueKind.String);
            steamKey.SetValue("RememberPassword", 0, RegistryValueKind.DWord);
            steamKey.SetValue("LastGameNameUsed", "", RegistryValueKind.String);

            using var activeKey = Registry.CurrentUser.CreateSubKey(@"Software\Valve\Steam\ActiveProcess");
            activeKey.SetValue("ActiveUser", 0, RegistryValueKind.DWord);

            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Valve\Steam\Users", throwOnMissingSubKey: false);
            removed++;
            log("[Steam] Registry keys cleaned.");
        }
        catch (Exception ex)
        {
            log($"[Steam] Registry: {ex.Message}");
        }

        // 3. Конфиги
        string[] configFiles =
        [
            Path.Combine(steamPath, "config", "config.vdf"),
            Path.Combine(steamPath, "config", "loginusers.vdf"),
            Path.Combine(steamPath, "config", "dialogconfig.vdf"),
            Path.Combine(steamPath, "config", "steam.token")
        ];

        foreach (string file in configFiles)
        {
            if (TryDeleteFile(file))
            {
                removed++;
                log($"[Steam] Deleted {Path.GetFileName(file)}");
            }
        }

        // 4. ssfn*
        try
        {
            foreach (string ssfn in Directory.EnumerateFiles(steamPath, "ssfn*"))
            {
                if (TryDeleteFile(ssfn))
                {
                    removed++;
                    log($"[Steam] Deleted {Path.GetFileName(ssfn)}");
                }
            }
        }
        catch
        {
        }

        // 5. logs и dumps
        foreach (string sub in new[] { "logs", "dumps" })
        {
            string dir = Path.Combine(steamPath, sub);
            if (!Directory.Exists(dir)) continue;

            foreach (string file in Directory.EnumerateFiles(dir))
            {
                if (TryDeleteFile(file)) removed++;
            }
        }

        // 6. appcache и %LocalAppData%\Steam
        TryDeleteDirectory(Path.Combine(steamPath, "appcache"));
        TryDeleteDirectory(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Steam"));

        // 7. userdata (удалить и пересоздать)
        string userdata = Path.Combine(steamPath, "userdata");
        if (Directory.Exists(userdata))
        {
            TryDeleteDirectory(userdata);
            try { Directory.CreateDirectory(userdata); } catch { }
            removed++;
        }

        // 8. %TEMP%\*steam*
        try
        {
            string tempDir = Path.GetTempPath();
            foreach (string f in Directory.EnumerateFiles(tempDir, "*steam*"))
            {
                if (TryDeleteFile(f)) removed++;
            }
            foreach (string d in Directory.EnumerateDirectories(tempDir, "*steam*"))
            {
                TryDeleteDirectory(d);
                removed++;
            }
        }
        catch
        {
        }

        log("[Steam] Successfully cleaned.");
        return (true, Loc.T($"Steam очищен (объектов: {removed}).", $"Steam cleaned (items: {removed})."));
    }

    private static string ExtractVdfValue(string block, string key)
    {
        var m = Regex.Match(block, $@"""{Regex.Escape(key)}""\s+""(?<val>[^""]*)""", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups["val"].Value : string.Empty;
    }

    private static BitmapImage? LoadLocalAvatar(string steamPath, string steamId64)
    {
        string avatarFile = Path.Combine(steamPath, "config", "avatarcache", $"{steamId64}.png");
        if (!File.Exists(avatarFile))
            return null;

        try
        {
            return LoadImageFromBytes(File.ReadAllBytes(avatarFile));
        }
        catch
        {
            return null;
        }
    }

    private static BitmapImage LoadImageFromBytes(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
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

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }
}