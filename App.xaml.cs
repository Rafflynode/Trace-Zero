using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

using LNX.Services;

using Application = System.Windows.Application;

namespace LNX;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Contains(AutoClearService.AgentArgument, StringComparer.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            AutoClearService.RunAgentLoop();
            Shutdown();
            return;
        }

        base.OnStartup(e);

        var settings = AppSettingsService.Load();
        if (settings.AutoClearEnabled)
            AutoClearService.EnsureAgentRunning();

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    public void ApplyTheme(string? tag)
    {
        ThemeMode = tag switch
        {
            "Light" => ThemeMode.Light,
            "Dark" => ThemeMode.Dark,
            _ => ThemeMode.System
        };

        bool isDark = tag switch
        {
            "Dark" => true,
            "Light" => false,
            _ => IsWindowsDarkTheme()
        };

        if (isDark)
        {
            SetBrush("WindowBgBrush", "#202020");
            SetBrush("SidebarBgBrush", "#202020");
            SetBrush("CardBgBrush", "#2B2B2B");
            SetBrush("SurfaceAltBgBrush", "#333333");
            SetBrush("BorderSubtleBrush", "#3D3D3D");
            SetBrush("TextPrimaryBrush", "#FFFFFF");
            SetBrush("TextSecondaryBrush", "#C7C7C7");
            SetBrush("AccentBrush", "#0078D4");
            SetBrush("AccentHoverBrush", "#1A86D9");
            SetBrush("SwitchOffTrackBrush", "#6B6B6B");
        }
        else
        {
            SetBrush("WindowBgBrush", "#F3F3F3");
            SetBrush("SidebarBgBrush", "#F3F3F3");
            SetBrush("CardBgBrush", "#FFFFFF");
            SetBrush("SurfaceAltBgBrush", "#EAEAEA");
            SetBrush("BorderSubtleBrush", "#E2E2E2");
            SetBrush("TextPrimaryBrush", "#1A1A1A");
            SetBrush("TextSecondaryBrush", "#5F5F5F");
            SetBrush("AccentBrush", "#0067C0");
            SetBrush("AccentHoverBrush", "#005A9E");
            SetBrush("SwitchOffTrackBrush", "#868686");
        }
    }

    private void SetBrush(string key, string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        Resources[key] = new SolidColorBrush(color);
    }

    private static bool IsWindowsDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
                return value == 0;
        }
        catch
        {
        }

        return false;
    }
}