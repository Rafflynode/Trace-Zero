using System.IO;
using System.Text.Json;

namespace LNX.Services;

public enum InterfileWindow
{
    Hour1,
    Hours12,
    Day1,
    Days2,
    Week1
}

public sealed class AppSettingsData
{
    public bool AutoClearEnabled { get; set; }
    public List<string> AutoClearFiles { get; set; } = [];
    public InterfileWindow InterfileTimeWindow { get; set; } = InterfileWindow.Day1;
    public bool BetaUnlocked { get; set; }
    public bool SaveLogsEnabled { get; set; }
    public bool FullBrowserDeleteCookies { get; set; } = true;
}

public static class AppSettingsService
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LNX",
        "settings.json");

    public static AppSettingsData Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new AppSettingsData();

            string json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<AppSettingsData>(json) ?? new AppSettingsData();
        }
        catch
        {
            return new AppSettingsData();
        }
    }

    public static void Save(AppSettingsData data)
    {
        try
        {
            string? dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
        }
    }

    public static TimeSpan GetTimeSpan(InterfileWindow window) => window switch
    {
        InterfileWindow.Hour1 => TimeSpan.FromHours(1),
        InterfileWindow.Hours12 => TimeSpan.FromHours(12),
        InterfileWindow.Day1 => TimeSpan.FromDays(1),
        InterfileWindow.Days2 => TimeSpan.FromDays(2),
        InterfileWindow.Week1 => TimeSpan.FromDays(7),
        _ => TimeSpan.FromDays(1)
    };

    public static void AppendLogToDisk(string formattedLine)
    {
        try
        {
            const string dir = @"C:\Traze";
            Directory.CreateDirectory(dir);
            string logPath = Path.Combine(dir, "Logs.txt");
            File.AppendAllText(logPath, formattedLine + Environment.NewLine);
        }
        catch
        {
        }
    }
}
