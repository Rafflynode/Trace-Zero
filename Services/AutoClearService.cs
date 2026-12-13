using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace LNX.Services;

public static class AutoClearService
{
    public const string AgentArgument = "--autoclear-agent";
    private const string MutexName = @"Local\TraceZero_AutoClearAgent_Mutex";
    private const string StopEventName = @"Local\TraceZero_AutoClearAgent_Stop";

    public static bool IsAgentRunning()
    {
        if (Mutex.TryOpenExisting(MutexName, out var existing))
        {
            existing.Dispose();
            return true;
        }
        return false;
    }

    public static void EnsureAgentRunning()
    {
        if (IsAgentRunning())
            return;

        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = AgentArgument,
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch
        {
        }
    }

    public static void StopAgent()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(StopEventName, out var stopEvent))
            {
                stopEvent.Set();
                stopEvent.Dispose();
            }
        }
        catch
        {
        }
    }

    public static void RunAgentLoop()
    {
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
            return;

        using var stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, StopEventName);
        var previousOpenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (!stopEvent.WaitOne(450))
        {
            var settings = AppSettingsService.Load();
            if (!settings.AutoClearEnabled)
            {
                previousOpenDirs.Clear();
                continue;
            }

            var currentOpenDirs = GetOpenExplorerDirectories();

            foreach (string openedDir in currentOpenDirs)
            {
                if (previousOpenDirs.Contains(openedDir))
                    continue;

                // Папка только что открылась в Проводнике — очищаем содержимое целевых файлов в ней
                foreach (string filePath in settings.AutoClearFiles)
                {
                    try
                    {
                        string? fileDir = Path.GetDirectoryName(filePath);
                        if (string.IsNullOrEmpty(fileDir))
                            continue;

                        string normalizedFileDir = NormalizeDir(fileDir);
                        if (string.Equals(normalizedFileDir, openedDir, StringComparison.OrdinalIgnoreCase))
                        {
                            TruncateFileContents(filePath);
                        }
                    }
                    catch
                    {
                    }
                }
            }

            previousOpenDirs = currentOpenDirs;
        }
    }

    public static void TruncateFileContents(string filePath)
    {
        if (!File.Exists(filePath))
            return;

        File.SetAttributes(filePath, FileAttributes.Normal);
        using var fs = new FileStream(filePath, FileMode.Truncate, FileAccess.Write, FileShare.ReadWrite);
        fs.Flush();
    }

    public static HashSet<string> GetOpenExplorerDirectories()
    {
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            Type? shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null)
                return dirs;

            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell == null)
                return dirs;

            try
            {
                dynamic windows = shell.Windows();
                int count = windows.Count;
                for (int i = 0; i < count; i++)
                {
                    try
                    {
                        dynamic? win = windows.Item(i);
                        if (win == null) continue;

                        string? fullName = win.FullName as string;
                        if (string.IsNullOrEmpty(fullName) ||
                            !fullName.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string? folderPath = null;
                        try
                        {
                            folderPath = win.Document?.Folder?.Self?.Path as string;
                        }
                        catch
                        {
                        }

                        if (string.IsNullOrEmpty(folderPath))
                        {
                            string? url = win.LocationURL as string;
                            if (!string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile)
                                folderPath = uri.LocalPath;
                        }

                        if (!string.IsNullOrEmpty(folderPath) && Directory.Exists(folderPath))
                            dirs.Add(NormalizeDir(folderPath));
                    }
                    catch
                    {
                    }
                }
            }
            finally
            {
                if (Marshal.IsComObject(shell))
                    Marshal.ReleaseComObject(shell);
            }
        }
        catch
        {
        }

        return dirs;
    }

    private static string NormalizeDir(string path)
        => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
