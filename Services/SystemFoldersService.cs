using System.IO;
using LNX.Models;
using Microsoft.Win32;

namespace LNX.Services;

public static class SystemFoldersService
{
    public static List<SystemFolderItem> CreateDefaultItems()
    {
        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string recentDir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        string downloadsDir = GetDownloadsPath();
        string tempDir = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);
        string reportArchiveDir = Path.Combine(localAppData, "Microsoft", "Windows", "WER", "ReportArchive");

        return
        [
            new SystemFolderItem
            {
                Kind = SystemFolderKind.Prefetch,
                PathText = Path.Combine(windowsDir, "Prefetch"),
                RequiresAdmin = true,
                IsSelected = CleanerService.IsAdministrator()
            },
            new SystemFolderItem
            {
                Kind = SystemFolderKind.Recent,
                PathText = recentDir,
                IsSelected = true
            },
            new SystemFolderItem
            {
                Kind = SystemFolderKind.CrashDumps,
                PathText = Path.Combine(localAppData, "CrashDumps"),
                IsSelected = true
            },
            new SystemFolderItem
            {
                Kind = SystemFolderKind.Downloads,
                PathText = downloadsDir,
                IsSelected = false
            },
            new SystemFolderItem
            {
                Kind = SystemFolderKind.Temp,
                PathText = tempDir,
                IsSelected = true
            },
            new SystemFolderItem
            {
                Kind = SystemFolderKind.ReportArchive,
                PathText = reportArchiveDir,
                IsSelected = true
            }
        ];
    }

    public static (int Removed, int Failed, string Summary) CleanFolder(SystemFolderItem item)
    {
        if (item.RequiresAdmin && !CleanerService.IsAdministrator())
            return (0, 1, Loc.T("Нужен админ", "Admin required"));

        int removed = 0;
        int failed = 0;

        if (item.Kind == SystemFolderKind.Recent)
        {
            string[] dirs =
            [
                item.PathText,
                Path.Combine(item.PathText, "AutomaticDestinations"),
                Path.Combine(item.PathText, "CustomDestinations")
            ];
            foreach (string d in dirs)
            {
                var (r, f) = CleanDirectoryContents(d, "*.lnk", includeSubdirs: false, allFiles: true);
                removed += r;
                failed += f;
            }
        }
        else if (item.Kind == SystemFolderKind.Prefetch)
        {
            var (r, f) = CleanDirectoryContents(item.PathText, "*.pf", includeSubdirs: false, allFiles: false);
            removed += r;
            failed += f;
        }
        else if (item.Kind == SystemFolderKind.ReportArchive)
        {
            var (r1, f1) = CleanDirectoryContents(item.PathText, "*", includeSubdirs: true, allFiles: true);
            string commonWer = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Microsoft", "Windows", "WER", "ReportArchive");
            var (r2, f2) = CleanDirectoryContents(commonWer, "*", includeSubdirs: true, allFiles: true);
            removed += r1 + r2;
            failed += f1 + f2;
        }
        else
        {
            var (r, f) = CleanDirectoryContents(item.PathText, "*", includeSubdirs: true, allFiles: true);
            removed += r;
            failed += f;

            if (item.Kind == SystemFolderKind.Temp && CleanerService.IsAdministrator())
            {
                string winTemp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
                var (r2, f2) = CleanDirectoryContents(winTemp, "*", includeSubdirs: true, allFiles: true);
                removed += r2;
                failed += f2;
            }
        }

        string summary = Loc.T($"Удалено: {removed}", $"Removed: {removed}");
        return (removed, failed, summary);
    }

    private static (int Removed, int Failed) CleanDirectoryContents(
        string dirPath,
        string searchPattern,
        bool includeSubdirs,
        bool allFiles)
    {
        if (!Directory.Exists(dirPath))
            return (0, 0);

        int removed = 0;
        int failed = 0;

        try
        {
            string pattern = allFiles ? "*" : searchPattern;
            foreach (string file in Directory.EnumerateFiles(dirPath, pattern))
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

            if (includeSubdirs)
            {
                foreach (string subDir in Directory.EnumerateDirectories(dirPath))
                {
                    try
                    {
                        Directory.Delete(subDir, recursive: true);
                        removed++;
                    }
                    catch
                    {
                        failed++;
                    }
                }
            }
        }
        catch
        {
            failed++;
        }

        return (removed, failed);
    }

    private static string GetDownloadsPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders");
            if (key?.GetValue("{374DE290-123F-4565-9164-39C4925E467B}") is string path &&
                Directory.Exists(path))
            {
                return path;
            }
        }
        catch
        {
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");
    }
}