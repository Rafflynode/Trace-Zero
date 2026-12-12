using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using LNX.Models;
using Microsoft.Win32;

namespace LNX.Services;

public static class MemoryDriveService
{
    private const string ExplorerPoliciesPath = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";

    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LNX",
        "hidden_drives.json");

    private sealed record StoredDriveMeta(char Letter, string Label, string TypeText, string SizeText);

    public static List<DriveItem> GetDrives()
    {
        uint mask = GetNoDrivesMask();
        var stored = LoadStoredMeta();
        var result = new List<DriveItem>();
        char sysLetter = char.ToUpperInvariant((Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\")[0]);

        var liveDrives = new Dictionary<char, DriveInfo>();
        foreach (var d in DriveInfo.GetDrives())
        {
            char letter = char.ToUpperInvariant(d.Name[0]);
            if (letter is >= 'A' and <= 'Z')
                liveDrives[letter] = d;
        }

        // Объединяем живые диски и диски, скрытые через LNX
        var allLetters = new SortedSet<char>(liveDrives.Keys);
        for (int i = 0; i < 26; i++)
        {
            if ((mask & (1u << i)) != 0)
                allLetters.Add((char)('A' + i));
        }

        foreach (char letter in allLetters)
        {
            bool isHidden = IsLetterHidden(mask, letter);
            bool isSys = letter == sysLetter;

            string label;
            string typeText;
            string sizeText;

            if (liveDrives.TryGetValue(letter, out var info))
            {
                typeText = info.DriveType switch
                {
                    DriveType.Removable => Loc.T("USB-флешка / Съёмный", "USB / Removable"),
                    DriveType.Fixed => Loc.T("Локальный диск", "Local Drive"),
                    DriveType.Network => Loc.T("Сетевой диск", "Network Drive"),
                    DriveType.CDRom => "CD/DVD",
                    _ => info.DriveType.ToString()
                };

                try
                {
                    label = string.IsNullOrWhiteSpace(info.VolumeLabel)
                        ? Loc.T("Без метки", "No Label")
                        : info.VolumeLabel;
                    double gb = info.TotalSize / (1024.0 * 1024 * 1024);
                    sizeText = $"{gb:F1} GB";
                }
                catch
                {
                    label = Loc.T("Недоступен", "Unavailable");
                    sizeText = "—";
                }
            }
            else if (stored.TryGetValue(letter, out var meta))
            {
                label = meta.Label;
                typeText = meta.TypeText;
                sizeText = meta.SizeText;
            }
            else
            {
                label = Loc.T("Скрытый том", "Hidden Volume");
                typeText = Loc.T("Скрыто политикой", "Policy Hidden");
                sizeText = "—";
            }

            var redBrush = CreateFrozenBrush("#EF4444");
            var greenBrush = CreateFrozenBrush("#22C55E");

            result.Add(new DriveItem
            {
                DriveLetter = letter,
                VolumeLabel = label,
                DriveTypeText = isSys ? $"{typeText} ({Loc.T("Система", "System")})" : typeText,
                SizeText = sizeText,
                IsHidden = isHidden,
                IsSystemDrive = isSys,
                StatusText = isHidden
                    ? Loc.T("Скрыт", "Hidden")
                    : Loc.T("Виден", "Visible"),
                StatusBrush = isHidden ? redBrush : greenBrush,
                ActionButtonText = isHidden
                    ? Loc.T("Раскрыть", "Unhide")
                    : Loc.T("Скрыть", "Hide")
            });
        }

        return result;
    }

    public static (bool Ok, string Message) ToggleDriveVisibility(DriveItem item, bool restartExplorer)
    {
        if (item.IsSystemDrive)
            return (false, Loc.T("Системный диск скрывать нельзя.", "System drive cannot be hidden."));

        try
        {
            uint mask = GetNoDrivesMask();
            int bit = char.ToUpperInvariant(item.DriveLetter) - 'A';
            uint bitMask = 1u << bit;

            var stored = LoadStoredMeta();
            bool hide = !item.IsHidden;

            if (hide)
            {
                mask |= bitMask;
                stored[item.DriveLetter] = new StoredDriveMeta(
                    item.DriveLetter, item.VolumeLabel, item.DriveTypeText, item.SizeText);
            }
            else
            {
                mask &= ~bitMask;
                stored.Remove(item.DriveLetter);
            }

            SetNoDrivesMask(mask);
            SaveStoredMeta(stored);

            if (restartExplorer)
                RestartExplorer();

            return (true, hide
                ? Loc.T($"Диск {item.DriveLetter}:\\ скрыт.", $"Drive {item.DriveLetter}:\\ is now hidden.")
                : Loc.T($"Диск {item.DriveLetter}:\\ раскрыт.", $"Drive {item.DriveLetter}:\\ is now visible."));
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public static (int Removed, string Message) CleanUsbHistory()
    {
        if (!CleanerService.IsAdministrator())
            return (0, Loc.T("Для очистки USB-истории нужны права администратора.", "Administrator privileges required for USB history."));

        int removed = 0;

        try
        {
            using var usbstor = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Enum\USBSTOR", writable: true);
            if (usbstor != null)
            {
                foreach (string sub in usbstor.GetSubKeyNames())
                {
                    try
                    {
                        usbstor.DeleteSubKeyTree(sub, throwOnMissingSubKey: false);
                        removed++;
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
        }

        try
        {
            using var mounted = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\MountedDevices", writable: true);
            if (mounted != null)
            {
                foreach (string name in mounted.GetValueNames())
                {
                    if (name.StartsWith(@"\DosDevices\", StringComparison.OrdinalIgnoreCase))
                        continue; // Не удаляем активные буквы системных томов
                    try
                    {
                        mounted.DeleteValue(name, throwOnMissingValue: false);
                        removed++;
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
        }

        return (removed, Loc.T($"Удалено записей USB: {removed}", $"USB entries removed: {removed}"));
    }

    public static void RestartExplorer()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("explorer"))
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(2000);
                }
                catch
                {
                }
                finally
                {
                    p.Dispose();
                }
            }

            Process.Start("explorer.exe");
        }
        catch
        {
        }
    }

    private static uint GetNoDrivesMask()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(ExplorerPoliciesPath);
            object? val = key?.GetValue("NoDrives");
            if (val is int i) return unchecked((uint)i);
            if (val is uint u) return u;
        }
        catch
        {
        }
        return 0;
    }

    private static void SetNoDrivesMask(uint mask)
    {
        using var key = Registry.CurrentUser.CreateSubKey(ExplorerPoliciesPath);
        if (mask == 0)
        {
            key.DeleteValue("NoDrives", throwOnMissingValue: false);
            key.DeleteValue("NoViewOnDrive", throwOnMissingValue: false);
        }
        else
        {
            key.SetValue("NoDrives", unchecked((int)mask), RegistryValueKind.DWord);
        }
    }

    private static bool IsLetterHidden(uint mask, char letter)
    {
        int idx = char.ToUpperInvariant(letter) - 'A';
        return idx is >= 0 and < 26 && (mask & (1u << idx)) != 0;
    }

    private static Dictionary<char, StoredDriveMeta> LoadStoredMeta()
    {
        try
        {
            if (!File.Exists(StorePath)) return new Dictionary<char, StoredDriveMeta>();
            string json = File.ReadAllText(StorePath);
            var list = JsonSerializer.Deserialize<List<StoredDriveMeta>>(json);
            return list?.ToDictionary(x => x.Letter) ?? new Dictionary<char, StoredDriveMeta>();
        }
        catch
        {
            return new Dictionary<char, StoredDriveMeta>();
        }
    }

    private static void SaveStoredMeta(Dictionary<char, StoredDriveMeta> data)
    {
        try
        {
            string? dir = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(data.Values.ToList());
            File.WriteAllText(StorePath, json);
        }
        catch
        {
        }
    }

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}