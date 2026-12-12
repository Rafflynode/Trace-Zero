using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace LNX;

public partial class App : Application
{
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
            SetBrush("WindowBgBrush", "#0B1120");
            SetBrush("SidebarBgBrush", "#111827");
            SetBrush("CardBgBrush", "#162033");
            SetBrush("SurfaceAltBgBrush", "#1E293B");
            SetBrush("BorderSubtleBrush", "#293548");
            SetBrush("TextPrimaryBrush", "#F8FAFC");
            SetBrush("TextSecondaryBrush", "#94A3B8");
            SetBrush("AccentBrush", "#3B82F6");
            SetBrush("AccentHoverBrush", "#2563EB");
            SetBrush("SwitchOffTrackBrush", "#334155");
        }
        else
        {
            SetBrush("WindowBgBrush", "#F1F4F9");
            SetBrush("SidebarBgBrush", "#FFFFFF");
            SetBrush("CardBgBrush", "#FFFFFF");
            SetBrush("SurfaceAltBgBrush", "#E9EEF6");
            SetBrush("BorderSubtleBrush", "#D7DFEC");
            SetBrush("TextPrimaryBrush", "#0F172A");
            SetBrush("TextSecondaryBrush", "#5B677D");
            SetBrush("AccentBrush", "#2563EB");
            SetBrush("AccentHoverBrush", "#1D4ED8");
            SetBrush("SwitchOffTrackBrush", "#CBD5E1");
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